const { chromium } = require("../src/Web/node_modules/playwright");
const fs = require("node:fs");

(async () => {
  const browser = await chromium.launch({
    headless: false, executablePath: process.env.CHROMIUM || "/usr/bin/chromium",
    // Playwright 1.66 adds this switch to both headed and headless Chromium.
    // Also test unassisted startup on systems without a usable GPU.
    ignoreDefaultArgs: process.env.NO_SWIFTSHADER_OPT_IN === "1" ? ["--enable-unsafe-swiftshader"] : undefined,
    // Optional software GPU test only, in a disposable browser on localhost.
    // Apply the same switches to every arm of a renderer comparison.
    args: ["--allow-loopback-in-peer-connection", "--window-position=0,0", "--window-size=1280,720",
      ...(process.env.SOFTWARE_WEBGL === "1" ? ["--enable-unsafe-swiftshader"] : []),
      ...(process.env.SOFTWARE_WEBGPU === "1" ?
        ["--enable-unsafe-webgpu", "--ignore-gpu-blocklist", "--enable-gpu", "--enable-gpu-rasterization"] : [])],
  });
  try {
    const page = await browser.newPage({viewport: null, ignoreHTTPSErrors: true});
    let blockedWorkerGL = false;
    if (process.env.NO_WEBGL === "1") {
      // Some Chromium builds keep WebGL2 enabled in OffscreenCanvas even with
      // --disable-webgl. Make just the test draw Worker's context unavailable.
      await page.route("**/assets/worker-*.js", async route => {
        const response = await route.fetch();
        if (!response.ok()) throw Error("Draw worker bundle unavailable");
        const block = `OffscreenCanvas.prototype.getContext = new Proxy(OffscreenCanvas.prototype.getContext, {
          apply(target, receiver, args) {
            return args[0] === 'webgl2' ? null : Reflect.apply(target, receiver, args);
          }
        });\n`;
        await route.fulfill({response, body: block + await response.text()});
        blockedWorkerGL = true;
      });
    }
    if (process.env.RG_TEST_RELAY === "1") {
      await page.addInitScript(() => {
        window.RTCPeerConnection = class extends RTCPeerConnection {
          constructor(config) { super({...config,iceTransportPolicy:"relay"}); }
        };
      });
    }
    await page.goto("https://localhost:17443");
    if (process.env.SOFTWARE_WEBGPU === "1" && process.env.REQUIRE_WEBGPU === "1") {
      const adapter = await page.evaluate(async () => (await navigator.gpu?.requestAdapter())?.info.architecture);
      if (adapter !== "swiftshader") throw Error("Expected the SwiftShader WebGPU adapter");
      console.error("WebGPU adapter verified: SwiftShader");
    }
    const fps = Number(process.env.FPS || 30);
    const mode = process.env.RTC === "1" ? "RTC" : "WSS";
    const renderer = process.env.RENDERER || "自動";
    await page.evaluate(({fps, renderer, mode}) => localStorage.setItem("rg.1.settings", JSON.stringify({
      renderer:renderer === "自動" ? undefined : renderer, mode, codec: "H264", height: 720, fps, audio: false,
      retry: false, auto: false, min: 2, target: 4, max: 6, relative: false,
    })), {fps, renderer, mode});
    await page.reload();
    await page.getByLabel("パスワード").fill(fs.readFileSync(0, "utf8").trim());
    const start = page.waitForRequest("**/api/start");
    await page.getByRole("button", {name:"接続する"}).click();
    const s = (await start).postDataJSON();
    if (s.mode !== mode || s.codec !== "H264" || s.height !== 720 || s.fps !== fps ||
        s.audio || s.auto || s.target !== 4) throw Error("Unexpected Web settings");
    await page.getByTitle("入力を開始").click();

    let previous = 0, generation, activeRenderer;
    async function verify(choice, switching = false) {
      const trackFallback = process.env.TRACK_WORKER_FALLBACK === "1" && choice === "Worker";
      await page.getByTitle("統計").click();
      await page.waitForFunction(({choice, mode, direct, turn, after, strictGPU, strictGL, noGL, trackFallback}) => {
        const pre = document.querySelector("pre");
        if (!pre) return false;
        const stats = JSON.parse(pre.textContent);
        if (stats.mode !== mode || !stats.renderFPS) return false;
        if (mode === "RTC") return stats.renderer === "video compositor" && (!turn || stats.route === "TURN");
        if (direct && (!(stats.rendererVersion > after) ||
            stats.presentedVersion !== stats.rendererVersion)) return false;
        if (choice === "Worker") return (stats.renderer === "Worker Canvas2D" && (!direct || stats.videoReceive === "Worker")) ||
            (trackFallback && stats.renderer?.startsWith("Canvas2D"));
        if (choice === "自動") {
          // Older builds also used either Canvas2D path. Record the actual
          // renderer, and require the draw Worker when testing WebGL2 itself.
          if (strictGL) return stats.renderer === "WebGL2 Worker" && stats.videoReceive === "Main";
          if (direct) return stats.renderer === "Worker Canvas2D" && stats.videoReceive === "Worker";
          return /^(WebGL2( Worker)?|Canvas2D( \(desynchronized\))?|Worker Canvas2D)$/.test(stats.renderer);
        }
        if (choice === "WebGPU") return (stats.renderer === "Worker WebGPU" && (!direct || stats.videoReceive === "Worker")) ||
            (!strictGPU && /Canvas2D/.test(stats.renderer));
        if (choice === "WebGL2") return noGL ? stats.renderer?.startsWith("Canvas2D") && stats.videoReceive === "Main" : stats.renderer === "WebGL2 Worker";
        return stats.renderer?.startsWith("Canvas2D");
      }, {choice, mode, trackFallback, direct: process.env.CHECK_WORKER_SOCKET === "1", turn:process.env.RG_TEST_RELAY === "1",
        after:switching ? previous : 0, strictGL:process.env.REQUIRE_WEBGL2 === "1", noGL:process.env.NO_WEBGL === "1",
        strictGPU:process.env.REQUIRE_WEBGPU === "1"}, {timeout:15000}).catch(async e=>{
        console.error(await page.evaluate(()=>{
          const {mode, renderer, ice, state, route, renderFPS, generation}=JSON.parse(document.querySelector("pre")?.textContent||"{}");
          return {mode,renderer,ice,state,route,renderFPS,generation};
        }));
        throw e;
      });
      const info = JSON.parse(await page.locator("pre").textContent());
      if (generation !== undefined && generation !== info.generation) throw Error("Stream restarted");
      const fellBack = trackFallback && info.renderer.startsWith("Canvas2D");
      if (activeRenderer && !switching && activeRenderer !== info.renderer && !fellBack)
        throw Error("Renderer changed");
      activeRenderer = info.renderer;
      generation = info.generation;
      previous = info.rendererVersion;
      if(process.env.STAGES === "1")
        console.error(JSON.stringify({route:info.route,renderer:info.renderer,fellBack,receive:info.videoReceive,renderFPS:info.renderFPS,
          meanRenderFPS:info.meanRenderFPS,backend:info.gpu,hostMs:info.hostMs,decodeP95:info.decodeP95Ms,drawP95:info.drawP95Ms,
          decoderResets:info.decoderResets,queue:info.queue,armed:info.armed,
          rtcIntervalP95:info.rtcIntervalDecodeP95Ms,jitterBufferMs:info.jitterBufferMs,drops:info.drops}));
      await page.getByTitle("統計").click();
    }
    await verify(renderer);
    if (process.env.NO_WEBGL === "1" && !blockedWorkerGL) throw Error("WebGL2 failure not exercised");
    if(process.env.SWITCH_RENDERER === "1") {
      for(const choice of ["Canvas2D", "WebGPU", "Worker"]) {
        await page.locator("nav button").nth(4).click();
        await page.locator("label").filter({hasText:"WSS 描画"}).locator("select").selectOption(choice);
        await page.getByText("設定を適用").click();
        await verify(choice, true);
      }
      await page.getByTitle("入力を開始").click();
    }
    process.on("SIGUSR2", async () => {
      try {
        await verify(renderer);
        console.log("VERIFIED");
      } catch(e) { console.error(e.message); console.log("FAILED"); }
    });
    console.log("READY");
    process.on("SIGTERM", () => browser.close());
  } catch(e) {
    await browser.close();
    throw e;
  }
})();
