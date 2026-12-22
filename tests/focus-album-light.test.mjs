import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { runInNewContext } from 'node:vm';

function openStage() {
  const albums = [], paints = [];
  const no = () => {};
  const ctx = {
    save: no, restore: no, scale: no, clearRect: no, drawImage: no,
    createRadialGradient: () => ({ addColorStop: no }),
    fillRect() { paints.push(this.globalAlpha); }
  };
  const document = {
    body: { append: no }, addEventListener: no,
    createElement: () => ({
      setAttribute: no, addEventListener: no, remove: no, style: {},
      getContext: type => type === '2d' ? ctx : null
    })
  };
  const window = {};
  let time = 1;
  const vm = { window, document, performance: { now: () => time }, devicePixelRatio: 1, Image: class {} };
  for (const name of ['stage-catalog.js', 'scene-colors.js', 'gradflow-engine.js', 'album-background.js']) {
    const url = new URL('../src/AFMediaBar/Assets/Focus/' + name, import.meta.url);
    runInNewContext(readFileSync(url, 'utf8'), vm, { filename: name });
  }
  function enableMesh() {
    window.previewCovers = ['tide', 'dusk'];
    document.createElement = () => ({
      setAttribute: no, addEventListener: no, remove: no, style: {},
      getContext: () => ({ getExtension: no })
    });
    window.FocusAMLL = { MeshGradientRenderer: class {
      setFPS() {} setLowFreqVolume() {} setRenderScale() {} setStaticMode() {}
      setFlowSpeed() {} resume() {} pause() {} dispose() {}
      async setAlbum(image) { albums.push(image.src); }
    }};
  }
  return { flow: window.focusGradFlow, album: window.focusAlbum, stages: window.focusCatalog.STAGE_MAP,
    advance: ms => time += ms, enableMesh, albums, paints, ctx };
}

const pink = { start: '#ffcde9', mid: '#fa96ba', end: '#dea8c3', accent: '#ff89b1' };
const green = { start: '#003a23', mid: '#07322d', end: '#0a2925', accent: '#42e5ab' };
const level = ([r,g,b]) => .213 * r + .715 * g + .072 * b;

test('partial palettes without surface and ink retain the original GradFlow luminance fallback', () => {
  const { flow, album, stages } = openStage();
  for (const stage of Object.values(stages).filter(s => s.engine === 'gradflow')) {
    flow.setStage(stage, true);
    const original = flow.getState();
    for (const palette of [pink, green]) {
      assert.equal(album.setPalette(palette, '', stage, true), true);
      const current = flow.getState();
      assert.equal(current.type, original.type);
      assert.notDeepEqual(current.colors, original.colors, stage.id);
      current.colors.forEach((c, i) => {
        assert.ok(c.every(v => v >= 0 && v <= 1), stage.id);
        assert.ok(Math.abs(level(c) - level(original.colors[i])) < .0001, stage.id);
      });
      assert.equal(album.setPalette({ ...palette }, '', stage, true), false);
    }
    album.setPalette(null, '', stage, true);
    assert.deepEqual(flow.getState().colors, original.colors);
  }
});

test('pale rose sleeves pair pink and white folds with dark ink only on silk', () => {
  const { flow, album, stages } = openStage();
  const rose = { start: '#FFE0E6', mid: '#FFC7D3', end: '#FFD0DA', accent: '#EFA1B3', ink: '#791F3E', light: true };
  for (const id of ['cyber', 'cosmic', 'matrix', 'plasma']) {
    const stage = stages[id];
    flow.setStage(stage, true);
    const raw = flow.getState().colors;
    album.setPalette(rose, '', stage, true);
    const colors = flow.getState().colors;
    assert.ok(colors.every(([r, g, b]) => r >= b && r > g), id);
    assert.ok(Math.min(...colors.map(level)) > .68 && Math.max(...colors.map(level)) > .98, id);
    assert.equal(album.silkFor(stage).ink.stops[0], '#602337');
    assert.equal(album.silkFor(stages.newsprint), null);
    album.setPalette({ ...rose, light: false }, '', stage, true);
    assert.equal(album.silkFor(stage), null);
    album.setPalette({ ...green, light: true }, '', stage, true);
    assert.equal(album.silkFor(stage), null);
    album.setPalette(null, '', stage, true);
    assert.deepEqual(flow.getState().colors, raw);
  }
});

