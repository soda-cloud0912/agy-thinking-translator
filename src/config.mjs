import fs from 'node:fs';
import path from 'node:path';
import os from 'node:os';
import crypto from 'node:crypto';
import { fileURLToPath } from 'node:url';

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
export const ROOT_DIR = path.resolve(__dirname, '..');
export const DATA_DIR = path.join(ROOT_DIR, 'data');
export const CONFIG_PATH = path.join(DATA_DIR, 'config.json');
export const CACHE_PATH = path.join(DATA_DIR, 'cache.json');

export const DEFAULT_CONFIG = Object.freeze({
  port: 18932,
  brainDir: path.join(os.homedir(), '.gemini', 'antigravity', 'brain'),
  provider: 'google_gtx',
  targetLanguage: 'zh-CN',
  proxyMode: 'system',
  customProxy: '',
  aiEndpoint: 'https://api.openai.com/v1/chat/completions',
  aiApiKey: '',
  aiModel: 'gpt-4o-mini',
  aiSystemPrompt:
    '将以下 AI 代理的英文思考过程准确、自然地翻译为简体中文。保留代码、文件名、工具名与技术专有名词，只输出译文。',
  windowMode: 'follow_agy',
  collapsed: false,
  theme: 'light',
  opacity: 1,
  windowBounds: null
});

function ensureDataDir() {
  fs.mkdirSync(DATA_DIR, { recursive: true });
}

export function loadConfig() {
  ensureDataDir();
  if (!fs.existsSync(CONFIG_PATH)) {
    saveConfig(DEFAULT_CONFIG);
    return { ...DEFAULT_CONFIG };
  }
  try {
    const raw = fs.readFileSync(CONFIG_PATH, 'utf8');
    const parsed = JSON.parse(raw);
    return sanitizeConfig({ ...DEFAULT_CONFIG, ...parsed });
  } catch {
    return { ...DEFAULT_CONFIG };
  }
}

export function sanitizeConfig(cfg) {
  const merged = { ...DEFAULT_CONFIG, ...(cfg || {}) };
  merged.port = Number.isFinite(Number(merged.port)) ? Number(merged.port) : DEFAULT_CONFIG.port;
  merged.provider = merged.provider === 'openai_compatible' ? 'openai_compatible' : 'google_gtx';
  merged.proxyMode = ['system', 'direct', 'custom'].includes(merged.proxyMode)
    ? merged.proxyMode
    : 'system';
  merged.windowMode = merged.windowMode === 'always_on_top' ? 'always_on_top' : 'follow_agy';
  merged.collapsed = Boolean(merged.collapsed);
  merged.theme = merged.theme === 'dark' ? 'dark' : 'light';
  merged.targetLanguage = String(merged.targetLanguage || 'zh-CN').trim() || 'zh-CN';
  merged.customProxy = String(merged.customProxy || '').trim();
  merged.aiEndpoint = String(merged.aiEndpoint || DEFAULT_CONFIG.aiEndpoint).trim();
  merged.aiApiKey = String(merged.aiApiKey || '').trim();
  merged.aiModel = String(merged.aiModel || DEFAULT_CONFIG.aiModel).trim();
  merged.aiSystemPrompt = String(merged.aiSystemPrompt || DEFAULT_CONFIG.aiSystemPrompt);
  merged.brainDir = String(merged.brainDir || DEFAULT_CONFIG.brainDir).trim();
  const rawOpacity = Number(merged.opacity);
  merged.opacity = Number.isFinite(rawOpacity)
    ? Math.round(Math.min(1, Math.max(0, rawOpacity)) * 100) / 100
    : 1;
  const wb = merged.windowBounds;
  if (
    wb &&
    typeof wb === 'object' &&
    Number.isFinite(Number(wb.x)) &&
    Number.isFinite(Number(wb.y)) &&
    Number.isFinite(Number(wb.width)) &&
    Number.isFinite(Number(wb.height)) &&
    Number(wb.width) >= 300 &&
    Number(wb.height) >= 260
  ) {
    merged.windowBounds = {
      x: Math.round(Number(wb.x)),
      y: Math.round(Number(wb.y)),
      width: Math.round(Number(wb.width)),
      height: Math.round(Number(wb.height))
    };
  } else {
    merged.windowBounds = null;
  }
  return merged;
}

export function saveConfig(cfg) {
  ensureDataDir();
  const clean = sanitizeConfig(cfg);
  fs.writeFileSync(CONFIG_PATH, JSON.stringify(clean, null, 2), 'utf8');
  return clean;
}

export function buildCacheKey(provider, model, targetLanguage, text) {
  const hash = crypto.createHash('sha1').update(String(text || '')).digest('hex');
  return `${provider}|${model || ''}|${targetLanguage || 'zh-CN'}|${hash}`;
}

export class TranslationCache {
  constructor(maxEntries = 1000) {
    this.maxEntries = maxEntries;
    this.map = new Map();
    this.flushTimer = null;
    this.load();
  }

  load() {
    ensureDataDir();
    if (!fs.existsSync(CACHE_PATH)) return;
    try {
      const raw = fs.readFileSync(CACHE_PATH, 'utf8');
      const entries = JSON.parse(raw);
      if (Array.isArray(entries)) {
        for (const pair of entries) {
          if (Array.isArray(pair) && pair.length === 2 && typeof pair[0] === 'string' && typeof pair[1] === 'string') {
            this.map.set(pair[0], pair[1]);
          }
        }
      }
    } catch {
      // ignore corrupted cache
    }
  }

  get(key) {
    if (!this.map.has(key)) return undefined;
    const val = this.map.get(key);
    // LRU refresh
    this.map.delete(key);
    this.map.set(key, val);
    return val;
  }

  set(key, value) {
    if (this.map.has(key)) {
      this.map.delete(key);
    }
    this.map.set(key, value);
    while (this.map.size > this.maxEntries) {
      const oldestKey = this.map.keys().next().value;
      this.map.delete(oldestKey);
    }
    this.scheduleFlush();
  }

  scheduleFlush() {
    if (this.flushTimer) return;
    this.flushTimer = setTimeout(() => {
      this.flushTimer = null;
      this.flushNow();
    }, 800);
    if (typeof this.flushTimer.unref === 'function') {
      this.flushTimer.unref();
    }
  }

  flushNow() {
    try {
      ensureDataDir();
      fs.writeFileSync(CACHE_PATH, JSON.stringify([...this.map.entries()]), 'utf8');
    } catch {
      // ignore disk write errors
    }
  }
}
