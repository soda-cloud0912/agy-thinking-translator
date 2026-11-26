import fs from 'node:fs';
import path from 'node:path';
import http from 'node:http';
import { ROOT_DIR, TranslationCache, loadConfig, sanitizeConfig, saveConfig } from './config.mjs';
import { resolveProxyUrl, translateText } from './translator.mjs';
import { TranscriptWatcher } from './watcher.mjs';

const PUBLIC_DIR = path.join(ROOT_DIR, 'public');
const MIME_TYPES = {
  '.html': 'text/html; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.js': 'application/javascript; charset=utf-8',
  '.json': 'application/json; charset=utf-8'
};

let config = loadConfig();
const cache = new TranslationCache(1000);
const watcher = new TranscriptWatcher(() => config, cache);
const sseClients = new Set();
const pendingWindowCmds = [];
const windowCmdWaiters = new Set();
let shuttingDown = false;

function pushWindowCmd(cmd) {
  if (windowCmdWaiters.size > 0) {
    const waiter = windowCmdWaiters.values().next().value;
    windowCmdWaiters.delete(waiter);
    waiter(cmd);
  } else {
    pendingWindowCmds.push(cmd);
  }
}

function broadcast(eventName, data) {
  const payload = `event: ${eventName}\ndata: ${JSON.stringify(data)}\n\n`;
  for (const res of sseClients) {
    try {
      res.write(payload);
    } catch {
      sseClients.delete(res);
    }
  }
}

watcher.on('sessions_updated', sessions => broadcast('sessions_updated', sessions));
watcher.on('session_changed', data => broadcast('session_changed', data));
watcher.on('items_added', items => broadcast('items_added', items));
watcher.on('item_updated', item => broadcast('item_updated', item));

function getSnapshotState() {
  return {
    config,
    sessions: watcher.sessions,
    activeSessionId: watcher.activeSessionId,
    followLatest: watcher.followLatest,
    items: watcher.items,
    proxyUrl: resolveProxyUrl(config),
    shuttingDown
  };
}

function readJsonBody(req) {
  return new Promise((resolve, reject) => {
    const chunks = [];
    let size = 0;
    req.on('data', chunk => {
      size += chunk.length;
      if (size > 1024 * 1024) {
        reject(new Error('Body too large'));
        req.destroy();
        return;
      }
      chunks.push(chunk);
    });
    req.on('end', () => {
      try {
        const raw = Buffer.concat(chunks).toString('utf8').trim();
        resolve(raw ? JSON.parse(raw) : {});
      } catch (err) {
        reject(err);
      }
    });
    req.on('error', reject);
  });
}

function sendJson(res, statusCode, data) {
  const body = JSON.stringify(data);
  res.writeHead(statusCode, {
    'Content-Type': 'application/json; charset=utf-8',
    'Cache-Control': 'no-store'
  });
  res.end(body);
}

function serveStatic(reqPath, res) {
  const rel = reqPath === '/' ? 'index.html' : reqPath.replace(/^\/+/, '');
  const fullPath = path.resolve(PUBLIC_DIR, rel);
  if (!fullPath.startsWith(PUBLIC_DIR) || !fs.existsSync(fullPath)) {
    res.writeHead(404);
    res.end('Not Found');
    return;
  }
  const ext = path.extname(fullPath).toLowerCase();
  res.writeHead(200, {
    'Content-Type': MIME_TYPES[ext] || 'application/octet-stream',
    'Cache-Control': 'no-store'
  });
  fs.createReadStream(fullPath).pipe(res);
}

