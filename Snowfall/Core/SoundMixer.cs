namespace Snowfall.Core;

/// <summary>What there is to hear right now. Amounts are what happened since the previous look.</summary>
public struct SoundScene
{
    /// <summary>Speed of the wind that moves the flakes, in pixels per second, near the left and the right end of the desktop.</summary>
    public float WindLeft, WindRight;
    /// <summary>0 when everything has to be silent: the snow is off, a film is on, nobody is there.</summary>
    public float Snow, Presence;
    public bool Music, Winds, Effects; public float Volume;
    public Heard Snowy; public Stage Stage; public float Crack, BlowTime, BlowDir;
}

/// <summary>Snow moved by hand or fallen. Places run from -1, left, to 1, right.</summary>
public struct Heard { public float Fell, FellAt, Dug, DugAt, Thrown, Poured; }

/// <summary>Turns the scene into sound. No device here, so it can be tested. One thread sets the scene, another one renders.</summary>
public sealed class SoundMixer
{
    public const int Rate = 44100;
    public sealed record Clip(short[] Data, int Channels, int Rate);
    struct Voice { public Clip Clip; public double At, Step, End; public float Left, Right; public int Wait; public bool Swap, Grain; public double From; }

    readonly object _lock = new(); readonly Func<string, Clip> _bank; readonly Dictionary<string, Clip> _clips = new(); readonly List<Voice> _voices = new(); readonly Random _rng;
    static readonly string[] Winds = ["wind_low", "wind_high", "wind_whistle", "wind_chimney"];
    readonly double[] _loop = new double[4]; readonly float[] _want = new float[8], _gain = new float[8];
    float _others = 1, _duck = 1, _dug, _nextDig, _nextFall, _fell, _cracked; double _time; Stage _stage; bool _blowing;

    public SoundMixer(Func<string, Clip> bank, int seed = 0) { _bank = bank; _rng = seed == 0 ? new Random() : new Random(seed); }

    public int Voices { get { lock (_lock) return _voices.Count; } }
    /// <summary>Nothing sounds and nothing is about to.</summary>
    public bool Silent { get { lock (_lock) return _voices.Count == 0 && _want.All(w => w == 0) && _gain.All(g => g < 1e-4f); } }

    Clip Get(string name) { if (!_clips.TryGetValue(name, out var c)) _clips[name] = c = _bank(name); return c; }
    float R() => _rng.NextSingle();

    void Play(string name, float gain, float at, float speed = 1, float wait = 0, float length = 0, bool swap = false, float skip = 0)
    {
        if (_voices.Count > 60) return; var c = Get(name); double step = speed * c.Rate / Rate, n = c.Data.Length / c.Channels, from = skip * c.Rate, end = n;
        if (length > 0 && length * c.Rate < n) { from = R() * (n - length * c.Rate); end = from + length * c.Rate; }
        if (from >= n - 1) return; float a = (Math.Clamp(at, -1, 1) * 0.7f + 1) * MathF.PI / 4;
        _voices.Add(new Voice { Clip = c, At = from, From = from, End = end, Step = step, Left = gain * MathF.Cos(a) * 1.3f, Right = gain * MathF.Sin(a) * 1.3f, Wait = (int)(wait * Rate), Swap = swap, Grain = length > 0 });
    }
    string One(string set, int count) => set + _rng.Next(count);
    float Vary(float by) => 1 + by * (2 * R() - 1);

