using Microsoft.Win32;
using Snowfall.Core;
using Snowfall.Platform;
using Snowfall.Render;
using Timer = System.Windows.Forms.Timer;
namespace Snowfall;

sealed class App : ApplicationContext
{
    sealed class HotkeyWindow : NativeWindow { public Action<int>? Pressed; public HotkeyWindow() => CreateHandle(new CreateParams()); protected override void WndProc(ref Message m) { if (m.Msg == Native.WM_HOTKEY) Pressed?.Invoke((int)m.WParam); base.WndProc(ref m); } }

    readonly string _path = Path.Combine(AppContext.BaseDirectory, "settings.json");
    readonly Settings _s; readonly NotifyIcon _tray; readonly HotkeyWindow _keys = new(); readonly InputGuard _guard = new(); readonly AudioListener _audio; readonly SoundOutput _sound = new(); readonly WallpaperScout _wallpapers;
    readonly Timer _tick = new() { Interval = 30 }, _rebuild = new() { Interval = 1200 };
    readonly Icon _on = SnowIcon(Color.White), _off = SnowIcon(Color.FromArgb(120, 130, 140)); readonly List<Action> _refresh = new();
    volatile World _world = null!; List<ScreenRenderer> _screens = new(); Rectangle[] _bounds = []; long _uiTick, _lastSound = -100000, _lastSlow, _lastTick; uint _lastInput; Stage _stage; bool _locked, _odd; string _films = "";
    readonly bool _stats = Environment.GetEnvironmentVariable("SNOWFALL_STATS") == "1"; long _statAt; int[] _statFrames = [];

    public App()
    {
        _s = Settings.Load(_path); Build();
        _audio = new AudioListener(Hear, () => _s.AudioDevice) { OwnSound = () => _sound.Own.Heard(SoundOutput.Now) };
        _wallpapers = new WallpaperScout(() => _world, () => _s.Enabled && _s.Snow && _s.Wallpaper && !_locked);
        _guard.Healthy = () => { long now = Environment.TickCount64; if (now - Interlocked.Read(ref _uiTick) > 1800) return false; foreach (var r in _screens) if (now - r.LastFrame > 1800) return false; return true; };
        _tray = new NotifyIcon { Text = "Снегопад", ContextMenuStrip = Menu(), Visible = true }; _tray.DoubleClick += (_, _) => Toggle(); _tray.BalloonTipClicked += (_, _) => { if (_offer) UpdateCheck.Open(); }; Refresh();
        Hotkeys();
        _tick.Tick += (_, _) => Tick(); _tick.Start();
        _rebuild.Tick += (_, _) => { _rebuild.Stop(); Log.Write("Displays changed or PC resumed"); Build(); };
        SystemEvents.DisplaySettingsChanged += OnDisplays; SystemEvents.PowerModeChanged += OnPower; SystemEvents.SessionSwitch += OnSession; SystemEvents.UserPreferenceChanged += OnPreference;
    }

    long _nextAsk = Environment.TickCount64 + 60_000; bool _asking, _offer;
    /// <param name="asked">The user wants an answer in any case; otherwise only a new version is worth a word, once.</param>
    async void AskUpdates(bool asked)
    {
        if (_asking) return; _asking = true; _nextAsk = Environment.TickCount64 + 24 * 3600_000L;
        try
        {
            var latest = await UpdateCheck.Latest(); if (_gone) return; bool newer = latest > UpdateCheck.Mine;
            if (asked ? newer : _s.Updates && Release.Tell(UpdateCheck.Mine, latest, _s.ToldVersion))
            { _offer = true; _tray.ShowBalloonTip(10000, $"Вышла версия {latest}", $"У тебя {UpdateCheck.Mine}. Нажми сюда, чтобы открыть страницу загрузки.", ToolTipIcon.Info); _s.ToldVersion = latest!.ToString(3); Changed(); }
            else if (asked) { _offer = false; _tray.ShowBalloonTip(6000, "Снегопад", latest == null ? "Не получилось узнать о новых версиях. Проверь интернет и попробуй позже." : $"Новых версий нет, у тебя {UpdateCheck.Mine}.", ToolTipIcon.Info); }
        }
        catch (Exception e) { Log.Write("Updates: " + e.Message); }
        finally { _asking = false; }
    }
    bool _gone;

    /// <summary>What the PC plays, without our own wind in it.</summary>
    void Hear(float loud, float bass, float dt)
    {
        if (_audio?.HearsUs ?? true) (loud, bass) = _sound.Own.Remove(loud, bass, SoundOutput.Now);
        _world.PushAudio(loud, bass, dt);
    }

