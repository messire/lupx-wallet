#!/usr/bin/env node
/**
 * Local Frankfurter v2 stand-in for the e2e suite (CI and local runs), so no spec depends on the real rates service.
 * The backend is pointed at it with `ExchangeRates__FrankfurterBaseUrl=http://127.0.0.1:<port>/v2/`; production keeps the
 * default `https://api.frankfurter.dev/v2/` (ExchangeRatesModuleExtensions).
 *
 * The endpoints the backend calls (FrankfurterClient):
 *   GET /v2/currencies                                  → [{iso_code, name}]
 *   GET /v2/rates?base=X&quotes=Y                       → [{date, base, quote, rate}] (today), `[]` when the pair has no rate
 *   GET /v2/rates?base=X&quotes=Y&from=D1&to=D2         → one element a day of the period, `[]` when the pair has no rate
 *   an unknown code → 422 (as the real service).
 *
 * Fixed data: every listed currency except JPY has a rate — USD per unit in `DEFAULT_USD_PER` (EUR → USD 1.08, deliberately
 * not 1.1, see multi-currency.spec.ts). JPY is listed and has no rate at all, so «a currency the application can activate but
 * the source has no rate for» is reproducible (wallet-reserves.spec.ts). A rate is `usdPer[base] / usdPer[quote]` computed as
 * .NET `decimal` division (scale ≤ 28, 96-bit mantissa, ties to even), so the inverse leg the backend stores for a manual rate
 * (`1m / rate`, ManualExchangeRatePolicy) and the stub's answer for the same leg are the same number. Rates are JSON numbers
 * written verbatim, not JS doubles.
 *
 * Control (used by wallet-reserves.spec.ts only; every other spec sees the fixed data):
 *   PUT  /__stub/rates {"usdPer": {"EUR": "1.15"}}  → overrides, a new generation; answers {generation}
 *   POST /__stub/reset                              → the fixed data again, a new generation
 *   GET  /__stub/state                              → {generation, usdPer, currenciesRequests: {<generation>: count}}
 * `currenciesRequests` counts `GET /v2/currencies` by the generation current when it arrived: every refresh pass of the backend
 * starts with that request, so a pass that began after a change answers only the changed rates.
 *
 * Usage: node e2e/support/rates-stub.mjs   (RATES_STUB_PORT, default 5967; binds 127.0.0.1)
 */
import http from 'node:http';

const port = Number(process.env.RATES_STUB_PORT ?? 5967);

const NAMES = {
  USD: 'US Dollar',
  EUR: 'Euro',
  GBP: 'British Pound',
  CHF: 'Swiss Franc',
  RUB: 'Russian Ruble',
  PLN: 'Polish Zloty',
  JPY: 'Japanese Yen',
};

/** USD for one unit. JPY is listed in NAMES and absent here: no rate for any pair with it. */
const DEFAULT_USD_PER = { USD: '1', EUR: '1.08', GBP: '1.25', CHF: '1.12', RUB: '0.011', PLN: '0.25' };

let usdPer = { ...DEFAULT_USD_PER };
let generation = 0;
const currenciesRequests = {};

// ---- .NET decimal division (System.Decimal: value = mantissa / 10^scale, |mantissa| < 2^96, scale ≤ 28) ----

const MAX_MANTISSA = (1n << 96n) - 1n;

function parseDecimal(text) {
  const match = /^(\d+)(?:\.(\d+))?$/.exec(String(text).trim());
  if (!match) throw new Error(`not a positive decimal: ${text}`);
  const fraction = match[2] ?? '';
  return { mantissa: BigInt(match[1] + fraction), scale: fraction.length };
}

/** a / b rounded like `decimal` division: the largest scale ≤ 28 whose mantissa fits 96 bits, ties to even. */
function divide(aText, bText) {
  const a = parseDecimal(aText);
  const b = parseDecimal(bText);
  // a / b = (a.m · 10^b.s) / (b.m · 10^a.s)
  const numerator = a.mantissa * 10n ** BigInt(b.scale);
  const denominator = b.mantissa * 10n ** BigInt(a.scale);
  for (let scale = 28; scale >= 0; scale--) {
    const scaled = numerator * 10n ** BigInt(scale);
    let quotient = scaled / denominator;
    const twice = (scaled % denominator) * 2n;
    if (twice > denominator || (twice === denominator && quotient % 2n === 1n)) quotient += 1n;
    if (quotient <= MAX_MANTISSA) return format(quotient, scale);
  }
  throw new Error(`rate out of range: ${aText} / ${bText}`);
}

