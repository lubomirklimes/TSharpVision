using System.Collections.ObjectModel;

namespace TSharpVision.Drivers.SDL.Gpu;

/// <summary>
/// A physical palette of the SDL GPU driver: the 16-entry ARGB table (<c>0xAARRGGBB</c>, index =
/// VGA attribute nibble) that defines it, and the final-frame RGB transform derived from that table
/// (<see cref="LatticeNodes"/>, <see cref="TransformRgb"/>), which the renderer applies once to the whole composed
/// frame: classic cells, styled surfaces and text, logos and pixel graphics. Exact at the 16 VGA colours.
/// The table is still what <c>TerminalGpuPipeline.BuildVertices</c> maps through in the explicit fallback when the
/// final-frame pass is unavailable (<see cref="GpuPaletteStageKind.CellTable"/>).
/// <para>
/// This is an output-stage substitution only: logical attributes, Borland palettes and
/// blink/intensity semantics are unchanged. Every table is precomputed once; selecting a palette
/// costs nothing per frame.
/// </para>
/// <para>Profiles, in <see cref="All"/> order:</para>
/// <list type="bullet">
/// <item><description><c>Default</c>: the classic VGA 16-colour mapping, byte-identical to the GPU
/// driver's historical table (the VGA text-mode DAC values with brown at index 6). What the driver
/// draws when no palette is configured. There is no separate VGA or CGA profile.</description></item>
/// <item><description><c>Green</c>, <c>Amber</c>, <c>Grayscale</c>: monochrome phosphor ramps.
/// For each VGA entry the Rec.601 luma <c>Y = 0.299 R + 0.587 G + 0.114 B</c> is computed,
/// normalised to 0..1. Index 0 stays exactly black; every other index uses
/// <c>t = 0.12 + 0.88 Y</c> (the 0.12 floor keeps dark blue distinguishable from black), and each
/// channel is <c>round(phosphor * t)</c> (midpoint away from zero) with phosphor colour Green
/// <c>(0x33, 0xFF, 0x33)</c>, Amber <c>(0xFF, 0xB0, 0x00)</c>, Grayscale <c>(0xFF, 0xFF, 0xFF)</c>.
/// Brightness therefore follows VGA luma order, except that Amber and Green draw indices 4, 12, 14 and 15
/// as luminous highlights (cream, pale phosphor green) so accelerators stand out (see <c>WithAmberHighlights</c>,
/// <c>WithGreenHighlights</c>).</description></item>
/// </list>
/// Alpha is always <c>0xFF</c>.
/// </summary>
internal sealed class GpuPhysicalPalette
{
    private readonly uint[] _argb;

    private GpuPhysicalPalette(string id, uint[] argb, bool identity = false)
    {
        Id         = id;
        _argb      = argb;
        Argb       = Array.AsReadOnly(argb);
        IsIdentity = identity;
        _lattice   = identity ? Array.Empty<uint>() : BuildLattice(argb, id);
        _cpuNodes  = new byte[_lattice.Length * 3];
        for (int i = 0; i < _lattice.Length; i++)
        {
            _cpuNodes[i * 3]     = (byte)(_lattice[i] >> 16);
            _cpuNodes[i * 3 + 1] = (byte)(_lattice[i] >> 8);
            _cpuNodes[i * 3 + 2] = (byte)_lattice[i];
        }
    }

    /// <summary>
    /// True for <c>Default</c>: the final-frame transform is the identity and is never run (no pass, no rounding).
    /// </summary>
    public bool IsIdentity { get; }

    private readonly uint[] _lattice;
    private readonly byte[] _cpuNodes;

    /// <summary>
    /// The final-frame transform's 64 node colours (<c>0xFFRRGGBB</c>), index <c>r*16 + g*4 + b</c> with
    /// <c>r, g, b</c> in 0..3 standing for the levels 0x00, 0x55, 0xAA, 0xFF. Empty for <c>Default</c>.
    /// See <see cref="TransformRgb"/> for the rule.
    /// </summary>
    internal ReadOnlySpan<uint> LatticeNodes => _lattice;

