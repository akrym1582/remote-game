import { test, expect } from "@playwright/test";
import { join } from "node:path";
import { execFileSync, spawn } from "node:child_process";
import { createInterface } from "node:readline";
test.beforeEach(async ({ page }) => {
  await page.context().route("https://game.test/**", (route) => {
    const path = new URL(route.request().url()).pathname;
    const headers = {
      "Content-Security-Policy":
        "default-src 'self'; script-src 'self' blob:; style-src 'self' 'unsafe-inline'; connect-src 'self' wss://game.test; frame-ancestors 'none'; base-uri 'none'; form-action 'self'",
    };
    return path.startsWith("/api/")
      ? route.fulfill({ status: 401 })
      : route.fulfill({ headers, path: join("dist", path === "/" ? "index.html" : path) });
  });
  await page.goto("https://game.test");
});
test("host and profile persistence", async ({ page }) => {
  await page.screenshot({ path: "../../artifacts/login.png" });
  await page.getByLabel("接続先名").fill("desk");
  await page.getByTitle("保存", { exact: true }).click();
  await page.getByRole("button", { name: "設定", exact: true }).click();
  await expect(page.getByText(/WebGL2 を優先/)).toBeVisible();
  await page.getByText("低帯域").click();
  await page.getByText("設定を適用").click();
  await page.reload();
  await expect(page.getByText(/720p/)).toBeVisible();
  await expect(page.getByLabel("接続先名")).toHaveValue("desk");
  await page.getByTitle("削除").click();
  await page.getByLabel("パスワード").fill("not-a-real-secret");
  await page.getByRole("button", { name: "接続する" }).click();
  await expect(page.getByRole("alert")).toContainText("認証失敗");
  expect(JSON.stringify(await page.context().storageState())).not.toContain("not-a-real-secret");
  await page.getByLabel("ホスト URL").fill("https://other.test");
  await expect(page.getByLabel("パスワード")).toHaveCount(0);
  await page.setViewportSize({ width: 390, height: 844 });
  expect(await page.evaluate(() => document.body.scrollWidth)).toBe(390);
});
for (const codec of ["AV1", "H264", "H265"])
  for (const mode of ["WSS", "RTC"]) {
    test(mode + " " + codec, async ({ page }) => {
      test.skip(!process.env.MEDIA_TEST);
      const available = await page.evaluate(
        ({ codec, mode }) =>
          mode === "RTC"
            ? RTCRtpReceiver.getCapabilities("video")?.codecs.some(
                (c) => c.mimeType.toUpperCase() === "VIDEO/" + codec,
              )
            : VideoDecoder.isConfigSupported({
                codec:
                  codec === "H265"
                    ? "hev1.1.6.L93.B0"
                    : codec === "AV1"
                      ? "av01.0.05M.08"
                      : "avc1.42e01f",
              }).then((v) => v.supported),
        { codec, mode },
      );
      test.skip(!available, "receiver unsupported");
      const data = execFileSync("ffmpeg", [
        "-v",
        "error",
        "-f",
        "lavfi",
        "-i",
        "testsrc2=size=320x180:rate=30",
        "-frames:v",
        "1",
        "-c:v",
        codec === "H264" ? "libx264" : codec === "AV1" ? "libaom-av1" : "libx265",
        ...(codec === "H264"
          ? ["-profile:v", "baseline"]
          : codec === "H265"
            ? ["-x265-params", "pools=1:log-level=error"]
            : ["-cpu-used", "8"]),
        "-f",
        codec === "H264" ? "h264" : codec === "AV1" ? "obu" : "hevc",
        "pipe:1",
      ]);
      const b = Buffer.alloc(28 + data.length);
      b[0] = 1;
      b[1] = 1;
      b[2] = 1;
      b[4] = 1;
      b.writeUInt32LE(33333, 20);
      b.writeUInt32LE(data.length, 24);
      data.copy(b, 28);
      const rtc =
        mode === "RTC"
          ? spawn("../Rtc/rtc", { env: { ...process.env, RTC_LOCAL_TEST: "1" } })
          : undefined;
      const relay = rtc ? spawn("../Rtc/relay") : undefined;
      let pad = false,
        released = false,
        audioTimer: NodeJS.Timeout | undefined;
      let timer: NodeJS.Timeout | undefined,
        seq = 0;
      const pump = (send: (v: Buffer) => void) => {
        timer = setInterval(() => {
          b.writeUInt32LE(++seq, 8);
          b.writeUInt32LE(33333 * seq, 12);
          send(b);
        }, 33);
      };
      try {
        const ice = relay
          ? [
              await new Promise((resolve, reject) => {
                relay.stdout.once("data", (data) => resolve(JSON.parse(data)));
                relay.once("exit", () => reject(Error("relay failed")));
              }),
            ]
          : [];
        await page.route("**/api/login", (r) => r.fulfill({ json: { ice } }));
        await page.route("**/api/start", (r) =>
          r.fulfill({
            json: {
              tickets: { control: "c", video: rtc ? undefined : "v", audio: rtc ? undefined : "a" },
              generation: 1,
              settings: { mode, codec },
            },
          }),
        );
        function silence(send: (data: Buffer) => void) {
          let i = 0;
          audioTimer = setInterval(() => {
            const packet = Buffer.alloc(31);
            packet.set([1, 2, 1, 0, 1]);
            packet.writeUInt32LE(++i, 8);
            packet.writeUInt32LE(i * 20000, 12);
            packet.writeUInt32LE(20000, 20);
            packet.writeUInt32LE(3, 24);
            packet.set([0xfc, 0xff, 0xfe], 28);
            send(packet);
          }, 20);
        }
        await page.routeWebSocket("**/api/ws/audio", (ws) =>
          ws.onMessage(() => silence((data) => ws.send(data))),
        );
        await page.routeWebSocket("**/api/ws/video", (ws) =>
          ws.onMessage(() => pump((v) => ws.send(v))),
        );
        await page.routeWebSocket("**/api/ws/control", (ws) => {
          if (rtc)
            createInterface({ input: rtc.stdout }).on("line", (line) => {
              const report = JSON.parse(line).pad;
              if (report && Buffer.from(report, "base64")[13] === 1) pad = true;
              if (JSON.parse(line).answer) {
                ws.send(line);
                pump((v) => rtc.stdin.write(v));
                silence((data) => rtc.stdin.write(data));
              }
            });
          ws.onMessage((m) => {
            if (typeof m !== "string") {
              if (!rtc && m.length === 28 && m[13] === 1) pad = true;
              if (m[1] === 0) released = true;
              return;
            }
            if (m === "c") ws.send('{"ready":true,"hid":false}');
            else if (typeof m === "string" && JSON.parse(m).sdp)
              rtc?.stdin.write(JSON.stringify({ offer: JSON.parse(m), codec, audio: true }) + "\n");
          });
        });
        await page.evaluate(
          ({ mode, codec, stable }) =>
            localStorage.setItem(
              "rg.1.settings",
              JSON.stringify({
                mode,
                codec,
                stable,
                audio: true,
                retry: false,
              }),
            ),
          { mode, codec, stable: !!process.env.RG_STABLE },
        );
        // Simulate a browser without OffscreenCanvas transfer or WebGL2.
        if (mode === "WSS" && codec !== "H264" && !process.env.RG_STABLE)
          await page.addInitScript(() => {
            Object.defineProperty(HTMLCanvasElement.prototype, "transferControlToOffscreen", {
              value: undefined,
            });
            const canvas = HTMLCanvasElement.prototype;
            canvas.getContext = new Proxy(canvas.getContext, {
              apply(target, receiver, args) {
                return args[0] === "webgl2" ? null : Reflect.apply(target, receiver, args);
              },
            });
          });
        // The fixture consists of independent keyframes. Inject one backlog
        // after startup and ensure WebCodecs resumes on the next keyframe.
        const overload = mode === "WSS" && codec === "H264" && !process.env.RG_STABLE;
        if (overload)
          await page.addInitScript(() => {
            window.Worker = class extends Worker {
              constructor(...args: ConstructorParameters<typeof Worker>) {
                super(...args);
                if (String(args[0]).includes("/worker-")) Object.assign(window, { glWorker: this });
              }
            };
            let reads = 0;
            const descriptor = Object.getOwnPropertyDescriptor(
              VideoDecoder.prototype,
              "decodeQueueSize",
            )!;
            Object.defineProperty(VideoDecoder.prototype, "decodeQueueSize", {
              get() {
                return ++reads === 5 ? 12 : descriptor.get!.call(this);
              },
            });
          });
        await page.reload();
        await page.getByLabel("パスワード").fill("fixture");
        await page.getByRole("button", { name: "接続する" }).click();
        await page.getByTitle("統計").click();

        await expect(page.locator("pre")).toContainText(/"renderFPS": [1-9]/, { timeout: 12000 });
        if (overload) await expect(page.locator("pre")).toContainText(/"decoderResets": [1-9]/);
        // A keyboard-only session no longer sends periodic idle pad packets.
        // Verify an actual pressed button through the selected transport.
        await page.evaluate(() => {
          Object.defineProperty(navigator, "getGamepads", {
            value: () => [{ axes: [0, 0, 0, 0], buttons: [{ value: 1 }] }],
          });
        });
        await page.getByTitle("入力を開始").click();
        await expect.poll(() => pad).toBe(true);
        await page.keyboard.press("Escape");
        await expect.poll(() => released).toBe(true);
        if (!rtc) await expect(page.locator("pre")).toContainText(/"audioFrames": [1-9]/);
        console.log(mode, codec, "video and pad delivery verified");
        if (mode === "WSS") {
          await expect(page.locator("pre")).toContainText(/"drawSamples": [1-9]/);
          if (overload) {
            // If WebGL2 initialized, losing the draw Worker must keep the
            // socket and decoder alive. A failed initialization also uses 2D.
            const before = await page.evaluate(() => {
              const worker = (window as typeof window & { glWorker?: Worker }).glWorker;
              if (!worker) throw Error("Default WebGL2 Worker was not created");
              const stats = JSON.parse(document.querySelector("pre")!.textContent!);
              worker.dispatchEvent(new ErrorEvent("error", { cancelable: true }));
              return stats.drawSamples;
            });
            await expect
              .poll(async () => JSON.parse((await page.locator("pre").textContent())!).drawSamples)
              .toBeGreaterThan(before);
            await expect(page.locator("pre")).toContainText('"videoReceive": "Main"');
          }
          if (!process.env.RG_STABLE) await expect(page.locator("pre")).toContainText("Canvas2D");
          const original = await page.locator("canvas").elementHandle();
          await page.getByTitle("統計").click();
          await page.locator("nav button").nth(4).click();
          await page
            .locator("label")
            .filter({ hasText: "WSS 描画" })
            .locator("select")
            .selectOption(process.env.RG_STABLE ? "Canvas2D" : "WebGL2");
          await page.getByText("設定を適用").click();
          await page.getByTitle("統計").click();
          await expect.poll(() => original!.evaluate((canvas) => canvas.isConnected)).toBe(false);
          await expect(page.locator("pre")).toContainText(/WebGL2|Canvas2D/);
          await expect(page.locator("pre")).toContainText(/"renderFPS": [1-9]/);
        }
      } finally {
        clearInterval(timer);
        clearInterval(audioTimer);
        rtc?.kill();
        relay?.kill();
      }
    });
  }
