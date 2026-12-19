using TSharpVision.Text;

namespace TSharpVision;

/// <summary>How a <see cref="TScreenChar"/> takes part in a grapheme cluster.</summary>
public enum TScreenCellKind
{
    /// <summary>A cell holding exactly <see cref="TScreenChar.Character"/>.</summary>
    Single,
    /// <summary>The first cell of a cluster that needs more than one UTF-16 unit or more than one cell.</summary>
    Lead,
    /// <summary>A continuation cell covered by the lead to its left; its <see cref="TScreenChar.Character"/> is '\0'.</summary>
    Trail,
}

/// <summary>
/// One screen cell: a Unicode character plus a <see cref="TColorAttr"/> and optional exact RGB channels.
/// Mirrors upstream's packed <c>ushort</c> (low byte char, high byte attr).
/// </summary>
/// <remarks>
/// <para>A cell can also lead a grapheme cluster (an emoji, a combining sequence, a supplementary character) that
/// occupies <see cref="CellWidth"/> cells: the lead keeps the cluster in a payload and a fallback character in
/// <see cref="Character"/> (the base character, or U+FFFD), and each following cell of the cluster is a
/// <see cref="TScreenCellKind.Trail"/> whose <see cref="Character"/> is '\0'. Code that only reads
/// <see cref="Character"/> therefore still sees one sensible character per cell.</para>
/// <para>Writing <see cref="Character"/> directly turns a lead into an ordinary <see cref="TScreenCellKind.Single"/>
/// cell: a lead is a lead only while <see cref="Character"/> still holds its fallback.</para>
/// <para>Colour (TSharpVision 2.0): <see cref="Attr"/> is the cell's palette colour, two 16-colour indices. Each
/// channel can additionally carry an exact RGB colour (<see cref="ForegroundRgb"/>, <see cref="BackgroundRgb"/>);
/// <c>null</c> means "use the palette colour of <see cref="Attr"/>". A styled theme may remap the 16 palette colours,
/// never an explicit RGB channel. A write that supplies a palette attribute (every <see cref="TDrawBuffer"/> write with a
/// non-zero attribute, <see cref="TDrawBuffer.putAttribute"/>, a shadow) resets both RGB channels; a glyph-only write and
/// a copy of the whole cell keep them. Assigning the <see cref="Attr"/> field directly does not touch them: assign a new
/// cell or call <see cref="ResetRgbColors"/>.</para>
/// <para>The struct is 16 bytes and unmanaged (TSharpVision 2.0 before RGB channels: 8 bytes; 1.2 and earlier: 4).</para>
/// </remarks>
public struct TScreenChar
{
    /// <summary>Foreground and background color attributes attached to the cell.</summary>
    public TColorAttr Attr;
    // Kind (bits 0-1), payload-is-cluster-handle (bit 2), cell width of a lead (bits 3-5).
    private byte _flags;
    /// <summary>UTF-16 character stored in the screen cell.</summary>
    public char Character;
    // Lead: a Unicode scalar value, or a ClusterTable handle when bit 2 of _flags is set.
    private int _payload;
    // Explicit RGB channels: PresentBit | 0xRRGGBB, or 0 = none (the palette colour of Attr).
    private uint _foregroundRgb;
    private uint _backgroundRgb;

    private const byte KindMask = 0x03;
    private const byte KindLead = 0x01;
    private const byte KindTrail = 0x02;
    private const byte HandleFlag = 0x04;
    private const int WidthShift = 3;
    internal const uint RgbPresent = 0x0100_0000;

    /// <summary>The largest <see cref="CellWidth"/> a lead can carry.</summary>
    public const int MaxCellWidth = 7;

    /// <summary>Creates a screen cell containing the supplied character and color attributes.</summary>
    public TScreenChar(char character, TColorAttr attr)
    {
        Character = character;
        Attr = attr;
    }

    /// <summary>
    /// Creates a screen cell whose channels use the supplied exact colours; a <c>null</c> channel uses the palette colour
    /// of <paramref name="attr"/>, which is also what drivers without RGB output draw.
    /// </summary>
    public TScreenChar(char character, TColorAttr attr, TColorRGB? foreground, TColorRGB? background)
    {
        Character = character;
        Attr = attr;
        _foregroundRgb = Pack(foreground);
        _backgroundRgb = Pack(background);
    }

