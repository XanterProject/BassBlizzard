#define SEEDS 160
cbuffer Frame : register(b0)
{
    float2 Res; float2 Origin;
    float Storm, Whiteout, Snow, Level;
    float Crack, Shatter, HasDesk, FogShift;
    float FogTime, BlowTime, BlowDir, BlowY;
    float BlowOffset, BlowSpan, ToolX, ToolY;
    float ToolTurn, ToolAlpha, ToolLoad, WallHop;
    float4 Seeds[SEEDS];
};
Texture2D Fern : register(t0);
Texture2D Cells : register(t1);
Texture2D Desk : register(t2);
Texture2D IceTex : register(t3);
Texture2D<uint> Shapes : register(t5); // which shape of the wallpaper is in front, 0 = none
Texture2D Waves : register(t4); // baked: ice thickness, its slope, film border noise
SamplerState Lin : register(s0);

// ---------- noise, periodic over 256 cells ----------
float hash(int2 p)
{
    uint2 q = uint2(p & 255); uint n = q.x * 1597334673u ^ q.y * 3812015801u;
    n = (n ^ (n >> 15)) * 2246822519u; n ^= n >> 13; n *= 3266489917u; n ^= n >> 16;
    return n * (1.0 / 4294967295.0);
}
float noise(float2 p)
{
    int2 i = (int2)floor(p); float2 f = frac(p); f = f * f * f * (f * (f * 6 - 15) + 10);
    return lerp(lerp(hash(i), hash(i + int2(1, 0)), f.x), lerp(hash(i + int2(0, 1)), hash(i + int2(1, 1)), f.x), f.y);
}
float fbm(float2 p, int oct) { float s = 0, a = 0.5; for (int i = 0; i < oct; i++) { s += a * noise(p); p *= 2; a *= 0.5; } return s / (1 - a * 2 + 1e-5) ; }

struct Full { float4 pos : SV_Position; float2 uv : TEXCOORD0; };
Full FullVS(uint id : SV_VertexID)
{
    Full o; o.uv = float2((id << 1) & 2, id & 2); o.pos = float4(o.uv * float2(2, -2) + float2(-1, 1), 0, 1); return o;
}

// ---------- frost segments: height and (1 - arrival), blended with MAX ----------
struct SegIn { float4 ab : SEG0; float4 k : SEG1; uint id : SV_VertexID; }; // k: width, height, arrival a, arrival b
struct SegV { float4 pos : SV_Position; float2 p : TEXCOORD0; nointerpolation float4 ab : TEXCOORD1; nointerpolation float4 k : TEXCOORD2; };
SegV FernVS(SegIn i)
{
    float2 a = i.ab.xy, b = i.ab.zw, d = normalize(b - a + 1e-4), n = float2(-d.y, d.x);
    float r = i.k.x + 1.0; float2 c = float2(i.id & 1, i.id >> 1);
    float2 p = lerp(a - d * r, b + d * r, c.x) + n * r * (c.y * 2 - 1);
    SegV o; o.pos = float4(p / Res * float2(2, -2) + float2(-1, 1), 0, 1); o.p = p; o.ab = i.ab; o.k = i.k; return o;
}
float2 FernPS(SegV i) : SV_Target
{
    float2 ba = i.ab.zw - i.ab.xy, pa = i.p - i.ab.xy; float h = saturate(dot(pa, ba) / max(dot(ba, ba), 1e-4));
    float d = length(pa - ba * h), r = i.k.x; float t = saturate(1 - d / (r + 0.6));
    if (t <= 0) discard;
    return float2(i.k.y * sqrt(t), 1 - lerp(i.k.z, i.k.w, h));
}

// ---------- ice cells: edge distance, cell hash, distance from the impact ----------
float4 CellsPS(Full i) : SV_Target
{
    float2 p = i.uv * Res; float best = 1e9; int id = 0; int k;
    [loop] for (k = 0; k < SEEDS; k++) { float2 d = Seeds[k].xy - p; float q = dot(d, d); if (q < best) { best = q; id = k; } }
    float edge = 1e9; float2 a = Seeds[id].xy;
    [loop] for (k = 0; k < SEEDS; k++) if (k != id) { float2 b = Seeds[k].xy; edge = min(edge, dot(p - (a + b) * 0.5, normalize(a - b))); }
    return float4(edge, Seeds[id].z, length(p - Seeds[0].xy) / length(Res), 1);
}

