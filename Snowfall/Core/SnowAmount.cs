namespace Snowfall.Core;

/// <summary>
/// How much snow falls. Music warms the snowfall up slowly, silence cools it down fast; the chosen strength only says between which bounds it floats.
/// The place on the way is counted in minutes of music with a good beat.
/// </summary>
public sealed class SnowAmount
{
    public const int Auto = -1;
    /// <summary>1 is about 575 flakes on a monitor in calm air; the least is some 15 single small ones.</summary>
    public const float Least = 0.026f;
    static readonly (float At, float Amount, float Bend)[] Way = [(0, Least, 1), (3, 0.45f, 1.7f), (7, 1, 1), (12, 1.8f, 1)];
    const float Patience = 10, Cooling = 12 / 60f; // seconds of silence forgiven, minutes of warmth lost in a second

    float _at = -1, _mood, _silent;

    public float Factor { get; private set; } = Least;
    public float Minutes => Math.Max(0, _at);

    public static (float From, float To) Range(int strength) => strength switch { Auto => (0, 12), 0 => (0, 3), 2 => (7, 12), _ => (3, 7) };

    static float Amount(float at)
    {
        for (int i = 1; i < Way.Length; i++)
            if (at <= Way[i].At || i == Way.Length - 1)
            { float t = Math.Clamp((at - Way[i - 1].At) / (Way[i].At - Way[i - 1].At), 0, 1); return Way[i - 1].Amount + (Way[i].Amount - Way[i - 1].Amount) * MathF.Pow(t, Way[i].Bend); }
        return Way[^1].Amount;
    }

    /// <param name="listens">False when the storm does not follow the music: the snow then stays at the upper bound.</param>
    public void Advance(float dt, int strength, bool listens, bool playing, float storm)
    {
        var (from, to) = Range(strength); if (_at < 0) _at = listens ? from : to;
        if (_at < from || _at > to || !listens) // another range was chosen: flow there
        {
            float goal = listens ? Math.Clamp(_at, from, to) : to; _at += Math.Clamp(goal - _at, -Cooling * dt, Cooling * dt);
        }
        else if (playing)
        {
            _silent = 0; _mood += (storm - _mood) * (1 - MathF.Exp(-dt / 20));
            // Dense bass warms faster; quiet music does not get to the top at all.
            float top = from + (to - from) * Math.Clamp(0.25f + 1.9f * _mood, 0, 1), speed = Math.Clamp(_mood / 0.45f, 0.3f, 1.5f) / 60;
            _at = _at <= top ? Math.Min(top, _at + speed * dt) : Math.Max(top, _at - dt / 60);
        }
        else if ((_silent += dt) > Patience) { _mood = 0; _at = Math.Max(from, _at - Cooling * dt); }
        Factor = Amount(_at);
    }

    internal void Set(float minutes) => _at = minutes;
}
