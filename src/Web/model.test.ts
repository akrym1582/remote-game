import { test, expect } from "vite-plus/test";
import { endpoint, valid, candidates, packet, codecName, defaults } from "./model";
test("https origins", () => {
  expect(endpoint("https://a:8443/")).toBe("https://a:8443");
  for (const u of [
    "http://a",
    "https://a@b",
    "https://a:65536",
    "https://a/a",
    "https://a?foo",
    "javascript:void(0)",
  ])
    expect(endpoint(u)).toBe("");
});
test("codec and transport policy", () => {
  expect(candidates(defaults).map((x) => x.mode + x.codec)).toEqual([
    "RTCAV1",
    "RTCH265",
    "RTCH264",
    "WSSAV1",
    "WSSH265",
    "WSSH264",
  ]);
  expect(candidates({ ...defaults, codec: "H264" })).toHaveLength(2);
  expect(valid({ ...defaults, min: 9 })).toBe(false);
});
test("golden and stale generation", () => {
  const buf = Uint8Array.from(
    Buffer.from("01010100020000000300000004000000000000000500000002000000ABCD", "hex"),
  ).buffer;
  expect(packet(buf, 2, 1).timestamp).toBe(4);
  expect(() => packet(buf, 1, 1)).toThrow();
  expect(() => packet(buf.slice(0, 29), 2, 1)).toThrow();
});
test("sequence headers", () => {
  expect(codecName("H264", Uint8Array.of(0, 0, 1, 103, 66, 224, 31))).toBe("avc1.42e01f");
  expect(codecName("AV1", Uint8Array.of(10, 4, 0, 0, 0, 40))).toBe("av01.0.05M.08");
  expect(() => codecName("H265", new Uint8Array())).toThrow();
});
