using System.Runtime.InteropServices;
using System.Security.Cryptography;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.Drivers.SDL.Rendering.GlyphComposition;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled;

/// <summary>
/// TV20c-2 classic parity. The golden hashes below were recorded by running these exact builds against the
/// <b>unmodified</b> TV20c-1 pipeline (before any TV20c-2 edit), so they pin today's classic vertex output byte for byte:
/// the glyph, background and cluster streams of a mixed screen (spaces, NUL, CP437 blocks, ASCII, wide CJK and colour
/// emoji clusters, a cut trail), under every cursor shape, the default and a second physical palette.
/// </summary>
public sealed unsafe class StyledClassicParityTests
{
    internal const int CellW = 8, CellH = 16;
    internal const uint Cols = 12, Rows = 4;

    internal sealed class Glyphs : IGpuGlyphSource
    {
        public GlyphPhase PhaseForCell(int column, int row, int cellWidth, int cellHeight) => new(column & 1, row & 1);
        public GpuGlyphKey CreateKey(char ch, GlyphPhase phase) => GpuGlyphKey.PhaseIndependent(ch);
        public byte[] GetAlpha(GpuGlyphKey key) =>
            Enumerable.Range(0, CellW * CellH).Select(i => (byte)((i * 7 + key.Character) & 0xFF)).ToArray();
    }

    internal sealed class Clusters : IGpuClusterSource
    {
        public SdlClusterGlyph? GetCluster(ReadOnlySpan<char> cluster, int cells)
        {
            string text = cluster.ToString();
            int w = cells * CellW;
            var rgba = new byte[w * CellH * 4];
            bool color = text.Any(char.IsSurrogate);
            for (int i = 0; i < w * CellH; i++)
            {
                rgba[i * 4] = color ? (byte)(i * 13) : (byte)255;
                rgba[i * 4 + 1] = color ? (byte)(i * 7) : (byte)255;
                rgba[i * 4 + 2] = color ? (byte)(i * 3) : (byte)255;
                rgba[i * 4 + 3] = (byte)(1 + (i + text.Length) % 255);
            }
            return new SdlClusterGlyph(rgba, w, CellH, cells, color, SdlClusterCoverage.Full, SdlFallbackFontRole.Base, null, false);
        }
    }

    /// <summary>The mixed screen of the golden hashes.</summary>
    internal static ScreenBuffer Screen()
    {
        ScreenBuffer s = Blank(Cols, Rows, 0x17);
        Write(s, 0, 0, "Ab █░x", 0x4E);
        s.SetChar(7, 0, new TScreenChar('\0', (TColorAttr)0x70));
        PutCluster(s, 8, 0, Kan, 2, 0x1F);
        PutCluster(s, 10, 0, Grinning, 2, 0x2E);
        Write(s, 1, 0, "╔═╗ OK ▀▄", 0x3B);
        PutCluster(s, 9, 1, Ji, 2, 0x5A, trails: 0);    // cut trail: the next cell is ordinary
        s.SetChar(10, 1, new TScreenChar('Z', (TColorAttr)0x6F));
        PutCluster(s, 11, 2, Kan, 2, 0x1E, trails: 0);  // cut by the right edge
        Write(s, 3, 1, "status line", 0x30);
        return s;
    }

    internal static (byte[] Bg, byte[] Glyph, byte[] Cluster) BuildClassic(ScreenBuffer screen, int cx, int cy, ushort type, uint[] palette)
    {
        using var atlas = new TerminalAtlas(CellW, CellH);
        var clusterAtlas = new ClusterAtlas(CellW, CellH);
        var bg = new TerminalGpuPipeline.BgVertex[(Cols * Rows + 1) * 6];
        var glyph = new TerminalGpuPipeline.GlyphVertex[Cols * Rows * 6];
        var cluster = new TerminalGpuPipeline.GlyphVertex[Cols * Rows * 6];
        int bgCount, glyphCount, clusterCount;
        fixed (TerminalGpuPipeline.BgVertex* pb = bg)
        fixed (TerminalGpuPipeline.GlyphVertex* pg = glyph)
        fixed (TerminalGpuPipeline.GlyphVertex* pc = cluster)
        {
            TerminalGpuPipeline.BuildVertices(pb, pg, screen, Cols, Rows, CellW, CellH, cx, cy, type, new Glyphs(), atlas,
                out bgCount, out glyphCount, 3, palette, skipLeads: true);
            clusterCount = TerminalGpuPipeline.BuildClusterVertices(pc, cluster.Length, screen, Cols, Rows, CellW, CellH,
                cx, cy, type, new Clusters(), clusterAtlas, palette);
        }
        return (MemoryMarshal.AsBytes(bg.AsSpan(0, bgCount)).ToArray(),
                MemoryMarshal.AsBytes(glyph.AsSpan(0, glyphCount)).ToArray(),
                MemoryMarshal.AsBytes(cluster.AsSpan(0, clusterCount)).ToArray());
    }

    internal static readonly (int X, int Y, ushort Type)[] CursorCases =
    [
        (-1, -1, 0), (1, 0, 100), (8, 0, 100), (9, 0, 100), (3, 1, 1), (10, 0, 50), (7, 0, 120),
    ];

    internal static string ClassicHash(uint[] palette)
    {
        using var sha = SHA256.Create();
        ScreenBuffer screen = Screen();
        foreach (var (x, y, type) in CursorCases)
        {
            var (bg, glyph, cluster) = BuildClassic(screen, x, y, type, palette);
            sha.TransformBlock(bg, 0, bg.Length, null, 0);
            sha.TransformBlock(glyph, 0, glyph.Length, null, 0);
            sha.TransformBlock(cluster, 0, cluster.Length, null, 0);
        }
        sha.TransformFinalBlock([], 0, 0);
        return Convert.ToHexString(sha.Hash!);
    }

    // Recorded against the unmodified TV20c-1 pipeline (see the class summary).
    internal const string GoldenDefault = "41DFDBE60750D034C87580EC151E8447C8F5A6766BAF61FD2ADCF61E7F7690A6";
    internal const string GoldenAmber = "5DB30F308B75C7F136503C1B58477D787EBF8FE6394FC136DDF3039DEB50253C";

    [Fact]
    public void Classic_vertex_streams_are_byte_identical_to_the_pre_TV20c_2_pipeline()
    {
        Assert.True(GpuPhysicalPalette.TryFind("amber", out GpuPhysicalPalette amber));
        string def = ClassicHash(GpuPhysicalPalette.Default.Argb.ToArray());
        string amb = ClassicHash(amber.Argb.ToArray());
        Assert.True(def == GoldenDefault && amb == GoldenAmber, $"classic hashes: default {def}, amber {amb}");
    }
}
