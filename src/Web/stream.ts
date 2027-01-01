import playerSource from "./player.js?raw";
import { codecName, packet, type Settings } from "./model";
import { renderer } from "./render";
import { controls } from "./input";
export class Denied extends Error {}
export async function post(path: string, body: unknown = {}, signal?: AbortSignal) {
  const r = await fetch("/api/" + path, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(body),
    signal: signal
      ? AbortSignal.any([signal, AbortSignal.timeout(6000)])
      : AbortSignal.timeout(10000),
  });
  if (r.status >= 500 || r.status === 408) throw Error("ホスト一時応答エラー " + r.status);
  if (!r.ok)
    throw new Denied(
      (
        {
          401: "認証失敗・期限切れ",
          409: "別端末が操作中",
          403: "接続元が無効",
          429: "試行上限。1 分後に再試行",
        } as Record<number, string>
      )[r.status] ?? "設定拒否 " + r.status,
    );
  return path === "logout" ? null : r.json();
}
export type Stats = Record<string, string | number | boolean>;
export class Stream {
  private ac = new AbortController();
  private sockets: WebSocket[] = [];
  private pc?: RTCPeerConnection;
  private decoder?: VideoDecoder;
  private sound?: AudioDecoder;
  private node?: AudioWorkletNode;
  private screen?: ReturnType<typeof renderer>;
  private latest?: VideoFrame;
  private raf = 0;
  private decodedAt = 0;
  private drawWait = 0;
  private drawCount = 0;
  private drawLatest = () => {
    this.raf = 0;
    const frame = this.latest;
    this.latest = undefined;
    if (!frame) return;
    const wait = performance.now() - this.decodedAt;
    try {
      if (this.screen!.draw(frame)) {
        this.drawWait += wait;
        this.info.drawWaitMs = this.drawWait / ++this.drawCount;
        this.info.drawSamples = this.drawCount;
      } else this.info.drops = Number(this.info.drops) + 1;
    } catch {
      this.error("描画失敗");
    } finally {
      frame.close();
    }
  };
  private timer = 0;
  private frames = 0;
  private firstFrame = 0;
  get stablePlayback() {
    return this.frames > 1 && this.last - this.firstFrame >= 5000;
  }
  private videoPts = 0;
  private bytes = 0;
  private sent = 0;
  private last = performance.now();
  private lastPong = 0;
  private info: Stats = {
    decode: "N/A",
    loss: "N/A",
    gpu: "N/A",
    route: "N/A",
    audio: "OFF",
    rtt: 0,
    drops: 0,
  };
  private video = document.createElement("video");
  private dc?: RTCDataChannel;
  private control?: WebSocket;
  private gain?: GainNode;
  input?: ReturnType<typeof controls>;
  constructor(
    private el: HTMLElement,
    private s: Settings,
    private stats: (v: Stats) => void,
    private fail: (e: Error) => void,
    private ready: () => void,
  ) {}
  private send = (p: Uint8Array) => {
    if (p[1] === 3 && this.dc?.readyState === "open") {
      if (this.dc.bufferedAmount < 1024) {
        this.dc.send(p.slice());
        this.sent++;
      }
      return;
    }
    if (this.control?.readyState === 1) {
      if (this.control.bufferedAmount > 4096) {
        if (p[1] === 3 || p[1] === 6) return;
        this.error("入力滞留");
        return;
      }
      this.control.send(p.slice());
      this.sent++;
    }
  };
  private error = (reason: string) => {
    if (!this.ac.signal.aborted) this.fail(Error(reason));
  };
  private message = (obj: unknown) => {
    if (this.control?.readyState === 1) this.control.send(JSON.stringify(obj));
  };
  private socket(role: string, ticket: string) {
    const ws = new WebSocket("wss://" + location.host + "/api/ws/" + role);
    this.sockets.push(ws);
    ws.binaryType = "arraybuffer";
    ws.onclose = () => this.error("接続切断 " + role);
    ws.onopen = () => ws.send(ticket);
    return ws;
  }
  private worker?: Worker;
  private pending = 0;
  private workerQueue = 0;
  private stopWorker() {
    this.worker?.terminate();
    this.worker = undefined;
    this.pending = this.workerQueue = 0;
  }
  display(choice: string) {
    if (this.s.mode !== "WSS") return;
    this.screen?.close();
    this.screen = undefined;
    this.stopWorker();
    if (choice === "Worker" && !this.s.stable) {
      this.decoder?.close();
      this.decoder = undefined;
      this.times.clear();
      cancelAnimationFrame(this.raf);
      this.raf = 0;
      this.latest?.close();
      this.latest = undefined;
      try {
        const canvas = document.createElement("canvas");
        const surface = canvas.transferControlToOffscreen();
        const worker = (this.worker = new Worker(new URL("./decode-worker.ts", import.meta.url), {
          type: "module",
        }));
        const fallback = () => {
          if (this.worker !== worker) return;
          this.display("Canvas2D");
          this.requestKey();
        };
        worker.onerror = fallback;
        worker.onmessage = ({ data }) => {
          if (this.worker !== worker) return;
          if (data.failed) return fallback();
          if (data.ack) {
            this.pending--;
            this.workerQueue = data.queue;
          }
          if (data.key) this.requestKey();
          if (data.profile) this.info.profile = data.profile;
          if (data.drop) this.info.drops = Number(this.info.drops) + 1;
          if (data.pts !== undefined) {
            this.videoPts = data.pts;
            this.info.decode = data.decode;
            this.info.workerDrawMs = data.draw;
            this.info.drawSamples = ++this.drawCount;
            this.shown();
          }
        };
        worker.postMessage({ surface, codec: this.s.codec, height: this.s.height }, [surface]);
        this.el.replaceChildren(canvas);
        this.info.renderer = "Worker Canvas2D";
        return;
      } catch {
        this.stopWorker();
        choice = "Canvas2D";
      }
    }
    this.screen = renderer(
      this.el,
      choice,
      !this.s.stable,
      (r) => {
        this.info.renderer = r;
      },
      () => this.shown(),
    );
  }
  volume(v: number) {
    this.video.volume = v / 100;
    if (this.gain) this.gain.gain.value = v / 100;
    if (this.video.muted && v > 0) {
      this.video.muted = false;
      void this.video.play().catch(() => {
        this.video.muted = true;
      });
    }
  }
  private shown() {
    this.last = performance.now();
    if (!this.frames++) {
      this.firstFrame = this.last;
      this.ready();
    }
  }
  private async rtc(ice: RTCIceServer[]) {
    const pc = (this.pc = new RTCPeerConnection({ iceServers: ice }));
    const t = pc.addTransceiver("video", { direction: "recvonly" });
    const codecs = RTCRtpReceiver.getCapabilities("video")?.codecs.filter(
      (c) =>
        c.mimeType.toUpperCase() === "VIDEO/" + this.s.codec &&
        !c.sdpFmtpLine?.includes("packetization-mode=0"),
    );
    if (!codecs?.length) throw Error("RTC コーデック非対応");
    t.setCodecPreferences(codecs);
    if (this.s.audio) pc.addTransceiver("audio", { direction: "recvonly" });
    this.dc = pc.createDataChannel("pad", { ordered: false, maxRetransmits: 0 });
    const v = this.video,
      stream = new MediaStream();
    v.autoplay = true;
    v.playsInline = true;
    v.srcObject = stream;
    this.el.replaceChildren(v);
    this.info.renderer = "video compositor";
    pc.ontrack = (e) => {
      if (!this.s.stable && e.track.kind === "video" && "jitterBufferTarget" in e.receiver) {
        try {
          e.receiver.jitterBufferTarget = 0;
        } catch {
          // Some browsers expose the hint but reject changes.
        }
      }
      stream.addTrack(e.track);
      if (e.track.kind === "audio") this.info.audio = "Opus";
      v.play().catch(() => {
        v.muted = true;
        this.info.audio = "再生許可が必要";
        void v.play();
      });
    };
    const frame = () => {
      if (this.ac.signal.aborted) return;
      this.shown();
      v.requestVideoFrameCallback(frame);
    };
    v.requestVideoFrameCallback(frame);
    pc.onconnectionstatechange = () => {
      if (pc.connectionState === "failed") this.error("ICE 失敗");
    };
    await pc.setLocalDescription(await pc.createOffer());
    if (pc.iceGatheringState !== "complete")
      await new Promise<void>((resolve) => {
        const id = setTimeout(resolve, 4000);
        pc.onicegatheringstatechange = () => {
          if (pc.iceGatheringState === "complete") {
            clearTimeout(id);
            resolve();
          }
        };
      });
    return pc.localDescription;
  }
  private async audio(ctx: AudioContext) {
    if (!("AudioDecoder" in window)) throw Error();
    const moduleUrl = URL.createObjectURL(new Blob([playerSource], { type: "text/javascript" }));
    try {
      await ctx.audioWorklet.addModule(moduleUrl);
    } finally {
      URL.revokeObjectURL(moduleUrl);
    }
    if (this.ac.signal.aborted) return;
    const node = (this.node = new AudioWorkletNode(ctx, "player", { outputChannelCount: [2] }));
    node.port.onmessage = (e) => Object.assign(this.info, e.data);
    this.gain = ctx.createGain();
    node.connect(this.gain).connect(ctx.destination);
    this.sound = new AudioDecoder({
      error: () => {
        this.info.audio = "復号失敗";
      },
      output: (f) => {
        try {
          const planes = [0, 1].map((planeIndex) => {
            const data = new Float32Array(f.numberOfFrames);
            f.copyTo(data, { planeIndex, format: "f32-planar" });
            return data;
          });
          this.info.audioFrames = Number(this.info.audioFrames ?? 0) + 1;
          if (this.videoPts) {
            const delta = (f.timestamp - this.videoPts) / 1000;
            this.info.avDeltaMs = delta;
            if (delta < -150) return;
          }
          node.port.postMessage(
            planes,
            planes.map((p) => p.buffer),
          );
        } finally {
          f.close();
        }
      },
    });
    this.sound.configure({ codec: "opus", sampleRate: 48000, numberOfChannels: 2 });
    this.info.audio = "Opus";
  }
  private configuring = false;
  private skipped = false;
  private times = new Map<number, number>();
  private needKey = true;
  private submittedPts = -1;
  private lastKeyRequest = -Infinity;
  private requestKey() {
    const now = performance.now();
    if (now - this.lastKeyRequest < 200) return;
    this.lastKeyRequest = now;
    this.message({ key: true });
  }
  private async decode(data: ArrayBuffer, g: number) {
    const chunk = packet(data, g, 1);
    if (this.configuring) {
      this.skipped = true;
      return;
    }
    // A short burst can be drained without breaking inter-frame references.
    // If we do need to restart, use an arriving keyframe immediately.
    const queueLimit = this.s.stable ? 6 : Math.ceil(this.s.fps / 10);
    if (this.decoder && this.decoder.decodeQueueSize > queueLimit) {
      this.decoder.close();
      this.decoder = undefined;
      this.times.clear();
      this.needKey = true;
      this.info.decoderResets = Number(this.info.decoderResets ?? 0) + 1;
    }
    if (!this.decoder) {
      if (chunk.type !== "key") {
        this.requestKey();
        return;
      }
      this.configuring = true;
      const codec = codecName(this.s.codec, chunk.data);
      const config: VideoDecoderConfig = {
        codec,
        codedHeight: this.s.height,
        codedWidth: (this.s.height * 16) / 9,
        optimizeForLatency: true,
        hardwareAcceleration: "prefer-hardware",
      };
      if (!(await VideoDecoder.isConfigSupported(config)).supported) {
        config.hardwareAcceleration = "no-preference";
        if (!(await VideoDecoder.isConfigSupported(config)).supported)
          throw Error(codec + " 非対応");
      }
      if (this.ac.signal.aborted || this.worker) {
        this.configuring = false;
        return;
      }
      this.info.profile = codec;
      this.decoder = new VideoDecoder({
        error: () => this.error("復号失敗 " + codec),
        output: (f) => {
          this.videoPts = f.timestamp;
          this.info.decode = performance.now() - (this.times.get(f.timestamp) ?? performance.now());
          this.times.delete(f.timestamp);
          if (this.latest) {
            this.latest.close();
            this.info.drops = Number(this.info.drops) + 1;
          }
          this.latest = f;
          this.decodedAt = performance.now();
          // Draw immediately when caught up. During bursts keep just one frame
          // and present it on the next refresh if decoding stalls.
          if (!this.s.stable && (this.frames === 0 || f.timestamp >= this.submittedPts)) {
            if (this.raf) cancelAnimationFrame(this.raf);
            this.drawLatest();
          } else if (!this.raf) this.raf = requestAnimationFrame(this.drawLatest);
        },
      });
      this.decoder.configure(config);
      this.configuring = false;
    }
    if (this.needKey && chunk.type !== "key") return;
    this.needKey = false;
    if (this.times.size >= 16) this.times.clear();
    this.submittedPts = chunk.timestamp;
    this.times.set(chunk.timestamp, performance.now());
    this.decoder.decode(new EncodedVideoChunk(chunk));
    if (this.skipped) {
      this.needKey = true;
      this.skipped = false;
      this.requestKey();
    }
  }
  async start(ice: RTCIceServer[], ctx?: AudioContext, wayland = false) {
    const s = this.s;
    if (s.mode === "WSS" && !("VideoDecoder" in window)) throw Error("WebCodecs 非対応");
    const offer = s.mode === "RTC" ? await this.rtc(ice) : null;
    if (this.ac.signal.aborted) return;
    if (s.mode === "WSS") {
      this.display(s.renderer);
      if (s.audio && ctx) {
        try {
          await this.audio(ctx);
        } catch (e) {
          this.info.audio = "非対応 " + (e instanceof Error ? e.name : "N/A");
        }
      }
    }
    this.volume(s.volume);
    if (this.ac.signal.aborted) return;
    const { tickets, generation, settings } = await post("start", s, this.ac.signal);
    if (this.ac.signal.aborted) return;
    Object.assign(this.info, settings, { generation, audio: this.info.audio });
    const c = (this.control = this.socket("control", tickets.control));
    c.onopen = () => {
      c.send(tickets.control);
      if (offer) c.send(JSON.stringify(offer));
    };
    c.onmessage = (e) => {
      const msg = JSON.parse(e.data);
      if (msg.error) this.error(msg.error);
      if (msg.ready) {
        this.lastPong = performance.now();
        this.info.hid = msg.hid;
        if (msg.padBackend) this.info.padBackend = msg.padBackend;
        this.input = controls(this.el, s, this.send);
      }
      if (msg.rumble !== undefined) this.input?.rumble(msg.rumble);
      if (msg.audioError) this.info.audio = "出力デバイスを確認";
      if (msg.answer)
        this.pc!.setRemoteDescription(msg.answer).catch(() => this.error("SDP 不一致"));
      if (msg.pong !== undefined) {
        this.lastPong = performance.now();
        Object.assign(this.info, msg, { rtt: Math.round(this.lastPong - msg.pong) });
      }
    };
    if (tickets.video)
      this.socket("video", tickets.video).onmessage = (e) => {
        this.bytes += e.data.byteLength;
        if (this.worker) {
          if (this.pending >= 8) {
            this.display("Canvas2D");
            this.requestKey();
            return;
          }
          this.pending++;
          this.worker.postMessage({ buffer: e.data, generation }, [e.data]);
          return;
        }
        this.decode(e.data, generation).catch((err) => this.error(err.message));
      };
    if (tickets.audio)
      this.socket("audio", tickets.audio).onmessage = (e) => {
        this.bytes += e.data.byteLength;
        if (this.sound?.state === "configured" && this.sound.decodeQueueSize < 5)
          this.sound.decode(new EncodedAudioChunk(packet(e.data, generation, 2)));
      };
    let prev = 0,
      total = 0,
      received = 0,
      lost = 0;
    this.last = performance.now();
    this.timer = window.setInterval(async () => {
      if (this.lastPong && performance.now() - this.lastPong > 5500) {
        this.error("制御接続が応答しません");
        return;
      }
      if (
        performance.now() - this.last >
        (wayland && !this.frames ? Math.max(60, s.timeout) : s.timeout) * 1000
      ) {
        this.error("映像タイムアウト");
        return;
      }
      if (this.pc) {
        const report = await this.pc.getStats();
        if (this.ac.signal.aborted) return;
        this.info.ice = this.pc.iceConnectionState;
        this.info.state = this.pc.connectionState;
        this.info.signaling = this.pc.signalingState;
        this.info.candidates = this.pc.localDescription?.sdp.match(/a=candidate:/g)?.length ?? 0;
        this.info.remote = this.pc.remoteDescription?.sdp.match(/a=candidate:/g)?.length ?? 0;
        this.bytes = 0;
        report.forEach((r) => {
          if (r.type === "inbound-rtp") {
            this.bytes += r.bytesReceived;
            if (r.kind === "video") {
              this.info.loss = Math.round(
                (100 * Math.max(0, r.packetsLost - lost)) /
                  Math.max(1, r.packetsReceived - received + r.packetsLost - lost),
              );
              received = r.packetsReceived;
              lost = r.packetsLost;
              if (r.jitterBufferEmittedCount && Number.isFinite(r.jitterBufferDelay))
                this.info.jitterBufferMs =
                  (1000 * r.jitterBufferDelay) / r.jitterBufferEmittedCount;
              this.info.jitter = r.jitter * 1000;
              this.info.drops = r.framesDropped;
              this.info.decode = r.framesDecoded
                ? (1000 * r.totalDecodeTime) / r.framesDecoded
                : "N/A";
              this.info.profile = report.get(r.codecId)?.mimeType ?? "N/A";
            }
          }
          if (r.type === "candidate-pair" && r.nominated)
            this.info.route = [r.localCandidateId, r.remoteCandidateId].some(
              (id) => report.get(id)?.candidateType === "relay",
            )
              ? "TURN"
              : "Direct";
        });
      }
      const mbps = ((this.bytes - total) * 8) / 1e6;
      Object.assign(this.info, {
        renderFPS: this.frames - prev,
        bytes: this.bytes,
        receiveMbps: mbps,
        GBhour: mbps * 0.45,
        GBmonth: mbps * 0.45 * 720,
        inputHz: this.sent,
        pad: this.input?.connected ?? false,
        armed: this.input?.enabled ?? false,
        queue: this.worker ? this.workerQueue : (this.decoder?.decodeQueueSize ?? 0),
      });
      prev = this.frames;
      total = this.bytes;
      this.sent = 0;
      this.stats({ ...this.info });
      this.message({
        ping: performance.now(),
        rtt: this.info.rtt,
        queue: this.info.queue,
        loss: Number(this.info.loss) || 0,
      });
    }, 1000);
  }
  close() {
    if (this.ac.signal.aborted) return;
    this.ac.abort();
    this.stopWorker();
    clearInterval(this.timer);
    this.input?.close();
    this.sockets.forEach((w) => {
      w.onmessage = null;
      w.close();
    });
    this.pc?.close();
    this.video.srcObject = null;
    cancelAnimationFrame(this.raf);
    this.latest?.close();
    if (this.decoder && this.decoder.state !== "closed") this.decoder.close();
    if (this.sound && this.sound.state !== "closed") this.sound.close();
    this.node?.disconnect();
    this.gain?.disconnect();
    this.screen?.close();
    this.el.replaceChildren();
  }
}
