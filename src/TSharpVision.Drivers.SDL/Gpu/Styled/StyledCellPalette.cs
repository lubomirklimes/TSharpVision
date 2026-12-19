namespace TSharpVision.Drivers.SDL.Gpu.Styled;

/// <summary>
/// A styled theme's colours for the 16 classic cell colour indices (<see cref="TColorAttr"/> foreground low
/// nibble, background high nibble; the same table serves both channels, a set high bit is a bright background, there is
/// no blink). Styled frames draw every cell's palette channels through it, so Keep content (editors, help text, custom
/// <c>Draw()</c> views) follows the theme; explicit RGB channels of a cell are never remapped (<see cref="TScreenCellColors"/>).
/// </summary>
/// <remarks>
/// The mapping is by colour <b>index</b>, deterministic, with no RGB similarity matching. A <see cref="TColorAttr"/> is an
/// already resolved index pair: the <c>TPalette</c> role that produced it is not known, so roles sharing an index share
/// the mapped colour. Immutable; shared by the UI and render threads.
/// </remarks>
internal sealed class StyledCellPalette : IEquatable<StyledCellPalette>
{
    /// <summary>Entries in a cell palette.</summary>
    public const int Count = 16;

    /// <summary>The JSON names of the 16 indices (<c>cellPalette</c> keys), in index order.</summary>
    internal static readonly string[] Names =
    [
        "black", "blue", "green", "cyan", "red", "magenta", "brown", "lightGray",
        "darkGray", "lightBlue", "lightGreen", "lightCyan", "lightRed", "lightMagenta", "yellow", "white",
    ];

    private readonly uint[] _argb;
    // The cell table under a physical palette that could not run as the final-frame pass (render thread; immutable pair).
    private Tuple<GpuPhysicalPalette, StyledCellPalette>? _fallback;

    private StyledCellPalette(uint[] argb) => _argb = argb;

    /// <summary>The 16 colours as <c>0xFFRRGGBB</c> (the cell pass's table format).</summary>
    public ReadOnlySpan<uint> ArgbSpan => _argb;

    /// <summary>The colour of index <paramref name="index"/> as <c>0xFFRRGGBB</c>.</summary>
    public uint this[int index] => _argb[index];

    /// <summary>The classic VGA colours (the Classic cell renderer's table, <see cref="GpuPhysicalPalette.Default"/>).</summary>
    public static StyledCellPalette Vga { get; } = new(GpuPhysicalPalette.Default.ArgbSpan.ToArray());

    /// <summary>A palette from 16 <c>0xRRGGBB</c> values in index order.</summary>
    public static StyledCellPalette FromRgb(params uint[] rgb)
    {
        if (rgb.Length != Count) throw new ArgumentException("A cell palette has 16 entries.", nameof(rgb));
        var argb = new uint[Count];
        for (int i = 0; i < Count; i++) argb[i] = 0xFF000000u | (rgb[i] & 0xFFFFFFu);
        return new StyledCellPalette(argb);
    }

    /// <summary>This palette with the given <c>0xRRGGBB</c> overrides (index → colour); unlisted indices are kept.</summary>
    public StyledCellPalette With(IReadOnlyDictionary<int, uint> rgbOverrides)
    {
        if (rgbOverrides.Count == 0) return this;
        uint[] argb = (uint[])_argb.Clone();
        foreach ((int index, uint rgb) in rgbOverrides) argb[index] = 0xFF000000u | (rgb & 0xFFFFFFu);
        return new StyledCellPalette(argb);
    }

    /// <summary>Whether both palettes hold the same 16 colours.</summary>
    public bool SameColors(StyledCellPalette other) => _argb.AsSpan().SequenceEqual(other._argb);

    /// <summary>
    /// The table the cell pass uses with <paramref name="physical"/>: this palette when the physical palette is the
    /// identity or runs as the final-frame pass (<paramref name="finalFrame"/>), otherwise (the 1.2 cell-table fallback)
    /// this palette transformed by it, computed once per (palette, physical palette) pair, not per cell or frame.
    /// </summary>
    public StyledCellPalette ForCellPass(GpuPhysicalPalette physical, bool finalFrame)
    {
        if (finalFrame || physical.IsIdentity) return this;
        Tuple<GpuPhysicalPalette, StyledCellPalette>? cached = Volatile.Read(ref _fallback);
        if (cached != null && ReferenceEquals(cached.Item1, physical)) return cached.Item2;
        var argb = new uint[Count];
        for (int i = 0; i < Count; i++) argb[i] = physical.TransformArgb(_argb[i]);
        var table = new StyledCellPalette(argb);
        Volatile.Write(ref _fallback, Tuple.Create(physical, table));
        return table;
    }

    /// <summary>
    /// Value equality (the 16 colours), so a theme resolved again from the same data is equal to the live one
    /// (an unchanged reload keeps the live instance) whether its palette is shared with the base or parsed anew. The
    /// cell-pass fallback cache is not part of the value.
    /// </summary>
    public bool Equals(StyledCellPalette? other) => other != null && (ReferenceEquals(this, other) || SameColors(other));

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as StyledCellPalette);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var h = new HashCode();
        foreach (uint c in _argb) h.Add(c);
        return h.ToHashCode();
    }

    /// <inheritdoc />
    public override string ToString() => string.Join(" ", _argb.Select(c => "#" + (c & 0xFFFFFF).ToString("X6")));
}
