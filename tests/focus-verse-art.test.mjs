import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';

function load(name, window, document) {
  const url = new URL('../src/AFMediaBar/Assets/Focus/' + name, import.meta.url);
  new Function('window', 'document', readFileSync(url, 'utf8'))(window, document);
}

function timeline() {
  const window = { focusEmojiCatalog: { splitGraphemes: text => [...text] } };
  load('media-timeline.js', window);
  return window;
}

const vocal = {
  start: 0, end: 3, text: '等天明',
  words: [{ text: '等', start: 0, end: .2 }, { text: '天明', start: 1, end: 3 }],
};

function readCanvas(age, options = {}, mode = 'letters') {
  const window = timeline();
  const [line] = window.focusMediaTimeline.prepareLyrics([vocal]);
  const glyphs = [...vocal.text].map((char, index) => ({
    char, index, row: 0, cx: 20 + 20 * index, cy: 50, nx: .2, ny: .5, top: 30, originY: 24,
    inkBounds: { left: 10 + 20 * index, right: 30 + 20 * index },
  }));
  const plan = { glyphs, colorGlyphs: [], font: '500 20px serif', size: 20, centerX: 50, centerY: 50, halfWidthNorm: .3 };
  const guide = [], edges = [];
  let observed;
  window.focusStageType = { layout: () => plan };
  window.focusInkLayers = { stamp() {} };
  window.focusCoverFields = { waterline: () => 1 };
  window.focusAirStage = { draw(_ctx, _frame, _theme, _plan, timing) { observed = timing; } };
  load('kinetic-stage.js', window, { createElement: () => ({ getContext: () => ({}) }) });
  const ink = {
    save() {}, restore() {}, fillRect() {},
    fillText(char) { guide.push(char); },
    createLinearGradient(x) { edges.push(x); return { addColorStop() {} }; },
  };
  window.focusKineticStage.draw(ink, { w: 100, h: 100, t: 0, isLive: true, age, ...line, ...options },
    { id: 'tide', inkStyle: 'prism', inkVariant: 'water' }, mode, 'auto');
  return { guide: guide.join(''), edges, enters: [...observed.enters], leaves: [...observed.leaves] };
}

test('unsung words stay readable and a whole held word follows one edge through pause and seek', () => {
  assert.equal(readCanvas(.5).guide, '天明');
  const beginning = readCanvas(1.4);
  const ending = readCanvas(2.5);
  assert.equal(beginning.edges.length, 1);
  assert.equal(ending.edges.length, 1);
  assert.ok(beginning.edges[0] < ending.edges[0]);
  assert.deepEqual(readCanvas(1.4, { paused: true }), beginning);
  assert.deepEqual(readCanvas(1.4, { reduced: true }).edges, []);
  assert.equal(readCanvas(3).guide, vocal.text);
  assert.equal(readCanvas(.5, { wordCues: null }).guide, '');
});

test('very short lines and late final syllables get a readable hold before their shared exit', () => {
  const quick = readCanvas(.09, { duration: .16, wordCues: null }, 'line');
  assert.deepEqual(quick.enters, [1, 1, 1]);
  assert.deepEqual(quick.leaves, [0, 0, 0]);
  const cues = [{ start: 0, end: 1 }, { start: 1, end: 1.9 }, { start: 1.9, end: 2 }];
  const hold = readCanvas(1.955, { wordCues: cues, duration: 2 });
  assert.deepEqual(hold.enters, [1, 1, 1]);
  assert.deepEqual(hold.leaves, [0, 0, 0]);
  const { leaves } = readCanvas(1.99, { wordCues: cues, duration: 2 });
  assert.ok(leaves[0] > 0 && leaves.every(amount => amount === leaves[0]));
});

test('multiline only fills timed sustains and stops the fill on pause, seek or teardown', () => {
  const window = timeline();
  const motions = [];
  function createElement() {
    return {
      children: [], dataset: {}, classList: { toggle() {}, add() {}, remove() {} },
      style: { setProperty() {}, removeProperty() {} }, scrollHeight: 32,
      replaceChildren() { this.children = []; },
      insertBefore(child) { this.children.push(child); },
      append(child) { this.children.push(child); },
      addEventListener() {}, querySelector() {}, setAttribute() {},
      animate(_frames, { duration }) {
        const motion = {
          duration, playState: 'running', currentTime: 0,
          pause() { this.playState = 'paused'; },
          play() { this.playState = 'running'; },
          cancel() { this.playState = 'idle'; },
        };
        motions.push(motion);
        return motion;
      },
    };
  }
  window.focusCatalog = { classifyBilingualScript: () => 'cjk' };
  load('multiline.js', window, { createElement });
  const stack = createElement();
  const verses = window.createFocusVerses(stack, () => {});
  const lines = window.focusMediaTimeline.prepareLyrics([vocal]);
  const stage = {};
  const render = (age, rate = 1, reduced = false) => {
    verses.render(lines, { index: 0, age }, age, 960, 540, false, true, true, stage, { scale: 1 }, reduced, rate);
  };
  render(.15);
  assert.equal(motions.length, 0, 'a breath after a short syllable is not a held note');
  render(1.5);
  assert.equal(motions[0].duration, 2000);
  assert.equal(motions[0].currentTime, 500);
  verses.setPlaying(false);
  render(1.75);
  assert.equal(motions[0].playState, 'paused');
  assert.equal(motions[0].currentTime, 750);
  verses.setPlaying(true);
  render(2, 1.5);
  assert.equal(motions[0].playState, 'running');
  assert.equal(motions[0].playbackRate, 1.5);
  render(.1);
  assert.equal(motions[0].playState, 'idle');
  render(1.5, 1, true);
  assert.equal(motions.length, 1);
  render(1.5);
  verses.clear();
  assert.equal(motions[1].playState, 'idle');
});

test('character timestamps respect Japanese phrases and toggling translations invalidates sticker placement', () => {
  const window = timeline();
  const ctx = {
    save() {}, restore() {}, setTransform() {}, clearRect() {}, scale() {}, fillText() {},
    measureText(text) {
      const size = Number(this.font.match(/([0-9.]+)px/)[1]);
      return {
        width: [...text].length * size, actualBoundingBoxAscent: size * .8, actualBoundingBoxDescent: size * .2,
        actualBoundingBoxLeft: size * .5, actualBoundingBoxRight: size * .5,
      };
    },
  };
  load('gray-lyrics.js', window, { createElement: () => ({ getContext: () => ctx }) });
  load('emoji-stickers.js', window);
  const text = '月明かりが波の向こうで静かに揺れている';
  const frame = { w: 1080, h: 600, text, parts: [...text] };
  const layout = hasTranslation => window.focusStageType.layout(ctx, { ...frame, hasTranslation },
    { id: 'cosmic' }, 'silk', true);
  const single = layout(false);
  assert.equal(single.glyphs.filter(g => g.row === 0).map(g => g.char).join(''), '月明かりが波の向こうで');
  const bottom = Math.max(...single.glyphs.map(g => g.inkBounds.bottom));
  function place(plan) {
    const last = plan.glyphs.at(-1);
    const motif = { focusIndex: last.index, anchorDir: 1, row: last.row, spanCx: last.cx, priority: 1, start: last.index };
    window.focusEmojiStickers.place(plan, [motif]);
    return motif.sticker.rect.bottom;
  }
  assert.ok(place(single) > bottom);
  const bilingual = layout(true);
  assert.notEqual(single, bilingual);
  assert.ok(place(bilingual) <= bottom);
});
