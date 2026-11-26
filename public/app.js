'use strict';

const state = {
  config: {},
  sessions: [],
  activeSessionId: '',
  followLatest: true,
  items: [],
  proxyUrl: '',
  autoScroll: true
};

const els = {
  body: document.body,
  metaThemeColor: document.getElementById('metaThemeColor'),
  pillView: document.getElementById('pillView'),
  pillLabel: document.getElementById('pillLabel'),
  liveDot: document.getElementById('liveDot'),
  modeBadge: document.getElementById('modeBadge'),
  btnTheme: document.getElementById('btnTheme'),
  iconSun: document.querySelector('#btnTheme .icon-sun'),
  iconMoon: document.querySelector('#btnTheme .icon-moon'),
  btnPin: document.getElementById('btnPin'),
  btnFold: document.getElementById('btnFold'),
  btnSettings: document.getElementById('btnSettings'),
  btnClose: document.getElementById('btnClose'),
  topbar: document.getElementById('topbar'),
  sessionSelect: document.getElementById('sessionSelect'),
  btnScrollBottom: document.getElementById('btnScrollBottom'),
  settingsPanel: document.getElementById('settingsPanel'),
  cfgOpacity: document.getElementById('cfgOpacity'),
  cfgOpacityVal: document.getElementById('cfgOpacityVal'),
  cfgProvider: document.getElementById('cfgProvider'),
  cfgProxyMode: document.getElementById('cfgProxyMode'),
  fieldCustomProxy: document.getElementById('fieldCustomProxy'),
  cfgCustomProxy: document.getElementById('cfgCustomProxy'),
  aiFields: document.getElementById('aiFields'),
  cfgAiEndpoint: document.getElementById('cfgAiEndpoint'),
  cfgAiApiKey: document.getElementById('cfgAiApiKey'),
  cfgAiModel: document.getElementById('cfgAiModel'),
  cfgAiPrompt: document.getElementById('cfgAiPrompt'),
  btnTestTranslate: document.getElementById('btnTestTranslate'),
  btnSaveSettings: document.getElementById('btnSaveSettings'),
  settingsFeedback: document.getElementById('settingsFeedback'),
  cardsContainer: document.getElementById('cardsContainer'),
  emptyState: document.getElementById('emptyState'),
  statusEngine: document.getElementById('statusEngine'),
  statusProxy: document.getElementById('statusProxy'),
  toast: document.getElementById('toast')
};

const cardEls = new Map();

const SVG_COPY = '<svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><rect width="14" height="14" x="8" y="8" rx="2" ry="2"/><path d="M4 16c-1.1 0-2-.9-2-2V4c0-1.1.9-2 2-2h10c1.1 0 2 .9 2 2"/></svg>';
const SVG_RETRY = '<svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M21 12a9 9 0 1 1-9-9c2.52 0 4.93 1 6.74 2.74L21 8"/><path d="M21 3v5h-5"/></svg>';
const SVG_CHEVRON = '<svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><polyline points="9 18 15 12 9 6"/></svg>';

function showToast(msg) {
  els.toast.textContent = msg;
  els.toast.classList.remove('hidden');
  setTimeout(() => els.toast.classList.add('hidden'), 1800);
}

async function postJson(url, body) {
  const res = await fetch(url, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(body || {})
  });
  return res.json();
}

function formatTime(iso) {
  try {
    const d = new Date(iso);
    return d.toLocaleTimeString('zh-CN', { hour12: false });
  } catch {
    return '';
  }
}

function getToolClass(name) {
  const n = String(name || '').toLowerCase();
  if (n.includes('read') || n.includes('search') || n.includes('outline') || n.includes('list')) {
    return 'tool-read';
  }
  if (n.includes('edit') || n.includes('write') || n.includes('apply')) {
    return 'tool-write';
  }
  if (n.includes('command') || n.includes('check') || n.includes('run')) {
    return 'tool-cmd';
  }
  return '';
}

function renderParagraphs(container, text) {
  container.innerHTML = '';
  const blocks = String(text || '')
    .split(/\n{2,}/)
    .map(b => b.trim())
    .filter(Boolean);
  if (blocks.length === 0) {
    const p = document.createElement('p');
    p.textContent = String(text || '');
    container.appendChild(p);
    return;
  }
  for (const block of blocks) {
    const p = document.createElement('p');
    p.textContent = block;
    container.appendChild(p);
  }
}

