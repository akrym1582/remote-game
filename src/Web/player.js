class Player extends AudioWorkletProcessor {
  constructor(options) {
    super();
    this.frames = [];
    this.offset = 0;
    this.underruns = 0;
    this.drops = 0;
    this.running = false;
    this.stable = options.processorOptions?.stable ?? false;
    this.start = this.stable ? 2 : 1;
    this.last = this.lastGap = 0;
    this.port.onmessage = (e) => {
      const frames = this.frames;
      const size = e.data[0].length;
      // Bound by audio duration rather than packet count. Legacy hosts
      // send 20 ms and low-latency hosts send 10 ms.
      const samples = this.stable ? 4800 : currentTime - this.lastGap >= 5 ? 1440 : 1920;
      const limit = Math.max(1, Math.floor(samples / size));
      this.start = Math.min(this.start, limit);
      while (frames.length >= limit) {
        frames.shift();
        this.offset = 0;
        this.drops++;
      }
      frames.push(e.data);
    };
  }
  process(_, outputs) {
    if (currentTime - this.last >= 1) {
      this.last = currentTime;
      if (!this.stable && currentTime - this.lastGap >= 5) this.start = 1;
      this.port.postMessage({
        underruns: this.underruns,
        audioQueue: this.frames.length,
        audioDropped: this.drops,
        audioStartPackets: this.start,
        audioQueueMs: this.frames.length
          ? (this.frames.length * this.frames[0][0].length - this.offset) / 48
          : 0,
      });
    }
    if (!this.running && this.frames.length < this.start) return true;
    this.running = true;
    const out = outputs[0];
    let i = 0;
    while (i < out[0].length && this.frames.length) {
      const f = this.frames[0];
      const n = Math.min(out[0].length - i, f[0].length - this.offset);
      for (let c = 0; c < out.length; c++)
        for (let j = 0; j < n; j++) out[c][i + j] = f[c][this.offset + j];
      i += n;
      this.offset += n;
      if (this.offset === f[0].length) {
        this.offset = 0;
        this.frames.shift();
      }
    }
    if (i < out[0].length) {
      this.underruns++;
      this.running = false;
      this.lastGap = currentTime;
      this.start = Math.min(3, this.start + 1);
    }
    return true;
  }
}
registerProcessor("player", Player);
