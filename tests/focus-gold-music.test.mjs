import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';

function player() {
  const window = {};
  const url = new URL('../src/AFMediaBar/Assets/Focus/gold-music.js', import.meta.url);
  new Function('window', readFileSync(url, 'utf8'))(window);
  const engine = window.focusGoldMusic;
  const media = { isPlaying: true, trackId: 3 };
  const requests = [];
  const host = { postMessage: m => requests.push(m) };
  const lines = ['听风就好', '让光流过', '天刚亮', '去远方', '听风，就好！', '让光流过', '听风就好']
    .map((text, i) => ({ text, start: i * 4, end: i * 4 + 4 }));
  const draw = (now, index, low) => engine.frame(host, media, lines, index, now, low);
  const reply = (now, pulse, trackId = media.trackId) => engine.accept({ trackId, pulse }, now);
  return { media, draw, reply, requests };
}

const beat = { energy: .8, kick: .9, spark: .6, lift: 0 };

test('the first and later refrain respond to music, isolated repeats and silence stay at cruise', () => {
  function measure(index, pulse) {
    const { draw, reply } = player();
    for (let i = 0; i < 50; i++) {
      draw(i * 34, index);
      reply(i * 34 + 1, pulse);
    }
    return draw(1700, index).drive;
  }
  for (const i of [0, 1, 4, 5]) assert.ok(measure(i, beat) > .8);
  for (const i of [2, 3, 6]) assert.equal(measure(i, beat), 0);
  assert.equal(measure(0, { energy: 0 }), 0);
  assert.ok(measure(undefined, { ...beat, lift: 1 }) > .9);
});

test('one audio read in flight, late and wrong-song replies cannot energize another track', () => {
  const { draw, reply, requests, media } = player();
  for (let t = 0; t < 250; t += 8) draw(t, 0);
  assert.deepEqual(requests, [{ type: 'focusPulse', trackId: 3 }]);
  reply(248, beat);
  assert.equal(draw(260, 0).kick, 0);
  reply(261, beat, 22);
  assert.equal(draw(268, 0).kick, 0);
  reply(269, beat);
  const active = draw(282, 0);
  assert.ok(active.kick > .2 && active.spark > .1);
  media.isPlaying = false;
  const n = requests.length;
  assert.deepEqual(draw(1200, 1), active);
  assert.equal(requests.length, n);
  media.isPlaying = true;
  assert.equal(draw(1300, 1).kick, 0);
  media.trackId++;
  reply(1306, beat, 3);
  assert.equal(draw(1310, 1).kick, 0);
});

test('low tier limits sampling and a stalled host coasts down to the original flight', () => {
  const { draw, reply, requests } = player();
  for (let t = 0; t < 1000; t += 10) {
    draw(t, 0, true);
    reply(t + 1, beat);
  }
  assert.equal(requests.length, 20);
  assert.ok(draw(1000, 0, true).drive > .6);
  for (let t = 1050; t < 2600; t += 50) draw(t, 0, true);
  assert.ok(draw(2600, 0, true).drive < .01);
});
