import { webgl } from "./gl";
export interface Renderer {
  draw(f: VideoFrame): boolean;
  close(): void;
}
export function renderer(
  parent: HTMLElement,
  choice: string,
  report: (s: string) => void,
  shown: () => void,
): Renderer {
  let canvas = document.createElement("canvas");
  parent.replaceChildren(canvas);
  let worker: Worker | undefined,
    busy = false,
    closed = false;
  let paint: (f: VideoFrame) => void;
  function fallback() {
    if (closed) return;
    worker?.terminate();
    worker = undefined;
    canvas = document.createElement("canvas");
    parent.replaceChildren(canvas);
    const ctx = canvas.getContext("2d")!;
    report("Canvas2D");
    paint = (f) => ctx.drawImage(f, 0, 0);
  }
  try {
    if (choice === "Canvas2D") fallback();
    else if (
      typeof Worker !== "undefined" &&
      typeof canvas.transferControlToOffscreen === "function"
    ) {
      worker = new Worker(new URL("./worker.ts", import.meta.url), { type: "module" });
      const surface = canvas.transferControlToOffscreen();
      worker.onerror = fallback;
      worker.onmessage = () => {
        busy = false;
        if (!closed) shown();
      };
      worker.postMessage(surface, [surface]);
      report("WebGL2 Worker");
    } else {
      paint = webgl(canvas);
      report("WebGL2");
    }
  } catch {
    fallback();
  }
  function resize(f: VideoFrame) {
    if (canvas.width !== f.displayWidth || canvas.height !== f.displayHeight) {
      canvas.width = f.displayWidth;
      canvas.height = f.displayHeight;
    }
  }
  return {
    draw(f) {
      if (worker) {
        if (busy) return false;
        busy = true;
        try {
          worker.postMessage(f, [f]);
          return true;
        } catch {
          fallback();
        }
      }
      resize(f);
      try {
        paint(f);
      } catch {
        fallback();
        resize(f);
        paint(f);
      }
      shown();
      return true;
    },
    close() {
      closed = true;
      worker?.terminate();
      canvas.remove();
    },
  };
}
