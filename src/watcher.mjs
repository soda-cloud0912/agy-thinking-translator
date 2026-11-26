import fs from 'node:fs';
import path from 'node:path';
import { EventEmitter } from 'node:events';
import { buildCacheKey } from './config.mjs';
import { isMostlyChinese, translateText } from './translator.mjs';

export class TranscriptWatcher extends EventEmitter {
  constructor(getConfig, cache) {
    super();
    this.getConfig = getConfig;
    this.cache = cache;
    this.followLatest = true;
    this.activeSessionId = '';
    this.activeFilePath = '';
    this.byteOffset = 0;
    this.remainder = '';
    this.items = [];
    this.itemIndexById = new Map();
    this.sessions = [];
    this.titleCache = new Map();
    this.pollTimer = null;
    this.reading = false;
    this.queue = [];
    this.queueRunning = false;
  }

  start() {
    this.pollOnce();
    this.pollTimer = setInterval(() => this.pollOnce(), 1500);
    if (typeof this.pollTimer.unref === 'function') {
      this.pollTimer.unref();
    }
  }

  stop() {
    if (this.pollTimer) {
      clearInterval(this.pollTimer);
      this.pollTimer = null;
    }
  }

  setSession({ followLatest = true, sessionId = '' }) {
    this.followLatest = Boolean(followLatest);
    if (!this.followLatest && sessionId) {
      if (sessionId !== this.activeSessionId) {
        this.switchSession(sessionId);
      }
    } else if (this.followLatest) {
      this.pollOnce();
    }
  }

  scanSessions() {
    const config = this.getConfig();
    const brainDir = config.brainDir;
    if (!brainDir || !fs.existsSync(brainDir)) return [];

    let entries = [];
    try {
      entries = fs.readdirSync(brainDir, { withFileTypes: true });
    } catch {
      return [];
    }

    const found = [];
    for (const ent of entries) {
      if (!ent.isDirectory()) continue;
      const logPath = path.join(brainDir, ent.name, '.system_generated', 'logs', 'transcript.jsonl');
      try {
        const stat = fs.statSync(logPath);
        if (!stat.isFile()) continue;
        found.push({
          id: ent.name,
          logPath,
          mtimeMs: stat.mtimeMs,
          updatedAt: new Date(stat.mtimeMs).toISOString(),
          title: this.getSessionTitle(ent.name, logPath, stat.mtimeMs)
        });
      } catch {
        // skip directories without transcript
      }
    }

    found.sort((a, b) => b.mtimeMs - a.mtimeMs);
    return found.slice(0, 15);
  }

  getSessionTitle(sessionId, logPath, mtimeMs) {
    const cached = this.titleCache.get(sessionId);
    if (cached && cached.mtimeMs === mtimeMs) return cached.title;

    let title = sessionId.slice(0, 8);
    try {
      const fd = fs.openSync(logPath, 'r');
      try {
        const buf = Buffer.alloc(16384);
        const bytesRead = fs.readSync(fd, buf, 0, buf.length, 0);
        const head = buf.subarray(0, bytesRead).toString('utf8');
        const lines = head.split('\n');
        for (const line of lines) {
          if (!line.trim()) continue;
          try {
            const row = JSON.parse(line);
            if (row.type === 'USER_INPUT' && typeof row.content === 'string') {
              const m = row.content.match(/<USER_REQUEST>\s*([\s\S]*?)\s*<\/USER_REQUEST>/i);
              const rawText = (m ? m[1] : row.content).replace(/\s+/g, ' ').trim();
              if (rawText) {
                title = rawText.length > 36 ? `${rawText.slice(0, 36)}…` : rawText;
                break;
              }
            }
          } catch {
            // partial line at 16KB boundary
          }
        }
      } finally {
        fs.closeSync(fd);
      }
    } catch {
      // ignore read errors
    }

    this.titleCache.set(sessionId, { mtimeMs, title });
    return title;
  }

  switchSession(sessionId) {
    const target = this.sessions.find(s => s.id === sessionId);
    if (!target) return;
    this.activeSessionId = target.id;
    this.activeFilePath = target.logPath;
    this.byteOffset = 0;
    this.remainder = '';
    this.items = [];
    this.itemIndexById.clear();
    this.queue = [];
    this.emit('session_changed', {
      activeSessionId: this.activeSessionId,
      followLatest: this.followLatest,
      items: this.items
    });
    this.readIncremental();
  }

  pollOnce() {
    if (this.reading) return;
    this.reading = true;
    try {
      const nextSessions = this.scanSessions();
      const sessionsChanged =
        nextSessions.length !== this.sessions.length ||
        nextSessions.some((s, i) => s.id !== this.sessions[i]?.id || s.title !== this.sessions[i]?.title);
      this.sessions = nextSessions;

      if (sessionsChanged) {
        this.emit('sessions_updated', this.sessions);
      }

      if (this.sessions.length === 0) return;

      if (this.followLatest) {
        const latest = this.sessions[0];
        if (latest && latest.id !== this.activeSessionId) {
          this.switchSession(latest.id);
          return;
        }
      } else if (!this.activeSessionId) {
        this.switchSession(this.sessions[0].id);
        return;
      }

      if (this.activeFilePath) {
        this.readIncremental();
      }
    } finally {
      this.reading = false;
    }
  }