test("RTC no media falls back to WSS once with the same codec", async ({ page }) => {
  const history: string[] = [];
  await page.route("**/api/login", (route) => route.fulfill({ json: { ice: [] } }));
  await page.route("**/api/start", (route) => {
    const { mode, codec } = route.request().postDataJSON();
    history.push(mode + codec);
    return route.fulfill({
      json: {
        generation: history.length,
        settings: { mode, codec },
        tickets: { control: "c", video: mode === "WSS" ? "v" : undefined },
      },
    });
  });
  await page.routeWebSocket("**/api/ws/control", (ws) =>
    ws.onMessage((m) => {
      if (m === "c") ws.send('{"ready":true,"hid":false}');
    }),
  );
  // Default WebGL2 receives on the page and spends the video ticket once.
  // tests/linux_rtc.cjs separately checks the optional Worker-owned socket.
  let videoTickets = 0;
  await page.routeWebSocket("**/api/ws/video", (ws) => {
    ws.onMessage((m) => {
      if (m === "v") videoTickets++;
    });
  });
  await page.evaluate(() =>
    localStorage.setItem(
      "rg.1.settings",
      JSON.stringify({ codec: "AV1", timeout: 5, audio: false }),
    ),
  );
  await page.reload();
  await page.getByLabel("パスワード").fill("fixture");
  await page.getByRole("button", { name: "接続する" }).click();
  await expect.poll(() => history, { timeout: 16000 }).toEqual(["RTCAV1", "WSSAV1"]);
  await expect.poll(() => videoTickets).toBe(1);
  await page.getByTitle("切断").click();
  expect(history).toEqual(["RTCAV1", "WSSAV1"]);
});
