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
      mode: "RTC", height: 720, fps: 30, audio: true, retry: false,
    })));
    await page.reload();
    await page.getByLabel("パスワード").fill(fs.readFileSync(0, "utf8"));
    await page.getByRole("button", {name:"接続する"}).click();
    await page.waitForFunction(() => {
      const video = document.querySelector("video");
      return video?.videoWidth === 1280 && video.currentTime > 0.2 &&
          video.srcObject.getAudioTracks().some(t => !t.muted);
    }, null, {timeout: 25000});
    console.log("Linux RTC H.264 + active audio track passed");
  } finally {
    await browser.close();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
