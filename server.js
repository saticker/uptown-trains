// Optional local server: serves this folder and proxies the MTA feeds,
// for browsers that block fetching the MTA directly (CORS).
// Usage: node server.js   then open http://localhost:8080
import http from 'node:http';
import { readFile } from 'node:fs/promises';
import { extname, join, normalize } from 'node:path';
import { fileURLToPath } from 'node:url';
import { FEEDS } from './gtfs.js';

const dir = fileURLToPath(new URL('.', import.meta.url));
const PORT = process.env.PORT || 8080;
const TYPES = { '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.css': 'text/css; charset=utf-8',
  '.svg': 'image/svg+xml', '.png': 'image/png' };

http.createServer(async (req, res) => {
  const path = new URL(req.url, 'http://x').pathname;
  try {
    const feed = path.match(/^\/feed\/(\w+)$/);
    if (feed && FEEDS[feed[1]]) {
      const upstream = await fetch(FEEDS[feed[1]]);
      res.writeHead(upstream.status, { 'Content-Type': 'application/x-protobuf', 'Cache-Control': 'no-store' });
      return res.end(Buffer.from(await upstream.arrayBuffer()));
    }
    const file = normalize(join(dir, path.endsWith('/') ? path + 'index.html' : path));
    if (!file.startsWith(dir)) throw Object.assign(new Error(), { code: 'ENOENT' });
    const body = await readFile(file);
    res.writeHead(200, { 'Content-Type': TYPES[extname(file)] || 'application/octet-stream' });
    res.end(body);
  } catch (e) {
    res.writeHead(e.code === 'ENOENT' ? 404 : 502);
    res.end(e.code === 'ENOENT' ? 'Not found' : String(e.message));
  }
}).listen(PORT, () => console.log(`Uptown trains: http://localhost:${PORT}`));
