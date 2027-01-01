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
  const input = controls(el as HTMLElement, { ...defaults, pad: false }, (p) => sent.push(p));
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

test("unchanged pad refreshes at 50 ms while changes and rearming bypass the limit", () => {
  vi.stubGlobal("window", new EventTarget());
  vi.stubGlobal("document", new EventTarget());
  let tick: FrameRequestCallback;
  vi.stubGlobal("requestAnimationFrame", (cb: FrameRequestCallback) => {
    tick = cb;
    return 1;
  });
  vi.stubGlobal("cancelAnimationFrame", () => {});
  const reports: Uint8Array[] = [];
  const input = controls(
    new EventTarget() as HTMLElement,
    { ...defaults, pad: false, touch: true },
    (p) => {
      if (p[1] === 3) reports.push(p);
    },
  );
  try {
    input.arm();
    for (let t = 0; t <= 50; t += 10) tick!(t);
    expect(reports).toHaveLength(2);
    input.button(0, true);
    input.button(0, false);
    input.release();
    input.arm();
    tick!(60);
    expect(reports.map((p) => p[13])).toEqual([0, 0, 1, 0, 0]);
    expect(reports.map((p) => p[4])).toEqual([1, 2, 3, 4, 5]);
  } finally {
    input.close();
    vi.unstubAllGlobals();
  }
});

test("keyboard-only play does not need animation ticks or a stream of neutral reports", () => {
  vi.useFakeTimers();
  vi.stubGlobal("window", new EventTarget());
  vi.stubGlobal("document", new EventTarget());
  const raf = vi.fn(() => 1);
  vi.stubGlobal("requestAnimationFrame", raf);
  vi.stubGlobal("cancelAnimationFrame", () => {});
  vi.stubGlobal("navigator", { getGamepads: () => [] });
  const sent: Uint8Array[] = [];
  const input = controls(new EventTarget() as HTMLElement, { ...defaults }, (p) => sent.push(p));
  try {
    input.arm();
    vi.advanceTimersByTime(200);
    expect(raf).not.toHaveBeenCalled();
    expect(sent.map((p) => p[1])).toEqual([1, 1, 1]);
    input.touch(true);
    expect(raf).toHaveBeenCalledOnce();
    input.button(0, true);
    input.touch(false);
    expect(sent.slice(-2).map((p) => p[13])).toEqual([1, 0]);
  } finally {
    input.close();
    vi.useRealTimers();
    vi.unstubAllGlobals();
  }
});

test("pad polls without animation frames and stops rumble on blur", () => {
  vi.useFakeTimers();
  vi.stubGlobal("window", new EventTarget());
  vi.stubGlobal("document", new EventTarget());
  vi.stubGlobal("requestAnimationFrame", () => 1);
  vi.stubGlobal("cancelAnimationFrame", () => {});
  const playEffect = vi.fn(async () => "complete"),
    reset = vi.fn(async () => "complete");
  const pad = {
    axes: [0, 0, 0, 0],
    buttons: [{ value: 0 }],
    vibrationActuator: { playEffect, reset },
  };
  vi.stubGlobal("navigator", { getGamepads: () => [pad] });
  const sent: Uint8Array[] = [];
  const input = controls(new EventTarget() as HTMLElement, { ...defaults }, (p) => sent.push(p));
  try {
    input.arm();
    pad.buttons[0].value = 1;
    vi.advanceTimersByTime(5);
    expect(sent.at(-1)?.[13]).toBe(1);
    input.rumble(255);
    expect(playEffect).toHaveBeenCalledWith("dual-rumble", {
      duration: 300,
      strongMagnitude: 1,
      weakMagnitude: 0,
    });
    window.dispatchEvent(new Event("blur"));
    vi.advanceTimersByTime(120);
    expect(reset).toHaveBeenCalledOnce();
    expect(sent.map((p) => p[1])).toEqual([1, 3, 0]);
  } finally {
    input.close();
    vi.useRealTimers();
    vi.unstubAllGlobals();
  }
});
