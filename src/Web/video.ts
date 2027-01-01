import { codecName, packet, type Settings } from "./model";

export class Samples {
  private readonly values = new Float64Array(240);
  private count = 0;
  add(ms: number) {
    if (Number.isFinite(ms) && ms >= 0) this.values[this.count++ % this.values.length] = ms;
  }
  stats(label: string) {
    if (!this.count) return {};
    const values = this.values.slice(0, this.count).sort();
    return Object.fromEntries(
      [50, 95, 99].map((p) => [
        label + "P" + p + "Ms",
        Number(values[Math.ceil((values.length * p) / 100) - 1].toFixed(3)),
      ]),
    );
  }
}

type VideoSettings = Pick<Settings, "fps" | "codec" | "height" | "stable">;
type Chunk = ReturnType<typeof packet>;

// The main thread and worker use the same queue/IDR rules. Never omit an
// encoded delta and then feed dependent frames to the decoder.
export class VideoPath {
  private decoder?: VideoDecoder;
  private configuring = false;
  private closed = false;
  private waiting: Chunk[] = [];
  private submitted = new Map<number, number>();
  private profile = "";
  private prefer = true;
  private readonly limit: number;
  private readonly times = new Samples();
  private newest = -1;
  private resets = 0;
  private lastDecode = 0;
  private highWater = 0;

  constructor(
    private s: VideoSettings,
    private output: (frame: VideoFrame, current: boolean) => void,
    private request: () => void,
    private fail: (message: string) => void,
  ) {
    this.limit = s.stable ? 6 : Math.max(3, Math.ceil(s.fps / 20));
  }

  private reset() {
    if (this.decoder && this.decoder.state !== "closed") this.decoder.close();
    this.decoder = undefined;
    this.submitted.clear();
    this.waiting = [];
    this.resets++;
  }

  close() {
    this.closed = true;
    this.reset();
  }

  stats() {
    const queue = this.highWater;
    this.highWater = 0;
    return {
      profile: this.profile,
      decode: this.lastDecode,
      decoderResets: this.resets,
      decoderHint: this.prefer ? "prefer-hardware" : "no-preference",
      queue,
      ...this.times.stats("decode"),
    };
  }

  private submit(chunk: Chunk) {
    this.newest = chunk.timestamp;
    this.submitted.set(chunk.timestamp, performance.now());
    this.decoder!.decode(new EncodedVideoChunk(chunk));
  }

  push(data: ArrayBuffer, generation: number) {
    if (this.closed) return;
    try {
      const chunk = packet(data, generation, 1);
      const queue = this.decoder?.decodeQueueSize ?? 0;
      this.highWater = Math.max(this.highWater, queue);
      // A hardware decoder can consume all pending input yet stall on output.
      if (queue > this.limit || this.submitted.size > this.limit + (this.s.stable ? 6 : 2))
        this.reset();
      if (this.decoder) return this.submit(chunk);
      if (chunk.type === "key") this.waiting = [];
      else if (!this.waiting.length || this.waiting.length >= this.limit) {
        this.waiting = [];
        this.request();
        return;
      }
      this.waiting.push(chunk);
      if (!this.configuring) void this.open(chunk);
    } catch {
      this.fail("映像フレーム不正");
    }
  }

  private async open(key: Chunk) {
    this.configuring = true;
    try {
      const codec = codecName(this.s.codec, key.data);
      const config: VideoDecoderConfig = {
        codec,
        codedHeight: this.s.height,
        codedWidth: (this.s.height * 16) / 9,
        optimizeForLatency: true,
        hardwareAcceleration: this.prefer ? "prefer-hardware" : "no-preference",
      };
      if (!(await VideoDecoder.isConfigSupported(config)).supported) {
        this.prefer = false;
        config.hardwareAcceleration = "no-preference";
        if (!(await VideoDecoder.isConfigSupported(config)).supported) throw Error();
      }
      if (this.closed || !this.waiting.length) return;
      this.profile = codec;
      const decoder: VideoDecoder = new VideoDecoder({
        output: (frame) => {
          if (this.decoder !== decoder) return frame.close();
          const now = performance.now();
          this.lastDecode = now - (this.submitted.get(frame.timestamp) ?? now);
          this.times.add(this.lastDecode);
          this.submitted.delete(frame.timestamp);
          this.output(frame, frame.timestamp >= this.newest);
        },
        error: () => {
          if (this.decoder !== decoder || this.closed) return;
          if (!this.prefer) return this.fail("復号失敗 " + codec);
          this.prefer = false;
          this.reset();
          this.request();
        },
      });
      this.decoder = decoder;
      decoder.configure(config);
      for (const item of this.waiting) this.submit(item);
      this.waiting = [];
    } catch {
      if (!this.closed) this.fail(this.s.codec + " 復号を開始できません");
    } finally {
      this.configuring = false;
    }
  }
}
