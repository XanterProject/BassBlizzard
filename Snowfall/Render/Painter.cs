using System.Drawing;
using System.Numerics;
using System.Runtime.InteropServices;
using Snowfall.Core;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using Format = Vortice.DXGI.Format;

namespace Snowfall.Render;

/// <summary>Draws one frame of one monitor into any render target. Owned by a single thread.</summary>
public sealed unsafe class Painter : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct Constants
    {
        public Vector2 Res, Origin; public float Storm, Whiteout, Snow, Level, Crack, Shatter, HasDesk, FogShift, FogTime, BlowTime, BlowDir, BlowY, BlowOffset, BlowSpan, ToolX, ToolY, ToolTurn, ToolAlpha, ToolLoad, WallHop;
        public fixed float Seeds[FrostGeometry.Seeds * 4];
    }

    readonly List<IDisposable> _own = new();
    readonly ID3D11Device _dev; readonly ID3D11DeviceContext _ctx; readonly int _w, _h; readonly Vector2 _origin;
    readonly ID3D11VertexShader _fullVs, _fernVs, _shardVs, _flakeVs, _capVs, _wallVs, _veilVs;
    readonly ID3D11PixelShader _fernPs, _cellsPs, _wavesPs, _icePs, _shardPs, _fogPs, _flakePs, _capPs, _windPs, _toolPs, _wallPs, _veilPs;
    readonly ID3D11InputLayout _fernIl, _shardIl, _flakeIl, _capIl, _wallIl, _veilIl;
    readonly ID3D11Buffer _cb, _flakes, _capVb, _veilVb; readonly ID3D11BlendState _over, _max, _erase; readonly ID3D11SamplerState _lin; readonly ID3D11RasterizerState _noCull;
    readonly ID3D11Texture2D _desk; readonly ID3D11ShaderResourceView _deskSrv;
    ID3D11ShaderResourceView? _fernSrv, _cellsSrv, _wavesSrv, _iceSrv; ID3D11RenderTargetView? _iceRtv; ID3D11Buffer? _shardVb; int _shardCount;
    Vector4[] _seeds = new Vector4[FrostGeometry.Seeds]; bool _hasDesk, _iceBuilt; readonly Task<FrostGeometry.Ice> _ice;
    readonly WallView _wall = new(); ID3D11Buffer? _wallVb; int _wallRoom; WallScene? _wallScene; ID3D11Texture2D? _shapes; ID3D11ShaderResourceView? _shapesSrv;
    const int MaxCap = 24000; readonly CapVertex[] _caps = new CapVertex[MaxCap];
    readonly FlakeInstance[] _buf = new FlakeInstance[SnowSim.Max];

    public Painter(ID3D11Device dev, ID3D11DeviceContext ctx, int w, int h, PointF origin)
    {
        _dev = dev; _ctx = ctx; _w = w; _h = h; _origin = new(origin.X, origin.Y); 
        byte[] C(string entry, string profile) => Code.GetOrAdd(entry, _ => new Lazy<byte[]>(() => Load(entry, profile))).Value;
        Parallel.ForEach(Entries, n => C(n, Profile(n)));
        byte[] fern = C("FernVS", "vs_5_0"), shard = C("ShardVS", "vs_5_0"), flake = C("FlakeVS", "vs_5_0");
        _fullVs = Own(dev.CreateVertexShader(C("FullVS", "vs_5_0"))); _fernVs = Own(dev.CreateVertexShader(fern)); _shardVs = Own(dev.CreateVertexShader(shard)); _flakeVs = Own(dev.CreateVertexShader(flake));
        _fernPs = Own(dev.CreatePixelShader(C("FernPS", "ps_5_0"))); _cellsPs = Own(dev.CreatePixelShader(C("CellsPS", "ps_5_0"))); _icePs = Own(dev.CreatePixelShader(C("IcePS", "ps_5_0")));
        _wavesPs = Own(dev.CreatePixelShader(C("WavesPS", "ps_5_0"))); _shardPs = Own(dev.CreatePixelShader(C("ShardPS", "ps_5_0"))); _fogPs = Own(dev.CreatePixelShader(C("FogPS", "ps_5_0"))); _flakePs = Own(dev.CreatePixelShader(C("FlakePS", "ps_5_0")));
        InputElementDescription I(string n, int i, int off) => new(n, (uint)i, Format.R32G32B32A32_Float, (uint)off, 0, InputClassification.PerInstanceData, 1);
        _fernIl = Own(dev.CreateInputLayout([I("SEG", 0, 0), I("SEG", 1, 16)], fern));
        _flakeIl = Own(dev.CreateInputLayout([I("FLAKE", 0, 0), I("FLAKE", 1, 16), I("FLAKE", 2, 32)], flake));
        _shardIl = Own(dev.CreateInputLayout([new("POSITION", 0, Format.R32G32_Float, 0, 0), new("CENTER", 0, Format.R32G32B32A32_Float, 8, 0)], shard));
        _toolPs = Own(dev.CreatePixelShader(C("ToolPS", "ps_5_0")));
        _windPs = Own(dev.CreatePixelShader(C("WindPS", "ps_5_0")));
        byte[] cap = C("CapVS", "vs_5_0"); _capVs = Own(dev.CreateVertexShader(cap)); _capPs = Own(dev.CreatePixelShader(C("CapPS", "ps_5_0")));
        _capIl = Own(dev.CreateInputLayout([new("POSITION", 0, Format.R32G32_Float, 0, 0), new("CAP", 0, Format.R32G32B32A32_Float, 8, 0)], cap));
        _capVb = Own(dev.CreateBuffer(new BufferDescription((uint)(sizeof(CapVertex) * MaxCap), BindFlags.VertexBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write)));
        byte[] wall = C("WallVS", "vs_5_0"), veil = C("VeilVS", "vs_5_0"); _wallVs = Own(dev.CreateVertexShader(wall)); _wallPs = Own(dev.CreatePixelShader(C("WallPS", "ps_5_0"))); _veilVs = Own(dev.CreateVertexShader(veil)); _veilPs = Own(dev.CreatePixelShader(C("VeilPS", "ps_5_0")));
        InputElementDescription N(string n, int slot, int off) => new(n, 0u, Format.R32G32B32A32_Float, (uint)off, (uint)slot, InputClassification.PerInstanceData, 1);
        _wallIl = Own(dev.CreateInputLayout([N("COLA", 0, 0), N("COLB", 0, 16), N("COLC", 1, 0), N("COLD", 1, 16)], wall));
        _veilIl = Own(dev.CreateInputLayout([N("RECT", 0, 0), new("ALPHA", 0, Format.R32_Float, 16, 0, InputClassification.PerInstanceData, 1)], veil));
        _veilVb = Own(dev.CreateBuffer(new BufferDescription((uint)(sizeof(Veil) * _wall.Veils.Length), BindFlags.VertexBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write)));
        _erase = Own(dev.CreateBlendState(new BlendDescription(Blend.Zero, Blend.InverseSourceAlpha, Blend.Zero, Blend.InverseSourceAlpha)));
        _cb = Own(dev.CreateBuffer(new BufferDescription((uint)sizeof(Constants), BindFlags.ConstantBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write)));
        _flakes = Own(dev.CreateBuffer(new BufferDescription((uint)(sizeof(FlakeInstance) * SnowSim.Max), BindFlags.VertexBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write)));
        _over = Own(dev.CreateBlendState(new BlendDescription(Blend.One, Blend.InverseSourceAlpha, Blend.One, Blend.InverseSourceAlpha)));
        var max = new BlendDescription(Blend.One, Blend.One, Blend.One, Blend.One); max.RenderTarget[0].BlendOperation = max.RenderTarget[0].BlendOperationAlpha = BlendOperation.Max;
        _max = Own(dev.CreateBlendState(max));
        _lin = Own(dev.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Clamp)));
        _noCull = Own(dev.CreateRasterizerState(new RasterizerDescription(CullMode.None, FillMode.Solid)));
        _desk = Own(dev.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)w, (uint)h, 1, 0, BindFlags.ShaderResource | BindFlags.RenderTarget) { MiscFlags = ResourceOptionFlags.GenerateMips }));
        _deskSrv = Own(dev.CreateShaderResourceView(_desk));
        _ice = FrostGeometry.Prepare(w, h, (int)(origin.X * 7 + 12345));
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<byte[]>> Code = new();
    static readonly string[] Entries = ["FullVS", "FernVS", "ShardVS", "FlakeVS", "FernPS", "CellsPS", "IcePS", "WavesPS", "ShardPS", "FogPS", "FlakePS", "CapVS", "CapPS", "WindPS", "ToolPS", "WallVS", "WallPS", "VeilVS", "VeilPS"];
    static string Profile(string entry) => entry.EndsWith("VS") ? "vs_5_0" : "ps_5_0";

    /// <summary>Compiled shaders ship inside the exe; a build made without them compiles on start.</summary>
    static byte[] Load(string entry, string profile)
    {
        using var s = typeof(Painter).Assembly.GetManifestResourceStream(entry + ".cso"); if (s == null) return Compile(entry, profile);
        var b = new byte[s.Length]; s.ReadExactly(b); return b;
    }
    public static void CompileAll(string dir) { Directory.CreateDirectory(dir); Parallel.ForEach(Entries, n => File.WriteAllBytes(Path.Combine(dir, n + ".cso"), Compile(n, Profile(n)))); }

    static byte[] Compile(string entry, string profile)
    {
        using var rs = typeof(Painter).Assembly.GetManifestResourceStream("Shaders.hlsl")!; string src = new StreamReader(rs).ReadToEnd();
        var hr = Compiler.Compile(src, entry, "Shaders.hlsl", profile, out Blob blob, out Blob err);
        if (hr.Failure) throw new InvalidOperationException(entry + ": " + err?.AsString());
        using (blob) { err?.Dispose(); return blob.AsBytes(); }
    }

    T Own<T>(T x) where T : IDisposable { _own.Add(x); return x; }

    public void SetDesktop(byte[]? bgra)
    {
        _hasDesk = bgra != null; if (bgra == null) return;
        _ctx.UpdateSubresource(bgra, _desk, 0, (uint)(_w * 4)); _ctx.GenerateMips(_deskSrv);
    }

    (ID3D11RenderTargetView, ID3D11ShaderResourceView) Target(Format f)
    {
        var t = Own(_dev.CreateTexture2D(new Texture2DDescription(f, (uint)_w, (uint)_h, 1, 1, BindFlags.ShaderResource | BindFlags.RenderTarget)));
        return (Own(_dev.CreateRenderTargetView(t)), Own(_dev.CreateShaderResourceView(t)));
    }

    /// <summary>Draws the prepared frost and ice cells into textures, once.</summary>
    void BuildIce(in Frame f)
    {
        _iceBuilt = true; var ice = _ice.Result; _seeds = ice.Seeds; Upload(f, f.Level);
        (var fernRtv, _fernSrv) = Target(Format.R16G16_Float); (var cellsRtv, _cellsSrv) = Target(Format.R16G16B16A16_Float); (var wavesRtv, _wavesSrv) = Target(Format.R16G16B16A16_Float); (_iceRtv, _iceSrv) = Target(Format.B8G8R8A8_UNorm);
        var segs = CollectionsMarshal.AsSpan(ice.Frost);
        using (var vb = _dev.CreateBuffer(segs, BindFlags.VertexBuffer, ResourceUsage.Immutable))
        {
            _ctx.ClearRenderTargetView(fernRtv, new Color4(0, 0, 0, 0)); Begin(fernRtv, _max);
            _ctx.IASetInputLayout(_fernIl); _ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleStrip); _ctx.IASetVertexBuffer(0, vb, (uint)sizeof(Segment));
            _ctx.VSSetShader(_fernVs); _ctx.PSSetShader(_fernPs); _ctx.DrawInstanced(4, (uint)segs.Length, 0, 0);
        }
        Begin(cellsRtv, null); Fullscreen(_cellsPs); Begin(wavesRtv, null); Fullscreen(_wavesPs);
        var sh = CollectionsMarshal.AsSpan(ice.Shards); _shardCount = sh.Length; _shardVb = Own(_dev.CreateBuffer(sh, BindFlags.VertexBuffer, ResourceUsage.Immutable));
    }

    void Upload(in Frame f, float level)
    {
        var c = new Constants
        {
            Res = new(_w, _h), Origin = _origin, Storm = f.Fog, Whiteout = f.Whiteout, Snow = f.Snow, Level = level, Crack = f.Crack, Shatter = f.Shatter,
            HasDesk = _hasDesk ? 1 : 0, FogShift = f.FogShift, FogTime = f.FogTime, BlowTime = f.BlowTime, BlowDir = f.BlowDir, BlowY = f.BlowY, BlowOffset = f.BlowOffset, BlowSpan = f.BlowSpan, ToolX = f.ToolX, ToolY = f.ToolY, ToolTurn = f.ToolTurn, ToolAlpha = f.ToolAlpha, ToolLoad = f.ToolLoad, WallHop = _hop
        };
        for (int i = 0; i < _seeds.Length; i++) { c.Seeds[i * 4] = _seeds[i].X; c.Seeds[i * 4 + 1] = _seeds[i].Y; c.Seeds[i * 4 + 2] = _seeds[i].Z; }
        var m = _ctx.Map(_cb, MapMode.WriteDiscard); *(Constants*)m.DataPointer = c; _ctx.Unmap(_cb);
    }

    void Begin(ID3D11RenderTargetView rtv, ID3D11BlendState? blend)
    {
        _ctx.PSSetShaderResources(0, [null!, null!, null!, null!, null!]);
        _ctx.OMSetRenderTargets(rtv); _ctx.OMSetBlendState(blend); _ctx.RSSetViewport(0, 0, _w, _h); _ctx.RSSetState(_noCull);
        _ctx.VSSetConstantBuffer(0, _cb); _ctx.PSSetConstantBuffer(0, _cb); _ctx.PSSetSampler(0, _lin);
    }

    void Fullscreen(ID3D11PixelShader ps) { _ctx.IASetInputLayout(null); _ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList); _ctx.VSSetShader(_fullVs); _ctx.PSSetShader(ps); _ctx.Draw(3, 0); }

    public Frame Paint(World world, RectangleF view, ID3D11RenderTargetView target) { var f = world.Read(_buf, view); world.ReadWall(_wall, view); Paint(f, _buf, target, _caps, world.ReadCaps(_caps, view), _wall); return f; }

    public void WaitForIce() => _ice.Wait();

    public void Paint(Frame f, FlakeInstance[] flakes, ID3D11RenderTargetView target, CapVertex[]? caps = null, int capCount = 0, WallView? wall = null)
    {
        if (!_ice.IsCompletedSuccessfully) f.Level = 0; // still growing right after start
        if (f.Level > 0 && !_iceBuilt) BuildIce(f);
        bool breaking = f.Stage == Stage.Breaking && f.Level > 0;
        if (breaking) // freeze the finished ice into a texture, the shards carry pieces of it
        {
            var whole = f; whole.Crack = 1; Upload(whole, f.Level); _ctx.ClearRenderTargetView(_iceRtv!, new Color4(0, 0, 0, 0)); Begin(_iceRtv!, _over); IceInputs(); Fullscreen(_icePs);
        }
        var rest = f; if (breaking) rest.Crack = 0;
        _hop = wall?.Hop ?? 0; Upload(rest, breaking ? 0.30f * f.Level * (1 - f.Shatter) : f.Level);
        _ctx.ClearRenderTargetView(target, new Color4(0, 0, 0, 0)); Begin(target, _over);
        if (wall != null) DrawWall(wall);
        if (caps != null && capCount > 0) // under the ice: a frozen screen covers them too
        {
            var m = _ctx.Map(_capVb, MapMode.WriteDiscard); caps.AsSpan(0, capCount).CopyTo(new Span<CapVertex>((void*)m.DataPointer, MaxCap)); _ctx.Unmap(_capVb);
            _ctx.IASetInputLayout(_capIl); _ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList); _ctx.IASetVertexBuffer(0, _capVb, (uint)sizeof(CapVertex));
            _ctx.VSSetShader(_capVs); _ctx.PSSetShader(_capPs); _ctx.Draw((uint)capCount, 0);
        }
        if (f.Level > 0) { IceInputs(); Fullscreen(_icePs); }
        if (breaking)
        {
            _ctx.PSSetShaderResource(3, _iceSrv!); _ctx.IASetInputLayout(_shardIl); _ctx.IASetVertexBuffer(0, _shardVb!, (uint)sizeof(ShardVertex));
            _ctx.VSSetShader(_shardVs); _ctx.PSSetShader(_shardPs); _ctx.Draw((uint)_shardCount, 0);
        }
        if (f.FlakeCount + f.MouthCount > 0) DrawFlakes(flakes, 0, f.FlakeCount, f.FlakeCount + f.MouthCount);
        if (f.Snow > 0 && (f.Fog > 0.03f || f.Whiteout > 0.002f)) Fullscreen(_fogPs);
        if (f.BlowTime >= 0 && f.BlowY > 0) Fullscreen(_windPs);
        if (f.MouthCount > 0) DrawFlakes(flakes, f.FlakeCount, f.MouthCount, 0); // these fly into his mouth, so over the cloud
        if (f.ToolAlpha > 0 && f.ToolX > -140 && f.ToolX < _w + 140 && f.ToolY > -60 && f.ToolY < _h + 140)
            Fullscreen(_toolPs);
    }

    /// <param name="upload">How many flakes to send to the video card first, 0 if they are there already.</param>
    void DrawFlakes(FlakeInstance[] flakes, int from, int count, int upload)
    {
        if (upload > 0) { var m = _ctx.Map(_flakes, MapMode.WriteDiscard); flakes.AsSpan(0, upload).CopyTo(new Span<FlakeInstance>((void*)m.DataPointer, SnowSim.Max)); _ctx.Unmap(_flakes); }
        _ctx.IASetInputLayout(_flakeIl); _ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleStrip); _ctx.IASetVertexBuffer(0, _flakes, (uint)sizeof(FlakeInstance));
        _ctx.VSSetShader(_flakeVs); _ctx.PSSetShader(_flakePs); _ctx.DrawInstanced(4, (uint)count, 0, (uint)from);
    }

    float _hop;
    /// <summary>Snow on the wallpaper comes first: windows are cut out of it, everything else is drawn over it.</summary>
    void DrawWall(WallView v)
    {
        if (v.Scene != _wallScene) { _shapesSrv?.Dispose(); _shapes?.Dispose(); _shapesSrv = null; _shapes = null; _wallScene = v.Scene; if (v.Scene is { } s) { _shapes = _dev.CreateTexture2D(s.Map.Ids, Format.R8_UInt, (uint)s.Map.Width, (uint)s.Map.Height, 1, 1); _shapesSrv = _dev.CreateShaderResourceView(_shapes); } }
        if (v.Scene == null && v.CrumbCount == 0) return;
        for (int i = 0; i < v.VeilCount; i++) if (v.Veils[i] is { Alpha: 1 } a && a.L <= 0 && a.T <= 0 && a.R >= _w && a.B >= _h) { v.Version = -1; return; } // all of it is covered; ask for everything again once it is not
        if (v.Scene != null && v.Count > 1)
        {
            if (_wallRoom < v.Count) { _wallVb?.Dispose(); _wallRoom = v.Count + 1000; _wallVb = _dev.CreateBuffer(new BufferDescription((uint)(sizeof(WallColumn) * _wallRoom), BindFlags.VertexBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write)); v.Fresh = true; }
            if (v.Fresh) { var m = _ctx.Map(_wallVb!, MapMode.WriteDiscard); v.Columns.AsSpan(0, v.Count).CopyTo(new Span<WallColumn>((void*)m.DataPointer, _wallRoom)); _ctx.Unmap(_wallVb!); }
            _ctx.IASetInputLayout(_wallIl); _ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleStrip); _ctx.IASetVertexBuffer(0, _wallVb!, (uint)sizeof(WallColumn)); _ctx.IASetVertexBuffer(1, _wallVb!, (uint)sizeof(WallColumn), (uint)sizeof(WallColumn));
            _ctx.PSSetShaderResource(5, _shapesSrv!); _ctx.VSSetShader(_wallVs); _ctx.PSSetShader(_wallPs); _ctx.DrawInstanced(4, (uint)v.Count - 1, 0, 0);
        }
        if (v.CrumbCount > 0) DrawFlakes(v.Crumbs, 0, v.CrumbCount, v.CrumbCount);
        if (v.VeilCount == 0) return;
        var q = _ctx.Map(_veilVb, MapMode.WriteDiscard); v.Veils.AsSpan(0, v.VeilCount).CopyTo(new Span<Veil>((void*)q.DataPointer, v.Veils.Length)); _ctx.Unmap(_veilVb);
        _ctx.OMSetBlendState(_erase); _ctx.IASetInputLayout(_veilIl); _ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleStrip); _ctx.IASetVertexBuffer(0, _veilVb, (uint)sizeof(Veil));
        _ctx.VSSetShader(_veilVs); _ctx.PSSetShader(_veilPs); _ctx.DrawInstanced(4, (uint)v.VeilCount, 0, 0); _ctx.OMSetBlendState(_over);
    }

    void IceInputs() { _ctx.PSSetShaderResources(0, [_fernSrv!, _cellsSrv!, _deskSrv]); _ctx.PSSetShaderResource(4, _wavesSrv!); }

    public void Dispose() { _shapesSrv?.Dispose(); _shapes?.Dispose(); _wallVb?.Dispose(); for (int i = _own.Count - 1; i >= 0; i--) _own[i].Dispose(); _own.Clear(); }
}
