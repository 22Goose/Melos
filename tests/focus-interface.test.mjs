import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { runInNewContext } from 'node:vm';

const read = name => readFileSync(new URL('../src/AFMediaBar/Assets/Focus/' + name, import.meta.url), 'utf8');

function loadViewerText() {
  const window = {};
  for (const module of ['interface-text.js', 'atmosphere/preset.js', 'stage-catalog.js', 'emoji-catalog.js', 'song-scene.js']) {
    runInNewContext(read(module), { window }, { filename: module });
  }
  return window;
}

const han = /\p{Script=Han}/u;

test('BUG-150 switching languages updates control text and accessible names only', () => {
  const { focusText: ui } = loadViewerText();
  const html = read('focus.html');
  const items = Array.from(html.matchAll(/data-i18n(-[\w-]+)?="(\w+)"/g), ([, attr, key]) => ({
    attr: attr?.slice(1), dataset: { i18n: key }, getAttribute: () => key,
    setAttribute(name, value) { assert.equal(this.attr, name); this.textContent = value; },
  }));
  const doc = {
    documentElement: {},
    querySelectorAll: selector => items.filter(el =>
      selector === (el.attr ? '[data-i18n-' + el.attr + ']' : '[data-i18n]')),
  };
  assert.ok(items.length > 70);
  assert.match(html, /id="custom-lyric-input"[^>]*data-i18n-placeholder/);
  assert.doesNotMatch(html, /id="(?:lyric|focus-bilingual-text|custom-lyric-input)"[^>]*data-i18n="/);
  for (const [input, lang, sample] of [
    ['en-US', 'en', 'Try a line'], ['zh-Hant', 'zh-Hant', '試一句'], ['zh-CN', 'zh-Hans', '试一句'],
  ]) {
    assert.equal(ui.setLanguage(input), true);
    assert.equal(ui.setLanguage(lang), false);
    ui.localizeDocument(doc);
    assert.equal(doc.documentElement.lang, lang);
    assert.equal(ui.t('lab'), sample);
    for (const { textContent, dataset } of items) {
      assert.ok(textContent, dataset.i18n);
      assert.notEqual(textContent, dataset.i18n);
      assert.equal(han.test(textContent), lang !== 'en', textContent);
    }
    assert.ok(ui.t('previewing', '$& 風 <b>').includes('$& 風 <b>'));
  }
});

test('BUG-150 all scenes, menus and pens are localized without changing the renderer catalog', () => {
  const { focusText: ui, focusCatalog: stages, focusEmojiCatalog: emoji } = loadViewerText();
  const before = JSON.stringify([stages, emoji]);
  for (const lang of ['zh-Hant', 'en']) {
    ui.setLanguage(lang);
    const labels = [];
    for (const entry of stages.STAGES) {
      const { name, texture, note } = ui.stage(entry);
      labels.push(name, texture, note);
    }
    for (const item of stages.INK_ENGINES) {
      const { short, label, desc } = ui.ink(item);
      labels.push(short, label, desc);
    }
    for (const group of emoji.collections) labels.push(ui.collection(group));
    for (const label of labels) {
      assert.ok(label);
      assert.equal(han.test(label), lang !== 'en', label);
    }
  }
  assert.equal(JSON.stringify([stages, emoji]), before);
});

test('BUG-150 scene explanations change language without translating matched words', () => {
  const { focusText: ui, focusSongScene: pick } = loadViewerText();
  const title = pick.fromTitle('花開');
  const lyric = pick.fromLyrics({ title: 'A', artist: 'B' }, [{ parts: ['Sunlight'], start: 0 }]);
  assert.equal(title.note, 'titleMatch');
  assert.equal(lyric.note, 'lyricMatch');
  ui.setLanguage('en');
  assert.equal(ui.t(title.note, title.word), 'Inspired by “花開” in the title');
  ui.setLanguage('zh-TW');
  assert.ok(ui.t(lyric.note, lyric.word).includes('Sunlight'));
  for (const [gap, expected] of [[2, 'fast'], [4, 'relaxed'], [6, 'slow']]) {
    const lines = Array.from({length: 6}, (_, i) => ({ parts: ['123'], start: gap * i }));
    assert.equal(pick.fromLyrics({ title: '', artist: '' }, lines).note, expected);
  }
});

test('BUG-151 every emoji button actually triggers its advertised effect in every language', () => {
  const { focusText: ui, focusEmojiCatalog: emoji } = loadViewerText();
  for (const locale of ['zh-Hans', 'zh-Hant', 'en']) {
    ui.setLanguage(locale);
    for (const item of emoji.entries) {
      const word = ui.motif(item);
      assert.equal(han.test(word), locale !== 'en', word);
      assert.deepEqual(Array.from(emoji.select(word), hit => hit.id), [item.id], locale + ' ' + word);
    }
  }
});

test('BUG-151 every sample preserves the order of its effects and fits the input limit', () => {
  const { focusText: ui, focusEmojiCatalog: emoji } = loadViewerText();
  const before = JSON.stringify(emoji);
  const ids = text => Array.from(emoji.select(text), hit => hit.id);
  for (const locale of ['zh-Hans', 'zh-Hant', 'en']) {
    ui.setLanguage(locale);
    for (const original of emoji.randomPool) {
      const { label, parts, description } = ui.sample(original);
      const text = parts.join('');
      if (locale === 'en') assert.ok(!han.test(label + text + description), original.id);
      assert.ok(emoji.splitGraphemes(text).length <= 64);
      assert.deepEqual(ids(text), ids(original.parts.join('')), locale + ' ' + label);
    }
  }
  assert.equal(JSON.stringify(emoji), before);
});

test('BUG-311 contrast lyrics page by keyboard, keep a line for context and reset only on lyric change', () => {
  const viewer = read('viewer.js');
  const start = viewer.indexOf('    const accessible = frame.text');
  const end = viewer.indexOf('    const { previous, next } = timeline.adjacentLines(', start);
  const down = viewer.indexOf("  document.addEventListener('keydown',");
  const up = viewer.indexOf("  window.addEventListener('focus-flag-font-ready'", down);
  assert.ok(start > 0 && end > start && down > 0 && up > down);
  // Run the production handler with the same scroller dimensions as the 420 x 280 WebView2 probe.
  const lyricLive = {
    textContent: '', scrollTop: 0, clientHeight: 163, scrollHeight: 689,
    scrollBy(_x, y) { this.scrollTop = Math.max(0, this.scrollTop + y); },
  };
  let dispatch, open = false;
  const scope = {
    document: { addEventListener(type, listener) { if (type === 'keydown') dispatch = listener; } },
    frame: { text: '首行' }, line: { translation: 'Translation' }, previewLine: false, bilingualEnabled: true,
    emptyTitle: { textContent: 'Song' }, emptyDetail: { textContent: 'No synced lyrics' }, showEmpty: false,
    lyricLive, forcedColors: { matches: true }, dockEl: { inert: false },
    getComputedStyle: () => ({ lineHeight: '25.515px' }), isAnyPopoverOpen: () => open,
  };
  runInNewContext(viewer.slice(down, up), scope);
  const render = runInNewContext("() => {" + viewer.slice(start, end) + "}", scope);
  function press(key, input = false) {
    let prevented = false;
    dispatch({ key, target: { matches: () => input }, preventDefault() { prevented = true; } });
    return prevented;
  }
  render();
  assert.equal(lyricLive.textContent, '首行\nTranslation');
  assert.ok(press('PageDown'));
  const y = lyricLive.scrollTop;
  assert.ok(y > 130 && y < 140);
  render();
  assert.equal(lyricLive.scrollTop, y);
  assert.ok(press('PageUp'));
  assert.equal(lyricLive.scrollTop, 0);
  assert.ok(press('PageDown'));
  scope.frame.text = '';
  scope.showEmpty = true;
  render();
  assert.equal(lyricLive.textContent, 'Song\nNo synced lyrics');
  assert.equal(lyricLive.scrollTop, 0);
  assert.ok(!press('PageDown', true));
  open = true;
  assert.ok(!press('PageDown'));
  open = false;
  scope.forcedColors.matches = false;
  assert.ok(!press('PageDown'));
  scope.forcedColors.matches = true;
  lyricLive.scrollHeight = lyricLive.clientHeight;
  assert.ok(!press('PageDown'));
  assert.equal(lyricLive.scrollTop, 0);
});
