(() => {
  'use strict';
  const chapterPath = /^\/chapter\/(\d+)\/(\d+)\/?$/;
  const hosts = new Set(['qidian.com', 'www.qidian.com', 'read.qidian.com']);
  const excluded = '.review,.review-count,.review-wrap,.paragraph-comment,.j_paraComment,button,script,style,[hidden],[aria-hidden="true"]';

  function chapterAddress(value, bookId = '') {
    try {
      const parsed = new URL(value);
      const match = parsed.pathname.match(chapterPath);
      if (parsed.protocol !== 'https:' || !hosts.has(parsed.hostname) || parsed.port || parsed.username || parsed.password || !match) return null;
      if (bookId && match[1] !== bookId) return null;
      return { url: parsed.origin + parsed.pathname, bookId: match[1], chapterId: match[2] };
    } catch { return null; }
  }

  function cleanText(node) {
    const copy = node.cloneNode(true);
    for (const unwanted of copy.querySelectorAll(excluded)) unwanted.remove();
    return (copy.textContent || '').replace(/[\u200b\ufeff]/g, '').trim();
  }

  function visible(node) {
    if (node.closest('[hidden],[aria-hidden="true"]')) return false;
    for (let current = node; current && current.nodeType === 1; current = current.parentElement) {
      const style = typeof getComputedStyle === 'function' ? getComputedStyle(current) : current.style;
      if (style && (style.display === 'none' || style.visibility === 'hidden')) return false;
    }
    return true;
  }

  function error(code, message) { return { ok: false, code, message }; }

  function extractChapter(doc, value) {
    const address = chapterAddress(value);
    if (!address) return error('NOT_A_CHAPTER', '请先打开起点小说的正文阅读页面。');
    const root = doc.getElementById('c-' + address.chapterId) || doc.querySelector('.read-content.j_readContent,.read-content,main.content');
    if (!root) return error('BODY_NOT_FOUND', '尚未找到正文。请确认网页已加载，并在起点页面完成登录。');
    if (root.querySelector('.subscribe-tip,.subscribe-wrap,.vip-limit-wrap,.j_subscribe')) {
      return error('SUBSCRIPTION_REQUIRED', '网页提示需要订阅，请回起点页面确认该章节的阅读权限。');
    }
    const candidates = [...root.querySelectorAll('p')].filter(visible);
    const paragraphs = candidates.map(p => {
      const text = p.querySelector('.content-text');
      return cleanText(text || p);
    }).filter(Boolean);
    if (!paragraphs.length) return error('BODY_NOT_FOUND', '正文还未加载完成，或当前网页采用了暂不支持的显示方式。');
    const joined = paragraphs.join('\n');
    if (joined.length > 400000) return error('BODY_TOO_LARGE', '正文长度超出单章处理范围，请确认打开的是章节页面。');
    if (/[\ue000-\uf8ff\ufffd]/u.test(joined)) return error('TEXT_ENCODING_UNSUPPORTED', '正文包含特殊字体编码，暂时无法保证文字准确。');
    let expectedLength = 0;
    const walker = doc.createTreeWalker(doc.body, 4);
    for (let node = walker.nextNode(); node; node = walker.nextNode()) {
      const count = /^\s*(\d{2,7})\s*字\s*$/.exec(node.textContent);
      if (count && !root.contains(node)) { expectedLength = Number(count[1]); break; }
    }
    if (expectedLength > 100 && joined.replace(/\s/g, '').length < expectedLength * 0.95) {
      return error('CHAPTER_INCOMPLETE', '取得的正文少于网页标注字数，已暂停。请确认该章可完整阅读后重试。');
    }
    function navigation(label) {
      for (const link of doc.querySelectorAll('a[href]')) {
        if (link.textContent.replace(/\s/g, '') !== label || !visible(link)) continue;
        const target = chapterAddress(new URL(link.getAttribute('href'), value).href, address.bookId);
        if (target && target.chapterId !== address.chapterId) return target.url;
      }
      return '';
    }
    const heading = doc.querySelector('h1,.j_chapterName,.read-title h3');
    const title = heading ? cleanText(heading) : doc.title.split('_')[0].trim();
    const bookLink = [...doc.querySelectorAll('a[href]')].find(a => new RegExp('/book/' + address.bookId + '/?$').test(a.getAttribute('href')));
    const bookTitle = bookLink ? cleanText(bookLink).replace(/[\ue000-\uf8ff]/g, '').trim() : '';
    return {
      ok: true,
      chapter: { ...address, title, bookTitle, paragraphs, expectedLength, nextUrl: navigation('下一章'), previousUrl: navigation('上一章') }
    };
  }
  globalThis.LineReaderExtract = { isChapterUrl: (value, bookId) => Boolean(chapterAddress(value, bookId)), extractChapter };
})();
