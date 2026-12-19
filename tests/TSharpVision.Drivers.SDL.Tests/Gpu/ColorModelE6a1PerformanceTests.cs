using System.Diagnostics;
using System.Runtime.CompilerServices;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.GlyphComposition;
using TSharpVision.Drivers.SDL.Tests.Gpu.Styled;
using TSharpVision.Semantics;
using Xunit.Abstractions;

namespace TSharpVision.Drivers.SDL.Tests.Gpu;

/// <summary>
/// TV20e-6a-1 cell colour model costs (Release, <c>Category=StyledPerf</c>), measured with the same fixtures before and
/// after the phase: the cell size and buffer memory at 80×25, 120×40 and 240×67, the two full-buffer copies a frame makes
/// (the renderer's snapshot loop and a span copy), the row writers, the classic vertex build and the styled CPU
/// preparation. Reported, not asserted. <see cref="Palette_only_fixture_costs_are_measured"/> uses only the 1.2 API so
/// the numbers are comparable across the change.
/// </summary>
[Collection("SDL initialization")]
[Trait("Category", "StyledPerf")]
public sealed unsafe class ColorModelE6a1PerformanceTests
{
    private readonly ITestOutputHelper _output;
    public ColorModelE6a1PerformanceTests(ITestOutputHelper output) => _output = output;

    private const int Warmup = 100, Samples = 1000;
    internal static readonly (uint Cols, uint Rows)[] Sizes = [(80, 25), (120, 40), (240, 67)];

    internal static (double P50, double P95, double Bytes) Measure(Action op, int samples = Samples)
    {
        for (int i = 0; i < Math.Min(Warmup, samples); i++) op();
        var t = new double[samples];
        long bytes = 0;
        for (int i = 0; i < samples; i++)
        {
            long a0 = GC.GetAllocatedBytesForCurrentThread();
            long t0 = Stopwatch.GetTimestamp();
            op();
            long t1 = Stopwatch.GetTimestamp();
            bytes += GC.GetAllocatedBytesForCurrentThread() - a0;
            t[i] = (t1 - t0) * 1e6 / Stopwatch.Frequency;
        }
        Array.Sort(t);
        return (t[samples / 2], t[samples * 95 / 100], (double)bytes / samples);
    }

    internal static void Report(ITestOutputHelper output, string name, (double P50, double P95, double Bytes) m) =>
        output.WriteLine($"{name,-58} p50 {m.P50,9:F2} us  p95 {m.P95,9:F2} us  alloc {m.Bytes,8:F0} B");

    internal sealed class Source : IGpuGlyphSource
    {
        public const int CellW = 8, CellH = 16;
        private readonly Dictionary<char, byte[]> _alpha = new();
        public GlyphPhase PhaseForCell(int column, int row, int cellWidth, int cellHeight) => new(column & 1, row & 1);
        public GpuGlyphKey CreateKey(char ch, GlyphPhase phase) => GpuGlyphKey.PhaseIndependent(ch);
        public byte[] GetAlpha(GpuGlyphKey key)
        {
            if (!_alpha.TryGetValue(key.Character, out byte[]? a))
                _alpha[key.Character] = a = Enumerable.Range(0, CellW * CellH).Select(i => (byte)((i * 7 + key.Character) & 0xFF)).ToArray();
            return a;
        }
    }

    /// <summary>A text-like screen: every attribute, letters and blanks (the same content before and after).</summary>
    internal static ScreenBuffer TextScreen(uint cols, uint rows)
    {
        var s = new ScreenBuffer(cols, rows);
        for (uint y = 0; y < rows; y++)
            for (uint x = 0; x < cols; x++)
                s.SetChar(x, y, new TScreenChar((x + y) % 5 == 0 ? ' ' : (char)('A' + (x * 7 + y) % 26), (TColorAttr)(byte)((x + y * 3) & 0xFF)));
        return s;
    }

