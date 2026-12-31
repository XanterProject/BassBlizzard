"use strict";
// Finds upper edges in a picture by contours alone, and pulls hand-drawn lines onto the nearest contour.
// Coordinates outside of this file are pixels of the finished picture; inside, a copy at most 1280 pixels wide is used.
const Contours = (() => {
  const WIDE = 1280;

  function blur(src, w, h) { // 1 4 6 4 1 both ways
    const t = new Float32Array(src.length), r = new Float32Array(src.length);
    for (let y = 0; y < h; y++) for (let x = 0, o = y * w; x < w; x++) { const a = o + Math.max(0, x - 2), b = o + Math.max(0, x - 1), d = o + Math.min(w - 1, x + 1), e = o + Math.min(w - 1, x + 2); t[o + x] = (src[a] + src[e] + 4 * (src[b] + src[d]) + 6 * src[o + x]) / 16; }
    for (let y = 0; y < h; y++) { const a = Math.max(0, y - 2) * w, b = Math.max(0, y - 1) * w, c = y * w, d = Math.min(h - 1, y + 1) * w, e = Math.min(h - 1, y + 2) * w; for (let x = 0; x < w; x++) r[c + x] = (t[a + x] + t[e + x] + 4 * (t[b + x] + t[d + x]) + 6 * t[c + x]) / 16; }
    return r;
  }

  /** Everything the search needs to know about a picture. Takes a canvas in full size. */
  function analyse(canvas) {
    const k = Math.min(1, WIDE / canvas.width), w = Math.round(canvas.width * k), h = Math.round(canvas.height * k), small = document.createElement("canvas"); small.width = w; small.height = h;
    const g = small.getContext("2d", { willReadFrequently: true }); g.imageSmoothingQuality = "high"; g.drawImage(canvas, 0, 0, w, h); const px = g.getImageData(0, 0, w, h).data, n = w * h;
    // brightness and two colour differences; eyes notice colour edges less
    const raw = [0, 1, 2].map(() => new Float32Array(n));
    for (let i = 0, p = 0; i < n; i++, p += 4) { const r = Math.sqrt(px[p] / 255) * 255, gr = Math.sqrt(px[p + 1] / 255) * 255, b = Math.sqrt(px[p + 2] / 255) * 255; raw[0][i] = 0.3 * r + 0.59 * gr + 0.11 * b; raw[1][i] = (r - gr) * 0.6; raw[2][i] = (b - gr) * 0.4; }
    const ch = raw.map(c => blur(blur(c, w, h), w, h)), up = new Float32Array(n), all = new Float32Array(n);
    for (let y = 1; y < h - 1; y++) for (let x = 1; x < w - 1; x++) {
      const i = y * w + x; let v = 0, u = 0; for (const c of ch) { const a = c[i + w] - c[i - w], b = c[i + 1] - c[i - 1]; v += a * a; u += b * b; }
      up[i] = Math.sqrt(v); all[i] = Math.sqrt(v + u);
    }
    const hist = new Uint32Array(1024); for (let i = 0; i < n; i++) hist[Math.min(1023, all[i] * 4 | 0)]++; let sum = 0, q = 1023; while (q > 0 && (sum += hist[q]) < n * 0.03) q--; const strong = clamp(q / 4, 7, 34); // the strongest 3% set the scale
    const sat = new Float64Array((w + 1) * (h + 1)); let busy = 0; // how much of the surroundings is contour
    for (let y = 0; y < h; y++) { let row = 0; for (let x = 0; x < w; x++) { if (all[y * w + x] > Math.max(5, strong * 0.3)) { row++; busy++; } sat[(y + 1) * (w + 1) + x + 1] = sat[y * (w + 1) + x + 1] + row; } }
    return { w, h, k, ch, up, all, strong, sat, busy: busy / n };
  }
  const clamp = (v, a, b) => Math.min(b, Math.max(a, v));

  function density(a, x0, y0, x1, y1) {
    x0 = clamp(x0 | 0, 0, a.w); x1 = clamp(x1 | 0, 0, a.w); y0 = clamp(y0 | 0, 0, a.h); y1 = clamp(y1 | 0, 0, a.h); const s = a.sat, W = a.w + 1, area = (x1 - x0) * (y1 - y0);
    return area > 0 ? (s[y1 * W + x1] - s[y0 * W + x1] - s[y1 * W + x0] + s[y0 * W + x0]) / area : 0;
  }

  /** Joins points where the picture changes from top to bottom into chains, column by column. */
  function link(a, low) {
    const { w, h, up, all, ch } = a, done = []; let live = [];
    for (let x = 2; x < w - 2; x++) {
      const pts = [];
      for (let y = 3; y < h - 3; y++) {
        const i = y * w + x, v = up[i]; if (v < low || v < up[i - w] || v <= up[i + w] || v < all[i] * 0.55) continue;
        const d = 2 * v - up[i - w] - up[i + w]; pts.push({ y: y + 0.5 + (d > 0 ? clamp((up[i + w] - up[i - w]) / (2 * d), -0.5, 0.5) : 0), v, c: ch.map(q => q[i + w] - q[i - w]) });
      }
      const pairs = [];
      for (const l of live) for (const p of pts) { const gap = x - l.end, off = Math.abs(p.y - l.y.at(-1) - l.slope * gap); if (off < 1.6 + gap * 0.5 && p.c[0] * l.c[0] + p.c[1] * l.c[1] + p.c[2] * l.c[2] > 0.5 * p.v * l.v) pairs.push({ l, p, off }); }
      pairs.sort((m, n) => m.off - n.off);
      for (const { l, p } of pairs) {
        if (p.used || l.end === x) continue; p.used = true; const from = l.y.at(-1), gap = x - l.end; for (let k = 1; k <= gap; k++) l.y.push(from + (p.y - from) * k / gap);
        l.slope = clamp(l.slope * 0.8 + 0.2 * (p.y - from) / gap, -1.6, 1.6); l.end = x; l.sum += p.v; l.hits++; l.v = l.v * 0.8 + p.v * 0.2; for (let q = 0; q < 3; q++) l.c[q] = l.c[q] * 0.8 + p.c[q] * 0.2;
      }
      for (const p of pts) if (!p.used) live.push({ x, end: x, y: [p.y], slope: 0, sum: p.v, hits: 1, v: p.v, c: p.c });
      live = live.filter(l => { if (x - l.end < 5) return true; if (l.y.length > 14) done.push(l); return false; });
    }
    return done.concat(live.filter(l => l.y.length > 14));
  }

  /** Average colour a few pixels above (way -1) or below (way 1) a chain. */
  function side(a, l, way) { const s = [0, 0, 0]; let n = 0; for (let i = 0; i < l.y.length; i += 4, n++) { const y = clamp(Math.round(l.y[i] + way * 5), 0, a.h - 1), p = y * a.w + l.x + i; for (let q = 0; q < 3; q++) s[q] += a.ch[q][p]; } return s.map(v => v / n); }
  const far = (p, q) => Math.hypot(p[0] - q[0], p[1] - q[1], p[2] - q[2]);

  /** The colour most of the picture has, or null if there is no such one. */
  function ground(a) {
    const bins = new Map(); let n = 0, best = null; for (let y = 4; y < a.h; y += 8) for (let x = 4; x < a.w; x += 8, n++) { const p = y * a.w + x, c = a.ch.map(q => q[p]), key = c.map(v => Math.round(v / 16)).join(); let b = bins.get(key); if (!b) bins.set(key, b = { n: 0, c: [0, 0, 0] }); b.n++; c.forEach((v, q) => b.c[q] += v); if (!best || b.n > best.n) best = b; }
    return best.n > n * 0.3 ? best.c.map(v => v / best.n) : null;
  }

  /** Which side of a chain is a body: > 0 the lower one, so snow may lie on it; < 0 the upper one, so this is its underside. */
  function body(a, l, back) {
    const { w, h, ch } = a, at = (x, y) => { const p = y * w + x; return [ch[0][p], ch[1][p], ch[2][p]]; }; let vote = 0, n = 0;
    for (let i = 2; i < l.y.length; i += 6, n++) {
      const x = l.x + i, y = Math.round(l.y[i]); if (y < 6 || y > h - 7) continue; const up = at(x, y - 5), down = at(x, y + 5), c = far(up, down); if (c < 3) continue;
      const beyond = (from, way, own, other) => { for (let k = from; k > 6 && k < h - 7; k += way) if (far(at(x, k), own) > c * 0.5) return far(at(x, k + way * 5), other) < c * 0.35; return false; };
      if (beyond(y - 6, -1, up, down)) vote--; if (beyond(y + 6, 1, down, up)) vote++;
      if (back) { const u = far(up, back), d = far(down, back); if (d < c * 0.3 && u > c * 0.6) vote -= 0.6; else if (u < c * 0.3 && d > c * 0.6) vote += 0.6; }
    }
    return vote / n;
  }

  /** Upper edges worth snow. more: 1 (only the clearest) to 5 (everything that looks like an edge). Returns lines and what to tell the user. */
  function find(a, more = 3) {
    const need = Math.max([9, 6.5, 5, 3.5, 2.4][more - 1], [1.0, 0.7, 0.45, 0.32, 0.22][more - 1] * a.strong), least = [0.11, 0.075, 0.05, 0.038, 0.03][more - 1] * a.w, calm = [0.22, 0.3, 0.36, 0.43, 0.55][more - 1];
    const raw = link(a, Math.max(2.2, need * 0.4)); let long = raw.filter(l => l.y.length >= least), messy = 0; const back = ground(a);
    for (const l of long) {
      const n = l.y.length; let above = 0, around = 0, m = 0, rise = 0; for (let i = 0; i < n; i += 6, m++) { const x = l.x + i, y = l.y[i]; above += density(a, x - 12, y - 26, x + 12, y - 5); around += density(a, x - 16, y - 22, x + 16, y + 22); }
      for (let i = 6; i < n; i += 6) rise += Math.abs(l.y[i] - l.y[i - 6]); const step = Math.min(12, n - 1), rough = l.y.reduce((s, y, i) => i >= step && i < n - step ? s + Math.abs(l.y[i - step] + l.y[i + step] - 2 * y) : s, 0) / n;
      l.above = above / m; l.mess = around / m; l.power = l.sum / l.hits * l.hits / n; l.steep = rise / n; l.rough = rough;
      const mid = l.y.slice(n * 0.4 | 0, n * 0.6 | 0).reduce((s, y, _, q) => s + y / q.length, 0); l.bowl = (mid - (l.y[0] + l.y[n - 1]) / 2) / n; // > 0: hangs like the underside of a ball
      l.up = side(a, l, -1); l.down = side(a, l, 1);
    }
    const count = long.length, sum = q => q.reduce((s, l) => s + l.y.length, 0), before = sum(long);
    long = long.filter(l => { const noisy = l.above > calm || l.mess > calm + 0.12 || l.rough > 5; if (noisy) messy += l.y.length; return !noisy && l.power >= need && l.steep < 0.95 && l.bowl < 0.13; }).filter(l => body(a, l, back) > -0.4);
    for (const l of long) l.score = l.y.length * Math.min(1.5, l.power / a.strong + 0.3) * (1.2 - l.above - l.mess * 0.5) * (1 - 0.5 * l.steep);
    const drop = new Set();
    for (const b of long) for (const t of long) { // t on top, b under it
      if (t === b) continue; const x0 = Math.max(t.x, b.x), x1 = Math.min(t.x + t.y.length, b.x + b.y.length), over = x1 - x0; if (over < b.y.length * 0.6) continue;
      let gap = 0; for (let x = x0; x < x1; x++) gap += b.y[x - b.x] - t.y[x - t.x]; gap /= over; if (gap <= 0) continue;
      const same = Math.min(t.y.length, b.y.length) / Math.max(t.y.length, b.y.length); // the two sides of one body: its colour is between them, the same background outside
      if (gap < 13 || gap < a.h * 0.6 && same > 0.55 && far(t.down, b.up) < far(t.down, t.up) * 0.5 && far(t.up, b.down) < far(b.up, b.down) * 0.5) drop.add(b);
    }
    long = long.filter(l => !drop.has(l)).sort((p, q) => q.score - p.score).slice(0, 12 + more * 14);
    const lines = long.map(l => simple(soft(l.y, 2).map((y, i) => [(l.x + i + 0.5) / a.k, y / a.k]), 0.4));
    return { lines, busy: a.busy > 0.42 || a.busy > 0.25 && messy > before * 0.5, share: a.busy, messy: before ? messy / before : 0, count };
  }

  function soft(y, r) { return y.map((_, i) => { const m = Math.min(r, i, y.length - 1 - i); let s = 0; for (let k = -m; k <= m; k++) s += y[i + k]; return s / (2 * m + 1); }); }

  /** Leaves out points that lie within `slack` pixels of the line without them. */
  function simple(p, slack) {
    if (p.length < 3) return p; const keep = new Uint8Array(p.length), todo = [[0, p.length - 1]]; keep[0] = keep[p.length - 1] = 1;
    while (todo.length) {
      const [a, b] = todo.pop(), dx = p[b][0] - p[a][0], dy = p[b][1] - p[a][1], len = Math.hypot(dx, dy); let most = slack, at = -1;
      for (let i = a + 1; i < b; i++) { const ex = p[i][0] - p[a][0], ey = p[i][1] - p[a][1], d = len ? Math.abs(ex * dy - ey * dx) / len : Math.hypot(ex, ey); if (d > most) { most = d; at = i; } }
      if (at > 0) { keep[at] = 1; todo.push([a, at], [at, b]); }
    }
    return p.filter((_, i) => keep[i]);
  }

  /** Moves a one-way line onto the best contour within `reach` pixels; stays where it was if there is none.
      grip: how much a contour outweighs the hand, 1 is even. free(x): true where the line must stay as drawn. */
  function snap(a, line, reach, grip = 1, free = null) {
    const run = ShapeMap.runs(line.map(([x, y]) => [x * a.k, y * a.k]), a.w, a.h); if (run.length !== 1 || run[0].y.length < 6) return line;
    const r = run[0], n = r.y.length, R = Math.max(2, Math.round(reach * a.k)), S = 2 * R + 1, back = new Int8Array(n * S); let cost = new Float32Array(S);
    const own = new Float32Array(n); { const p = line[0][0] <= line.at(-1)[0] ? line : line.slice().reverse(); let k = 0; for (let i = 0; i < n; i++) { const x = (r.x + i + 0.5) / a.k; while (k + 2 < p.length && p[k + 1][0] < x) k++; const t = p[k + 1][0] > p[k][0] ? clamp((x - p[k][0]) / (p[k + 1][0] - p[k][0]), 0, 1) : 0; own[i] = (p[k][1] + (p[k + 1][1] - p[k][1]) * t) * a.k; } }
    const loose = Array.from({ length: n }, (_, i) => !!free && free((r.x + i + 0.5) / a.k)), held = loose.filter(v => !v).length; if (!held) return line;
    const pull = (i, o) => { if (loose[i]) return 0; const y = Math.round(own[i] - 0.5) + o; return y > 0 && y < a.h - 1 ? Math.min(1, a.up[y * a.w + r.x + i] / a.strong) : 0; };
    for (let i = 0; i < n; i++) {
      const now = new Float32Array(S);
      for (let s = 0; s < S; s++) {
        const o = s - R, shift = Math.round(own[i] - 0.5) - (i ? Math.round(own[i - 1] - 0.5) : 0); let best = 1e9, from = s;
        if (!i) best = 0; else for (let q = Math.max(0, s - 3); q <= Math.min(S - 1, s + 3); q++) { const bend = Math.abs(o + shift - (q - R)), move = Math.min(bend, Math.abs(s - q)), c = cost[q] + 0.5 * move; if (c < best) { best = c; from = q; } }
        now[s] = best - grip * pull(i, o) + (loose[i] ? 2 : 0.12) * (o / R) ** 2; back[i * S + s] = from;
      }
      cost = now;
    }
    let s = 0; for (let q = 1; q < S; q++) if (cost[q] < cost[s]) s = q; const y = new Array(n); let hold = 0;
    for (let i = n - 1; i >= 0; i--) { const m = Math.round(own[i] - 0.5) + s - R, p = m * a.w + r.x + i, d = m > 0 && m < a.h - 1 ? 2 * a.up[p] - a.up[p - a.w] - a.up[p + a.w] : 0; hold += pull(i, s - R); y[i] = loose[i] ? own[i] + s - R : m + 0.5 + (d > 0.5 ? clamp((a.up[p + a.w] - a.up[p - a.w]) / (2 * d), -0.5, 0.5) : 0); s = back[i * S + s]; }
    if (hold / held < 0.22 / grip) return line; return simple(soft(y, 2).map((v, i) => [(r.x + i + 0.5) / a.k, v / a.k]), 0.4);
  }

  /** How much a pixel looks like an edge, 0 to 1. Faint edges count too, but only along their crest. */
  function crest(a, x, y) { if (y < 1 || y > a.h - 2) return 0; const i = y * a.w + x, v = a.up[i], full = v > 0.5 * a.all[i] ? a.all[i] : v; return full / (full + 0.3 * a.strong) * (v >= a.up[i - a.w] && v >= a.up[i + a.w] ? 1 : 0.55); }

  /** The point moved up or down onto an edge if there is one within `reach` pixels. */
  function touch(a, [px, py], reach) {
    const x = clamp(Math.floor(px * a.k), 0, a.w - 1), y = Math.floor(py * a.k), r = Math.max(2, Math.round(reach * a.k)); let best = 0.45, at = -1;
    for (let o = -r; o <= r; o++) { const v = crest(a, x, y + o) - 0.3 * Math.abs(o) / r; if (v > best) { best = v; at = y + o; } } return at < 0 ? [px, py] : [px, (at + 0.5) / a.k];
  }

  /** The best way along the edges from one point to another. Unlike snap() it may go far around the straight line. */
  function route(a, from, to) {
    const back = from[0] > to[0], [p, q] = back ? [to, from] : [from, to], x0 = clamp(Math.floor(p[0] * a.k), 0, a.w - 1), x1 = clamp(Math.floor(q[0] * a.k), 0, a.w - 1), n = x1 - x0 + 1, rise = (q[1] - p[1]) * a.k; if (n < 6 || Math.abs(rise) > n * 2.5) return [from, to];
    const R = clamp(Math.round(Math.min(n * 0.5, 130000 / n)), 6, 160), S = 2 * R + 1, own = Array.from({ length: n }, (_, i) => Math.round(p[1] * a.k - 0.5 + rise * i / (n - 1))), prev = new Uint8Array(n * S); let cost = new Float32Array(S).fill(1e9); cost[R] = 0;
    for (let i = 1; i < n; i++) {
      const now = new Float32Array(S), lean = own[i] - own[i - 1]; // a steep step costs much more than a sloping one: that is how the way would jump to another edge
      for (let s = 0; s < S; s++) { let best = 1e9, by = s; for (let t = Math.max(0, s - 3); t <= Math.min(S - 1, s + 3); t++) { const m = Math.abs(s - t + lean), c = cost[t] + 0.05 * m + 0.7 * Math.max(0, m - 1); if (c < best) { best = c; by = t; } } now[s] = best + 1 - crest(a, x0 + i, own[i] + s - R) + 0.1 * ((s - R) / R) ** 2; prev[i * S + s] = by; }
      cost = now;
    }
    const y = new Array(n); for (let i = n - 1, s = R; i >= 0; i--) { y[i] = own[i] + s - R + 0.5; s = prev[i * S + s]; }
    const l = simple(soft(y, 2).map((v, i) => [(x0 + i + 0.5) / a.k, v / a.k]).filter(([x]) => x > p[0] && x < q[0]), 0.4), res = [p, ...l, q]; return back ? res.reverse() : res;
  }

  /** Pulls a stroke of any shape onto the edges beside it, as snap() does with one-way lines. Points are [x, y, free]; free ones stay. round: how far the tremble is evened out. */
  function hug(a, line, reach, grip, round) {
    const q = [], step = 2 / a.k; let left = 0; // points at even distances
    for (let i = 1; i < line.length; i++) { const [x0, y0] = line[i - 1], [x1, y1, free] = line[i], len = Math.hypot(x1 - x0, y1 - y0); let t = left; for (; t < len; t += step) q.push([x0 + (x1 - x0) * t / len, y0 + (y1 - y0) * t / len, free]); left = t - len; }
    q.push(line.at(-1)); const n = q.length; if (n < 6) return line.map(p => [p[0], p[1]]);
    const even = Math.round(round / step), xs = soft(q.map(p => p[0]), even).map(v => v * a.k), ys = soft(q.map(p => p[1]), even).map(v => v * a.k), pts = xs.map((x, i) => [x / a.k, ys[i] / a.k]); if (!reach) return simple(pts, 0.4);
    const R = Math.max(2, Math.round(reach * a.k)), S = 2 * R + 1, back = new Uint8Array(n * S), pull = new Float32Array(n * S), nx = [], ny = [];
    for (let i = 0; i < n; i++) {
      const b = Math.max(0, i - 4), e = Math.min(n - 1, i + 4), dx = xs[e] - xs[b], dy = ys[e] - ys[b], l = Math.hypot(dx, dy) || 1; nx.push(-dy / l); ny.push(dx / l); if (q[i][2]) continue;
      for (let s = 0; s < S; s++) { const x = Math.floor(xs[i] + nx[i] * (s - R)), y = Math.floor(ys[i] + ny[i] * (s - R)); if (x > 0 && y > 0 && x < a.w - 1 && y < a.h - 1) { const v = a.all[y * a.w + x]; pull[i * S + s] = v / (v + 0.3 * a.strong); } } // faint sides of an object count too
    }
    let cost = new Float32Array(S);
    for (let i = 0; i < n; i++) {
      const now = new Float32Array(S), far = q[i][2] ? 2 : 0.12;
      for (let s = 0; s < S; s++) { let best = i ? 1e9 : 0, from = s; if (i) for (let t = Math.max(0, s - 2); t <= Math.min(S - 1, s + 2); t++) { const c = cost[t] + 0.25 * Math.abs(s - t); if (c < best) { best = c; from = t; } } now[s] = best - grip * pull[i * S + s] + far * ((s - R) / R) ** 2; back[i * S + s] = from; }
      cost = now;
    }
    let s = 0; for (let t = 1; t < S; t++) if (cost[t] < cost[s]) s = t; const off = new Array(n); let hold = 0; for (let i = n - 1; i >= 0; i--) { off[i] = s - R; hold += pull[i * S + s]; s = back[i * S + s]; }
    if (hold / n < 0.22 / grip) return simple(pts, 0.4); const o = soft(off, 2); return simple(pts.map(([x, y], i) => [x + nx[i] * o[i] / a.k, y + ny[i] * o[i] / a.k]), 0.4);
  }

  /** The way along the edges between two points of an outline. Like route(), but in any direction, so upright sides count as well. */
  function skirt(a, from, to) {
    const turn = Math.abs(to[1] - from[1]) > Math.abs(to[0] - from[0]), u = turn ? 1 : 0, v = 1 - u, back = from[u] > to[u], [p, q] = back ? [to, from] : [from, to], long = turn ? a.h : a.w, wide = turn ? a.w : a.h;
    const x0 = clamp(Math.floor(p[u] * a.k), 0, long - 1), n = clamp(Math.floor(q[u] * a.k), 0, long - 1) - x0 + 1; if (n < 5) return [from, to];
    const R = clamp(Math.round(n * 0.4), 4, 80), S = 2 * R + 1, rise = (q[v] - p[v]) * a.k, own = Array.from({ length: n }, (_, i) => Math.round(p[v] * a.k - 0.5 + rise * i / (n - 1))), dv = turn ? 1 : a.w, prev = new Uint8Array(n * S);
    const edge = (x, y) => { if (y < 1 || y > wide - 2) return 0; const i = turn ? x * a.w + y : y * a.w + x, s = a.all[i], across = turn ? Math.sqrt(Math.max(0, s * s - a.up[i] ** 2)) : a.up[i], t = across > 0.5 * s ? s : across; return t / (t + 0.3 * a.strong) * (s >= a.all[i - dv] && s >= a.all[i + dv] ? 1 : 0.55); };
    let cost = new Float32Array(S).fill(1e9); cost[R] = 0;
    for (let i = 1; i < n; i++) {
      const now = new Float32Array(S), lean = own[i] - own[i - 1];
      for (let s = 0; s < S; s++) { let best = 1e9, by = s; for (let t = Math.max(0, s - 3); t <= Math.min(S - 1, s + 3); t++) { const m = Math.abs(s - t + lean), c = cost[t] + 0.1 * m + 0.6 * Math.max(0, m - 1); if (c < best) { best = c; by = t; } } now[s] = best + 1 - edge(x0 + i, own[i] + s - R) + 0.25 * ((s - R) / R) ** 2; prev[i * S + s] = by; }
      cost = now;
    }
    const y = new Array(n); for (let i = n - 1, s = R; i >= 0; i--) { y[i] = own[i] + s - R + 0.5; s = prev[i * S + s]; }
    const l = soft(y, 1).map((t, i) => [(x0 + i + 0.5) / a.k, t / a.k]).filter(([x]) => x > p[u] && x < q[u]).map(([x, t]) => turn ? [t, x] : [x, t]);
    // a long arc turns away from the axis near its ends; there the way is pulled onto the edge sideways
    let res = simple([p, ...l, q], 0.4); if (n > 24) { const near = 12 / a.k, t = hug(a, res, 7 / a.k, 1.2, 0).filter(z => Math.hypot(z[0] - p[0], z[1] - p[1]) > near / 3 && Math.hypot(z[0] - q[0], z[1] - q[1]) > near / 3); res = [p, ...t, q]; } return back ? res.reverse() : res;
  }

  /** The point moved onto an edge of any direction within `reach` pixels, if there is one. */
  function nudge(a, [px, py], reach) {
    const x = Math.floor(px * a.k), y = Math.floor(py * a.k), r = Math.max(2, Math.round(reach * a.k)); let best = 0.45, at = null;
    for (let v = -r; v <= r; v++) for (let u = -r; u <= r; u++) { const X = x + u, Y = y + v, d = Math.hypot(u, v); if (d > r || X < 1 || Y < 1 || X > a.w - 2 || Y > a.h - 2) continue; const s = a.all[Y * a.w + X], c = s / (s + 0.3 * a.strong) - 0.35 * d / r; if (c > best) { best = c; at = [(X + 0.5) / a.k, (Y + 0.5) / a.k]; } }
    return at ?? [px, py];
  }

  return { hug, skirt, nudge, analyse, find, snap, touch, route, simple, soft };
})();
