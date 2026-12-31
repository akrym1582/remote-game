// Run from repository root after npm ci in src/Web.
const {chromium} = require("../src/Web/node_modules/playwright");
const assert = require("node:assert/strict");
(async () => {
  const browser = await chromium.launch({executablePath: process.env.CHROMIUM});
  try {
    const page = await browser.newPage({viewport:{width:360,height:740}});
    let state="deallocated", action="", accept=false;
    page.on("dialog", d => accept ? d.accept() : d.dismiss());
    await page.route("https://game.test/**", route => {
      const req = route.request(), path = new URL(req.url()).pathname;
      if(path==="/vm") return route.fulfill({json:{state}});
      if(path.startsWith("/vm/")){
        action = path.slice(4);
        assert.equal(req.method(),"POST");
        assert.equal(req.headers()["x-rg-confirm"],action);
        return route.fulfill({status:202});
      }
      return route.fulfill({path:"src/AppService/wwwroot"+path});
    });
    await page.goto("https://game.test/console.html");
    await page.click("#start");
    assert.equal(action,"");
    accept=true;
    await page.click("#start");
    await page.getByText("操作を受け付けました").waitFor();
    assert.equal(action,"start");
    state="running";
    await page.reload();
    await page.click("#stop");
    await page.getByText("操作を受け付けました").waitFor();
    assert.equal(action,"deallocate");
    assert(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
    console.log("mobile VM console and confirmations passed");
  } finally { await browser.close(); }
})().catch(err=>{console.error(err);process.exitCode=1});
