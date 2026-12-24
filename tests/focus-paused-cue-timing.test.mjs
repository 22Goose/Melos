import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';

const source = readFileSync(new URL('../src/AFMediaBar/Assets/Focus/kinetic-stage.js', import.meta.url), 'utf8');

function timingAndDraws(source, input) {
  // The real dispatch computes shared timings and draws its color glyph path. All glyphs
  // use this path so the clock contract needs no fake Canvas raster or graphics dependency.
  const glyphs = [0, 1, 2].map(index => ({
    index, nx: (index + 1) * 0.25,
    mask: {}, left: 1, top: 1, box: 2,
  }));
  let observed, draws = 0;
  const window = {
    focusInkLayers: { stamp() {} },
    focusStageType: {
      layout: () => ({ glyphs, colorGlyphs: glyphs, centerX: 50, centerY: 50, halfWidthNorm: 0.3 }),
    },
    focusSemanticFX: {
      computeGlyphMods(_plan, timing) {
        observed = { enters: [...timing.enters], leaves: [...timing.leaves], starts: [...timing.starts] };
        return { mods: null, motifs: [] };
      },
    },
  };
  new Function('window', 'document', source)(window, { createElement: () => ({ getContext: () => ({}) }) });
  window.focusKineticStage.draw({ save() {}, restore() {}, drawImage() { draws++; } }, {
    w: 100, h: 100, t: 2, age: 0, duration: 12, text: '风水月', isLive: true,
    paused: false, reduced: false,
    wordCues: [{ start: 0, end: 2 }, { start: 4, end: 6 }, { start: 8, end: 10 }],
    ...input,
  }, { id: 'gold', inkStyle: 'stardust' }, 'letters', 'auto');
  return { ...observed, draws };
}

const read = frame => timingAndDraws(source, frame);
test('paused live cue at its exact start draws all original-style lyric glyphs', () => {
  assert.deepEqual(read({ paused: true }), { enters: [1, 1, 1], leaves: [0, 0, 0], starts: [0, 4, 8], draws: 3 });
});
test('live playback still animates in from the untouched exact cue start', () => {
  assert.deepEqual(read({}), { enters: [0, 0, 0], leaves: [0, 0, 0], starts: [0, 4, 8], draws: 0 });
});
test('a mid-line pause freezes the genuine per-word entrance phase, not a static full line', () => {
  const playing = read({ age: 5 });
  const paused = read({ paused: true, age: 5 });
  assert.deepEqual(paused, playing);
  assert.deepEqual(paused.enters, [1, 1, 0]);
});
test('a pause near exit leaves the same fading phase as the paused media clock', () => {
  const playing = read({ age: 11.95 });
  assert.deepEqual(read({ paused: true, age: 11.95 }), playing);
  assert.ok(playing.leaves.some(v => v > 0));
});
test('the paused interactive preview is not affected by the live-lyric fix', () => {
  assert.deepEqual(read({ paused: true, isLive: false }), read({ isLive: false }));
  assert.equal(read({ paused: true, isLive: false }).draws, 0);
});
test('reduced motion continues to draw the original settled line and keep time cues', () => {
  assert.deepEqual(read({ reduced: true, paused: true }), read({ reduced: true, age: 5 }));
  assert.deepEqual(read({ reduced: true }).enters, [1, 1, 1]);
});

test('Focus reserves a lyric slot through timed rests and hands off at the exact vocal cue', () => {
  const window = { focusEmojiCatalog: {} };
  const js = readFileSync(new URL('../src/AFMediaBar/Assets/Focus/media-timeline.js', import.meta.url), 'utf8');
  new Function('window', js)(window);
  const { presentationAt } = window.focusMediaTimeline;
  const lines = [{ start: 10, end: 14 }, { start: 16, end: 19 }, { start: 30, end: 37 }];
  const at = t => presentationAt(lines, t, 60);
  assert.equal(presentationAt([], 0, 0), null);
  assert.deepEqual(at(0).rest, { start: 0, end: 10, nextIndex: 0, hasNext: true });
  assert.equal(at(10).index, 0);
  assert.equal(at(15), null);
  assert.deepEqual(presentationAt(lines, 15, 60, true), { index: 0, line: lines[0], age: 4 });
  assert.equal(at(19).rest.nextIndex, 2);
  assert.equal(at(29.99).rest.nextIndex, 2);
  assert.equal(at(30).line, lines[2]);
  assert.equal(at(42).rest.hasNext, false);
  assert.equal(presentationAt(lines, 42, 0), null);
  assert.equal(presentationAt(lines, 42, 0, true).line, lines[2]);
});

