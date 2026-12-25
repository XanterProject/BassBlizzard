namespace Snowfall.Platform;

/// <summary>Invisible to mouse, focus and Alt+Tab; only shows what the renderer composes into it.</summary>
sealed class OverlayWindow : Form
{
    readonly Rectangle _place; bool _excluded;
    public OverlayWindow(Rectangle place)
    { _place = place; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; Bounds = place; Text = "Snowfall"; AutoScaleMode = AutoScaleMode.None; }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get { var p = base.CreateParams; p.ExStyle |= Native.WS_EX_TOPMOST | Native.WS_EX_TRANSPARENT | Native.WS_EX_LAYERED | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOREDIRECTIONBITMAP; return p; }
    }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Native.SetLayeredWindowAttributes(Handle, 0, 255, 2); }
    protected override void OnPaintBackground(PaintEventArgs e) { }

    public void KeepOnTop() => Native.SetWindowPos(Handle, -1, _place.X, _place.Y, _place.Width, _place.Height, 0x10 | 0x200);

    /// <summary>Hides the overlay from screen capture so the ice can refract what is under it.</summary>
    public bool Exclude(bool on)
    {
        if (on == _excluded) return true;
        if (!Native.SetWindowDisplayAffinity(Handle, on ? 0x11u : 0u)) return false;
        _excluded = on; return true;
    }
}