    /// <summary>The exact foreground colour, or <c>null</c> for the palette foreground of <see cref="Attr"/>.</summary>
    public TColorRGB? ForegroundRgb
    {
        readonly get => Unpack(_foregroundRgb);
        set => _foregroundRgb = Pack(value);
    }

    /// <summary>The exact background colour, or <c>null</c> for the palette background of <see cref="Attr"/>.</summary>
    public TColorRGB? BackgroundRgb
    {
        readonly get => Unpack(_backgroundRgb);
        set => _backgroundRgb = Pack(value);
    }

    /// <summary>Whether either channel carries an exact colour.</summary>
    public readonly bool HasRgbColors => (_foregroundRgb | _backgroundRgb) != 0;

    /// <summary>Sets both channels; <c>null</c> returns a channel to the palette colour of <see cref="Attr"/>.</summary>
    public void SetRgbColors(TColorRGB? foreground, TColorRGB? background)
    {
        _foregroundRgb = Pack(foreground);
        _backgroundRgb = Pack(background);
    }

    /// <summary>Returns both channels to the palette colours of <see cref="Attr"/>.</summary>
    public void ResetRgbColors()
    {
        _foregroundRgb = 0;
        _backgroundRgb = 0;
    }

    /// <summary>The packed foreground channel: <see cref="RgbPresent"/> | 0xRRGGBB, or 0 (palette).</summary>
    internal readonly uint PackedForegroundRgb => _foregroundRgb;
    /// <summary>The packed background channel: <see cref="RgbPresent"/> | 0xRRGGBB, or 0 (palette).</summary>
    internal readonly uint PackedBackgroundRgb => _backgroundRgb;

    /// <summary>Copies both RGB channels of <paramref name="source"/> (glyph-only rewrites keep the cell's colours).</summary>
    internal void CopyRgbColorsFrom(in TScreenChar source)
    {
        _foregroundRgb = source._foregroundRgb;
        _backgroundRgb = source._backgroundRgb;
    }

    /// <summary>Sets the packed channels directly (values from <see cref="PackedForegroundRgb"/> / <see cref="PackedBackgroundRgb"/>).</summary>
    internal void SetPackedRgb(uint foreground, uint background)
    {
        _foregroundRgb = foreground;
        _backgroundRgb = background;
    }

    /// <summary>A packed channel for <paramref name="color"/>: <see cref="RgbPresent"/> | 0xRRGGBB, or 0 for null.</summary>
    internal static uint Pack(TColorRGB? color) => color is { } c ? RgbPresent | c.Rgb : 0u;

    private static TColorRGB? Unpack(uint packed) => packed == 0 ? null : new TColorRGB(packed & 0xFFFFFF);

    /// <summary>
    /// <paramref name="cell"/> with <paramref name="character"/> as an ordinary <see cref="TScreenCellKind.Single"/> cell
    /// that keeps the attribute and both RGB channels: the glyph-only rewrite of blanks, repairs and <c>putChar</c>.
    /// </summary>
    internal static TScreenChar WithCharacter(in TScreenChar cell, char character)
    {
        var result = new TScreenChar(character, cell.Attr);
        result.CopyRgbColorsFrom(cell);
        return result;
    }

    /// <summary>
    /// Backwards-compat constructor used by <see cref="ScreenBuffer.Clear"/>.
    /// The console color enums are translated to a TColorAttr by treating the
    /// foreground/background pair as the low/high nibble of the attr byte.
    /// </summary>
    public TScreenChar(char character, System.ConsoleColor foreground, System.ConsoleColor background)
    {
        Character = character;
        Attr = new TColorAttr((byte)((((int)background) & 0x0F) << 4 | (((int)foreground) & 0x0F)));
    }

    /// <summary>The cell's role in a grapheme cluster.</summary>
    public readonly TScreenCellKind Kind
    {
        get
        {
            switch (_flags & KindMask)
            {
                case KindLead:
                    return Character == Fallback() ? TScreenCellKind.Lead : TScreenCellKind.Single;
                case KindTrail:
                    return Character == '\0' ? TScreenCellKind.Trail : TScreenCellKind.Single;
                default:
                    return TScreenCellKind.Single;
            }
        }
    }

