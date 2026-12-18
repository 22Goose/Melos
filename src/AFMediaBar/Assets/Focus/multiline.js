(() => {
  'use strict';

  function makeRow(line, index, seek) {
    const row = document.createElement('button');
    row.type = 'button';
    row.className = 'verse';
    const original = document.createElement('span');
    original.dir = 'auto';
    original.className = 'verse-original';
    original.dataset.script = window.focusCatalog.classifyBilingualScript(line.text);
    row.append(original);
    const cues = [];
    if (line.partStarts) {
      line.parts.forEach((part, i) => {
        const span = document.createElement('span');
        span.textContent = part;
        original.append(span);
        cues.push({ span, start: line.partStarts[i] });
      });
    } else if (original.dataset.script === 'cjk' && line.text.length > 16 && /[，。！？、；]/u.test(line.text)) {
      // Prefer the singer's pause to cutting the last character off a clause.
      for (const part of line.text.split(/(?<=[，。！？、；])/u)) {
        if (!part) continue;
        const clause = document.createElement('span');
        clause.className = 'verse-clause';
        clause.textContent = part;
        original.append(clause);
      }
    } else {
      original.textContent = line.text;
    }
    if (line.translation) {
      const translation = document.createElement('span');
      translation.className = 'verse-translation';
      translation.dir = 'auto';
      translation.dataset.script = window.focusCatalog.classifyBilingualScript(line.translation);
      translation.textContent = line.translation;
      row.append(translation);
    }
    row.addEventListener('click', event => {
      event.stopPropagation();
      seek(line, index);
    });
    return { row, cues };
  }

  // Reuse the stage's keyword exclusions and artwork. Draw once per cue, with
  // a short compositor entrance so a still or paused background can stay asleep.
  function addSticker(row, line, stage, reduced) {
    const [motif] = window.focusEmojiCatalog.select(line.text);
    if (!motif) return;
    const canvas = document.createElement('canvas');
    canvas.className = 'verse-sticker';
    canvas.setAttribute('aria-hidden', 'true');
    canvas.width = canvas.height = 192;
    const sticker = { x: 96, y: 107, px: 108, side: 1, primary: true, compact: false };
    window.focusEmojiStickers.draw(canvas.getContext('2d'), { ...motif, sticker },
      { vis: 1, age: .5 }, { reduced: true }, stage);
    row.firstElementChild.append(canvas);
    if (!reduced) canvas.animate([
      { opacity: 0, transform: 'translateY(.15em) scale(.7) rotate(-8deg)' },
      { opacity: 1, transform: 'none' }
    ], { duration: 320, easing: 'cubic-bezier(.2,.8,.3,1)' });
  }

  // Measure the original lyric, not the button. A translation can enter or leave
  // the layout, and a half-finished step may already have scaled the line.
  function anchor(row) {
    const box = row.firstElementChild.getBoundingClientRect();
    const matrix = new DOMMatrix(getComputedStyle(row).transform);
    return { y: box.top + box.height / 2, matrix };
  }

  function glide(rows, before, duration) {
    const moves = [];
    for (const entry of rows.values()) {
      const { row } = entry;
      const from = before.get(row);
      if (!from) continue;
      const to = anchor(row);
      const box = row.getBoundingClientRect();
      const center = box.top + box.height / 2;
      const ratio = from.matrix.a / to.matrix.a;
      // Map the final row back to the original text baseline, including scale
      // about the button center. The CSS transform remains the resting pose.
      const { matrix } = to;
      matrix.f += from.y - to.y + (center - to.y) * (ratio - 1);
      moves.push([entry, matrix.scale(ratio).toString()]);
    }
    for (const [entry, transform] of moves) {
      entry.motion = entry.row.animate([{ offset: 0, transform }], {
        duration, easing: 'cubic-bezier(.24,.48,.22,1)',
      });
    }
  }

  window.createFocusVerses = (stack, seek) => {
    const rows = new Map();
    let source, previous, currentCues;
    let lit = 0;
    let hasTranslations = false;

    function clear() {
      stack.hidden = true;
      stack.replaceChildren();
      rows.clear();
      source = previous = currentCues = null;
      lit = 0;
    }

    function layout(lines, center, active, position, width, height, bilingual, canSeek, timed, stage, type, reduced, rate, restNext, context, semanticMode) {
      if (source !== lines) {
        clear();
        hasTranslations = lines.some(line => line.translation);
      }
      const radius = height >= 535 && lines.length > 3 ? 2 : 1;
      const { first, last } = window.focusMediaTimeline.verseRange(lines.length, center, radius);
      const delta = previous ? center - previous.center : 0;
      const stable = previous && previous.width === width && previous.height === height &&
        previous.bilingual === bilingual && previous.stage === stage && previous.family === type.family;
      const rest = restNext >= 0;
      const restChanged = previous && previous.restNext !== restNext;
      const step = stable && !reduced && (Math.abs(delta) === 1 || (restChanged && delta === 0));
      const duration = !step ? 0 : rest ? 360 :
        window.focusMediaTimeline.verseMotionMs(lines, center, position, rate, delta < 0);
      const before = new Map();
      if (duration >= 80) {
        for (const { row } of rows.values()) before.set(row, anchor(row));
      }
      if (delta || restChanged || !stable || reduced) {
        for (const entry of rows.values()) entry.motion?.cancel();
      }
      source = lines;
      const stickerChanged = previous?.active !== active || previous?.semanticMode !== semanticMode || previous?.stage !== stage;
      previous = { center, active, restNext, context, semanticMode, width, height, bilingual, canSeek, timed, stage, reduced, family: type.family };
      stack.hidden = false;
      if (delta || restChanged || !stable) stack.style.setProperty('--verse-fade', (step ? Math.round(duration * .65) : 145) + 'ms');
      const paired = bilingual && hasTranslations;
      stack.classList.toggle('is-bilingual', paired);
      stack.dataset.tone = type.tone;
      stack.style.setProperty('--verse-ink', stage.ink?.stops?.[0] || '#fffaf4');
      for (const [index, entry] of rows) {
        if (index >= first && index <= last) continue;
        entry.row.remove();
        rows.delete(index);
      }
      const slot = Math.max(42, Math.min(radius === 1 ? 215 : 190,
        (height - (height <= 490 ? 136 : 164)) / (2 * radius + 1)));
      const size = Math.max(17, Math.min(width * .057, slot * (paired ? .414 : .52), 66) * type.scale);
      if (!stable || delta) stack.style.setProperty('--verse-slot', slot + 'px');
      const short = height <= 490;
      const limit = short ? Math.min(slot * 1.78, size * (paired ? 4.45 : 3.7)) : slot * 1.17;
      const fitting = [];
      for (let i = last; i >= first; i--) {
        const added = !rows.has(i);
        if (added) {
          const entry = makeRow(lines[i], i, seek);
          stack.insertBefore(entry.row, rows.get(i + 1)?.row || null);
          rows.set(i, entry);
        }
        const { row } = rows.get(i);
        // The rest occupies the active slot. Keep the next verse in its real row
        // so glide() can bring that same element forward at the vocal boundary.
        const slotIndex = rest ? i - restNext + (i >= restNext ? 1 : 0) : i - center;
        const distance = Math.abs(slotIndex);
        row.inert = distance > radius || (!context && i !== restNext);
        row.disabled = !canSeek || !context;
        row.setAttribute('aria-current', String(i === active));
        row.dataset.depth = row.inert ? 'off' : String(distance);
        row.style.setProperty('--step', rest ? slotIndex - Math.sign(slotIndex) * .15 : slotIndex);
        row.style.removeProperty('--scale');
        const updateSticker = added || (stickerChanged && (i === active || row.querySelector('.verse-sticker')));
        if (updateSticker) {
          row.querySelector('.verse-sticker')?.remove();
          if (i === active && semanticMode === 'cute') addSticker(row, lines[i], stage, reduced);
        }
        if (!stable || updateSticker) {
          row.style.fontSize = Math.round(size * 2) / 2 + 'px';
          row.classList.remove('has-overflow');
          fitting.push({ row, low: 14, high: size });
        }
      }
      // Fit each line once per viewport. scrollHeight includes the out-of-flow
      // translation in compact mode so a line never rewraps as it takes focus.
      const oversized = fitting.filter(({ row }) => row.scrollHeight > limit);
      if (oversized.length) {
        for (let pass = 0; pass < 5; pass++) {
          for (const item of oversized) {
            item.mid = (item.low + item.high) / 2;
            item.row.style.fontSize = item.mid + 'px';
          }
          for (const item of oversized) {
            if (item.row.scrollHeight > limit) item.high = item.mid;
            else item.low = item.mid;
          }
        }
        for (const { row, low } of oversized) row.style.fontSize = Math.floor(low * 2) / 2 + 'px';
        const overflow = oversized.filter(({ row }) => row.scrollHeight > limit);
        for (const { row } of overflow) row.classList.add('has-overflow');
      }
      // Reserve half of each line at its final scale, plus a little clear space.
      const centerHeight = rows.get(center).row.offsetHeight;
      const sideHeight = Math.max(rows.get(center - 1)?.row.offsetHeight || 0, rows.get(center + 1)?.row.offsetHeight || 0);
      const spacing = Math.max(slot, centerHeight / 2 + sideHeight * .38 + 5);
      stack.style.setProperty('--verse-slot', spacing + 'px');
      if (before.size) glide(rows, before, duration);
      else if (stable && Math.abs(delta) > 1 && !reduced) {
        // A scrub goes straight to its destination. Never scroll through skipped lines.
        const target = rows.get(center);
        target.motion = target.row.animate([{ offset: 0, opacity: .66 }],
          { duration: 145, easing: 'ease-out' });
      }
      currentCues?.forEach(({ span }) => span.classList.remove('is-ahead'));
      currentCues = timed ? rows.get(active)?.cues : null;
      lit = currentCues?.length || 0;
    }

    function render(lines, phrase, position, width, height, bilingual, canSeek, timed, stage, type, reduced, rate, context = true, semanticMode = 'off') {
      const restNext = phrase?.rest?.nextIndex ?? -1;
      const active = phrase?.index ?? -1;
      // Hold the last row through a breath. Do not light the next one before its cue.
      const center = phrase?.index ?? Math.max(0, window.focusMediaTimeline.precedingLine(lines, position));
      if (source !== lines || previous.center !== center || previous.active !== active ||
          previous.restNext !== restNext || previous.context !== context || previous.semanticMode !== semanticMode ||
          previous.width !== width || previous.height !== height || previous.bilingual !== bilingual ||
          previous.canSeek !== canSeek || previous.timed !== timed || previous.stage !== stage ||
          previous.reduced !== reduced || previous.family !== type.family) {
        layout(lines, center, active, position, width, height, bilingual, canSeek, timed, stage, type, reduced, rate, restNext, context, semanticMode);
      }
      // In single-line mode the kinetic canvas takes over at the cue. Lift the preview
      // as the dots leave, using song time so a seek or pause lands on the same pose.
      if (!context && phrase?.rest?.hasNext && !reduced) {
        const remaining = phrase.rest.end - position;
        const t = Math.max(0, Math.min(1, (.48 - remaining) / .46));
        const lift = t * t * (3 - 2 * t);
        const row = rows.get(restNext).row;
        row.style.setProperty('--step', (.85 * (1 - lift)).toFixed(3));
        row.style.setProperty('--scale', (.755 + .245 * lift).toFixed(3));
      }
      if (!currentCues?.length) return;
      while (lit && currentCues[lit - 1].start > phrase.age) currentCues[--lit].span.classList.add('is-ahead');
      while (lit < currentCues.length && currentCues[lit].start <= phrase.age) currentCues[lit++].span.classList.remove('is-ahead');
    }

    return { render, clear, get visible() { return !stack.hidden; } };
  };
})();
