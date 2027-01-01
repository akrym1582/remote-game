// Exercise the packaged Linux host with an isolated local Chromium profile.
const { chromium } = require("../src/Web/node_modules/playwright");
const fs = require("node:fs");

(async () => {
  const browser = await chromium.launch({
    executablePath: process.env.CHROMIUM,
    args: ["--allow-loopback-in-peer-connection"],
  });
  try {
    const page = await browser.newPage({ignoreHTTPSErrors: true});
    await page.goto("https://localhost:17443");
    await page.evaluate(() => localStorage.setItem("rg.1.settings", JSON.stringify({
      mode: "RTC", height: 720, fps: 30, audio: true, retry: true, auto: false,
    })));
    let failOnce = false;
    let attempts = 0;
    await page.route("**/api/start", route => {
      attempts++;
      if (failOnce) {
        failOnce = false;
        return route.fulfill({status: 503});
      }
      return route.continue();
    });
    await page.addInitScript(() => {
      window.Worker = class extends Worker {
        constructor(...args) {
          super(...args);
          if (String(args[0]).includes("decode-worker")) window.videoWorker = this;
        }
      };
      window.WebSocket = class extends WebSocket {
        constructor(...args) {
          super(...args);
          if (this.url.endsWith("/api/ws/control")) window.controlSocket = this;
        }
        send(message) {
          if (window.congested && typeof message === "string" && message.startsWith('{"ping"')) {
            message = JSON.stringify({...JSON.parse(message), queue:4, jitter:40, loss:5});
          }
          super.send(message);
        }
      };
    });
    await page.reload();
    const password = fs.readFileSync(0, "utf8");
    await page.getByLabel("パスワード").fill(password);
    await page.getByRole("button", {name:"接続する"}).click();
    const waitForPlayback = () => page.waitForFunction(() => {
      const video = document.querySelector("video");
      return video !== window.previousVideo && video?.videoWidth === 1280 && video.currentTime > 0.2 &&
          video.srcObject.getAudioTracks().some(t => !t.muted);
    }, null, {timeout: 25000});
    await waitForPlayback();
    for (const temporaryError of [true, false]) {
      failOnce = temporaryError;
      const before = attempts;
      const start = Date.now();
      await page.evaluate(() => {
        window.previousVideo = document.querySelector("video");
        window.controlSocket.close();
      });
      await waitForPlayback();
      if (attempts < before + (temporaryError ? 2 : 1)) throw Error("Missing reconnect");
      console.log("RTC playback recovered in", Date.now() - start, "ms, temporary 503:", temporaryError);
    }
    await page.getByTitle("切断").click();
    const stopped = attempts;
    await page.waitForTimeout(1200);
    if (attempts !== stopped) throw Error("Reconnect after manual stop");

    // Explicitly select Worker Canvas2D so the Worker owns the video socket.
    // Keep media and outgoing pings flowing, suppress only inbound control replies.
    await page.evaluate(() => localStorage.setItem("rg.1.settings", JSON.stringify({
      mode: "WSS", renderer: "Worker", height: 720, fps: 30, audio: true, retry: true,
      auto:true, target:4, min:2, max:6, adaptiveResolution:true,
    })));
    await page.reload();
    await page.getByLabel("パスワード").fill(password);
    await page.getByRole("button", {name:"接続する"}).click();
    await page.getByTitle("統計").click();
    const playing = () => page.waitForFunction(() => {
      const details = document.querySelector("pre")?.textContent;
      if (!details) return false;
      const stats = JSON.parse(details);
      return stats.mode === "WSS" && stats.generation !== window.oldGeneration &&
        stats.renderFPS > 0 && stats.audioFrames > 0;
    }, null, {timeout: 20000});
    await playing();
    if (attempts !== stopped + 1) throw Error("Unexpected WSS retry at startup");
    await page.waitForFunction(() => {
      const stats = JSON.parse(document.querySelector("pre").textContent);
      return stats.videoReceive === "Worker" && stats.renderer === "Worker Canvas2D";
    });
    await page.evaluate(() => {
      window.oldGeneration = JSON.parse(document.querySelector("pre").textContent).generation;
      window.controlSocket.onmessage = null;
    });
    const stalled = Date.now();
    await playing();
    if (attempts < stopped + 2) throw Error("Missing stalled connection recovery");
    console.log("WSS playback recovered after lost control replies in", Date.now() - stalled, "ms");
    const beforeOffline = attempts;
    await page.evaluate(() => {
      window.oldGeneration = JSON.parse(document.querySelector("pre").textContent).generation;
    });
    await page.context().setOffline(true);
    await page.evaluate(() => window.controlSocket.close());
    await page.waitForTimeout(1500);
    if (attempts !== beforeOffline) throw Error("Retried while offline");
    const online = Date.now();
    await page.context().setOffline(false);
    await playing();
    console.log("WSS resumed after online event in", Date.now() - online, "ms");
    // The Worker has already spent the single-use video ticket. An error must
    // obtain a new stream and release the previous input session.
    await page.getByTitle("入力を開始").click();
    await page.waitForFunction(() => {
      const stats = JSON.parse(document.querySelector("pre").textContent);
      return stats.armed && stats.videoReceive === "Worker" && !!window.videoWorker;
    });
    await page.evaluate(() => {
      window.oldGeneration = JSON.parse(document.querySelector("pre").textContent).generation;
      window.videoWorker.dispatchEvent(new ErrorEvent("error"));
    });
    await playing();
    await page.waitForFunction(() => {
      const stats = JSON.parse(document.querySelector("pre").textContent);
      return !stats.armed && stats.renderer.startsWith("Canvas2D");
    });
    console.log("Worker loss recovered using a fresh stream and disarmed input");
    await page.evaluate(() => {
      window.startGeneration = JSON.parse(document.querySelector("pre").textContent).generation;
      window.congested = true;
    });
    await page.waitForFunction(() => {
      const stats = JSON.parse(document.querySelector("pre").textContent);
      return stats.generation === window.startGeneration && stats.height === 540 &&
        document.querySelector("canvas")?.height === 540 && stats.renderFPS > 0;
    }, null, {timeout:15000});
    console.log("Canvas2D playback switched to 540p without reconnecting");
    await page.getByTitle("切断").click();
  } finally {
    await browser.close();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
