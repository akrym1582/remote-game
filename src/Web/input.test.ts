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

test("low latency sends leading motion immediately and cancels trailing motion on release", () => {
  vi.useFakeTimers();
  vi.stubGlobal("window", new EventTarget());
  vi.stubGlobal("document", new EventTarget());
  vi.stubGlobal("requestAnimationFrame", () => 1);
  vi.stubGlobal("cancelAnimationFrame", () => {});
  const el = Object.assign(new EventTarget(), {
    getBoundingClientRect: () => ({ x: 0, y: 0, width: 160, height: 90 }),
  });
  const sent: Uint8Array[] = [];
  const input = controls(el as HTMLElement, { ...defaults }, (p) => sent.push(p));
  const move = (clientX: number) =>
    el.dispatchEvent(Object.assign(new Event("pointermove"), { clientX, clientY: 45 }));
  try {
    input.arm();
    move(0);
    move(80);
    move(160);
    expect(sent.map((p) => p[1])).toEqual([1, 6]);
    vi.advanceTimersByTime(5);
    expect(new DataView(sent[2].buffer).getUint16(3, true)).toBe(65535);
    move(40);
    input.release();
    vi.advanceTimersByTime(10);
    expect(sent.map((p) => p[1])).toEqual([1, 6, 6, 0]);
  } finally {
    input.close();
    vi.useRealTimers();
    vi.unstubAllGlobals();
  }
});