function applyConfigUI() {
  const cfg = state.config || {};
  const isDark = cfg.theme === 'dark';
  els.body.setAttribute('data-theme', isDark ? 'dark' : 'light');
  if (els.metaThemeColor) {
    els.metaThemeColor.setAttribute('content', isDark ? '#151b24' : '#ffffff');
  }
  els.iconSun.classList.toggle('hidden', isDark);
  els.iconMoon.classList.toggle('hidden', !isDark);

  els.body.classList.toggle('collapsed', Boolean(cfg.collapsed));

  const isPinned = cfg.windowMode === 'always_on_top';
  els.btnPin.classList.toggle('active', isPinned);
  els.modeBadge.textContent = isPinned ? '全局置顶' : '跟随 AGY';

  els.statusEngine.textContent =
    cfg.provider === 'openai_compatible'
      ? `AI: ${cfg.aiModel || '自定义'}`
      : 'Google GTX';

  if (cfg.proxyMode === 'direct') {
    els.statusProxy.textContent = '代理: 直连';
  } else if (state.proxyUrl) {
    els.statusProxy.textContent = `代理: ${state.proxyUrl}`;
  } else {
    els.statusProxy.textContent = '代理: 直连';
  }

  const opPercent = Math.round(Math.min(1, Math.max(0.35, Number(cfg.opacity ?? 1))) * 100);
  els.cfgOpacity.value = String(opPercent);
  els.cfgOpacityVal.textContent = `${opPercent}%`;
  els.cfgProvider.value = cfg.provider || 'google_gtx';
  els.cfgProxyMode.value = cfg.proxyMode || 'system';
  els.cfgCustomProxy.value = cfg.customProxy || '';
  els.cfgAiEndpoint.value = cfg.aiEndpoint || '';
  els.cfgAiApiKey.value = cfg.aiApiKey || '';
  els.cfgAiModel.value = cfg.aiModel || '';
  els.cfgAiPrompt.value = cfg.aiSystemPrompt || '';
  syncSettingsVisibility();
  updatePillLabel();
}

function syncSettingsVisibility() {
  els.aiFields.classList.toggle('hidden', els.cfgProvider.value !== 'openai_compatible');
  els.fieldCustomProxy.classList.toggle('hidden', els.cfgProxyMode.value !== 'custom');
}

function updatePillLabel() {
  const translating = state.items.some(i => i.status === 'translating');
  if (translating) {
    els.pillLabel.textContent = '译 · 思考翻译中…';
  } else {
    els.pillLabel.textContent = `译 · ${state.items.length} 条`;
  }
}

function renderSessions() {
  const currentVal = state.followLatest ? '__auto__' : state.activeSessionId;
  els.sessionSelect.innerHTML = '';

  const autoOpt = document.createElement('option');
  autoOpt.value = '__auto__';
  const activeSession = state.sessions.find(s => s.id === state.activeSessionId);
  autoOpt.textContent = activeSession
    ? `自动跟随 · ${activeSession.title}`
    : '自动跟随最新会话';
  els.sessionSelect.appendChild(autoOpt);

  for (const s of state.sessions) {
    const opt = document.createElement('option');
    opt.value = s.id;
    opt.textContent = `${s.title} (${s.id.slice(0, 6)})`;
    els.sessionSelect.appendChild(opt);
  }
  els.sessionSelect.value = currentVal || '__auto__';
}