    /// <summary>Called about 30 times a second.</summary>
    public void Set(in SoundScene s, float dt)
    {
        lock (_lock)
        {
            _time += dt; float on = s.Snow * s.Presence * s.Volume; bool effects = s.Effects && on > 0;
            _duck += ((s.Music ? 1f : 0) - _duck) * (1 - MathF.Exp(-dt / 0.6f)); _others = 1 - 0.45f * _duck; // music comes first
            float wind = s.Winds ? on * (1 - 0.5f * _duck) * (s.Stage >= Stage.Ice ? 0.45f : 1) : 0;
            for (int e = 0; e < 2; e++)
            {
                float k = Force(e == 0 ? s.WindLeft : s.WindRight), turn = 0.5f + 0.5f * MathF.Sin((float)(_time * 0.75) - 1 + e * 0.8f);
                // Strength is heard in the voice of the wind, not in its loudness: a hush, then a rush of air, then howling. Calm snow is nearly silent.
                float rush = wind * 0.14f * MathF.Pow(k, 1.6f), howl = wind * 0.11f * MathF.Pow(k, 2.2f);
                _want[e] = wind * (0.006f + 0.10f * k); _want[2 + e] = rush;
                _want[4 + e] = howl * MathF.Sqrt(turn); _want[6 + e] = howl * MathF.Sqrt(1 - turn);
            }
            _nextDig -= dt; _nextFall -= dt; if (!effects) { _dug = _fell = 0; _stage = s.Stage; _blowing = s.BlowTime >= 0; _cracked = s.Crack; return; }
            float g = on * _others; var h = s.Snowy;

            // Digging: overlapping pieces of real steps in snow, as long as the blade moves.
            _dug += h.Dug + 0.5f * h.Poured;
            if (_dug > 4 && _nextDig <= 0)
            {
                float loud = 0.05f + 0.13f * MathF.Sqrt(Math.Min(1, _dug / 120)); Play(R() < 0.65f ? One("wet", 9) : One("icy", 8), g * loud, h.DugAt, 0.9f * Vary(0.1f), length: 0.13f + 0.11f * R());
                _dug = 0; _nextDig = 0.06f + 0.04f * R();
            }
            if (_dug > 0 && h.Dug + h.Poured == 0) _dug = Math.Max(0, _dug - 20 * dt);
            if (h.Thrown > 0.06f) Play(One("throw", 2), g * 0.28f * MathF.Sqrt(Math.Min(1, h.Thrown)), h.DugAt, Vary(0.07f));

            _fell += h.Fell;
            if (_fell > 150 && _nextFall <= 0) // a window moved: all of its snow comes off, once
            {
                float loud = g * (0.05f + 0.12f * MathF.Sqrt(Math.Min(1, _fell / 5000))); _fell = 0; _nextFall = 0.35f;
                for (int i = 0; i < 3; i++) Play(One("soft", 9), loud * (i == 0 ? 1 : i == 1 ? 0.5f : 0.3f), h.FellAt, Vary(0.1f), i * 0.1f + 0.03f * R());
            }
            else if (h.Fell == 0) _fell = Math.Max(0, _fell - 300 * dt);

            if (s.Stage != _stage)
            {
                if (s.Stage is Stage.Frost or Stage.Rime or Stage.Ice && _stage != Stage.Breaking && s.Stage > _stage)
                {
                    int hard = s.Stage - Stage.Frost; float loud = g * (0.2f + 0.09f * hard); float at = 0.6f * (2 * R() - 1);
                    Play(One("icy", 8), loud, at, 1.05f * Vary(0.06f)); for (int i = 0; i < 2 + hard; i++) Play(One("ice", 4), loud * (0.25f + 0.25f * R()), at, Vary(0.1f), 0.015f + i * 0.07f + 0.03f * R());
                }
                if (s.Stage == Stage.Breaking) Shatter(g * 0.42f);
                _stage = s.Stage;
            }
            if (s.Stage == Stage.Ice && s.Crack > _cracked + 0.13f) { _cracked = s.Crack; Play(One("ice", 4), g * (0.12f + 0.2f * s.Crack), 1.2f * (R() - 0.5f), 0.95f * Vary(0.08f)); }
            if (s.Crack < _cracked) _cracked = s.Crack;

            bool blows = s.BlowTime >= 0; if (blows && !_blowing) Play("sven", g * 0.5f, 0, swap: s.BlowDir < 0, skip: s.BlowTime); _blowing = blows;
        }
    }

    static float Force(float speed) => MathF.Pow(Math.Clamp(MathF.Abs(speed) / 1100, 0, 1), 0.6f);

    void Shatter(float g)
    {
        Play("ice0", g, -0.2f, 0.7f); Play("ice1", g * 0.9f, 0.3f, 0.62f); Play("shard4", g * 0.9f, 0, 0.75f, 0.01f);
        for (int i = 0; i < 9; i++) Play(One("shard", 5), g * 0.6f * (1 - i / 11f), 1.9f * (R() - 0.5f), 0.95f * Vary(0.15f), 0.12f + i * 0.13f + 0.08f * R());
        for (int i = 0; i < 4; i++) Play(One("icy", 8), g * 0.22f, 1.6f * (R() - 0.5f), 1.1f * Vary(0.1f), 0.7f + i * 0.22f);
    }

    static float Read(Clip c, double at, int channel)
    {
        int n = c.Data.Length / c.Channels, i = (int)at; if (i >= n) return 0; float f = (float)(at - i); int j = i + 1 < n ? i + 1 : i;
        return (c.Data[i * c.Channels + channel] * (1 - f) + c.Data[j * c.Channels + channel] * f) / 32768f;
    }

