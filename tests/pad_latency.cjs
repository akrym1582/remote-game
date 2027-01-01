// Run from repository root under Xvfb. Synthetic browser input, no driver or network.
const ts = require("../src/Web/node_modules/typescript");
const {chromium} = require("../src/Web/node_modules/playwright");
const {execFileSync} = require("node:child_process");
const path = "src/Web/input.ts";
const baseline = execFileSync("git", ["show", "a948aa6:" + path], {encoding:"utf8"});
const current = require("node:fs").readFileSync(path, "utf8");

(async () => {
  const browser = await chromium.launch({headless:false, executablePath:process.env.CHROMIUM || "/usr/bin/chromium"});
  try {
    console.log("poll,run,sample,ms");
    for (const [run, old] of [true,false,false,true].entries()) {
      const page = await browser.newPage();
      await page.setContent("<body>Test</body>");
      await page.bringToFront();
      // A newly opened Xvfb tab can still receive a resize or focus change,
      // which correctly disarms the application. Let the viewport settle
      // before arming either build. Keep all release handlers active.
      await page.waitForFunction(() => document.hasFocus() && document.visibilityState === "visible");
      await page.evaluate(() => new Promise(done =>
        requestAnimationFrame(() => requestAnimationFrame(() => requestAnimationFrame(done)))));
      page.on("pageerror", error=>console.error(error));
      const js = ts.transpileModule(old ? baseline : current, {
        compilerOptions:{target:ts.ScriptTarget.ES2022,module:ts.ModuleKind.CommonJS}
      }).outputText;
      await page.addScriptTag({content:"{const exports={};"+js+";window.testControls=exports.controls;}"});
      const times = await page.evaluate(async () => {
        const button = {value:0};
        Object.defineProperty(navigator, "getGamepads", {value:()=>[{buttons:[button], axes:[]}]});
        let finish, seed=19, count=0;
        const c = window.testControls(document.body, {
          mapping:"0,1,2,3,4,5,6,7,8,9,10,11,12,13,14,15",stable:false,pad:true,dead:.12,scale:1
        }, p=>{ count++; if (p[1]===3 && (p[13]&1)===button.value) finish?.(performance.now()); });
        c.arm();
        const result=[];
        for (let i=0;i<29;i++) {
          seed=seed*16807%2147483647;
          await new Promise(r=>setTimeout(r,10+seed%36));
          const start=performance.now();
          button.value ^= 1;
          const end=await new Promise((resolve,reject)=>{
            const timer=setTimeout(()=>reject(Error("pad timeout "+[i,count,c.connected,document.visibilityState])),1000);
            finish=t=>{clearTimeout(timer);resolve(t);};
          });
          if (i>=4) result.push(end-start);
        }
        c.close();
        return result;
      });
      times.forEach((t,i)=>console.log([old?"raf":"5ms",run+1,i+1,t.toFixed(3)].join(",")));
      await page.close();
    }
  } finally { await browser.close(); }
})();