// ---------- ice ----------
float4 WavesPS(Full i) : SV_Target
{
    float2 p = i.uv * Res; float w0 = fbm(p / 95 + 11, 4);
    return float4(w0, fbm((p + float2(3, 0)) / 95 + 11, 4) - w0, fbm((p + float2(0, 3)) / 95 + 11, 4) - w0, fbm(p / 150 + 37, 3));
}
float filmAt(float n, float edgeDist)
{
    return smoothstep(0, 0.22, Level * 1.55 - 0.30 - edgeDist * 0.95 - (n - 0.5) * 0.5);
}
float4 IcePS(Full i) : SV_Target
{
    float2 p = i.uv * Res, px = 1 / Res;
    float2 e = min(p, Res - p); float edgeDist = min(e.x, e.y) / (Res.y * 0.5);
    float grow = Level * 1.22;
    float2 f0 = Fern.SampleLevel(Lin, i.uv, 0).rg;
    float vis = smoothstep(0, 0.09, grow - (1 - f0.g));
    float hx = Fern.SampleLevel(Lin, i.uv + float2(px.x * 1.5, 0), 0).r - Fern.SampleLevel(Lin, i.uv - float2(px.x * 1.5, 0), 0).r;
    float hy = Fern.SampleLevel(Lin, i.uv + float2(0, px.y * 1.5), 0).r - Fern.SampleLevel(Lin, i.uv - float2(0, px.y * 1.5), 0).r;
    float4 wave = Waves.Load(int3(p, 0)); float film = filmAt(wave.w, edgeDist);

    // thick wavy ice under the frost
    float w0 = wave.x, wx = wave.y, wy = wave.z;
    float2 n = float2(hx, hy) * 0.9 * vis + float2(wx, wy) * 6.5 * film;

    // cracks grow outward from the impact; loose pieces shift a little
    float4 c = Cells.SampleLevel(Lin, i.uv, 0); float cellId = Cells.Load(int3(p, 0)).g;
    float reach = smoothstep(0, 0.10, Crack * 0.95 - c.b * 1.05 - (cellId - 0.5) * 0.18) * step(0.001, Crack);
    float wide = 0.35 + 1.5 * smoothstep(0.35, 0.75, noise(p / 60 + 3)); float line1 = saturate(wide + 0.5 - abs(c.r)) * reach * (0.45 + 0.55 * noise(p / 35 + 90)), glow = exp(-max(c.r, 0) / 7) * reach;
    float2 tilt = (float2(frac(cellId * 7.13), frac(cellId * 13.7)) - 0.5) * reach;

    float2 uv = saturate(i.uv + (n * 34 + tilt * 26) * px);
    float blur = film * (1.6 + 2.1 * wave.w) ;
    float3 desk;
    if (HasDesk > 0.5)
    {
        float2 s = px * exp2(blur) * 0.7;
        desk = (Desk.SampleLevel(Lin, uv + s * float2(1, 0.4), blur).rgb + Desk.SampleLevel(Lin, uv + s * float2(-0.4, 1), blur).rgb
              + Desk.SampleLevel(Lin, uv + s * float2(-1, -0.4), blur).rgb + Desk.SampleLevel(Lin, uv + s * float2(0.4, -1), blur).rgb) * 0.25;
    }
    else desk = lerp(float3(0.20, 0.36, 0.52), float3(0.62, 0.80, 0.92), w0);

    float3 N = normalize(float3(-n * 1.7, 1)); float3 Ldir = normalize(float3(-0.45, -0.65, 0.62));
    float diff = saturate(dot(N, Ldir)) / 0.62, spec = pow(saturate(dot(N, normalize(Ldir + float3(0, 0, 1)))), 60);
    float3 icy = lerp(float3(0.42, 0.62, 0.80), float3(0.88, 0.96, 1.0), saturate(w0 * 1.15));
    float milk = film * (0.16 + 0.30 * smoothstep(0.35, 0.75, w0)) + film * saturate(Level - 0.72) * 0.35;
    float3 body = lerp(desk * lerp(1, float3(0.80, 0.93, 1.04), film), icy, saturate(milk));
    body *= lerp(1, 0.72 + 0.28 * diff, film);

    // frost crystals: lit side white, far side blue, so they read on white windows too
    float h = f0.r * vis; float fern = saturate(h * 1.05);
    float side = saturate(0.5 + dot(n, float2(-0.55, -0.8)) * 1.5);
    float3 crystal = lerp(float3(0.52, 0.69, 0.88), float3(0.98, 1.0, 1.0), smoothstep(0.1, 0.65, side));
    float sparkle = step(0.9988, hash((int2)(p / 2))) * h * (0.5 + 0.5 * sin(FogTime * 60 + hash((int2)(p / 2) + 9) * 40));

    float fernA = fern * lerp(0.88, 0.62, film);
    float alpha = saturate(film + fernA * (1 - film));
    float3 col = body * film * (1 - fernA) + crystal * fernA;
    float haloA = saturate(vis * 0.22 * (1 - film) * (1 - fernA) * smoothstep(0.0, 0.5, grow - edgeDist)); // breath-like mist
    col += float3(0.80, 0.90, 0.98) * haloA; alpha = saturate(alpha + haloA);
    col += (spec * 0.55 * film + sparkle * 0.9 + spec * 0.35 * fern) * alpha;

    float inIce = alpha;
    col = lerp(col, float3(0.95, 0.99, 1) * inIce, saturate(line1 * 0.95 + glow * 0.22));
    float dark = saturate(1.4 - abs(c.r - wide - 1.6)) * reach * 0.28; col *= (1 - dark) * (1 + (cellId - 0.5) * 0.30 * reach);
    return float4(min(col, alpha), alpha);
}