  readIncremental() {
    if (!this.activeFilePath || !fs.existsSync(this.activeFilePath)) return;
    let stat;
    try {
      stat = fs.statSync(this.activeFilePath);
    } catch {
      return;
    }

    if (stat.size < this.byteOffset) {
      // file truncated or rotated
      this.byteOffset = 0;
      this.remainder = '';
      this.items = [];
      this.itemIndexById.clear();
    }

    if (stat.size === this.byteOffset) return;

    const toRead = stat.size - this.byteOffset;
    const buf = Buffer.alloc(toRead);
    const fd = fs.openSync(this.activeFilePath, 'r');
    try {
      fs.readSync(fd, buf, 0, toRead, this.byteOffset);
    } finally {
      fs.closeSync(fd);
    }
    this.byteOffset = stat.size;

    const text = this.remainder + buf.toString('utf8');
    const lines = text.split('\n');
    this.remainder = lines.pop() || '';

    const added = [];
    for (const line of lines) {
      const trimmed = line.trim();
      if (!trimmed) continue;
      let row;
      try {
        row = JSON.parse(trimmed);
      } catch {
        continue;
      }
      if (row.type !== 'PLANNER_RESPONSE') continue;
      if (typeof row.thinking !== 'string' || !row.thinking.trim()) continue;

      const itemId = `${this.activeSessionId}:${row.step_index}`;
      if (this.itemIndexById.has(itemId)) continue;

      const tools = Array.isArray(row.tool_calls)
        ? [...new Set(row.tool_calls.map(t => t?.name).filter(Boolean))]
        : [];

      const thinking = row.thinking.trim();
      const item = {
        id: itemId,
        stepIndex: row.step_index,
        createdAt: row.created_at || new Date().toISOString(),
        model: row.model || '',
        thinking,
        tools,
        translation: '',
        status: 'pending',
        error: ''
      };

      const config = this.getConfig();
      if (isMostlyChinese(thinking)) {
        item.translation = thinking;
        item.status = 'done';
      } else {
        const provider = config.provider || 'google_gtx';
        const model = provider === 'openai_compatible' ? config.aiModel : 'gtx';
        const cacheKey = buildCacheKey(provider, model, config.targetLanguage, thinking);
        const cached = this.cache.get(cacheKey);
        if (cached) {
          item.translation = cached;
          item.status = 'done';
        }
      }

      this.itemIndexById.set(itemId, this.items.length);
      this.items.push(item);
      added.push(item);
    }

    if (added.length > 0) {
      const pendingItems = added.filter(item => item.status === 'pending');
      let toEnqueue = pendingItems;
      if (added.length > 5 && pendingItems.length > 5) {
        const autoSet = new Set(pendingItems.slice(-5));
        for (const item of pendingItems) {
          if (!autoSet.has(item)) {
            item.status = 'idle';
          }
        }
        toEnqueue = pendingItems.slice(-5).reverse();
      }
      this.emit('items_added', added);
      for (const item of toEnqueue) {
        this.enqueueTranslation(item, false, false);
      }
    }
  }

  enqueueTranslation(item, skipCache = false, front = false) {
    if (!item) return;
    if (!this.queue.some(entry => entry.item.id === item.id)) {
      const task = { item, skipCache };
      if (front) {
        this.queue.unshift(task);
      } else {
        this.queue.push(task);
      }
    }
    this.drainQueue();
  }

  async drainQueue() {
    if (this.queueRunning) return;
    this.queueRunning = true;
    try {
      while (this.queue.length > 0) {
        const { item, skipCache } = this.queue.shift();
        if (!this.itemIndexById.has(item.id)) continue;
        await this.translateItem(item, skipCache);
        if (this.queue.length > 0) {
          await new Promise(resolve => setTimeout(resolve, 350));
        }
      }
    } finally {
      this.queueRunning = false;
    }
  }

  async retranslate(itemId) {
    const idx = this.itemIndexById.get(itemId);
    if (typeof idx !== 'number') return null;
    const item = this.items[idx];
    if (!item) return null;
    const skipCache = item.status !== 'idle';
    item.status = 'pending';
    item.error = '';
    this.emit('item_updated', item);
    this.enqueueTranslation(item, skipCache, true);
    return item;
  }

  async translateItem(item, skipCache = false) {
    item.status = 'translating';
    item.error = '';
    this.emit('item_updated', item);

    try {
      const config = this.getConfig();
      const translated = await translateText(item.thinking, config, this.cache, { skipCache });
      item.translation = translated;
      item.status = 'done';
      item.error = '';
    } catch (err) {
      item.status = 'error';
      item.error = err?.message || String(err);
    }
    this.emit('item_updated', item);
  }
}
