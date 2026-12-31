using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
namespace Snowfall.Core;

/// <summary>Which shape is in front at every pixel of a wallpaper, 0 for none. The format is described in docs/shape-map.md.</summary>
public sealed record ShapeMap(int Width, int Height, byte[] Ids, string[] Kinds)
{
    /// <summary>Places marked by hand to fill with snow.</summary>
    public Bowl[] Bowls { get; init; } = [];
    const int MostHeader = 1 << 20, MostSide = 16384, MostChunk = 300_000_000;

    /// <summary>Reads the map out of a PNG. Null and a reason if there is none or it is damaged. Only a failing disk throws (IOException).</summary>
    public static ShapeMap? Read(Stream file, out string? why)
    {
        try { why = null; return Parse(file); }
        catch (InvalidDataException e) { why = e.Message; return null; }
        catch (EndOfStreamException) { why = "the file is cut short"; return null; }
        catch (JsonException) { why = "bad header"; return null; }
    }

    static Exception Bad(string what) => new InvalidDataException(what);

    static ShapeMap Parse(Stream file)
    {
        Span<byte> head = stackalloc byte[8]; int first = file.ReadAtLeast(head, 8, false);
        if (first < 8 || !head.SequenceEqual((ReadOnlySpan<byte>)[137, 80, 78, 71, 13, 10, 26, 10])) throw Bad("not a PNG");
        int w = 0, h = 0;
        while (true)
        {
            file.ReadExactly(head); uint size = BinaryPrimitives.ReadUInt32BigEndian(head); string type = Encoding.Latin1.GetString(head[4..]);
            if (type is "IDAT" or "IEND") throw Bad("no shape map");
            if (type is "IHDR" or "shMP")
            {
                if (size > MostChunk || file.CanSeek && size > file.Length - file.Position) throw new EndOfStreamException();
                var data = new byte[size]; file.ReadExactly(data); file.ReadExactly(head[..4]);
                if (BinaryPrimitives.ReadUInt32BigEndian(head) != Crc(type, data)) throw Bad("wrong checksum");
                if (type == "shMP") return Unpack(data, w, h);
                if (size < 13) throw Bad("bad PNG header");
                w = BinaryPrimitives.ReadInt32BigEndian(data); h = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(4));
            }
            else Skip(file, size + 4L);
        }
    }

    static void Skip(Stream s, long n)
    {
        if (s.CanSeek) { if (n > s.Length - s.Position) throw new EndOfStreamException(); s.Position += n; return; }
        var b = new byte[4096]; while (n > 0) { int got = s.Read(b, 0, (int)Math.Min(n, b.Length)); if (got == 0) throw new EndOfStreamException(); n -= got; }
    }

    static ShapeMap Unpack(byte[] data, int w, int h)
    {
        if (data.Length < 5) throw Bad("the map is cut short"); if (data[0] != 1) throw Bad($"unknown version {data[0]}");
        uint n = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(1)); if (n > MostHeader || n > data.Length - 5) throw Bad("bad header length");
        string[] kinds; Bowl[] bowls;
        using (var json = JsonDocument.Parse(data.AsMemory(5, (int)n)))
        {
            var o = json.RootElement; if (o.ValueKind != JsonValueKind.Object) throw Bad("bad header");
            int Side(string key) => o.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int side) && side is >= 1 and <= MostSide ? side : throw Bad("bad " + key);
            if (Side("width") != w || Side("height") != h) throw Bad("the map has another size than the picture");
            if (!o.TryGetProperty("shapes", out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > 255) throw Bad("bad list of shapes");
            kinds = list.EnumerateArray().Select(s => s.ValueKind == JsonValueKind.Object && s.TryGetProperty("kind", out var k) && k.ValueKind == JsonValueKind.String ? Text(k) : "").ToArray(); bowls = Bowl.Read(o, kinds.Length);
        }
        var ids = new byte[w * h]; int from = 5 + (int)n;
        using (var z = new ZLibStream(new MemoryStream(data, from, data.Length - from), CompressionMode.Decompress))
        {
            if (z.ReadAtLeast(ids, ids.Length, false) < ids.Length) throw Bad("too few pixels");
            if (z.ReadByte() >= 0) throw Bad("too many pixels");
        }
        if (ids.AsSpan().ContainsAnyExceptInRange((byte)0, (byte)kinds.Length)) throw Bad("a pixel names an unknown shape");
        return new ShapeMap(w, h, ids, kinds) { Bowls = bowls };
    }
    static string Text(JsonElement e) { try { return e.GetString() ?? ""; } catch (InvalidOperationException) { return ""; } } // broken surrogates

    static readonly uint[] Table = Enumerable.Range(0, 256).Select(i => { uint c = (uint)i; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? c >> 1 ^ 0xEDB88320 : c >> 1; return c; }).ToArray();
    static uint Crc(string type, byte[] data)
    {
        uint c = ~0u; foreach (char t in type) c = Table[(byte)(c ^ t)] ^ c >> 8; foreach (byte b in data) c = Table[(byte)(c ^ b)] ^ c >> 8; return ~c;
    }
}
