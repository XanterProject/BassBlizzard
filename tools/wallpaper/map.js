"use strict";
// The shape map of a wallpaper: writing, reading, and what BassBlizzard makes of it.
// The format is described in docs/shape-map.md. trace() and lay() follow Snowfall/Core/WallScene.cs line by line,
// so the preview promises exactly the snow the program will lay. tools/wallpaper-check compares the two.
const ShapeMap = (() => {
  const SIGNATURE = [137, 80, 78, 71, 13, 10, 26, 10], BAND = 18; // BAND: how thick the strip under a drawn line is; the program looks 16 pixels down
  const TABLE = Uint32Array.from({ length: 256 }, (_, i) => { for (let k = 0; k < 8; k++) i = i & 1 ? i >>> 1 ^ 0xEDB88320 : i >>> 1; return i; });
  const u32 = (b, at) => (b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]) >>> 0;
  const put32 = (b, at, v) => { b[at] = v >>> 24; b[at + 1] = v >>> 16; b[at + 2] = v >>> 8; b[at + 3] = v; };
  const typeAt = (b, at) => String.fromCharCode(b[at], b[at + 1], b[at + 2], b[at + 3]);
  function crc(bytes, from, to) { let c = ~0; for (let i = from; i < to; i++) c = TABLE[(c ^ bytes[i]) & 255] ^ c >>> 8; return ~c >>> 0; }

  // ---------- PNG ----------
  const deflate = async bytes => new Uint8Array(await new Response(new Blob([bytes]).stream().pipeThrough(new CompressionStream("deflate"))).arrayBuffer());
  function chunkOf(type, data) { const c = new Uint8Array(data.length + 12); put32(c, 0, data.length); for (let i = 0; i < 4; i++) c[4 + i] = type.charCodeAt(i); c.set(data, 8); put32(c, data.length + 8, crc(c, 4, data.length + 8)); return c; }

  /** An opaque canvas as PNG. canvas.toBlob waits for idle moments of the browser and may take many seconds. */
  async function png(canvas) {
    const w = canvas.width, h = canvas.height, px = canvas.getContext("2d").getImageData(0, 0, w, h).data, row = w * 3, raw = new Uint8Array((row + 1) * h); let above = new Uint8Array(row), now = new Uint8Array(row); const tries = [1, 2, 4].map(type => ({ type, out: new Uint8Array(row) }));
    for (let y = 0, p = 0; y < h; y++) {
      for (let i = 0; i < row; p += 4) { now[i++] = px[p]; now[i++] = px[p + 1]; now[i++] = px[p + 2]; }
      let best = null, least = Infinity;
      for (const t of tries) { // the usual rule: the filter with the smallest differences packs best
        const o = t.out; let sum = 0;
        for (let i = 0; i < row; i++) {
          const a = i > 2 ? now[i - 3] : 0, b = above[i]; let guess = t.type === 1 ? a : b;
          if (t.type === 4) { const c = i > 2 ? above[i - 3] : 0, q = Math.abs(b - c), r = Math.abs(a - c), v = Math.abs(a + b - 2 * c); guess = q <= r && q <= v ? a : r <= v ? b : c; }
          const d = now[i] - guess & 255; o[i] = d; sum += d < 128 ? d : 256 - d;
        }
        if (sum < least) { least = sum; best = t; }
      }
      raw[y * (row + 1)] = best.type; raw.set(best.out, y * (row + 1) + 1); [above, now] = [now, above];
    }
    const head = new Uint8Array(13); put32(head, 0, w); put32(head, 4, h); head[8] = 8; head[9] = 2;
    return new Uint8Array(await new Blob([new Uint8Array(SIGNATURE), chunkOf("IHDR", head), chunkOf("IDAT", await deflate(raw)), chunkOf("IEND", new Uint8Array(0))]).arrayBuffer());
  }

  async function encode(ids, w, h, kinds, bowls = []) {
    if (ids.length !== w * h) throw new Error("the map has another size than the picture");
    if (kinds.length > 255) throw new Error("too many shapes");
    for (const v of ids) if (v > kinds.length) throw new Error("a pixel names an unknown shape");
    const head = new TextEncoder().encode(JSON.stringify({ width: w, height: h, shapes: kinds.map(kind => ({ kind })), generator: "BassBlizzard wallpaper page", ...(bowls.length ? { bowls } : {}) })); if (head.length > 1 << 20) throw new Error("the outlines have too many points");
    const packed = await deflate(ids);
    const res = new Uint8Array(5 + head.length + packed.length); res[0] = 1; put32(res, 1, head.length); res.set(head, 5); res.set(packed, 5 + head.length); return res;
  }

  function* chunks(png) {
    if (SIGNATURE.some((v, i) => png[i] !== v)) throw new Error("not a PNG");
    for (let at = 8; at + 12 <= png.length;) {
      const size = u32(png, at), end = at + 12 + size; if (end > png.length) throw new Error("the file is cut short");
      yield { type: typeAt(png, at + 4), at, data: at + 8, size, end }; at = end;
    }
  }

  /** Puts the map right after IHDR, so before the first IDAT. Older maps are dropped. Returns parts for a Blob. */
  function insert(file, payload) {
    const chunk = chunkOf("shMP", payload);
    const parts = [file.subarray(0, 8)];
    for (const c of chunks(file)) { if (c.type !== "shMP") parts.push(file.subarray(c.at, c.end)); if (c.type === "IHDR") parts.push(chunk); }
    return parts;
  }

  /** The map inside a PNG, or null if there is none or it is damaged. */
  async function read(png) {
    try {
      let w = 0, h = 0;
      for (const c of chunks(png)) {
        if (c.type === "IHDR") { w = u32(png, c.data); h = u32(png, c.data + 4); }
        if (c.type === "IDAT") return null;
        if (c.type !== "shMP") continue;
        const b = png.subarray(c.data, c.data + c.size); if (crc(png, c.at + 4, c.end - 4) !== u32(png, c.end - 4) || b[0] !== 1) return null;
        const n = u32(b, 1); if (n > 1 << 20 || n > b.length - 5) return null;
        const head = JSON.parse(new TextDecoder().decode(b.subarray(5, 5 + n))); if (head.width !== w || head.height !== h || w > 16384 || h > 16384 || !Array.isArray(head.shapes) || head.shapes.length > 255) return null;
        const ids = new Uint8Array(w * h), from = new Blob([b.subarray(5 + n)]).stream().pipeThrough(new DecompressionStream("deflate")).getReader(); let at = 0;
        for (let r; !(r = await from.read()).done; at += r.value.length) { if (at + r.value.length > ids.length) return null; ids.set(r.value, at); }
        if (at !== ids.length || ids.some(v => v > head.shapes.length)) return null;
        return { w, h, ids, kinds: head.shapes.map(s => s && typeof s.kind === "string" ? s.kind : ""), bowls: Bowls.clean(head.bowls, head.shapes.length) };
      }
    } catch { /* damaged: the same as none */ }
    return null;
  }

  // ---------- drawn lines -> map ----------
  /** Cuts a line [[x, y], ...] into runs that go one way, each with one y per pixel column. NaN where it leaves the picture. */
  function runs(line, w, h) {
    const res = []; let part = [], way = 0;
    const close = () => {
      if (part.length > 1) {
        const p = part[0][0] <= part.at(-1)[0] ? part : part.slice().reverse(), first = Math.max(0, Math.ceil(p[0][0] - 0.5)), last = Math.min(w - 1, Math.floor(p.at(-1)[0] - 0.5));
        if (last > first) {
          const y = new Float32Array(last - first + 1); let k = 0;
          for (let x = first; x <= last; x++) {
            while (k + 2 < p.length && p[k + 1][0] < x + 0.5) k++; const a = p[k], b = p[k + 1], t = b[0] > a[0] ? Math.min(1, Math.max(0, (x + 0.5 - a[0]) / (b[0] - a[0]))) : 1;
            const v = Math.round(a[1] + (b[1] - a[1]) * t); y[x - first] = v >= 1 && v < h ? v : NaN;
          }
          if (y.some(v => v === v)) res.push({ x: first, y });
        }
      }
      part = []; way = 0;
    };
    let far = null; // the point the line has turned back from, while it is not clear whether the hand only trembled
    for (const p of line) {
      if (!part.length) { part.push(p); far = p; continue; }
      const step = p[0] - far[0];
      if (!way) { if (step) { way = Math.sign(step); part.push(p); far = p; } continue; }
      if (step * way > 0) { part.push(p); far = p; } else if (-step * way > 5) { const from = far; close(); part = [from, p]; way = Math.sign(p[0] - from[0]); far = p; }
    }
    close(); return res;
  }

  const FRONT = "foreground", SLICE = 24, LIP = 8; // SLICE: narrower than the shortest ledge the program lays snow on (36)

  /** Calls run(y, x0, x1) for every stretch of pixels inside a closed outline [[x, y], ...]; x1 is not included. */
  function fill(p, w, h, run) {
    let top = Infinity, low = -Infinity; for (const [, y] of p) { top = Math.min(top, y); low = Math.max(low, y); }
    for (let y = Math.max(0, Math.ceil(top - 0.5)), last = Math.min(h - 1, Math.floor(low - 0.5)); y <= last; y++) {
      const at = y + 0.5, hits = []; for (let i = 0; i < p.length; i++) { const a = p[i], b = p[(i + 1) % p.length]; if (a[1] <= at !== b[1] <= at) hits.push([a[0] + (b[0] - a[0]) * (at - a[1]) / (b[1] - a[1]), b[1] > a[1] ? 1 : -1]); }
      hits.sort((a, b) => a[0] - b[0]); let turns = 0; for (let i = 0; i + 1 < hits.length; i++) { turns += hits[i][1]; if (turns) { const x0 = Math.max(0, Math.ceil(hits[i][0] - 0.5)), x1 = Math.min(w, Math.ceil(hits[i + 1][0] - 0.5)); if (x1 > x0) run(y, x0, x1); } }
    }
  }
  function inside(p, x, y) { let turns = 0; for (let i = 0; i < p.length; i++) { const a = p[i], b = p[(i + 1) % p.length]; if (a[1] <= y !== b[1] <= y && a[0] + (b[0] - a[0]) * (y - a[1]) / (b[1] - a[1]) > x) turns += b[1] > a[1] ? 1 : -1; } return turns !== 0; }
  /** Does the outline pass within r of the point? */
  function beside(p, x, y, r) { return p.some((a, i) => { const b = p[(i + 1) % p.length], dx = b[0] - a[0], dy = b[1] - a[1], l = dx * dx + dy * dy, t = l ? clamp(((x - a[0]) * dx + (y - a[1]) * dy) / l, 0, 1) : 0; return Math.hypot(a[0] + dx * t - x, a[1] + dy * t - y) <= r; }); }

  /** Which object of the foreground a line lies on: the front-most one that has nearly all of it inside or along its outline. -1: none, the line passes behind them. */
  function owner(line, objects, h) {
    if (!objects.length) return -1; const near = Math.max(6, h / 150), dots = []; for (let i = 0; i < line.length; i++) { const a = line[i], b = line[i + 1]; dots.push(a); if (b) { const n = Math.floor(Math.hypot(b[0] - a[0], b[1] - a[1]) / 6); for (let k = 1; k < n; k++) dots.push([a[0] + (b[0] - a[0]) * k / n, a[1] + (b[1] - a[1]) * k / n]); } }
    for (let k = objects.length - 1; k >= 0; k--) { let out = 0; const most = dots.length * 0.15; for (const [x, y] of dots) if (!inside(objects[k], x, y) && !beside(objects[k], x, y, near) && ++out > most) break; if (out <= most) return k; }
    return -1;
  }

  /** Every line becomes a strip whose top is the line. Lower lines lie in front; a strip never covers the line of another one.
      objects: closed outlines of the foreground, the front-most last. Lines pass behind them, only those that lie on an object are in front of it.
      An object gathers no snow by itself: it is cut into upright slices with two ids in turn, too narrow for a ledge. owners tells for each line whose it is.
      tiers: the last id that lies behind all objects, then the last one of each object with its lines; snow of a bowl takes the one of its place. */
  function fromLines(lines, w, h, objects = []) {
    const ids = new Uint8Array(w * h), owners = lines.map(l => owner(l, objects, h)), groups = [-1, ...objects.keys()].map(k => {
      const all = lines.flatMap((l, i) => owners[i] === k ? runs(l, w, h) : []); for (const r of all) { let s = 0, n = 0; for (const v of r.y) if (v === v) { s += v; n++; } r.mean = s / n; } return all.sort((a, b) => a.mean - b.mean);
    });
    const front = groups.slice(1).reduce((s, g) => s + g.length, 0), own = objects.length * 2 + front <= 254, kinds = []; // own: every object has ids of its own; if they run out, all share two
    const lay = (all, room) => {
      const extra = Math.max(0, all.length - room), base = kinds.length; if (!all.length) return []; for (let i = extra; i < all.length; i++) kinds.push("line"); if (extra) kinds[base] = "mixed";
      all.forEach((r, i) => r.id = base + Math.max(1, i + 1 - extra)); const by = Array.from({ length: w }, () => []), tops = []; for (const r of all) r.y.forEach((y, i) => { if (y === y) by[r.x + i].push({ y, id: r.id }); });
      by.forEach((c, x) => {
        c.sort((a, b) => a.y - b.y); const keep = [];
        for (const e of c) { const last = keep.at(-1); if (!last || e.y - last.y >= 3) keep.push(e); else if (e.id > last.id) keep[keep.length - 1] = e; }
        keep.forEach((e, i) => { const n = keep[i + 1], end = Math.min(h, e.y + BAND, n ? n.y - (n.id > e.id ? 0 : 1) : h); for (let y = e.y; y < end; y++) ids[y * w + x] = e.id; tops.push({ x, y: e.y, end, id: e.id }); });
      });
      return tops;
    };
    const cover = p => { const a = kinds.push(FRONT), b = kinds.push(FRONT); fill(p, w, h, (y, x0, x1) => { for (let x = x0; x < x1; x++) ids[y * w + x] = (x / SLICE | 0) & 1 ? b : a; }); };
    const back = lay(groups[0], own ? 255 - objects.length * 2 - front : 253 - Math.min(front, 200)), behind = kinds.length, tiers = [behind];
    if (own) objects.forEach((p, k) => { cover(p); lay(groups[k + 1], 255); tiers.push(kinds.length); });
    else { const a = kinds.push(FRONT), b = kinds.push(FRONT); for (const p of objects) fill(p, w, h, (y, x0, x1) => { for (let x = x0; x < x1; x++) ids[y * w + x] = (x / SLICE | 0) & 1 ? b : a; }); lay(groups.slice(1).flat().sort((p, q) => p.mean - q.mean), 255 - kinds.length); objects.forEach(() => tiers.push(kinds.length)); }
    if (objects.length) join(ids, w, h, back, behind);
    return { w, h, ids, kinds, owners, tiers };
  }

  /** Lets the snow of lines behind the foreground reach right up to it, for the rules of lay() and end(). */
  function join(ids, w, h, back, behind) {
    const seen = (x, y, id) => x >= 0 && x < w && y >= 0 && y < h && ids[y * w + x] === id, front = (x, y) => x >= 0 && x < w && y >= 0 && y < h && ids[y * w + x] > behind;
    // where the object begins just under the line, the strip stays thick enough to carry snow
    for (const t of back) if (seen(t.x, t.y, t.id)) for (let y = t.y + 1, last = Math.min(t.end, t.y + LIP); y < last; y++) if (front(t.x, y)) ids[y * w + t.x] = t.id;
    // a steep side of an object is a wall to lean on, even if it is not quite upright
    for (const t of back) for (const way of [-1, 1]) {
      if (!seen(t.x, t.y, t.id) || !front(t.x + way, t.y)) continue; let tall = 0; for (let k = 1; k <= 14; k++) if (front(t.x + way * 5, t.y - k)) tall++;
      if (tall >= 11) for (let k = 1; k <= 14; k++) { const x = t.x + way * 2, y = t.y - k; if (x >= 0 && x < w && y >= 0 && ids[y * w + x] < t.id) ids[y * w + x] = t.id; }
    }
  }

  /** The outlines of the objects in a map made by fromLines(), the front-most last. */
  function objects({ ids, w, h, kinds }) {
    const res = [];
    for (let k = 0; k + 1 < kinds.length; k++) {
      if (kinds[k] !== FRONT || kinds[k + 1] !== FRONT) continue; const a = k + 1, mask = new Uint8Array(w * h); let next = ++k + 1; while (next < kinds.length && kinds[next] !== FRONT) next++;
      for (let i = 0; i < ids.length; i++) if (ids[i] === a || ids[i] === a + 1) mask[i] = 1;
      for (let x = 0; x < w; x++) for (let y = h - 2; y >= 0; y--) { const i = y * w + x; if (!mask[i] && mask[i + w] && ids[i] > a + 1 && ids[i] <= next) mask[i] = 1; } // a line on the object hides a strip of it
      res.push(...edges(mask, w, h));
    }
    return res;
  }

  /** Outer borders of the areas of a mask, along the pixels. */
  function edges(mask, w, h) {
    const at = (x, y) => x >= 0 && y >= 0 && x < w && y < h && mask[y * w + x], done = new Uint8Array(w * h), res = [], DX = [1, 0, -1, 0], DY = [0, 1, 0, -1];
    for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) {
      if (!mask[y * w + x] || at(x, y - 1) || done[y * w + x]) continue; const p = []; let px = x, py = y, d = 0, area = 0; // corners, clockwise, the area on the right hand
      do {
        if (d === 0) done[py * w + px] = 1; p.push([px, py]); const nx = px + DX[d], ny = py + DY[d]; area += px * ny - nx * py; px = nx; py = ny;
        const right = at(px + (d === 0 || d === 3 ? 0 : -1), py + (d === 0 || d === 1 ? 0 : -1)), left = at(px + (d === 0 || d === 1 ? 0 : -1), py + (d === 1 || d === 2 ? 0 : -1)); // the two pixels ahead
        if (!right) d = (d + 1) % 4; else if (left) d = (d + 3) % 4;
      } while (px !== x || py !== y || d !== 0);
      if (area > 200) res.push(p);
    }
    return res;
  }

  // ---------- map -> snow, as in WallScene.cs ----------
  const STEP = 3, TALLEST = 30, REACH = 4, SHORTEST = 36, OVERHEAD = 60, GAP = 8, EDGE = 6, HOLLOW = 40, LEAK = -2, f32 = Math.fround, clamp = (v, a, b) => Math.min(b, Math.max(a, v));

  function trace({ ids, w, h, kinds }, any = false) {
    const edges = Array.from({ length: w }, () => []); for (let y = 1, i = w; y < h; y++) for (let x = 0; x < w; x++, i++) if (ids[i - w] < ids[i]) edges[x].push(y);
    const all = []; let last = [];
    for (let x = 0; x < w; x++) {
      let from = 0; const next = [];
      for (const y of edges[x]) {
        while (from < last.length && last[from].y.at(-1) < y - REACH) from++;
        let best = -1; const id = ids[y * w + x], off = k => Math.abs(last[k].y.at(-1) - y);
        for (let k = from; k < last.length && last[k].y.at(-1) <= y + REACH; k++) if (last[k].id === id && last[k].x + last[k].y.length === x && (best < 0 || off(k) < off(best))) best = k;
        let l; if (best >= 0) { l = last[best]; from = Math.max(from, best + 1); } else all.push(l = { id, x, y: [] }); next.push(l);
      }
      next.forEach((l, k) => l.y.push(edges[x][k])); last = next;
    }
    return weld({ ids, w, kinds }, all, any);
  }

  /** A line that passes behind an object of the foreground is one ledge: its hidden part runs straight from piece to piece.
      any: pieces with different ids belong together too, for pictures saved again after their lines had come apart. */
  function weld({ ids, w, kinds }, all, any) {
    if (!kinds.includes(FRONT)) return all; const res = [], open = [], front = v => v > 0 && kinds[v - 1] === FRONT; // all is in order of x
    for (const l of all) {
      if (front(l.id) || l.y.length < 4) { res.push(l); continue; } let best = null, least = Infinity;
      for (const a of open) {
        const end = a.x + a.y.length, gap = l.x - end; if (!any && a.id !== l.id || gap < 1) continue; const y0 = a.y.at(-1), y1 = l.y[0], off = Math.abs(y1 - y0); if (off > 6 + gap * 0.5 || off + gap >= least) continue;
        let hidden = true; for (let k = 0; hidden && k < gap; k++) { const v = ids[(y0 + Math.trunc((y1 - y0) * (k + 1) / (gap + 1))) * w + end + k]; hidden = front(v) && v > l.id && v > a.id; } if (hidden) { best = a; least = off + gap; }
      }
      if (!best) { res.push(l); open.push(l); continue; }
      const from = best.y.at(-1), to = l.y[0], n = l.x - best.x - best.y.length; for (let k = 0; k < n; k++) best.y.push(from + Math.trunc((to - from) * (k + 1) / (n + 1))); for (const y of l.y) best.y.push(y);
    }
    return res;
  }

  function smooth(v, r) {
    const n = v.length, res = new Float32Array(n); let sum = 0; for (let k = -r; k <= r; k++) sum += v[clamp(k, 0, n - 1)];
    for (let i = 0; i < n; i++) { res[i] = sum / (2 * r + 1); sum += v[Math.min(n - 1, i + r + 1)] - v[Math.max(0, i - r)]; } return res;
  }
  const round = (away, over) => { if (away >= over) return 1; const t = 1 - away / over; return Math.sqrt(1 - t * t); };

  function end({ ids, w }, l, i, way) {
    const x = l.x + i + way, y = l.y[i]; if (x < 0 || x >= w) return 0; let wall = 0; const ahead = clamp(x + way, 0, w - 1);
    for (let k = 1; k <= 14 && y - k >= 0; k++) if (ids[(y - k) * w + ahead] >= l.id) wall++;
    return wall >= 11 ? 0 : Math.min(ids[y * w + x] > l.id ? 18 : 40, l.y.length / 2);
  }

  /** The first pixel of the shape below a place; -1 if a shape in front hides it, LEAK if there is none down to the bottom. */
  function floor({ ids, w, h }, x, y, bottom, id) { let hidden = false; for (; y <= Math.min(bottom + 2, h - 1); y++) { const v = ids[y * w + x]; if (v === id) return y; hidden = v > id; } return hidden ? -1 : LEAK; }
  /** Free height over a pixel up to the next part of the same shape. */
  function free({ ids, w }, x, y, id) { let k = 1; while (y - k >= 0 && ids[(y - k) * w + x] !== id) k++; return y - k < 0 ? 9999 : k - 1; }
  /** The finished snow of a hollow: level at the walls, a low uneven mound between them. */
  function surface(p, x) { const u = (2 * x - p.l - p.r) / (p.r - p.l), hill = Math.max(0, 1 - u * u); return p.level - hill * (Math.min(26, (p.r - p.l) * 0.07) + 1.6 * Math.sin(x * 0.045 + p.id) + Math.sin(x * 0.11 + p.id * 2)); }

  /** Hollows over a ledge that its own shape closes on the left, on the right and below. Snow fills about half of their depth. */
  function hollows(map, l, marked, count) {
    const { ids, w, h } = map, n = l.y.length, found = [], lows = [];
    for (let i = 0; i < n; i++) { let low = true; for (let k = Math.max(0, i - 10); low && k <= Math.min(n - 1, i + 10); k++) low = l.y[k] < l.y[i] || l.y[k] === l.y[i] && k >= i; if (low) lows.push(i); }
    for (const i of lows.sort((a, b) => l.y[b] - l.y[a])) {
      const at = l.x + i, bottom = l.y[i], rows = []; let a = at, b = at; if (found.some(p => at > p.l && at < p.r) || marked && marked[(bottom - 1) * w + at] > l.id) continue;
      for (let y = bottom - 1; y >= 0; y--) { // upwards, from wall to wall, as long as there are both
        const o = y * w;
        if (ids[o + a] === l.id) while (a < b && ids[o + a] === l.id) a++; else while (a > 0 && ids[o + a - 1] !== l.id) a--;
        if (ids[o + b] === l.id) while (b > a && ids[o + b] === l.id) b--; else while (b < w - 1 && ids[o + b + 1] !== l.id) b++;
        if (a === 0 || b === w - 1 || a >= b && ids[o + a] === l.id) break; rows.push([a - 1, b + 1]);
      }
      if (rows.length < HOLLOW) continue;
      for (const part of [0.46, 0.32, 0.2]) { // f32: the program reckons this with short numbers
        const up = Math.trunc(Math.min(f32(rows.length * f32(part)), f32(h * f32(0.4)))), [L, R] = rows[up - 1], level = bottom - up; if (R - L < SHORTEST || R - L > f32(w * f32(0.6)) || rows.length < f32((R - L) * f32(0.12))) continue;
        let tight = true; for (let x = L + 1; tight && x < R; x++) tight = floor(map, x, level, bottom, l.id) !== LEAK; if (!tight) continue;
        found.push({ id: count.n++, l: L, r: R, level, bottom, cup: L < l.x && R >= l.x + n }); break;
      }
    }
    return found;
  }

  /** A ledge that goes on behind a shape in front: the piece in sight may be short. Objects of the foreground gather no snow by themselves. */
  function cutOff({ ids, w, kinds }, l) { const a = l.x - 1, b = l.x + l.y.length; return kinds[l.id - 1] !== FRONT && (a >= 0 && ids[l.y[0] * w + a] > l.id || b < w && ids[l.y.at(-1) * w + b] > l.id); }

  /** The ledge goes on behind an object of the foreground at this end. Its outline is drawn by hand and may be lower than the snow. */
  function goesBehind({ ids, w, kinds }, l, i, way) { const x = l.x + i + way, v = x >= 0 && x < w ? ids[l.y[i] * w + x] : 0; return v > l.id && kinds[v - 1] === FRONT; }

  /** One ledge with its snow: columns {x, top, bottom, most, sag}, or null if it stays bare. marked: bowls marked by hand, count: numbers the hollows. */
  function lay(map, l, marked, count) {
    const { ids, w, h } = map, n = l.y.length, body = [], room = [];
    for (let i = 0; i < n; i++) {
      const x = l.x + i, y = l.y[i]; let k = 1; while (k < 16 && y + k < h && ids[(y + k) * w + x] === l.id) k++; body.push(y + k >= h || ids[y * w + x] !== l.id ? 16 : k); // hidden parts are as thick as any
      k = 1; while (k < OVERHEAD && y - k >= 0 && ids[(y - k) * w + x] !== l.id) k++; room.push(k === OVERHEAD || y - k < 0 ? TALLEST : (k - 1) * 0.55);
    }
    if (marked) for (let i = 0; i < n; i++) if (marked[(l.y[i] - 1) * w + l.x + i] > l.id) room[i] = 0;
    const thick = body.slice().sort((a, b) => a - b)[n >> 1]; const cut = n < SHORTEST + (thick < 14 ? 28 : 0); if (cut && (thick < 10 || !cutOff(map, l))) return null;
    const line = smooth(l.y, 8), seed = l.x * 31 + l.y[0] * 17 + l.id >>> 0, behindL = goesBehind(map, l, 0, -1), behindR = goesBehind(map, l, n - 1, 1), left = behindL ? 0 : end(map, l, 0, -1), right = behindR ? 0 : end(map, l, n - 1, 1), size = behindL || behindR ? Math.max(n, 160) : cut ? Math.max(n, 100) : n; let deep = [];
    for (let i = 0; i < n; i++) {
      const a = Math.max(0, i - 5), b = Math.min(n - 1, i + 5), slope = Math.abs(line[b] - line[a]) / Math.max(1, b - a), x = l.x + i;
      const bumps = 0.80 + 0.12 * Math.sin(x * 0.021 + seed) + 0.08 * Math.sin(x * 0.053 + seed * 2.3);
      deep.push(Math.min(Math.min(TALLEST, 5 + size * 0.12) * bumps * clamp(1.25 - slope * 0.95, 0, 1) * Math.min(round(i, left), round(n - 1 - i, right)) * clamp((body[i] - 1) / 6, 0, 1), room[i]));
    }
    deep = smooth(smooth(deep, 5), 5); const pools = hollows(map, l, marked, count), cup = pools.some(p => p.cup), cols = []; if (deep.reduce((a, b) => Math.max(a, b), 0) < 2 && !pools.length) return null;
    // an object hides all snow behind it, even where its outline is lower than the snow: only a small rounded edge reaches in
    const away = [], seen = i => ids[l.y[i] * w + l.x + i] === l.id; for (let i = 0, d = 99; i < n; i++) away.push(d = seen(i) ? 0 : d + 1); for (let i = n - 1, d = 99; i >= 0; i--) away[i] = Math.min(away[i], d = seen(i) ? 0 : d + 1);
    const column = (i, x, part = 1) => {
      if (away[i] > 0) part = away[i] >= EDGE ? 0 : Math.sqrt(1 - away[i] * away[i] / (EDGE * EDGE));
      let most = cup || deep[i] < 0.05 ? 0 : Math.min(deep[i], room[i]); for (const p of pools) if (x > p.l && x < p.r) most = Math.max(most, Math.min(line[i] - surface(p, x), free(map, l.x + i, l.y[i], l.id)));
      cols.push({ x, top: line[i], bottom: Math.max(l.y[Math.max(0, i - 1)], l.y[i], l.y[Math.min(n - 1, i + 1)]), most: most * part, sag: Math.min(4, body[i] * 0.5) });
    };
    const wall = (i, way) => { // a hollow gets wider above the ends of the ledge, where its walls are too steep for one
      const res = []; let x = l.x + i, near = l.y[i];
      for (const p of pools) {
        if (x <= p.l || x >= p.r || surface(p, x) >= near) continue;
        for (x += way; x > p.l && x < p.r; x += way) { const y = floor(map, x, p.level, p.bottom, l.id); if (y < 0 || y > near + 2) break; res.push({ x: x + 0.5, top: y, bottom: near, most: Math.max(0, Math.min(y - surface(p, x), free(map, x, y, l.id))), sag: 2 }); near = y; }
        if (res.length) res.push({ ...res.at(-1), x: res.at(-1).x + way * 1.5 }); break;
      }
      return res;
    };
    const before = wall(0, -1).reverse(), after = wall(n - 1, 1); cols.push(...before); if (behindL && !before.length) { column(0, l.x - 6, 0); column(0, l.x - 3, 0.87); } else if (left === 0 && !before.length) column(0, l.x - 2); column(0, l.x);
    for (let x = (Math.floor(l.x / STEP) + 1) * STEP + 1; x < l.x + n - 1; x += STEP) column(x - l.x, x + 0.5);
    column(n - 1, l.x + n); if (behindR && !after.length) { column(n - 1, l.x + n + 3, 0.87); column(n - 1, l.x + n + 6, 0); } else if (right === 0 && !after.length) column(n - 1, l.x + n + 2); cols.push(...after);
    return { id: l.id, cols };
  }

  /** All snow, back to front: on ledges, in hollows and in map.bowls, the bowls marked by hand (see bowls.js). */
  function scene(map) {
    const { w, h } = map, res = [], count = { n: 0 }, bowls = (map.bowls ?? []).map(b => ({ b, inside: Bowls.mask(b, w, h) })).sort((p, q) => p.b.id - q.b.id); let marked = null, done = 0;
    if (bowls.length) { marked = new Uint16Array(w * h); for (const { b, inside } of bowls) for (let i = 0; i < marked.length; i++) if (inside[i]) marked[i] = b.id + 1; }
    const pour = below => { for (; done < bowls.length && bowls[done].b.id < below; done++) for (const p of Bowls.parts(bowls[done].b, w, h, bowls[done].inside)) { count.n++; res.push(p); } };
    for (const l of trace(map).filter(l => l.y.length >= (cutOff(map, l) ? GAP : SHORTEST)).sort((a, b) => a.id - b.id)) { pour(l.id); const s = lay(map, l, marked, count); if (s) res.push(s); }
    pour(256); return res;
  }

  return { png, encode, insert, read, runs, fromLines, objects, owner, inside, beside, trace, scene, FRONT };
})();
