import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';

function load(document) {
  const window = { focusEmojiCatalog: { splitGraphemes: text => [...text] } };
  for (const name of ['media-timeline', 'gold-morph']) {
    const url = new URL('../src/AFMediaBar/Assets/Focus/' + name + '.js', import.meta.url);
    new Function('window', 'document', readFileSync(url, 'utf8'))(window, document);
  }
  return window;
}

const line = (text, start, end) => ({ text, start, end, duration: end - start });

test('gold carries grains through a short breath using the media clock, even without a current line', () => {
  const { at } = load().focusGoldMorph;
  const lines = [line('山', 1, 3), line('水', 3.32, 6), line('风', 6, 9)];
  const before = at(lines, 2.9, 0), breath = at(lines, 3.1), after = at(lines, 3.36, 1);
  assert.ok(before.outgoing && !breath.outgoing && !breath.incoming && after.incoming);
  assert.ok(before.progress < breath.progress && breath.progress < after.progress);
  assert.equal(breath.from, lines[0]);
  assert.equal(breath.to, lines[1]);
  assert.deepEqual(at(lines, 3.1, undefined, true), breath);
  assert.equal(at(lines, 5.92, 1).to, lines[2]);
  assert.deepEqual(at(lines, 2.9, 0), before);
  assert.equal(at(lines, 3.32, 1, true), null);
  for (const t of [0, 1.2, 4, 8.99, 10]) assert.equal(at(lines, t), null);
});

test('gold skips rapid cues and long rests on both sides of the boundary', () => {
  const { at } = load().focusGoldMorph;
  const lines = [line('山', 0, 2), line('水', 2, 2.4), line('风', 2.4, 4), line('天', 6, 9)];
  for (const t of [1.95, 2, 2.35, 2.45, 3.99, 4.4, 6.1]) assert.equal(at(lines, t), null);
  assert.equal(at([], 1), null);
});

test('repeated characters move to their distinct counterparts with stable paths and bounded sampling', () => {
  let reads = 0;
  const document = {
    body: { dataset: { perfTier: 'high' } },
    createElement: () => ({ getContext: () => ({
      scale() {}, fillText() {},
      getImageData(x, y, width, height) {
        reads++;
        // One fully opaque pixel at the centre of each of the three glyphs.
        const data = new Uint8ClampedArray(width * height * 4);
        for (let i = 0; i < 3; i++) data[(width * (height / 2) + (i + .5) * width / 3) * 4 + 3] = 255;
        return { data };
      },
    }) }),
  };
  const w = load(document);
  w.focusStageType = { layout(ctx, frame, stage, ink, stickers, measureOnly) {
    assert.ok(measureOnly);
    return { size: 28, font: '28px sans-serif', glyphs: [...frame.text].map((char, i) =>
      ({ char, cx: 60 + i * 100, top: 60, originY: 25, inkBounds: {} })) };
  } };
  w.focusGold = { paint: { body: 'red', crest: 'pink', glint: 'white' } };
  const relay = w.focusGoldMorph.at([line('山水山', 0, 2), line('山山水', 2, 4)], 2);
  function sample(progress) {
    const points = [];
    const ctx = { save() {}, restore() {}, beginPath() {}, moveTo() {}, lineTo() {}, stroke() {},
      fillRect(x, y, size) { points.push([x + size / 2, y + size / 2, this.globalAlpha]); } };
    assert.ok(w.focusGoldMorph.draw(ctx, { relay: { ...relay, progress }, w: 320, h: 160 }));
    return points;
  }
  const start = sample(0), end = sample(1), crossing = sample(.5);
  assert.equal(start.length, 2850);
  const slots = points => points.map(([x]) => Math.floor((x - 10) / 100));
  assert.deepEqual(slots(end), slots(start).map(i => [0, 2, 1][i]));
  assert.ok(crossing.some(([, y, a]) => y < 60 && a > .2));
  assert.deepEqual(crossing, sample(.5));
  assert.equal(reads, 2);
  w.focusGoldMorph.clear();
  assert.deepEqual(crossing, sample(.5));
  assert.equal(reads, 4);
  document.body.dataset.perfTier = 'minimal';
  assert.equal(sample(.5).length, 900);
});
