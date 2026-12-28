"use strict";
{
  const $ = id => document.getElementById(id), clamp = (v, a, b) => Math.min(b, Math.max(a, v)), still = matchMedia("(prefers-reduced-motion: reduce)").matches;
  const view = $("view"), g = view.getContext("2d"), SIZES = [[1366, 768], [1920, 1080], [1920, 1200], [2560, 1080], [2560, 1440], [2560, 1600], [3440, 1440], [3840, 2160]];
  const canvas = (w, h) => Object.assign(document.createElement("canvas"), { width: w, height: h });

  // The picture, the frame cut out of it, and the lines. Lines are kept in pixels of the original picture, so they stay on it when the frame moves.
  let pic = null, name = "", W = 1920, H = 1080, cx = 0, cy = 0, zoom = 1, lines = [], past = [], ahead = [];
  let frame = canvas(1, 1), contours = null, map = null, scene = [], bare = [], tool = "pen", stroke = null, mouse = null, dragging = null;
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
  let later = 0; function frameChanged() { keepInside(); show(); clearTimeout(later); later = setTimeout(settle, 160); } // the exact frame is cut once the hand rests
  function settle() { clearTimeout(later); later = 0; cut(); rebuild(); }

  function resize(w, h, keepEye) { W = w; H = h; if (!pic) return; settle(); if (!keepEye) fit(); }

  // ---------- lines ----------
  function rebuild() {
    map = ShapeMap.fromLines(lines.map(l => toFrame(l.p)), W, H); scene = ShapeMap.scene(map);
    const holds = new Uint8Array(256); for (const l of scene) holds[l.id] = 1; bare = map.kinds.map((_, i) => !holds[i + 1]);
    const n = scene.length, idle = bare.filter(Boolean).length; // a line may cross itself or the border, so ledges are counted, not lines
    $("count").textContent = !lines.length ? "Пока ни одной линии." : !n ? "В кадре снегу пока не на что лечь." : `Снег ляжет на ${n} ${plural(n, "поверхность", "поверхности", "поверхностей")}.` + (idle ? " Пунктирные линии останутся голыми: они слишком крутые или короткие." : "");
    $("undo").disabled = !past.length; $("redo").disabled = !ahead.length; $("clear").disabled = !lines.length; $("save").disabled = !n;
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
      const f = toFrame(l.p); let parts = [], now = [], cutOff = false;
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
  /** Splits a stroke where it turns back, takes the tremble out and lets it stick to the picture. */
  function tidy(p) {
    const res = [], straight = p.length === 2;
    for (const r of ShapeMap.runs(p, W, H)) {
      const y = [...r.y].map((v, i, all) => v === v ? v : clamp(p[0][1], 1, H - 1)); if (y.length < 8) continue;
      let l = Contours.simple(Contours.soft(y, straight ? 0 : 7).map((v, i) => [r.x + i + 0.5, v]), 0.4); if (!straight && $("stick").checked) l = Contours.snap(look(), l, clamp(12 / eye.z, 5, 32)); res.push(l);
    }
    return res;
  }

  function search() {
    if (later) settle(); const found = Contours.find(look(), +$("more").value), own = lines.filter(l => !l.auto), fresh = found.lines, note = $("found"), n = fresh.length;
    // what the user drew stays, and wins where both follow the same edge
    let auto = fresh.map(p => ({ p: toPicture(p), auto: true })); if (own.length) auto = without(auto, own.map(l => toFrame(l.p)));
    if (auto.length || lines.length !== own.length) change(own.concat(auto));
    note.hidden = false;
    if (found.busy && n < 6) note.textContent = n ? `Картинка слишком пёстрая: много мелких деталей, уверенно нашлось только ${n}. Дорисуй остальное карандашом.` : "Картинка слишком пёстрая: в траве, листве и толпе ровных краёв не разобрать. Проведи линии карандашом, где хочется снега.";
    else if (!n) note.textContent = "Чётких краёв не нашлось. Сдвинь ползунок к «побольше» или проведи линии карандашом.";
    else note.textContent = `Нашлось: ${n}.` + (found.busy ? " Картинка пёстрая, поэтому часть может быть мимо." : "") + " Лишнее убери ластиком, недостающее дорисуй.";
  }

  // ---------- stage ----------
  const ratio = () => devicePixelRatio || 1;
  function fit() { const w = view.clientWidth, h = view.clientHeight, pad = pic ? 22 : 0; eye.z = pic ? Math.min((w - pad * 2) / W, (h - pad * 2) / H) : Math.max(w / W, h / H); eye.x = (w - W * eye.z) / 2; eye.y = pic ? (h - H * eye.z) / 2 : h - H * eye.z; show(); }
  const at = e => { const b = view.getBoundingClientRect(); return [(e.clientX - b.left - eye.x) / eye.z, (e.clientY - b.top - eye.y) / eye.z]; };
  let asked = 0; function show() { asked ||= requestAnimationFrame(draw); }

  function draw(now) {
    asked = 0; const r = ratio(), w = Math.round(view.clientWidth * r), h = Math.round(view.clientHeight * r); if (view.width !== w || view.height !== h) { view.width = w; view.height = h; }
    g.setTransform(1, 0, 0, 1, 0, 0); g.clearRect(0, 0, w, h); g.setTransform(eye.z * r, 0, 0, eye.z * r, eye.x * r, eye.y * r); g.imageSmoothingEnabled = eye.z * r < 2; g.imageSmoothingQuality = "high";
    if (later) { const [ox, oy] = origin(), s = scale(); g.fillRect(0, 0, W, H); g.drawImage(pic, ox, oy, W / s, H / s, 0, 0, W, H); } else g.drawImage(frame, 0, 0);
    g.save(); g.beginPath(); g.rect(0, 0, W, H); g.clip(); const winter = !pic || $("snow").checked;
    if (winter && !later) {
      if (growing) { grown = clamp((now - growing) / 2600, 0, 1); if (grown >= 1) growing = 0; Snow.paint(snow, map, scene, grown); }
      g.drawImage(snow, 0, 0); if (!still) fall(now);
    }
    if (pic && $("lines").checked) overlay(); g.restore();
    if (stroke && stroke.p.length > 1) path([stroke.p], "#ff4b33", false);
    if (mouse && tool === "erase") { g.beginPath(); g.arc(...mouse, +$("rubber").value / eye.z, 0, 7); g.lineWidth = 3 / eye.z; g.strokeStyle = "#0009"; g.stroke(); g.lineWidth = 1.5 / eye.z; g.strokeStyle = "#fff"; g.stroke(); }
    if (winter && !still && !document.hidden || growing) show();
  }

  function path(list, color, dashed) {
    g.beginPath(); for (const l of list) l.forEach(([x, y], i) => i ? g.lineTo(x, y) : g.moveTo(x, y)); g.lineJoin = g.lineCap = "round"; g.setLineDash(dashed ? [7 / eye.z, 6 / eye.z] : []);
    g.lineWidth = 5 / eye.z; g.strokeStyle = dashed ? "#0008" : "#fff"; g.stroke(); g.lineWidth = 2.4 / eye.z; g.strokeStyle = color; g.stroke(); g.setLineDash([]);
  }
  function overlay() {
    const good = [], idle = []; if (later) good.push(...lines.map(l => toFrame(l.p)));
    else for (const l of lines.map(l => toFrame(l.p))) (holding(l) ? good : idle).push(l);
    path(good, "#ff4b33", false); path(idle, "#ffd0c8", true);
  }
  /** Does any snow lie along this line? */
  function holding(l) { for (const r of ShapeMap.runs(l, W, H)) for (let i = 2; i < r.y.length; i += 6) { const y = r.y[i]; if (y === y) { const id = map.ids[y * W + r.x + i]; if (id && !bare[id - 1]) return true; } } return false; }

  let before = 0;
  function fall(now) {
    const dt = Math.min(0.05, (now - before) / 1000); before = now; const many = Math.round(W * H / 11000), k = H / 1080; while (flakes.length < many) flakes.push({ x: Math.random() * W, y: Math.random() * H, r: (0.9 + Math.random() ** 3 * 3) * k, q: Math.random() * 7 }); flakes.length = Math.min(flakes.length, many);
    g.fillStyle = "#fff"; for (const big of [false, true]) { g.globalAlpha = big ? 0.9 : 0.55; g.beginPath(); for (const f of flakes) { if (f.r > 2 * k !== big) continue; f.y += (30 * k + f.r * 24) * dt; f.x += Math.sin(now / 1300 + f.q) * 14 * k * dt; if (f.y > H + 5) { f.y = -5; f.x = Math.random() * W; } g.moveTo(f.x + f.r, f.y); g.arc(f.x, f.y, f.r, 0, 7); } g.fill(); } g.globalAlpha = 1;
  }

  // ---------- mouse ----------
  const HINTS = { pen: "Веди вдоль верхнего края, примерно: линия сама ляжет на контур. Колесо приближает, правая кнопка двигает.", line: "Протяни прямую от края до края.", erase: "Проведи по лишним линиям. Размер: клавиши [ и ].", move: "Тащи картинку, колесо меняет масштаб в кадре." };
  function pick(t) { tool = t; stroke = null; for (const b of $("tools").children) { b.setAttribute("role", "radio"); b.setAttribute("aria-checked", b.dataset.tool === t); } $("hint").textContent = HINTS[t]; view.style.cursor = t === "move" ? "grab" : t === "erase" ? "none" : "crosshair"; if (t !== "move") $("lines").checked = true; show(); }

  view.addEventListener("pointerdown", e => {
    if (!pic || dragging || stroke) return; view.setPointerCapture(e.pointerId); const p = at(e); $("hint").textContent = "";
    if (e.button === 1 || e.button === 2) { dragging = { eye: true, x: e.clientX, y: e.clientY }; e.preventDefault(); return; } if (e.button) return;
    if (tool === "move") { dragging = { x: e.clientX, y: e.clientY }; view.style.cursor = "grabbing"; return; }
    if (later) settle(); stroke = { p: [p], from: p, was: lines }; if (tool === "erase") wipe(p, p); show();
  });
  view.addEventListener("pointermove", e => {
    if (!pic) return; mouse = at(e);
    if (dragging) {
      const dx = e.clientX - dragging.x, dy = e.clientY - dragging.y; dragging.x = e.clientX; dragging.y = e.clientY;
      if (dragging.eye) { eye.x += dx; eye.y += dy; } else { const s = scale() * eye.z; cx -= dx / s; cy -= dy / s; frameChanged(); }
    } else if (stroke) for (const q of e.getCoalescedEvents?.()?.length ? e.getCoalescedEvents() : [e]) {
      const p = at(q), last = stroke.p.at(-1);
      if (tool === "erase") { wipe(last, p); stroke.p = [p]; } else if (tool === "line" || e.shiftKey) stroke.p = [stroke.from, p]; else if (Math.hypot(p[0] - last[0], p[1] - last[1]) * eye.z >= 1.5) stroke.p.push(p);
    }
    show();
  });
  function wipe(a, b) { const r = +$("rubber").value / eye.z; let hit = false; const next = lines.flatMap(l => { const parts = erase(toFrame(l.p), a, b, r); if (!parts) return [l]; hit = true; return parts.map(p => ({ p: toPicture(p), auto: l.auto })); }); if (hit) lines = next; }
  function up(e) {
    const s = stroke; stroke = null; if (dragging) { dragging = null; view.style.cursor = tool === "move" ? "grab" : view.style.cursor; if (later) settle(); } if (!s) return;
    if (e.type === "pointercancel") { lines = s.was; rebuild(); return; }
    if (tool === "erase") { if (lines !== s.was) { const next = lines; lines = s.was; change(next); } return; }
    const fresh = tidy(s.p); if (fresh.length) change(without(lines, fresh).concat(fresh.map(p => ({ p: toPicture(p) })))); else show();
  }
  view.addEventListener("pointerup", up); view.addEventListener("pointercancel", up); view.addEventListener("pointerleave", () => { mouse = null; show(); }); view.addEventListener("contextmenu", e => e.preventDefault());
  view.addEventListener("wheel", e => {
    if (!pic) return; e.preventDefault(); const f = Math.exp(-clamp(e.deltaY * (e.deltaMode ? 30 : 1), -240, 240) * 0.0016), p = at(e);
    if (tool === "move") { const [ax, ay] = toPicture([p])[0]; setZoom(zoom * f); const s = scale(); cx = ax - (p[0] - W / 2) / s; cy = ay - (p[1] - H / 2) / s; frameChanged(); return; }
    const z = clamp(eye.z * f, 0.1, 12); eye.x += p[0] * (eye.z - z); eye.y += p[1] * (eye.z - z); eye.z = z; show();
  }, { passive: false });
  function setZoom(z) { zoom = clamp(z, 1, 5); $("zoom").value = Math.log(zoom) / Math.log(5) * 100; }

  addEventListener("keydown", e => {
    if (!pic || e.target.matches("input[type=number], select")) return; const key = e.code;
    if (e.ctrlKey || e.metaKey) { if (key === "KeyZ") { e.preventDefault(); if (!stroke) e.shiftKey ? redo() : undo(); } else if (key === "KeyY") { e.preventDefault(); if (!stroke) redo(); } return; } if (e.altKey) return;
    if (key === "Escape" && stroke) { lines = stroke.was; stroke = null; rebuild(); } const t = { KeyB: "pen", KeyL: "line", KeyE: "erase", KeyV: "move" }[key]; if (t && !stroke) pick(t);
    if (key === "BracketLeft" || key === "BracketRight") { $("rubber").value = +$("rubber").value + (key === "BracketLeft" ? -8 : 8); show(); }
  });

  // ---------- opening ----------
  async function open(file) {
    try {
      if (!file) return; const bytes = file.size < 2e8 ? new Uint8Array(await file.arrayBuffer()) : null, next = await createImageBitmap(file); if (!next.width || !next.height) throw 0;
      begin(next, file.name.replace(/\.[^.]*$/, "")); const old = bytes && await ShapeMap.read(bytes); if (!old || pic !== next) return;
      // made here or by PRG: its edges become lines again
      resize(old.w, old.h); listSizes(); lines = ShapeMap.trace(old).filter(l => l.y.length > 24).map(l => ({ p: toPicture(Contours.simple(l.y.map((y, i) => [l.x + i + 0.5, y]), 0.3)) })); past = []; rebuild();
      $("found").hidden = false; $("found").textContent = "В этой картинке уже есть карта поверхностей, показываю её. Можно поправить и скачать заново.";
    } catch { alert("Не получилось открыть этот файл. Нужна картинка: JPG, PNG или WebP."); }
  }
  function begin(picture, title) {
    pic = picture; name = title; cx = pic.width / 2; cy = pic.height / 2; setZoom(1); lines = []; past = []; ahead = []; growing = 0; grown = 1; stroke = dragging = null; document.body.className = "";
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
    const b = $("save"), note = $("saved"); b.disabled = true; b.textContent = "Готовлю…"; note.hidden = true;
    try {
      if (later) settle(); await new Promise(r => setTimeout(r, 30)); const png = await ShapeMap.png(frame); const parts = ShapeMap.insert(png, await ShapeMap.encode(map.ids, W, H, map.kinds)), file = new Blob(parts, { type: "image/png" });
      const back = await ShapeMap.read(new Uint8Array(await file.arrayBuffer())); if (!back || back.w !== W || back.h !== H || back.ids.some((v, i) => v !== map.ids[i])) throw 0; // read it again before giving it away
      const a = document.createElement("a"), title = `${name || "обои"}-снег-${W}x${H}.png`; a.href = URL.createObjectURL(file); a.download = title; a.click(); setTimeout(() => URL.revokeObjectURL(a.href), 60000); window.lastSaved = file;
      note.textContent = `Готово: ${title}. Он только для монитора ${W}×${H}.`; $("how").open = true;
    } catch { note.textContent = "Не вышло собрать файл. Возможно, браузеру не хватило памяти: закрой лишние вкладки и попробуй ещё раз."; }
    note.hidden = false; b.disabled = !scene.length; b.textContent = "Скачать обои";
  }

  // ---------- buttons ----------
  $("open").onclick = $("other").onclick = () => $("file").click(); $("file").onchange = () => { open($("file").files[0]); $("file").value = ""; };
  $("sample").onclick = () => { const [w, h] = here(); begin(Snow.village(w, h), "деревня"); search(); };
  $("find").onclick = search; $("more").onchange = () => { if (!$("found").hidden) search(); }; $("undo").onclick = undo; $("redo").onclick = redo; $("clear").onclick = () => change([]); $("save").onclick = save; $("fit").onclick = fit; $("rubber").oninput = () => pick("erase"); $("lines").onchange = show;
  $("tools").onclick = e => { if (e.target.dataset.tool) pick(e.target.dataset.tool); };
  $("snow").onchange = () => { if ($("snow").checked) { $("lines").checked = false; growing = still ? 0 : performance.now(); grown = still ? 1 : 0; Snow.paint(snow, map, scene, grown); } else growing = 0; show(); };
  let over = 0; const files = e => e.dataTransfer?.types.includes("Files");
  addEventListener("dragenter", e => { if (files(e)) { over++; $("drop").hidden = false; } }); addEventListener("dragleave", e => { if (files(e) && --over <= 0) { over = 0; $("drop").hidden = true; } });
  addEventListener("dragover", e => { if (files(e)) e.preventDefault(); }); addEventListener("drop", e => { if (!files(e)) return; e.preventDefault(); over = 0; $("drop").hidden = true; open(e.dataTransfer.files[0]); });
  addEventListener("paste", e => { const f = [...e.clipboardData?.files ?? []].find(q => q.type.startsWith("image/")); if (f) open(f); });
  addEventListener("beforeunload", e => { if (past.length && $("saved").hidden) e.preventDefault(); });
  let wide = 0; new ResizeObserver(() => { const w = view.clientWidth + view.clientHeight * 1e5; if (w !== wide) { wide = w; fit(); } }).observe(view);

  // the first screen shows the page's own work
  frame = Snow.village(W, H); map = ShapeMap.fromLines(Contours.find(Contours.analyse(frame), 3).lines, W, H); scene = ShapeMap.scene(map); growing = still ? 0 : performance.now(); if (still) Snow.paint(snow, map, scene, 1); fit();
}
