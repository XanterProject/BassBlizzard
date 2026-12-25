namespace Snowfall.Core;

/// <summary>One wind for all monitors: wandering direction plus gusts that travel across the desktop.</summary>
public sealed class Wind
{
    sealed class Gust { public float Front, Dir, Power, Width; }
    readonly Random _rng;
    readonly List<Gust> _gusts = new();
    double _time;
    float _side, _sideTarget, _untilTurn, _untilGust = 6, _base, _storm;

    public Wind(int seed = 0)
    {
        _rng = seed == 0 ? new Random() : new Random(seed);
        _side = _sideTarget = _rng.Next(2) == 0 ? -1 : 1;
        _untilTurn = 25 + 30 * _rng.NextSingle();
    }

    public float GustDirection => _gusts.Count > 0 ? _gusts[^1].Dir : 0;

    public void Advance(float dt, float storm, bool peak)
    {
        dt = Math.Clamp(dt, 0, 0.1f);
        _time += dt; _storm = storm;
        if ((_untilTurn -= dt) <= 0) { _sideTarget = -_sideTarget; _untilTurn = 30 + 50 * _rng.NextSingle(); }
        // Linear glide through zero: the wind dies down before it turns.
        _side += Math.Clamp(_sideTarget - _side, -dt / 4, dt / 4);
        float breathe = 0.62f + 0.24f * (float)Math.Sin(_time * 0.23) + 0.14f * (float)Math.Sin(_time * 0.61 + 1.3);
        _base = _side * breathe * (55 + 1150 * storm * storm + 150 * storm);

        if (peak) Blow(1.6f);
        else if ((_untilGust -= dt) <= 0)
        {
            Blow(0.6f + 0.5f * _rng.NextSingle());
            _untilGust = (14 - 10 * storm) * (0.6f + 0.8f * _rng.NextSingle());
        }
        for (int i = _gusts.Count - 1; i >= 0; i--)
        {
            var g = _gusts[i];
            g.Front += g.Dir * dt * (1100 + 1500 * storm);
            if (g.Front < -9000 || g.Front > 13000) _gusts.RemoveAt(i);
        }
    }

    void Blow(float power)
    {
        float dir = _side >= 0 ? 1 : -1;
        if (_gusts.Count > 6) _gusts.RemoveAt(0);
        _gusts.Add(new Gust { Dir = dir, Power = power, Width = 1500, Front = dir > 0 ? -1500 : 5400 });
    }

    /// <summary>Gust strength at x, 0 when none is passing.</summary>
    public float GustAt(float x)
    {
        float sum = 0;
        foreach (var g in _gusts)
        {
            float behind = (g.Front - x) * g.Dir / g.Width; // 0 at the front, grows behind it
            if (behind > 0) sum += g.Power * 2.7f * behind * MathF.Exp(-behind);
        }
        return Math.Min(sum, 2);
    }

    /// <summary>Horizontal wind in px/s. Gusts scale the base wind, so a turn is always calm.</summary>
    public float At(float x) => _base * (1 + GustAt(x) * (1.5f - 0.7f * _storm));
}
