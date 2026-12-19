using TSharpVision.Drivers.SDL.Themes;

namespace TSharpVision.ThemeDesigner.Editing;

internal enum PropertyKind
{
    Id,
    Name,
    Description,
    Parent,
    Colour,

    /// <summary>A metric, decoration, typography or logo key; the document knows its type.</summary>
    Typed,
}

/// <summary>One row of the property list.</summary>
internal sealed record ThemeProperty(PropertyKind Kind, string Key, string Label, string Group)
{
    public bool IsColour => Kind == PropertyKind.Colour;

    public bool IsTyped => Kind == PropertyKind.Typed;

    /// <summary>An option of the logo, which needs this theme's own logo.</summary>
    public bool IsLogoOption => Key.StartsWith(ThemeProperties.LogoPrefix, StringComparison.Ordinal) && Key != ThemeProperties.LogoPathKey;

    /// <summary>The wording of a typed key, or null.</summary>
    public PropertyHelp? Help => IsTyped ? PropertyHelp.Find(Key) : null;

    public bool IsIn(string group) =>
        Group == group || (group == PropertyHelp.DecorationGroup && Key.StartsWith("decoration.", StringComparison.Ordinal));

    public bool IsCell => Key.StartsWith("cellPalette.", StringComparison.Ordinal);

    public string Hint => Kind switch
    {
        PropertyKind.Id => "a-z, 0-9 and '-', up to 48",
        PropertyKind.Name => "Up to 64 characters",
        PropertyKind.Description => "Up to 512, may be empty",
        PropertyKind.Parent => "Use Parent to change it",
        PropertyKind.Typed => "",
        _ => IsCell ? "#RRGGBB" : "#RRGGBB or #RRGGBBAA",
    };