    /// <summary>Canonical id (one of the <c>DisplayPresetNames</c> values).</summary>
    public string Id { get; }

    /// <summary>16 entries <c>0xAARRGGBB</c>, index = VGA attribute nibble. Read-only view.</summary>
    public IReadOnlyList<uint> Argb { get; }

    /// <summary>The table as a span, for the per-cell hot paths (no allocation, no interface calls).</summary>
    internal ReadOnlySpan<uint> ArgbSpan => _argb;

    // ─── Tables ──────────────────────────────────────────────────────────────

    /// <summary>The classic VGA 16-colour text-mode table: the <c>Default</c> profile's data and the
    /// luma source of the phosphor ramps. Internal data only, not a selectable profile.</summary>
    private static readonly uint[] VgaTable =
    {
        0xFF000000, 0xFF0000AA, 0xFF00AA00, 0xFF00AAAA,
        0xFFAA0000, 0xFFAA00AA, 0xFFAA5500, 0xFFAAAAAA,
        0xFF555555, 0xFF5555FF, 0xFF55FF55, 0xFF55FFFF,
        0xFFFF5555, 0xFFFF55FF, 0xFFFFFF55, 0xFFFFFFFF,
    };


    private static readonly uint[] GreenTable     = WithGreenHighlights(PhosphorRamp(0x33, 0xFF, 0x33));
    private static readonly uint[] AmberTable     = WithAmberHighlights(PhosphorRamp(0xFF, 0xB0, 0x00));
    private static readonly uint[] GrayscaleTable = PhosphorRamp(0xFF, 0xFF, 0xFF);

    // Default owns a copy, so the ramp source table is never aliased by a profile.
    private static readonly GpuPhysicalPalette DefaultPalette   = new("Default",   (uint[])VgaTable.Clone(), identity: true);
    private static readonly GpuPhysicalPalette GreenPalette     = new("Green",     GreenTable);
    private static readonly GpuPhysicalPalette AmberPalette     = new("Amber",     AmberTable);
    private static readonly GpuPhysicalPalette GrayscalePalette = new("Grayscale", GrayscaleTable);

    private static readonly ReadOnlyCollection<GpuPhysicalPalette> AllPalettes = Array.AsReadOnly(new[]
    {
        DefaultPalette, GreenPalette, AmberPalette, GrayscalePalette,
    });

    /// <summary>The palette the driver uses when none is configured (the classic VGA 16-colour mapping).</summary>
    public static GpuPhysicalPalette Default => DefaultPalette;

    /// <summary>All profiles: Default, Green, Amber, Grayscale.</summary>
    public static IReadOnlyList<GpuPhysicalPalette> All => AllPalettes;