    /// <summary>Fills left and right samples in turns.</summary>
    public void Render(Span<float> to)
    {
        lock (_lock)
        {
            to.Clear(); float glide = 1 - MathF.Exp(-1f / (Rate * 0.12f)); int frames = to.Length / 2;
            for (int w = 0; w < 4; w++)
            {
                int l = w * 2, r = l + 1; if (_want[l] == 0 && _want[r] == 0 && _gain[l] < 1e-4f && _gain[r] < 1e-4f) { _gain[l] = _gain[r] = 0; continue; }
                var c = Get(Winds[w]); int n = c.Data.Length; double step = (double)c.Rate / Rate, half = n * 0.43, at = _loop[w];
                for (int i = 0; i < frames; i++)
                {
                    _gain[l] += (_want[l] - _gain[l]) * glide; _gain[r] += (_want[r] - _gain[r]) * glide;
                    double b = at + half; if (b >= n) b -= n; to[2 * i] += Loop(c, at) * _gain[l]; to[2 * i + 1] += Loop(c, b) * _gain[r]; // two places of one recording make it wide
                    if ((at += step) >= n) at -= n;
                }
                _loop[w] = at;
            }
            for (int v = _voices.Count - 1; v >= 0; v--)
            {
                var q = _voices[v]; int i = Math.Min(frames, q.Wait); q.Wait -= i; bool two = q.Clip.Channels == 2;
                for (; i < frames && q.At < q.End; i++, q.At += q.Step)
                {
                    float a = Read(q.Clip, q.At, 0), b = two ? Read(q.Clip, q.At, 1) : a; if (q.Swap) (a, b) = (b, a);
                    if (q.Grain) { float e = MathF.Sqrt(MathF.Sin(MathF.PI * (float)((q.At - q.From) / (q.End - q.From)))); a *= e; b *= e; }
                    to[2 * i] += a * q.Left; to[2 * i + 1] += b * q.Right;
                }
                if (q.At >= q.End) _voices.RemoveAt(v); else _voices[v] = q;
            }
            for (int i = 0; i < to.Length; i++) { float x = to[i], m = MathF.Abs(x); if (m > 0.7f) to[i] = MathF.CopySign(0.7f + 0.28f * MathF.Tanh((m - 0.7f) / 0.28f), x); if (!float.IsFinite(to[i])) to[i] = 0; }
        }
    }
    static float Loop(Clip c, double at) { int i = (int)at, j = i + 1; if (j >= c.Data.Length) j = 0; float f = (float)(at - i); return (c.Data[i] * (1 - f) + c.Data[j] * f) / 32768f; }

    /// <summary>A plain 16-bit wave file.</summary>
    public static Clip Parse(Stream s)
    {
        using var r = new BinaryReader(s); r.ReadBytes(12); int channels = 1, rate = Rate;
        while (true)
        {
            string id = new(r.ReadChars(4)); int size = r.ReadInt32();
            if (id == "fmt ") { r.ReadInt16(); channels = r.ReadInt16(); rate = r.ReadInt32(); r.ReadBytes(size - 8); }
            else if (id == "data") { var b = r.ReadBytes(size); var d = new short[b.Length / 2]; Buffer.BlockCopy(b, 0, d, 0, d.Length * 2); return new Clip(d, channels, rate); }
            else r.ReadBytes(size);
        }
    }
}

/// <summary>
/// The program hears everything the computer plays, its own wind too. It knows how loud it was itself and takes that away,
/// otherwise the wind would feed the storm and the storm the wind.
/// </summary>
public sealed class OwnVoice
{
    const float Memory = 0.5f, Margin = 1.2f; // sound comes back a little later, by an unknown bit
    readonly object _lock = new(); readonly Queue<(double At, float Loud, float Bass)> _past = new(); float _lp1, _lp2;

    public void Played(ReadOnlySpan<float> stereo, double now)
    {
        const int Block = SoundMixer.Rate / 50; float k = 1 - MathF.Exp(-MathF.Tau * 150 / SoundMixer.Rate);
        lock (_lock)
            for (int at = 0; at < stereo.Length / 2; at += Block)
            {
                int n = Math.Min(Block, stereo.Length / 2 - at); double sum = 0, low = 0;
                for (int i = at; i < at + n; i++) { float s = (stereo[2 * i] + stereo[2 * i + 1]) / 2; _lp1 += (s - _lp1) * k; _lp2 += (_lp1 - _lp2) * k; sum += s * s; low += _lp2 * _lp2; }
                if (sum > 0) _past.Enqueue((now, (float)Math.Sqrt(sum / n), (float)Math.Sqrt(low / n)));
            }
    }

    public (float Loud, float Bass) Remove(float loud, float bass, double now)
    {
        float l = 0, b = 0;
        lock (_lock) { while (_past.Count > 0 && now - _past.Peek().At > Memory) _past.Dequeue(); foreach (var p in _past) { l = Math.Max(l, p.Loud); b = Math.Max(b, p.Bass); } }
        return (Less(loud, l), Less(bass, b));
        static float Less(float all, float own) { own *= Margin; return own <= 0 ? all : MathF.Sqrt(Math.Max(0, all * all - own * own)); }
    }
    public bool Heard(double now) { lock (_lock) { while (_past.Count > 0 && now - _past.Peek().At > Memory) _past.Dequeue(); return _past.Count > 0; } }
}