    public bool Matches(string filter) =>
        Key.Contains(filter, StringComparison.OrdinalIgnoreCase) || Label.Contains(filter, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The names and groups of the driver's keys. The keys come from <see cref="StyledThemeDocument.ColorKeys"/> and
/// <see cref="StyledThemeDocument.PropertyKeys"/>; a key the tables do not know is still listed, under
/// <see cref="Other"/>.
/// </summary>
internal static class ThemeProperties
{
    public const string All = "All";
    public const string Metadata = "Theme";
    public const string Overridden = "Own values";
    public const string Edited = "Unsaved edits";
    public const string Other = "Other";
    public const string CellPalette = "Cell palette";

    public const string UiFontKey = "typography.uiFont";
    public const string SemiboldKey = "typography.uiFontSemibold";
    public const string CellFontKey = "typography.cellFont";
    public const string LogoPrefix = "assets.logo.";
    public const string LogoPathKey = LogoPrefix + "path";

    /// <summary>TV20-R2b (OD-R2-1): a token of the format that the 2.0 renderer does not draw with.</summary>
    public const string CloseButtonKey = "colors.closeButton";

    public const string CloseButtonReserved = "A reserved compatibility token with no rendering effect in version 2.0: the "
        + "close button is drawn with the button and icon colors, and Close button, hover (colors.closeButtonHover) "
        + "under the pointer.";

    private static readonly (string Group, (string Token, string Label)[] Tokens)[] s_groups =
    [
        ("Surfaces",
        [
            ("desktop", "Desktop"), ("desktopPattern", "Desktop pattern"), ("panel", "Panel"), ("panelBorder", "Panel border"),
            ("windowShadow", "Window shadow"), ("separator", "Separator"),
        ]),
        ("Title bars",
        [
            ("titleActive", "Active title bar"), ("titleInactive", "Inactive title bar"), ("titleSeparator", "Title separator"),
            ("titleText", "Active title text"), ("titleTextInactive", "Inactive title text"),
        ]),
        ("Text",
        [
            ("text", "Text"), ("textSecondary", "Secondary text"), ("textDisabled", "Disabled text"), ("link", "Help link"),
            ("hotkey", "Hotkey"), ("hotkeyOnAccent", "Hotkey on accent"),
        ]),
        ("Accent, focus",
        [
            ("accent", "Accent"), ("accentHover", "Accent, hover"), ("accentPressed", "Accent, pressed"),
            ("onAccent", "Text on accent"), ("focusRing", "Focus ring"),
        ]),
        ("Inputs",
        [
            ("field", "Field"), ("fieldBorder", "Field border"), ("fieldBorderHover", "Field border, hover"),
            ("fieldText", "Field text"), ("selection", "Selection"), ("selectionText", "Selected text"), ("caret", "Caret"),
        ]),
        ("Buttons",
        [
            ("button", "Button"), ("buttonBorder", "Button border"), ("buttonBorderHover", "Button border, hover"),
            ("buttonHover", "Button, hover"), ("buttonPressed", "Button, pressed"), ("buttonText", "Button text"),
            ("buttonShadow", "Button shadow"), ("bevelLight", "Bevel, lit edge"), ("bevelDark", "Bevel, shaded edge"),
        ]),
        ("Check boxes", [("checkBox", "Check box"), ("checkBorder", "Check box border"), ("checkHover", "Check box, hover")]),
        ("Lists",
        [
            ("list", "List"), ("listBorder", "List border"), ("listText", "List text"), ("listSelected", "Selected row"),
            ("listSelectedText", "Selected row text"), ("listHover", "Row, hover"),
        ]),
        ("Scroll bars", [("track", "Scroll track"), ("thumb", "Scroll thumb"), ("thumbHover", "Scroll thumb, hover"), ("arrow", "Scroll arrow")]),
        ("Menus, bars",
        [
            ("menuBar", "Menu bar"), ("menu", "Menu"), ("menuBorder", "Menu border"), ("statusBar", "Status bar"),
            ("barText", "Bar text"), ("barHotkey", "Bar hotkey"), ("barHover", "Bar item, hover"),
            ("barOpen", "Bar item, open"), ("barBorder", "Bar border"),
        ]),
        ("Window controls",
        [
            ("closeButton", "Close button"), ("closeButtonHover", "Close button, hover"), ("icon", "Window icon"),
            ("iconOnHover", "Window icon, hover"), ("trafficClose", "Close light"), ("trafficMinimize", "Minimize light"),
            ("trafficZoom", "Zoom light"), ("trafficBorder", "Light border"), ("trafficIcon", "Light mark"),
            ("trafficInactive", "Inactive light"),
        ]),
    ];

    private static readonly string[] s_cellLabels =
    [
        "Black", "Blue", "Green", "Cyan", "Red", "Magenta", "Brown", "Light gray",
        "Dark gray", "Light blue", "Light green", "Light cyan", "Light red", "Light magenta", "Yellow", "White",
    ];

    public static IReadOnlyList<ThemeProperty> Rows { get; } = BuildRows();

    private static readonly Dictionary<string, int> s_cellIndex = Rows.Where(r => r.IsCell)
        .Select((row, index) => (row.Key, index))
        .ToDictionary(cell => cell.Key, cell => cell.index, StringComparer.Ordinal);

    /// <summary>The index of a cell colour's key, or -1.</summary>
    public static int CellIndex(string key) => s_cellIndex.GetValueOrDefault(key, -1);

    /// <summary>The navigation groups, in order.</summary>
    public static IReadOnlyList<string> Groups { get; } =
    [
        All, Metadata,
        .. Rows.Where(r => r.IsColour).Select(r => r.Group).Distinct(),
        PropertyHelp.MetricsGroup,
        PropertyHelp.DecorationGroup, PropertyHelp.FramesGroup, PropertyHelp.ControlsGroup, PropertyHelp.MenusGroup,
        PropertyHelp.TypographyGroup,
        PropertyHelp.AssetsGroup,
        Overridden, Edited,
    ];

    private static List<ThemeProperty> BuildRows()
    {
        var rows = new List<ThemeProperty>
        {
            new(PropertyKind.Id, "id", "Id", Metadata),
            new(PropertyKind.Name, "name", "Name", Metadata),
            new(PropertyKind.Description, "description", "Description", Metadata),
            new(PropertyKind.Parent, "baseTheme", "Parent theme", Metadata),
        };
        var left = new HashSet<string>(StyledThemeDocument.ColorKeys, StringComparer.Ordinal);
        foreach ((string group, (string Token, string Label)[] tokens) in s_groups)
            foreach ((string token, string label) in tokens)
                if (left.Remove("colors." + token)) rows.Add(new(PropertyKind.Colour, "colors." + token, label, group));

        int cell = 0;
        foreach (string key in StyledThemeDocument.ColorKeys.Where(k => k.StartsWith("cellPalette.", StringComparison.Ordinal)))
        {
            left.Remove(key);
            string label = cell < s_cellLabels.Length ? $"{cell,2} {s_cellLabels[cell]}" : key;
            rows.Add(new(PropertyKind.Colour, key, label, CellPalette));
            cell++;
        }
        foreach (string key in StyledThemeDocument.ColorKeys.Where(left.Contains))
            rows.Add(new(PropertyKind.Colour, key, key["colors.".Length..], Other));

        foreach (string key in StyledThemeDocument.PropertyKeys)
        {
            PropertyHelp? help = PropertyHelp.Find(key);
            rows.Add(new(PropertyKind.Typed, key, help?.Label ?? key, help?.Group ?? Other));
        }
        return rows;
    }
}
