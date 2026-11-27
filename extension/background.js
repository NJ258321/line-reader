'use strict';
importScripts('extractor.js');

const HOST = 'com.linereader.desktop';
let nativePort = null;
let boundTab = null;
let navigation = null;
let lastError = '';
let lastChapter = '';
let serial = 0;
const replies = new Map();
const restored = chrome.storage.local.get('boundTab').then(value => { boundTab = value.boundTab ?? null; });

function nativeConnection() {
  if (nativePort) return nativePort;
  const port = chrome.runtime.connectNative(HOST);
  nativePort = port;
  port.onMessage.addListener(message => {
    if (message.requestId && replies.has(message.requestId)) {
      const reply = replies.get(message.requestId);
      clearTimeout(reply.timer);
      replies.delete(message.requestId);
      if (message.ok === false) reply.reject(new Error(message.message || '桌面程序未接受请求。'));
      else reply.resolve(message);
    }
    if (message.type === 'navigate') navigate(message).catch(error => reportError(error.message, message.navigationId));
    if (message.type === 'openSource') openSource().catch(error => { lastError = error.message; });
    if (message.type === 'state') lastChapter = message.title || lastChapter;
  });
  port.onDisconnect.addListener(() => {
    lastError = chrome.runtime.lastError?.message || '桌面连接已断开，请点击重新连接。';
    if (nativePort === port) nativePort = null;
    for (const reply of replies.values()) { clearTimeout(reply.timer); reply.reject(new Error(lastError)); }
    replies.clear();
    if (navigation) { clearTimeout(navigation.timer); navigation = null; }
  });
  return port;
}

function sendNative(payload) {
  const port = nativeConnection();
  const requestId = crypto.randomUUID();
  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => { replies.delete(requestId); reject(new Error('桌面程序响应超时，请确认已完成本机连接安装。')); }, 12000);
    replies.set(requestId, { resolve, reject, timer });
    try { port.postMessage({ ...payload, requestId }); }
    catch (error) { clearTimeout(timer); replies.delete(requestId); reject(error); }
  });
}

async function chapterFromTab(tabId) {
  const tab = await chrome.tabs.get(tabId);
  if (!LineReaderExtract.isChapterUrl(tab.url)) throw new Error('请先切换到起点小说的正文页面。');
  await chrome.scripting.executeScript({ target: { tabId }, files: ['extractor.js'] });
  const results = await chrome.scripting.executeScript({ target: { tabId }, func: () => globalThis.LineReaderExtract.extractChapter(document, location.href) });
  const result = results[0]?.result;
  if (!result?.ok) throw new Error(result?.message || '页面正文尚未就绪，请稍后重试。');
  return result.chapter;
}

async function start(tabId) {
  await restored;
  const version = ++serial;
  if (navigation) { clearTimeout(navigation.timer); navigation = null; }
  const chapter = await chapterFromTab(tabId);
  if (version !== serial) throw new Error('已切换到另一条阅读请求。');
  boundTab = tabId;
  await chrome.storage.local.set({ boundTab });
  const response = await sendNative({ type: 'chapter', ...chapter, intent: 'start', navigationId: '' });
  lastError = '';
  lastChapter = chapter.title;
  return { ok: true, title: chapter.title, characters: chapter.paragraphs.join('').length, ...response };
}

function reportError(message, navigationId = '') {
  lastError = message;
  if (navigation && (!navigationId || navigation.id === navigationId)) { clearTimeout(navigation.timer); navigation = null; }
  if (nativePort) sendNative({ type: 'error', message, navigationId }).catch(() => {});
}

async function navigate(message) {
  await restored;
  if (boundTab === null) throw new Error('原起点标签页尚未连接，请从扩展重新开始。');
  if (!LineReaderExtract.isChapterUrl(message.url, message.bookId)) throw new Error('下一章地址无效，已暂停。');
  if (navigation) throw new Error('上一条章节请求还未完成。');
  const ticket = { id: message.navigationId, tabId: boundTab, url: message.url, version: serial, busy: false };
  ticket.timer = setTimeout(() => reportError('章节加载超时，请回起点网页检查网络、登录或订阅状态。', ticket.id), 25000);
  navigation = ticket;
  await chrome.tabs.update(ticket.tabId, { url: ticket.url });
}

async function finishNavigation(ticket) {
  if (navigation !== ticket || ticket.busy) return;
  ticket.busy = true;
  let chapter;
  let error;
  for (let attempt = 0; attempt < 4; attempt++) {
    if (navigation !== ticket || ticket.version !== serial) return;
    try { chapter = await chapterFromTab(ticket.tabId); break; }
    catch (failure) { error = failure; await new Promise(resolve => setTimeout(resolve, 650)); }
  }
  if (navigation !== ticket || ticket.version !== serial) return;
  if (!chapter) { reportError(error?.message || '下一章正文未加载。', ticket.id); return; }
  if (new URL(chapter.url).pathname !== new URL(ticket.url).pathname) {
    reportError('网页跳转到了其他页面，请回起点检查该章节。', ticket.id); return;
  }
  clearTimeout(ticket.timer);
  navigation = null;
  await sendNative({ type: 'chapter', ...chapter, intent: 'navigation', navigationId: ticket.id });
  lastChapter = chapter.title;
  lastError = '';
}

chrome.tabs.onUpdated.addListener((tabId, change) => {
  if (navigation?.tabId === tabId && change.status === 'complete') finishNavigation(navigation).catch(error => reportError(error.message));
});
chrome.tabs.onRemoved.addListener(tabId => {
  if (tabId === boundTab) {
    serial++;
    boundTab = null;
    chrome.storage.local.remove('boundTab');
    reportError('原起点标签页已关闭，阅读已暂停。');
  }
});

async function openSource() {
  await restored;
  if (boundTab === null) throw new Error('请先连接起点阅读标签页。');
  const tab = await chrome.tabs.update(boundTab, { active: true });
  await chrome.windows.update(tab.windowId, { focused: true });
}

chrome.runtime.onMessage.addListener((message, sender, reply) => {
  if (sender.id !== chrome.runtime.id) return false;
  (async () => {
    if (message.action === 'status') return { ok: true, connected: Boolean(nativePort), title: lastChapter, error: lastError };
    if (message.action === 'start') {
      const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
      if (!tab?.id) throw new Error('找不到当前网页，请先打开起点章节。');
      return start(tab.id);
    }
    if (message.action === 'reconnect') {
      await restored;
      if (boundTab !== null) return start(boundTab);
      const state = await sendNative({ type: 'ping' }); lastError = ''; return { ok: true, ...state };
    }
    if (message.action === 'settings') return sendNative({ type: 'settings' });
    throw new Error('未知操作。');
  })().then(reply).catch(error => { lastError = error.message; reply({ ok: false, error: error.message }); });
  return true;
});
