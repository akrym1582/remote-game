import { expect, test, vi } from "vite-plus/test";
import { Samples, VideoPath } from "./video";
import { defaults } from "./model";
test("percentiles use only the last 240 samples", () => {
  const samples = new Samples();
  samples.add(NaN);
  expect(samples.stats("decode")).toEqual({});
  for (let i = 1; i <= 300; i++) samples.add(i);
  expect(samples.stats("decode")).toEqual({ decodeP50Ms: 180, decodeP95Ms: 288, decodeP99Ms: 298 });
});

function frame(key: boolean, index: number) {
  const data = new Uint8Array(36);
  data.set([1, 1, +key, 0, 1]);
  data[12] = index;
  data[24] = 8;
  data.set([0, 0, 0, 1, 103, 66, 224, 31], 28);
  return data.buffer;
}
test("preserves the initial GOP while configuring, skips dependent pictures after backlog", async () => {
  const submitted: number[] = [];
  let depth = 0;
  const request = vi.fn(),
    fail = vi.fn();
  vi.stubGlobal(
    "EncodedVideoChunk",
    class {
      constructor(public data: { timestamp: number }) {}
    },
  );
  vi.stubGlobal(
    "VideoDecoder",
    class {
      static isConfigSupported = async (config: VideoDecoderConfig) => ({
        supported: config.hardwareAcceleration === "no-preference",
      });
      configure() {}
      get decodeQueueSize() {
        return depth;
      }
      close() {}
      decode(chunk: { data: { timestamp: number } }) {
        submitted.push(chunk.data.timestamp);
      }
    },
  );
  const path = new VideoPath({ ...defaults, codec: "H264" }, () => {}, request, fail);
  try {
    path.push(frame(true, 1), 1);
    path.push(frame(false, 2), 1);
    await vi.waitFor(() => expect(submitted).toEqual([1, 2]));
    depth = 12;
    path.push(frame(false, 3), 1);
    depth = 0;
    path.push(frame(false, 4), 1);
    expect(request).toHaveBeenCalled();
    path.push(frame(true, 5), 1);
    await vi.waitFor(() => expect(submitted).toEqual([1, 2, 5]));
    expect(path.stats()).toMatchObject({
      queue: 12,
      decoderResets: 1,
      decoderHint: "no-preference",
    });
    expect(fail).not.toHaveBeenCalled();
    // A decoder accepting packets without emitting frames must also recover.
    request.mockClear();
    for (let i = 6; i <= 12; i++) path.push(frame(false, i), 1);
    expect(request).toHaveBeenCalled();
    expect(path.stats().decoderResets).toBe(2);
    path.push(frame(false, 6), 2);
    expect(fail).toHaveBeenCalledOnce();
  } finally {
    path.close();
    vi.unstubAllGlobals();
  }
});
