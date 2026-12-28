using System.Drawing;
using System.Runtime.InteropServices;
namespace Snowfall.Core;

public struct Flake { public float X, Y, Z, Size, Rot, Spin, Phase, Alpha, VX, VY, Fade, Pull; public int Shape; public bool Eaten; }

/// <summary>The cartoon cloud at work: seconds since it came (negative if there is none), its mouth, where it blows and how far.</summary>
public readonly record struct Breath(float Time, float X, float Y, float Dir, float Span) { public static readonly Breath None = new(-1, 0, 0, 1, 0); }

/// <summary>A taskbar that flakes must not cover.</summary>
public readonly record struct Shelf(float L, float R, float Top, float Bottom);

[StructLayout(LayoutKind.Sequential)]
public struct FlakeInstance { public float X, Y, Size, Rot, VX, VY, Alpha, Soft, Shape, Pad0, Pad1, Pad2; }

public sealed class SnowSim
{
    public const int Max = 14000;
    const float Margin = 60;
    readonly RectangleF _area;
    readonly Random _rng = new(7);
    readonly float _density;
    float _wanted;
    double _time;

    public Flake[] Flakes { get; } = new Flake[Max];
    public int Visible { get { int n = 0; foreach (ref var f in Flakes.AsSpan()) if (f.Alpha > 0) n++; return n; } }

    public SnowSim(RectangleF area)
    {
        _area = area;
        _density = area.Width * area.Height / (3840f * 1080f);
        for (int i = 0; i < Max; i++) Flakes[i] = Make(i);
    }

    float R() => _rng.NextSingle();
    static float Part(double v) => (float)(v - Math.Floor(v));

    /// <summary>Where a flake comes in again. Few flakes keep their distance: all of them step on by the same golden part of the width.</summary>
    float Again(float x, float x0, float w) => _wanted < 250 * _density ? x0 + Part((x - x0) / w + 0.61803) * w : x0 + R() * w;

    Flake Make(int i)
    {
        // Every slice of the array has the same mix of depths, so any count looks balanced.
        float pick = (i * 0.61803f) % 1f, z, size;
        if (pick < 0.62f) { z = 0.25f + 0.2f * R(); size = 1.6f + 1.8f * R(); }
        else if (pick < 0.955f) { z = 0.5f + 0.25f * R(); size = 3.4f + 4.2f * R(); }
        else { z = 0.85f + 0.4f * R(); size = 9 + 13 * R() * R(); }
        return new Flake // the first ones are spread evenly
        {
            X = _area.X + (i < 400 ? Part(0.5 + i * 0.754878) : R()) * _area.Width, Y = _area.Y + (i < 400 ? Part(0.5 + i * 0.569840) : R()) * _area.Height, Z = z, Size = size,
            Rot = R() * 6.28f, Spin = (R() - 0.5f) * 1.6f, Phase = R() * 6.28f, Shape = _rng.Next(4), Alpha = 0
        };
    }