function createOrUpdateCard(item) {
  let card = cardEls.get(item.id);
  if (!card) {
    card = document.createElement('article');
    card.className = 'card';
    card.dataset.id = item.id;

    const meta = document.createElement('div');
    meta.className = 'card-meta';

    const left = document.createElement('div');
    left.className = 'card-left';
    const timeEl = document.createElement('span');
    timeEl.className = 'card-time';
    left.appendChild(timeEl);

    const toolsWrap = document.createElement('span');
    toolsWrap.className = 'card-tools';
    left.appendChild(toolsWrap);

    const actions = document.createElement('div');
    actions.className = 'card-actions';

    const copyBtn = document.createElement('button');
    copyBtn.type = 'button';
    copyBtn.className = 'card-btn';
    copyBtn.title = '复制中文内容';
    copyBtn.innerHTML = SVG_COPY;
    copyBtn.addEventListener('click', async () => {
      const current = card._refs?.item || item;
      const text = current.translation || current.thinking;
      await navigator.clipboard.writeText(text);
      showToast('已复制中文内容');
    });

    const reBtn = document.createElement('button');
    reBtn.type = 'button';
    reBtn.className = 'card-btn';
    reBtn.title = '重新翻译';
    reBtn.addEventListener('click', async () => {
      const current = card._refs?.item || item;
      await postJson('/api/retranslate', { id: current.id });
    });

    actions.append(copyBtn, reBtn);
    meta.append(left, actions);

    const transEl = document.createElement('div');
    transEl.className = 'card-translation';

    const rawWrap = document.createElement('div');
    rawWrap.className = 'card-raw';
    const details = document.createElement('details');
    const summary = document.createElement('summary');
    summary.innerHTML = `${SVG_CHEVRON}<span>英文原文</span>`;
    const rawText = document.createElement('div');
    rawText.className = 'card-raw-text';
    details.append(summary, rawText);
    rawWrap.appendChild(details);

    card.append(meta, transEl, rawWrap);
    cardEls.set(item.id, card);
    els.cardsContainer.appendChild(card);

    card._refs = { timeEl, toolsWrap, transEl, rawText, reBtn, item };
  }

  card._refs.item = item;
  card._refs.timeEl.textContent = formatTime(item.createdAt);
  card._refs.reBtn.innerHTML = item.status === 'idle'
    ? `${SVG_RETRY}<span>翻译</span>`
    : SVG_RETRY;
  card._refs.reBtn.title = item.status === 'idle' ? '按需翻译此条' : '重新翻译';

  card._refs.toolsWrap.innerHTML = '';
  for (const toolName of item.tools || []) {
    const badge = document.createElement('span');
    const cls = getToolClass(toolName);
    badge.className = cls ? `tool-badge ${cls}` : 'tool-badge';
    badge.textContent = toolName;
    card._refs.toolsWrap.appendChild(badge);
  }

  const transEl = card._refs.transEl;
  transEl.className = 'card-translation';
  if (item.status === 'done') {
    renderParagraphs(transEl, item.translation || item.thinking);
  } else if (item.status === 'error') {
    transEl.classList.add('error');
    transEl.textContent = `翻译失败：${item.error || '网络异常'}（点击右上角重译图标重试）`;
  } else if (item.status === 'idle') {
    transEl.classList.add('muted');
    transEl.textContent = '历史记录，点击右上角“翻译”按需查看中文';
  } else {
    transEl.classList.add('muted');
    transEl.textContent = '正在翻译思考过程…';
  }

  card._refs.rawText.textContent = item.thinking;
}

function renderAllItems() {
  cardEls.clear();
  els.cardsContainer.innerHTML = '';
  els.cardsContainer.appendChild(els.emptyState);
  els.emptyState.classList.toggle('hidden', state.items.length > 0);
  for (const item of state.items) {
    createOrUpdateCard(item);
  }
  updatePillLabel();
  if (state.autoScroll) scrollToBottom();
}

function scrollToBottom() {
  els.cardsContainer.scrollTop = els.cardsContainer.scrollHeight;
  els.btnScrollBottom.classList.add('hidden');
}

els.cardsContainer.addEventListener('scroll', () => {
  const { scrollTop, scrollHeight, clientHeight } = els.cardsContainer;
  const nearBottom = scrollHeight - scrollTop - clientHeight < 48;
  state.autoScroll = nearBottom;
  els.btnScrollBottom.classList.toggle('hidden', nearBottom);
});

els.btnScrollBottom.addEventListener('click', () => {
  state.autoScroll = true;
  scrollToBottom();
});

els.btnTheme.addEventListener('click', async () => {
  const next = state.config.theme === 'dark' ? 'light' : 'dark';
  await postJson('/api/config', { theme: next });
});

els.btnPin.addEventListener('click', async () => {
  const next = state.config.windowMode === 'always_on_top' ? 'follow_agy' : 'always_on_top';
  await postJson('/api/config', { windowMode: next });
});

els.btnFold.addEventListener('click', async () => {
  await postJson('/api/config', { collapsed: true });
});

els.pillView.addEventListener('click', async () => {
  await postJson('/api/config', { collapsed: false });
});

els.btnSettings.addEventListener('click', () => {
  const hidden = els.settingsPanel.classList.toggle('hidden');
  els.btnSettings.classList.toggle('active', !hidden);
});

els.btnClose.addEventListener('click', async () => {
  await postJson('/api/window-action', { action: 'close' });
});

els.topbar.addEventListener('mousedown', event => {
  if (event.button !== 0) return;
  if (event.target.closest('button, select, input, textarea, option')) return;
  event.preventDefault();
  fetch('/api/window-action', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: '{"action":"drag"}'
  }).catch(() => {});
});

document.querySelectorAll('[data-resize]').forEach(el => {
  el.addEventListener('mousedown', event => {
    if (event.button !== 0) return;
    event.preventDefault();
    const edge = el.getAttribute('data-resize');
    fetch('/api/window-action', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ action: 'resize', edge })
    }).catch(() => {});
  });
});

els.cfgProvider.addEventListener('change', syncSettingsVisibility);
els.cfgProxyMode.addEventListener('change', syncSettingsVisibility);

