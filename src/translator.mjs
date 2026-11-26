import http from 'node:http';
import https from 'node:https';
import tls from 'node:tls';
import { execFileSync } from 'node:child_process';
import { buildCacheKey } from './config.mjs';

let cachedSystemProxy = { value: '', checkedAt: 0 };
const inFlight = new Map();

function normalizeProxyString(raw) {
  let s = String(raw || '').trim();
  if (!s) return '';
  if (s.includes('=')) {
    const parts = s.split(';').map(p => p.trim()).filter(Boolean);
    const map = {};
    for (const part of parts) {
      const idx = part.indexOf('=');
      if (idx > 0) {
        map[part.slice(0, idx).trim().toLowerCase()] = part.slice(idx + 1).trim();
      }
    }
    s = map.https || map.http || '';
  }
  if (!s) return '';
  if (!/^https?:\/\//i.test(s)) {
    s = `http://${s}`;
  }
  try {
    const u = new URL(s);
    if (!u.hostname || !u.port) return '';
    return u.toString().replace(/\/$/, '');
  } catch {
    return '';
  }
}

function readWindowsSystemProxy() {
  const now = Date.now();
  if (now - cachedSystemProxy.checkedAt < 30_000) {
    return cachedSystemProxy.value;
  }
  let result = '';
  try {
    const regKey = 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Internet Settings';
    const enableOut = execFileSync('reg', ['query', regKey, '/v', 'ProxyEnable'], {
      encoding: 'utf8',
      windowsHide: true,
      timeout: 2000
    });
    const enabled = /ProxyEnable\s+REG_DWORD\s+0x1\b/i.test(enableOut);
    if (enabled) {
      const serverOut = execFileSync('reg', ['query', regKey, '/v', 'ProxyServer'], {
        encoding: 'utf8',
        windowsHide: true,
        timeout: 2000
      });
      const m = serverOut.match(/ProxyServer\s+REG_SZ\s+(.+)/i);
      if (m) {
        result = normalizeProxyString(m[1]);
      }
    }
  } catch {
    result = '';
  }
  cachedSystemProxy = { value: result, checkedAt: now };
  return result;
}

export function resolveProxyUrl(config) {
  const mode = config?.proxyMode || 'system';
  if (mode === 'direct') return '';
  if (mode === 'custom') return normalizeProxyString(config?.customProxy || '');

  const envProxy = process.env.HTTPS_PROXY || process.env.https_proxy || process.env.HTTP_PROXY || process.env.http_proxy;
  if (envProxy) {
    const normalized = normalizeProxyString(envProxy);
    if (normalized) return normalized;
  }
  if (process.platform === 'win32') {
    return readWindowsSystemProxy();
  }
  return '';
}

function openConnectTunnel(proxyUrl, targetHost, targetPort, timeoutMs) {
  return new Promise((resolve, reject) => {
    const pUrl = new URL(proxyUrl);
    const req = http.request({
      host: pUrl.hostname,
      port: Number(pUrl.port || 80),
      method: 'CONNECT',
      path: `${targetHost}:${targetPort}`,
      headers: {
        Host: `${targetHost}:${targetPort}`
      },
      timeout: timeoutMs
    });

    req.on('connect', (res, socket) => {
      if (res.statusCode >= 200 && res.statusCode < 300) {
        resolve(socket);
      } else {
        socket.destroy();
        reject(new Error(`Proxy CONNECT failed: HTTP ${res.statusCode}`));
      }
    });
    req.on('timeout', () => {
      req.destroy(new Error('Proxy CONNECT timeout'));
    });
    req.on('error', reject);
    req.end();
  });
}