test('opening, instrumental gaps and the tail follow cue times without guessing at chorus or tempo', () => {
  const window = { focusEmojiCatalog: {} };
  const js = readFileSync(new URL('../src/AFMediaBar/Assets/Focus/media-timeline.js', import.meta.url), 'utf8');
  new Function('window', js)(window);
  const { presentationAt, restMotion } = window.focusMediaTimeline;
  const lines = [{start: 6, end: 10}, {start: 11, end: 15}, {start: 24, end: 30}];
  const pose = t => {
    const rest = presentationAt(lines, t, 42)?.rest;
    return rest ? restMotion(rest, t) : null;
  };
  assert.equal(pose(0).open, 0);
  assert.equal(pose(3.3).open, 1);
  assert.ok(pose(5.99).open < .001);
  assert.equal(pose(10.5), null);
  assert.equal(pose(15).flow, 1);
  const hold = pose(20);
  assert.equal(hold.open, 1);
  assert.ok(hold.flow > pose(3.3).flow && hold.flow < 1.3);
  assert.ok(pose(23.95).open < .002);
  assert.equal(pose(24), null);
  assert.ok(pose(31).flow > pose(34).flow && pose(34).flow > pose(41).flow);
  assert.deepEqual(pose(20), hold);
});

test('Focus can keep the cover during a timed rest and gives the incoming lyric a beat', () => {
  const window = { focusEmojiCatalog: {} };
  const js = readFileSync(new URL('../src/AFMediaBar/Assets/Focus/media-timeline.js', import.meta.url), 'utf8');
  new Function('window', js)(window);
  const { presentationAt, showRestCover } = window.focusMediaTimeline;
  const lines = [{ start: 10, end: 14 }, { start: 26, end: 32 }];
  const cover = (t, style = 'cover') => showRestCover(presentationAt(lines, t, 40)?.rest, t, style);
  assert.equal(cover(4), true);
  assert.equal(cover(11), false);
  assert.equal(cover(20, 'dots'), false);
  assert.equal(cover(24), true);
  assert.equal(cover(25.5), false);
  assert.equal(cover(26), false);
  assert.equal(cover(39.9), true);
  assert.equal(showRestCover(null, 0, 'cover'), false);
});

test('BUG-462 rest dots wait quietly, light in order and fold once on the playhead', () => {
  const window = { focusEmojiCatalog: {} };
  const js = readFileSync(new URL('../src/AFMediaBar/Assets/Focus/media-timeline.js', import.meta.url), 'utf8');
  new Function('window', js)(window);
  const { dotPose, positionAt } = window.focusMediaTimeline;
  const dots = remaining => [0, 1, 2].map(i => dotPose(i, 16 - remaining, remaining, false));
  assert.deepEqual(dots(12), dots(5));
  for (const [remaining, count] of [[2.4, 0], [1.98, 1], [1.5, 2], [1, 3], [.04, 0]]) {
    assert.equal(dots(remaining).filter(p => p.opacity > .9).length, count);
  }
  assert.equal(dotPose(2, 4, .45, false, .42).opacity, 0);
  assert.ok(dots(.24)[0].shift > 0 && dots(.24)[2].shift < 0);
  assert.deepEqual(dotPose(0, 1, 4, true), dotPose(0, 5, .05, true));
  assert.deepEqual(dotPose(0, 4, Infinity, false), dotPose(0, 9, Infinity, false));
  const clock = { receivedAt: 0, position: 14, isPlaying: false, playbackRate: 2 };
  assert.deepEqual(dots(16 - positionAt(clock, 2200)), dots(2));
  assert.deepEqual(dots(16 - positionAt({ ...clock, isPlaying: true }, 250)), dots(1.5));
});

test('multi-line lyrics keep one incoming row per edge and clamp after jumps', () => {
  const window = { focusEmojiCatalog: {} };
  const js = readFileSync(new URL('../src/AFMediaBar/Assets/Focus/media-timeline.js', import.meta.url), 'utf8');
  new Function('window', js)(window);
  const { verseRange } = window.focusMediaTimeline;
  assert.deepEqual(verseRange(20, 0, 2), { first: 0, last: 3 });
  assert.deepEqual(verseRange(20, 10, 2), { first: 7, last: 13 });
  assert.deepEqual(verseRange(20, 19, 2), { first: 16, last: 19 });
  assert.deepEqual(verseRange(20, 9, 1), { first: 7, last: 11 });
  assert.deepEqual(verseRange(2, 1, 1), { first: 0, last: 1 });
});

test('multi-line word timing keeps punctuation, spaces and repeated words after a backward seek', () => {
  const window = { focusEmojiCatalog: { splitGraphemes: text => [...text] } };
  const js = readFileSync(new URL('../src/AFMediaBar/Assets/Focus/media-timeline.js', import.meta.url), 'utf8');
  new Function('window', js)(window);
  const { prepareLyrics, positionAt } = window.focusMediaTimeline;
  const [line] = prepareLyrics([{ text: '回声， 回声。', start: 70, end: 77, words: [
    { text: '回声', start: 70, end: 71 }, { text: '回声', start: 73, end: 76 },
  ] }]);
  assert.equal(line.parts.join(''), line.text);
  assert.deepEqual(line.partStarts, [0, 3]);
  const lit = position => line.partStarts.filter(t => t <= positionAt({ position, isPlaying: false, playbackRate: 1 }, 5000) - line.start).length;
  assert.equal(lit(73), 2);
  assert.equal(lit(72.99), 1);
  assert.equal(lit(70), 1);
});

