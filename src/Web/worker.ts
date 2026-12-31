import { webgl } from "./gl";
let draw: (f: VideoFrame) => void;
let surface: OffscreenCanvas;
self.onmessage = ({ data }: { data: OffscreenCanvas | VideoFrame }) => {
  if (data instanceof OffscreenCanvas) {
    surface = data;
    draw = webgl(surface);
    return;
  }
  try {
    if (surface.width !== data.displayWidth || surface.height !== data.displayHeight) {
      surface.width = data.displayWidth;
      surface.height = data.displayHeight;
    }
    draw(data);
    self.postMessage("done");
  } finally {
    data.close();
  }
};
