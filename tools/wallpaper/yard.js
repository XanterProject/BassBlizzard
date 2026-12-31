"use strict";
// The second example picture: a clockmaker's yard at night, full of things that snow can fill like a cup.
const Yard = (() => {
  /** An opaque canvas of the given size. The things stand around the middle, the sides are only landscape. */
  function yard(w, h) {
    const c = document.createElement("canvas"); c.width = w; c.height = h; const g = c.getContext("2d"), s = Math.min(h / 1080, w / 1900), cx = w / 2, by = h - 1080 * s; let seed = 11; const R = () => (seed = seed * 16807 % 2147483647) / 2147483647;
    const X = x => cx + x * s, Y = y => by + y * s;
    const fade = (y0, y1, a, b) => { const f = g.createLinearGradient(0, Y(y0), 0, Y(y1)); f.addColorStop(0, a); f.addColorStop(1, b); return f; };
    const shape = (color, draw, rule = "nonzero") => { g.beginPath(); draw(); g.closePath(); g.fillStyle = color; g.fill(rule); };
    const box = (x, y, W, H, color) => { g.fillStyle = color; g.fillRect(X(x), Y(y), W * s, H * s); };
    const ring = (x, y, r) => { g.moveTo(X(x) + r * s, Y(y)); g.arc(X(x), Y(y), r * s, 0, Math.PI * 2); };
    const line = (color, wide, draw) => { g.beginPath(); draw(); g.strokeStyle = color; g.lineWidth = wide * s; g.lineCap = "round"; g.lineJoin = "round"; g.stroke(); };

    // sky, stars, hills
    const sky = g.createLinearGradient(0, 0, 0, h); sky.addColorStop(0, "#0f2433"); sky.addColorStop(0.7, "#3d6a78"); sky.addColorStop(1, "#88a69a"); g.fillStyle = sky; g.fillRect(0, 0, w, h);
    g.fillStyle = "#fff"; for (let i = 0; i < 120; i++) { g.globalAlpha = 0.2 + 0.5 * R(); const r = (0.8 + R()) * s; g.fillRect(R() * w, R() * h * 0.45, r * 1.5, r * 1.5); } g.globalAlpha = 1;
    const hill = (y, tall, size, phase, a, b) => shape(fade(y - tall, y + 260, a, b), () => { g.moveTo(0, h); for (let x = 0; x <= w + 4; x += 4) g.lineTo(x, Y(y - tall * Math.sin((x - cx) / s / size + phase))); g.lineTo(w, h); });
    hill(760, 60, 340, 0.6, "#2f5663", "#3b6a70"); hill(850, 34, 250, 2.4, "#234450", "#2a505a");

    // the moon lies on its back like a bowl
    shape("#ffe3a6", () => { g.arc(X(90), Y(190), 118 * s, Math.PI * 0.02, Math.PI * 0.98); g.quadraticCurveTo(X(90), Y(330), X(90) + 118 * s, Y(197)); });

    hill(972, 10, 300, 1, "#14292f", "#0e1d22");

    // a brass gear with a round hole
    const tooth = Math.PI * 2 / 16;
    shape(fade(330, 980, "#e0a04a", "#8f5426"), () => {
      for (let i = 0; i < 16; i++) for (const [q, r] of [[0, 268], [0.2, 268], [0.3, 318], [0.7, 318], [0.8, 268]]) { const a = (i + q) * tooth; g.lineTo(X(-520 + r * Math.cos(a)), Y(672 + r * Math.sin(a))); } g.closePath(); ring(-520, 672, 178);
    }, "evenodd");
    line("#f3c27a", 5, () => ring(-520, 672, 232)); for (let i = 0; i < 8; i++) shape("#6f3f1d", () => ring(-520 + 206 * Math.cos((i + 0.5) * Math.PI / 4), 672 + 206 * Math.sin((i + 0.5) * Math.PI / 4), 9));

    // a stone bowl on a foot
    shape(fade(840, 980, "#7f9096", "#56666d"), () => { g.moveTo(X(-18), Y(840)); g.quadraticCurveTo(X(-14), Y(920), X(-70), Y(956)); g.lineTo(X(-70), Y(982)); g.lineTo(X(110), Y(982)); g.lineTo(X(110), Y(956)); g.quadraticCurveTo(X(54), Y(920), X(58), Y(840)); });
    shape(fade(600, 870, "#c3cfcc", "#75888e"), () => { g.moveTo(X(-190), Y(610)); g.bezierCurveTo(X(-170), Y(960), X(210), Y(960), X(230), Y(610)); g.lineTo(X(200), Y(610)); g.bezierCurveTo(X(180), Y(910), X(-140), Y(910), X(-160), Y(610)); });
    line("#d8e1de", 14, () => { g.moveTo(X(-194), Y(610)); g.lineTo(X(-160), Y(610)); g.moveTo(X(200), Y(610)); g.lineTo(X(234), Y(610)); });

    // a glass mug on a crate; the walls are clear, so its filling is seen
    box(300, 800, 280, 180, "#7a4a35"); for (const y of [856, 914]) box(300, y, 280, 5, "#4d2c22"); box(300, 800, 280, 12, "#96604a"); for (const x of [316, 552]) box(x, 812, 12, 168, "#5e3628");
    line("#a9d3d8", 20, () => { g.moveTo(X(538), Y(590)); g.bezierCurveTo(X(640), Y(570), X(640), Y(750), X(538), Y(728)); });
    g.globalAlpha = 0.18; box(352, 520, 176, 262, "#d8f4f4"); g.globalAlpha = 1;
    line("#cfeceb", 18, () => { g.moveTo(X(346), Y(520)); g.lineTo(X(352), Y(772)); g.quadraticCurveTo(X(353), Y(790), X(372), Y(790)); g.lineTo(X(512), Y(790)); g.quadraticCurveTo(X(531), Y(790), X(532), Y(772)); g.lineTo(X(538), Y(520)); });

    // a cut clay pot with a hole in its right side: here a wall has to be drawn
    shape(fade(560, 980, "#d98862", "#9c4f3c"), () => {
      for (const [x, y] of [[632, 560], [632, 604], [648, 604], [672, 980], [828, 980], [833, 900], [822, 884], [812, 896], [806, 948], [694, 948], [672, 604], [672, 560]]) g.lineTo(X(x), Y(y));
    });
    shape(fade(560, 980, "#d98862", "#9c4f3c"), () => { for (const [x, y] of [[828, 560], [868, 560], [868, 604], [852, 604], [845, 716], [834, 704], [820, 722], [828, 604]]) g.lineTo(X(x), Y(y)); });
    g.globalAlpha = 0.35; shape("#4b231d", () => { for (const [x, y] of [[672, 566], [828, 566], [820, 722], [812, 896], [806, 948], [694, 948]]) g.lineTo(X(x), Y(y)); }); g.globalAlpha = 1;
    for (const [x, y, t] of [[866, 972, 0.4], [898, 974, 1.3], [882, 962, 2.2]]) shape("#c8775a", () => { for (let i = 0; i < 4; i++) g.lineTo(X(x + 17 * Math.cos(t + i * 1.7)), Y(y + 11 * Math.sin(t + i * 1.7))); });
    return c;
  }
  return { yard };
})();
