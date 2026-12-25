namespace Snowfall.Core;

/// <summary>Finds the note of the bass by timing the swings of the low-passed sound.</summary>
public sealed class BassPitch(int rate)
{
    float _size; bool _up; int _since;
    /// <summary>In hertz, 0 until a bass note was heard.</summary>
    public float Hertz { get; private set; }

    public void Feed(float low)
    {
        _size = Math.Max(MathF.Abs(low), _size * (1 - 4f / rate)); _since++;
        if (_size < 0.004f) return;
        if (_up) { if (low < -_size * 0.25f) _up = false; return; }
        if (low <= _size * 0.25f) return;
        _up = true; float f = rate / (float)_since; _since = 0;
        if (f is > 28 and < 170) Hertz = Hertz == 0 ? f : Hertz + (f - Hertz) * 0.12f;
    }
}
