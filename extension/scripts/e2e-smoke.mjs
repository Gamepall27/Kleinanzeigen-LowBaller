/**
 * End-to-end smoke test: loads the built extension into Chrome, serves a synthetic Kleinanzeigen
 * result page (network requests to kleinanzeigen.de are intercepted, nothing is fetched from the site),
 * clicks a badge and takes screenshots. Requires a running backend on http://localhost:5080.
 *
 *   npm run build && node scripts/e2e-smoke.mjs [output-dir]
 *
 * EXTENSION_DIR tests another unpacked build, e.g. EXTENSION_DIR=dist-edge after npm run build:edge.
 */
import { mkdirSync } from 'node:fs';
import { resolve } from 'node:path';
import { chromium } from 'playwright';

const extensionPath = resolve(import.meta.dirname, '..', process.env.EXTENSION_DIR ?? 'dist');
const outDir = resolve(process.argv[2] ?? 'e2e-output');
mkdirSync(outDir, { recursive: true });

const card = (id, title, price, extra = '') => `
<li><article class="flex justify-between p-medium" data-adid="${id}" data-href="/s-anzeige/test/${id}-173-1">
  <div style="width:200px;height:150px;background:#eee;border-radius:8px"></div>
  <div style="flex:1;padding-left:16px;overflow:hidden">
    <div style="display:flex;justify-content:space-between;color:#666"><span>10115 Mitte</span><span>Heute, 13:47</span></div>
    <h3 style="margin:6px 0"><a href="/s-anzeige/test/${id}-173-1">${title}</a></h3>
    <p style="color:#555">Gepflegtes Gerät, Details siehe Bilder...</p>
    <div style="display:flex;align-items:center"><p style="font-weight:bold;font-size:18px;margin:6px 0">${price}</p>${extra}</div>
  </div>
</article></li>`;

const html = `<!doctype html><html lang="de"><head><meta charset="utf-8"><title>Test</title>
<style>body{font-family:Arial;margin:0;background:#f4f4f4} ul{list-style:none;padding:16px;max-width:820px;margin:auto} li{background:#fff;margin-bottom:8px;border-radius:8px} article{display:flex;padding:16px}</style></head>
<body><ul id="srchrslt-adtable">
${card('9001', 'Apple iPhone 15 Pro 256GB Titan Blau, Akku 89%, mit OVP', '650 € VB')}
${card('9002', 'PS5 Digital Edition + 2 Controller', '260 € VB')}
${card('9003', 'RTX 4090 Founders Edition', '1.950 €')}
${card('9004', 'Hülle für iPhone 15 Pro', '10 €')}
${card('9005', 'Wohnzimmer Sofa', '120 €')}
</ul></body></html>`;

const context = await chromium.launchPersistentContext('', {
  headless: true,
  executablePath: process.env.CHROME_PATH,
  args: [`--disable-extensions-except=${extensionPath}`, `--load-extension=${extensionPath}`, '--headless=new'],
  viewport: { width: 1100, height: 900 },
});

await context.route('https://www.kleinanzeigen.de/**', (route) => route.fulfill({ status: 200, contentType: 'text/html', body: html }));

const page = await context.newPage();
page.on('console', (message) => console.log(`[page:${message.type()}]`, message.text()));
await page.goto('https://www.kleinanzeigen.de/s-iphone/k0');
await page.waitForSelector('[data-lowballer-host="9001"]', { timeout: 15000 });
await page.screenshot({ path: `${outDir}/1-initial.png` });

for (const id of ['9001', '9002', '9003', '9004', '9005']) {
  await page.locator(`[data-lowballer-host="${id}"] button`).click();
  await page.waitForTimeout(800);
  await page.keyboard.press('Escape');
}
await page.waitForTimeout(500);
await page.screenshot({ path: `${outDir}/2-analysed.png` });

await page.locator('[data-lowballer-host="9001"] button').first().click();
await page.waitForTimeout(500);
await page.screenshot({ path: `${outDir}/3-panel.png` });

const badgeTexts = await page.$$eval('[data-lowballer-host]', (hosts) => hosts.map((h) => `${h.getAttribute('data-lowballer-host')}: ${h.shadowRoot?.textContent?.slice(0, 140)}`));
console.log(badgeTexts.join('\n'));
await context.close();
