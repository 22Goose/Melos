import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';

const peak = { kick: .95, spark: .86, energy: .7, drive: 1 };

function openStage(tier = 'high', fallback = false) {
  let clock = 100;
  const noop = () => {};
  const uniforms = {};
  const gl = new Proxy({
    createProgram: () => ({}), createShader: () => ({}), createBuffer: () => ({}),
    getProgramParameter: () => true, getUniformLocation: (_, name) => name,
    uniform1f(key, v) { uniforms[key] = v; },
    uniform4fv(key, v) { uniforms[key] = [...v]; },
  }, { get: (obj, key) => obj[key] ?? noop });
  const canvas = {
    getContext: () => fallback ? null : gl,
    setAttribute: noop, addEventListener: noop,
  };
  const document = { body: { dataset: { perfTier: tier } }, createElement: () => canvas };
  const window = { devicePixelRatio: 2 };
  for (const name of ['stage-catalog', 'gradflow-engine']) {
    const file = new URL('../src/AFMediaBar/Assets/Focus/' + name + '.js', import.meta.url);
    new Function('window', 'document', 'performance', readFileSync(file, 'utf8'))(
      window, document, { now: () => clock });
  }
  const flow = window.focusGradFlow;
  const stages = window.focusCatalog.STAGES.filter(stage => stage.engine === 'gradflow');
  function draw(stage, music, paused = false, reduced = false) {
    flow.render(1920, 1080, 1 / 30, stage, null, reduced, paused, 0, music);
    return { ...uniforms };
  }
  return { stages, flow, draw, canvas, advance: ms => clock += ms };
}

test('all GradFlow materials receive smoothed controls and hold their pose when paused', () => {
  const { stages, flow, draw, canvas } = openStage('minimal');
  assert.equal(stages.length, 22);
  const variants = new Set();
  for (const stage of stages) {
    flow.setStage(stage, true);
    const a = draw(stage, peak);
    assert.ok(a.u_music.every(v => v > 0 && v < 1), stage.id);
    assert.ok(a.u_travel > 0);
    assert.equal(canvas.width, 720);
    assert.deepEqual(draw(stage, null, true), a);
    variants.add(stage.shaderType + '/' + a.u_weave.join(','));
    const b = draw(stage, peak, false, true);
    assert.deepEqual(b.u_music, [0, 0, 0, 0]);
    assert.equal(b.u_travel, a.u_travel);
    assert.deepEqual(draw(stage, peak, false, true), b);
  }
  assert.equal(variants.size, stages.length);
});

test('a refrain carries a wave forward even after a kick fades, without snapping during silk changes', () => {
  const { stages, flow, draw, advance } = openStage();
  const [blue, violet] = stages;
  flow.setStage(blue, true);
  const rest = draw(blue, null);
  assert.equal(rest.u_travel, 0);
  const kick = draw(blue, { kick: .7 });
  const fading = draw(blue, {});
  assert.ok(fading.u_travel > kick.u_travel && fading.u_music[0] < kick.u_music[0]);
  flow.setStage(violet);
  advance(700);
  const mid = draw(violet, peak);
  assert.deepEqual(mid.u_weave, [.5, .5, 0, 0]);
  advance(3000);
  flow.resumeAfterPhoto(3000);
  assert.deepEqual(draw(violet, peak, true), mid);
  advance(700);
  const end = draw(violet, peak);
  assert.deepEqual(end.u_weave, [0, 1, 0, 0]);
  assert.ok(end.u_travel - mid.u_travel > fading.u_travel - kick.u_travel);
  flow.deactivate();
  flow.setStage(blue, true);
  assert.equal(draw(blue, null).u_travel, 0);
});

test('the same downbeat travels further in a refrain across all materials', () => {
  const { stages, flow, draw } = openStage();
  for (const stage of stages) {
    function attack(drive) {
      flow.deactivate();
      flow.setStage(stage, true);
      let held;
      for (let i = 0; i < 45; i++) held = draw(stage, { energy: .65, drive });
      return draw(stage, { energy: .65, drive, kick: .9 }).u_travel - held.u_travel;
    }
    assert.ok(attack(.88) > 2.2 * attack(0), stage.id);
  }
});

test('without WebGL the 2D fallback shares the same rhythm and holds its position', () => {
  const { stages, draw, flow } = openStage('minimal', true);
  function read(music, paused) {
    let spot;
    const gradient = { addColorStop() {} };
    draw(stages[0], music, paused);
    flow.drawFallback({
      createLinearGradient: () => gradient,
      createRadialGradient(...args) { spot = args; return gradient; },
      fillRect() {},
    }, 1024, 512, stages[0], false);
    return spot;
  }
  const origin = read(null);
  const hit = read(peak);
  assert.ok(hit[5] > origin[5]);
  assert.deepEqual(read(null, true), hit);
});