// ---------- falling shards ----------
struct ShardIn { float2 p : POSITION; float4 c : CENTER; }; // center xy, hash, distance from impact
struct ShardV { float4 pos : SV_Position; float2 uv : TEXCOORD0; float2 k : TEXCOORD1; };
ShardV ShardVS(ShardIn i)
{
    float t = saturate((Shatter - i.c.w * 0.32 - i.c.z * 0.06) / 0.62), T = t * 1.15;
    float2 out0 = i.c.xy - Seeds[0].xy; float2 dir = out0 / max(length(out0), 1);
    float spin = (i.c.z - 0.5) * 5 * T; float flip = cos(T * (2 + 5 * frac(i.c.z * 17.3)));
    float2 q = i.p - i.c.xy; q.x *= lerp(1, flip, saturate(t * 4)); q *= 1 - 0.25 * t;
    q = float2(q.x * cos(spin) - q.y * sin(spin), q.x * sin(spin) + q.y * cos(spin));
    float2 pos = i.c.xy + q + dir * (260 + 380 * frac(i.c.z * 5.7)) * T + float2(0, -140 * T + 1650 * T * T);
    ShardV o; o.pos = float4(pos / Res * float2(2, -2) + float2(-1, 1), 0, 1); o.uv = i.p / Res;
    o.k = float2(1 - smoothstep(0.75, 1, t), abs(flip) * saturate(t * 4)); return o;
}
float4 ShardPS(ShardV i) : SV_Target
{
    float4 c = IceTex.Sample(Lin, i.uv); float e = Cells.SampleLevel(Lin, i.uv, 0).r;
    c.rgb += (exp(-max(e, 0) / 5) * 0.45 + pow(i.k.y, 8) * 0.18) * c.a; c.rgb = min(c.rgb, c.a);
    return c * i.k.x;
}

// ---------- fog, drifting snow, whiteout ----------
float4 FogPS(Full i) : SV_Target
{
    float2 p = (Origin + i.uv * Res) / 700;
    float2 q = float2(p.x - FogShift, p.y * 1.7 - FogTime);
    float warp = noise(q * 2 + 19);
    float a = fbm(float2(q.x, q.y + warp * 0.35), 3);
    float b = fbm(float2(q.x, p.y * 4 - FogTime + warp * 0.9), 2);      // long wind-blown streaks
    float n = saturate(a * 0.6 + b * 0.55 - 0.1);
    float low = smoothstep(0.80, 1.0, i.uv.y);
    float haze = Storm * Storm * (0.06 + 0.13 * smoothstep(0.15, 0.9, n) + low * 0.08 * b);
    haze = min(haze, 0.25);
    float wall = Whiteout * lerp(0.80, 1.0, smoothstep(0.25, 0.7, n));
    float A = min(max(haze, wall), 0.85) * Snow;
    float3 col = lerp(lerp(float3(0.70, 0.80, 0.90), float3(0.84, 0.91, 0.97), saturate(Whiteout * 1.5)), float3(0.985, 0.995, 1), smoothstep(0.2, 0.68, n));
    float grain = (hash((int2)(i.uv * Res)) - 0.5) / 255;                       // hides crawling bands in thin haze
    A = saturate(A + grain * step(0.004, A));
    return float4(col * A, A);
}