    /// <summary>
    /// Finds a profile by id, ignoring case and surrounding whitespace. Null, empty, blank or
    /// unknown ids return <see langword="false"/> and <see cref="Default"/>.
    /// </summary>
    public static bool TryFind(string? id, out GpuPhysicalPalette palette)
    {
        if (!string.IsNullOrWhiteSpace(id))
        {
            string trimmed = id.Trim();
            foreach (GpuPhysicalPalette candidate in AllPalettes)
            {
                if (string.Equals(candidate.Id, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    palette = candidate;
                    return true;
                }
            }
        }
        palette = DefaultPalette;
        return false;
    }

    /// <inheritdoc/>
    public override string ToString() => Id;

    // ─── Ramp derivation ─────────────────────────────────────────────────────

    /// <summary>Rec.601 luma of an ARGB entry, normalised to 0..1.</summary>
    internal static double Luma(uint argb)
    {
        double r = (argb >> 16) & 0xFF, g = (argb >> 8) & 0xFF, b = argb & 0xFF;
        return (0.299 * r + 0.587 * g + 0.114 * b) / 255.0;
    }

    private static uint[] PhosphorRamp(byte pr, byte pg, byte pb)
    {
        var table = new uint[16];
        table[0] = 0xFF000000;
        for (int i = 1; i < 16; i++)
        {
            double t = 0.12 + 0.88 * Luma(VgaTable[i]);
            uint r = Scale(pr, t), g = Scale(pg, t), b = Scale(pb, t);
            table[i] = 0xFF000000u | (r << 16) | (g << 8) | b;
        }
        return table;
    }

    /// <summary>
    /// Amber highlight phosphor. On a pure luma ramp red (4) lands next to black, so the logical Color
    /// palette's accelerators (red on light gray, beside black text: menu bar, menus, status line) became almost
    /// indistinguishable from the text around them. Red, bright red, yellow (dialog and button mnemonics) and white
    /// are therefore drawn as luminous cream in the same amber hue (about 40°, never pure white), ordered
    /// 4 &lt; 12 &lt; 14 &lt; 15 so white stays the brightest entry. Every other index keeps its ramp value. (Applied in a method, not a
    /// field initializer, because <c>AmberTable</c> is initialised before fields declared after it.)
    /// </summary>
    private static uint[] WithAmberHighlights(uint[] table)
    {
        table[4]  = 0xFFFFCE6E; // red         → (255, 206, 110)
        table[12] = 0xFFFFD478; // bright red  → (255, 212, 120)
        table[14] = 0xFFFFDA84; // yellow      → (255, 218, 132)
        table[15] = 0xFFFFE49C; // white       → (255, 228, 156)
        return table;
    }

    /// <summary>
    /// Green highlight phosphor. The same structural issue as Amber: on the pure luma ramp red (4) is
    /// <c>#0F4B0F</c>, only 2.03:1 against the black text beside it on the light gray bar. Red, bright red, yellow
    /// and white are therefore drawn as pale phosphor green with equal red and blue channels, so the hue is exactly
    /// the ramp's 120° (and stays so under the ShadowMask); never pure white, ordered 4 &lt; 12 &lt; 14 &lt; 15 so
    /// white stays the brightest entry. Every other index keeps its ramp value. Green's light bar (7) is brighter
    /// than Amber's, so the accelerator-on-bar ratio tops out lower (2.24:1 for <c>0x74</c>; 4.69:1 for <c>0x24</c>
    /// on the selected bar).
    /// </summary>
    private static uint[] WithGreenHighlights(uint[] table)
    {
        table[4]  = 0xFF98FF98; // red         → (152, 255, 152)
        table[12] = 0xFFA0FFA0; // bright red  → (160, 255, 160)
        table[14] = 0xFFA8FFA8; // yellow      → (168, 255, 168)
        table[15] = 0xFFC8FFC8; // white       → (200, 255, 200)
        return table;
    }

    private static uint Scale(byte channel, double t) =>
        (uint)Math.Clamp(Math.Round(channel * t, MidpointRounding.AwayFromZero), 0, 255);

    // ─── Final-frame transform ────────────────────────────────────

    /// <summary>Lattice levels per axis: 0x00, 0x55, 0xAA, 0xFF (every VGA component is one of them).</summary>
    internal const int LatticeLevels = 4;

    /// <summary>Lattice nodes: <see cref="LatticeLevels"/>³.</summary>
    internal const int LatticeNodeCount = LatticeLevels * LatticeLevels * LatticeLevels;

    private static int LevelOf(uint component) => (int)(component / 0x55);

    private static int NodeIndex(uint argb) =>
        LevelOf((argb >> 16) & 0xFF) * 16 + LevelOf((argb >> 8) & 0xFF) * 4 + LevelOf(argb & 0xFF);

    private static uint NodeColor(int index) =>
        0xFF000000u | ((uint)(index / 16) * 0x55u << 16) | ((uint)(index / 4 % 4) * 0x55u << 8) | (uint)(index % 4) * 0x55u;

    /// <summary>
    /// Builds the 64 lattice nodes of a non-Default palette from its 16-entry table:
    /// (1) the 16 VGA nodes take the table entry; (2) a node that is the exact midpoint of two VGA colours takes the
    /// average of the two mapped entries (over all such pairs), so a 50 % blend of those canonical colours maps as
    /// the 1.2 blend did; (3) every other node takes the 1.2 ramp of its own Rec.601 luma,
    /// <c>round(phosphor * (0.12 + 0.88 Y))</c> with the phosphor colour of the palette (the table's white before
    /// highlights). All values are rounded to bytes (midpoint away from zero).
    /// </summary>
    private static uint[] BuildLattice(uint[] table, string id)
    {
        (byte pr, byte pg, byte pb) = id switch
        {
            "Green" => ((byte)0x33, (byte)0xFF, (byte)0x33),
            "Amber" => ((byte)0xFF, (byte)0xB0, (byte)0x00),
            _       => ((byte)0xFF, (byte)0xFF, (byte)0xFF),
        };
        var nodes  = new uint[LatticeNodeCount];
        var pinned = new bool[LatticeNodeCount];
        for (int n = 0; n < LatticeNodeCount; n++)
        {
            double t = 0.12 + 0.88 * Luma(NodeColor(n));
            nodes[n] = 0xFF000000u | (Scale(pr, t) << 16) | (Scale(pg, t) << 8) | Scale(pb, t);
        }
        for (int i = 0; i < 16; i++)
        {
            int n = NodeIndex(VgaTable[i]);
            nodes[n]  = 0xFF000000u | table[i];
            pinned[n] = true;
        }

        var sum   = new double[LatticeNodeCount * 3];
        var count = new int[LatticeNodeCount];
        for (int i = 0; i < 16; i++)
            for (int j = i + 1; j < 16; j++)
            {
                uint a = VgaTable[i], b = VgaTable[j];
                bool isNode = true;
                int index = 0;
                for (int shift = 16, weight = 16; shift >= 0; shift -= 8, weight /= 4)
                {
                    uint sumC = ((a >> shift) & 0xFF) + ((b >> shift) & 0xFF);
                    if (sumC % (2 * 0x55) != 0) { isNode = false; break; }
                    index += (int)(sumC / (2 * 0x55)) * weight;
                }
                if (!isNode || pinned[index]) continue;
                count[index]++;
                for (int c = 0, shift = 16; c < 3; c++, shift -= 8)
                    sum[index * 3 + c] += (((table[i] >> shift) & 0xFF) + ((table[j] >> shift) & 0xFF)) / 2.0;
            }
        for (int n = 0; n < LatticeNodeCount; n++)
        {
            if (count[n] == 0) continue;
            uint r = Round(sum[n * 3] / count[n]), g = Round(sum[n * 3 + 1] / count[n]), b = Round(sum[n * 3 + 2] / count[n]);
            nodes[n] = 0xFF000000u | (r << 16) | (g << 8) | b;
        }
        return nodes;
    }

    private static uint Round(double v) => (uint)Math.Clamp(Math.Round(v, MidpointRounding.AwayFromZero), 0, 255);

    /// <summary>
    /// CPU reference of the final-frame transform (the shader <c>PhysicalPaletteFrag.hlsl</c> implements the same
    /// math): gamma-encoded RGB in, trilinear interpolation between the 8 surrounding <see cref="LatticeNodes"/>
    /// (per axis <c>p = c/255 * 3</c>, <c>i = min(floor p, 2)</c>, <c>f = p - i</c>), clamped and rounded to the
    /// nearest byte. Exact at the 16 VGA colours. Alpha is not an input: callers keep it unchanged.
    /// <c>Default</c> returns its input.
    /// </summary>
    internal (byte R, byte G, byte B) TransformRgb(byte r, byte g, byte b)
    {
        if (IsIdentity) return (r, g, b);
        float pr = r * (3f / 255f), pg = g * (3f / 255f), pb = b * (3f / 255f);
        int ri = Math.Min((int)pr, LatticeLevels - 2), gi = Math.Min((int)pg, LatticeLevels - 2), bi = Math.Min((int)pb, LatticeLevels - 2);
        float rf = pr - ri, gf = pg - gi, bf = pb - bi;
        // Weights in the same order as the shader's loops (r outer, b inner); products formed the same way.
        float w0 = 1 - rf, w1 = rf, v0 = 1 - gf, v1 = gf, u0 = 1 - bf, u1 = bf;
        ReadOnlySpan<byte> n = _cpuNodes;
        int o000 = (ri * 16 + gi * 4 + bi) * 3;
        const int R1 = 16 * 3, G1 = 4 * 3, B1 = 3;
        float c0 = 0, c1 = 0, c2 = 0;
        Acc(n, o000,               w0 * v0 * u0, ref c0, ref c1, ref c2);
        Acc(n, o000 + B1,          w0 * v0 * u1, ref c0, ref c1, ref c2);
        Acc(n, o000 + G1,          w0 * v1 * u0, ref c0, ref c1, ref c2);
        Acc(n, o000 + G1 + B1,     w0 * v1 * u1, ref c0, ref c1, ref c2);
        Acc(n, o000 + R1,          w1 * v0 * u0, ref c0, ref c1, ref c2);
        Acc(n, o000 + R1 + B1,     w1 * v0 * u1, ref c0, ref c1, ref c2);
        Acc(n, o000 + R1 + G1,     w1 * v1 * u0, ref c0, ref c1, ref c2);
        Acc(n, o000 + R1 + G1 + B1, w1 * v1 * u1, ref c0, ref c1, ref c2);
        return (ToByte(c0), ToByte(c1), ToByte(c2));
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static void Acc(ReadOnlySpan<byte> n, int o, float w, ref float c0, ref float c1, ref float c2)
    {
        c0 += w * n[o];
        c1 += w * n[o + 1];
        c2 += w * n[o + 2];
    }

    /// <summary><see cref="TransformRgb"/> on a <c>0xAARRGGBB</c> value; alpha passes through unchanged.</summary>
    internal uint TransformArgb(uint argb)
    {
        if (IsIdentity) return argb;
        var (r, g, b) = TransformRgb((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
        return (argb & 0xFF000000u) | ((uint)r << 16) | ((uint)g << 8) | b;
    }

    /// <summary>
    /// Applies the transform in place to tightly packed RGBA8 pixels (the CPU-compositing fallback). Alpha is kept.
    /// A frame holds few distinct colours (cells, flat styled surfaces), so results are memoised per call in a
    /// 4096-entry direct-mapped cache on the stack. Allocation-free.
    /// </summary>
    internal void TransformRgba(Span<byte> rgba)
    {
        if (IsIdentity) return;
        const int CacheSize = 4096;
        Span<int> keys = stackalloc int[CacheSize];
        Span<int> values = stackalloc int[CacheSize];
        keys.Fill(-1);
        for (int i = 0; i + 3 < rgba.Length; i += 4)
        {
            int key = rgba[i] << 16 | rgba[i + 1] << 8 | rgba[i + 2];
            int slot = (int)((uint)(key * -1640531535) >> 20);   // Fibonacci hash, top 12 bits
            int packed;
            if (keys[slot] == key) packed = values[slot];
            else
            {
                var (r, g, b) = TransformRgb(rgba[i], rgba[i + 1], rgba[i + 2]);
                packed = r << 16 | g << 8 | b;
                keys[slot] = key;
                values[slot] = packed;
            }
            rgba[i] = (byte)(packed >> 16); rgba[i + 1] = (byte)(packed >> 8); rgba[i + 2] = (byte)packed;
        }
    }

    private static byte ToByte(float v) => (byte)Math.Clamp((int)MathF.Floor(v + 0.5f), 0, 255);

    /// <summary>
    /// The shader uniforms: 64 <c>float4</c> (node / 255, alpha 1), 1024 bytes, in <see cref="LatticeNodes"/> order.
    /// </summary>
    internal void WriteShaderNodes(Span<System.Numerics.Vector4> destination)
    {
        for (int i = 0; i < _lattice.Length; i++)
        {
            uint v = _lattice[i];
            destination[i] = new System.Numerics.Vector4(
                ((v >> 16) & 0xFF) / 255f, ((v >> 8) & 0xFF) / 255f, (v & 0xFF) / 255f, 1f);
        }
    }
}
