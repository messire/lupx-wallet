import { test, expect, devices, type Page, type BrowserContext } from '@playwright/test';
import { readFileSync, writeFileSync } from 'node:fs';

// EMULATION ONLY: Chromium + Pixel 7 device profile, production build with the Angular service worker,
// `display-mode: standalone` emulated through CDP. Not a physical device, not an installed PWA, not WebKit, not real Google.
const DIST = '/home/user/wt-i166/frontend/dist/lupex-wallet-web/browser';
const FE_LOG = '/tmp/v166pwa/fe.log';
const { defaultBrowserType: _b, ...pixel } = devices['Pixel 7'] as typeof devices['Pixel 7'] & { defaultBrowserType?: string };

test.use({ ...pixel, serviceWorkers: 'allow' });
test.describe.configure({ mode: 'serial' });

let cdpDisplayModeSupported: boolean | undefined;
async function emulateStandalone(context: BrowserContext, page: Page): Promise<void> {
  const cdp = await context.newCDPSession(page);
  await cdp.send('Emulation.setEmulatedMedia', { features: [{ name: 'display-mode', value: 'standalone' }] }).catch(() => undefined);
  const viaCdp = await page.evaluate(() => (window as any).__nativeStandalone?.());
  if (cdpDisplayModeSupported === undefined) { cdpDisplayModeSupported = viaCdp; console.log('CDP display-mode emulation supported:', viaCdp); }
  expect(await page.evaluate(() => matchMedia('(display-mode: standalone)').matches)).toBe(true);
}

// Shim (EMULATION): this Chromium ignores `display-mode` in Emulation.setEmulatedMedia, so matchMedia and
// navigator.standalone are patched before any app script. The app itself does not read display-mode (grep), so this
// only proves the flow does not depend on it.
async function installStandaloneShim(context: BrowserContext): Promise<void> {
  await context.addInitScript(() => {
    const native = window.matchMedia.bind(window);
    (window as any).__nativeStandalone = () => native('(display-mode: standalone)').matches;
    window.matchMedia = (q: string) => (/display-mode:\s*standalone/.test(q) ? { ...native(q), matches: true, media: q } as MediaQueryList : native(q));
    Object.defineProperty(navigator, 'standalone', { value: true });
  });
}

async function controller(page: Page): Promise<string | null> {
  return page.evaluate(() => navigator.serviceWorker.controller?.scriptURL ?? null);
}

async function cacheUrls(page: Page): Promise<string[]> {
  return page.evaluate(async () => {
    const out: string[] = [];
    for (const name of await caches.keys()) {
      const cache = await caches.open(name);
      for (const req of await cache.keys()) out.push(`${name} ${req.url}`);
    }
    return out;
  });
}

const swState = (page: Page) => page.evaluate(() => fetch('/ngsw/state').then((r) => r.text()));
const feLogLines = () => readFileSync(FE_LOG, 'utf8').split('\n');

async function ensureSwControls(page: Page): Promise<void> {
  await page.goto('/login');
  await page.evaluate(() => navigator.serviceWorker.ready.then(() => undefined));
  await page.reload();
  await expect.poll(() => controller(page), { timeout: 45_000 }).toMatch(/\/ngsw-worker\.js$/);
  await expect.poll(() => swState(page), { timeout: 30_000 }).toContain('Driver state: NORMAL');
}

