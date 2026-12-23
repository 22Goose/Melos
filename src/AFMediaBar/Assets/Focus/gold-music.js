// Hold the last motion pose between host samples. The lyric clock is independent.
window.focusGoldMusic = (() => {
  'use strict';
  const clamp = n => Number.isFinite(n) ? Math.max(0, Math.min(1, n)) : 0;
  const smooth = n => { const v = clamp(n); return v * v * (3 - 2 * v); };
  const quiet = Object.freeze({ kick: 0, spark: 0, drive: 0 });
  let documentLines, repeats, track, sample, pose, requested, received, previous, waiting;

  // A repeated couplet, even with a different line in between, is a useful
  // hint for the first chorus too. One repeated word or a chant is not.
  function findRefrains(lines) {
    const keys = lines.map(line => line.text.normalize('NFKC').toLowerCase().replace(/[^\p{L}\p{N}]/gu, ''));
    const result = new Set();
    for (const step of [1, 2]) {
      const seen = new Map();
      for (let i = 0; i + step < keys.length; i++) {
        const a = keys[i], b = keys[i + step];
        if (!a || !b || a === b || a.length + b.length < 6 ||
            lines[i + step].start - lines[i].end > (step === 1 ? 3 : 9)) continue;
        const pair = a + '|' + b;
        const first = seen.get(pair);
        if (first === undefined) seen.set(pair, i);
        else if (first + step < i && lines[i].start - lines[first].start >= 12) {
          for (let j = 0; j <= step; j++) {
            result.add(first + j);
            result.add(i + j);
          }
        }
      }
    }
    return result;
  }

  function reset() {
    documentLines = repeats = track = sample = null;
    pose = quiet;
    previous = requested = received = -Infinity;
    waiting = false;
  }
  reset();

  function accept(message, now) {
    if (!waiting || message.trackId !== track) return;
    waiting = false;
    if (now - requested > 220) return;
    received = now;
    sample = message.pulse;
  }

  function frame(host, media, lines, index, now, low) {
    if (track !== media.trackId) {
      reset();
      track = media.trackId;
    }
    if (!media.isPlaying) return pose;
    if (now - previous > 500) {
      pose = quiet;
      sample = null;
      waiting = false;
    }
    const dt = Math.min(100, Math.max(0, now - previous));
    previous = now;
    // Pull at most one fresh frame per interval. No polling timer survives
    // pause, photo mode, occlusion, a different stage, or reduced motion.
    if (host && now - requested >= (waiting ? 250 : low ? 49 : 32)) {
      requested = now;
      waiting = true;
      host.postMessage({ type: 'focusPulse', trackId: track });
    }
    if (documentLines !== lines) {
      documentLines = lines;
      repeats = findRefrains(lines);
    }
    const live = now - received <= 180 ? sample : null;
    const energy = smooth((clamp(live?.energy) - .18) / .52);
    const hook = repeats.has(index) ? .88 : 0;
    const surge = energy * Math.max(hook, clamp(live?.lift));
    const follow = (v, target, rise, fall) => v + (target - v) * (1 - Math.exp(-dt / (v < target ? rise : fall)));
    pose = {
      kick: follow(pose.kick, clamp(live?.kick), 21, 68),
      spark: follow(pose.spark, clamp(live?.spark), 26, 85),
      drive: follow(pose.drive, surge, 455, energy ? 1010 : 280)
    };
    return pose;
  }

  return { accept, frame, reset };
})();
