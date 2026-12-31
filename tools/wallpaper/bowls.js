"use strict";
// Places marked by hand that fill with snow up to a level. No page elements here, only the reckoning.
// A bowl is { id, area: [[x, y], ...], level: y, walls: [[[x, y], ...], ...] } in pixels of the finished picture; docs/shape-map.md describes it.
// mask() and parts() follow Snowfall/Core/Bowls.cs line by line.
const Bowls = (() => {
  const MOST = 64, NARROW = 8, STEP = 3, LAP = 2, FAR = 100000, WALL = 1.5, clamp = (v, a, b) => Math.min(b, Math.max(a, v));

  /** The pixels that may hold snow: inside the outline, not on a wall. */
  function mask({ area, walls = [] }, w, h) {
    const res = new Uint8Array(w * h); let top = Infinity, low = -Infinity; for (const [, y] of area) { top = Math.min(top, y); low = Math.max(low, y); }
    for (let y = Math.max(0, Math.ceil(top - 0.5)), last = Math.min(h - 1, Math.floor(low - 0.5)); y <= last; y++) {
      const at = y + 0.5, hits = []; for (let i = 0; i < area.length; i++) { const a = area[i], b = area[(i + 1) % area.length]; if (a[1] <= at !== b[1] <= at) hits.push([a[0] + (b[0] - a[0]) * (at - a[1]) / (b[1] - a[1]), b[1] > a[1] ? 1 : -1]); }
      hits.sort((a, b) => a[0] - b[0]); let turns = 0;
      for (let i = 0; i + 1 < hits.length; i++) { turns += hits[i][1]; if (turns) res.fill(1, y * w + clamp(Math.ceil(hits[i][0] - 0.5), 0, w), y * w + clamp(Math.ceil(hits[i + 1][0] - 0.5), 0, w)); }
    }
    for (const wall of walls) for (let i = 0; i + 1 < wall.length; i++) {
      const [ax, ay] = wall[i], [bx, by] = wall[i + 1], dx = bx - ax, dy = by - ay, len = dx * dx + dy * dy;
      for (let y = Math.max(0, Math.floor(Math.min(ay, by) - 2)), yy = Math.min(h - 1, Math.ceil(Math.max(ay, by) + 2)); y <= yy; y++)
        for (let x = Math.max(0, Math.floor(Math.min(ax, bx) - 2)), xx = Math.min(w - 1, Math.ceil(Math.max(ax, bx) + 2)); x <= xx; x++) {
          const t = len > 0 ? clamp(((x + 0.5 - ax) * dx + (y + 0.5 - ay) * dy) / len, 0, 1) : 0, ex = ax + dx * t - x - 0.5, ey = ay + dy * t - y - 0.5; if (ex * ex + ey * ey <= WALL * WALL) res[y * w + x] = 0;
        }
    }
    return res;
  }

  /** The heaps of snow in a bowl, back to front as Snow.paint() takes them: [{ id, l, r, cols: [{ x, top, bottom, most, sag }] }]. Walls divide a bowl into several.
      An empty list: this bowl holds no snow, see why(). */
  function parts(bowl, w, h, inside = mask(bowl, w, h)) {
    const level = bowl.level, all = [], res = []; let last = [];
    for (let x = 0; x < w; x++) {
      const next = [], runs = [], pairs = [];
      for (let y = 0; y < h; y++) { if (!inside[y * w + x]) continue; const t = y; while (y < h && inside[y * w + x]) y++; if (y > level) runs.push([t, y]); }
      // each heap goes on with the piece it shares the longest border with: a notch in the outline must not cut it off
      runs.forEach(([t, b], k) => { for (const l of last) { const [a, c] = l.runs.at(-1), share = Math.min(c, b) - Math.max(a, t, level); if (share > 0) pairs.push({ l, k, share }); } }); pairs.sort((p, q) => q.share - p.share);
      const heaps = runs.map(() => null); for (const { l, k } of pairs) if (!heaps[k] && !heaps.includes(l)) heaps[k] = l;
      runs.forEach((run, k) => { if (!heaps[k]) all.push(heaps[k] = { x, runs: [] }); heaps[k].runs.push(run); next.push(heaps[k]); });
      last = next;
    }
    for (const { x: l, runs } of all) {
      const n = runs.length, r = l + n; if (n < NARROW) continue; const cols = [], tall = Math.min(26, n * 0.07), seed = (l * 7 + Math.trunc(level)) % 100; let best = 0;
      const add = (i, x, lap = LAP) => {
        let [t, b] = runs[i], low = b; for (let k = Math.max(0, i - lap); k <= Math.min(n - 1, i + lap); k++) { t = Math.min(t, runs[k][0]); low = Math.max(low, runs[k][1]); } // laps a little over steep walls, so that no gap shows
        const at = l + i + 0.5, u = (2 * at - l - r) / n, hill = 1 - u * u;
        const surface = Math.max(t, level + tall * 0.5 - hill * (tall + (n > 60 ? 1.6 * Math.sin(at * 0.045 + seed) + Math.sin(at * 0.11 + seed * 2) : 0))), most = Math.max(0, b - surface); best = Math.max(best, most); cols.push({ x, top: b, bottom: low, most, sag: 2 });
      };
      add(0, l - 1.5, 0);
      for (let i = 0; i < n; i++) if ((l + i) % STEP === 1 || i === 0 || i === n - 1 || Math.abs(runs[i][1] - runs[i - 1][1]) > 2 || Math.abs(runs[i][1] - runs[i + 1][1]) > 2) add(i, l + i + 0.5);
      add(n - 1, r + 1.5, 0); if (best >= 4) res.push({ id: bowl.id, l, r, cols });
    }
    return res;
  }

  /** The level a new bowl starts with: half of the depth that is inside the picture. */
  function half(area, h) { let top = Infinity, low = -Infinity; for (const [, y] of area) { top = Math.min(top, y); low = Math.max(low, y); } return Math.round((clamp(top, 0, h) + clamp(low, 0, h)) / 2); }

  /** Why parts() gave nothing: "outside" of the picture, "small" (narrower than 8 pixels) or "level" (at the bottom or under it). null if there is snow. */
  function why(bowl, w, h, inside = mask(bowl, w, h)) { if (parts(bowl, w, h, inside).length) return null; if (!inside.includes(1)) return "outside"; return parts({ ...bowl, level: 0 }, w, h, inside).length ? "level" : "small"; }

  /** The bowls of a map header that the program accepts too; broken entries are left out. */
  function clean(list, shapes) {
    const number = v => typeof v === "number" && Math.abs(v) <= FAR, line = (p, least) => Array.isArray(p) && p.length >= least && p.every(q => Array.isArray(q) && q.length === 2 && q.every(number));
    return !Array.isArray(list) ? [] : list.filter(b => b && Number.isInteger(b.id) && b.id >= 0 && b.id <= shapes && number(b.level) && line(b.area, 3)).slice(0, MOST).map(b => ({ id: b.id, area: b.area, level: b.level, walls: Array.isArray(b.walls) ? b.walls.filter(q => line(q, 2)) : [] }));
  }

  return { mask, parts, half, why, clean, MOST };
})();