function format(mantissa, scale) {
  let digits = mantissa.toString().padStart(scale + 1, '0');
  let text = scale === 0 ? digits : `${digits.slice(0, digits.length - scale)}.${digits.slice(digits.length - scale)}`;
  if (text.includes('.')) text = text.replace(/0+$/, '').replace(/\.$/, '');
  return text;
}

function rateOf(base, quote) {
  if (!(base in usdPer) || !(quote in usdPer)) return null;
  return base === quote ? '1' : divide(usdPer[base], usdPer[quote]);
}

// ---- HTTP ----

function isoDay(date) {
  return date.toISOString().slice(0, 10);
}

function send(res, status, bodyText) {
  res.writeHead(status, { 'content-type': 'application/json' });
  res.end(bodyText);
}

function readJson(req) {
  return new Promise((resolve, reject) => {
    let raw = '';
    req.on('data', (chunk) => (raw += chunk));
    req.on('end', () => {
      try {
        resolve(raw ? JSON.parse(raw) : {});
      } catch (error) {
        reject(error);
      }
    });
  });
}

function rates(url, res) {
  const base = (url.searchParams.get('base') ?? '').toUpperCase();
  const quotes = (url.searchParams.get('quotes') ?? '').toUpperCase().split(',').filter(Boolean);
  if (!(base in NAMES) || quotes.length === 0 || quotes.some((quote) => !(quote in NAMES))) {
    return send(res, 422, JSON.stringify({ message: 'unknown currency' }));
  }
  const from = url.searchParams.get('from');
  const to = url.searchParams.get('to');
  const days = [];
  if (from && to) {
    for (let day = new Date(`${from}T00:00:00Z`); isoDay(day) <= to; day.setUTCDate(day.getUTCDate() + 1)) days.push(isoDay(day));
  } else {
    days.push(isoDay(new Date()));
  }
  const items = [];
  for (const quote of quotes) {
    const rate = rateOf(base, quote);
    if (rate === null) continue;
    for (const date of days) items.push(`{"date":"${date}","base":"${base}","quote":"${quote}","rate":${rate}}`);
  }
  return send(res, 200, `[${items.join(',')}]`);
}

const server = http.createServer(async (req, res) => {
  const url = new URL(req.url ?? '/', 'http://stub');
  try {
    if (req.method === 'GET' && url.pathname === '/v2/currencies') {
      currenciesRequests[generation] = (currenciesRequests[generation] ?? 0) + 1;
      return send(res, 200, JSON.stringify(Object.entries(NAMES).map(([iso_code, name]) => ({ iso_code, name }))));
    }
    if (req.method === 'GET' && url.pathname === '/v2/rates') {
      return rates(url, res);
    }
    if (req.method === 'GET' && url.pathname === '/__stub/state') {
      return send(res, 200, JSON.stringify({ generation, usdPer, currenciesRequests }));
    }
    if (req.method === 'PUT' && url.pathname === '/__stub/rates') {
      const body = await readJson(req);
      const next = { ...usdPer };
      for (const [code, value] of Object.entries(body.usdPer ?? {})) {
        if (!(code in NAMES) || code === 'USD') return send(res, 400, JSON.stringify({ message: `cannot set ${code}` }));
        parseDecimal(value);
        next[code] = String(value);
      }
      usdPer = next;
      generation += 1;
      return send(res, 200, JSON.stringify({ generation }));
    }
    if (req.method === 'POST' && url.pathname === '/__stub/reset') {
      usdPer = { ...DEFAULT_USD_PER };
      generation += 1;
      return send(res, 200, JSON.stringify({ generation }));
    }
    return send(res, 404, '{}');
  } catch (error) {
    return send(res, 400, JSON.stringify({ message: String(error) }));
  }
});

server.listen(port, '127.0.0.1', () => {
  console.log(`rates stub on http://127.0.0.1:${port}/v2/`);
});