    [Fact]
    public void Palette_only_fixture_costs_are_measured()
    {
        _output.WriteLine($"sizeof(TScreenChar) = {Unsafe.SizeOf<TScreenChar>()} B, sizeof(TColorAttr) = {Unsafe.SizeOf<TColorAttr>()} B");
        foreach ((uint cols, uint rows) in Sizes)
        {
            long cells = cols * rows;
            _output.WriteLine($"{cols}x{rows}: {cells} cells, {cells * Unsafe.SizeOf<TScreenChar>()} B per cell buffer");
            ScreenBuffer src = TextScreen(cols, rows), dst = new(cols, rows);
            Report(_output, $"snapshot copy loop (SetChar/GetChar) {cols}x{rows}", Measure(() =>
            {
                for (uint y = 0; y < rows; y++)
                    for (uint x = 0; x < cols; x++) dst.SetChar(x, y, src.GetChar(x, y));
            }));
            Report(_output, $"span copy {cols}x{rows}", Measure(() => src.Data.CopyTo(dst.Data)));

            using var atlas = new TerminalAtlas(Source.CellW, Source.CellH);
            var bg = new TerminalGpuPipeline.BgVertex[(cells + 1) * 6 * 2];
            var glyph = new TerminalGpuPipeline.GlyphVertex[cells * 6];
            var source = new Source();
            ReadOnlySpan<uint> vga = GpuPhysicalPalette.Default.ArgbSpan;
            uint[] palette = vga.ToArray();
            Report(_output, $"classic vertex build {cols}x{rows}", Measure(() =>
            {
                fixed (TerminalGpuPipeline.BgVertex* pb = bg)
                fixed (TerminalGpuPipeline.GlyphVertex* pg = glyph)
                    TerminalGpuPipeline.BuildVertices(pb, pg, src, cols, rows, Source.CellW, Source.CellH,
                        -1, -1, 0, source, atlas, out _, out _, 2, palette);
            }, samples: 200));
        }

        var row = new TScreenChar[120];
        Report(_output, "moveChar 120 cells", Measure(() => new TDrawBuffer(row).moveChar(0, 'x', 0x1E, 120)));
        string text = new('a', 120);
        Report(_output, "moveStr 120 cells", Measure(() => new TDrawBuffer(row).moveStr(0, text, 0x1E)));
        Report(_output, "moveCStr 120 cells", Measure(() => new TDrawBuffer(row).moveCStr(0, "~F~ile " + text, 0x1E1F)));

        using var scene = new StyledTestScene(120, 37).Populate();
        SemanticSnapshot snap = SemanticCapture.BuilderFor(scene.App).Capture(scene.App, ScreenGeneration.Current);
        var state = new TerminalGpuPipeline.StyledCpuState();
        StyledTheme[] pair = [StyledTheme.Light, StyledTheme.Light with { }];
        int flip = 0;
        Report(_output, "styled prepare, re-projection 120x37 (modern-light)", Measure(() =>
            TerminalGpuPipeline.PrepareStyledCpu(snap, pair[++flip & 1], scene.Screen, 120, 37,
                StyledClassicParityTests.CellW, StyledClassicParityTests.CellH, 1f, -1, -1, 0, state)));
        Report(_output, "styled prepare, idle frame 120x37 (modern-light)", Measure(() =>
            TerminalGpuPipeline.PrepareStyledCpu(snap, StyledTheme.Light, scene.Screen, 120, 37,
                StyledClassicParityTests.CellW, StyledClassicParityTests.CellH, 1f, -1, -1, 0, state)));
    }

    /// <summary>TV20e-6a-1 only (no "before"): the same builds over a screen where every other cell has explicit RGB.</summary>
    [Fact]
    public void Explicit_rgb_costs_are_measured()
    {
        foreach ((uint cols, uint rows) in Sizes)
        {
            ScreenBuffer src = TextScreen(cols, rows);
            for (int i = 0; i < src.Data.Length; i += 2) src.Data[i].SetRgbColors(new TColorRGB((uint)i & 0xFFFFFF), new TColorRGB(0x204020));
            long cells = cols * rows;
            using var atlas = new TerminalAtlas(Source.CellW, Source.CellH);
            var bg = new TerminalGpuPipeline.BgVertex[(cells + 1) * 6 * 2];
            var glyph = new TerminalGpuPipeline.GlyphVertex[cells * 6];
            var source = new Source();
            uint[] table = StyledTheme.Dark.CellPalette.ArgbSpan.ToArray();
            Report(_output, $"vertex build, 50% RGB cells, theme table {cols}x{rows}", Measure(() =>
            {
                fixed (TerminalGpuPipeline.BgVertex* pb = bg)
                fixed (TerminalGpuPipeline.GlyphVertex* pg = glyph)
                    TerminalGpuPipeline.BuildVertices(pb, pg, src, cols, rows, Source.CellW, Source.CellH,
                        -1, -1, 0, source, atlas, out _, out _, 2, table);
            }, samples: 200));
            GpuPhysicalPalette amber = GpuPhysicalPalette.All.First(p => !p.IsIdentity);
            Report(_output, $"vertex build, 50% RGB cells, physical fallback {cols}x{rows}", Measure(() =>
            {
                fixed (TerminalGpuPipeline.BgVertex* pb = bg)
                fixed (TerminalGpuPipeline.GlyphVertex* pg = glyph)
                    TerminalGpuPipeline.BuildVertices(pb, pg, src, cols, rows, Source.CellW, Source.CellH,
                        -1, -1, 0, source, atlas, out _, out _, 2, table, false, ReadOnlySpan<byte>.Empty, default, amber);
            }, samples: 200));
        }
        var row = new TScreenChar[120];
        TColorRGB fg = new(0xFF8000), back = new(0x204020);
        Report(_output, "moveChar 120 cells, RGB overload", Measure(() => new TDrawBuffer(row).moveChar(0, 'x', 0x1E, 120, fg, back)));
        string text = new('a', 120);
        Report(_output, "moveStr 120 cells, RGB overload", Measure(() => new TDrawBuffer(row).moveStr(0, text, 0x1E, fg, back)));
        Report(_output, "putRgbColors 120 cells", Measure(() => new TDrawBuffer(row).putRgbColors(0, fg, back, 120)));
        Report(_output, "theme switch: cell table (ForCellPass, cached)", Measure(() =>
            PackagedThemes.LightsDark.CellPalette.ForCellPass(GpuPhysicalPalette.Default, finalFrame: true)));
    }
}