// ---------- snow lying on windows ----------
struct CapIn { float2 p : POSITION; float4 k : CAP; }; // k: depth below the surface, height, slope, alpha
struct CapV { float4 pos : SV_Position; float2 p : TEXCOORD0; float4 k : TEXCOORD1; };
CapV CapVS(CapIn i) { CapV o; o.pos = float4(i.p / Res * float2(2, -2) + float2(-1, 1), 0, 1); o.p = i.p + Origin; o.k = i.k; return o; }
float4 CapPS(CapV i) : SV_Target
{
    float d = i.k.x, h = max(i.k.y, 0.5), left = h - d; float grit = hash((int2)i.p), lump = noise(i.p / 9);
    float edge = d + (lump - 0.5) * 1.6 + (grit - 0.5) * 0.9;
    float a = smoothstep(-0.9, 0.7, edge) * smoothstep(-1.2, 0.8, left + (lump - 0.5) * 1.5) * i.k.w;
    float deep = saturate(d / 30), under = 1 - smoothstep(0, min(7, h * 0.45), left);         // blue shade low down and on the underside
    float lit = saturate(0.62 + i.k.z * 0.55 * exp(-max(d, 0) / 13));                                                 // light comes from the upper left
    float3 col = lerp(float3(0.74, 0.84, 0.95), float3(1, 1, 1), saturate(lit + 0.35 * exp(-max(d, 0) / 5)));
    col = lerp(col, float3(0.66, 0.78, 0.92), deep * 0.45 + under * 0.55); col += (fbm(float2(i.p.x / 170, i.p.y / 60), 2) - 0.5) * 0.16 * saturate(h / 60 - 0.4); // soft hills inside a tall drift
    col *= 0.965 + 0.05 * noise(i.p / 4) + 0.015 * grit;
    col = lerp(col, float3(0.60, 0.72, 0.87), (1 - smoothstep(0.2, 1.6, edge)) * 0.55);        // thin contour, for white backgrounds
    return float4(saturate(col) * a, a);
}

// ---------- snow lying on the shapes of the wallpaper: a quad between every two neighbouring columns ----------
struct WallIn { float4 a : COLA; float4 a2 : COLB; float4 b : COLC; float4 b2 : COLD; uint id : SV_VertexID; }; // x, line it stands on, edge of the shape, height; shape, ledge, slope, sag
struct WallV { float4 pos : SV_Position; float2 p : TEXCOORD0; float4 k : TEXCOORD1; nointerpolation uint shape : TEXCOORD2; }; // k: surface y, underside y, height, slope
WallV WallVS(WallIn i)
{
    bool right = i.id & 1, low = i.id >> 1; float4 c = right ? i.b : i.a, m = right ? i.b2 : i.a2; float h = c.w;
    float hop = WallHop * min(7, h * 0.35) * (0.55 + 0.45 * sin(c.x * 0.033 + m.y)), surface = c.y - h - hop, under = c.z + min(m.w, h * 0.28) * (0.75 + 0.25 * sin(c.x * 0.23 + m.y));
    WallV o; float2 p = float2(c.x, low ? under + 2 : surface - 2); o.pos = float4(p / Res * float2(2, -2) + float2(-1, 1), 0, 1); o.p = p; o.k = float4(surface, under, h, m.z); o.shape = (uint)m.x;
    if (i.a2.y != i.b2.y || i.a.w + i.b.w < 0.3) o.pos = float4(-2, -2, 0, 1); return o;                     // another ledge, or bare
}
float4 WallPS(WallV i) : SV_Target
{
    int2 at = (int2)i.pos.xy; if (Shapes.Load(int3(at, 0)) > i.shape) discard;                                 // never over a shape in front
    float front = 0; [unroll] for (int y = -1; y <= 1; y++) [unroll] for (int x = -1; x <= 1; x++) front += Shapes.Load(int3(clamp(at + int2(x, y), 0, (int2)Res - 1), 0)) > i.shape ? (2 - abs(x)) * (2 - abs(y)) / 16.0 : 0;
    float2 w = i.p + Origin; float h = max(i.k.z, 0.5), lean = 1 / sqrt(1 + i.k.w * i.k.w), d = (i.p.y - i.k.x) * lean, left = (i.k.y - i.p.y) * lean;
    float grit = hash((int2)w), lump = noise(w / 9), edge = d + (lump - 0.5) * 1.3 + (grit - 0.5) * 0.5;
    float a = smoothstep(-0.9, 0.7, edge) * smoothstep(-0.9, 0.7, left + (lump - 0.5) * 1.2) * min(1, h / 1.5) * Snow * (1 - front * 1.1);
    d += 60 * smoothstep(2.5, 5, abs(i.k.w));                                                                  // snow against a wall or under an overhang is no open surface
    float deep = saturate(d / 30), under = 1 - smoothstep(0, min(8, h * 0.5), left), sky = exp(-max(d, 0) / 10);
    float lit = saturate(0.70 + clamp(i.k.w, -1.2, 1.2) * 0.30 * sky);                                         // light comes from the upper left
    float3 col = lerp(float3(0.74, 0.84, 0.95), 1, saturate(lit + 0.35 * sky)); col = lerp(col, float3(0.64, 0.76, 0.91), deep * 0.5 + under * 0.6);
    float mass = saturate((h - 40) / 80) * saturate((d - 14) / 40), drifts = noise(float2(w.x / 95, (w.y + 9 * sin(w.x / 70)) / 17)); // a filled hollow: faint layers, darker towards the bottom
    col = lerp(col, col * float3(0.80, 0.87, 0.95), mass * (0.65 * saturate(d / 260) + 0.2 * smoothstep(0.1, 0.9, drifts)));
    col *= 0.97 + 0.04 * noise(w / 4) + 0.012 * grit; col = lerp(col, float3(0.60, 0.72, 0.87), (1 - smoothstep(0.2, 1.6, edge)) * 0.55); // thin contour, for white pictures
    return float4(saturate(col) * a, a);
}
// Windows, menus and taskbars cut their exact rectangles out of it.
struct VeilIn { float4 r : RECT; float a : ALPHA; uint id : SV_VertexID; };
struct VeilV { float4 pos : SV_Position; nointerpolation float a : TEXCOORD0; };
VeilV VeilVS(VeilIn i) { float2 p = float2(i.id & 1 ? i.r.z : i.r.x, i.id >> 1 ? i.r.w : i.r.y); VeilV o; o.pos = float4(p / Res * float2(2, -2) + float2(-1, 1), 0, 1); o.a = i.a; return o; }
float4 VeilPS(VeilV i) : SV_Target { return i.a; }

