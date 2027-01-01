import type { Settings } from "./model";
const buttons = new Map<number, number>();
export const sticks = [0, 0, 0, 0];
export function controls(el: HTMLElement, s: Settings, send: (p: Uint8Array) => void) {
  const ac = new AbortController(),
    opts = { signal: ac.signal };
  let seq = 0,
    last = -100,
    poll = 0,
    enabled = false,
    connected = false;
  let motionTimer: ReturnType<typeof setTimeout> | undefined;
  let lastMotion = -Infinity;
  let lastPad: Uint8Array | undefined;
  const scratch = new Uint8Array(28),
    padView = new DataView(scratch.buffer);
  let padSentAt = -Infinity;
  const mapping = s.mapping.split(",").map(Number);
  let padTimer: ReturnType<typeof setInterval> | undefined;
  let motors: GamepadHapticActuator | undefined;
  function stopFeedback() {
    void motors?.reset?.().catch(() => {});
    motors = undefined;
  }
  function release() {
    cancelAnimationFrame(poll);
    poll = 0;
    clearInterval(padTimer);
    padTimer = undefined;
    stopFeedback();
    if (enabled) send(Uint8Array.of(1, 0));
    enabled = connected = false;
    clearTimeout(motionTimer);
    motionTimer = undefined;
    lastMotion = -Infinity;
    pos = undefined;
    lastPad = undefined;
    buttons.clear();
    sticks.fill(0);
    if (document.pointerLockElement) document.exitPointerLock();
  }
  function fastPoll() {
    if (!enabled || s.stable || !s.pad || padTimer !== undefined) return;
    padTimer = setInterval(() => {
      if (enabled) sendPad(performance.now());
    }, 4);
  }
  window.addEventListener("gamepadconnected", fastPoll, opts);
  function arm() {
    if (!enabled) {
      enabled = true;
      last = -100;
      if (s.stable || s.touch) poll = requestAnimationFrame(tick);
      if (s.pad && navigator.getGamepads?.().some(Boolean)) fastPoll();
      send(Uint8Array.of(1, 1));
    }
    if (s.relative && !document.pointerLockElement) el.requestPointerLock()?.catch(() => {});
  }
  function key(e: KeyboardEvent) {
    if (!enabled) return;
    if (e.code === "Escape") {
      release();
      return;
    }
    if (e.keyCode < 8 || e.keyCode > 222) return;
    e.preventDefault();
    if (!e.repeat) send(Uint8Array.of(1, 4, e.keyCode, +(e.type === "keydown")));
  }
  window.addEventListener("keydown", key, opts);
  window.addEventListener("keyup", key, opts);
  window.addEventListener("blur", release, opts);
  window.addEventListener("resize", release, opts);
  document.addEventListener("visibilitychange", release, opts);
  document.addEventListener(
    "pointerlockchange",
    () => {
      if (!document.pointerLockElement) release();
    },
    opts,
  );
  el.addEventListener("contextmenu", (e) => e.preventDefault(), opts);
  el.addEventListener(
    "pointerdown",
    (e) => {
      arm();
      el.setPointerCapture(e.pointerId);
      move(e);
      flushMotion();
      if (e.button < 3) send(Uint8Array.of(1, 5, e.button, 1));
    },
    opts,
  );
  el.addEventListener(
    "pointerup",
    (e) => {
      if (pos) flushMotion();
      if (enabled && e.button < 3) send(Uint8Array.of(1, 5, e.button, 0));
    },
    opts,
  );
  el.addEventListener("pointercancel", release, opts);
  let pos: Uint8Array | undefined;
  function move(e: PointerEvent) {
    if (!enabled) return;
    const r = el.getBoundingClientRect(),
      factor = (s.fit === "contain" ? Math.min : Math.max)(r.width / 16, r.height / 9);
    const p = new Uint8Array([1, 6, +s.relative, 0, 0, 0, 0]),
      v = new DataView(p.buffer);
    const clamp = (x: number) => Math.round(Math.max(0, Math.min(1, x)) * 65535);
    const old = pos && new DataView(pos.buffer);
    v.setUint16(
      3,
      s.relative
        ? Math.max(
            -32768,
            Math.min(32767, (old?.getInt16(3, true) ?? 0) + e.movementX * s.sensitivity),
          )
        : clamp(0.5 + (e.clientX - r.x - r.width / 2) / (16 * factor)),
      true,
    );
    v.setUint16(
      5,
      s.relative
        ? Math.max(
            -32768,
            Math.min(32767, (old?.getInt16(5, true) ?? 0) + e.movementY * s.sensitivity),
          )
        : clamp(0.5 + (e.clientY - r.y - r.height / 2) / (9 * factor)),
      true,
    );
    pos = p;
  }
  function flushMotion() {
    clearTimeout(motionTimer);
    motionTimer = undefined;
    if (!enabled || !pos) return;
    const packet = pos;
    pos = undefined;
    lastMotion = performance.now();
    send(packet);
  }
  // Raw pointer events avoid frame alignment where supported. Keep only
  // one event source so relative deltas are never counted twice.
  const motionEvent =
    !s.stable && "onpointerrawupdate" in window ? "pointerrawupdate" : "pointermove";
  el.addEventListener(
    motionEvent,
    (event) => {
      const e = event as PointerEvent;
      move(e);
      if (!pos || s.stable || motionTimer !== undefined) return;
      // Send the leading event immediately, coalesce bursts within the combined 500 packets/s budget.
      const delay = (padTimer !== undefined ? 6 : 4) - (performance.now() - lastMotion);
      if (delay <= 0) flushMotion();
      else motionTimer = setTimeout(flushMotion, Math.ceil(delay));
    },
    opts,
  );
  el.addEventListener(
    "wheel",
    (e) => {
      if (enabled) {
        e.preventDefault();
        send(Uint8Array.of(1, 7, +(e.deltaY < 0)));
      }
    },
    opts,
  );
  function tick(now: number) {
    poll = requestAnimationFrame(tick);
    if (!enabled || now - last < 8) return;
    last = now;
    if (s.stable && pos) flushMotion();
    if ((s.pad || s.touch) && padTimer === undefined) sendPad(now);
  }
  function sendPad(now: number) {
    const pad = s.pad ? navigator.getGamepads?.().find(Boolean) : null;
    connected = !!pad;
    if (pad) fastPoll();
    else {
      if (motors) stopFeedback();
      if (padTimer !== undefined) {
        clearInterval(padTimer);
        padTimer = undefined;
      }
    }
    const value = (i: number) =>
      Math.max(buttons.get(i) ?? 0, pad?.buttons[mapping[i]]?.value ?? 0);
    const p = scratch,
      v = padView;
    p[0] = 1;
    p[1] = 3;
    p[12] = 1;
    let mask = 0;
    for (let i = 0; i < 12; i++) if (value(i) > 0.5) mask |= 1 << i;
    v.setUint16(13, mask, true);
    for (let i = 0; i < 4; i++) {
      const a = sticks[i] || pad?.axes[i] || 0;
      v.setInt16(
        15 + 2 * i,
        Math.abs(a) < s.dead ? 0 : 32767 * Math.max(-1, Math.min(1, a * s.scale)),
        true,
      );
    }
    v.setUint16(23, 65535 * value(6), true);
    v.setUint16(25, 65535 * value(7), true);
    const x = value(15) - value(14),
      y = value(13) - value(12);
    p[27] = x || y ? (Math.round((Math.atan2(x, -y) * 4) / Math.PI) + 8) % 8 : 8;
    // Keep refreshing unchanged reports for unreliable RTC delivery. Edges,
    // including the final neutral report, must never wait for that refresh.
    if (lastPad && now - padSentAt < 50 && p.every((b, i) => i < 12 || b === lastPad![i])) return;
    padSentAt = now;
    v.setUint32(4, ++seq, true);
    v.setUint32(8, now, true);
    lastPad = p.slice();
    send(lastPad);
  }
  const heartbeat = setInterval(() => {
    if (!enabled) return;
    send(Uint8Array.of(1, 1));
    // Some browsers expose a pad only after the first button press. Do not
    // request compositor ticks or stream neutral reports for keyboard-only play.
    if (!poll && padTimer === undefined && s.pad && navigator.getGamepads?.().some(Boolean))
      fastPoll();
  }, 100);
  return {
    arm,
    release,
    rumble(value: number) {
      if (!enabled || !s.pad || !Number.isInteger(value) || value < 0 || value > 65535) return;
      if (!value) return stopFeedback();
      motors = navigator.getGamepads?.().find(Boolean)?.vibrationActuator;
      void motors
        ?.playEffect?.("dual-rumble", {
          duration: 300,
          strongMagnitude: (value & 255) / 255,
          weakMagnitude: (value >> 8) / 255,
        })
        .catch(() => {});
    },
    button(index: number, down: boolean) {
      if (!enabled || buttons.has(index) === down) return;
      if (down) buttons.set(index, 1);
      else buttons.delete(index);
      // Preserve taps that start and end between two animation frames.
      sendPad(performance.now());
    },
    fit(value: string) {
      s.fit = value;
    },
    touch(value: boolean) {
      if (s.touch === value) return;
      s.touch = value;
      if (!value) {
        buttons.clear();
        sticks.fill(0);
        if (enabled) sendPad(performance.now());
        if (!s.stable) {
          cancelAnimationFrame(poll);
          poll = 0;
        }
      } else if (enabled && !poll) poll = requestAnimationFrame(tick);
    },
    get enabled() {
      return enabled;
    },
    get connected() {
      return connected;
    },
    close() {
      release();
      ac.abort();
      cancelAnimationFrame(poll);
      clearInterval(heartbeat);
    },
  };
}
