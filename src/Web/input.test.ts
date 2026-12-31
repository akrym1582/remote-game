import { expect, test, vi } from "vite-plus/test";
import { controls } from "./input";
import { defaults } from "./model";

test("touch tap is sent before the next animation frame and never after release", () => {
  vi.stubGlobal("window", new EventTarget());
  vi.stubGlobal("document", new EventTarget());
  vi.stubGlobal("requestAnimationFrame", () => 1);
  vi.stubGlobal("cancelAnimationFrame", () => {});
  const sent: Uint8Array[] = [];
  const input = controls(
    new EventTarget() as HTMLElement,
    { ...defaults, relative: false, pad: false },
    (p) => sent.push(p),
  );
  try {
    input.button(0, true);
    expect(sent).toHaveLength(0);
    input.arm();
    input.button(0, true);
    input.button(0, true);
    input.button(0, false);
    expect(sent.map((p) => p[1])).toEqual([1, 3, 3]);
    expect(sent.slice(1).map((p) => p[13])).toEqual([1, 0]);
    input.release();
    input.button(0, true);
    expect(sent.map((p) => p[1])).toEqual([1, 3, 3, 0]);
  } finally {
    input.close();
    vi.unstubAllGlobals();
  }
});