// ---------- cartoon wind: a cloud with cheeks and curly gusts ----------
float ell(float2 p, float2 c, float2 r) { p = (p - c) / r; return (length(p) - 1) * min(r.x, r.y); }
float blend(float a, float b, float k) { float h = saturate(0.5 + 0.5 * (b - a) / k); return lerp(b, a, h) - k * h * (1 - h); }
void ink(inout float4 c, float d, float3 col, float a) { float m = saturate(0.75 - d) * a; c = float4(lerp(c.rgb, col, m), max(c.a, m)); }
float seg(float2 p, float2 a, float2 b) { float2 pa = p - a, ba = b - a; return length(pa - ba * saturate(dot(pa, ba) / dot(ba, ba))); }

float4 WindPS(Full i) : SV_Target
{
    static const float3 Line = float3(0.13, 0.20, 0.38);
    float t = BlowTime; float2 px = i.uv * Res; float mirror = (BlowDir > 0 ? px.x : Res.x - px.x) + BlowOffset; // the cloud always looks to +x here
    float come = saturate(t / 0.7), go = saturate((t - 5.0) / 0.7);
    float slide = come < 1 ? 1 - pow(1 - come, 3) + 0.10 * sin(come * 3.1416) : 1; slide -= go * go * 1.2;
    float breath = smoothstep(1.0, 2.1, t) * (1 - smoothstep(2.2, 4.4, t)), blow = smoothstep(2.15, 2.3, t) * (1 - smoothstep(4.4, 4.6, t)), glad = smoothstep(4.6, 4.75, t);
    float4 c = 0;

    // gusts: tapered strokes with a curl at the head, crossing the screen while it blows
    if (blow > 0 || (t > 2.2 && t < 5.4))
    {
        [loop] for (int k = 0; k < 9; k++)
        {
            float r1 = hash(int2(k, 3)), r2 = hash(int2(k, 8)), r3 = hash(int2(k, 15));
            float age = t - 2.25 - r1 * 1.7; if (age < 0 || age > 1.6) continue;
            float head = 270 + age * (1500 + 500 * r2) * max(1, BlowSpan / 2300), len = (300 + 280 * r3) * max(1, BlowSpan / 3000), y0 = BlowY - 20 - 250 * frac(k * 0.38 + r2 * 0.2);
            float u = (mirror - head + len) / len, f = y0 + 16 * sin(mirror / 110 + k * 2.1), slope = 0.145 * cos(mirror / 110 + k * 2.1);
            float w = 4.2 * smoothstep(0, 0.55, u), d = abs(px.y - f) / sqrt(1 + slope * slope) - w; d = max(d, max(-u, u - 1) * len);
            float fh = y0 + 16 * sin(head / 110 + k * 2.1), R1 = 24 + 12 * r3; float2 q = float2(mirror - head, px.y - (fh - R1)); // spiral
            float an = atan2(q.x, q.y); an = an < 0 ? an + 6.2832 : an; float rad = R1 * (1 - an / 6.2832 * 0.62);
            float curl = an < 5.2 ? abs(length(q) - rad) - 4.2 * (1 - an / 7.5) : 99; d = min(d, curl);
            float a = smoothstep(0, 0.1, age) * (1 - smoothstep(1.2, 1.6, age));
            ink(c, d - 2.4, Line, a * 0.8); ink(c, d, float3(0.97, 0.99, 1), a);
        }
    }

    // the cloud
    float puff = 1 + 0.17 * breath + 0.03 * sin(t * 5); float2 wob = blow * float2(3 * sin(t * 70), 2 * sin(t * 91));
    float2 at = float2(lerp(-240, 150, slide) - 26 * breath + 34 * blow, BlowY - 300 + 6 * sin(t * 2.6)) + wob;
    float2 p = float2(mirror, px.y) - at; p /= float2(puff + 0.06 * blow, puff - 0.05 * blow);
    if (abs(p.x) < 210 && abs(p.y) < 160)
    {
        float body = ell(p, float2(0, 0), 74); body = blend(body, ell(p, float2(-66, 14), 54), 10); body = blend(body, ell(p, float2(-112, 28), 34), 8);
        body = blend(body, ell(p, float2(-34, -44), 50), 10); body = blend(body, ell(p, float2(32, -42), 52), 10); body = blend(body, ell(p, float2(64, 6), 52), 10);
        body = blend(body, ell(p, float2(2, 34), float2(96, 38)), 12);
        float3 fill = lerp(float3(1, 1, 1), float3(0.70, 0.82, 0.95), smoothstep(-20, 74, p.y + 0.25 * p.x * -1)); fill = lerp(fill, 1, smoothstep(14, 40, -body) * 0.35);
        ink(c, body - 4.5, Line, 1); ink(c, body, fill, 1);
        // cheeks
        float ch = 1 + 0.55 * breath + 0.25 * blow; float3 pink = lerp(float3(1.0, 0.74, 0.76), float3(1.0, 0.50, 0.52), breath);
        float2 c1 = float2(8, 22), c2 = float2(88, 18); float g1 = saturate(1 - length((p - c1) / (17 * ch))), g2 = saturate(1 - length((p - c2) / (14 * ch)));
        c.rgb = lerp(c.rgb, pink, smoothstep(0, 0.45, max(g1, g2)) * 0.85 * step(body, 0));
        // eyes: open, squeezed shut while working, happy arcs after
        float shut = saturate(max(breath * 1.2 - 0.2, blow)) * (1 - glad); float blink = 1 - 0.9 * step(0.95, sin(t * 3.1 + 1));
        [loop] for (int e = 0; e < 2; e++)
        {
            float2 o = float2(28 + e * 40, -16); float2 q = p - o;
            if (glad > 0.5) { float arc = max(abs(length(q - float2(0, 6)) - 10) - 2.6, q.y - 3); ink(c, arc, Line, 1); }
            else if (shut > 0.45) { float s = e == 0 ? 1 : -1; float d = min(seg(q, float2(-8 * s, -7), float2(7 * s, 0)), seg(q, float2(-8 * s, 7), float2(7 * s, 0))) - 2.6; ink(c, d, Line, 1); }
            else { ink(c, ell(q, 0, float2(7.5, 12 * blink + 0.8)), Line, 1); ink(c, ell(q, float2(2.4, -4.5), 2.9), 1, blink); }
            float lift = 7 * breath - 5 * blow; float2 b0 = float2(-10, -21 - lift + (e == 0 ? -3 : 3) * -blow * 1.6), b1 = float2(10, -21 - lift + (e == 0 ? 3 : -3) * blow * 1.6); ink(c, seg(q, b0, b1) - 2.4, Line, 1 - glad);
        }
        // mouth: a small o that sucks air in, big trumpet lips that blow, a proud smile
        float2 mo = float2(50 + 34 * blow, 22);
        if (glad > 0.5) { float2 q = p - float2(48, 14); float smile = max(length(q) - 17, -q.y + 1); ink(c, smile - 2.4, Line, 1); ink(c, smile, float3(0.85, 0.30, 0.36), 1); ink(c, max(smile, ell(q, float2(0, 17), float2(11, 8))), float3(1, 0.62, 0.64), 1); }
        else
        {
            float s = 6 + 3 * breath + 9 * blow; float lips = ell(p, mo, float2(s * 1.25, s * 1.35)); if (blow > 0.1) lips = blend(lips, ell(p, float2(66, 22), float2(26, 17)), 8);
            ink(c, lips - 3, Line, 1); ink(c, lips, blow > 0.1 ? float3(0.90, 0.95, 1) : float3(0.55, 0.28, 0.36), 1);
            if (blow > 0.1) ink(c, ell(p, mo + float2(5, 0), float2(s * 0.62, s * 0.95)), Line, 1);
        }
    }
    // little lines of air drawn towards the mouth
    if (breath > 0.05 && blow < 0.05) [loop] for (int m = 0; m < 6; m++)
    {
        float a = (m - 2.5) * 0.24, run = frac(t * 1.7 + m * 0.37); float2 dir = float2(cos(a), sin(a)), mth = at + float2(70, 24), q = float2(mirror, px.y) - mth; float r = lerp(230, 50, run);
        float d = seg(q, dir * r, dir * (r + 40)) - 2.2, al = sin(run * 3.1416) * breath; ink(c, d - 1.8, Line, al * 0.6); ink(c, d, 1, al);
    }
    c.rgb *= c.a; return c;
}

