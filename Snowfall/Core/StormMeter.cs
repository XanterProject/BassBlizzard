namespace Snowfall.Core;

/// <summary>Turns loudness and bass into storm strength and short whiteouts.</summary>
public sealed class StormMeter
{
    const float Silence = 0.002f, PeakEvery = 8f, PeakMax = 0.85f;
    float _ref = 0.02f, _level, _bass, _fast, _slow, _sinceData = 10, _sincePeak = PeakEvery, _heard;
    float _thud, _hum, _sinceKick = 1, _kick; bool _pendingPeak;

    public float Storm { get; private set; }
    public float Whiteout { get; private set; }
    public bool PeakStarted { get; private set; }
    public bool Playing => _sinceData < 1f && _level > Silence;

    /// <summary>Strength of a bass hit since the last call, 0 if there was none.</summary>
    public float TakeKick() { float k = _kick; _kick = 0; return k; }

    static float Follow(float v, float target, float dt, float tau) => v + (target - v) * (1 - MathF.Exp(-dt / tau));

    public void Push(float rms, float bass, float dt)
    {
        if (!float.IsFinite(rms) || !float.IsFinite(bass)) return;
        dt = Math.Clamp(dt, 0, 0.2f);
        _sinceData = 0;
        // Reference loudness follows the music over ~20 s, so the volume knob does not matter.
        _ref = Math.Max(0.01f, Follow(_ref, rms, dt, rms > _ref ? 0.25f : 20f));
        _level = Follow(_level, rms, dt, 0.5f);
        _bass = Follow(_bass, bass, dt, 0.5f);
        _fast = Follow(_fast, rms, dt, 0.18f);
        _slow = Follow(_slow, rms, dt, 1.6f);
        // A bass hit is a jump above the recent bass, so an even hum does not count.
        _thud = Follow(_thud, bass, dt, 0.02f); _hum = Follow(_hum, bass, dt, 0.4f); _sinceKick += dt;
        float punch = _thud / _ref;
        if (rms > Silence && _heard > 0.5f && _thud > _hum * 1.35f && punch > 0.3f && _sinceKick > 0.18f)
        { _sinceKick = 0; _kick = Math.Clamp(punch * (0.45f + 0.55f * Math.Clamp((20 * MathF.Log10(rms) + 40) / 28, 0, 1)), 0.2f, 1); }
        _heard = rms > Silence ? _heard + dt : 0;
        if (_heard > 3 && _fast > _slow * 1.35f && Storm > 0.4f && _sincePeak >= PeakEvery) _pendingPeak = true;
    }

    public void Advance(float dt)
    {
        dt = Math.Clamp(dt, 0, 0.1f);
        _sinceData += dt; _sincePeak += dt; PeakStarted = false;
        // Windows sends no loopback data at all while nothing plays.
        if (_sinceData > 0.3f) { _level = Follow(_level, 0, dt, 0.2f); _bass = Follow(_bass, 0, dt, 0.2f); _fast = _slow = _level; _heard = 0; }

        float target = 0;
        if (_level > Silence)
        {
            float level = _level / _ref, bass = _bass / _ref;
            // Any even track is loud next to itself, so bass and real loudness decide how wild it gets.
            float loud = Math.Clamp((20 * MathF.Log10(_level) + 40) / 28, 0, 1);
            target = Math.Clamp((0.25f * level * level + 1.05f * bass) * (0.55f + 0.45f * loud), 0, 1);
        }
        Storm = Follow(Storm, target, dt, target > Storm ? 1.1f : 1.3f);
        if (Storm < 0.0005f) Storm = 0;

        if (_pendingPeak) { _pendingPeak = false; _sincePeak = 0; PeakStarted = true; }
        float t = _sincePeak;
        float env = t < 0.35f ? t / 0.35f : t < 1.1f ? 1 : t < 2.1f ? 1 - (t - 1.1f) : 0;
        Whiteout = PeakMax * env * env * (3 - 2 * env);
    }
}
