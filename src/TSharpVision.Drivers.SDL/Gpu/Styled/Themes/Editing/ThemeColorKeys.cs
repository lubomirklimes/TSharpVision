using TSharpVision.Drivers.SDL.Gpu.Styled;

#pragma warning disable TSVTHEME001 // The experimental document's own internal helpers.

namespace TSharpVision.Drivers.SDL.Themes;

/// <summary>One editable colour of a theme file: a <c>colors</c> token or a <c>cellPalette</c> entry.</summary>
internal sealed record ThemeColorKey(string Key, string Section, string Name, int Index)
{
    public bool IsCell => Section == ThemeColorKeys.CellPalette;

    /// <summary>The colour as schema v1 writes it: opaque <c>#RRGGBB</c>, else (tokens only) <c>#RRGGBBAA</c>.</summary>
    public string Format(uint rgba) => IsCell || (rgba & 0xFF) == 0xFF ? $"#{rgba >> 8:X6}" : $"#{rgba:X8}";

    public bool TryParse(string? text, out uint rgba)
    {
        rgba = 0;
        if (text == null || (IsCell && text.Length != 7)) return false;
        return StyledThemeLoader.TryParseColor(text, out rgba);
    }

    /// <summary>This key's colour in a resolved theme, as <c>0xRRGGBBAA</c>.</summary>
    public uint Get(StyledTheme theme) =>
        IsCell ? theme.CellPalette[Index] << 8 | 0xFF : StyledThemeTokens.Colors[Index].Get(theme);
}

/// <summary>The runtime's own tables as one list of keys: every token, then the 16 cell colours, in table order.</summary>
internal static class ThemeColorKeys
{
    internal const string Colors = "colors";
    internal const string CellPalette = "cellPalette";

    internal static readonly ThemeColorKey[] All =
    [
        .. StyledThemeTokens.Colors.Select((t, i) => new ThemeColorKey($"{Colors}.{t.Name}", Colors, t.Name, i)),
        .. StyledCellPalette.Names.Select((n, i) => new ThemeColorKey($"{CellPalette}.{n}", CellPalette, n, i)),
    ];

    private static readonly Dictionary<string, ThemeColorKey> s_byKey = All.ToDictionary(k => k.Key, StringComparer.Ordinal);

    internal static ThemeColorKey Require(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return s_byKey.TryGetValue(key, out ThemeColorKey? found)
            ? found
            : throw new ArgumentException($"'{key}' is not a colour key; see {nameof(StyledThemeDocument.ColorKeys)}.", nameof(key));
    }
}