test('a sky sleeve keeps blue whites, a gold sleeve stays warm and monochrome silk stays neutral', () => {
  const { flow, album, stages: { cosmic, dream } } = openStage();
  const sky = { start:'#D7EFFF', mid:'#BDE5FF', end:'#ADDDFF', accent:'#6FBFFF', ink:'#054674', light:true };
  const gold = { start:'#FFF1CB', mid:'#FFE8A9', end:'#FFE098', accent:'#FFBF55', ink:'#743809', light:true };
  const silver = { start:'#F2F4F3', mid:'#E9EDEB', end:'#DEE5E3', accent:'#B4C4C1', ink:'#293A38', light:true };
  const black = { start:'#111213', mid:'#131416', end:'#0D0E0F', accent:'#535860', ink:'#F8FBFF', light:false };
  const red = { start:'#8B0928', mid:'#9E0A2D', end:'#6B071F', accent:'#B6203A', ink:'#FFF1E4', light:false };
  for (const palette of [sky, gold, silver, black, red]) {
    album.setPalette(palette, '', cosmic, true);
    const [mid, crest, fold] = flow.getState().colors;
    assert.equal(flow.paperWeight(), Number(palette.light));
    assert.equal(album.silkFor(dream), null);
    assert.ok(level(fold) < level(mid) && level(mid) < level(crest));
    assert.ok(palette.light ? level(fold) > .68 && level(crest) > .98 : level(mid) < .25);
    if (palette === sky) assert.ok(fold[2] > fold[0] + .2);
    if (palette === gold) assert.ok(fold[0] > fold[2] + .2);
    if (palette === red) assert.ok(mid[0] > mid[2] + .25);
    if (palette === silver || palette === black) {
      for (const c of [fold, mid, crest]) assert.ok(Math.max(...c) - Math.min(...c) < .09);
    }
  }
});

test('a hold suspends colour and paper interpolation through a late sleeve and a reversal', () => {
  const { flow, album, stages: { cosmic }, advance } = openStage();
  const sky = { start:'#D7EFFF', mid:'#BDE5FF', end:'#ADDDFF', accent:'#6FBFFF', ink:'#054674', light:true };
  const paint = () => flow.render(960, 540, .016, cosmic, null, false, true);
  album.setPalette(sky, '', cosmic, true);
  album.setPalette(null, '', cosmic, false);
  advance(260);
  paint();
  const before = flow.getState().colors;
  const paper = flow.paperWeight();
  assert.ok(paper > .8 && paper < 1);
  advance(5000);
  flow.resumeAfterPhoto(5000);
  album.resumeAfterPhoto(5000);
  paint();
  assert.deepEqual(flow.getState().colors, before);
  assert.equal(flow.paperWeight(), paper);
  advance(320);
  paint();
  const interrupted = flow.paperWeight();
  album.setPalette({ ...green, light:false, ink:'#F0FFFA' }, '', cosmic, false);
  paint();
  assert.equal(flow.paperWeight(), interrupted);
  advance(500);
  paint();
  assert.ok(flow.paperWeight() < .5);
  album.setPalette(sky, '', cosmic, false);
  advance(1400);
  paint();
  assert.equal(flow.paperWeight(), 1);
});

