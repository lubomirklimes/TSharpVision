using System.Runtime.CompilerServices;

namespace TSharpVision;

/// <summary>
/// The one rule every RGB cell renderer uses to colour a <see cref="TScreenChar"/>. Each channel is resolved
/// independently: an explicit RGB channel is used exactly; otherwise the channel's 16-colour index of
/// <see cref="TScreenChar.Attr"/> (foreground = low nibble, background = high nibble, bit 7 a bright background, no
/// blink) is looked up in the caller's 16-entry table (VGA in Classic, the theme's cell palette in Styled). The table is
/// <c>0xAARRGGBB</c>; results are <c>0xFFRRGGBB</c> for explicit channels.
/// </summary>
internal static class TScreenCellColors
{
    /// <summary>Whether <paramref name="packed"/> (a <see cref="TScreenChar"/> channel) holds an explicit colour.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsExplicit(uint packed) => packed != 0;

    /// <summary>The foreground of <paramref name="cell"/> as <c>0xAARRGGBB</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Foreground(in TScreenChar cell, ReadOnlySpan<uint> palette)
    {
        uint packed = cell.PackedForegroundRgb;
        return packed != 0 ? 0xFF000000u | (packed & 0xFFFFFFu) : palette[(byte)cell.Attr & 0x0F];
    }

    /// <summary>The background of <paramref name="cell"/> as <c>0xAARRGGBB</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Background(in TScreenChar cell, ReadOnlySpan<uint> palette)
    {
        uint packed = cell.PackedBackgroundRgb;
        return packed != 0 ? 0xFF000000u | (packed & 0xFFFFFFu) : palette[((byte)cell.Attr >> 4) & 0x0F];
    }

    /// <summary>Both channels of <paramref name="cell"/> (see <see cref="Foreground"/> and <see cref="Background"/>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static (uint Fg, uint Bg) Resolve(in TScreenChar cell, ReadOnlySpan<uint> palette) =>
        (Foreground(cell, palette), Background(cell, palette));
}
