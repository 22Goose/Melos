import { strict as assert } from 'node:assert';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { runInNewContext } from 'node:vm';

const source = readFileSync(new URL('../src/AFMediaBar/Assets/Focus/album-reveal.js', import.meta.url), 'utf8');

function open() {
  // Deliberately no DOM or Image API: a track change can only fade the lyric page.
  const host = { window: {} };
  runInNewContext(source, host);
  const classes = new Set();
  const stage = { classList: { add: name => classes.add(name), remove: name => classes.delete(name) } };
  const fades = [];
  const page = {
    animate(frames, { duration }) {
      const fade = { frames, duration, playState: 'running', cancel() { this.playState = 'idle'; } };
      fades.push(fade);
      return fade;
    }
  };
  const change = host.window.createTrackFade(stage, page);
  let previous = { isConnected: false };
  function send(trackId, canFade = true, isPlaying = true, extra = {}) {
    const next = { trackId, isPlaying, isConnected: trackId != null, ...extra };
    change.update(previous, next, canFade);
    previous = next;
  }
  send(1);
  return { change, classes, fades, send };
}

test('cover changes never project artwork or hide an empty lyric stage', () => {
  const { classes, fades, send } = open();
  for (const size of [300, 1024, 4096]) {
    send(size, false, true, { sleeve: 'image-' + size, lyrics: [{ start: 21.715 }] });
  }
  assert.equal(classes.size, 0);
  assert.equal(fades.length, 0);
});

test('only the outgoing words fade, once, even if the art and timing arrive separately', () => {
  const { change, classes, fades, send } = open();
  send(2);
  send(2, true, true, { sleeve: 'new' });
  send(2, true, true, { position: 2.9, lyrics: [{ start: 21.715 }] });
  assert.equal(fades.length, 1);
  assert.equal(change.active, true);
  const [fade] = fades;
  assert.equal(fade.duration, 310);
  assert.equal(fade.frames[0].opacity, 1);
  assert.equal(fade.frames.at(-1).opacity, 0);
  fade.onfinish();
  assert.equal(change.active, false);
  assert.equal(classes.size, 0);
});

test('the first vocal, pausing or disconnecting clears the outgoing verse immediately', () => {
  for (const action of ['vocal', 'pause', 'disconnect']) {
    const { change, classes, fades, send } = open();
    send(2);
    if (action === 'vocal') change.clear();
    if (action === 'pause') send(2, true, false);
    if (action === 'disconnect') send(null);
    assert.equal(fades[0].playState, 'idle');
    assert.equal(classes.size, 0);
    assert.equal(change.active, false);
    send(2);
    assert.equal(fades.length, 1);
  }
});

test('a superseded fade cannot remove the active one during rapid switching', () => {
  const { change, classes, fades, send } = open();
  send(2);
  send(3);
  fades[0].onfinish();
  assert.equal(fades[0].playState, 'idle');
  assert.equal(change.active, true);
  assert.equal(classes.size, 1);
  send(4, false);
  assert.equal(change.active, false);
  assert.equal(classes.size, 0);
});
