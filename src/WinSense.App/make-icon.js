// Makes app.ico from the two SVG files: node make-icon.js (needs Playwright)
const { chromium } = require('playwright'), fs = require('fs'), path = require('path');
(async () => {
  const browser = await chromium.launch(), images = [];
  for (const size of [16, 20, 24, 32, 48, 64, 256]) {
    const svg = fs.readFileSync(path.join(__dirname, size <= 32 ? 'app-small.svg' : 'app.svg'), 'utf8');
    const page = await browser.newPage({ viewport: { width: size, height: size } });
    await page.setContent(`<style>*{margin:0}svg{display:block;width:${size}px;height:${size}px}</style>${svg}`);
    images.push([size, await page.screenshot({ omitBackground: true })]);
    await page.close();
  }
  await browser.close();
  const head = Buffer.alloc(6 + 16 * images.length);
  head.writeUInt16LE(1, 2); head.writeUInt16LE(images.length, 4);
  let at = head.length;
  images.forEach(([size, png], i) => {
    const o = 6 + 16 * i;
    head[o] = head[o + 1] = size % 256;
    head.writeUInt16LE(1, o + 4); head.writeUInt16LE(32, o + 6);
    head.writeUInt32LE(png.length, o + 8); head.writeUInt32LE(at, o + 12);
    at += png.length;
  });
  fs.writeFileSync(path.join(__dirname, 'app.ico'), Buffer.concat([head, ...images.map(i => i[1])]));
})();
