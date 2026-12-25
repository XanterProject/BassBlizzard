using System.Runtime.InteropServices;
namespace Snowfall.Platform;

/// <summary>Low-level hooks that exist only while a screen is an ice block. Measures shaking and optionally swallows input.</summary>
sealed class InputGuard : IDisposable
{
    readonly GuardRules _rules = new(); readonly Thread _thread; readonly ManualResetEventSlim _started = new(false);
    readonly Native.HookProc _key, _mouse; IntPtr _hk, _hm; uint _tid; bool _wanted; volatile bool _swallow; long _lastSeen; float _effort; readonly object _gate = new();

    /// <summary>False means drawing or UI is stuck: everything goes through.</summary>
    public Func<bool> Healthy = () => true;
    public long LastSeen => Interlocked.Read(ref _lastSeen);
    public bool Swallow { set => _swallow = value; }

    public InputGuard() { _key = OnKey; _mouse = OnMouse; _thread = new Thread(Loop) { IsBackground = true, Name = "input", Priority = ThreadPriority.Highest }; _thread.Start(); _started.Wait(); }

    public void Set(bool on) { if (on == _wanted) return; _wanted = on; Native.PostThreadMessageW(_tid, Native.WM_APP, on ? 1 : 0, 0); }
    public float TakeEffort() { lock (_gate) { var e = _effort; _effort = 0; return e; } }

    void Loop()
    {
        _tid = Native.GetCurrentThreadId(); Native.PeekMessageW(out _, 0, 0, 0, 0); _started.Set();
        while (Native.GetMessageW(out var m, 0, 0, 0) > 0) if (m.message == Native.WM_APP) { if (m.w != 0) Hook(); else Unhook(); }
        Unhook();
    }
    void Hook()
    {
        if (_hk != 0) return;
        var held = new List<int>(); for (int k = 1; k < 255; k++) if (Native.GetAsyncKeyState(k) < 0) held.Add(k);
        _rules.Engage(held); IntPtr mod = Native.GetModuleHandleW(0);
        _hk = Native.SetWindowsHookExW(Native.WH_KEYBOARD_LL, _key, mod, 0); _hm = Native.SetWindowsHookExW(Native.WH_MOUSE_LL, _mouse, mod, 0);
        if (_hk == 0 || _hm == 0) { Log.Write("Input hook failed: " + Marshal.GetLastWin32Error()); Unhook(); }
    }
    void Unhook() { if (_hk != 0) Native.UnhookWindowsHookEx(_hk); if (_hm != 0) Native.UnhookWindowsHookEx(_hm); _hk = _hm = 0; }
    void Add(float e) { Interlocked.Exchange(ref _lastSeen, Environment.TickCount64); if (e > 0) lock (_gate) _effort += e; }
    bool Block => _swallow && Healthy();

    IntPtr OnKey(int code, IntPtr w, IntPtr l)
    {
        if (code == 0)
        {
            var k = Marshal.PtrToStructure<Native.KBDLL>(l);
            if (k.vk != 0xFF)
            {
                bool block = Block; var v = _rules.OnKey(k.vk, (k.flags & 0x80) == 0, block); Add(v.Effort);
                if (block)
                {
                    if (v.Swallow) return 1;
                    if (v.Mask) { Native.keybd_event(0xFF, 0, 0, 0); Native.keybd_event(0xFF, 0, 2, 0); } // so a lone Win or Alt opens no menu
                }
            }
        }
        return Native.CallNextHookEx(0, code, w, l);
    }

    IntPtr OnMouse(int code, IntPtr w, IntPtr l)
    {
        if (code == 0)
        {
            var m = Marshal.PtrToStructure<Native.MSLL>(l); Verdict v = default; bool block = Block;
            switch ((int)w)
            {
                case 0x200: Native.GetCursorPos(out var c); Add(MathF.Min(400, MathF.Sqrt((float)(m.pt.X - c.X) * (m.pt.X - c.X) + (float)(m.pt.Y - c.Y) * (m.pt.Y - c.Y))) / 9000f); break;
                case 0x201: v = _rules.OnButton(1, true, block); break;
                case 0x202: v = _rules.OnButton(1, false, block); break;
                case 0x204: v = _rules.OnButton(2, true, block); break;
                case 0x205: v = _rules.OnButton(2, false, block); break;
                case 0x207: v = _rules.OnButton(4, true, block); break;
                case 0x208: v = _rules.OnButton(4, false, block); break;
                case 0x20B: v = _rules.OnButton(m.data >> 16 == 1 ? 5 : 6, true, block); break;
                case 0x20C: v = _rules.OnButton(m.data >> 16 == 1 ? 5 : 6, false, block); break;
                default: v = new Verdict(true, 0.02f); break; // wheel
            }
            if ((int)w != 0x200) Add(v.Effort);
            if (v.Swallow && block) return 1;
        }
        return Native.CallNextHookEx(0, code, w, l);
    }
    public void Dispose() { Native.PostThreadMessageW(_tid, Native.WM_QUIT, 0, 0); _thread.Join(1000); }
}