// ---------- the shovel at the mouse with its load, seen from the side; +x is where it goes ----------
float4 ToolPS(Full i) : SV_Target
{
    static const float3 Line = float3(0.13, 0.20, 0.38);
    float2 px = i.uv * Res, p = px - float2(ToolX, ToolY); if (abs(p.x) > 150 || p.y < -140 || p.y > 40) return 0;
    float turn = ToolTurn < 0 ? -1 : 1; p.x *= turn / max(0.22, abs(ToolTurn)); float4 c = 0;
    float2 a = float2(-46, -10), b = float2(-112, -88), along = normalize(b - a), side = float2(-along.y, along.x);
    float stick = seg(p, a, b) - 4.2, grip = seg(p, b - side * 15, b + side * 15) - 5.5;
    ink(c, stick - 2.6, Line, 1); ink(c, stick, lerp(float3(0.93, 0.70, 0.42), float3(0.74, 0.48, 0.26), saturate(dot(p - a, side) / 8 + 0.5)), 1);
    float2 w = float2(dot(p - a, along), dot(p - a, side));                                      // along and across the handle
    ink(c, max(abs(w.y - 1.1 * sin(w.x * 0.11) - 0.8) - 0.35, stick + 1), float3(0.56, 0.35, 0.19), 0.75); ink(c, max(abs(w.y + 1.9 + 0.7 * sin(w.x * 0.16 + 2)) - 0.3, stick + 1), float3(0.62, 0.40, 0.22), 0.6);
    ink(c, ell(w, float2(58, 0.6), float2(3.4, 1.7)), float3(0.52, 0.32, 0.17), 0.8);              // a knot in the wood
    ink(c, max(stick - 0.8, abs(w.x - 88) - 5), Line, 1); ink(c, max(stick - 0.2, abs(w.x - 88) - 3), float3(0.80, 0.86, 0.94), 1); // steel band
    ink(c, grip - 2.6, Line, 1); ink(c, grip, float3(0.95, 0.33, 0.30), 1); [loop] for (int g = -1; g <= 1; g++) ink(c, max(abs(dot(p - b, side) - g * 7) - 0.8, grip + 1.2), float3(0.68, 0.16, 0.20), 0.9);
    ink(c, seg(p, b - side * 11 + along * 2, b + side * 9 + along * 2) - 1.2, float3(1, 0.68, 0.64), 1);
    // the load: a mound that grows on the tray
    float f = saturate(ToolLoad), floorY = 13 - 0.0035 * (p.x - 14) * (p.x - 14) * step(p.x, 14);
    if (f > 0.01)
    {
        float rise = 74 * sqrt(f), wide = 30 + 26 * sqrt(f), lump = (noise(p / 11 + 40) - 0.5) * 7 + (noise(p / 4 + 9) - 0.5) * 2;
        float u = (p.x - 6) / wide, crest = floorY - rise * sqrt(saturate(1 - u * u)) * (0.86 + 0.14 * sin(p.x * 0.11 + 1)); // surface over this x
        float d = max(ell(p, float2(6, floorY), float2(wide, rise * (0.86 + 0.14 * sin(p.x * 0.11 + 1)))), p.y - floorY) + lump * 0.5 * saturate((floorY - p.y) / 10);
        float deep = saturate((p.y - crest) / 46), lit = saturate(0.75 - 0.35 * u * turn);
        float3 snow = lerp(float3(0.78, 0.87, 0.97), 1, lit); snow = lerp(snow, float3(0.68, 0.80, 0.94), deep * 0.55) + (hash((int2)px) - 0.5) * 0.02;
        ink(c, d - 1.2, float3(0.60, 0.72, 0.87), 0.8); ink(c, d, snow, 1);
    }
    // the tray: a raised back, a flat bottom and a steel lip
    float tray = min(min(seg(p, float2(-46, -14), float2(-34, 8)), seg(p, float2(-34, 8), float2(-16, 16))), seg(p, float2(-16, 16), float2(54, 17))) - 4.5;
    float collar = seg(p, float2(-44, -8), float2(-60, -26)) - 6.5;
    ink(c, min(collar, tray) - 2.6, Line, 1); ink(c, collar, float3(0.80, 0.22, 0.24), 1); ink(c, tray, lerp(float3(0.98, 0.42, 0.36), float3(0.80, 0.20, 0.24), saturate((p.y + 10) / 32)), 1);
    ink(c, max(tray, 40 - p.x), float3(0.80, 0.86, 0.94), 1); ink(c, seg(p, float2(-12, 14.6), float2(34, 15.4)) - 0.9, float3(1, 0.72, 0.66), 1);
    [loop] for (int e = 0; e < 4; e++) ink(c, max(abs(p.x + 8 - e * 13) - 0.8, max(tray + 0.6, 16.4 - p.y)), float3(0.62, 0.13, 0.18), 1); // ribs under the tray
    ink(c, max(abs(p.x - 40) - 1, tray), Line, 0.9); ink(c, seg(p, float2(45, 15.4), float2(52, 15.6)) - 0.9, 1, 1); ink(c, length(p - float2(44, 18.6)) - 1, float3(0.45, 0.53, 0.66), 1);
    [loop] for (int v = 0; v < 2; v++) { float2 at = float2(-47.5, -12) + float2(-9, -10.2) * v; ink(c, length(p - at) - 2.9, Line, 1); ink(c, length(p - at) - 2, float3(0.86, 0.90, 0.96), 1); ink(c, length(p - at + 0.7) - 0.7, 1, 1); } // rivets
    c.rgb *= c.a; return c * ToolAlpha;
}