const server = http.createServer(async (req, res) => {
  const url = new URL(req.url || '/', 'http://127.0.0.1');
  const pathname = url.pathname;

  try {
    if (req.method === 'GET' && pathname === '/api/events') {
      res.writeHead(200, {
        'Content-Type': 'text/event-stream; charset=utf-8',
        'Cache-Control': 'no-cache',
        Connection: 'keep-alive'
      });
      res.write(`event: init\ndata: ${JSON.stringify(getSnapshotState())}\n\n`);
      sseClients.add(res);
      req.on('close', () => sseClients.delete(res));
      return;
    }

    if (req.method === 'GET' && pathname === '/api/state') {
      sendJson(res, 200, getSnapshotState());
      return;
    }

    if (req.method === 'POST' && pathname === '/api/config') {
      const body = await readJsonBody(req);
      config = saveConfig({ ...config, ...body });
      const snapshot = getSnapshotState();
      broadcast('config_updated', { config: snapshot.config, proxyUrl: snapshot.proxyUrl });
      sendJson(res, 200, { ok: true, config: snapshot.config, proxyUrl: snapshot.proxyUrl });
      return;
    }

    if (req.method === 'POST' && pathname === '/api/session') {
      const body = await readJsonBody(req);
      watcher.setSession({
        followLatest: body.followLatest !== false,
        sessionId: body.sessionId || ''
      });
      sendJson(res, 200, {
        ok: true,
        activeSessionId: watcher.activeSessionId,
        followLatest: watcher.followLatest
      });
      return;
    }

    if (req.method === 'POST' && pathname === '/api/retranslate') {
      const body = await readJsonBody(req);
      if (!body.id) {
        sendJson(res, 400, { ok: false, error: 'Missing id' });
        return;
      }
      const item = await watcher.retranslate(body.id);
      sendJson(res, 200, { ok: true, item });
      return;
    }

    if (req.method === 'POST' && pathname === '/api/test-translate') {
      const body = await readJsonBody(req);
      const tempConfig = sanitizeConfig({ ...config, ...(body.config || {}) });
      const sample = 'Evaluating protocol constraints before editing the configuration file.';
      const t0 = Date.now();
      const translated = await translateText(sample, tempConfig, null, { skipCache: true });
      sendJson(res, 200, {
        ok: true,
        sample,
        translated,
        elapsedMs: Date.now() - t0,
        proxyUrl: resolveProxyUrl(tempConfig)
      });
      return;
    }

    if (req.method === 'POST' && pathname === '/api/window-action') {
      const body = await readJsonBody(req);
      const action = String(body.action || '');
      if (action === 'drag') {
        pushWindowCmd({ action: 'drag' });
      } else if (action === 'resize') {
        const edge = String(body.edge || '');
        if (['left', 'right', 'bottom', 'bl', 'br'].includes(edge)) {
          pushWindowCmd({ action: 'resize', edge });
        }
      } else if (action === 'opacity') {
        const v = Number(body.value);
        if (Number.isFinite(v)) {
          const clamped = Math.round(Math.min(1, Math.max(0, v)) * 100) / 100;
          pushWindowCmd({ action: 'opacity', value: clamped });
        }
      } else if (action === 'close') {
        pushWindowCmd({ action: 'close' });
        sendJson(res, 200, { ok: true });
        setTimeout(() => shutdown(), 120);
        return;
      }
      sendJson(res, 200, { ok: true });
      return;
    }

    if (req.method === 'GET' && pathname === '/api/window-cmd') {
      if (pendingWindowCmds.length > 0) {
        sendJson(res, 200, pendingWindowCmds.shift());
        return;
      }
      const cmd = await new Promise(resolve => {
        let timer = null;
        const finish = payload => {
          if (timer) clearTimeout(timer);
          windowCmdWaiters.delete(finish);
          resolve(payload);
        };
        timer = setTimeout(() => finish({ action: 'noop' }), 15000);
        windowCmdWaiters.add(finish);
        req.on('close', () => finish({ action: 'noop' }));
      });
      sendJson(res, 200, cmd);
      return;
    }

    if (req.method === 'POST' && pathname === '/api/shutdown') {
      shuttingDown = true;
      sendJson(res, 200, { ok: true });
      shutdown();
      return;
    }

    if (req.method === 'GET') {
      serveStatic(pathname, res);
      return;
    }

    sendJson(res, 404, { ok: false, error: 'Not Found' });
  } catch (err) {
    sendJson(res, 500, { ok: false, error: err?.message || String(err) });
  }
});

const heartbeat = setInterval(() => {
  for (const res of sseClients) {
    try {
      res.write(': ping\n\n');
    } catch {
      sseClients.delete(res);
    }
  }
}, 20000);
if (typeof heartbeat.unref === 'function') heartbeat.unref();

function shutdown() {
  shuttingDown = true;
  watcher.stop();
  cache.flushNow();
  for (const waiter of [...windowCmdWaiters]) {
    waiter({ action: 'close' });
  }
  windowCmdWaiters.clear();
  for (const res of sseClients) {
    try {
      res.end();
    } catch {
      // ignore
    }
  }
  sseClients.clear();
  server.close(() => {
    process.exit(0);
  });
  setTimeout(() => process.exit(0), 1000).unref();
}

process.on('SIGINT', shutdown);
process.on('SIGTERM', shutdown);

async function listenWithFallback(startPort, maxTries = 20) {
  for (let i = 0; i < maxTries; i += 1) {
    const port = startPort + i;
    try {
      await new Promise((resolve, reject) => {
        const onErr = err => {
          server.off('error', onErr);
          reject(err);
        };
        server.once('error', onErr);
        server.listen(port, '127.0.0.1', () => {
          server.off('error', onErr);
          resolve();
        });
      });
      return port;
    } catch (err) {
      if (err?.code !== 'EADDRINUSE') throw err;
    }
  }
  throw new Error(`No available port starting at ${startPort}`);
}

const portFileArgIndex = process.argv.indexOf('--port-file');
const portFile = portFileArgIndex >= 0 ? process.argv[portFileArgIndex + 1] : '';

watcher.start();
const actualPort = await listenWithFallback(config.port);
if (portFile) {
  fs.mkdirSync(path.dirname(portFile), { recursive: true });
  fs.writeFileSync(portFile, String(actualPort), 'utf8');
}
console.log(`READY ${actualPort}`);
