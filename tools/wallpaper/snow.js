"use strict";
// Paints the snow of ShapeMap.scene() into a canvas the way Snowfall/Render/Shaders.hlsl (WallPS) does, and the example picture.
const Snow = (() => {
  const sat = v => v < 0 ? 0 : v > 1 ? 1 : v, step = (a, b, v) => { v = sat((v - a) / (b - a)); return v * v * (3 - 2 * v); }, mix = (a, b, t) => a + (b - a) * t;
  const grain = Float32Array.from({ length: 65536 }, (_, i) => { let n = Math.imul(i & 255, 1597334673) ^ Math.imul(i >> 8, 3812015801); n = Math.imul(n ^ n >>> 15, 2246822519); n ^= n >>> 13; n = Math.imul(n, 3266489917); n ^= n >>> 16; return (n >>> 0) / 4294967296; });
  const hash = (x, y) => grain[(x & 255) | (y & 255) << 8];
  function noise(x, y) { const i = Math.floor(x), j = Math.floor(y); let f = x - i, g = y - j; f = f * f * (3 - 2 * f); g = g * g * (3 - 2 * g); return mix(mix(hash(i, j), hash(i + 1, j), f), mix(hash(i, j + 1), hash(i + 1, j + 1), f), g); }

  /** full: 0 bare to 1 fully grown. Snow hides behind shapes in front of its own. */
  function paint(canvas, map, scene, full) {
    if (canvas.width !== map.w || canvas.height !== map.h) { canvas.width = map.w; canvas.height = map.h; }
    const g = canvas.getContext("2d", { willReadFrequently: true }), { w, h, ids } = map; g.clearRect(0, 0, w, h);
    for (const l of scene) {
      const foot = (q, tall) => l.r === undefined ? q.bottom : Math.min(q.bottom, q.top + tall); // bare walls of a bowl are not lapped over yet
      const c = l.cols, H = c.map(q => q.most * sat(full * 1.5 - 0.5 * noise(q.x / 45, l.id))); let x0 = 1e9, x1 = 0, y0 = 1e9, y1 = 0;
      c.forEach((q, i) => { if (H[i] < 0.15) return; x0 = Math.min(x0, q.x - 3); x1 = Math.max(x1, q.x + 3); y0 = Math.min(y0, q.top - H[i] - 3); y1 = Math.max(y1, q.bottom + 8); });
      x0 = Math.max(0, Math.floor(x0)); y0 = Math.max(0, Math.floor(y0)); x1 = Math.min(w, Math.ceil(x1)); y1 = Math.min(h, Math.ceil(y1)); if (x1 <= x0 || y1 <= y0) continue;
      const W = x1 - x0, tile = g.getImageData(x0, y0, W, y1 - y0), px = tile.data, lean = c.map((_, i) => { const a = Math.max(0, i - 2), b = Math.min(c.length - 1, i + 2); return (c[a].top - H[a] - c[b].top + H[b]) / Math.max(1, c[b].x - c[a].x); }); let k = 0;
      for (let x = x0; x < x1; x++) {
        const at = x + 0.5; while (k + 2 < c.length && c[k + 1].x <= at) k++; const a = c[k], b = c[k + 1]; if (at < a.x || at > b.x || H[k] + H[k + 1] < 0.3) continue;
        const t = (at - a.x) / Math.max(1e-3, b.x - a.x), tall = mix(H[k], H[k + 1], t), high = Math.max(tall, 0.5), surface = mix(a.top, b.top, t) - tall, slope = mix(lean[k], lean[k + 1], t), flat = 1 / Math.sqrt(1 + slope * slope);
        const under = mix(foot(a, H[k]) + Math.min(a.sag, H[k] * 0.28) * (0.75 + 0.25 * Math.sin(a.x * 0.23 + l.id)), foot(b, H[k + 1]) + Math.min(b.sag, H[k + 1] * 0.28) * (0.75 + 0.25 * Math.sin(b.x * 0.23 + l.id)), t);
        for (let y = Math.max(y0, Math.floor(surface - 2)), last = Math.min(y1, Math.ceil(under + 2)); y < last; y++) {
          if (ids[y * w + x] > l.id) continue; let d = (y + 0.5 - surface) * flat; const left = (under - y - 0.5) * flat, grit = hash(x, y), lump = noise(x / 9, y / 9), edge = d + (lump - 0.5) * 1.3 + (grit - 0.5) * 0.5;
          let front = 0; for (let v = -1; v <= 1; v++) for (let u = -1; u <= 1; u++) if (ids[Math.min(h - 1, Math.max(0, y + v)) * w + Math.min(w - 1, Math.max(0, x + u))] > l.id) front += (2 - Math.abs(u)) * (2 - Math.abs(v)) / 16;
          const alpha = (1 - front * 1.1) * step(-0.9, 0.7, edge) * step(-0.9, 0.7, left + (lump - 0.5) * 1.2) * Math.min(1, high / 1.5); if (alpha <= 0) continue;
          d += 60 * step(2.5, 5, Math.abs(slope)); // snow against a wall or under an overhang is no open surface
          const sky = Math.exp(-Math.max(d, 0) / 10), white = sat(sat(0.70 + Math.min(1.2, Math.max(-1.2, slope)) * 0.30 * sky) + 0.35 * sky), low = sat(d / 30) * 0.5 + (1 - step(0, Math.min(8, high * 0.5), left)) * 0.6, dull = 0.97 + 0.04 * noise(x / 4, y / 4) + 0.012 * grit, rim = (1 - step(0.2, 1.6, edge)) * 0.55, mass = sat((high - 40) / 80) * sat((d - 14) / 40), layers = mass && mass * (0.65 * sat(d / 260) + 0.2 * step(0.1, 0.9, noise(x / 95, (y + 9 * Math.sin(x / 70)) / 17)));
          const o = ((y - y0) * W + x - x0) * 4, was = px[o + 3] / 255 * (1 - alpha), sum = alpha + was, shade = (v, deep, thin, dark) => mix(mix(mix(v, 1, white), deep, low) * mix(1, dark, layers) * dull, thin, rim) * 255, put = (q, v) => px[o + q] = (v * alpha + px[o + q] * was) / sum;
          put(0, shade(0.74, 0.64, 0.60, 0.80)); put(1, shade(0.84, 0.76, 0.72, 0.87)); put(2, shade(0.95, 0.91, 0.87, 0.95)); px[o + 3] = sum * 255;
        }
      }
      g.putImageData(tile, x0, y0);
    }
  }

  /** A village at dusk, to try the page without a picture of one's own. */
  function village(w, h) {
    const c = document.createElement("canvas"); c.width = w; c.height = h; const g = c.getContext("2d"), s = h / 1080, cx = w / 2; let seed = 7; const R = () => (seed = seed * 16807 % 2147483647) / 2147483647;
    const fade = (y0, y1, a, b) => { const f = g.createLinearGradient(0, y0, 0, y1); f.addColorStop(0, a); f.addColorStop(1, b); return f; };
    g.fillStyle = fade(0, h * 0.75, "#1d2a52", "#e08a72"); g.fillRect(0, 0, w, h);
    g.fillStyle = "#fff"; for (let i = 0; i < 130; i++) { g.globalAlpha = 0.25 + 0.5 * R(); const r = (0.7 + R()) * s; g.fillRect(R() * w, R() * h * 0.4, r * 1.6, r * 1.6); } g.globalAlpha = 1;
    g.fillStyle = "#ffe9c4"; g.beginPath(); g.arc(cx + 560 * s, 210 * s, 74 * s, 0, 7); g.fill();
    const hill = (y, tall, size, phase, color, dark) => { g.beginPath(); g.moveTo(0, h); for (let x = 0; x <= w; x += 4) { const q = (x - cx) / s / size + phase; g.lineTo(x, (y - tall * (Math.sin(q) * 0.7 + Math.sin(q * 2.3 + 1) * 0.3)) * s); } g.lineTo(w, h); g.closePath(); g.fillStyle = fade((y - tall) * s, (y + 260) * s, color, dark); g.fill(); };
    g.beginPath(); g.moveTo(0, h); const peaks = [[-1400, 620], [-960, 610], [-690, 400], [-420, 560], [-200, 470], [130, 640], [420, 430], [700, 590], [960, 480], [1400, 650]]; for (const [x, y] of peaks) g.lineTo(cx + x * s, y * s); g.lineTo(w, h); g.closePath(); g.fillStyle = fade(400 * s, 800 * s, "#6a5a86", "#a8708a"); g.fill();
    hill(700, 46, 330, 0.4, "#4d4a78", "#6b5580"); hill(800, 36, 260, 2.2, "#33396a", "#454474");
    const pine = (x, y, t) => { g.fillStyle = "#1c2850"; for (let i = 0; i < 3; i++) { const top = y - t * (1 - i * 0.24), low = y - t * (0.5 - i * 0.22), half = t * (0.17 + i * 0.07); g.beginPath(); g.moveTo(cx + x * s, top * s); g.lineTo(cx + (x - half) * s, low * s); g.lineTo(cx + (x + half) * s, low * s); g.fill(); } };
    for (const [x, y, t] of [[-900, 830, 190], [-800, 850, 240], [-130, 830, 200], [-40, 850, 150], [400, 830, 220], [500, 850, 170], [890, 840, 230]]) pine(x, y, t);
    const house = (x, y, wide, wall, roof, body, top) => {
      const L = x - wide / 2, T = y - wall, q = (a, b, W, H, f) => { g.fillStyle = f; g.fillRect(cx + a * s, b * s, W * s, H * s); };
      q(x + wide * 0.2, T - roof * 0.95, wide * 0.13, roof * 0.7, "#56304c"); q(x + wide * 0.2 - 5, T - roof * 0.95, wide * 0.13 + 10, 12, "#7a4258"); q(L, T, wide, wall, body);
      g.fillStyle = top; g.beginPath(); g.moveTo(cx + (L - 26) * s, T * s); g.lineTo(cx + (L + wide * 0.17) * s, (T - roof) * s); g.lineTo(cx + (L + wide * 0.83) * s, (T - roof) * s); g.lineTo(cx + (L + wide + 26) * s, T * s); g.fill(); q(L - 26, T, wide + 52, 9, "#3b2142");
      const n = Math.round(wide / 95); for (let i = 0; i < n; i++) { const a = L + wide * (i + 0.5) / n - 20, b = T + wall * 0.3; q(a, b, 40, 48, "#ffc766"); q(a + 18, b, 4, 48, body); q(a, b + 21, 40, 4, body); q(a - 6, b + 48, 52, 7, "#3b2142"); }
    };
    house(-560, 900, 330, 150, 120, "#8b4a5e", "#5b2f50"); house(170, 890, 400, 165, 135, "#a55a5c", "#64324f"); house(700, 900, 270, 135, 105, "#7b4664", "#4f2b4e");
    hill(925, 24, 300, 1.1, "#232c58", "#171d40");
    g.fillStyle = "#141935"; for (let x = -1500; x < 1500; x += 62) g.fillRect(cx + x * s, 958 * s, 13 * s, 90 * s); g.fillRect(0, 976 * s, w, 13 * s); g.fillRect(0, 1016 * s, w, 13 * s); hill(1062, 9, 200, 3, "#0f142c", "#0f142c"); return c;
  }

  return { paint, village };
})();