// ---------- flakes ----------
struct FlakeIn { float4 a : FLAKE0; float4 b : FLAKE1; float4 c : FLAKE2; uint id : SV_VertexID; };
struct FlakeV { float4 pos : SV_Position; float2 q : TEXCOORD0; nointerpolation float4 k : TEXCOORD1; nointerpolation float4 m : TEXCOORD2; };
FlakeV FlakeVS(FlakeIn i)
{
    float2 pos = i.a.xy, vel = i.b.xy; float size = i.a.z, rot = i.a.w, speed = length(vel);
    float streak = max(0, speed - 260) * 0.026 * saturate(size / 5 + 0.35);        // motion blur in px
    float2 c = float2(i.id & 1, i.id >> 1) * 2 - 1; float slim = 1 / (1 + streak / 45); float r = size * 1.5 + 1.5;
    float2 d = speed > 1 ? vel / speed : float2(0, 1), n = float2(-d.y, d.x);
    float2 off = d * c.x * (r + streak) + n * c.y * r;
    FlakeV o; o.pos = float4((pos + off) / Res * float2(2, -2) + float2(-1, 1), 0, 1);
    o.q = float2(c.x * (r + streak), c.y * r);
    o.k = float4(size, streak, i.b.z / (1 + streak / (size * 7)), i.b.w);
    o.m = float4(rot + atan2(d.y, d.x), i.c.x, slim, 0); return o;
}
float arm(float2 p, float2 a, float2 b, float w) { float2 pa = p - a, ba = b - a; return length(pa - ba * saturate(dot(pa, ba) / dot(ba, ba))) - w; }
float crystalSdf(float2 p, float kind)
{
    float an = atan2(p.y, p.x), sec = 1.0471976; an = abs(frac(an / sec + 0.5) - 0.5) * sec;
    p = length(p) * float2(cos(an), sin(an));
    float d = arm(p, 0, float2(0.95, 0), 0.045);
    d = min(d, arm(p, float2(0.55, 0), float2(0.78, 0.26), 0.035)); d = min(d, arm(p, float2(0.32, 0), float2(0.48, 0.20), 0.035));
    if (kind > 0.5 && kind < 1.5) d = min(d, arm(p, float2(0.74, 0), float2(0.90, 0.17), 0.03));
    if (kind > 1.5 && kind < 2.5) d = min(d, abs(p.x * 0.97 + p.y * 0.26 - 0.36) - 0.03);
    if (kind > 2.5) d = min(d, length(p) - 0.24);
    return d;
}
float4 FlakePS(FlakeV i) : SV_Target
{
    float size = i.k.x, streak = i.k.y, soft = i.k.w; float2 q = i.q;
    float along = saturate(abs(q.x) / (streak + size)); q.x = sign(q.x) * max(0, abs(q.x) - streak); q.y /= lerp(1, i.m.z, saturate(streak / 6)) * (1 - 0.55 * along * saturate(streak / 6)); float r = length(q) / size;
    float a = 1 - smoothstep(0.25, 1.05, r); a *= a * (3 - 2 * a); a *= 1 - 0.75 * along * along * saturate(streak / 6);
    if (size > 7 && streak < size * 1.5)
    {
        float s = sin(i.m.x), c = cos(i.m.x); float2 p = float2(i.q.x * c + i.q.y * s, i.q.y * c - i.q.x * s) / size;
        float aa = 1.2 / size + soft * 0.16; float k = 1 - smoothstep(-aa * 0.4, aa, crystalSdf(p, i.m.y));
        a = lerp(max(k, a * 0.30), a, saturate(streak / (size * 1.5)));
    }
    float halo = exp(-r * r * 1.1) * 0.62 * (1 - 0.5 * along);                              // cool shade keeps flakes visible on white
    float A = saturate(a + halo * (1 - a)) * i.k.z;
    float3 col = lerp(float3(0.26, 0.40, 0.62), 1, saturate(a / max(a + halo * (1 - a), 1e-3)));
    return float4(col * A, A);
}