    public void Advance(float dt, float storm, float strength, Wind wind, SnowCaps? caps = null, WallSnow? wall = null, Breath breath = default)
    {
        if (breath == default) breath = Breath.None; bool inhales = breath.Time is > SnowCaps.Inhale and < SnowCaps.Blow, blows = breath.Time is >= SnowCaps.Blow and < SnowCaps.Leave;
        dt = Math.Clamp(dt, 0, 0.1f);
        _time += dt;
        // Little snow means small flakes only; then the middle ones join in, the big ones last.
        float middle = Math.Clamp((strength - 0.12f) / 0.33f, 0, 1), big = Math.Clamp((strength - 0.45f) / 0.55f, 0, 1);
        _wanted = Math.Min(Max, (1150 + 6200 * MathF.Pow(storm, 1.3f)) * strength * _density / (0.62f + 0.335f * middle + 0.045f * big));
        float still = Math.Clamp(0.4f + strength * 1.4f + storm * 4, 0, 1); // single flakes sink calmly
        float w = _area.Width + 2 * Margin, h = _area.Height + 2 * Margin, x0 = _area.X - Margin, y0 = _area.Y - Margin;
        float ease = 1 - MathF.Exp(-dt * 3.5f);

        // Wind is sampled on a coarse grid: gusts are far wider than a cell.
        float t1 = (float)(_time * 0.9 % Math.Tau), t2 = (float)(_time * 0.7 % Math.Tau), day = (float)(_time % (Math.Tau * 100));
        const int Cells = 64; Span<float> grid = stackalloc float[Cells + 1];
        for (int i = 0; i <= Cells; i++) grid[i] = wind.At(x0 + w * i / Cells);

        for (int i = 0; i < Max; i++)
        {
            ref var f = ref Flakes[i];
            f.Fade = Math.Clamp(f.Fade + (i < _wanted && (f.Z < 0.5f || Part(i * 0.7548777) < (f.Z < 0.8f ? middle : big)) ? dt / 0.8f : -dt / 1.5f), 0, 1);
            f.Alpha = f.Fade;
            if (f.Eaten)
            {
                f.Alpha = 0; if (inhales) continue; f.Eaten = false; f.Pull = 0;
                if (!blows) { f.Y = y0; f.X = x0 + R() * w; f.Fade = 0; continue; } // the cloud is gone without blowing
                Spit(ref f, breath);
            }
            if (f.Fade <= 0) continue;
            if (inhales) { if (Swallow(ref f, breath, dt)) { if (f.Eaten) f.Alpha = 0; continue; } } else if (f.Pull > 0) f.Pull = Math.Max(0, f.Pull - dt * 4);
            float g = Math.Clamp((f.X - x0) / w, 0, 1) * Cells; int c = Math.Min((int)g, Cells - 1);
            float air = (grid[c] + (grid[c + 1] - grid[c]) * (g - c)) * still;
            float swirl = MathF.Sin(f.X * 0.006f + t1 + f.Phase) * MathF.Cos(f.Y * 0.008f - t2);
            float flutter = MathF.Sin(day * MathF.Round((1.1f + f.Z) * 100) / 100 + f.Phase);
            float tx = f.Z * (air + swirl * (22 + 230 * storm) + flutter * 16);
            float ty = f.Z * (95 + 40 * MathF.Sin(f.Phase * 3) + 300 * storm + swirl * 130 * storm);
            float follow = ease;
            if (blows) // his blast carries all the snow near its way
            {
                float ahead = (f.X - breath.X) * breath.Dir, front = (breath.Time - SnowCaps.Blow) / 1.5f * breath.Span, wide = 90 + 0.22f * Math.Max(0, ahead), off = (f.Y - breath.Y) / wide;
                float push = ahead > 0 && ahead < front && breath.Time < SnowCaps.Leave - 0.3f ? MathF.Exp(-off * off) : 0;
                if (push > 0.02f) { tx += push * breath.Dir * (900 + 900 * f.Z); ty = ty * (1 - 0.7f * push) + push * off * 60; follow = 1 - MathF.Exp(-dt * (3.5f + 5 * push)); }
            }
            f.VX += (tx - f.VX) * follow; f.VY += (ty - f.VY) * follow;
            float was = f.Y; f.X += f.VX * dt; f.Y += f.VY * dt; f.Rot += f.Spin * dt * (1 + 3 * storm);
            // A third of the flakes fly in the plane of the windows; the rest pass in front of them.
            if (caps != null && i % 3 == 0 && f.Size < 8 && caps.Catch(f.X, was, f.Y, f.Size)) { f.Y = y0; f.X = Again(f.X, x0, w); f.Fade = 0; continue; }
            if (wall != null && i % 6 == 0 && f.Size < 8 && wall.Catch(f.X, was, f.Y, f.Size)) { f.Y = y0; f.X = Again(f.X, x0, w); f.Fade = 0; continue; }
            if (blows && MathF.Abs(f.VX) > 500 && (f.X > x0 + w || f.X < x0)) { f.X = x0 + R() * w; f.Y = y0 + R() * h; f.VX = f.VY = f.Fade = 0; continue; } // blown off the desktop: a calm one appears instead of a fast one behind his back
            if (f.Y > y0 + h) { f.Y -= h; f.X = Again(f.X, x0, w); }
            else if (f.Y < y0) f.Y += h;
            if (f.X > x0 + w) { f.X -= w; f.Y = y0 + R() * h; }
            else if (f.X < x0) { f.X += w; f.Y = y0 + R() * h; }
        }
    }