export async function requestUrl(targetUrl, options = {}, proxyUrl = '') {
  const {
    method = 'GET',
    headers = {},
    body = null,
    timeoutMs = 15000
  } = options;

  const urlObj = new URL(targetUrl);
  const isHttps = urlObj.protocol === 'https:';
  const targetPort = Number(urlObj.port || (isHttps ? 443 : 80));

  if (proxyUrl && isHttps) {
    const tunnelSocket = await openConnectTunnel(proxyUrl, urlObj.hostname, targetPort, timeoutMs);
    const tlsSocket = tls.connect({
      socket: tunnelSocket,
      servername: urlObj.hostname
    });
    return new Promise((resolve, reject) => {
      const req = https.request(
        {
          hostname: urlObj.hostname,
          port: targetPort,
          path: urlObj.pathname + urlObj.search,
          method,
          headers,
          createConnection: () => tlsSocket,
          timeout: timeoutMs
        },
        res => {
          const chunks = [];
          res.on('data', c => chunks.push(c));
          res.on('end', () => {
            resolve({
              status: res.statusCode || 0,
              text: Buffer.concat(chunks).toString('utf8')
            });
          });
        }
      );
      req.on('timeout', () => req.destroy(new Error('Request timeout')));
      req.on('error', reject);
      if (body != null) req.write(body);
      req.end();
    });
  }

  if (proxyUrl && !isHttps) {
    const pUrl = new URL(proxyUrl);
    return new Promise((resolve, reject) => {
      const req = http.request(
        {
          hostname: pUrl.hostname,
          port: Number(pUrl.port || 80),
          path: targetUrl,
          method,
          headers: {
            ...headers,
            Host: urlObj.host
          },
          timeout: timeoutMs
        },
        res => {
          const chunks = [];
          res.on('data', c => chunks.push(c));
          res.on('end', () => {
            resolve({
              status: res.statusCode || 0,
              text: Buffer.concat(chunks).toString('utf8')
            });
          });
        }
      );
      req.on('timeout', () => req.destroy(new Error('Request timeout')));
      req.on('error', reject);
      if (body != null) req.write(body);
      req.end();
    });
  }

  const transport = isHttps ? https : http;
  return new Promise((resolve, reject) => {
    const req = transport.request(
      {
        hostname: urlObj.hostname,
        port: targetPort,
        path: urlObj.pathname + urlObj.search,
        method,
        headers,
        timeout: timeoutMs
      },
      res => {
        const chunks = [];
        res.on('data', c => chunks.push(c));
        res.on('end', () => {
          resolve({
            status: res.statusCode || 0,
            text: Buffer.concat(chunks).toString('utf8')
          });
        });
      }
    );
    req.on('timeout', () => req.destroy(new Error('Request timeout')));
    req.on('error', reject);
    if (body != null) req.write(body);
    req.end();
  });
}

export function isMostlyChinese(text) {
  const clean = String(text || '').replace(/\s+/g, '');
  if (!clean) return true;
  const cjk = (clean.match(/[\u4e00-\u9fff]/g) || []).length;
  return cjk / clean.length >= 0.35;
}

function splitText(text, maxLen = 1400) {
  const normalized = String(text || '').replace(/\r\n/g, '\n').trim();
  if (normalized.length <= maxLen) return [normalized];
  const parts = [];
  let buffer = '';
  const segments = normalized.split(/\n{2,}|(?<=[.!?。！？])\s+/g);
  for (const seg of segments) {
    const next = buffer ? `${buffer}\n${seg}` : seg;
    if (next.length > maxLen && buffer) {
      parts.push(buffer);
      buffer = seg;
    } else if (seg.length > maxLen) {
      if (buffer) {
        parts.push(buffer);
        buffer = '';
      }
      for (let i = 0; i < seg.length; i += maxLen) {
        parts.push(seg.slice(i, i + maxLen));
      }
    } else {
      buffer = next;
    }
  }
  if (buffer) parts.push(buffer);
  return parts;
}

function delay(ms) {
  return new Promise(resolve => setTimeout(resolve, ms));
}

async function translateWithGoogleDict(chunk, targetLanguage, proxyUrl) {
  const params = new URLSearchParams({
    client: 'dict-chrome-ex',
    sl: 'auto',
    tl: targetLanguage || 'zh-CN',
    q: chunk
  });
  const url = `https://clients5.google.com/translate_a/t?${params.toString()}`;
  const res = await requestUrl(url, {
    method: 'GET',
    headers: {
      'User-Agent': 'Mozilla/5.0'
    },
    timeoutMs: 15000
  }, proxyUrl);

  if (res.status < 200 || res.status >= 300) {
    throw new Error(`Google Dict HTTP ${res.status}`);
  }
  const payload = JSON.parse(res.text);
  if (Array.isArray(payload)) {
    if (typeof payload[0] === 'string') return payload[0].trim();
    if (Array.isArray(payload[0])) return String(payload[0][0] || '').trim();
  }
  throw new Error('Google Dict 返回格式异常');
}