test('Focus typography resolves each scene and distinguishes mixed-script lyrics', () => {
  const window = {};
  const catalog = readFileSync(new URL('../src/AFMediaBar/Assets/Focus/stage-catalog.js', import.meta.url), 'utf8');
  new Function('window', catalog)(window);
  const { classifyBilingualScript, STAGES, FONT_STACKS } = window.focusCatalog;
  for (const stage of STAGES) assert.ok(FONT_STACKS[stage.type[0]], stage.id);
  for (const line of ['你好 Moon', '風の歌', '별빛']) assert.equal(classifyBilingualScript(line), 'cjk');
  for (const line of ['Slowly, 月光', 'Morning light']) assert.equal(classifyBilingualScript(line), 'latin');
  assert.match(FONT_STACKS.kai, /KaiTi/);
});

test('verse travel leaves a hold at fast cues, overlapping lines and high playback rates', () => {
  const window = { focusEmojiCatalog: {} };
  const js = readFileSync(new URL('../src/AFMediaBar/Assets/Focus/media-timeline.js', import.meta.url), 'utf8');
  new Function('window', js)(window);
  const { verseMotionMs } = window.focusMediaTimeline;
  const lines = [{ start: 1, end: 3 }, { start: 1.5, end: 5 }];
  assert.equal(verseMotionMs(lines, 0, 1, 1, false), 310);
  assert.equal(verseMotionMs(lines, 0, 1, 2, false), 155);
  assert.equal(verseMotionMs(lines, 1, 2, 1, false), 460);
  assert.equal(verseMotionMs(lines, 1, 2, 1, true), 310);
  assert.equal(verseMotionMs(lines, 1, 4.75, 1, false), 155);
  assert.equal(verseMotionMs(lines, 1, 5.2, 1, false), 0);
});

test('translation follows the media clock, including pause, quick cues and reduced motion', () => {
  const window = { focusEmojiCatalog: {} };
  const js = readFileSync(new URL('../src/AFMediaBar/Assets/Focus/media-timeline.js', import.meta.url), 'utf8');
  new Function('window', js)(window);
  const { translationOffset } = window.focusMediaTimeline;
  for (const duration of [.24, 1, 5]) {
    const offset = (age, options) => translationOffset({ age, duration, ...options });
    assert.equal(offset(0), 6);
    assert.equal(offset(0, { paused: true }), 0);
    assert.equal(offset(duration / 2), 0);
    assert.equal(offset(duration * .99, { reduced: true }), 0);
    assert.equal(offset(duration * .99), offset(duration * .99, { paused: true }));
    const values = Array.from({ length: 101 }, (_, i) => offset(duration * i / 100));
    assert.ok(values.every((v, i) => !i || v <= values[i - 1]));
    assert.ok(Math.abs(values.at(-1) + 3) < 1e-6);
  }
});

test('BUG-701: a delayed first word holds the translation without extending the line', () => {
  const window = { focusEmojiCatalog: { splitGraphemes: t => [...t] } };
  const js = readFileSync(new URL('../src/AFMediaBar/Assets/Focus/media-timeline.js', import.meta.url), 'utf8');
  new Function('window', js)(window);
  const { prepareLyrics, translationOffset, translationOpacity } = window.focusMediaTimeline;
  const [line] = prepareLyrics([{ start: 5, end: 7, text: '风起',
    words: [{ text: '风', start: 5.8, end: 6.3 }, { text: '起', start: 6.3, end: 7 }] }]);
  const first = line.wordCues[0].start;
  const alpha = (age, flags) => translationOpacity(translationOffset({ age, duration: line.duration, ...flags }, first));
  assert.equal(alpha(.5), 0);
  assert.equal(alpha(.5, { paused: true }), 0);
  assert.equal(alpha(1.3), 1);
  assert.ok(alpha(2) < 1e-6);
  assert.equal(alpha(0, { paused: true }), 1);
  assert.equal(alpha(.5, { reduced: true }), 1);
  assert.equal(translationOffset({ age: .5, duration: line.duration }), 0);
});

test('BUG-687: both languages clear at the cue boundary and a seek can bring them back', () => {
  const window = { focusEmojiCatalog: {} };
  const js = readFileSync(new URL('../src/AFMediaBar/Assets/Focus/media-timeline.js', import.meta.url), 'utf8');
  new Function('window', js)(window);
  const { presentationAt, translationOffset, translationOpacity } = window.focusMediaTimeline;
  for (const duration of [.15, 1.6, 4.2]) {
    const lines = [{ start: 0, end: duration }, { start: duration + 1.6, end: duration + 4 }];
    const at = t => presentationAt(lines, t, 12);
    const alpha = age => translationOpacity(translationOffset({ age, duration }));
    assert.equal(alpha(0), 0);
    assert.equal(alpha(duration / 2), 1);
    assert.ok(alpha(duration * .99) < alpha(duration * .95));
    assert.ok(alpha(duration) < 1e-6);
    assert.equal(at(duration), null);
    assert.equal(at(duration + 1.59), null);
    assert.equal(at(lines[1].start).index, 1);
    assert.equal(at(duration / 2).index, 0);
  }
});