test('the last paused frame resolves both palette and ink if motion is reduced during a fade', () => {
  const { flow, album, stages: { cyber }, advance } = openStage();
  const sky = { start:'#D7EFFF', mid:'#BDE5FF', end:'#ADDDFF', accent:'#6FBFFF', ink:'#054674', light:true };
  flow.setStage(cyber, true);
  const original = flow.getState().colors;
  for (const target of [sky, null]) {
    album.setPalette(target, '', cyber, false);
    advance(175);
    flow.render(960, 540, .016, cyber, null, true, true);
    assert.equal(flow.paperWeight(), target ? 1 : 0);
    assert.equal(flow.isTransitioning(), false);
  }
  assert.deepEqual(flow.getState().colors, original);
});

test('a late or interrupted album fade continues from the displayed frame without WebGL', () => {
  const { flow, album, stages: { cyber }, advance } = openStage();
  const paint = () => flow.render(800, 450, .016, cyber, null, false, true);
  flow.setStage(cyber, true);
  const before = flow.getState().colors;
  album.setPalette(pink, '', cyber, false);
  advance(700);
  paint();
  const midpoint = flow.getState().colors;
  assert.notDeepEqual(midpoint, before);
  album.setPalette(green, '', cyber, false);
  paint();
  assert.deepEqual(flow.getState().colors, midpoint);
  advance(1400);
  paint();
  assert.notDeepEqual(flow.getState().colors, midpoint);
  assert.equal(flow.isTransitioning(), false);
  assert.equal(album.isTransitioning(), false);
  album.setPalette(null, '', cyber, true);
  assert.deepEqual(flow.getState().colors, before);
});

test('software fallback stays dark under pale ink and light under dark ink', () => {
  const { flow, album, stages, ctx } = openStage();
  let middle;
  ctx.createLinearGradient = () => ({
    addColorStop(stop, value) {
      if (stop === .55) middle = level(value.match(/\d+/g).map(Number)) / 255;
    }
  });
  for (const stage of [stages.cosmic, stages.sahara, stages.newsprint, stages.dream]) {
    flow.setStage(stage, true);
    album.setPalette(pink, '', stage, true);
    flow.drawFallback(ctx, 960, 540, stage, true);
    assert.ok(stage.polarity === 'light' ? middle > .7 : middle < .4, stage.id);
  }
});

test('sea reflection stops repainting after a fade and detaches cleanly when disabled', () => {
  const { album, stages: { sea }, paints, advance } = openStage();
  album.setPalette(pink, '', sea, false);
  advance(700);
  const layer = album.lightFor('sea', false);
  assert.equal(paints.at(-1), .5);
  album.setPalette(null, '', sea, false);
  album.lightFor('sea', false);
  assert.equal(paints.at(-1), .5);
  advance(1400);
  assert.equal(album.lightFor('sea', false), null);
  album.setPalette(green, '', sea, true);
  assert.equal(album.lightFor('sea', false), layer);
  const count = paints.length;
  album.lightFor('sea', false);
  assert.equal(paints.length, count);
});

test('AMLL keeps one live sleeve across tide and dusk, blends their surfaces and restores the offline cover', () => {
  const { album, stages: { tide, dusk }, advance, enableMesh, albums, ctx } = openStage();
  enableMesh();
  const image = 'data:image/jpeg;base64,AA==';
  const frame = { w: 800, h: 450, paused: true };
  album.drawBackground(ctx, frame, 'tide');
  album.setPalette(pink, image, tide, true);
  album.drawBackground(ctx, frame, 'tide');
  album.drawBackground(ctx, frame, 'dusk');
  assert.equal(frame.filmAmount, 0);
  assert.equal(album.isTransitioning(), true);
  advance(700);
  album.drawBackground(ctx, frame, 'dusk');
  assert.equal(frame.filmAmount, .5);
  advance(700);
  album.drawBackground(ctx, frame, 'dusk');
  assert.equal(frame.filmAmount, 1);
  assert.equal(album.isTransitioning(), false);
  album.setPalette(null, '', dusk, true);
  album.drawBackground(ctx, frame, 'dusk');
  assert.deepEqual(albums, ['tide', image, 'dusk']);
  album.dispose();
});
