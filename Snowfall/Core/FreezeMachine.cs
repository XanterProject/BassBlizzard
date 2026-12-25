namespace Snowfall.Core;

public enum Stage { None, Frost, Rime, Ice, Breaking }

public sealed class FreezeMachine
{
    /// <summary>Frost only along the very edge of the screen, about 60 pixels: does not get in the way of a film.</summary>
    public const float Edge = 0.12f;
    const float T1 = 60, T2 = 120, T3 = 240, FrostTop = 0.35f, RimeTop = 0.72f;
    const float CrackRate = 0.32f, HealRate = 1 / 3f, BreakTime = 1.7f;
    float _timer, _active, _pending, _sinceEffort, _sinceInput = 1;
    double _lastIdle;
    bool _forced, _wasFilm;

    public Stage Stage { get; private set; }
    public float Level { get; private set; }
    public float Crack { get; private set; }
    public float Shatter { get; private set; }
    public bool BlocksInput => Stage == Stage.Ice;

    public void AddEffort(float e) { if (Stage == Stage.Ice && e > 0) { _pending = Math.Min(_pending + e, 0.12f); _sinceEffort = 0; } }

    public void FreezeNow() { if (Stage is Stage.Ice) return; _forced = true; EnterIce(); }

    public void Thaw() { Stage = Stage.None; Level = Crack = Shatter = _timer = _active = _pending = 0; _forced = false; }

    void EnterIce() { Stage = Stage.Ice; Crack = Shatter = _pending = _active = 0; _sinceEffort = 1; }

    /// <param name="film">Every monitor shows a fullscreen video: only the edge frosts over. Freezing by hand still makes ice.</param>
    public void Advance(float dt, double idle, bool enabled, bool film, float scale)
    {
        // The timer counts our own steps, so hours of sleep never count as idling.
        dt = Math.Clamp(dt, 0, 0.1f);
        bool input = idle < _lastIdle || idle < 0.03; _lastIdle = idle;
        _sinceInput = input ? 0 : _sinceInput + dt;
        if (!enabled && !_forced && Stage != Stage.None) { Thaw(); return; }

        if (film && !_forced && Stage is (Stage.Rime or Stage.Ice)) { Stage = Stage.Frost; Crack = _pending = _active = 0; }
        if (_wasFilm && !film && Stage == Stage.Frost) _timer = T1 * scale; // after the film everything starts from light frost, not from a block of ice
        _wasFilm = film;

        switch (Stage)
        {
            case Stage.None:
                Level = Math.Max(0, Level - dt / 1.2f);
                if (input || !enabled) _timer = 0; else _timer += dt;
                if (_timer >= T1 * scale) Stage = Stage.Frost;
                break;
            case Stage.Frost:
                if (input) { Melt(); break; }
                _timer += dt;
                Grow(0.04f + ((film ? Edge : FrostTop) - 0.04f) * Part(T1, T2, scale), dt);
                if (_timer >= T2 * scale && !film) Stage = Stage.Rime;
                break;
            case Stage.Rime:
                if (_sinceInput < 0.3f)
                {
                    _active += dt; Level = Math.Max(FrostTop * 0.8f, Level - dt * 0.18f);
                    if (_active >= 2) Melt();
                    break;
                }
                _active = Math.Max(0, _active - dt);
                _timer += dt;
                Grow(FrostTop + (RimeTop - FrostTop) * Part(T2, T3, scale), dt);
                if (_timer >= T3 * scale) EnterIce();
                break;
            case Stage.Ice:
                Level = Math.Min(1, Level + dt / 2.8f);
                _sinceEffort += dt;
                float use = Math.Min(_pending, dt * CrackRate); _pending -= use;
                if (_sinceEffort < 0.4f) Crack += use; else { _pending = 0; Crack = Math.Max(0, Crack - dt * HealRate); }
                if (Crack >= 1) { Crack = 1; Stage = Stage.Breaking; }
                break;
            case Stage.Breaking:
                Shatter += dt / BreakTime;
                if (Shatter >= 1) Thaw();
                break;
        }
    }

    void Melt() { Stage = Stage.None; _timer = _active = 0; }
    float Part(float a, float b, float s) => Math.Clamp((_timer / s - a) / (b - a), 0, 1);
    void Grow(float target, float dt) => Level += Math.Clamp(target - Level, -dt * 0.3f, dt * 0.3f);
}
