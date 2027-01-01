export const presets = {
  低帯域: { height: 720, fps: 30, min: 2, target: 4, max: 6 },
  バランス: { height: 1080, fps: 60, min: 2, target: 8, max: 16 },
  高画質: { height: 1080, fps: 60, min: 6, target: 18, max: 30 },
};
export const defaults = {
  ...presets.バランス,
  mode: "自動",
  codec: "自動",
  renderer: "自動",
  auto: true,
  adaptiveResolution: true,
  audio: true,
  display: 0,
  volume: 75,
  touch: false,
  pad: true,
  relative: false,
  sensitivity: 1,
  dead: 0.12,
  scale: 1,
  fit: "contain",
  timeout: 12,
  retry: true,
  stable: false,
  mapping: "0,1,2,3,4,5,6,7,8,9,10,11,12,13,14,15",
};
export type Settings = typeof defaults;
export function wssRenderer(choice: string, stable: boolean) {
  if (!stable && choice === "自動") return "Worker";
  if (stable && (choice === "WebGPU" || choice === "Worker")) return "Canvas2D";
  if (choice === "負荷に応じて切替") return "Canvas2D";
  return choice;
}
export function valid(s: Settings) {
  return (
    [540, 720, 1080].includes(s.height) &&
    [30, 60, 90, 120].includes(s.fps) &&
    s.min >= 2 &&
    s.min <= s.target &&
    s.target <= s.max &&
    s.max <= 30 &&
    [s.min, s.target, s.max].every(Number.isInteger)
  );
}
export function endpoint(input: string) {
  try {
    const u = new URL(input);
    if (
      u.protocol === "https:" &&
      !u.username &&
      !u.password &&
      u.pathname === "/" &&
      !/[?#\\]/.test(input)
    )
      return u.origin;
  } catch {
    return "";
  }
  return "";
}
export function candidates(s: Settings) {
  return ["RTC", "WSS"]
    .filter((m) => s.mode === "自動" || s.mode === m)
    .flatMap((mode) =>
      ["AV1", "H265", "H264"]
        .filter((c) => s.codec === "自動" || s.codec === c)
        .map((codec) => ({
          ...s,
          mode,
          codec,
          target:
            s.target === 8 && s.auto
              ? Math.min(s.max, codec === "H264" ? 12 : codec === "H265" ? 10 : 8)
              : s.target,
        })),
    );
}
// Read the active ICE pair from the transport. Older browsers may only
// report a single nominated, successful pair.
export function selectedIceRoute(report: RTCStatsReport) {
  let selected: string | undefined;
  let videoTransport: string | undefined;
  const nominated: string[] = [];
  report.forEach((entry) => {
    if (entry.type === "inbound-rtp" && entry.kind === "video") videoTransport = entry.transportId;
    if (entry.type === "transport" && entry.selectedCandidatePairId)
      selected = entry.selectedCandidatePairId;
    if (entry.type === "candidate-pair" && entry.nominated && entry.state === "succeeded")
      nominated.push(entry.id);
  });
  const videoPair = videoTransport && report.get(videoTransport)?.selectedCandidatePairId;
  const pair = report.get(videoPair || selected || (nominated.length === 1 ? nominated[0] : ""));
  if (!pair) return undefined;
  const local = report.get(pair.localCandidateId)?.candidateType;
  const remote = report.get(pair.remoteCandidateId)?.candidateType;
  if (local === "relay" || remote === "relay") return "TURN";
  if (local && remote) return "Direct";
}
export function packet(buf: ArrayBuffer, g: number, type: number) {
  const h = new DataView(buf);
  if (
    buf.byteLength <= 28 ||
    buf.byteLength > 4194332 ||
    h.getUint8(0) !== 1 ||
    h.getUint8(1) !== type ||
    h.getUint16(2, true) > 1 ||
    h.getUint32(4, true) !== g ||
    h.getUint32(24, true) !== buf.byteLength - 28
  )
    throw Error("フレーム不正");
  return {
    type: h.getUint8(2) ? ("key" as const) : ("delta" as const),
    timestamp: Number(h.getBigUint64(12, true)),
    duration: h.getUint32(20, true),
    data: new Uint8Array(buf, 28),
    transfer: [buf],
  };
}
// Read the actual sequence header from a random-access unit (8-bit SDR).
export function codecName(c: string, d: Uint8Array) {
  const hex = (v: number) => v.toString(16).padStart(2, "0");
  if (c === "AV1") {
    for (let i = 0; i < d.length;) {
      const h = d[i++];
      if (h & 4) i++;
      let n = 0,
        shift = 0;
      if (h & 2) {
        do {
          if (shift > 28 || i >= d.length) throw Error("OBU");
          n += (d[i] & 127) * 2 ** shift;
          shift += 7;
        } while (d[i++] & 128);
      } else n = d.length - i;
      if (((h >> 3) & 15) === 1 && n >= 2) {
        const b = d[i],
          profile = b >> 5;
        if (b & 4)
          return (
            "av01." +
            profile +
            "." +
            (((b & 3) << 3) | (d[i + 1] >> 5)).toString().padStart(2, "0") +
            "M.08"
          );
        if (!(b & 3) && n >= 4) {
          const level = d[i + 3] >> 3;
          return (
            "av01." +
            profile +
            "." +
            String(level).padStart(2, "0") +
            (level > 7 && d[i + 3] & 4 ? "H" : "M") +
            ".08"
          );
        }
      }
      i += n;
    }
  } else
    for (let i = 3; i < d.length - 3; i++) {
      if (d[i - 3] || d[i - 2] || d[i - 1] !== 1) continue;
      if (c === "H264" && (d[i] & 31) === 7)
        return (
          "avc1." +
          Array.from(d.subarray(i + 1, i + 4))
            .map(hex)
            .join("")
        );
      if (c === "H265" && ((d[i] >> 1) & 63) === 33) {
        const rbsp = Array.from(d.subarray(i + 3, i + 25)).filter(
          (v, j, a) => !(v === 3 && a[j - 1] === 0 && a[j - 2] === 0),
        );
        let compat = 0;
        for (let j = 0; j < 32; j++)
          compat = compat * 2 + ((rbsp[1 + (j >> 3)] >> (7 - (j % 8))) & 1);
        const flags = rbsp.slice(5, 11);
        while (flags.length && flags.at(-1) === 0) flags.pop();
        return [
          "hev1",
          rbsp[0] & 31,
          compat.toString(16),
          (rbsp[0] & 32 ? "H" : "L") + rbsp[11],
          ...flags.map(hex),
        ].join(".");
      }
    }
  throw Error("シーケンスヘッダー未対応");
}