let opacityTimer = null;
els.cfgOpacity.addEventListener('input', () => {
  const pct = Number(els.cfgOpacity.value || 100);
  els.cfgOpacityVal.textContent = `${pct}%`;
  if (opacityTimer) return;
  opacityTimer = setTimeout(() => {
    opacityTimer = null;
    const val = Number(els.cfgOpacity.value || 100) / 100;
    postJson('/api/window-action', { action: 'opacity', value: val }).catch(() => {});
  }, 45);
});

els.cfgOpacity.addEventListener('change', async () => {
  const val = Number(els.cfgOpacity.value || 100) / 100;
  await postJson('/api/window-action', { action: 'opacity', value: val }).catch(() => {});
  await postJson('/api/config', { opacity: val }).catch(() => {});
});

els.sessionSelect.addEventListener('change', async () => {
  const val = els.sessionSelect.value;
  if (val === '__auto__') {
    await postJson('/api/session', { followLatest: true });
  } else {
    await postJson('/api/session', { followLatest: false, sessionId: val });
  }
});

function readFormConfig() {
  return {
    opacity: Number(els.cfgOpacity.value || 100) / 100,
    provider: els.cfgProvider.value,
    proxyMode: els.cfgProxyMode.value,
    customProxy: els.cfgCustomProxy.value.trim(),
    aiEndpoint: els.cfgAiEndpoint.value.trim(),
    aiApiKey: els.cfgAiApiKey.value.trim(),
    aiModel: els.cfgAiModel.value.trim(),
    aiSystemPrompt: els.cfgAiPrompt.value
  };
}

els.btnSaveSettings.addEventListener('click', async () => {
  els.settingsFeedback.textContent = '正在保存…';
  const res = await postJson('/api/config', readFormConfig());
  if (res.ok) {
    els.settingsFeedback.textContent = '已保存设置。新记录将按新配置翻译（旧卡片可点重译）。';
  } else {
    els.settingsFeedback.textContent = `保存失败：${res.error || '未知错误'}`;
  }
});

els.btnTestTranslate.addEventListener('click', async () => {
  els.settingsFeedback.textContent = '正在测试翻译…';
  const res = await postJson('/api/test-translate', { config: readFormConfig() });
  if (res.ok) {
    els.settingsFeedback.textContent =
      `测试成功（${res.elapsedMs}ms${res.proxyUrl ? `，代理 ${res.proxyUrl}` : '，直连'}）：${res.translated}`;
  } else {
    els.settingsFeedback.textContent = `测试失败：${res.error || '未知错误'}`;
  }
});

function connectSSE() {
  const es = new EventSource('/api/events');

  es.addEventListener('open', () => {
    els.liveDot.classList.remove('offline');
  });

  es.addEventListener('error', () => {
    els.liveDot.classList.add('offline');
  });

  es.addEventListener('init', event => {
    const data = JSON.parse(event.data);
    state.config = data.config || {};
    state.sessions = data.sessions || [];
    state.activeSessionId = data.activeSessionId || '';
    state.followLatest = Boolean(data.followLatest);
    state.items = data.items || [];
    state.proxyUrl = data.proxyUrl || '';
    applyConfigUI();
    renderSessions();
    renderAllItems();
  });

  es.addEventListener('config_updated', event => {
    const data = JSON.parse(event.data);
    state.config = data.config || state.config;
    state.proxyUrl = data.proxyUrl ?? state.proxyUrl;
    applyConfigUI();
  });

  es.addEventListener('sessions_updated', event => {
    state.sessions = JSON.parse(event.data) || [];
    renderSessions();
  });

  es.addEventListener('session_changed', event => {
    const data = JSON.parse(event.data);
    state.activeSessionId = data.activeSessionId || '';
    state.followLatest = Boolean(data.followLatest);
    state.items = data.items || [];
    renderSessions();
    renderAllItems();
  });

  es.addEventListener('items_added', event => {
    const added = JSON.parse(event.data) || [];
    if (!added.length) return;
    state.items.push(...added);
    els.emptyState.classList.add('hidden');
    for (const item of added) {
      createOrUpdateCard(item);
    }
    updatePillLabel();
    if (state.autoScroll) scrollToBottom();
  });

  es.addEventListener('item_updated', event => {
    const updated = JSON.parse(event.data);
    const idx = state.items.findIndex(i => i.id === updated.id);
    if (idx >= 0) {
      state.items[idx] = updated;
    } else {
      state.items.push(updated);
    }
    createOrUpdateCard(updated);
    updatePillLabel();
  });
}

connectSSE();
