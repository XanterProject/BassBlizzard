using System.Drawing;
using System.Runtime.InteropServices;
namespace Snowfall.Core;

public struct Flake { public float X, Y, Z, Size, Rot, Spin, Phase, Alpha, VX, VY, Fade; public int Shape; }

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

    Flake Make(int i)
    {
        // Every slice of the array has the same mix of depths, so any count looks balanced.
        float pick = (i * 0.61803f) % 1f, z, size;
        if (pick < 0.62f) { z = 0.25f + 0.2f * R(); size = 1.6f + 1.8f * R(); }
        else if (pick < 0.955f) { z = 0.5f + 0.25f * R(); size = 3.4f + 4.2f * R(); }
        else { z = 0.85f + 0.4f * R(); size = 9 + 13 * R() * R(); }
        return new Flake
        {
            X = _area.X + R() * _area.Width, Y = _area.Y + R() * _area.Height, Z = z, Size = size,
            Rot = R() * 6.28f, Spin = (R() - 0.5f) * 1.6f, Phase = R() * 6.28f, Shape = _rng.Next(4), Alpha = 0
        };
    }

    public void Advance(float dt, float storm, float strength, Wind wind, SnowCaps? caps = null, WallSnow? wall = null)
    {
        dt = Math.Clamp(dt, 0, 0.1f);
        _time += dt;
        _wanted = Math.Min(Max, (1150 + 6200 * MathF.Pow(storm, 1.3f)) * strength * _density);
        float w = _area.Width + 2 * Margin, h = _area.Height + 2 * Margin, x0 = _area.X - Margin, y0 = _area.Y - Margin;
        float ease = 1 - MathF.Exp(-dt * 3.5f);

        // Wind is sampled on a coarse grid: gusts are far wider than a cell.
        float t1 = (float)(_time * 0.9 % Math.Tau), t2 = (float)(_time * 0.7 % Math.Tau), day = (float)(_time % (Math.Tau * 100));
        const int Cells = 64; Span<float> grid = stackalloc float[Cells + 1];
        for (int i = 0; i <= Cells; i++) grid[i] = wind.At(x0 + w * i / Cells);

        for (int i = 0; i < Max; i++)
        {
            ref var f = ref Flakes[i];
            f.Fade = Math.Clamp(f.Fade + (i < _wanted ? dt / 0.8f : -dt / 1.5f), 0, 1);
            f.Alpha = f.Fade;
            if (f.Fade <= 0) continue;
            float g = Math.Clamp((f.X - x0) / w, 0, 1) * Cells; int c = Math.Min((int)g, Cells - 1);
            float air = grid[c] + (grid[c + 1] - grid[c]) * (g - c);
            float swirl = MathF.Sin(f.X * 0.006f + t1 + f.Phase) * MathF.Cos(f.Y * 0.008f - t2);
            float flutter = MathF.Sin(day * MathF.Round((1.1f + f.Z) * 100) / 100 + f.Phase);
            float tx = f.Z * (air + swirl * (22 + 230 * storm) + flutter * 16);
            float ty = f.Z * (95 + 40 * MathF.Sin(f.Phase * 3) + 300 * storm + swirl * 130 * storm);
            f.VX += (tx - f.VX) * ease; f.VY += (ty - f.VY) * ease;
            float was = f.Y; f.X += f.VX * dt; f.Y += f.VY * dt; f.Rot += f.Spin * dt * (1 + 3 * storm);
            // A third of the flakes fly in the plane of the windows; the rest pass in front of them.
            if (caps != null && i % 3 == 0 && f.Size < 8 && caps.Catch(f.X, was, f.Y, f.Size)) { f.Y = y0; f.X = x0 + R() * w; f.Fade = 0; continue; }
            if (wall != null && i % 6 == 0 && f.Size < 8 && wall.Catch(f.X, was, f.Y, f.Size)) { f.Y = y0; f.X = x0 + R() * w; f.Fade = 0; continue; }
            if (f.Y > y0 + h) { f.Y -= h; f.X = x0 + R() * w; }
            else if (f.Y < y0) f.Y += h;
            if (f.X > x0 + w) { f.X -= w; f.Y = y0 + R() * h; }
            else if (f.X < x0) { f.X += w; f.Y = y0 + R() * h; }
        }
    }

    public int Write(Span<FlakeInstance> to, RectangleF view, float opacity)
    {
        int n = 0; const float pad = 60;
        foreach (ref var f in Flakes.AsSpan())
        {
            if (f.Alpha <= 0 || n >= to.Length) continue;
            float x = f.X - view.X, y = f.Y - view.Y;
            if (x < -pad || y < -pad || x > view.Width + pad || y > view.Height + pad) continue;
            to[n++] = new FlakeInstance
            {
                X = x, Y = y, Size = f.Size, Rot = f.Rot, VX = f.VX, VY = f.VY, Shape = f.Shape,
                Alpha = f.Alpha * opacity * (f.Z < 0.5f ? 0.65f : f.Z < 0.8f ? 0.9f : 0.5f), Soft = f.Z > 0.8f ? (f.Z - 0.8f) * 1.6f : 0
            };
        }
        return n;
    }
}
