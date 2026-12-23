// Gold dust. All motion is sampled from the scene and cue clocks, including seeks.
window.focusGold = (() => {
  'use strict';

  const tau = 2 * Math.PI;
  const clamp = v => Math.max(0, Math.min(1, v));
  const smooth = v => { const x = clamp(v); return x * x * (3 - 2 * x); };
  function seeded(n) {
    return () => { n = (Math.imul(n, 1664525) + 1013904223) | 0; return (n >>> 0) / 4294967296; };
  }
  function surface(w, h) {
    const canvas = document.createElement('canvas');
    canvas.width = Math.max(1, Math.ceil(w));
    canvas.height = Math.max(1, Math.ceil(h));
    return canvas;
  }
  function inexpensive() {
    const tier = document.body?.dataset?.perfTier;
    return tier === 'minimal' || tier === 'efficiency';
  }

  // A broken veil of fine silver dust, partly behind a much warmer, thinner cloud.
  // Columns are the centre, spread, shear, relative grain count and scattered light.
  const silver = [
    [.333, .250, .068, .123,  .09, 1.5, '#e4dbd554'],
    [.622, .206, .054, .115,  .24, 1.1, '#d8d0d753'],
    [.687, .640, .076, .143, -.32, 1.5, '#ddd2c951'],
    [.285, .582, .090, .145, -.13, 1.0, '#cdb8b129'],
    [.542, .843, .138, .075, -.36,  .8, '#d9c4b428'],
    [.497, .105, .131, .061,  .15,  .5, '#c6aeaa13'],
  ];
  const amber = [
    [.438, .407, .116, .163,  .08, 1.3, '#d4a27041'],
    [.566, .350, .085, .092, -.21,  .7, '#b4383059'],
    [.565, .666, .080, .155,  .21, 1.0, '#be473e50'],
    [.374, .647, .076, .113,  .26,  .6, '#ac764330'],
    [.487, .501, .182, .237,  .03, 2.1, '#ac7b6333'],
  ];
  let sky, inks = new WeakMap();

  // Let the dark sky show through between the two banks of dust. This
  // low-resolution mask only runs while the background is being prepared.
  function clearings() {
    const canvas = surface(400, 240), ctx = canvas.getContext('2d');
    ctx.scale(canvas.width, canvas.height);
    for (const [x, y, rx, ry, opacity] of [
      [.484, .248, .071, .163, .63], [.558, .221, .061, .117, .72],
      [.527, .377, .050, .079, .38], [.480, .632, .071, .197, .60],
      [.356, .785, .080, .241, .62], [.589, .611, .072, .162, .36],
    ]) {
      ctx.save();
      ctx.translate(x, y);
      ctx.scale(rx, ry);
      const cut = ctx.createRadialGradient(0, 0, .2, 0, 0, 1);
      cut.addColorStop(0, '#000');
      cut.addColorStop(1, 'transparent');
      ctx.fillStyle = cut;
      ctx.globalAlpha = opacity;
      ctx.fillRect(-1, -1, 2, 2);
      ctx.restore();
    }
    return canvas;
  }

  function veil(clouds, w, h, warm) {
    const canvas = surface(w, h), ctx = canvas.getContext('2d');
    const random = seeded(warm ? 1403 : 717);
    const sample = () => random() + random() + random() - 1.5;
    const image = ctx.createImageData(w, h), data = image.data;
    const stride = w * 4;
    // Subpixel footprints accumulate on the alpha plane. No full-screen readback.
    for (const [cx, cy, sx, sy, skew, weight] of clouds) {
      const count = Math.round(w * h * weight * .009);
      for (let i = 0; i < count; i++) {
        const u = 2 * sample(), v = 2 * sample();
        const x = cx + (u + v * skew) * sx;
        const y = cy + v * sy;
        const px = (x + .019 * Math.sin(17 * y + 9 * x) + .008 * Math.sin(33 * y - 9 * x)) * w;
        const py = (y + .031 * Math.cos(17 * x - 4 * y) + .011 * Math.sin(37 * x + 18 * y)) * h;
        if (px < 0 || py < 0 || px >= w - 1 || py >= h - 1) continue;
        const dx = px % 1, dy = py % 1;
        const offset = ((py | 0) * w + (px | 0)) * 4 + 3;
        const falloff = smooth(Math.min(px / w, 1 - px / w) * 4.15 - .18)
          * (.24 + .76 * smooth(Math.min(py / h, 1 - py / h) * 4.75));
        // A quieter channel through the middle keeps the silhouettes clean.
        const a = (x - .5) * 5.5, b = (y - .48) * 4.2;
        const pocket = .38 + .62 * smooth(a * a + b * b);
        const light = (20 + random() ** 2 * 128) * (warm ? .60 : 1) * falloff * pocket;
        data[offset] += (1 - dx) * (1 - dy) * light;
        data[offset + 4] += dx * (1 - dy) * light;
        data[offset + stride] += (1 - dx) * dy * light;
        data[offset + stride + 4] += dx * dy * light;
      }
    }
    for (let i = 0; i < data.length; i += 4) {
      if (!data[i + 3]) continue;
      data[i] = warm ? 253 : 221;
      data[i + 1] = warm ? 184 : 212;
      data[i + 2] = warm ? 130 : 209;
    }
    ctx.putImageData(image, 0, 0);
    return canvas;
  }

  function buildSky(w, h, low) {
    const random = seeded(1387);
    const clouds = surface(400, 240), g = clouds.getContext('2d');
    g.scale(clouds.width, clouds.height);
    for (const [x, y, sx, sy, , , color] of [...amber, ...silver]) {
      g.save();
      g.translate(x, y);
      g.scale(sx * 3.18, sy * 3.18);
      const pool = g.createRadialGradient(0, 0, 0, 0, 0, 1);
      pool.addColorStop(0, color);
      pool.addColorStop(1, 'transparent');
      g.fillStyle = pool;
      g.fillRect(-1, -1, 2, 2);
      g.restore();
    }
    const ember = surface(32, 32), b = ember.getContext('2d');
    const spark = b.createRadialGradient(16, 16, 0, 16, 16, 16);
    spark.addColorStop(0, '#fff6cd');
    spark.addColorStop(.22, '#ffd09bea');
    spark.addColorStop(.38, '#ffaf6766');
    spark.addColorStop(1, '#ffad5600');
    b.fillStyle = spark;
    b.fillRect(0, 0, 32, 32);
    const motes = Array.from({ length: low ? 78 : 246 }, (_, i) => ({
      x: random(), y: random(), z: i < 24 ? .78 + random() * .22 : random() * .64,
      phase: random() * tau,
    }));
    const back = veil(silver, w, h, false), front = veil(amber, w, h, true);
    const dusk = clearings();
    g.globalCompositeOperation = 'destination-out';
    g.drawImage(dusk, 0, 0, 1, 1);
    for (const layer of [back, front]) {
      const ctx = layer.getContext('2d');
      ctx.globalCompositeOperation = 'destination-out';
      ctx.drawImage(dusk, 0, 0, w, h);
    }
    return { w, h, low, clouds, ember, motes, back, front };
  }

  function backgroundColor(light) {
    if (!light) return sky.clouds;
    if (sky.light === light) return sky.tint;
    sky.light = light;
    sky.tint ??= surface(sky.clouds.width, sky.clouds.height);
    const ctx = sky.tint.getContext('2d');
    ctx.save();
    ctx.globalCompositeOperation = 'copy';
    ctx.drawImage(sky.clouds, 0, 0);
    ctx.globalCompositeOperation = 'source-atop';
    const tint = ctx.createLinearGradient(0, 0, sky.tint.width, sky.tint.height);
    tint.addColorStop(0, light.tone('#211a17', 0, .09, .8));
    tint.addColorStop(.37, light.tone('#c7a899', 2, .66, .84));
    tint.addColorStop(.65, light.tone('#914833', 3, .38, .8));
    tint.addColorStop(1, light.tone('#35201b', 1, .2, .9));
    ctx.globalAlpha = .52 * light.amount;
    ctx.fillStyle = tint;
    ctx.fillRect(0, 0, sky.tint.width, sky.tint.height);
    ctx.restore();
    return sky.tint;
  }

  function drawBackground(ctx, frame) {
    const { w, h } = frame;
    const low = inexpensive();
    const scale = Math.min((low ? 920 : 1760) / Math.max(w, h), (ctx.canvas?.width || w) / w);
    const pw = Math.max(1, Math.round(w * scale)), ph = Math.max(1, Math.round(h * scale));
    // Reuse the same grains through small changes during a window drag.
    if (!sky || Math.abs(pw - sky.w) > sky.w * .1 || Math.abs(ph - sky.h) > sky.h * .1 || sky.low !== low)
      sky = buildSky(pw, ph, low);
    const t = frame.reduced ? 0 : frame.t;
    const light = window.focusAlbum?.material(frame.reduced);
    const span = Math.min(w, h);
    ctx.save();
    ctx.fillStyle = '#0c0909';
    ctx.fillRect(0, 0, w, h);
    ctx.drawImage(backgroundColor(light), 0, 0, w, h);
    const dx = w * .012 * Math.sin(.13 * t), dy = h * .014 * Math.cos(.16 * t);
    ctx.drawImage(sky.back, dx - w * .02, dy - h * .02, w * 1.04, h * 1.04);
    ctx.drawImage(sky.front, -dx * 1.45 - w * .03, -dy - h * .03, w * 1.06, h * 1.06);
    for (const { x, y, z, phase } of sky.motes) {
      const phaseT = phase + t * (.13 + .18 * z);
      const px = x * w + span * (.004 + .015 * z) * Math.sin(phaseT);
      const py = y * h + span * (.012 + .014 * z) * Math.cos(phaseT * .83 + x);
      const size = Math.max(2, span * (.0025 + .017 * z ** 4));
      const distance = Math.abs(x - .5) + Math.abs(y - .49);
      ctx.globalAlpha = (.18 + .82 * z) * (.74 + .26 * Math.sin(phase + .6 * t)) * smooth(distance * 4.5);
      ctx.drawImage(sky.ember, px - size / 2, py - size / 2, size, size);
    }
    ctx.restore();
  }

  // Sample the exact shaped glyph once. Bright flakes, pores and ragged edges
  // remain registered to the strokes even at fractional DPI and on long holds.
  function bakeGlyph(glyph, size, low) {
    const { mask, box, inkBounds } = glyph, side = mask.width;
    const random = seeded(glyph.char.codePointAt(0) + 721 * glyph.index);
    const m = mask.getContext('2d').getImageData(0, 0, side, side).data;
    const paper = surface(side, side), g = paper.getContext('2d');
    const image = g.createImageData(side, side), data = image.data;
    const ratio = box / side;
    const marks = [];
    const step = Math.max(1, Math.round(size / ratio / (low ? 24 : 38)));
    const left = Math.max(3, Math.floor((inkBounds.left - glyph.left) / ratio) - 3);
    const right = Math.min(side - 3, Math.ceil((inkBounds.right - glyph.left) / ratio) + 3);
    const top = Math.max(3, Math.floor((inkBounds.top - glyph.top) / ratio) - 3);
    const bottom = Math.min(side - 3, Math.ceil((inkBounds.bottom - glyph.top) / ratio) + 3);
    for (let y = top; y < bottom; y++) {
      for (let x = left; x < right; x++) {
        const i = (y * side + x) * 4;
        const near = i + ((random() * 7 | 0) - 3 + side * ((random() * 7 | 0) - 3)) * 4;
        const opacity = m[i + 3] * .54 + m[near + 3] * .46;
        if (opacity < 1) continue;
        const fleck = random(), fire = random();
        data[i] = 255;
        data[i + 1] = 196 + fire * 80;
        data[i + 2] = 57 + fire * 110;
        data[i + 3] = opacity * (fleck < .14 ? fleck * 3 : .94 + .06 * fleck);
        if (x % step === 0 && y % step === 0 && opacity > 65) {
          marks.push({
            x: (x + (random() - .5) * step) * ratio,
            y: (y + (random() - .5) * step) * ratio,
            phase: random() * tau, drift: random() - .5, delay: random() * .32,
            scale: .3 + .8 * random(), hot: fire > .5,
          });
        }
      }
    }
    g.putImageData(image, 0, 0);
    // Scatter light at two short radii behind the grain, never blur the ink.
    const plate = surface(side, side), p = plate.getContext('2d');
    p.drawImage(mask, 0, 0);
    p.globalCompositeOperation = 'source-in';
    p.fillStyle = '#ff981e';
    p.fillRect(0, 0, side, side);
    g.globalCompositeOperation = 'destination-over';
    for (const [radius, strength] of [[.036, .8], [.13, .78]]) {
      g.filter = 'blur(' + radius * size / ratio + 'px)';
      g.globalAlpha = strength;
      g.drawImage(plate, 0, 0);
    }
    return { paper, marks };
  }

  function drawInk(ctx, frame, plan, mode, timing, mods, withGlyphMod) {
    const low = inexpensive();
    let ink = inks.get(plan);
    if (!ink || ink.low !== low) {
      ink = { low, glyphs: [] };
      inks.set(plan, ink);
    }
    ctx.save();
    for (let i = 0; i < plan.glyphs.length; i++) {
      const enter = timing.enters[i], exit = timing.leaves[i];
      const glyph = plan.glyphs[i], size = plan.size;
      if (glyph.isColorEmoji || !glyph.inkBounds || enter <= 0 || exit >= 1) continue;
      // Spread the raster cost over the actual sung onsets of a long line.
      const mat = ink.glyphs[i] ??= bakeGlyph(glyph, size, low);
      const stamp = () => {
        ctx.globalAlpha = smooth(enter / .68) * (1 - smooth((exit - .04) / .86));
        ctx.drawImage(mat.paper, glyph.left, glyph.top, glyph.box, glyph.box);
        if (frame.reduced) return;
        const holding = enter === 1 && exit === 0;
        const glintStep = low ? 17 : 6;
        const stride = holding ? glintStep : 1;
        // A shallow upward eddy carries the departing grains; arrivals decelerate
        // toward their own stroke instead of crossing the rest of the line.
        const reach = size * (frame.isLive && mode === 'letters' ? .48 : 1);
        for (let k = i % stride; k < mat.marks.length; k += stride) {
          const m = mat.marks[k];
          const lift = exit > 0 ? smooth((exit - m.delay) / (1 - m.delay))
            : 1 - smooth((enter - m.delay) / (1 - m.delay));
          const roll = Math.sin(m.phase + 2.4 * lift + frame.t * .56);
          const drift = (reach * lift + size * .044 * (1 + roll)) * m.scale;
          const dx = drift * (m.drift * .44 + .19 * roll + (exit > 0 ? .25 : -.21));
          const dy = drift * ((exit > 0 ? -.62 : .38) + .28 * roll);
          const r = Math.max(.75, size * .017) * (.52 + .58 * m.scale) * (1 + .84 * lift);
          const sparkle = k % glintStep === i % glintStep ? 1 : smooth(lift / .16);
          ctx.globalAlpha = sparkle * Math.sqrt(1 - lift) * (.29 + .27 * roll + .72 * lift);
          ctx.fillStyle = m.hot ? '#fffcca' : '#ffb425';
          ctx.fillRect(glyph.left + m.x + dx, glyph.top + m.y + dy, r, r * .88);
        }
      };
      if (mods?.[i]) withGlyphMod(ctx, glyph, mods[i], stamp);
      else stamp();
    }
    ctx.restore();
    return timing.telemetry;
  }

  // DOM lyrics retain their native line wrapping and word masks. Bake a
  // single small tile for those glyphs and for the still photo caption.
  function leafTexture() {
    const tile = surface(80, 80), ctx = tile.getContext('2d');
    const random = seeded(2026);
    const image = ctx.createImageData(tile.width, tile.height);
    for (let i = 0; i < image.data.length; i += 4) {
      const heat = random();
      image.data[i] = 255;
      image.data[i + 1] = 175 + heat * 94;
      image.data[i + 2] = 65 + heat * 123;
      image.data[i + 3] = random() < .1 ? 130 : 255;
    }
    ctx.putImageData(image, 0, 0);
    return 'url(' + tile.toDataURL() + ')';
  }

  function deactivate() {
    sky = null;
    inks = new WeakMap();
  }

  return { drawBackground, drawInk, leafTexture, deactivate };
})();
