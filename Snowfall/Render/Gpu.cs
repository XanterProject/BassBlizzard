using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
namespace Snowfall.Render;

public static class Gpu
{
    static readonly object OneAtATime = new(); // parallel driver start-up is many times slower

    /// <summary>The fastest card draws every monitor; Windows copies the picture to screens on another card.</summary>
    public static ID3D11Device Create(out ID3D11DeviceContext ctx)
    {
        lock (OneAtATime) return CreateLocked(out ctx);
    }

    static ID3D11Device? _warm;
    /// <summary>Loads the graphics driver before other threads start; otherwise start-up takes seconds longer.</summary>
    public static void WarmUp() { try { _warm = Create(out _); } catch (Exception e) { Platform.Log.Write("GPU: " + e.Message); } }

    static ID3D11Device CreateLocked(out ID3D11DeviceContext ctx)
    {
        using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory6>();
        for (uint i = 0; factory.EnumAdapterByGpuPreference(i, GpuPreference.HighPerformance, out IDXGIAdapter1? a).Success; i++)
            using (a)
                if (D3D11.D3D11CreateDevice(a, DriverType.Unknown, DeviceCreationFlags.BgraSupport, [FeatureLevel.Level_11_0], out ID3D11Device? d, out ID3D11DeviceContext? c).Success) { ctx = c!; return d!; }
        throw new InvalidOperationException("Нет видеокарты с поддержкой DirectX 11");
    }
}
