import playerSource from "./player.js?raw";
import { Samples, VideoPath } from "./video";
import { packet, selectedIceRoute, wssRenderer, type Settings } from "./model";
import { renderer } from "./render";
import { controls } from "./input";
export class IceUnavailable extends Error {}
export class WorkerLost extends Error {}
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
type Stage = { Count: number; P50: number; P95: number; P99: number };
type HostStages = Record<"grab" | "encode" | "read" | "send", Stage | null>;
export type Stats = Record<string, string | number | boolean | HostStages | null | undefined> & {
  hostMs?: HostStages;
};
export class Stream {
  private ac = new AbortController();
  private sockets: WebSocket[] = [];
  private pc?: RTCPeerConnection;
  private path?: VideoPath;
  private paint = new Samples();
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
      const before = performance.now();
      if (this.screen!.draw(frame)) {
        const elapsed = performance.now() - before;
        this.paint.add(elapsed);
        if (this.adaptive) {
          this.slowDraws = Math.max(
            0,
            this.slowDraws + (elapsed + wait > 500 / this.s.fps ? 1 : -1),
          );
          if (this.slowDraws >= 6) this.display("Worker");
        }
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
  private disconnectedAt?: number;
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
  private workerOwnsSocket = false;
  private offscreen = false;
  private version = 0;
  private pending = 0;
  private adaptive = false;
  private slowDraws = 0;
  private stopWorker() {
    this.worker?.terminate();
    this.worker = undefined;
    this.workerOwnsSocket = this.offscreen = false;
    this.pending = 0;
  }
  private videoWorker() {
    if (this.worker) return this.worker;
    const worker = (this.worker = new Worker(new URL("./decode-worker.ts", import.meta.url), {
      type: "module",
    }));
    worker.onerror = () => {
      if (this.worker !== worker) return;
      if (this.workerOwnsSocket) {
        // A crashed worker also loses its socket. The spent ticket cannot be reused.
        this.fail(new WorkerLost("映像 Worker が終了しました"));
      } else {
        this.display("Canvas2D");
        this.requestKey();
      }
    };
    worker.onmessage = ({ data }) => {
      if (this.worker !== worker) return;
      if (data.closed) return this.error("接続切断 video");
      if (data.buffer) {
        this.bytes += data.buffer.byteLength;
        if (!this.offscreen && data.version === this.version)
          this.decode(data.buffer, data.generation);
        worker.postMessage({ received: true, version: data.version });
        return;
      }
      if (data.bytes) this.bytes += data.bytes;
      if (data.key) return this.requestKey();
      if (data.version !== this.version) return;
      if (data.ack) this.pending--;
      if (data.failed) {
        this.display(this.info.renderer === "Worker WebGPU" ? "Worker" : "Canvas2D");
        this.requestKey();
        return;
      }
      if (data.initialized && this.frames) this.requestKey();
      if (data.stats) Object.assign(this.info, data.stats);
      if (data.pts !== undefined) {
        this.videoPts = data.pts;
        this.info.workerDrawMs = data.draw;
        this.info.drawSamples = ++this.drawCount;
        this.shown();
      }
    };
    return worker;
  }
  display(choice: string) {
    if (this.s.mode !== "WSS") return;
    this.info.rendererVersion = ++this.version;
    this.adaptive = choice === "負荷に応じて切替" && !this.s.stable;
    choice = wssRenderer(choice, this.s.stable);
    this.slowDraws = 0;
    this.screen?.close();
    this.screen = undefined;
    this.pending = 0;
    const useWorker = choice === "Worker" || choice === "WebGPU";
    if (useWorker) {
      this.path?.close();
      this.path = undefined;
      cancelAnimationFrame(this.raf);
      this.raf = 0;
      this.latest?.close();
      this.latest = undefined;
      try {
        const canvas = document.createElement("canvas");
        const surface = canvas.transferControlToOffscreen();
        const worker = this.videoWorker();
        worker.postMessage(
          { surface, settings: this.s, version: this.version, useGPU: choice === "WebGPU" },
          [surface],
        );
        this.el.replaceChildren(canvas);
        this.offscreen = true;
        this.info.renderer = choice === "WebGPU" ? "Worker WebGPU" : "Worker Canvas2D";
        return;
      } catch {
        choice = "Canvas2D";
      }
    }
    if (this.workerOwnsSocket) {
      // Keep the authenticated socket when changing renderers during playback.
      this.worker!.postMessage({ relay: true, version: this.version });
      this.requestKey();
    } else this.stopWorker();
    this.offscreen = false;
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
    this.info.presentedVersion = this.version;
    if (!this.frames++) {
      this.firstFrame = this.last;
      this.ready();
    }
  }
  private playout(receiver: RTCRtpReceiver, ms: number) {
    if (this.s.stable) return;
    try {
      if ("jitterBufferTarget" in receiver) receiver.jitterBufferTarget = ms;
      else if ("playoutDelayHint" in receiver)
        (receiver as { playoutDelayHint: number }).playoutDelayHint = ms / 1000;
      else return;
      this.info[receiver.track.kind + "TargetMs"] = ms;
    } catch {
      // Hints are optional and the browser retains final control of playout.
    }
  }
  private async rtc(ice: RTCIceServer[], autoTransport: boolean) {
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
      this.playout(e.receiver, 0);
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
    const connectionChanged = () => {
      if (this.ac.signal.aborted) return;
      if (pc.iceConnectionState === "failed")
        this.fail(new IceUnavailable("WebRTC の通信経路が確立できません"));
      else if (pc.connectionState === "failed") this.error("WebRTC 接続失敗");
      if (autoTransport && pc.iceConnectionState === "disconnected")
        this.disconnectedAt ??= performance.now();
      else this.disconnectedAt = undefined;
    };
    pc.onconnectionstatechange = pc.oniceconnectionstatechange = connectionChanged;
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
    const node = (this.node = new AudioWorkletNode(ctx, "player", {
      outputChannelCount: [2],
      processorOptions: { stable: this.s.stable },
    }));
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
  private lastKeyRequest = -Infinity;
  private requestKey() {
    const now = performance.now();
    if (now - this.lastKeyRequest < (this.s.stable ? 200 : 100)) return;
    this.lastKeyRequest = now;
    this.message({ key: true });
  }
  private decode(data: ArrayBuffer, generation: number) {
    this.path ??= new VideoPath(
      this.s,
      (f, current) => {
        this.videoPts = f.timestamp;
        if (this.latest) {
          this.latest.close();
          this.info.drops = Number(this.info.drops) + 1;
        }
        this.latest = f;
        this.decodedAt = performance.now();
        if (!this.s.stable && (this.frames === 0 || current)) {
          if (this.raf) cancelAnimationFrame(this.raf);
          this.drawLatest();
        } else if (!this.raf) this.raf = requestAnimationFrame(this.drawLatest);
      },
      () => this.requestKey(),
      this.error,
    );
    this.path.push(data, generation);
  }
  async start(ice: RTCIceServer[], ctx?: AudioContext, wayland = false, autoTransport = false) {
    const s = this.s;
    if (s.mode === "WSS" && !("VideoDecoder" in window)) throw Error("WebCodecs 非対応");
    const offer = s.mode === "RTC" ? await this.rtc(ice, autoTransport) : null;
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
    const { tickets, generation, settings } = await post(
      "start",
      {
        ...s,
        adaptiveResolution: s.auto && s.adaptiveResolution && !wayland,
        shortAudio: !s.stable,
      },
      this.ac.signal,
    );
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
    if (tickets.video && this.offscreen) {
      this.workerOwnsSocket = true;
      this.worker!.postMessage({ open: { ticket: tickets.video, generation } });
      this.info.videoReceive = "Worker";
    } else if (tickets.video) {
      this.info.videoReceive = "Main";
      this.socket("video", tickets.video).onmessage = (e) => {
        this.bytes += e.data.byteLength;
        if (this.worker && this.offscreen) {
          if (this.pending >= 8) {
            this.display("Canvas2D");
            this.requestKey();
            return;
          }
          this.pending++;
          this.worker.postMessage({ buffer: e.data, generation, version: this.version }, [e.data]);
          return;
        }
        this.decode(e.data, generation);
      };
    }
    if (tickets.audio)
      this.socket("audio", tickets.audio).onmessage = (e) => {
        this.bytes += e.data.byteLength;
        if (this.sound?.state === "configured" && this.sound.decodeQueueSize < 5)
          this.sound.decode(new EncodedAudioChunk(packet(e.data, generation, 2)));
      };
    let prev = 0,
      sampledAt = performance.now(),
      total = 0,
      received = 0,
      lost = 0,
      bufferedSeconds = 0,
      emitted = 0,
      decoded = 0,
      decodeSeconds = 0,
      clean = 0;
    const rtcDecode = new Samples();
    this.last = performance.now();
    this.timer = window.setInterval(async () => {
      if (this.disconnectedAt !== undefined && performance.now() - this.disconnectedAt >= 3000) {
        this.fail(new IceUnavailable("WebRTC の通信経路が切断されました"));
        return;
      }
      if (this.lastPong && performance.now() - this.lastPong > 5500) {
        this.error("制御接続が応答しません");
        return;
      }
      if (
        performance.now() - this.last >
        (wayland && !this.frames ? Math.max(60, s.timeout) : s.timeout) * 1000
      ) {
        const ice = this.pc?.iceConnectionState;
        if (autoTransport && this.pc && ice !== "connected" && ice !== "completed")
          this.fail(new IceUnavailable("WebRTC の通信経路が応答しません"));
        else this.error("映像タイムアウト");
        return;
      }
      if (this.pc) {
        const report = await this.pc.getStats().catch(() => undefined);
        if (this.ac.signal.aborted) return;
        this.info.ice = this.pc.iceConnectionState;
        this.info.state = this.pc.connectionState;
        this.info.signaling = this.pc.signalingState;
        this.info.candidates = this.pc.localDescription?.sdp.match(/a=candidate:/g)?.length ?? 0;
        this.info.remote = this.pc.remoteDescription?.sdp.match(/a=candidate:/g)?.length ?? 0;
        if (report) this.bytes = 0;
        this.info.route = (report && selectedIceRoute(report)) ?? "N/A";
        report?.forEach((r) => {
          if (r.type === "inbound-rtp") {
            this.bytes += r.bytesReceived;
            if (r.kind === "video") {
              this.info.loss = Math.round(
                (100 * Math.max(0, r.packetsLost - lost)) /
                  Math.max(1, r.packetsReceived - received + r.packetsLost - lost),
              );
              received = r.packetsReceived;
              lost = r.packetsLost;
              if (r.jitterBufferEmittedCount > emitted && Number.isFinite(r.jitterBufferDelay)) {
                this.info.jitterBufferMs =
                  (1000 * (r.jitterBufferDelay - bufferedSeconds)) /
                  (r.jitterBufferEmittedCount - emitted);
                bufferedSeconds = r.jitterBufferDelay;
                emitted = r.jitterBufferEmittedCount;
              }
              this.info.jitter = (r.jitter ?? 0) * 1000;
              this.info.drops = r.framesDropped;
              if (r.framesDecoded > decoded && Number.isFinite(r.totalDecodeTime)) {
                this.info.decode =
                  (1000 * (r.totalDecodeTime - decodeSeconds)) / (r.framesDecoded - decoded);
                rtcDecode.add(this.info.decode);
                Object.assign(this.info, rtcDecode.stats("rtcIntervalDecode"));
                decoded = r.framesDecoded;
                decodeSeconds = r.totalDecodeTime;
              }
              const rough = Number(this.info.jitter) > 25 || Number(this.info.loss) > 3;
              clean = rough ? 0 : clean + 1;
              if (rough || clean === 5)
                for (const rec of this.pc!.getReceivers()) {
                  this.playout(rec, rough ? (rec.track.kind === "audio" ? 20 : 10) : 0);
                }
              this.info.profile = report.get(r.codecId)?.mimeType ?? "N/A";
            }
          }
        });
      }
      this.worker?.postMessage({ sample: true });
      if (this.path) Object.assign(this.info, this.path.stats(), this.paint.stats("draw"));
      const now = performance.now();
      const interval = Math.max(0.001, (now - sampledAt) / 1000);
      sampledAt = now;
      const mbps = (Math.max(0, this.bytes - total) * 8) / 1e6 / interval;
      Object.assign(this.info, {
        renderFPS: Math.round(((this.frames - prev) * 10) / interval) / 10,
        meanRenderFPS:
          this.frames > 1
            ? Math.round((10000 * (this.frames - 1)) / Math.max(1, this.last - this.firstFrame)) /
              10
            : 0,
        bytes: this.bytes,
        receiveMbps: mbps,
        GBhour: mbps * 0.45,
        GBmonth: mbps * 0.45 * 720,
        inputHz: Math.round(this.sent / interval),
        pad: this.input?.connected ?? false,
        armed: this.input?.enabled ?? false,
        queue: this.info.queue ?? 0,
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
        jitter: Math.round(Number(this.info.jitter) || 0),
        decode: Math.round(Number(this.info.decodeP50Ms ?? this.info.decode) || 0),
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
    this.path?.close();
    if (this.sound && this.sound.state !== "closed") this.sound.close();
    this.node?.disconnect();
    this.gain?.disconnect();
    this.screen?.close();
    this.el.replaceChildren();
  }
}
