import { codecName, packet } from "./model";

let surface: OffscreenCanvas;
let ctx: OffscreenCanvasRenderingContext2D;
let decoder: VideoDecoder | undefined;
let codec: string;
let height: number;
let newest = -1;
let lastDraw = -Infinity;
const times = new Map<number, number>();
function draw(frame: VideoFrame) {
  try {
    const now = performance.now();
    const start = times.get(frame.timestamp) ?? now;
    times.delete(frame.timestamp);
    if (frame.timestamp < newest && now - lastDraw < 16) {
      self.postMessage({ drop: true });
      return;
    }
    if (surface.width !== frame.displayWidth || surface.height !== frame.displayHeight) {
      surface.width = frame.displayWidth;
      surface.height = frame.displayHeight;
    }
    ctx.drawImage(frame, 0, 0);
    lastDraw = now;
    self.postMessage({ pts: frame.timestamp, decode: now - start, draw: performance.now() - now });
  } finally {
    frame.close();
  }
}

self.onmessage = ({ data }) => {
  try {
    if (data.surface) {
      surface = data.surface;
      ctx = surface.getContext("2d", { alpha: false, desynchronized: true })!;
      if (!ctx || typeof VideoDecoder === "undefined") throw Error();
      codec = data.codec;
      height = data.height;
      return;
    }
    const chunk = packet(data.buffer, data.generation, 1);
    if (decoder && decoder.decodeQueueSize > 6) {
      decoder.close();
      decoder = undefined;
      times.clear();
    }
    if (!decoder) {
      if (chunk.type !== "key") {
        self.postMessage({ key: true });
        return;
      }
      const profile = codecName(codec, chunk.data);
      decoder = new VideoDecoder({ output: draw, error: () => self.postMessage({ failed: true }) });
      decoder.configure({
        codec: profile,
        codedWidth: (height * 16) / 9,
        codedHeight: height,
        optimizeForLatency: true,
      });
      self.postMessage({ profile });
    }
    newest = chunk.timestamp;
    if (times.size >= 16) times.clear();
    times.set(newest, performance.now());
    decoder.decode(new EncodedVideoChunk(chunk));
  } catch {
    self.postMessage({ failed: true });
  } finally {
    if (data.buffer) self.postMessage({ ack: true, queue: decoder?.decodeQueueSize ?? 0 });
  }
};