    const float Reach = 950, Near = 150;

    /// <summary>Draws a flake towards the mouth in a spiral, faster and faster, and takes it in. False if it is too far away.</summary>
    bool Swallow(ref Flake f, in Breath b, float dt)
    {
        float dx = b.X - f.X, dy = b.Y - f.Y, d = MathF.Sqrt(dx * dx + dy * dy); if (d > Reach && f.Pull <= 0) return false;
        float t = (b.Time - SnowCaps.Inhale) / (SnowCaps.Blow - SnowCaps.Inhale), wake = Math.Clamp(t * 2.2f - d / Reach * 0.7f, 0, 1); if (wake <= 0) return false; // the near ones go first
        float speed = wake * (350 + 1500 * t + 500 * (1 - Math.Min(1, d / Reach))), side = 0.45f * Math.Min(1, d / 400) * (f.Phase > MathF.PI ? 1 : -1), ease = 1 - MathF.Exp(-dt * 10);
        d = Math.Max(d, 1); f.VX += ((dx - dy * side) / d * speed - f.VX) * ease * wake; f.VY += ((dy + dx * side) / d * speed - f.VY) * ease * wake;
        f.Pull = Math.Max(f.Pull, 0.01f); if (d < Near) f.Pull = Math.Max(f.Pull, 1 - d / Near);
        if (d < 14 + speed * dt) { f.Eaten = true; f.X = b.X; f.Y = b.Y; return true; }
        f.X += f.VX * dt; f.Y += f.VY * dt; f.Rot += f.Spin * dt * 4; return true;
    }

    void Spit(ref Flake f, in Breath b)
    {
        float far = R(); f.X = b.X + b.Dir * (30 + 60 * far); f.Y = b.Y + (R() - 0.5f) * 36; f.VX = b.Dir * (700 + 1500 * far); f.VY = (R() - 0.5f) * 420; f.Fade = f.Alpha = 1;
    }

    /// <param name="mouthful">False: all flakes but those on their way into the cloud. True: only those, they are drawn over it.</param>
    /// <param name="clear">Makes flakes fainter, all but the smallest: those hide nothing and keep the snowfall alive.</param>
    /// <param name="shelves">Taskbars to keep clean: flakes fade out right above them.</param>
    public int Write(Span<FlakeInstance> to, RectangleF view, float opacity, bool mouthful = false, IReadOnlyList<Shelf>? shelves = null, int from = 0, float clear = 1)
    {
        int n = from; const float pad = 60;
        foreach (ref var f in Flakes.AsSpan())
        {
            if (f.Alpha <= 0 || n >= to.Length || f.Pull > 0 != mouthful) continue;
            float x = f.X - view.X, y = f.Y - view.Y;
            if (x < -pad || y < -pad || x > view.Width + pad || y > view.Height + pad) continue;
            float shown = f.Z < 0.5f ? opacity : opacity * clear;
            if (shelves != null) for (int s = 0; s < shelves.Count; s++)
            { var b = shelves[s]; if (f.X > b.L - f.Size && f.X < b.R + f.Size && f.Y - f.Size < b.Bottom) shown *= Math.Clamp((b.Top - f.Size * 1.2f - f.Y) / (6 + f.Size), 0, 1); }
            if (shown <= 0) continue;
            to[n++] = new FlakeInstance
            {
                X = x, Y = y, Size = f.Size * (1 - 0.75f * f.Pull), Rot = f.Rot, VX = f.VX, VY = f.VY, Shape = f.Shape,
                Alpha = f.Alpha * shown * (f.Z < 0.5f ? 0.65f : f.Z < 0.8f ? 0.9f : 0.5f), Soft = f.Z > 0.8f ? (f.Z - 0.8f) * 1.6f : 0
            };
        }
        return n;
    }
}
