"use strict";
{
  const $ = id => document.getElementById(id), clamp = (v, a, b) => Math.min(b, Math.max(a, v)), still = matchMedia("(prefers-reduced-motion: reduce)").matches;
  const view = $("view"), g = view.getContext("2d"), SIZES = [[1366, 768], [1920, 1080], [1920, 1200], [2560, 1080], [2560, 1440], [2560, 1600], [3440, 1440], [3840, 2160]];
  const canvas = (w, h) => Object.assign(document.createElement("canvas"), { width: w, height: h });

  // The picture, the frame cut out of it, and the lines. Lines are kept in pixels of the original picture, so they stay on it when the frame moves.
  // A line is { p, auto: found by the page }. An object of the foreground is one of them with `front`: p is its outline, closed; the later ones lie in front.
  // A bowl is one with `bowl`: p is its area, closed, { level: how high the snow stands, walls: [open lines that divide it] }, all in pixels of the original picture.
  const closed = l => l.front || l.bowl;
  let pic = null, name = "", W = 1920, H = 1080, cx = 0, cy = 0, zoom = 1, lines = [], past = [], ahead = [];
  let frame = canvas(1, 1), contours = null, map = null, scene = [], bare = [], tool = "pen", stroke = null, mouse = null, dragging = null, space = false, ctrl = false, chain = null, fitted = true, above = new Set();
  // space, ctrl: held down. chain: the broken line being drawn, { p: its points, parts: the way to each next one }. fitted: the whole picture is shown. above: lines that lie on an object
  const snow = canvas(1, 1); let grown = 1, growing = 0, flakes = [], eye = { z: 1, x: 0, y: 0 }; // eye: how the finished picture is shown on the stage

  // ---------- frame ----------
  const least = () => Math.max(W / pic.width, H / pic.height), scale = () => least() * zoom; // finished pixels per pixel of the original
  const origin = () => { const s = scale(); return [cx - W / 2 / s, cy - H / 2 / s]; };
  const toFrame = l => { const [ox, oy] = origin(), s = scale(); return l.map(([x, y]) => [(x - ox) * s, (y - oy) * s]); };
  const toPicture = l => { const [ox, oy] = origin(), s = scale(); return l.map(([x, y]) => [x / s + ox, y / s + oy]); };
  function keepInside() { const s = scale(), a = W / 2 / s, b = H / 2 / s; cx = clamp(cx, a, Math.max(a, pic.width - a)); cy = clamp(cy, b, Math.max(b, pic.height - b)); }

  function cut() {
    keepInside(); if (frame.width !== W || frame.height !== H) frame = canvas(W, H); const f = frame.getContext("2d", { alpha: false }), [ox, oy] = origin(), s = scale();
    f.imageSmoothingEnabled = Math.abs(s - 1) > 1e-6 || ox % 1 !== 0 || oy % 1 !== 0; f.imageSmoothingQuality = "high"; f.fillStyle = "#000"; f.fillRect(0, 0, W, H); f.drawImage(pic, ox, oy, W / s, H / s, 0, 0, W, H); contours = null;
    const blurry = s > 1.05; $("soft").hidden = !blurry; if (blurry) $("soft").textContent = `Картинка маловата для ${W}×${H}: придётся увеличить в ${s.toFixed(1).replace(".", ",")} раза, будет мягче.`;
  }
  let later = 0; function frameChanged() { clearTimeout(ready); keepInside(); show(); clearTimeout(later); later = setTimeout(settle, 160); } // the exact frame is cut once the hand rests
  let ready = 0; function settle() { clearTimeout(later); later = 0; cut(); rebuild(); clearTimeout(ready); if (pic) ready = setTimeout(look, 250); } // contours are found in advance, so that the first stroke does not wait

  function resize(w, h, keepEye) { finish(); W = w; H = h; if (!pic) return; settle(); if (!keepEye) fit(); }

  // ---------- lines ----------
  function rebuild() {
    keepKnots();
    const plain = lines.filter(l => !closed(l)), things = lines.filter(l => l.front); map = ShapeMap.fromLines(plain.map(l => toFrame(l.p)), W, H, things.map(l => toFrame(l.p))); map.bowls = lines.filter(l => l.bowl).map(l => reckon(l, things)); scene = ShapeMap.scene(map);
    above = new Set(plain.filter((_, i) => map.owners[i] >= 0)); const holds = new Uint8Array(256), used = new Uint8Array(256); const heaps = map.bowls.map(b => Bowls.parts(b, W, H).length), full = heaps.filter(Boolean).length, ledges = scene.filter(l => l.r === undefined); for (const l of ledges) holds[l.id] = 1; if (things.length) for (const v of map.ids) used[v] = 1; else used.fill(1); bare = map.kinds.map((_, i) => !holds[i + 1]);
    const n = ledges.length, idle = bare.filter((b, i) => b && used[i + 1] && map.kinds[i] !== ShapeMap.FRONT).length; // a line may cross itself or the border, so ledges are counted, not lines
    $("count").textContent = !plain.length ? full ? "" : "Пока ни одной линии." : !n ? "На линии в кадре снегу не лечь." : `Снег ляжет на ${n} ${plural(n, "поверхность", "поверхности", "поверхностей")}.` + (idle ? " Пунктирные линии останутся голыми: они слишком крутые или короткие." : "");
    if (heaps.length) $("count").textContent += `${plain.length ? " " : ""}Чаш со снегом: ${full}` + (full < heaps.length ? ` из ${heaps.length}: остальные вне кадра, слишком узкие или с уровнем у самого дна.` : ".");
    $("clear").textContent = cups ? "Стереть чаши" : "Стереть всё";
    $("undo").disabled = !past.length && !chain; $("redo").disabled = !ahead.length; $("clear").disabled = !(cups ? lines.some(l => l.bowl) : lines.length); $("save").disabled = !scene.length;
    if ($("snow").checked) Snow.paint(snow, map, scene, grown); show();
  }
  const plural = (n, one, few, many) => n % 10 === 1 && n % 100 !== 11 ? one : n % 10 >= 2 && n % 10 <= 4 && (n % 100 < 12 || n % 100 > 14) ? few : many;
  function change(next) { past.push(lines); if (past.length > 200) past.shift(); ahead = []; lines = next; $("saved").hidden = true; rebuild(); }
  function undo() { if (past.length) { ahead.push(lines); lines = past.pop(); rebuild(); } }
  function redo() { if (ahead.length) { past.push(lines); lines = ahead.pop(); rebuild(); } }

  /** Pieces of a line outside of the circles along the way from a to b. */
  function erase(p, a, b, r) {
    const steps = Math.max(1, Math.ceil(Math.hypot(b[0] - a[0], b[1] - a[1]) / (r * 0.3))); let parts = [p];
    for (let k = 0; k <= steps; k++) {
      const mx = a[0] + (b[0] - a[0]) * k / steps, my = a[1] + (b[1] - a[1]) * k / steps, out = [];
      for (const q of parts) {
        let now = [q[0]], hit = false; const flush = () => { if (now.length > 1) out.push(now); };
        for (let i = 1; i < q.length; i++) {
          const [x0, y0] = q[i - 1], dx = q[i][0] - x0, dy = q[i][1] - y0, ex = x0 - mx, ey = y0 - my, A = dx * dx + dy * dy, B = ex * dx + ey * dy, D = B * B - A * (ex * ex + ey * ey - r * r);
          if (A > 0 && D > 0) { const t0 = (-B - Math.sqrt(D)) / A, t1 = (-B + Math.sqrt(D)) / A; if (t1 > 0 && t0 < 1) { hit = true; if (t0 > 0) now.push([x0 + dx * t0, y0 + dy * t0]); flush(); now = t1 < 1 ? [[x0 + dx * t1, y0 + dy * t1]] : []; } }
          now.push(q[i]);
        }
        if (hit) flush(); else out.push(q);
      }
      parts = out;
    }
    return parts.length === 1 && parts[0] === p ? null : parts;
  }

  /** A new line replaces older ones that it follows closely: drawing over a line corrects it. */
  function without(old, fresh) {
    const tops = fresh.flatMap(l => ShapeMap.runs(l, W, H)), res = [];
    for (const l of old) {
      if (closed(l)) { res.push(l); continue; } const f = toFrame(l.p); let parts = [], now = [], cutOff = false;
      const near = ([x, y]) => tops.some(t => { const v = t.y[Math.round(x) - t.x]; return v !== undefined && Math.abs(v - y) < 9; });
      const flush = () => { if (now.length > 1) parts.push(now); now = []; };
      for (let i = 0; i < f.length; i++) {
        const n = i ? Math.max(1, Math.ceil(Math.hypot(f[i][0] - f[i - 1][0], f[i][1] - f[i - 1][1]) / 4)) : 1;
        for (let k = i ? 1 : n; k <= n; k++) { const q = i ? [f[i - 1][0] + (f[i][0] - f[i - 1][0]) * k / n, f[i - 1][1] + (f[i][1] - f[i - 1][1]) * k / n] : f[0]; if (near(q)) { cutOff = true; flush(); } else now.push(q); }
      }
      flush(); if (!cutOff) res.push(l); else for (const q of parts) if (Math.abs(q[0][0] - q.at(-1)[0]) > 12) res.push({ p: toPicture(Contours.simple(q, 0.3)), auto: l.auto });
    }
    return res;
  }

  const look = () => contours ??= Contours.analyse(frame);
  /** How far the pencil's magnet reaches, in pixels of the picture. */
  let cups = false; // the mode: bowls or surfaces
  const LOOSE = ["front", "area", "wall"], loose = () => LOOSE.includes(tool); // drawn in any direction, by hand or by points
  const force = () => !loose() ? +$("magnet").value : $("hold").checked ? +$("magnet").value || 60 : 0, hold = () => force() ? clamp((6 + 0.2 * force()) / eye.z, 5, 48) : 0;
  /** What a stroke becomes: split where it turns back, without tremble, stuck to the picture. Also drawn while the hand still moves, so nothing jumps at the end. */
  function tidy({ p, straight, pin }) {
    const res = [], pull = straight ? 0 : +$("magnet").value / 100, round = straight ? 0 : clamp(Math.round((3 + $("smooth").value * 0.1) / eye.z), 2, 40), free = [];
    for (let i = 1; i < p.length; i++) if (p[i][2]) { const a = Math.min(p[i - 1][0], p[i][0]), b = Math.max(p[i - 1][0], p[i][0]), last = free.at(-1); if (last && a <= last[1] && b >= last[0]) { last[0] = Math.min(last[0], a); last[1] = Math.max(last[1], b); } else free.push([a, b]); }
    for (const r of ShapeMap.runs(p, W, H)) {
      const y = [...r.y].map(v => v === v ? v : clamp(p[0][1], 1, H - 1)); if (y.length < 8) continue;
      let l = Contours.simple(Contours.soft(y, round).map((v, i) => [r.x + i + 0.5, v]), 0.4);
      if (pull) l = Contours.snap(look(), l, hold(), 0.6 + 0.8 * pull, free.length ? x => free.some(f => x >= f[0] && x <= f[1]) : null);
      if (pin && !res.length) l = bend(l, Math.abs(l[0][0] - pin[0]) > Math.abs(l.at(-1)[0] - pin[0]), pin[1]); res.push(l);
    }
    return res;
  }

  /** Brings one end of a left-to-right line to the height y; the rest follows less and less. */
  function bend(l, right, y) {
    const q = right ? l.slice().reverse() : l.slice(), x0 = q[0][0], off = y - q[0][1], far = 40, k = q.findIndex(t => Math.abs(t[0] - x0) > far);
    if (k > 0) { const [ax, ay] = q[k - 1], [bx, by] = q[k], x = x0 + Math.sign(bx - x0) * far; q.splice(k, 0, [x, ay + (by - ay) * (x - ax) / (bx - ax)]); }
    const res = q.map(([x, v]) => [x, v + off * Math.max(0, 1 - Math.abs(x - x0) / far)]); return right ? res.reverse() : res;
  }

  const NEAR = 10; // how close to the end of a line, in pixels of the screen, counts as "on it"
  /** The end of an existing line under the point, or null. */
  function tail(p) { let best = NEAR / eye.z, res = null; for (const l of lines) { if (closed(l)) continue; const f = toFrame([l.p[0], l.p.at(-1)]); for (const q of f) { const d = Math.hypot(q[0] - p[0], q[1] - p[1]); if (d < best) { best = d; res = q; } } } return res; }

  /** New lines grow together with the old ones they start or end at, so that the snow lies in one piece. */
  function weld(old, fresh) {
    const things = old.filter(closed), rest = old.filter(l => !closed(l)).map(l => { const f = toFrame(l.p); return { l, f: f[0][0] <= f.at(-1)[0] ? f : f.reverse() }; }), near = NEAR / eye.z;
    const res = fresh.map(p => {
      for (const right of [false, true]) {
        const own = right ? p.at(-1) : p[0]; let at = -1, best = Infinity;
        rest.forEach(({ f }, i) => { const q = right ? f[0] : f.at(-1), gap = right ? q[0] - own[0] : own[0] - q[0], off = Math.abs(q[1] - own[1]); if (gap > -3 && gap < near + 5 && off < near && gap + off < best) { best = gap + off; at = i; } });
        if (at < 0) continue; const [{ f }] = rest.splice(at, 1); p = right ? bend(p, true, f[0][1]).concat(f) : f.concat(bend(p, false, f.at(-1)[1]));
      }
      return { p: toPicture(p) };
    });
    return things.concat(rest.map(r => r.l), res);
  }

  // ---------- foreground ----------
  /** The outline a stroke of the foreground tool makes; it is closed by a straight line. */
  function outline({ p }) { const pull = force() / 100; return Contours.hug(look(), p, hold(), 0.6 + 0.8 * pull, clamp((3 + $("smooth").value * 0.1) / eye.z, 2, 40)); }
  function enclose(p) {
    let area = 0; p.forEach(([x, y], i) => { const q = p[(i + 1) % p.length]; area += x * q[1] - q[0] * y; });
    if (p.length < 3 || Math.abs(area) / 2 * eye.z ** 2 < 80) { $("hint").textContent = "Слишком маленький контур. Обведи " + (tool === "area" ? "место" : "предмет") + " целиком."; show(); return; }
    if (tool === "area") { hollow(p); return; }
    // lines found before that run along the object are the snow on it: a new search must not take them away
    const next = lines.map(l => l.auto && ShapeMap.owner(toFrame(l.p), [p], H) === 0 ? { p: l.p } : l); change(next.concat({ p: toPicture(p), front: true })); $("hint").textContent = HINTS.front;
  }
  /** The objects a circle touches. */
  const touched = (p, r) => lines.filter(l => { if (!l.front) return false; const f = toFrame(l.p); return ShapeMap.inside(f, ...p) || ShapeMap.beside(f, ...p, r); });

  // ---------- bowls ----------
  const lift = y => toPicture([[0, y]])[0][1], drop = y => toFrame([[0, y]])[0][1], tenth = l => l.map(q => q.map(v => Math.round(v * 10) / 10)); // heights: the frame to the picture and back
  /** A bowl for the map: in pixels of the finished picture, with the layer of its place. */
  function reckon(b, things = lines.filter(l => l.front)) {
    const area = tenth(toFrame(b.p)), on = things.length ? ShapeMap.owner([...area, area[0]], things.map(l => toFrame(l.p)), H) : -1;
    return { id: map.tiers[on + 1], area, level: Math.round(drop(b.level)), walls: b.walls.map(w => tenth(toFrame(w))) };
  }
  const span = b => { const y = b.p.map(q => q[1]); return [Math.min(...y), Math.max(...y)]; };
  const holder = p => lines.filter(l => l.bowl && ShapeMap.inside(toFrame(l.p), ...p)).at(-1);

  function hollow(p) {
    if (lines.filter(l => l.bowl).length >= Bowls.MOST) { $("hint").textContent = `Больше ${Bowls.MOST} чаш на картинку нельзя.`; show(); return; }
    const b = { p: toPicture(p), bowl: true, level: lift(Bowls.half(p, H)), walls: [] }; change(lines.concat(b)); const why = Bowls.why(reckon(b), W, H);
    $("hint").textContent = why ? { outside: "Эта область вне кадра.", small: "Область слишком узкая, снег в ней не удержится.", level: "Уровень у самого дна. Подними его инструментом «Уровень»." }[why] : "Готово: снег засыплет её до половины. Высота: «Уровень» (T). Поправить контур: двойной щелчок по нему.";
  }

  /** A wall is given to every bowl it passes through; an end that nearly touches the outline is led across it, or snow would leak past. */
  function partition(p) {
    let hit = false; const near = 14 / eye.z, next = lines.map(l => {
      if (!l.bowl) return l; const f = toFrame(l.p); let q = p.slice(), some = false; for (let i = 0; i + 1 < q.length && !some; i++) for (let k = 0; k <= 8; k++) if (ShapeMap.inside(f, q[i][0] + (q[i + 1][0] - q[i][0]) * k / 8, q[i][1] + (q[i + 1][1] - q[i][1]) * k / 8)) { some = true; break; }
      if (!some) return l; hit = true;
      for (const first of [true, false]) {
        const e = first ? q[0] : q.at(-1); if (!ShapeMap.inside(f, ...e)) continue; let best = near, to = null;
        f.forEach((a, i) => { const b = f[(i + 1) % f.length], dx = b[0] - a[0], dy = b[1] - a[1], n = dx * dx + dy * dy, t = n ? clamp(((e[0] - a[0]) * dx + (e[1] - a[1]) * dy) / n, 0, 1) : 0, x = a[0] + dx * t, y = a[1] + dy * t, d = Math.hypot(x - e[0], y - e[1]); if (d < best) { best = d; to = d ? [x + (x - e[0]) / d * 3, y + (y - e[1]) / d * 3] : null; } });
        if (to) q = first ? [to, ...q] : [...q, to];
      }
      return { ...l, walls: [...l.walls, toPicture(q)] };
    });
    if (hit) change(next); else show(); $("hint").textContent = hit ? HINTS.wall : "Стена нужна внутри области. Сначала отметь область (A).";
  }

  /** The bowl whose level is taken hold of: one whose surface is under the cursor, or else the one the cursor is in. */
  function grip(p) {
    const at = lines.filter(l => l.bowl).map(l => ({ l, off: Math.abs(drop(l.level) - p[1]) * eye.z, x: toFrame(l.p).map(q => q[0]) })).filter(b => b.off < 8 && p[0] > Math.min(...b.x) && p[0] < Math.max(...b.x)).sort((a, b) => a.off - b.off)[0]; return at?.l ?? holder(p);
  }
  function raise(y) { const [top, low] = span(stroke.bowl); stroke.level = clamp(lift(y), top, low); }

  /** The eraser among bowls: walls first, a bowl if it was pressed and no wall was there. */
  function scrape(a, b) {
    const r = +$("rubber").value / eye.z; if (stroke.only) return;
    lines = lines.map(l => { if (!l.bowl) return l; let hit = false; const walls = l.walls.flatMap(w => { const parts = erase(toFrame(w), a, b, r); if (!parts) return [w]; hit = true; return parts.map(toPicture); }); return hit ? { ...l, walls } : l; });
  }

  /** An area: its outline, the snow up to the level, walls. */
  function basin(l, doomed) {
    const p = toFrame(ring(l)), held = stroke?.bowl === l, y = drop(held ? stroke.level : l.level), x = p.map(q => q[0]), x0 = Math.min(...x), x1 = Math.max(...x); g.save(); if (!cups) g.globalAlpha = 0.45;
    g.beginPath(); p.forEach((q, i) => i ? g.lineTo(...q) : g.moveTo(...q)); g.closePath(); g.save(); g.clip(); g.fillStyle = doomed ? "#ff4b3370" : "#ffc85a2e"; g.fillRect(0, 0, W, H); if (!doomed) { g.fillStyle = "#ffffff66"; g.fillRect(x0, y, x1 - x0, H); }
    g.beginPath(); g.moveTo(x0, y); g.lineTo(x1, y); g.lineWidth = (held ? 5 : 4) / eye.z; g.strokeStyle = "#0009"; g.stroke(); g.lineWidth = (held ? 3 : 2) / eye.z; g.strokeStyle = "#fff"; g.stroke(); g.restore();
    g.beginPath(); p.forEach((q, i) => i ? g.lineTo(...q) : g.moveTo(...q)); g.closePath(); g.lineJoin = g.lineCap = "round"; g.lineWidth = 4 / eye.z; g.strokeStyle = "#0009"; g.stroke(); g.lineWidth = 2 / eye.z; g.strokeStyle = doomed ? "#ff9d8f" : "#ffc85a"; g.stroke();
    for (const w of l.walls) fence(toFrame(w)); g.restore();
  }
  function fence(p) { g.beginPath(); p.forEach((q, i) => i ? g.lineTo(...q) : g.moveTo(...q)); g.lineJoin = g.lineCap = "round"; g.lineWidth = 7 / eye.z; g.strokeStyle = "#000b"; g.stroke(); g.lineWidth = 4 / eye.z; g.strokeStyle = "#ff8a3d"; g.stroke(); }

  // ---------- changing a finished outline ----------
  // knots: the outline taken up, { l: its item in lines, i: its place there, at: which of its points are shown as knots, pick: the one chosen last }.
  // The points between two knots keep their small bends and only go along.
  let knots = null, press = null; // press: the last one, to notice a double click
  const ring = l => stroke?.draft && knots?.l === l ? stroke.draft : l.p;

  /** The points of a closed outline that matter at this magnification. */
  function corners(p) {
    if (p.length < 5) return [...p.keys()]; let far = 0, most = -1; p.forEach((q, i) => { const d = Math.hypot(q[0] - p[0][0], q[1] - p[0][1]); if (d > most) { most = d; far = i; } });
    const keep = new Set([...Contours.simple(p.slice(0, far + 1), 6 / eye.z / scale()), ...Contours.simple([...p.slice(far), p[0]], 6 / eye.z / scale())]); return p.flatMap((q, i) => keep.has(q) ? [i] : []);
  }
  function take(l) { knots = { l, i: lines.indexOf(l), at: corners(l.p), pick: -1 }; $("hint").textContent = HINTS.knots; cursor(); show(); }
  function leave() { knots = null; $("hint").textContent = HINTS[tool]; cursor(); show(); }
  /** After an undo the same outline is looked up again. */
  function keepKnots() { if (!knots || lines[knots.i] === knots.l) return; const l = lines[knots.i]; if (!l || !closed(l) || !l.bowl !== !knots.l.bowl) { knots = null; cursor(); return; } if (l.p.length !== knots.l.p.length) { knots.at = corners(l.p); knots.pick = -1; } knots.l = l; }

  /** The closest place on a closed outline: { k: the point before it, x, y, off }, in the units of the outline. */
  function closest(p, [px, py]) {
    let res = { off: Infinity }; p.forEach((a, k) => { const b = p[(k + 1) % p.length], dx = b[0] - a[0], dy = b[1] - a[1], n = dx * dx + dy * dy, t = n ? clamp(((px - a[0]) * dx + (py - a[1]) * dy) / n, 0, 1) : 0, x = a[0] + dx * t, y = a[1] + dy * t, off = Math.hypot(x - px, y - py); if (off < res.off) res = { k, x, y, off }; }); return res;
  }
  /** What of the outline is under the cursor: { knot } or { side: the knots at its ends, spot }, or null. */
  function hit(p) {
    const f = toFrame(knots.l.p); let best = 10 / eye.z, knot = -1; for (const i of knots.at) { const d = Math.hypot(f[i][0] - p[0], f[i][1] - p[1]); if (d < best) { best = d; knot = i; } } if (knot >= 0) return { knot };
    const spot = closest(f, p); if (spot.off * eye.z > 9) return null; const n = knots.at.findLastIndex(i => i <= spot.k), a = knots.at.at(n), b = knots.at[(knots.at.indexOf(a) + 1) % knots.at.length]; return { side: [a, b], spot };
  }
  /** The outline that a double click takes up: of an object with the foreground tool, else of an area among bowls. */
  function near(p) {
    let best = 10 / eye.z, res = null; const things = tool === "front"; if (!things && !(cups && (LOOSE.includes(tool) || tool === "level"))) return null;
    for (const l of lines) if (things ? l.front : l.bowl) { const { off } = closest(toFrame(l.p), p); if (off <= best) { best = off; res = l; } } return res;
  }
  /** Moves some knots by [dx, dy]; the points between a moved and a resting knot follow in part. */
  function shifted(p, at, moved, [dx, dy]) {
    const res = p.map(q => q.slice()); at.forEach((a, n) => {
      const b = at[(n + 1) % at.length], wa = moved.includes(a) ? 1 : 0, wb = moved.includes(b) ? 1 : 0; if (!wa && !wb) return; const run = [a]; for (let i = a; i !== b;) { i = (i + 1) % p.length; run.push(i); }
      const way = [0]; for (let i = 1; i < run.length; i++) way.push(way[i - 1] + Math.hypot(p[run[i]][0] - p[run[i - 1]][0], p[run[i]][1] - p[run[i - 1]][1]));
      run.slice(0, -1).forEach((k, i) => { const t = way.at(-1) ? way[i] / way.at(-1) : 0, w = wa + (wb - wa) * t; res[k] = [p[k][0] + dx * w, p[k][1] + dy * w]; });
    }); return res;
  }
  function reshape(p, at = knots.at, chosen = knots.pick) {
    const l = { ...knots.l, p }; if (l.bowl) l.level = clamp(l.level, ...span(l)); knots = { l, i: knots.i, at, pick: chosen }; change(lines.map((q, i) => i === knots.i ? l : q));
  }
  /** A press while knots are shown. */
  function handle(p, twice) {
    const h = hit(p); if (!h) { leave(); return; }
    if (h.side && twice) { const [q] = toPicture([[h.spot.x, h.spot.y]]), k = h.spot.k + 1; reshape([...knots.l.p.slice(0, k), q, ...knots.l.p.slice(k)], [...knots.at.map(i => i >= k ? i + 1 : i), k].sort((a, b) => a - b), k); return; }
    knots.pick = h.knot ?? -1; stroke = { p: [p], from: p, was: lines, moved: h.side ?? [h.knot], one: h.knot }; cursor(); show();
  }
  function tug(p, e) {
    if (!stroke.draft && Math.hypot(p[0] - stroke.from[0], p[1] - stroke.from[1]) * eye.z < 3) return; let to = p;
    if (stroke.one !== undefined) { const own = toFrame([knots.l.p[stroke.one]])[0]; to = [own[0] + p[0] - stroke.from[0], own[1] + p[1] - stroke.from[1]]; if (e.shiftKey) to = level(own, to); else if (sticky(e)) to = Contours.nudge(look(), to, 7 / eye.z); to = [to[0] - own[0] + stroke.from[0], to[1] - own[1] + stroke.from[1]]; } else if (e.shiftKey) to = level(stroke.from, p);
    const s = scale(); stroke.draft = shifted(knots.l.p, knots.at, stroke.moved, [(to[0] - stroke.from[0]) / s, (to[1] - stroke.from[1]) / s]);
  }
  /** Takes the chosen knot out, with the bends beside it: a straight side is left. */
  function unknot() {
    const { at, pick: k, l } = knots, n = at.indexOf(k); if (n < 0) return; if (at.length < 4) { $("hint").textContent = "Меньше трёх узлов оставить нельзя."; return; }
    const a = at[(n + at.length - 1) % at.length], b = at[(n + 1) % at.length], gone = new Set(); for (let i = (a + 1) % l.p.length; i !== b; i = (i + 1) % l.p.length) gone.add(i);
    const left = l.p.flatMap((_, i) => gone.has(i) ? [] : [i]); reshape(left.map(i => l.p[i]), at.filter(i => i !== k).map(i => left.indexOf(i)), -1);
  }
  function showKnots() {
    const f = toFrame(ring(knots.l)); for (const i of knots.at) { const close = i === knots.pick || mouse && Math.hypot(f[i][0] - mouse[0], f[i][1] - mouse[1]) * eye.z < 130, r = (i === knots.pick ? 7 : close ? 5.5 : 3) / eye.z; g.beginPath(); g.rect(f[i][0] - r, f[i][1] - r, r * 2, r * 2); g.fillStyle = i === knots.pick ? "#ff4b33" : "#fff"; g.fill(); g.lineWidth = 1.8 / eye.z; g.strokeStyle = "#1f2430"; g.stroke(); }
  }

  // ---------- broken line ----------
  const sticky = e => $("hold").checked !== !!e?.altKey;
  /** The next point under the cursor: level or at 45 degrees with Shift, on the end of a line, on an edge. */
  function spot(p, e) {
    const last = chain?.p.at(-1); if (e.shiftKey && last) return level(last, p); if (loose()) return closes(p) ? chain.p[0] : sticky(e) ? Contours.nudge(look(), p, 8 / eye.z) : p; const end = tail(p); if (end) return end; return sticky(e) ? Contours.touch(look(), p, 9 / eye.z) : p;
  }
  const leg = (a, b, e) => sticky(e) && !e.shiftKey ? loose() ? Contours.skirt(look(), a, b) : Contours.route(look(), a, b) : [a, b];
  /** Is the cursor back on the first point of an outline? */
  const closes = p => (chain?.kind === "front" || chain?.kind === "area") && chain.p.length > 2 && Math.hypot(p[0] - chain.p[0][0], p[1] - chain.p[0][1]) * eye.z < 9;
  function level([x, y], p) { const dx = p[0] - x, dy = p[1] - y, a = Math.round(Math.atan2(dy, dx) / (Math.PI / 4)) * Math.PI / 4, l = dx * Math.cos(a) + dy * Math.sin(a); return [x + l * Math.cos(a), y + l * Math.sin(a)]; }
  function add(p, e) {
    if (!chain) { chain = { p: [spot(p, e)], parts: [], kind: tool, keys: e }; $("undo").disabled = false; return; } const last = chain.p.at(-1); if (Math.hypot(p[0] - last[0], p[1] - last[1]) * eye.z < 6 || closes(p)) { finish(); return; } // the second half of a double click, too
    const q = spot(p, e); chain.parts.push(leg(last, q, e)); chain.p.push(q);
  }
  function shorter() { chain.p.pop(); chain.parts.pop(); if (!chain.p.length) { chain = null; $("undo").disabled = !past.length; } show(); }
  function finish() {
    if (chain?.kind === "wall" && chain.parts.length) { const c = chain; chain = null; partition(c.parts.flatMap(l => l.slice(0, -1)).concat([c.p.at(-1)])); return; }
    if (LOOSE.includes(chain?.kind) && chain.parts.length) { const c = chain, end = c.p.length > 2 ? leg(c.p.at(-1), c.p[0], c.keys) : []; chain = null; enclose(c.parts.flatMap(l => l.slice(0, -1)).concat(end.length ? end.slice(0, -1) : [c.p.at(-1)])); return; }
    const c = chain; chain = null; if (!c?.parts.length) { show(); return; } const fresh = []; let way = 0;
    for (const l of c.parts) { const w = Math.sign(l.at(-1)[0] - l[0][0]); if (!fresh.length || w && way && w !== way) { fresh.push(l.slice()); way = w; } else { fresh.at(-1).push(...l.slice(1)); way ||= w; } } // a line goes one way
    const ok = fresh.map(l => l[0][0] <= l.at(-1)[0] ? l : l.reverse()).filter(l => l.at(-1)[0] - l[0][0] >= 8); if (ok.length) change(weld(without(lines, ok), ok)); else show();
  }

  function search() {
    if (cups) pick("pen"); finish(); if (later) settle(); const found = Contours.find(look(), +$("more").value), own = lines.filter(l => !l.auto), fresh = found.lines, note = $("found"); let n = fresh.length;
    // what the user drew stays, and wins where both follow the same edge
    let auto = fresh.map(p => ({ p: toPicture(p), auto: true })); if (own.length) auto = without(auto, own.filter(l => !closed(l)).map(l => toFrame(l.p)));
    const things = own.filter(l => l.front).map(l => toFrame(l.p)); if (things.length) auto = auto.filter(l => ShapeMap.owner(toFrame(l.p), things, H) < 0); // an object gets snow only from the user
    if (things.length) n = auto.length; if (auto.length || lines.length !== own.length) change(own.concat(auto));
    note.hidden = false;
    if (found.busy && n < 6) note.textContent = n ? `Картинка слишком пёстрая: много мелких деталей, уверенно нашлось только ${n}. Дорисуй остальное карандашом.` : "Картинка слишком пёстрая: в траве, листве и толпе ровных краёв не разобрать. Проведи линии карандашом, где хочется снега.";
    else if (!n) note.textContent = "Чётких краёв не нашлось. Сдвинь ползунок к «побольше» или проведи линии карандашом.";
    else note.textContent = `Нашлось: ${n}.` + (found.busy ? " Картинка пёстрая, поэтому часть может быть мимо." : "") + " Лишнее убери ластиком, недостающее дорисуй.";
    if (folded()) $("hint").textContent = note.textContent;
  }

  // ---------- stage ----------
  const ratio = () => devicePixelRatio || 1;
  function zoomed(z, [x, y] = [(view.clientWidth / 2 - eye.x) / eye.z, (view.clientHeight / 2 - eye.y) / eye.z]) { z = clamp(z, 0.1, 12); eye.x += x * (eye.z - z); eye.y += y * (eye.z - z); eye.z = z; fitted = false; show(); }
  function fit() { fitted = true; const w = view.clientWidth, h = view.clientHeight, pad = pic ? 22 : 0; eye.z = pic ? Math.min((w - pad * 2) / W, (h - pad * 2) / H) : Math.max(w / W, h / H); eye.x = (w - W * eye.z) / 2; eye.y = pic ? (h - H * eye.z) / 2 : h - H * eye.z; show(); }
  const at = e => { const b = view.getBoundingClientRect(); return [(e.clientX - b.left - eye.x) / eye.z, (e.clientY - b.top - eye.y) / eye.z]; };
  let asked = 0; function show() { asked ||= requestAnimationFrame(draw); }

  function draw(now) {
    asked = 0; $("percent").textContent = Math.round(eye.z * ratio() * 100) + " %"; const r = ratio(), w = Math.round(view.clientWidth * r), h = Math.round(view.clientHeight * r); if (view.width !== w || view.height !== h) { view.width = w; view.height = h; }
    g.setTransform(1, 0, 0, 1, 0, 0); g.clearRect(0, 0, w, h); g.setTransform(eye.z * r, 0, 0, eye.z * r, eye.x * r, eye.y * r); g.imageSmoothingEnabled = eye.z * r < 2; g.imageSmoothingQuality = "high";
    if (later) { const [ox, oy] = origin(), s = scale(); g.fillRect(0, 0, W, H); g.drawImage(pic, ox, oy, W / s, H / s, 0, 0, W, H); } else g.drawImage(frame, 0, 0);
    g.save(); g.beginPath(); g.rect(0, 0, W, H); g.clip(); const winter = !pic || $("snow").checked;
    if (winter && !later) {
      if (growing) { grown = clamp((now - growing) / 2600, 0, 1); if (grown >= 1) growing = 0; Snow.paint(snow, map, scene, grown); }
      g.drawImage(snow, 0, 0); if (!still) fall(now);
    }
    if (pic && $("lines").checked) overlay(); g.restore();
    if (stroke && tool !== "erase" && tool !== "level" && stroke.p.length > 1) {
      if (loose()) { stroke.live ??= outline(stroke); if (tool === "wall") fence(stroke.live); else thing(stroke.live, true); }
      else { if (!stroke.live) { const l = tidy(stroke); stroke.live = l.length ? l : [stroke.p]; } path(stroke.live, "#ff4b33", false); }
      if ((tool === "pen" || loose()) && mouse) { g.beginPath(); g.moveTo(...stroke.p.at(-1)); g.lineTo(...mouse); g.lineWidth = 1.5 / eye.z; g.strokeStyle = "#fffc"; g.stroke(); }
    }
    if (knots && !later) showKnots();
    if (chain) {
      const parts = chain.parts.slice(), from = chain.p.at(-1); let to = null; if (mouse && !dragging && !space && Math.hypot(mouse[0] - from[0], mouse[1] - from[1]) * eye.z >= 6) { to = spot(mouse, chain.keys ?? {}); parts.push(leg(from, to, chain.keys ?? {})); }
      if (chain.kind !== "poly") { if (parts.length) chain.kind === "wall" ? fence(parts.flat()) : thing(parts.flat(), true); } else if (parts.length) path(parts, "#ff4b33", false); for (const q of to ? [...chain.p, to] : chain.p) { g.beginPath(); g.arc(...q, 4.5 / eye.z, 0, 7); g.fillStyle = "#fff"; g.fill(); g.lineWidth = 2 / eye.z; g.strokeStyle = "#1f2430"; g.stroke(); }
    }
    if (mouse && ctrl && (tool === "pen" || loose()) && !stroke) { g.beginPath(); g.arc(...mouse, hold(), 0, 7); g.lineWidth = 3 / eye.z; g.strokeStyle = "#0009"; g.stroke(); g.lineWidth = 1.5 / eye.z; g.strokeStyle = "#fff"; g.stroke(); }
    if (mouse && !dragging && !space && ["pen", "line", "poly"].includes(tool) && $("lines").checked) { const q = tail(mouse); if (q) { g.beginPath(); g.arc(...q, 8 / eye.z, 0, 7); g.lineWidth = 5 / eye.z; g.strokeStyle = "#0009"; g.stroke(); g.lineWidth = 2.5 / eye.z; g.strokeStyle = "#fff"; g.stroke(); } }
    if (mouse && tool === "erase" && !space && !dragging) { g.beginPath(); g.arc(...mouse, +$("rubber").value / eye.z, 0, 7); g.lineWidth = 3 / eye.z; g.strokeStyle = "#0009"; g.stroke(); g.lineWidth = 1.5 / eye.z; g.strokeStyle = "#fff"; g.stroke(); }
    if (winter && !still && !document.hidden || growing) show();
  }

  function path(list, color, dashed) {
    g.beginPath(); for (const l of list) l.forEach(([x, y], i) => i ? g.lineTo(x, y) : g.moveTo(x, y)); g.lineJoin = g.lineCap = "round"; g.setLineDash(dashed ? [7 / eye.z, 6 / eye.z] : []);
    g.lineWidth = 5 / eye.z; g.strokeStyle = dashed ? "#0008" : "#fff"; g.stroke(); g.lineWidth = 2.4 / eye.z; g.strokeStyle = color; g.stroke(); g.setLineDash([]);
  }
  /** An object of the foreground: tinted, with a thin outline. */
  function thing(p, open, doomed) {
    g.beginPath(); p.forEach(([x, y], i) => i ? g.lineTo(x, y) : g.moveTo(x, y)); if (!open) g.closePath(); g.fillStyle = doomed ? "#ff4b3370" : "#35c8ff59"; g.fill(); g.lineJoin = g.lineCap = "round";
    g.lineWidth = 4 / eye.z; g.strokeStyle = "#0009"; g.stroke(); g.lineWidth = 2 / eye.z; g.strokeStyle = doomed ? "#ff9d8f" : "#7fe0ff"; g.stroke();
    if (open) { g.beginPath(); g.moveTo(...p.at(-1)); g.lineTo(...p[0]); g.setLineDash([5 / eye.z, 5 / eye.z]); g.stroke(); g.setLineDash([]); }
  }
  function overlay() { // lines behind the objects, the objects, lines on them, bowls
    for (const on of [false, true]) {
      const good = [], idle = []; for (const l of lines) if (!closed(l) && above.has(l) === on) { const f = toFrame(l.p); (later || holding(f) ? good : idle).push(f); }
      path(good, "#ff4b33", false); path(idle, "#ffd0c8", true); if (!on) for (const l of lines) if (l.front) thing(toFrame(ring(l)), false, stroke?.doomed?.has(l) && lines === stroke.was);
    }
    for (const l of lines) if (l.bowl) basin(l, stroke?.doomed?.has(l));
  }
  /** Does any snow lie along this line? */
  function holding(l) { for (const r of ShapeMap.runs(l, W, H)) for (let i = 2; i < r.y.length; i += 6) { const y = r.y[i]; if (y === y) { const id = map.ids[y * W + r.x + i]; if (id && !bare[id - 1]) return true; } } return false; }

  let before = 0;
  function fall(now) {
    const dt = Math.min(0.05, (now - before) / 1000); before = now; const many = Math.round(W * H / 11000), k = H / 1080; while (flakes.length < many) flakes.push({ x: Math.random() * W, y: Math.random() * H, r: (0.9 + Math.random() ** 3 * 3) * k, q: Math.random() * 7 }); flakes.length = Math.min(flakes.length, many);
    g.fillStyle = "#fff"; for (const big of [false, true]) { g.globalAlpha = big ? 0.9 : 0.55; g.beginPath(); for (const f of flakes) { if (f.r > 2 * k !== big) continue; f.y += (30 * k + f.r * 24) * dt; f.x += Math.sin(now / 1300 + f.q) * 14 * k * dt; if (f.y > H + 5) { f.y = -5; f.x = Math.random() * W; } g.moveTo(f.x + f.r, f.y); g.arc(f.x, f.y, f.r, 0, 7); } g.fill(); } g.globalAlpha = 1;
  }

  // ---------- mouse ----------
  const HINTS = {
    pen: "Веди вдоль верхнего края, линия ляжет сама. Alt: без магнита. Начни с конца линии, чтобы продолжить её.", line: "Протяни прямую от края до края. Shift: ровно по горизонтали, вертикали или под 45°.",
    poly: "Щёлкай по точкам. Двойной щелчок или Enter закончит, Backspace уберёт точку, Esc бросит.",
    front: "Обведи предмет с зажатой кнопкой или щёлкай по точкам, и снег уйдёт за него. Замыкают контур первая точка, двойной щелчок или Enter.",
    area: "Обведи место, которое засыплет снегом: с зажатой кнопкой или щелчками по точкам. Замыкают контур первая точка, двойной щелчок или Enter.",
    knots: "Тяни узел или сторону. Двойной щелчок по стороне добавит узел, Delete уберёт выбранный. Щелчок в стороне или Enter закончит.",
    wall: "Проведи стену внутри области, рукой или по точкам: снег по её сторонам ляжет отдельными горками. Enter закончит.", level: "Потяни область вверх или вниз: до этой высоты её засыплет снегом.",
    erase: "Проведи по лишним линиям или щёлкни по предмету. Ctrl и колесо меняют размер.", hand: "Тащи картинку. Колесо приближает. С любым инструментом то же делает зажатый пробел.", move: "Тащи картинку и крути колесо: так выбирают, что попадёт на обои." };
  const WIPE_CUPS = "Проведи по лишней стене или щёлкни по области или предмету, чтобы убрать. Ctrl и колесо меняют размер.";
  function cursor() { view.style.cursor = dragging ? "grabbing" : knots && !space ? stroke || mouse && hit(mouse) ? "move" : "default" : tool === "level" && !space ? "ns-resize" : space || tool === "hand" ? "grab" : tool === "move" ? "move" : tool === "erase" ? "none" : "crosshair"; }
  function pick(t) {
    finish(); knots = press = null; tool = t; stroke = null; const own = document.querySelector(`[data-tool=${t}]`).dataset.mode; if (own) mode(own === "cups"); for (const b of document.querySelectorAll("[data-tool]")) b.setAttribute("aria-pressed", b.dataset.tool === t); for (const o of $("options").children) o.hidden = !o.dataset.for.split(" ").includes(t);
    $("hint").textContent = t === "erase" && cups ? WIPE_CUPS : HINTS[t]; cursor(); if (t !== "move" && t !== "hand") $("lines").checked = true; show();
  }

  function mode(on) {
    cups = on; for (const b of document.querySelectorAll("[data-tool][data-mode]")) b.hidden = (b.dataset.mode === "cups") !== on; $("surfaces").setAttribute("aria-pressed", !on); $("cups").setAttribute("aria-pressed", on);
    $("clear").textContent = on ? "Стереть чаши" : "Стереть всё"; $("clear").disabled = !(on ? lines.some(l => l.bowl) : lines.length); $("clear").onclick = () => change(cups ? lines.filter(l => !l.bowl) : []);
  }
  function enter(on) { if (cups === on) return; finish(); const own = document.querySelector(`[data-tool=${tool}]`).dataset.mode; mode(on); pick(own ? on ? "area" : "pen" : tool); }

  view.addEventListener("pointerdown", e => {
    if (!pic || dragging || stroke) return; view.setPointerCapture(e.pointerId); const p = at(e); mouse = p;
    if (e.button === 1 || e.button === 2 || !e.button && (space || tool === "hand")) { dragging = { eye: true, x: e.clientX, y: e.clientY }; cursor(); e.preventDefault(); return; } if (e.button) return;
    if (tool === "move") { dragging = { x: e.clientX, y: e.clientY }; cursor(); return; }
    $("lines").checked = true; // what is being drawn must be seen, also over the snow
    if (later) settle(); const twice = press && e.timeStamp - press.t < 450 && Math.hypot(e.clientX - press.x, e.clientY - press.y) < 6; press = twice ? null : { t: e.timeStamp, x: e.clientX, y: e.clientY };
    if (knots) { handle(p, twice); return; }
    if (twice && !chain?.parts.length) { const l = near(p); if (l) { chain = null; take(l); rebuild(); return; } }
    if (tool === "poly" || chain) { add(p, e); if (chain) chain.keys = e; show(); return; } if (tool === "level") { const b = grip(p); if (!b) { $("hint").textContent = lines.some(l => l.bowl) ? "Нажми внутри области и потяни вверх или вниз." : "Сначала отметь область (A)."; return; } stroke = { p: [p], was: lines, bowl: b, level: b.level, from: p }; show(); return; }
    if (tool === "erase" && cups) { const r = +$("rubber").value / eye.z, b = lines.filter(l => l.front && ShapeMap.inside(toFrame(l.p), ...p)).at(-1) ?? holder(p), wall = lines.some(l => l.bowl && l.walls.some(w => erase(toFrame(w), p, p, r))); stroke = { p: [p], was: lines, only: b && !wall, doomed: new Set(b && !wall ? [b] : []) }; scrape(p, p); show(); return; } // an object lies over the area, so it goes first
    if (tool === "erase") {
      // pressed on an object: it goes, and the lines behind it stay; but first the snow lines on it
      const r = +$("rubber").value / eye.z, under = lines.filter(l => l.front && ShapeMap.inside(toFrame(l.p), ...p)).at(-1), on = under ? new Set(lines.filter(l => above.has(l))) : null, only = under && ![...on].some(l => erase(toFrame(l.p), p, p, r));
      stroke = { p: [p], was: lines, only, on, doomed: new Set(only ? [under] : []) }; wipe(p, p); } else if (loose()) stroke = { p: [p], from: p, was: lines, click: true }; else { const pin = e.altKey ? null : tail(p), from = pin ?? p; stroke = { p: [from], from, pin, was: lines, straight: tool === "line" }; } show();
  });
  view.addEventListener("pointermove", e => {
    if (!pic) return; mouse = at(e); if (chain) chain.keys = e; ctrl = e.ctrlKey;
    if (dragging) {
      const dx = e.clientX - dragging.x, dy = e.clientY - dragging.y; dragging.x = e.clientX; dragging.y = e.clientY;
      if (dragging.eye) { eye.x += dx; eye.y += dy; fitted = false; } else { const s = scale() * eye.z; cx -= dx / s; cy -= dy / s; frameChanged(); }
    } else if (stroke) { if (stroke.click && Math.hypot(mouse[0] - stroke.from[0], mouse[1] - stroke.from[1]) * eye.z > 5) stroke.click = false; for (const q of e.getCoalescedEvents?.()?.length ? e.getCoalescedEvents() : [e]) {
      const p = at(q); if (stroke.moved) tug(p, e); else if (stroke.bowl) raise(drop(stroke.bowl.level) + p[1] - stroke.from[1]); else if (tool === "erase") { (cups ? scrape : wipe)(stroke.p.at(-1), p); stroke.p = [p]; } else if (tool === "line" || e.shiftKey && !loose()) { stroke.p = [stroke.from, tool === "line" && e.shiftKey ? level(stroke.from, p) : p]; stroke.straight = true; stroke.live = null; }
      else { if (stroke.straight) { stroke.straight = false; stroke.p = [stroke.from]; } follow(p, e.altKey); }
    } } else if (knots) cursor();
    show();
  });
  /** The pencil is pulled by the cursor on a short string: a trembling hand moves only the string. */
  function follow(p, free, all) {
    const last = stroke.p.at(-1), d = Math.hypot(p[0] - last[0], p[1] - last[1]), slack = all ? 0 : $("smooth").value * 0.35 / eye.z; if ((d - slack) * eye.z < 1.5) return;
    const t = 1 - slack / d; stroke.p.push([last[0] + (p[0] - last[0]) * t, last[1] + (p[1] - last[1]) * t, free]); stroke.live = null;
  }
  function wipe(a, b) { if (stroke.only) return; const r = +$("rubber").value / eye.z; let hit = false; for (const l of touched(b, r)) stroke.doomed.add(l); const next = lines.flatMap(l => { if (closed(l) || stroke.on && !stroke.on.has(l)) return [l]; const parts = erase(toFrame(l.p), a, b, r); if (!parts) return [l]; hit = true; return parts.map(p => { const q = { p: toPicture(p), auto: l.auto }; stroke.on?.add(q); return q; }); }); if (hit) lines = next; }
  function up(e) {
    const s = stroke; stroke = null; if (dragging) { dragging = null; cursor(); if (later) settle(); } if (!s) return;
    if (e.type === "pointercancel") { lines = s.was; rebuild(); return; }
    if (s.moved) { if (s.draft) reshape(s.draft); cursor(); show(); return; }
    if (s.bowl) { if (Math.abs(s.level - s.bowl.level) > 0.5) change(lines.map(l => l === s.bowl ? { ...l, level: s.level } : l)); else show(); return; }
    if (cups && tool === "erase" && lines.every((l, i) => l === s.was[i])) lines = s.was;
    if (tool === "erase") { if (lines === s.was && s.doomed.size) lines = lines.filter(l => !s.doomed.has(l)); /* a stroke that took lines spares the objects under them */ if (lines !== s.was) { const next = lines; lines = s.was; change(next); } return; }
    if (!s.straight) { stroke = s; follow(at(e), e.altKey, true); stroke = null; }
    if (loose()) { if (s.click) { add(s.from, e); if (chain) chain.keys = e; show(); } else if (tool === "wall") partition(outline(s)); else enclose(outline(s)); return; }
    const fresh = tidy(s); if (!fresh.length) { show(); return; } const old = without(lines, fresh); change(e.altKey ? old.concat(fresh.map(p => ({ p: toPicture(p) }))) : weld(old, fresh));
  }
  view.addEventListener("pointerup", up); view.addEventListener("pointercancel", up); view.addEventListener("pointerleave", () => { mouse = null; show(); }); view.addEventListener("contextmenu", e => e.preventDefault());
  view.addEventListener("wheel", e => {
    if (!pic) return; e.preventDefault();
    const size = ctrl && { erase: "rubber", pen: "magnet", front: "magnet", area: "magnet", wall: "magnet" }[tool]; if (size) { $(size).value = +$(size).value - Math.sign(e.deltaY) * 5; if (stroke) stroke.live = null; show(); return; } // ctrl: the key itself; a pinch on a touchpad only pretends
    const f = Math.exp(-clamp(e.deltaY * (e.deltaMode ? 30 : 1), -240, 240) * 0.0016), p = at(e);
    if (tool === "move") { const [ax, ay] = toPicture([p])[0]; setZoom(zoom * f); const s = scale(); cx = ax - (p[0] - W / 2) / s; cy = ay - (p[1] - H / 2) / s; frameChanged(); return; }
    zoomed(eye.z * f, p);
  }, { passive: false });
  function setZoom(z) { zoom = clamp(z, 1, 5); $("zoom").value = Math.log(zoom) / Math.log(5) * 100; }

  const KEYS = { KeyB: "pen", KeyL: "line", KeyU: "line", KeyP: "poly", KeyO: "front", KeyA: "area", KeyW: "wall", KeyT: "level", KeyE: "erase", KeyH: "hand", KeyC: "move", KeyV: "move" }; // by place, not by letter: they work in any keyboard layout
  addEventListener("keydown", e => {
    if ($("help").open) return; const key = e.code, cmd = e.ctrlKey || e.metaKey; if (key.startsWith("Control") && !ctrl) { ctrl = true; show(); }
    if (cmd && key === "KeyO") { e.preventDefault(); $("file").click(); return; }
    if (!pic || e.target.matches("input[type=number], select")) return;
    const near = { Equal: 1.25, NumpadAdd: 1.25, Minus: 0.8, NumpadSubtract: 0.8 }[key];
    if (near) { e.preventDefault(); zoomed(eye.z * near); return; }
    if (key === "Digit0" || key === "Numpad0") { e.preventDefault(); fit(); return; }
    if (cmd) { if (key === "KeyS") { e.preventDefault(); if (!$("save").disabled) save(); } else if (key === "KeyZ") { e.preventDefault(); if (chain && !e.shiftKey) shorter(); else if (!stroke) e.shiftKey ? redo() : undo(); } else if (key === "KeyY") { e.preventDefault(); if (!stroke) redo(); } return; }
    if (key === "AltLeft" || key === "AltRight") { e.preventDefault(); return; } if (e.altKey) return; // Alt alone would open the menu of the browser
    if (key === "Space" && (e.target === document.body || e.target === view)) { e.preventDefault(); if (!stroke && !space) { space = true; cursor(); show(); } return; }
    if (knots && !stroke && ["Enter", "NumpadEnter", "Escape", "Backspace", "Delete"].includes(key)) { e.preventDefault(); if (key === "Backspace" || key === "Delete") unknot(); else leave(); return; }
    if (chain && ["Enter", "NumpadEnter", "Escape", "Backspace"].includes(key)) { e.preventDefault(); if (key === "Escape") { chain = null; show(); } else if (key === "Backspace") shorter(); else finish(); return; }
    if (key === "Escape" && stroke) { lines = stroke.was; stroke = null; rebuild(); } if (stroke || dragging || e.repeat && !key.startsWith("Bracket")) return;
    if (KEYS[key]) pick(KEYS[key]); else if (key === "Digit1" || key === "Numpad1") zoomed(1 / ratio()); else if (key === "KeyF") search(); else if (key === "KeyS") $("snow").click(); else if (key === "KeyM" && (tool === "poly" || loose())) $("hold").click(); else if (key === "KeyQ") enter(!cups); else if (key === "Backslash") $("fold").click(); else if (key === "Slash" && e.shiftKey || key === "F1") { e.preventDefault(); $("help").showModal(); }
    else if (key === "BracketLeft" || key === "BracketRight") { $("rubber").value = +$("rubber").value + (key === "BracketLeft" ? -8 : 8); show(); }
  });
  addEventListener("keyup", e => { if (e.code.startsWith("Control")) { ctrl = false; show(); } if (e.code === "Space" && space) { space = false; cursor(); show(); } if (e.code.startsWith("Alt") && pic) e.preventDefault(); });
  addEventListener("blur", () => { space = ctrl = false; cursor(); });
  // a button clicked with the mouse must not keep the keyboard: the space bar would press it again
  addEventListener("pointerup", e => { if (e.target.closest?.("button, input[type=range], input[type=checkbox], label")) setTimeout(() => document.activeElement?.matches("button, input[type=range], input[type=checkbox]") && !$("help").open && document.activeElement.blur()); });

  // ---------- opening ----------
  async function open(file) {
    try {
      if (!file) return; const bytes = file.size < 2e8 ? new Uint8Array(await file.arrayBuffer()) : null, next = await createImageBitmap(file); if (!next.width || !next.height) throw 0;
      begin(next, file.name.replace(/\.[^.]*$/, "")); const old = bytes && await ShapeMap.read(bytes); if (!old || pic !== next) return;
      // made here or by PRG: its edges become lines again
      resize(old.w, old.h); listSizes(); const things = ShapeMap.objects(old).map(p => ({ p: toPicture(Contours.simple([...p, p[0]], 0.75).slice(0, -1)), front: true })); lines = ShapeMap.trace(old, true).filter(l => l.y.length > 24 && old.kinds[l.id - 1] !== ShapeMap.FRONT).map(l => ({ p: toPicture(Contours.simple(l.y.map((y, i) => [l.x + i + 0.5, y]), 0.3)) })).concat(things, (old.bowls ?? []).map(b => ({ p: toPicture(b.area), bowl: true, level: lift(b.level), walls: b.walls.map(toPicture) }))); past = []; rebuild();
      $("found").hidden = false; $("found").textContent = "В этой картинке уже есть карта поверхностей, показываю её. Можно поправить и скачать заново.";
    } catch { alert("Не получилось открыть этот файл. Нужна картинка: JPG, PNG или WebP."); }
  }
  function begin(picture, title) {
    chain = null; pic = picture; name = title; cx = pic.width / 2; cy = pic.height / 2; setZoom(1); lines = []; past = []; ahead = []; growing = 0; grown = 1; stroke = dragging = null; document.body.className = "";
    for (const id of ["found", "saved"]) $(id).hidden = true; $("how").open = $("snow").checked = false; $("lines").checked = true; const [w, h] = here(); W = w; H = h; listSizes(); settle(); pick("pen"); requestAnimationFrame(fit);
  }

  // ---------- monitor ----------
  function here() { // screen.width counts in CSS pixels; rounding may be a pixel off, and page zoom spoils devicePixelRatio
    const w = screen.width * ratio(), h = screen.height * ratio(), known = SIZES.concat([[1280, 720], [1280, 1024], [1440, 900], [1600, 900], [1680, 1050], [5120, 1440], [5120, 2880], [2880, 1800], [3200, 2000]]);
    for (const [a, b] of known) for (const [x, y] of [[a, b], [b, a]]) if (Math.abs(w - x) < 4 && Math.abs(h - y) < 4) return [x, y]; return [clamp(Math.round(w), 320, 7680), clamp(Math.round(h), 240, 4320)];
  }
  function listSizes() {
    const mine = here(), all = SIZES.slice(); if (!all.some(s => s[0] === mine[0] && s[1] === mine[1])) all.unshift(mine);
    $("size").replaceChildren(...all.map(([w, h]) => new Option(`${w} × ${h}` + (w === mine[0] && h === mine[1] ? " (этот экран)" : ""), `${w}x${h}`)), new Option("Другое…", "own"));
    const now = `${W}x${H}`, listed = all.some(s => s.join("x") === now); $("size").value = listed ? now : "own"; $("own").hidden = listed; $("wide").value = W; $("high").value = H;
    $("screen").textContent = "Должно точно совпасть с разрешением монитора: Параметры → Дисплей. Для другого монитора сделай отдельный файл.";
  }
  $("size").onchange = () => { const v = $("size").value; $("own").hidden = v !== "own"; if (v !== "own") { const [w, h] = v.split("x").map(Number); $("wide").value = w; $("high").value = h; resize(w, h); } };
  $("wide").onchange = $("high").onchange = () => { for (const q of [$("wide"), $("high")]) q.value = clamp(Math.round(+q.value) || +q.min, +q.min, +q.max); resize(+$("wide").value, +$("high").value); };
  $("zoom").oninput = () => { zoom = 5 ** ($("zoom").value / 100); frameChanged(); };

  // ---------- saving ----------
  async function save() {
    finish(); const b = $("save"), note = $("saved"); b.disabled = true; b.textContent = "Готовлю…"; note.hidden = true;
    try {
      if (later) settle(); await new Promise(r => setTimeout(r, 30)); const png = await ShapeMap.png(frame); const parts = ShapeMap.insert(png, await ShapeMap.encode(map.ids, W, H, map.kinds, map.bowls)), file = new Blob(parts, { type: "image/png" });
      const back = await ShapeMap.read(new Uint8Array(await file.arrayBuffer())); if (!back || back.w !== W || back.h !== H || back.ids.some((v, i) => v !== map.ids[i]) || map.bowls.length && back.bowls?.length !== map.bowls.length) throw 0; // read it again before giving it away
      const a = document.createElement("a"), title = `${name || "обои"}-снег-${W}x${H}.png`; a.href = URL.createObjectURL(file); a.download = title; a.click(); setTimeout(() => URL.revokeObjectURL(a.href), 60000); window.lastSaved = file;
      note.textContent = `Готово: ${title}. Он только для монитора ${W}×${H}.`; $("how").open = true; setTimeout(() => note.scrollIntoView({ block: "nearest" }));
    } catch { note.textContent = "Не вышло собрать файл. Возможно, браузеру не хватило памяти: закрой лишние вкладки и попробуй ещё раз."; }
    if (folded()) $("hint").textContent = note.textContent; note.hidden = false; b.disabled = !scene.length; b.textContent = "Скачать обои";
  }

  // ---------- buttons ----------
  function folded() { return document.body.classList.contains("folded"); }
  $("open").onclick = $("other").onclick = () => $("file").click(); $("file").onchange = () => { open($("file").files[0]); $("file").value = ""; };
  for (const b of [$("surfaces"), $("cups")]) b.onclick = () => enter(b.id === "cups");
  $("yard").onclick = () => { const [w, h] = here(); begin(Yard.yard(w, h), "двор"); pick("area"); };
  $("sample").onclick = () => { const [w, h] = here(); begin(Snow.village(w, h), "деревня"); search(); };
  $("find").onclick = search; $("more").onchange = () => { if (!$("found").hidden) search(); }; $("undo").onclick = () => chain ? shorter() : undo(); $("redo").onclick = redo; $("hold").onchange = show; $("fold").onclick = () => { const f = document.body.classList.toggle("folded"), b = $("fold"); b.setAttribute("aria-expanded", !f); b.title = b.ariaLabel = (f ? "Показать" : "Свернуть") + " панель (\\)"; }; $("save").onclick = save; $("fit").onclick = fit; $("rubber").oninput = $("lines").onchange = show; $("hundred").onclick = () => zoomed(1 / ratio()); $("closer").onclick = () => zoomed(eye.z * 1.25); $("farther").onclick = () => zoomed(eye.z * 0.8); $("keys").onclick = () => $("help").showModal();
  for (const b of document.querySelectorAll("[data-tool]")) b.onclick = () => pick(b.dataset.tool);
  let shown = true; // were the lines shown before the snow
  $("snow").onchange = () => { if ($("snow").checked) { shown = $("lines").checked; $("lines").checked = false; growing = still ? 0 : performance.now(); grown = still ? 1 : 0; Snow.paint(snow, map, scene, grown); } else { growing = 0; $("lines").checked ||= shown; } show(); };
  let over = 0; const files = e => e.dataTransfer?.types.includes("Files");
  addEventListener("dragenter", e => { if (files(e)) { over++; $("drop").hidden = false; } }); addEventListener("dragleave", e => { if (files(e) && --over <= 0) { over = 0; $("drop").hidden = true; } });
  addEventListener("dragover", e => { if (files(e)) e.preventDefault(); }); addEventListener("drop", e => { if (!files(e)) return; e.preventDefault(); over = 0; $("drop").hidden = true; open(e.dataTransfer.files[0]); });
  addEventListener("paste", e => { const f = [...e.clipboardData?.files ?? []].find(q => q.type.startsWith("image/")); if (f) open(f); });
  addEventListener("beforeunload", e => { if (past.length && $("saved").hidden) e.preventDefault(); });
  let room = [0, 0]; new ResizeObserver(() => { const now = [view.clientWidth, view.clientHeight], [w, h] = room; if (now[0] === w && now[1] === h) return; room = now; if (fitted) fit(); else { eye.x += (now[0] - w) / 2; eye.y += (now[1] - h) / 2; show(); } }).observe(view);

  // the first screen shows the page's own work
  frame = Snow.village(W, H); map = ShapeMap.fromLines(Contours.find(Contours.analyse(frame), 3).lines, W, H); scene = ShapeMap.scene(map); growing = still ? 0 : performance.now(); if (still) Snow.paint(snow, map, scene, 1); fit();
}
