class Player extends AudioWorkletProcessor {
  constructor() {
    super();
    this.frames = [];
    this.offset = 0;
    this.underruns = 0;
    this.running = false;
    this.start = 1;
    this.last = 0;
    this.port.onmessage = (e) => {
      if (this.frames.length >= 5) {
        this.frames.shift();
        this.offset = 0;
      }
      this.frames.push(e.data);
    };
  }
  process(_, outputs) {
    if (currentTime - this.last >= 1) {
      this.last = currentTime;
      this.port.postMessage({ underruns: this.underruns, audioQueue: this.frames.length });
    }
    if (!this.running && this.frames.length < this.start) return true;
    this.running = true;
    if (!this.frames.length) {
      this.underruns++;
      this.running = false;
      this.start = 2;
      return true;
    }
    const out = outputs[0];
    for (let i = 0; i < out[0].length && this.frames.length; i++) {
      const f = this.frames[0];
      for (let c = 0; c < out.length; c++) out[c][i] = f[c][this.offset];
      if (++this.offset === f[0].length) {
        this.offset = 0;
        this.frames.shift();
      }
    }
    return true;
  }
}
registerProcessor("player", Player);
