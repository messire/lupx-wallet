// Screenshots of the UI v3 theme mockups (issue #53, stage A).
// Usage: node docs/design/v3/mockups/shared/capture.mjs <outDir> [themeId ...]
// Serves docs/design/v3/mockups statically, opens <theme>/index.html?screen=…&motion=off
// at desktop 1440×900 and mobile 390×844, waits for body[data-ready="1"], saves viewport + full-page PNGs.
import { createServer } from 'node:http';
import { readFile, mkdir, readdir, stat } from 'node:fs/promises';
import { extname, join, resolve, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import { createRequire } from 'node:module';

// Playwright comes from frontend/node_modules (the repo's only package); fall back to a global install.
const FRONTEND = resolve(dirname(fileURLToPath(import.meta.url)), '../../../../../frontend/package.json');
let playwright;
try {
  playwright = createRequire(FRONTEND)('playwright');
} catch {
  playwright = createRequire(import.meta.url)('playwright');
}
const { chromium } = playwright;

const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), '..');
export const SCREENS = ['dashboard', 'wallets', 'wallet-detail', 'operations', 'transfers', 'operation-form', 'funds', 'planning', 'analytics', 'nav', 'states'];
const VIEWPORTS = { desktop: { width: 1440, height: 900 }, mobile: { width: 390, height: 844 } };
const TYPES = { '.html': 'text/html', '.js': 'text/javascript', '.mjs': 'text/javascript', '.css': 'text/css', '.svg': 'image/svg+xml', '.png': 'image/png', '.jpg': 'image/jpeg', '.webp': 'image/webp', '.woff2': 'font/woff2', '.json': 'application/json' };

const outDir = resolve(process.argv[2] ?? 'mockup-shots');
let themes = process.argv.slice(3);
if (!themes.length) {
  themes = [];
  for (const name of await readdir(ROOT)) {
    if (name !== 'shared' && (await stat(join(ROOT, name))).isDirectory()) themes.push(name);
  }
}

const server = createServer(async (req, res) => {
  const path = decodeURIComponent(new URL(req.url, 'http://x').pathname);
  const file = join(ROOT, path.endsWith('/') ? path + 'index.html' : path);
  if (!file.startsWith(ROOT)) return res.writeHead(403).end();
  try {
    const body = await readFile(file);
    res.writeHead(200, { 'content-type': TYPES[extname(file)] ?? 'application/octet-stream' }).end(body);
  } catch {
    res.writeHead(404).end();
  }
});
await new Promise((r) => server.listen(0, '127.0.0.1', r));
const port = server.address().port;

const browser = await chromium.launch();
const problems = [];
for (const theme of themes) {
  await mkdir(join(outDir, theme), { recursive: true });
  for (const [vp, size] of Object.entries(VIEWPORTS)) {
    const page = await browser.newPage({ viewport: size, deviceScaleFactor: 1 });
    // Mockups must be self-contained: no external network (fonts/images are local or system).
    await page.route(/^(?!http:\/\/127\.0\.0\.1)/, (route) => { problems.push(`${theme}: external request ${route.request().url()}`); route.abort(); });
    page.on('pageerror', (e) => problems.push(`${theme}/${vp}: ${e.message}`));
    for (const screen of SCREENS) {
      await page.goto(`http://127.0.0.1:${port}/${theme}/index.html?screen=${screen}&motion=off`);
      await page.waitForSelector('body[data-ready="1"]', { timeout: 10000 }).catch(() => problems.push(`${theme}/${vp}/${screen}: not ready`));
      await page.waitForTimeout(150);
      const overflow = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
      if (overflow > 1) problems.push(`${theme}/${vp}/${screen}: horizontal overflow ${overflow}px`);
      await page.screenshot({ path: join(outDir, theme, `${vp}_${screen}.png`) });
      await page.screenshot({ path: join(outDir, theme, `${vp}_${screen}_full.png`), fullPage: true });
    }
    await page.close();
  }
  console.log(`captured ${theme}`);
}
await browser.close();
server.close();
if (problems.length) {
  console.log('PROBLEMS:\n' + problems.join('\n'));
  process.exitCode = 1;
}
