// Small ink studies. Paint only when the picker is visible and its palette changes.
// All shapes live in a 104 × 52 space, independent of the lyric animation clock.
(() => {
  'use strict';

  function draw(canvas, id, accent, paper, time = 0) {
    const c = canvas.getContext('2d');
    if (!c) return;
    if (canvas.width !== 260) {
      canvas.width = 260;
      canvas.height = 130;
    }
    c.save();
    c.clearRect(0, 0, canvas.width, canvas.height);
    c.scale(2.5, 2.5);
    const lift = Math.sin(Math.PI * time) ** 2;
    const ripple = x => lift * Math.sin(x * .083 - time * 7);
    c.lineCap = 'round';
    let seed = 7635;
    function random() {
      seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0;
      return seed / 4294967296;
    }
    const tau = Math.PI * 2;
    const wave = x => 26 - Math.sin((x - 48) * .071) * 8 + 6 * ripple(x);
    const taper = x => Math.sin(Math.PI * x / 104);
    function stroke(width, alpha) {
      c.lineWidth = width;
      c.globalAlpha = alpha;
      c.stroke();
    }
    function dot(x, y, r, alpha) {
      c.beginPath();
      c.arc(x, y, r, 0, tau);
      c.globalAlpha = alpha;
      c.fill();
    }
    function cloth(t, width, alpha) {
      c.beginPath();
      c.moveTo(4, 29 + t * 11);
      c.bezierCurveTo(29, 46 - t * 22 + 13 * ripple(25), 36, 11 + t * 16, 55, 24 + t * 7 + 7 * ripple(55));
      c.bezierCurveTo(78, 40 + t * 8, 77, 6 - t * 11 + 18 * ripple(82), 101, 19 + t * 6);
      stroke(width, alpha);
    }

    switch (id) {
      case 'stardust':
        for (let i = 0; i < 540; i++) {
          const x = 3 + 98 * random();
          const y = wave(x) + (random() + random() - 1) * (3 + 17 * random());
          dot(x + lift * (9 - 18 * random()), y + lift * (10 - 20 * random()), .22 + random() ** 4 * .94, .24 + random() * .74);
        }
        for (const [x, y, r] of [[28, 28, 4], [48, 27, 5.8], [71, 16, 7], [83, 25, 2.3]]) {
          c.beginPath();
          c.moveTo(x, y - r);
          for (const [dx, dy] of [[.8, 0], [0, 1], [-.8, 0], [0, -1]])
            c.quadraticCurveTo(x, y, x + r * dx, y + r * dy);
          c.globalAlpha = 1;
          c.fill();
        }
        break;
      case 'silk':
        for (let i = -24; i <= 24; i++) cloth(i / 24, .6, .12 + .65 * (i / 24) ** 4);
        cloth(.91, 1, .85);
        cloth(-.98, .65, .84);
        break;
      case 'mist': {
        const fog = c.createRadialGradient(0, 0, 0, 0, 0, 1);
        fog.addColorStop(0, '#000');
        fog.addColorStop(1, 'transparent');
        c.fillStyle = fog;
        for (let i = 0; i < 135; i++) {
          const x = 8 + random() * 88;
          c.save();
          c.translate(x, wave(x) + 12 * (random() - .5));
          c.scale(8 + 12 * random(), 5 + random() * 11);
          c.globalAlpha = .025 + .045 * random();
          c.fillRect(-1, -1, 2, 2);
          c.restore();
        }
        // A tapering smoke curl retains detail even on a pale scene.
        for (let i = 0; i <= 50; i++) {
          const t = i / 50;
          c.beginPath();
          c.moveTo(2, 31 + t * 7);
          c.bezierCurveTo(22, 27 - 15 * t, 30, 47 - t * 19, 48, 24 + 6 * ripple(50));
          c.bezierCurveTo(76 + 8 * lift, -6 + 25 * t, 49, 43 - 8 * t, 61, 24);
          c.bezierCurveTo(68, 9 + 19 * t, 80, 32 - 26 * t, 102, 13 + t * 18);
          stroke(.47, .045 + .24 * t ** 5);
        }
        break;
      }
      case 'prism':
        for (let i = 0; i < 13; i++) {
          const x = 10 + 6.7 * i, y = wave(x), h = taper(x) * (8 + 8 * random());
          const facet = c.createLinearGradient(x - 2, y - h, x + 6, y + h);
          facet.addColorStop(0, '#000d');
          facet.addColorStop(.48, '#0001');
          facet.addColorStop(.51, '#000b');
          facet.addColorStop(1, 'transparent');
          c.beginPath();
          c.moveTo(x - 6 + 4 * lift, y + h);
          c.lineTo(x + 4, y - h);
          c.lineTo(x + 11 - 2 * lift, y - h + 2);
          c.lineTo(x, y + h + 3);
          c.closePath();
          c.globalAlpha = 1;
          c.fillStyle = facet;
          c.fill();
          stroke(.55, .5);
        }
        break;
      case 'curtain':
        for (let x = 6; x <= 98; x += 1.35) {
          const y = 15 + Math.sin(.093 * x) * 5 + 5 * ripple(x);
          const fall = c.createLinearGradient(x, y, x, y + (16 + random() * 24 + ripple(x) * 11) * taper(x));
          fall.addColorStop(0, '#000');
          fall.addColorStop(1, 'transparent');
          c.strokeStyle = fall;
          c.beginPath();
          c.moveTo(x, y);
          c.lineTo(x, 51);
          stroke(.5 + random() * 1.1, .36 + random() * .64);
        }
        break;
      case 'corona':
        for (let i = 0; i < 11; i++) {
          c.beginPath();
          c.ellipse(52, 26, 14 + 2.54 * i, 8 + .95 * i, -.56 + .08 * i + lift * (.34 + .048 * i), -.38 * i, tau - .38 * i - i * .056);
          stroke(i === 1 ? 1.7 : .73, 1 - .064 * i);
        }
        break;
      case 'press':
        for (let y = 4; y < 50; y += 3.6) {
          for (let x = 4 + (y % 7.2 > 3.6 ? 1.8 : 0); x < 101; x += 3.6) {
            const r = (1.86 + .4 * ripple(x)) * Math.exp(-(((wave(x) - y) / 11) ** 2)) * taper(x) ** .5;
            if (r > .27) dot(x, y, r, .87);
          }
        }
        break;
      case 'fiber':
        for (let i = 0; i < 35; i++) {
          const t = i / 34;
          const x = random() * 23;
          const y = 40 - 19 * t + random() * 4;
          c.beginPath();
          c.moveTo(x, y - 4 * ripple(x));
          c.bezierCurveTo(23, 54 - 34 * t, 67, 27 - 14 * t + 9 * ripple(i), 84 + random() * 19, 7 + 22 * t);
          stroke(.33 + random() * .45, .13 + random() * .48);
        }
        for (let x = 0; x < 78; x += 3) {
          c.beginPath();
          c.moveTo(4 + x, 18 + 16 * taper(x) + 7 * ripple(x));
          c.lineTo(20 + x, 5 + 18 * taper(x) + 5 * ripple(x));
          stroke(.45, .45 * taper(x));
        }
        break;
    }

    // Colour the silhouettes with the same album accent as the player.
    c.globalAlpha = 1;
    c.globalCompositeOperation = 'source-in';
    const ink = c.createLinearGradient(0, 0, 104, 0);
    const main = paper ? '#102638' : '#f6fbff';
    ink.addColorStop(0, 'transparent');
    ink.addColorStop(.22, accent);
    ink.addColorStop(.58, main);
    ink.addColorStop(.78, accent);
    ink.addColorStop(1, 'transparent');
    c.fillStyle = ink;
    c.fillRect(0, 0, 104, 52);
    c.restore();
  }

  let lastAccent, lastPaper, current, frame;
  function stop() {
    if (!current) return;
    cancelAnimationFrame(frame);
    draw(current, current.parentElement.dataset.inkId, lastAccent, lastPaper);
    current = null;
  }

  function paint(host, paper) {
    const accent = getComputedStyle(host).color;
    if (accent === lastAccent && paper === lastPaper) return;
    stop();
    lastAccent = accent;
    lastPaper = paper;
    for (const canvas of host.querySelectorAll('canvas')) draw(canvas, canvas.parentElement.dataset.inkId, accent, paper);
  }

  // A single, interruptible gesture. No work while the pointer rests.
  function play(button) {
    stop();
    current = button.querySelector('canvas');
    if (!current || !lastAccent) return;
    const start = performance.now();
    function animate(now) {
      const time = Math.max(0, now - start) / 780;
      if (time >= 1) return stop();
      draw(current, button.dataset.inkId, lastAccent, lastPaper, time);
      frame = requestAnimationFrame(animate);
    }
    frame = requestAnimationFrame(animate);
  }

  window.focusBrushSwatches = { paint, play, stop };
})();
