using System.Buffers.Binary;
using System.IO.Compression;
using TSharpVision.Drivers.SDL.Gpu.Styled;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>A temporary themes directory for one test (deleted on dispose). Never the current directory.</summary>
internal sealed class ThemeTestFiles : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "tsv-themes-" + Guid.NewGuid().ToString("N"));

    public ThemeTestFiles() => Directory.CreateDirectory(Root);

    public string Folder(string name)
    {
        string p = Path.Combine(Root, name);
        Directory.CreateDirectory(p);
        return p;
    }

    /// <summary>Writes <c>&lt;folder&gt;/theme.json</c>.</summary>
    public string Theme(string folder, string json)
    {
        string dir = Folder(folder);
        System.IO.File.WriteAllText(Path.Combine(dir, StyledThemeLoader.FileName), json);
        return dir;
    }

    /// <summary>A minimal valid theme.</summary>
    public static string Json(string id, string baseTheme = "modern-light", string extra = "", string name = "Test") =>
        $$"""{ "schemaVersion": 1, "id": "{{id}}", "name": "{{name}}", "baseTheme": "{{baseTheme}}"{{(extra.Length > 0 ? ", " + extra : "")}} }""";

    /// <summary>
    /// TV20e-7: installs the repository's data theme <paramref name="folder"/> (e.g. <c>windows-31</c>) into this
    /// directory, as an application deploys an optional theme: a plain copy of the folder.
    /// </summary>
    public string Install(string folder)
    {
        string source = Path.Combine(PackagedThemes.Directory, folder);
        string target = Folder(folder);
        foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            string dest = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            System.IO.File.Copy(file, dest, overwrite: true);
        }
        return target;
    }

    /// <summary>Removes an installed theme folder (an application uninstalling an optional theme).</summary>
    public void Uninstall(string folder) => Directory.Delete(Path.Combine(Root, folder), recursive: true);

    public void WriteFile(string folder, string relative, byte[] bytes)
    {
        string p = Path.Combine(Folder(folder), relative);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        System.IO.File.WriteAllBytes(p, bytes);
    }

    public void Dispose()
    {
        try { Directory.Delete(Root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>An RGBA8 PNG (filter 0 rows) of <paramref name="w"/> x <paramref name="h"/>, every pixel <paramref name="rgba"/>.</summary>
    public static byte[] Png(int w, int h, uint rgba = 0x3366CCFF, int colorType = 6)
    {
        int channels = colorType == 6 ? 4 : 3;
        var raw = new byte[h * (1 + w * channels)];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int o = y * (1 + w * channels) + 1 + x * channels;
                raw[o] = (byte)(rgba >> 24); raw[o + 1] = (byte)(rgba >> 16); raw[o + 2] = (byte)(rgba >> 8);
                if (channels == 4) raw[o + 3] = (byte)rgba;
            }
        using var z = new MemoryStream();
        using (var zs = new ZLibStream(z, CompressionLevel.Optimal, leaveOpen: true)) zs.Write(raw);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr, (uint)w);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4), (uint)h);
        ihdr[8] = 8; ihdr[9] = (byte)colorType;
        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Chunk(png, "IHDR", ihdr);
        Chunk(png, "IDAT", z.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(len, (uint)data.Length);
        s.Write(len);
        byte[] td = [.. System.Text.Encoding.ASCII.GetBytes(type), .. data];
        s.Write(td);
        BinaryPrimitives.WriteUInt32BigEndian(len, StyledPngDecoder.Crc32(td));
        s.Write(len);
    }

    /// <summary>A file that starts like a TrueType font (the loader checks the magic and size only).</summary>
    public static byte[] FakeFont() => [0, 1, 0, 0, 0, 0, 0, 0];

    /// <summary>A recording target (the driver in production).</summary>
    internal sealed class Target : IStyledThemeTarget
    {
        public readonly List<StyledTheme?> Applied = new();
        public string? UnavailableReason { get; set; }
        public void SetTheme(StyledTheme? theme) => Applied.Add(theme);
    }
}
