namespace Snowfall.Platform;

public readonly record struct Verdict(bool Swallow, float Effort = 0, bool Mask = false);

/// <summary>Decides which input reaches Windows while the screen is an ice block. No OS calls here.</summary>
public sealed class GuardRules
{
    const float PerPress = 0.045f;
    readonly HashSet<int> _heldBefore = new(), _down = new(), _passed = new();
    static bool IsWin(int k) => k is 0x5B or 0x5C;
    static bool IsCtrl(int k) => k is 0x11 or 0xA2 or 0xA3;
    static bool IsAlt(int k) => k is 0x12 or 0xA4 or 0xA5;
    static bool IsHotkey(int k) => k is 0x53 or 0x46 or 0x58 or 0x26 or 0x28; // S F X Up Down

    /// <param name="held">Keys and mouse buttons already down: their release must get through.</param>
    public void Engage(IEnumerable<int> held) { _heldBefore.Clear(); _down.Clear(); _passed.Clear(); foreach (int k in held) { _heldBefore.Add(k); _down.Add(k); } }

    public Verdict OnKey(int vk, bool down, bool blocking = true)
    {
        if (!down)
        {
            _down.Remove(vk);
            bool pass = _heldBefore.Remove(vk) | _passed.Remove(vk);
            return new Verdict(!pass, 0, pass && (IsWin(vk) || IsAlt(vk)));
        }
        bool fresh = _down.Add(vk);
        float effort = fresh ? PerPress : 0;
        bool win = _down.Any(IsWin), combo = _down.Any(IsCtrl) && _down.Any(IsAlt);
        bool ok = IsWin(vk) || IsCtrl(vk) || IsAlt(vk) || (win && vk == 0x4C) || (combo && IsHotkey(vk));
        if (ok || !blocking) _passed.Add(vk);
        return new Verdict(!ok, effort);
    }

    public Verdict OnButton(int id, bool down, bool blocking = true)
    {
        if (down && !blocking) _heldBefore.Add(id); // Windows saw the press, so it must see the release
        if (down) return new Verdict(true, _down.Add(id) ? PerPress : 0);
        _down.Remove(id);
        return new Verdict(!_heldBefore.Remove(id));
    }
}
