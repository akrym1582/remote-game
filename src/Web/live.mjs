// Opt-in only. No browser traces, screenshots, account storage or remote input.
import { chromium } from "@playwright/test";
import { stdin, argv } from "node:process";
import { createInterface } from "node:readline";

const [origin, mode, codec] = argv.slice(2);
const url = new URL(origin);
if (
  url.protocol !== "https:" ||
  url.origin !== origin ||
  !["RTC", "WSS"].includes(mode) ||
  !["AV1", "H265", "H264"].includes(codec)
)
  throw Error("Expected HTTPS origin, RTC/WSS, AV1/H265/H264");
if (stdin.isTTY) throw Error("Use Test-All.ps1 -LiveOrigin with a masked password prompt");
const lines = createInterface({ input: stdin });
const password = (await lines[Symbol.asyncIterator]().next()).value;
lines.close();
if (!password) throw Error("Missing credential");
const browser = await chromium.launch({ executablePath: process.env.CHROMIUM });
try {
  const page = await browser.newPage();
  await page.route("**/*", (r) =>
    new URL(r.request().url()).origin === origin ? r.continue() : r.abort(),
  );
  await page.goto(origin);
  if (page.url() !== origin + "/") throw Error("Unexpected landing page");
  await page.evaluate(
    ({ mode, codec }) =>
      localStorage.setItem(
        "rg.1.settings",
        JSON.stringify({ mode, codec, audio: true, retry: false }),
      ),
    { mode, codec },
  );
  await page.reload();
  if (page.url() !== origin + "/") throw Error("Unexpected origin");
  await page.getByLabel("パスワード").fill(password);
  await page.getByRole("button", { name: "接続する" }).click();
  await page.getByTitle("統計").click({ timeout: 12000 });
  try {
    await page.waitForFunction(
      ({ mode, codec }) => {
        const value = JSON.parse(document.querySelector("pre")?.textContent ?? "{}");
        return (
          value.mode === mode &&
          value.codec === codec &&
          value.renderFPS > 0 &&
          value.bytes > 0 &&
          (mode === "RTC"
            ? value.profile?.toUpperCase() === "VIDEO/" + codec
            : value.audioFrames > 0)
        );
      },
      { mode, codec },
      { timeout: 25000 },
    );
    const stats = JSON.parse(await page.locator("pre").textContent());
    const {
      generation,
      renderFPS,
      receiveMbps,
      profile,
      renderer,
      audio,
      audioFrames,
      hid,
      route,
    } = stats;
    console.log(
      JSON.stringify({
        mode,
        codec,
        generation,
        renderFPS,
        receiveMbps,
        profile,
        renderer,
        audio,
        audioFrames,
        hid,
        route,
      }),
    );
  } finally {
    if (await page.getByTitle("切断").isVisible()) {
      const logout = page.waitForResponse((r) => r.url() === origin + "/api/logout", {
        timeout: 5000,
      });
      await page.getByTitle("切断").click();
      await logout;
    }
  }
} finally {
  await browser.close();
}