test('SW active + standalone: Google sign-in, callback, reload, new window, logout', async ({ context, page }) => {
  await installStandaloneShim(context);
  await ensureSwControls(page);
  await emulateStandalone(context, page);
  await page.evaluate(() => localStorage.clear());
  await page.reload();
  await emulateStandalone(context, page);
  console.log('controller:', await controller(page));

  const navs: { url: string; fromSW: boolean; status: number }[] = [];
  page.on('response', (r) => {
    if (r.request().isNavigationRequest()) navs.push({ url: r.url(), fromSW: r.fromServiceWorker(), status: r.status() });
  });
  const logStart = feLogLines().length;

  await page.getByRole('button', { name: 'Войти через Google' }).tap();
  await expect(page).toHaveURL(/\/dashboard$/);
  await expect(page.getByRole('heading', { level: 1, name: 'Главная' })).toBeVisible();

  console.log('navigations:', JSON.stringify(navs, null, 1));
  const callbackNav = navs.find((n) => new URL(n.url).pathname === '/auth/callback');
  expect(callbackNav, 'SPA callback navigation observed').toBeTruthy();
  expect(callbackNav!.fromSW, 'SPA /auth/callback is answered by the SW (app shell index.html)').toBe(true);
  const backendCallback = navs.find((n) => n.url.startsWith('http://localhost:5086/api/v1/auth/google/callback'));
  expect(backendCallback, 'backend callback navigation observed').toBeTruthy();
  expect(backendCallback!.fromSW, 'backend callback (other origin) is never answered by the SW').toBe(false);

  const served = feLogLines().slice(logStart).filter(Boolean);
  console.log('static server requests during sign-in:', JSON.stringify(served));
  expect(served.some((l) => l.includes('/auth/callback'))).toBe(false); // SW answered it from the shell
  expect(readFileSync(FE_LOG, 'utf8')).not.toContain('code=');

  expect(page.url()).not.toContain('code=');
  expect(await page.evaluate(() => window.location.hash)).toBe('');
  const token = await page.evaluate(() => localStorage.getItem('lupexwallet.auth.token'));
  const payload = JSON.parse(Buffer.from(token!.split('.')[1], 'base64url').toString('utf8'));
  expect(payload).toMatchObject({ amr: 'google' });
  expect(await page.evaluate(() => sessionStorage.getItem('lupexwallet.auth.google.verifier'))).toBeNull();

  const cached = await cacheUrls(page);
  console.log('cache storage entries:', cached.length);
  const bad = cached.filter((u) => /:5086|:5966|\/api\/|\/auth\/|code=/.test(u.split(' ')[1]));
  console.log('suspicious cache entries:', JSON.stringify(bad));
  expect(bad).toEqual([]);

  // reload in standalone
  await page.reload();
  await emulateStandalone(context, page);
  await expect(page).toHaveURL(/\/dashboard$/);
  await expect(page.getByRole('heading', { level: 1, name: 'Главная' })).toBeVisible();
  expect(await controller(page)).toMatch(/ngsw-worker\.js$/);

  // new window of the same context (emulates relaunching the installed app with start_url "/")
  const second = await context.newPage();
  await second.goto('/');
  await emulateStandalone(context, second);
  await expect(second).toHaveURL(/\/dashboard$/);
  await expect(second.getByRole('heading', { level: 1, name: 'Главная' })).toBeVisible();
  expect(await controller(second)).toMatch(/ngsw-worker\.js$/);
  await second.close();

  // logout
  await page.goto('/settings/appearance');
  await page.getByRole('button', { name: 'Выйти из приложения' }).tap();
  await expect(page).toHaveURL(/\/login$/);
  expect(await page.evaluate(() => localStorage.getItem('lupexwallet.auth.token'))).toBeNull();
  await page.reload();
  await expect(page).toHaveURL(/\/login$/);
  await page.goto('/dashboard');
  await expect(page).toHaveURL(/\/login/);
  const third = await context.newPage();
  await third.goto('/');
  await expect(third).toHaveURL(/\/login/);
  await third.close();
  await page.screenshot({ path: '/tmp/v166pwa/after-logout.png' });
});

test('SW active: replayed callback and cancel at the provider', async ({ context, page }) => {
  await installStandaloneShim(context);
  await ensureSwControls(page);
  await emulateStandalone(context, page);
  await page.evaluate(() => localStorage.clear());
  await page.reload();
  const callbacks: string[] = [];
  page.on('request', (r) => { if (r.url().includes('/auth/google/callback?')) callbacks.push(r.url()); });
  await page.getByRole('button', { name: 'Войти через Google' }).tap();
  await expect(page).toHaveURL(/\/dashboard$/);
  await page.evaluate(() => localStorage.clear());
  await page.goto(callbacks[0]);
  await expect(page).toHaveURL(/\/login\?error=invalid_state$/);

  await page.request.post('http://localhost:5966/__deny-next');
  await page.getByRole('button', { name: 'Войти через Google' }).tap();
  await expect(page).toHaveURL(/\/login\?error=cancelled$/);
  await expect(page.getByRole('alert')).toHaveText('Вход через Google отменён.');
});

test('a new app version published while the user is at the provider does not break the sign-in', async ({ context, page }) => {
  await installStandaloneShim(context);
  const manifestPath = `${DIST}/ngsw.json`;
  const original = readFileSync(manifestPath, 'utf8');
  try {
    await ensureSwControls(page);
    await emulateStandalone(context, page);
    await page.evaluate(() => localStorage.clear());
    await page.reload();
    const versionEvents: string[] = [];
    page.on('console', (m) => versionEvents.push(m.text()));
    let loads = 0;
    page.on('load', () => { loads++; console.log('load #' + loads + ':', page.url()); });
    // "deploy": same files, different manifest (appData) => a new SW version hash
    const next = JSON.parse(original);
    next.appData = { verification: `v2-${Date.now()}` };
    writeFileSync(manifestPath, JSON.stringify(next, null, 2));

    await page.getByRole('button', { name: 'Войти через Google' }).tap();
    await expect(page).toHaveURL(/\/dashboard$/);
    // give the SW time to detect and download the update (idle check after navigation) and the app time to apply it
    await page.waitForTimeout(15_000);
    const state = await swState(page);
    console.log('ngsw state after deploy:', state.split('\n').slice(0, 12).join(' | '));
    console.log('page loads after tap:', loads);
    await expect(page).toHaveURL(/\/dashboard$/);
    expect(await page.evaluate(() => localStorage.getItem('lupexwallet.auth.token'))).not.toBeNull();
    const appData = await page.evaluate(async () => {
      const r = await fetch('/ngsw.json?ngsw-cache-bust=' + Math.random());
      return (await r.json()).appData;
    });
    console.log('served appData:', JSON.stringify(appData));
  } finally {
    writeFileSync(manifestPath, original);
  }
});