async function translateWithGoogleGtx(text, targetLanguage, proxyUrl) {
  const chunks = splitText(text, 1400);
  const translatedChunks = [];
  for (const chunk of chunks) {
    const params = new URLSearchParams({
      client: 'gtx',
      sl: 'auto',
      tl: targetLanguage || 'zh-CN',
      dt: 't',
      q: chunk
    });
    const url = `https://translate.googleapis.com/translate_a/single?${params.toString()}`;
    const res = await requestUrl(url, {
      method: 'GET',
      headers: {
        'User-Agent': 'Mozilla/5.0'
      },
      timeoutMs: 15000
    }, proxyUrl);

    if (res.status === 429 || res.status === 503) {
      await delay(1000);
      const fallback = await translateWithGoogleDict(chunk, targetLanguage, proxyUrl);
      translatedChunks.push(fallback);
      continue;
    }

    if (res.status < 200 || res.status >= 300) {
      throw new Error(`Google GTX HTTP ${res.status}`);
    }
    const payload = JSON.parse(res.text);
    if (!Array.isArray(payload) || !Array.isArray(payload[0])) {
      throw new Error('Google GTX 返回格式异常');
    }
    const piece = payload[0].map(part => (Array.isArray(part) ? (part[0] || '') : '')).join('').trim();
    translatedChunks.push(piece);
  }
  return translatedChunks.join('\n\n').trim();
}

async function translateWithOpenAICompatible(text, config, proxyUrl) {
  const endpoint = String(config.aiEndpoint || '').trim();
  const model = String(config.aiModel || '').trim();
  if (!endpoint) throw new Error('未配置 AI Endpoint');
  if (!model) throw new Error('未配置 AI 模型名称');

  const headers = { 'Content-Type': 'application/json' };
  if (config.aiApiKey) {
    headers.Authorization = `Bearer ${config.aiApiKey}`;
  }

  const body = JSON.stringify({
    model,
    temperature: 0.2,
    messages: [
      { role: 'system', content: config.aiSystemPrompt },
      { role: 'user', content: text }
    ]
  });

  const res = await requestUrl(endpoint, {
    method: 'POST',
    headers,
    body,
    timeoutMs: 30000
  }, proxyUrl);

  if (res.status < 200 || res.status >= 300) {
    throw new Error(`AI API HTTP ${res.status}: ${res.text.slice(0, 160)}`);
  }

  const json = JSON.parse(res.text);
  const content =
    json?.choices?.[0]?.message?.content ??
    json?.choices?.[0]?.text ??
    json?.output_text ??
    '';
  if (!String(content).trim()) {
    throw new Error('AI API 返回内容为空');
  }
  return String(content).trim();
}

export async function translateText(text, config, cache, options = {}) {
  const clean = String(text || '').trim();
  if (!clean) return '';
  if (isMostlyChinese(clean)) return clean;

  const provider = config.provider || 'google_gtx';
  const model = provider === 'openai_compatible' ? config.aiModel : 'gtx';
  const cacheKey = buildCacheKey(provider, model, config.targetLanguage, clean);

  if (!options.skipCache && cache) {
    const hit = cache.get(cacheKey);
    if (hit) return hit;
  }

  if (inFlight.has(cacheKey)) {
    return inFlight.get(cacheKey);
  }

  const proxyUrl = resolveProxyUrl(config);
  const task = (async () => {
    const result =
      provider === 'openai_compatible'
        ? await translateWithOpenAICompatible(clean, config, proxyUrl)
        : await translateWithGoogleGtx(clean, config.targetLanguage, proxyUrl);
    if (cache && result) {
      cache.set(cacheKey, result);
    }
    return result;
  })().finally(() => {
    inFlight.delete(cacheKey);
  });

  inFlight.set(cacheKey, task);
  return task;
}
