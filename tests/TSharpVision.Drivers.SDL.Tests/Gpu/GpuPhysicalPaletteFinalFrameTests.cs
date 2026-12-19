using TSharpVision.Drivers.SDL.Gpu;

namespace TSharpVision.Drivers.SDL.Tests.Gpu;

/// <summary>
/// TV20e-2c: the final-frame transform of the physical palettes (CPU reference, which the shader mirrors).
/// Device-free. GPU results are compared to this reference within ±1 per channel in the native tests.
/// </summary>
public sealed class GpuPhysicalPaletteFinalFrameTests
{
    private static GpuPhysicalPalette P(string id) => GpuPhysicalPalette.All.Single(p => p.Id == id);

    public static TheoryData<string> NonDefault => new() { "Green", "Amber", "Grayscale" };

    private static (byte, byte, byte) Rgb(uint argb) => ((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    [Fact]
    public void Default_is_the_identity_and_has_no_lattice()
    {
        GpuPhysicalPalette d = GpuPhysicalPalette.Default;
        Assert.True(d.IsIdentity);
        Assert.Equal(0, d.LatticeNodes.Length);
        for (int v = 0; v < 256; v += 17)
            Assert.Equal(((byte)v, (byte)(255 - v), (byte)(v / 2)), d.TransformRgb((byte)v, (byte)(255 - v), (byte)(v / 2)));
        Assert.Equal(0x12345678u, d.TransformArgb(0x12345678u));
        byte[] px = [1, 2, 3, 4, 200, 100, 50, 0];
        d.TransformRgba(px);
        Assert.Equal(new byte[] { 1, 2, 3, 4, 200, 100, 50, 0 }, px);
    }

    [Theory, MemberData(nameof(NonDefault))]
    public void The_16_canonical_colours_map_exactly_to_the_1_2_table(string id)
    {
        GpuPhysicalPalette p = P(id);
        Assert.False(p.IsIdentity);
        for (int i = 0; i < 16; i++)
            Assert.Equal(Rgb(p.Argb[i]), p.TransformRgb(
                (byte)(GpuPhysicalPaletteTests.LegacyVga16[i] >> 16),
                (byte)(GpuPhysicalPaletteTests.LegacyVga16[i] >> 8),
                (byte)GpuPhysicalPaletteTests.LegacyVga16[i]));
    }

    [Theory, MemberData(nameof(NonDefault))]
    public void Lattice_nodes_follow_the_documented_rule(string id)
    {
        GpuPhysicalPalette p = P(id);
        ReadOnlySpan<uint> nodes = p.LatticeNodes;
        Assert.Equal(GpuPhysicalPalette.LatticeNodeCount, nodes.Length);
        foreach (uint n in nodes) Assert.Equal(0xFFu, n >> 24);
        // Black node black, white node = table white; a node that is a midpoint of two VGA colours (red #AA0000 and
        // light gray #AAAAAA, also dark gray #555555 and light red #FF5555 -> #AA5555) is the average of the mapped pairs.
        Assert.Equal(0xFF000000u, nodes[0]);
        Assert.Equal(p.Argb[15], nodes[63]);
        uint red = p.Argb[4], lgray = p.Argb[7], dgray = p.Argb[8], lred = p.Argb[12];
        uint mid = nodes[2 * 16 + 1 * 4 + 1];
        for (int shift = 16; shift >= 0; shift -= 8)
        {
            double expected = ((((red >> shift) & 0xFF) + ((lgray >> shift) & 0xFF)) / 2.0
                             + (((dgray >> shift) & 0xFF) + ((lred >> shift) & 0xFF)) / 2.0) / 2.0;
            Assert.Equal((uint)Math.Round(expected, MidpointRounding.AwayFromZero), (mid >> shift) & 0xFF);
        }
    }

    [Theory, MemberData(nameof(NonDefault))]
    public void Black_stays_black_and_neutral_grays_are_monotonic(string id)
    {
        GpuPhysicalPalette p = P(id);
        Assert.Equal(((byte)0, (byte)0, (byte)0), p.TransformRgb(0, 0, 0));
        double prev = -1;
        for (int v = 0; v <= 255; v++)
        {
            var (r, g, b) = p.TransformRgb((byte)v, (byte)v, (byte)v);
            double y = 0.299 * r + 0.587 * g + 0.114 * b;
            // Trilinear interpolation along the gray diagonal is a cubic inside a lattice cell; with byte rounding it may
            // dip by at most about one luma unit, never more.
            Assert.True(y >= prev - 1.5, $"{id}: gray {v} -> luma {y} < {prev}");
            prev = y;
        }
    }

    [Fact]
    public void Grayscale_output_is_always_neutral()
    {
        GpuPhysicalPalette g = P("Grayscale");
        var rng = new Random(20262);
        for (int i = 0; i < 5000; i++)
        {
            var (r, gg, b) = g.TransformRgb((byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(256));
            Assert.Equal(r, gg);
            Assert.Equal(gg, b);
        }
    }

    [Fact]
    public void Green_and_amber_keep_their_phosphor_hue_on_saturated_inputs()
    {
        uint[] inputs = [0xFF0000, 0x00FF00, 0x0000FF, 0xFFFF00, 0x00FFFF, 0xFF00FF, 0x808080, 0x3366CC];
        foreach (uint c in inputs)
        {
            var (gr, gg, gb) = P("Green").TransformRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c);
            Assert.True(gg >= gr && gr == gb, $"Green {c:X6} -> {gr},{gg},{gb}");
            var (ar, ag, ab) = P("Amber").TransformRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c);
            Assert.True(ar >= ag && ag >= ab, $"Amber {c:X6} -> {ar},{ag},{ab}");
        }
    }

    // Representative styled theme colours (modern light/dark surfaces and accents, Windows 3.1 teal/navy, GEM).
    [Theory]
    [InlineData(0xF3F3F3u)] [InlineData(0x202020u)] [InlineData(0x0078D4u)] [InlineData(0x008080u)]
    [InlineData(0x000080u)] [InlineData(0xC0C0C0u)] [InlineData(0x00A800u)] [InlineData(0xFFFFFFu)]
    public void Styled_theme_colours_match_an_independent_trilinear_reference(uint rgb)
    {
        foreach (string id in new[] { "Green", "Amber", "Grayscale" })
        {
            GpuPhysicalPalette p = P(id);
            var actual = p.TransformRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
            var expected = Reference(p, rgb);
            Assert.True(Math.Abs(actual.Item1 - expected.R) <= 1 && Math.Abs(actual.Item2 - expected.G) <= 1
                && Math.Abs(actual.Item3 - expected.B) <= 1, $"{id} {rgb:X6}: {actual} vs {expected}");
        }
    }

    // Double precision reference, written independently of the production loop.
    internal static (int R, int G, int B) Reference(GpuPhysicalPalette p, uint rgb)
    {
        double[] c = [((rgb >> 16) & 0xFF) / 255.0 * 3, ((rgb >> 8) & 0xFF) / 255.0 * 3, (rgb & 0xFF) / 255.0 * 3];
        int[] i = c.Select(v => Math.Min((int)Math.Floor(v), 2)).ToArray();
        double[] f = [c[0] - i[0], c[1] - i[1], c[2] - i[2]];
        double[] o = new double[3];
        ReadOnlySpan<uint> nodes = p.LatticeNodes;
        for (int corner = 0; corner < 8; corner++)
        {
            int dr = corner >> 2, dg = (corner >> 1) & 1, db = corner & 1;
            double w = (dr == 1 ? f[0] : 1 - f[0]) * (dg == 1 ? f[1] : 1 - f[1]) * (db == 1 ? f[2] : 1 - f[2]);
            uint n = nodes[(i[0] + dr) * 16 + (i[1] + dg) * 4 + i[2] + db];
            o[0] += w * ((n >> 16) & 0xFF); o[1] += w * ((n >> 8) & 0xFF); o[2] += w * (n & 0xFF);
        }
        return ((int)Math.Round(o[0]), (int)Math.Round(o[1]), (int)Math.Round(o[2]));
    }

    [Theory, MemberData(nameof(NonDefault))]
    public void Rgba_transform_keeps_alpha_and_matches_the_scalar_transform(string id)
    {
        GpuPhysicalPalette p = P(id);
        var rng = new Random(7);
        byte[] px = new byte[4 * 1000];
        rng.NextBytes(px);
        for (int i = 0; i < 400; i += 4) { px[i] = 0xAA; px[i + 1] = 0; px[i + 2] = 0; }   // a run of equal colours
        byte[] copy = (byte[])px.Clone();
        p.TransformRgba(px);
        for (int i = 0; i < px.Length; i += 4)
        {
            Assert.Equal(copy[i + 3], px[i + 3]);
            Assert.Equal(p.TransformRgb(copy[i], copy[i + 1], copy[i + 2]), (px[i], px[i + 1], px[i + 2]));
        }
        Assert.Equal(0x7F000000u | (p.Argb[4] & 0xFFFFFF), p.TransformArgb(0x7FAA0000u));
    }

    [Theory, MemberData(nameof(NonDefault))]
    public void Output_is_clamped_for_every_extreme(string id)
    {
        GpuPhysicalPalette p = P(id);
        foreach (byte r in new byte[] { 0, 1, 84, 85, 86, 169, 170, 171, 254, 255 })
            foreach (byte g in new byte[] { 0, 85, 170, 255 })
                foreach (byte b in new byte[] { 0, 254, 255 })
                {
                    var o = p.TransformRgb(r, g, b);
                    var e = Reference(p, (uint)(r << 16 | g << 8 | b));
                    Assert.InRange(o.Item1 - e.R, -1, 1);
                    Assert.InRange(o.Item2 - e.G, -1, 1);
                    Assert.InRange(o.Item3 - e.B, -1, 1);
                }
    }

    [Fact]
    public void Shader_uniforms_hold_the_nodes_and_viewport()
    {
        GpuPaletteUniforms u = GpuPaletteUniforms.Build(P("Amber"), 720, 400);
        Assert.Equal(1040, GpuPaletteUniforms.SizeInBytes);
        Assert.Equal(1040, System.Runtime.CompilerServices.Unsafe.SizeOf<GpuPaletteUniforms>());
        Assert.Equal(720f, u.V0.X);
        Assert.Equal(1f / 400, u.V0.W);
        unsafe
        {
            uint red = P("Amber").LatticeNodes[2 * 16];
            Assert.Equal(((red >> 16) & 0xFF) / 255f, u.Nodes[2 * 16 * 4]);
            Assert.Equal(1f, u.Nodes[2 * 16 * 4 + 3]);
        }
    }

    [Fact]
    public void Cpu_cost_of_the_transform_and_the_uniform_build_is_reported()
    {
        // Measurement only (bounds are generous): a 1920x1080 frame through the CPU fallback transform, a typical
        // cell frame (long runs of equal colours) and a worst case (every pixel different), and the per-frame
        // uniform build of the shader path.
        GpuPhysicalPalette amber = P("Amber");
        byte[] runs = new byte[1920 * 1080 * 4], noise = new byte[runs.Length];
        for (int i = 0; i < runs.Length; i += 4) { int c = i / 4 / 9 % 16; runs[i] = (byte)(c * 17); runs[i + 1] = 0x55; runs[i + 2] = 0xAA; runs[i + 3] = 255; }
        new Random(3).NextBytes(noise);
        // Warm up past tiered JIT (the fallback runs every frame, so it executes optimised code).
        byte[] warm = new byte[256 * 256 * 4];
        for (int k = 0; k < 40; k++) { new Random(k).NextBytes(warm); amber.TransformRgba(warm); }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        amber.TransformRgba(runs);
        double runsMs = sw.Elapsed.TotalMilliseconds;
        sw.Restart();
        amber.TransformRgba(noise);
        double noiseMs = sw.Elapsed.TotalMilliseconds;
        sw.Restart();
        const int n = 10000;
        float sink = 0;
        for (int i = 0; i < n; i++) sink += GpuPaletteUniforms.Build(amber, 1920, 1080).V0.X;
        double uniformUs = sw.Elapsed.TotalMilliseconds * 1000 / n;
        Console.WriteLine($"[TV20e-2c] CPU transform 1920x1080: runs {runsMs:0.0} ms, all-distinct {noiseMs:0.0} ms; uniform build {uniformUs:0.00} us/frame ({sink > 0})");
        Assert.True(uniformUs < 1000);
    }

    [Fact]
    public void Shader_asset_is_embedded()
    {
        using var stream = typeof(GpuPhysicalPalette).Assembly.GetManifestResourceStream(GpuPaletteStage.FragmentShaderResource);
        Assert.NotNull(stream);
        Span<byte> magic = stackalloc byte[4];
        Assert.Equal(4, stream!.Read(magic));
        Assert.Equal(0x07230203u, BitConverter.ToUInt32(magic));   // SPIR-V magic
    }
}
