// GradFlow's three uniforms describe different materials in each shader.
// Resolve them once per stage / sleeve change. The renderer interpolates RGB,
// including interrupted transitions, without recalculating hues per frame.
(() => {
  'use strict';

  const rgb = hex => [1, 3, 5].map(i => parseInt(hex.slice(i, i + 2), 16) / 255);
  const mix = (a, b, t) => a.map((v, i) => v + (b[i] - v) * t);
  const luma = ([r, g, b]) => .213 * r + .715 * g + .072 * b;

  // Rotate around the grey axis, then fit chroma into the available headroom
  // at the desired shader luma. A silver cover stays silver even in a prism.
  function tone(color, level, gain, degrees = 0) {
    if (degrees) {
      const angle = degrees * Math.PI / 180;
      const c = Math.cos(angle), s = Math.sin(angle) / Math.sqrt(3);
      const [r, g, b] = color;
      // The shared grey term cancels on subtracting the rotated luma.
      color = [r * c + (b - g) * s, g * c + (r - b) * s, b * c + (g - r) * s];
    }
    const y = luma(color);
    const k = Math.min(gain, level / Math.max(.001, y - Math.min(...color)),
      (1 - level) / Math.max(.001, Math.max(...color) - y));
    return color.map(v => Math.max(0, Math.min(1, level + (v - y) * k)));
  }

  window.focusSceneColors = (id, palette) => {
    if (!palette) return null;
    const [start, mid, end, accent] = [palette.start, palette.mid, palette.end, palette.accent].map(rgb);
    const field = mix(mid, end, .32);
    const light = mix(start, accent, .52);
    const dye = mix(field, accent, .62);
    const pale = palette.light;
    const turn = dye[0] > dye[2] ? -1 : 1;
    // A blush sleeve reflects peach and pearl in glass or backlight. A
    // cool rotation here would turn a light pink cover into deep violet.
    const blush = pale && dye[0] > dye[2] && dye[2] > dye[1];
    // Keep warm specular highlights on the amber side of yellow.
    const glint = dye[1] > dye[2] ? -1 : -turn;
    const night = tone(field, pale ? .062 : .039, .42, turn * 18);
    const scene = (a, b, c, pocketTint = night) => ({ colors: [a, b, c], pocketTint });

    switch (id) {
      case 'neon':
        // Two travelling poles separated by a trough of unlit glass.
        return scene(tone(accent, pale ? .57 : .42, 2.45), night,
          tone(dye, pale ? .40 : .29, 1.47, turn * 108));
      case 'inferno':
        // One complete wave wraps from the trough through hot dye to a pale crest.
        return scene(tone(end, .085, 1.1, turn * 34), tone(dye, pale ? .59 : .46, 2.35),
          tone(mix(light, [1, .72, .36], .28), .825, 1.45));
      case 'mystic':
        // Smoke density exposes a pearl, a hollow and a second, cooler veil.
        return scene(tone(light, pale ? .77 : .63, 1.12), night, tone(field, .21, .88, turn * 33));
      case 'mono':
        // The same smoke shader reads as a silver print. Only the midtones stain.
        return scene(tone(start, .90, .055), tone(end, .045, .065),
          tone(dye, pale ? .47 : .38, .145), tone(end, .05, .06));
      case 'dream': {
        // Transparent washes on paper. Keep every possible mesh centre light.
        const paper = tone(start, .953, .38);
        return scene(tone(dye, .712, 1.25), tone(light, .828, 1.15, turn * 93), paper, paper);
      }
      case 'borealis':
        // The closest curtain carries the sleeve, the distant folds turn away.
        return scene(tone(accent, pale ? .74 : .61, 2.1), tone(end, .036, .8, blush ? 12 : turn * 46),
          tone(dye, blush ? .57 : .44, blush ? 1.03 : 1.54, blush ? 63 : turn * 65));
      case 'magma':
        // A black disc backlit by a saturated corona and a white-hot filament.
        return scene(tone(dye, pale ? .48 : .36, 2.6), tone(end, .024, .32),
          tone(light, .845, 1.25, glint * 18));
      case 'lagoon':
        // Through-water colour, blue-green depth and a fading surface glint.
        return scene(tone(dye, pale ? .55 : .415, 1.72), mix(tone(end, .132, 1.12), [.015, .13, .42], .64),
          tone(mix(light, [.59, .97, 1], .46), .917, .88));
      case 'andromeda':
        // Separate the body of the dust lane from its hot filaments and stars.
        return scene(tone(field, .237, 1.17, turn * 61), tone(end, .041, .58),
          tone(accent, pale ? .58 : .43, 1.55, glint * 18));
      case 'cathedral':
        // Stained light colours the shafts, then loses saturation at the source.
        return scene(tone(accent, pale ? .62 : .50, 1.95), tone(field, .078, .9, turn * 21),
          tone(start, .908, .64));
      case 'atlas':
        // Basin, relief and metallic contour have separate exposure budgets.
        return scene(tone(field, pale ? .27 : .21, .97), tone(end, .074, .68, turn * 16),
          tone(light, .635, 1.16, glint * 52));
      case 'reeded':
        // Split transmission across the flutes. Leave the narrow specular streak clear.
        return scene(tone(dye, .225, blush ? .68 : 1.15, blush ? 34 : turn * 84), night,
          tone(accent, blush ? .69 : pale ? .58 : .435, 1.78));
      case 'maelstrom':
        // Six facets add light over one another. Reserve the brightest colour for edges.
        return scene(tone(field, pale ? .26 : .19, 2), tone(end, .042, .75),
          tone(light, .68, 1.36, turn * 34));
      case 'newsprint': {
        // The second stop is stock, not ink. Only the spot plate should be vivid.
        const paper = tone(mix(start, [1, .93, .8], .38), .925, .34);
        return scene(tone(end, .106, .38), paper, tone(accent, pale ? .48 : .34, 2.25), paper);
      }
      case 'spectrum':
        // Three offset beams add together, with the sleeve on the optical axis.
        return scene(tone(dye, .32, 2.33, -62), tone(accent, pale ? .455 : .34, 2.28),
          tone(light, .47, 2.2, 64));
      case 'sahara':
        // Pigmented slopes, dense shaded foreground and sun-bleached distant ridges.
        return scene(tone(dye, pale ? .57 : .45, 1.6), tone(end, .095, 1.24, turn * 41),
          tone(mix(light, [1, .79, .44], .54), .827, 1.07));
      case 'twilight':
        // Large dark sky, a narrow band of colour and a soft reflected horizon.
        return scene(tone(dye, pale ? .36 : .27, 2.16), tone(end, .027, .7, turn * 29),
          tone(light, .68, 1.18, glint * 39));
      case 'amber':
        // Same caustics as lagoon, seen through amber resin instead of water.
        return scene(tone(mix(dye, [1, .54, .14], pale ? .42 : .25), pale ? .49 : .352, pale ? 1.12 : 1.72),
          tone(mix(end, [.55, .22, .026], .48), .078, 1.3),
          tone(mix(light, [1, .71, .19], .72), .762, 1.16));
      default:
        return null;
    }
  };
})();