    void Build()
    {
        var old = _screens; _screens = new(); foreach (var r in old) r.Dispose();
        _bounds = Screen.AllScreens.Select(s => s.Bounds).ToArray(); var area = _bounds.Aggregate(Rectangle.Union);
        _world = new World(area, _s) { Idle = Native.IdleSeconds, Cursor = () => Native.GetCursorPos(out var p) ? new PointF(p.X, p.Y) : null, BassHertz = () => _audio?.BassHertz ?? 0, MouseDown = () => Native.GetAsyncKeyState(SystemInformation.MouseButtonsSwapped ? 2 : 1) < 0 }; _world.SetFilms(Views(), new bool[_bounds.Length]);
        _screens = _bounds.Select(b => new ScreenRenderer(b, _world) { Paused = _locked }).ToList(); _statFrames = new int[_screens.Count];
    }
    RectangleF[] Views() => _bounds.Select(b => (RectangleF)b).ToArray();

    void OnPreference(object? o, UserPreferenceChangedEventArgs e) { if (e.Category == UserPreferenceCategory.Desktop) _wallpapers.Wake(); } // a new wallpaper, among others
    void OnDisplays(object? o, EventArgs e) { _rebuild.Stop(); _rebuild.Start(); }
    void OnPower(object? o, PowerModeChangedEventArgs e) { if (e.Mode == PowerModes.Resume) { _rebuild.Stop(); _rebuild.Start(); } }
    void OnSession(object? o, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock) { _locked = true; _world.Thaw(); } else if (e.Reason == SessionSwitchReason.SessionUnlock) _locked = false; else return;
        foreach (var r in _screens) r.Paused = _locked;
    }

    void Tick()
    {
        long now = Environment.TickCount64; float dt = Math.Min(0.2f, (now - _lastTick) / 1000f); _lastTick = now; Interlocked.Exchange(ref _uiTick, now);
        bool ice = _world.WatchesInput && !_locked; _guard.Swallow = _world.BlocksInput; _guard.Set(ice);
        float effort = _guard.TakeEffort(); uint input = Native.LastInputTick();
        // Windows hides input meant for administrator windows from hooks, but its time still moves: let that melt the ice too.
        if (ice && input != _lastInput && now - _guard.LastSeen > 1000) effort += 0.3f * dt;
        _lastInput = input; if (effort > 0) _world.AddEffort(effort);
        foreach (var r in _screens) r.UpdateCapture(_locked ? default : _world.Read([], r.View));
        if (_world.Stage is var st && st != _stage) { Log.Write($"Stage {_stage} -> {st}"); _stage = st; }
        var scene = _world.Listen(); if (_locked) scene.Presence = 0; _sound.Mixer.Set(scene, dt); if (!_sound.Mixer.Silent) _sound.Wake();
        if ((_odd = !_odd) && !_locked && _s.Enabled && _s.Snow && (_s.Caps || _s.Drift)) _world.SetWindows(WindowScout.Look(_s.Caps, _s.Drift));
        if (now - _lastSlow < 500) return; _lastSlow = now; if (_s.Updates && !_locked && now > _nextAsk) AskUpdates(false);

        _audio.WatchAll = _s.Freeze && _s.SkipFullscreen && Native.IdleSeconds() > 5; // a film may play on another output than the music
        if (_world.Playing || _audio.AnySound) _lastSound = now;
        bool film = _s.SkipFullscreen && now - _lastSound < 20000;
        var films = film ? FullscreenDetector.Covered(_bounds) : new bool[_bounds.Length]; _world.SetFilms(Views(), films);
        string seen = string.Join(",", films); if (seen != _films) { Log.Write("Fullscreen video per monitor: " + seen); _films = seen; }
        if (_s.Enabled) foreach (var r in _screens) r.Window.KeepOnTop();
        if (_stats && now - _statAt > 2000)
        {
            Log.Write($"fps {string.Join("/", _screens.Select((r, i) => { int d = r.Frames - _statFrames[i]; _statFrames[i] = r.Frames; return (d * 1000.0 / (now - _statAt)).ToString("0"); }))} paint/present ms {string.Join(" ", _screens.Select(r => $"{r.PaintMs:0.0}/{r.PresentMs:0}"))} storm {_world.Storm:0.00} snow {_world.Amount.Factor:0.00} playing {_world.Playing} cpu {System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime.TotalSeconds:0.0}s"); _statAt = now;
        }
    }

    // ---- tray and hotkeys ----
    void Changed() { if (!_s.Save(_path)) Log.Write("Settings not saved"); Refresh(); }
    void Refresh() { foreach (var a in _refresh) a(); _tray.Icon = _s.Enabled ? _on : _off; _tray.Text = _s.Enabled ? "Снегопад" : "Снегопад (выключен)"; }
    void Toggle() { _s.Enabled = !_s.Enabled; if (!_s.Enabled) _world.Thaw(); Changed(); }
    void Strength(int by) { _s.Strength += by; _s.Fit(); Changed(); }
    void Freeze() { if (!_s.Enabled) { _s.Enabled = true; Changed(); } _world.FreezeNow(); }

    internal ContextMenuStrip TrayMenu => _tray.ContextMenuStrip!;
    internal Settings Current => _s;
    internal World World => _world;

    ContextMenuStrip Menu()
    {
        // Switches sit in groups that stay open, so several can be flipped at once.
        var m = new ContextMenuStrip(); var into = m.Items; bool stay = false; m.Opening += (_, _) => stay = false;
        void Keep(ToolStripDropDown d) => d.Closing += (_, e) => { if (stay && e.CloseReason == ToolStripDropDownCloseReason.ItemClicked) e.Cancel = true; };
        void Group(string text, Action fill) { var top = new ToolStripMenuItem(text); m.Items.Add(top); into = top.DropDownItems; fill(); into = m.Items; Keep(top.DropDown); _refresh.Add(() => top.Enabled = _s.Enabled); }
        Keep(m);
        void Flag(string text, Func<bool> get, Action<bool> set, Action? after = null, Func<bool>? needs = null, bool always = false)
        { var i = new ToolStripMenuItem(text); i.Click += (_, _) => { set(!get()); after?.Invoke(); Changed(); }; _refresh.Add(() => { i.Checked = get(); i.Enabled = always || _s.Enabled && (needs?.Invoke() ?? true); }); i.MouseDown += (_, _) => stay = true; into.Add(i); }
        void Choice(string text, string[] names, Func<int> get, Action<int> set, Func<int, bool>? can = null)
        {
            var top = new ToolStripMenuItem(text); m.Items.Add(top);
            for (int k = 0; k < names.Length; k++) { int v = k; var i = new ToolStripMenuItem(names[k]); i.MouseDown += (_, _) => stay = false; i.Click += (_, _) => { set(v); Changed(); }; top.DropDownItems.Add(i); _refresh.Add(() => { i.Checked = get() == v; i.Enabled = can?.Invoke(v) ?? true; }); }
        }
        void Act(string text, string keys, Action a) { var i = new ToolStripMenuItem(text) { ShortcutKeyDisplayString = keys }; i.MouseDown += (_, _) => stay = false; i.Click += (_, _) => a(); m.Items.Add(i); }
        var all = new ToolStripMenuItem("Всё включено") { ShortcutKeyDisplayString = "Ctrl+Alt+S" }; all.MouseDown += (_, _) => stay = false; all.Click += (_, _) => Toggle(); _refresh.Add(() => all.Checked = _s.Enabled); m.Items.Add(all); m.Items.Add(new ToolStripSeparator());
        Group("Музыка", () =>
        {
            Flag("Буря под музыку", () => _s.Music, v => { _s.Music = v; _s.Fit(); }); bool Music() => _s.Music;
            Flag("Белая мгла на громких местах", () => _s.Whiteout, v => _s.Whiteout = v, needs: Music); Flag("Снег подпрыгивает от баса", () => _s.Shake, v => _s.Shake = v, needs: Music);
        });
        Group("Эффекты", () =>
        {
            Flag("Падающий снег", () => _s.Snow, v => _s.Snow = v); Flag("Снег на окнах", () => _s.Caps, v => _s.Caps = v, needs: () => _s.Snow); Flag("Сугроб на панели задач", () => _s.Drift, v => _s.Drift = v, needs: () => _s.Snow); Flag("Снег на обоях", () => _s.Wallpaper, v => _s.Wallpaper = v, () => _wallpapers.Wake(), needs: () => _s.Snow);
            Flag("Экран замерзает без движения", () => _s.Freeze, v => _s.Freeze = v, () => _world.Thaw()); Flag("При видео на весь экран только иней по краям", () => _s.SkipFullscreen, v => _s.SkipFullscreen = v, needs: () => _s.Freeze);
        });
        Group("Звуки", () =>
        {
            Flag("Ветер", () => _s.SoundWind, v => _s.SoundWind = v, needs: () => _s.Snow); Flag("Лопатка, снег, лёд и Свен", () => _s.SoundEffects, v => _s.SoundEffects = v);
            into.Add(new ToolStripSeparator()); string[] loud = ["Тихо", "Средне", "Громко"];
            for (int k = 0; k < 3; k++) { int v = k; Flag(loud[k], () => _s.SoundVolume == v, _ => _s.SoundVolume = v, needs: () => _s.SoundWind || _s.SoundEffects); }
        });
        Flag("Лопатка", () => _s.Shovel, v => _s.Shovel = v, needs: () => _s.Snow && _s.Drift);
        m.Items.Add(new ToolStripSeparator());
        Choice("Сколько снега", ["Авто", "Слабо", "Средне", "Сильно"], () => _s.Strength + 1, v => _s.Strength = v - 1, v => v > 0 || _s.Music);
        Choice("Прозрачность снежинок", ["Обычные", "Полупрозрачные", "Едва заметные"], () => _s.FlakeFade, v => _s.FlakeFade = v);
        Choice("Когда замерзает экран", ["Быстро (30 с, 1 и 2 мин)", "Обычно (1, 2 и 4 мин)", "Долго (3, 6 и 12 мин)"], () => _s.FreezeSpeed, v => _s.FreezeSpeed = v);
        var sound = new ToolStripMenuItem("Аудиоустройство"); m.Items.Add(sound); _refresh.Add(() => sound.Enabled = _s.Enabled && _s.Music); sound.DropDownItems.Add("…"); sound.DropDownOpening += (_, _) => FillSound(sound);
        m.Items.Add(new ToolStripSeparator());
        Act("Проверить обновления", "", () => AskUpdates(true)); Flag("Сообщать о новых версиях", () => _s.Updates, v => _s.Updates = v, always: true); m.Items.Add(new ToolStripSeparator());
        Act("Позвать ветер", "", () => _world.CallWind()); Act("Заморозить сейчас", "Ctrl+Alt+F", Freeze); Act("Выход", "", ExitThread); return m;
    }

    /// <summary>Outputs come and go, so the list is made anew each time it opens. Not at start: asking Windows takes a while.</summary>
    internal void FillSound(ToolStripMenuItem top)
    {
        var all = AudioListener.Outputs(); var old = top.DropDownItems.Cast<ToolStripItem>().ToArray(); top.DropDownItems.Clear(); foreach (var o in old) o.Dispose();
        void Add(string text, string id, string name)
        {
            var i = new ToolStripMenuItem(text.Replace("&", "&&")) { Checked = _s.AudioDevice == id };
            i.Click += (_, _) => { _s.AudioDevice = id; _s.AudioName = name; foreach (var o in top.DropDownItems.OfType<ToolStripMenuItem>()) o.Checked = o == i; Changed(); }; top.DropDownItems.Add(i);
        }
        Add("Как в Windows (по умолчанию)", "", ""); top.DropDownItems.Add(new ToolStripSeparator()); foreach (var (id, name) in all) Add(id == _audio.Busy ? name + " (занято, слушаю основное)" : name, id, name);
        if (_s.AudioDevice != "" && all.All(d => d.Id != _s.AudioDevice)) Add(_s.AudioName + " (отключено)", _s.AudioDevice, _s.AudioName);
    }

    void Hotkeys()
    {
        (string name, uint vk, Action run)[] all = [("S", 0x53, Toggle), ("F", 0x46, Freeze), ("X", 0x58, () => _world.Thaw()), ("↑", 0x26, () => Strength(1)), ("↓", 0x28, () => Strength(-1))];
        _keys.Pressed = id => { if (id >= 0 && id < all.Length) all[id].run(); };
        var busy = new List<string>(); for (int i = 0; i < all.Length; i++) if (!Native.RegisterHotKey(_keys.Handle, i, 0x4003, all[i].vk)) busy.Add("Ctrl+Alt+" + all[i].name);
        if (busy.Count == 0) return; Log.Write("Busy hotkeys: " + string.Join(", ", busy));
        _offer = false; _tray.ShowBalloonTip(6000, "Снегопад", "Заняты другой программой: " + string.Join(", ", busy) + ". Остальное работает, всё есть в меню.", ToolTipIcon.Info);
    }

    static Icon SnowIcon(Color c)
    {
        using var b = new Bitmap(32, 32); using var g = Graphics.FromImage(b); g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; g.TranslateTransform(16, 16);
        using var shade = new Pen(Color.FromArgb(150, 30, 70, 120), 5.5f); using var p = new Pen(c, 2.8f);
        foreach (var pen in new[] { shade, p }) for (int i = 0; i < 6; i++) { g.DrawLine(pen, 0, 0, 0, -14); g.DrawLine(pen, 0, -7, 4.5f, -11.5f); g.DrawLine(pen, 0, -7, -4.5f, -11.5f); g.RotateTransform(60); }
        return Icon.FromHandle(b.GetHicon());
    }

    protected override void ExitThreadCore()
    {
        _gone = true; _tick.Stop(); _rebuild.Stop(); _guard.Dispose(); _tray.Visible = false; SystemEvents.DisplaySettingsChanged -= OnDisplays; SystemEvents.PowerModeChanged -= OnPower; SystemEvents.SessionSwitch -= OnSession; SystemEvents.UserPreferenceChanged -= OnPreference; _wallpapers.Dispose();
        for (int i = 0; i < 5; i++) Native.UnregisterHotKey(_keys.Handle, i);
        _sound.Dispose(); _audio.Dispose(); foreach (var r in _screens) r.Dispose(); base.ExitThreadCore();
    }
}
