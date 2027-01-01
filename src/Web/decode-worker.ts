import { gpuRenderer } from "./gpu";
import { Samples, VideoPath } from "./video";
import type { Settings } from "./model";

let path: VideoPath | undefined;
let gpu: Awaited<ReturnType<typeof gpuRenderer>> | undefined;
let version = 0;
let socket: WebSocket | undefined;
let relay = false;
let awaitingMain = 0;
let awaitKey = false;
let relayDrops = 0;
let bytes = 0;
let dropped = 0;
let lastKey = -Infinity;
let paint = new Samples();

function release() {
  gpu?.close();
  gpu = undefined;
  path?.close();
  path = undefined;
}
function request() {
  const now = performance.now();
  if (now - lastKey < 200) return;
  lastKey = now;
  self.postMessage({ key: true });
}
function receive(buffer: ArrayBuffer, generation: number) {
  if (relay) {
    if (
      awaitingMain >= 3 ||
      (awaitKey && new Uint8Array(buffer, 0, Math.min(3, buffer.byteLength))[2] !== 1)
    ) {
      awaitKey = true;
      relayDrops++;
      bytes += buffer.byteLength;
      request();
      return;
    }
    awaitKey = false;
    awaitingMain++;
    self.postMessage({ buffer, generation, version }, { transfer: [buffer] });
    return;
  }
  if (socket) bytes += buffer.byteLength;
  if (path) path.push(buffer, generation);
}

async function setup(canvas: OffscreenCanvas, s: Settings, useGPU: boolean, id: number) {
  let lastDraw = -Infinity;
  const failed = () => {
    if (id !== version || relay) return;
    relay = true;
    release();
    self.postMessage({ failed: true, version: id });
  };
  try {
    let draw: (frame: VideoFrame) => boolean | void;
    if (useGPU) {
      const device = await gpuRenderer(canvas, failed);
      if (id !== version || relay) return device.close();
      gpu = device;
      draw = device.draw;
    } else {
      const ctx = canvas.getContext("2d", { alpha: false, desynchronized: true });
      if (!ctx || typeof VideoDecoder === "undefined") throw Error();
      draw = (f) => ctx.drawImage(f, 0, 0);
    }
    path = new VideoPath(
      s,
      (frame, current) => {
        try {
          const now = performance.now();
          if (!current && now - lastDraw < 1000 / s.fps) {
            dropped++;
            return;
          }
          if (canvas.width !== frame.displayWidth || canvas.height !== frame.displayHeight) {
            canvas.width = frame.displayWidth;
            canvas.height = frame.displayHeight;
          }
          if (draw(frame) === false) {
            dropped++;
            return;
          }
          const elapsed = performance.now() - now;
          lastDraw = now;
          paint.add(elapsed);
          self.postMessage({ pts: frame.timestamp, version: id, draw: elapsed });
        } catch {
          failed();
        } finally {
          frame.close();
        }
      },
      request,
      failed,
    );
    self.postMessage({ initialized: true, version: id });
    if (socket) request();
  } catch {
    failed();
  }
}

self.onmessage = ({ data }) => {
  if (data.open) {
    if (socket) return;
    const { ticket, generation } = data.open;
    // Same-origin, same session cookie and exactly one short-lived video ticket.
    // The worker never receives the control ticket or login credentials.
    const ws = (socket = new WebSocket("wss://" + self.location.host + "/api/ws/video"));
    ws.binaryType = "arraybuffer";
    ws.onopen = () => ws.send(ticket);
    ws.onclose = () => self.postMessage({ closed: true });
    ws.onmessage = (e) => receive(e.data, generation);
  } else if (data.surface || data.relay) {
    version = data.version;
    relay = !!data.relay;
    awaitingMain = 0;
    awaitKey = false;
    release();
    paint = new Samples();
    dropped = 0;
    if (!relay) void setup(data.surface, data.settings, data.useGPU, version);
  } else if (data.received) {
    if (version === data.version && awaitingMain > 0) awaitingMain--;
  } else if (data.buffer) {
    if (data.version === version && !relay) receive(data.buffer, data.generation);
    self.postMessage({ ack: true, version: data.version });
  } else if (data.sample) {
    self.postMessage({
      version,
      bytes,
      stats: path
        ? { ...path.stats(), ...paint.stats("draw"), drops: dropped, relayDrops }
        : { relayDrops },
    });
    bytes = 0;
  }
};
