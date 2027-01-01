const { chromium } = require("../src/Web/node_modules/playwright");
const fs = require("node:fs");

(async () => {
  const browser = await chromium.launch({
    headless: false, executablePath: process.env.CHROMIUM || "/usr/bin/chromium",
    args: ["--window-position=0,0", "--window-size=1280,720"],
  });
  const page = await browser.newPage({viewport: null, ignoreHTTPSErrors: true});
  await page.goto("https://localhost:17443");
  const fps = Number(process.env.FPS || 30);
  await page.evaluate(({fps,renderer}) => localStorage.setItem("rg.1.settings", JSON.stringify({
    renderer, mode: "WSS", codec: "H264", height: 720, fps, audio: false,
    retry: false, auto: false, min: 2, target: 4, max: 6, relative: false,
  })), {fps,renderer:process.env.RENDERER || "自動"});
  await page.reload();
  await page.getByLabel("パスワード").fill(fs.readFileSync(0, "utf8").trim());
  const start = page.waitForRequest("**/api/start");
  await page.getByRole("button", {name:"接続する"}).click();
  const s = (await start).postDataJSON();
  if (s.mode !== "WSS" || s.codec !== "H264" || s.height !== 720 || s.fps !== fps ||
      s.audio || s.auto || s.target !== 4) throw Error("Unexpected Web settings");
  await page.getByTitle("入力を開始").click();
  if (process.env.RENDERER === "Worker") {
    await page.getByTitle("統計").click();
    await page.waitForFunction(() => document.querySelector("pre")?.textContent.includes("Worker Canvas2D"));
    await page.getByTitle("統計").click();
  }
  console.log("READY");
  process.on("SIGTERM", () => browser.close());
})();
