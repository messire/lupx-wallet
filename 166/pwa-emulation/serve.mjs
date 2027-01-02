// Static server for the production build with SPA fallback (like vercel.json rewrites). Logs every request.
import http from 'node:http';
import { readFile, stat } from 'node:fs/promises';
import { extname, join, normalize } from 'node:path';
const root = process.argv[2];
const port = Number(process.argv[3] ?? 4200);
const types = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.json': 'application/json', '.webmanifest': 'application/manifest+json', '.svg': 'image/svg+xml', '.png': 'image/png', '.ico': 'image/x-icon', '.woff2': 'font/woff2' };
http.createServer(async (req, res) => {
  const path = decodeURIComponent(new URL(req.url, 'http://x').pathname);
  let file = normalize(join(root, path));
  let fallback = false;
  try { if (!(await stat(file)).isFile()) throw 0; } catch { file = join(root, 'index.html'); fallback = true; }
  console.log(`${new Date().toISOString()} ${req.method} ${req.url} -> ${fallback ? 'index.html(fallback)' : 'file'}`);
  const body = await readFile(file);
  res.writeHead(200, { 'content-type': types[extname(file)] ?? 'application/octet-stream' });
  res.end(body);
}).listen(port, () => console.log('listening', port));