    /// <summary>Cells the cell's cluster occupies from here: the lead's width, 0 for a trail, 1 otherwise.</summary>
    public readonly int CellWidth => Kind switch
    {
        TScreenCellKind.Lead => (_flags >> WidthShift) & 7,
        TScreenCellKind.Trail => 0,
        _ => 1,
    };

    /// <summary>
    /// The text the cell draws: the whole cluster for a lead, nothing for a trail, otherwise
    /// <see cref="Character"/>. <paramref name="scratch"/> (at least two chars) backs the result when needed.
    /// </summary>
    public readonly ReadOnlySpan<char> GetText(Span<char> scratch)
    {
        switch (Kind)
        {
            case TScreenCellKind.Trail:
                return ReadOnlySpan<char>.Empty;
            case TScreenCellKind.Lead:
                if ((_flags & HandleFlag) != 0)
                    return ClusterTable.Shared.Get(_payload) ?? "\uFFFD";
                return scratch.Slice(0, new System.Text.Rune(_payload).EncodeToUtf16(scratch));
            default:
                scratch[0] = Character;
                return scratch.Slice(0, 1);
        }
    }

    /// <summary>The text the cell draws, as a string (allocates; see <see cref="GetText(Span{char})"/>).</summary>
    public readonly string GetText()
    {
        Span<char> scratch = stackalloc char[2];
        return GetText(scratch).ToString();
    }

    /// <summary>
    /// Creates the lead cell of a grapheme cluster that occupies <paramref name="cellWidth"/> cells (1 to
    /// <see cref="MaxCellWidth"/>); the caller writes <c>cellWidth - 1</c> <see cref="CreateTrail"/> cells after it.
    /// A single BMP character one cell wide becomes an ordinary <see cref="TScreenCellKind.Single"/> cell.
    /// </summary>
    public static TScreenChar CreateCluster(ReadOnlySpan<char> cluster, int cellWidth, TColorAttr attr) =>
        CreateCluster(cluster, cellWidth, attr, ClusterTable.Shared);

    internal static TScreenChar CreateCluster(ReadOnlySpan<char> cluster, int cellWidth, TColorAttr attr, ClusterTable table)
    {
        cellWidth = Math.Clamp(cellWidth, 1, MaxCellWidth);
        if (cluster.IsEmpty) return new TScreenChar(' ', attr);
        if (cluster.Length == 1 && !char.IsSurrogate(cluster[0]) && cellWidth == 1)
            return new TScreenChar(cluster[0], attr);

        var cell = new TScreenChar('\0', attr) { _flags = (byte)(KindLead | (cellWidth << WidthShift)) };
        if (System.Text.Rune.DecodeFromUtf16(cluster, out System.Text.Rune rune, out int used) == System.Buffers.OperationStatus.Done
            && used == cluster.Length)
        {
            cell._payload = rune.Value;
        }
        else if (table.TryIntern(cluster, out int handle))
        {
            cell._flags |= HandleFlag;
            cell._payload = handle;
            cell.Character = FallbackOf(table.Get(handle)!);
            return cell;
        }
        else
        {
            cell._payload = 0xFFFD;
        }
        cell.Character = FallbackOf(cell._payload);
        return cell;
    }

    /// <summary>Creates a continuation cell of the cluster led by the cell to its left.</summary>
    public static TScreenChar CreateTrail(TColorAttr attr) =>
        new('\0', attr) { _flags = KindTrail };

    private readonly char Fallback()
    {
        if ((_flags & HandleFlag) == 0) return FallbackOf(_payload);
        string? text = ClusterTable.Shared.Get(_payload);
        return text is null ? '\uFFFD' : FallbackOf(text);
    }

    private static char FallbackOf(int scalar) => scalar is > 0 and <= 0xFFFF and (< 0xD800 or > 0xDFFF) ? (char)scalar : '\uFFFD';

    private static char FallbackOf(string cluster) => char.IsSurrogate(cluster[0]) ? '\uFFFD' : cluster[0];
}
