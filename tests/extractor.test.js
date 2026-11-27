import test from 'node:test';
import assert from 'node:assert/strict';
import { parseHTML } from 'linkedom';
import '../extension/extractor.js';

const api = () => globalThis.LineReaderExtract;
const url = 'https://www.qidian.com/chapter/123/456/';
function page(content, footer = '') {
  return parseHTML(`<html><head><title>第一章 测试 _《测试小说》小说在线阅读 - 起点中文网</title></head><body>
    <h1>第一章 测试<span class="review">99</span></h1><main id="c-456">${content}</main>${footer}</body></html>`).document;
}

test('extracts current Qidian paragraphs without review counts, preserving numeric paragraphs', () => {
  const doc = page('<p><span class="content-text">　　窗外的雨停了。</span><span class="review">38</span></p><p><span class="content-text">2026</span><span class="review">12</span></p><p><span class="content-text">他重新翻开手中的书。</span></p>', '<a href="/chapter/123/457/">下一章</a>');
  const result = api().extractChapter(doc, url);
  assert.equal(result.ok, true);
  assert.deepEqual(result.chapter.paragraphs, ['窗外的雨停了。', '2026', '他重新翻开手中的书。']);
  assert.equal(result.chapter.title, '第一章 测试');
  assert.equal(result.chapter.nextUrl, 'https://www.qidian.com/chapter/123/457/');
});

test('removes legacy comments and hidden content while retaining inline prose', () => {
  const doc = page('<p>雨<span>停了</span>。<span class="review-count">19</span></p><p hidden>隐藏文本</p><p>天亮了。<button>评论</button></p>');
  const result = api().extractChapter(doc, url);
  assert.deepEqual(result.chapter.paragraphs, ['雨停了。', '天亮了。']);
});

test('rejects paywall content instead of accepting a preview', () => {
  const doc = page('<div class="subscribe-tip">订阅本章，即可继续阅读</div><p>这是试读内容。</p>');
  assert.equal(api().extractChapter(doc, url).code, 'SUBSCRIPTION_REQUIRED');
});

test('rejects an incomplete chapter against its displayed length', () => {
  const doc = page('<p><span class="content-text">这是很短的试读。</span></p>');
  doc.body.insertAdjacentHTML('afterbegin', '<div>3000字</div>');
  assert.equal(api().extractChapter(doc, url).code, 'CHAPTER_INCOMPLETE');
});

test('rejects a chapter that is missing one fifth of its advertised text', () => {
  const doc = page(`<p><span class="content-text">${'文'.repeat(800)}</span></p>`);
  doc.body.insertAdjacentHTML('afterbegin', '<div>1000字</div>');
  assert.equal(api().extractChapter(doc, url).code, 'CHAPTER_INCOMPLETE');
});

test('refuses foreign pages, foreign navigation, javascript URLs and different books', () => {
  assert.equal(api().isChapterUrl('https://qidian.com.evil.test/chapter/123/456/'), false);
  assert.equal(api().isChapterUrl('javascript:alert(1)'), false);
  const doc = page('<p>正文。</p>', '<a href="https://evil.test/">下一章</a><a href="/chapter/999/457/">下一章</a>');
  assert.equal(api().extractChapter(doc, url).chapter.nextUrl, '');
  assert.equal(api().extractChapter(doc, 'https://evil.test/').ok, false);
});

test('rejects unrenderable font mapping and missing bodies', () => {
  assert.equal(api().extractChapter(page('<p>\ue012\ue034</p>'), url).code, 'TEXT_ENCODING_UNSUPPORTED');
  const doc = parseHTML('<html><body>请登录</body></html>').document;
  assert.equal(api().extractChapter(doc, url).ok, false);
});
