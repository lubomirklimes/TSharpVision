using System.Runtime.CompilerServices;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests;

/// <summary>A temporary directory per test.</summary>
internal sealed class Workspace : IDisposable
{
    public string Root { get; } = Directory.CreateTempSubdirectory("tsv-font-test-").FullName;

    public string At(string name) => Path.Combine(Root, name);

    public string File(string name, byte[] bytes)
    {
        string path = At(name);
        System.IO.File.WriteAllBytes(path, bytes);
        return path;
    }

    public void Dispose()
    {
        try { Directory.Delete(Root, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>Synthetic fonts and files. Nothing here comes from a ROM or a program.</summary>
internal static class Synthetic
{
    public static string RepositoryFile(string relative, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative));

    public static string Sample => RepositoryFile("tools/TSharpVision.FontDesigner/Samples/tsharpvision-sample.tvf");

    /// <summary>An outline font that the project generated (TV20-R3d: PixelFontFixture.Outline of the SDL driver tests).</summary>
    public static string Outline => RepositoryFile("tests/Fixtures/Fonts/fixture-outline.ttf");

    /// <summary>Bytes with no structure, so that every position can be told apart.</summary>
    public static byte[] Noise(int length, int seed = 8)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    /// <summary>Noise as glyph rows whose padding bits are zero.</summary>
    public static byte[] Rows(int width, int height, int count)
    {
        int stride = (width + 7) / 8;
        byte[] bytes = Noise(stride * height * count);
        if (width % 8 == 0) return bytes;
        for (int at = stride - 1; at < bytes.Length; at += stride) bytes[at] &= (byte)(0xFF << (8 - width % 8));
        return bytes;
    }

    public static TvfFont Font(int width = 8, int height = 8, int count = 4, int? baseline = null)
    {
        var font = new TvfFontBuilder(width, height, baseline ?? Math.Max(1, height - 1), new TvfMetadata("Synthetic"));
        byte[] rows = Rows(width, height, count);
        int each = TvfGlyph.GetRowBytes(width) * height;
        for (int i = 0; i < count; i++) font.AddGlyph(TvfGlyph.FromRows(width, height, rows.AsSpan(i * each, each)));
        return font.Build();
    }

    public static TvfGlyph Art(params string[] rows) => TvfGlyph.Create(rows[0].Length, rows.Length, (x, y) => rows[y][x] == '#');

    public static string[] Art(TvfGlyph glyph) =>
        [.. Enumerable.Range(0, glyph.Height).Select(y =>
            string.Concat(Enumerable.Range(0, glyph.Width).Select(x => glyph[x, y] ? '#' : '.')))];
}
