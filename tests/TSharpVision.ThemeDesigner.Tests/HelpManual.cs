using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.Editing;
using TSharpVision.ThemeDesigner.HelpSystem;

namespace TSharpVision.ThemeDesigner.Tests;

/// <summary>
/// TV20e-8d-2: writes the generated tail of <c>Help/theme-designer.txt</c>, from the Index topic to the end: the index,
/// a topic per color group and list and one per property. Names, ranges, allowed values and built-in values come from
/// the driver, the wording from <see cref="PropertyHelp"/>. Set <c>TSV_REGENERATE_DESIGNER_HELP=1</c> and run
/// <c>DesignerHelpSourceTests</c> to write it; without it that test fails when the file is out of date.
/// </summary>
internal static partial class HelpManual
{
    public const string GeneratedFrom = ".topic Index=1";

    private const int ProseWidth = 110;
    private const string Gap = " "; // a line with one space is an empty line in the compiled topic

    private static readonly (string Symbol, ushort Context, string Title, string Section, Func<ThemeProperty, bool> Has)[] s_lists =
    [
        ("ListTheme", 150, "Theme properties", "ThemeFiles", r => r.Group == ThemeProperties.Metadata),
        ("ListColors", 151, "All color tokens", "Colors", r => r.IsColour && !r.IsCell),
        ("ListCells", 152, "All cell colors", "CellPalette", r => r.IsCell),
        ("ListMetrics", 153, "All metrics", "Metrics", r => r.IsIn(PropertyHelp.MetricsGroup)),
        ("ListDecoration", 154, "All decoration styles", "Decoration", r => r.IsIn(PropertyHelp.DecorationGroup)),
        ("ListFrames", 155, "All frame styles", "Frames", r => r.IsIn(PropertyHelp.FramesGroup)),
        ("ListControls", 156, "All control styles", "Controls", r => r.IsIn(PropertyHelp.ControlsGroup)),
        ("ListMenus", 157, "All menu, bar and desktop styles", "Menus", r => r.IsIn(PropertyHelp.MenusGroup)),
        ("ListTypography", 158, "All typography settings", "Typography", r => r.IsIn(PropertyHelp.TypographyGroup)),
        ("ListAssets", 159, "All logo settings", "Assets", r => r.IsIn(PropertyHelp.AssetsGroup)),
    ];

    public static string Symbol(string key) => "P_" + key.Replace('.', '_');

    public static string Generate()
    {
        StyledThemeDocument light = StyledThemeDocument.Create("probe", "Probe", "", "modern-light", null);
        StyledThemeDocument dark = StyledThemeDocument.Create("probe", "Probe", "", "modern-dark", null);
        var lines = new List<string>();

        WriteIndex(lines);
        for (int i = 0; i < HelpTopics.ColorGroups.Count; i++)
        {
            string group = HelpTopics.ColorGroups[i];
            Topic(lines, GroupSymbol(group), HelpTopics.ForGroup(group), $"{group} - colors");
            Links(lines, ThemeProperties.Rows.Where(r => r.IsColour && r.Group == group));
            Prose(lines, "See {Colors:Colors}, {Contrast:Contrast} and {all color tokens:ListColors}.", last: true);
        }
        foreach (var list in s_lists)
        {
            Topic(lines, list.Symbol, list.Context, list.Title);
            Links(lines, ThemeProperties.Rows.Where(list.Has));
            Prose(lines, $"See {{about this section:{list.Section}}}.", last: true);
        }
        foreach (ThemeProperty row in ThemeProperties.Rows) Property(lines, row, light, dark);
        return string.Join('\n', lines) + "\n";
    }

    private static void WriteIndex(List<string> lines)
    {
        var entries = new List<(string Text, string Symbol)>(s_concepts);
        foreach (ThemeProperty row in ThemeProperties.Rows)
        {
            entries.Add((row.Key, Symbol(row.Key)));
            entries.Add(($"{Name(row)} ({row.Key})", Symbol(row.Key)));
        }
        entries.AddRange(HelpTopics.ColorGroups.Select(group => ($"{group}, color group", GroupSymbol(group))));
        entries.AddRange(s_lists.Select(list => (list.Title, list.Symbol)));

        lines.Add(GeneratedFrom);
        lines.Add(" Index");
        lines.Add(Gap);
        lines.Add(" Type the first letters of a name or key to jump to it.");
        lines.Add(" Up and Down move, Enter opens, Backspace returns.");
        foreach (var letter in entries.OrderBy(e => e.Text, StringComparer.OrdinalIgnoreCase)
                     .GroupBy(e => char.ToUpperInvariant(e.Text[0])))
        {
            lines.Add(Gap);
            lines.Add($" {letter.Key}");
            foreach ((string text, string symbol) in letter) lines.Add($"   {{{text}:{symbol}}}");
        }
        lines.Add("");
    }

    private static void Property(List<string> lines, ThemeProperty row, StyledThemeDocument light, StyledThemeDocument dark)
    {
        Topic(lines, Symbol(row.Key), HelpTopics.ForProperty(row.Key), $"{Name(row)} - {row.Key}");
        if (row.IsCell) Cell(lines, row, light, dark);
        else if (row.IsColour) Color(lines, row, light, dark);
        else if (row.IsTyped) Typed(lines, row, light, dark);
        else Metadata(lines, row);

        if (s_needs.TryGetValue(row.Key, out string? needs)) Prose(lines, $"Takes effect: {Linked(needs)}.");
        Inherits(lines, row);

        var related = new List<string>();
        foreach (string line in s_related)
        {
            string[] keys = line.Split(' ');
            if (keys.Contains(row.Key)) related.AddRange(keys.Where(key => key != row.Key));
        }
        if (row.IsCell)
        {
            int index = ThemeProperties.CellIndex(row.Key);
            string[] cells = [.. ThemeProperties.Rows.Where(r => r.IsCell).Select(r => r.Key)];
            foreach (CellPair pair in CellPairs.All.Where(p => p.Attribute >> 4 == index || (p.Attribute & 15) == index))
                related.Add(cells[pair.Attribute >> 4 == index ? pair.Attribute & 15 : pair.Attribute >> 4]);
        }
        string also = row.Key == ThemeProperties.CellFontKey ? $"{{Cell fonts:CellFonts}}, {Section(row)}" : Section(row);
        string links = string.Join(", ", related.Distinct().Select(KeyLink).Append(also));
        Prose(lines, $"Related: {links}.", last: true);
    }

    private static void Metadata(List<string> lines, ThemeProperty row)
    {
        Prose(lines, row.Kind switch
        {
            PropertyKind.Id => "The name of the theme's folder, which applications and child themes use to refer to the theme.",
            PropertyKind.Name => "The name that theme lists show to people.",
            PropertyKind.Description => "A sentence about the theme that theme lists can show.",
            _ => "The parent: the theme that gives every value this theme does not set itself.",
        });
        Prose(lines, row.Kind switch
        {
            PropertyKind.Id => "Valid values: 1 to 48 characters a-z, 0-9 and '-'. The id is unique and is none of the "
                + "built-in ids or their aliases. A saved theme's id is fixed. Use {Save As:SaveTheme} for another one.",
            PropertyKind.Name => "Valid values: 1 to 64 characters.",
            PropertyKind.Description => "Valid values: up to 512 printable characters. It may be empty.",
            _ => "Valid values: modern-light, modern-dark or the id of another external theme in the same themes folder, "
                + "with no cycle and at most eight levels. Use {Change parent:ChangeParent} to change it.",
        });
    }

    private static void Color(List<string> lines, ThemeProperty row, StyledThemeDocument light, StyledThemeDocument dark)
    {
        string token = row.Key["colors.".Length..];
        Prose(lines, s_tokens.TryGetValue(token, out string? meaning) ? meaning
            : throw new InvalidOperationException($"No meaning for {row.Key}: add it to HelpManual.Content.cs."));
        Prose(lines, "Valid values: #RRGGBB, or #RRGGBBAA with alpha. Enter opens the {color picker:ColorPicker}.");
        Prose(lines, $"Built-in values: {light.GetColor(row.Key)} in Modern Light, {dark.GetColor(row.Key)} in Modern Dark.");
    }

    private static void Cell(List<string> lines, ThemeProperty row, StyledThemeDocument light, StyledThemeDocument dark)
    {
        int index = ThemeProperties.CellIndex(row.Key);
        Prose(lines, $"Cell color {index}, hexadecimal {index:X}, of the {{cell palette:CellPalette}}. It is used for text "
            + "and for backgrounds and is shared by every cell of that index: editors, tables, hex views and custom views.");
        Prose(lines, "Valid values: opaque #RRGGBB. Enter opens the {color picker:ColorPicker} and F7 the "
            + "{cell palette table:PaletteTable}.");
        Prose(lines, $"Built-in values: {light.GetColor(row.Key)} in Modern Light, {dark.GetColor(row.Key)} in Modern Dark.");
        CellPair[] pairs = [.. CellPairs.All.Where(p => p.Attribute >> 4 == index || (p.Attribute & 15) == index)];
        Prose(lines, "Takes effect: only in cells that keep their indexed colors. Exact RGB cells and the Classic look do not use it.");
        if (pairs.Length == 0)
        {
            Prose(lines, "The contrast check has no pair with this index.");
            return;
        }
        lines.Add(" Checked pairs with this index:");
        foreach (CellPair pair in pairs)
        {
            string drawn = pair.StockText is { } stock ? $"{pair.DrawnBy}; {stock}" : pair.DrawnBy;
            lines.Add($"   {pair.Attribute:X2}  {drawn}");
        }
        lines.Add(Gap);
    }

    private static void Typed(List<string> lines, ThemeProperty row, StyledThemeDocument light, StyledThemeDocument dark)
    {
        PropertyHelp help = row.Help ?? throw new InvalidOperationException($"No PropertyHelp for {row.Key}.");
        StyledThemeProperty property = light.GetProperty(row.Key);
        Prose(lines, Escape(help.Detail));
        switch (property.Kind)
        {
            case StyledThemePropertyKind.Number:
                string whole = property.IsInteger ? "a whole number " : "";
                Prose(lines, string.Create(CultureInfo.InvariantCulture,
                    $"Valid values: {whole}from {property.Minimum} to {property.Maximum} {help.Unit}").TrimEnd()
                    + ". The decimal separator is a point.");
                break;
            case StyledThemePropertyKind.Choice:
                lines.Add(" Valid values:");
                foreach (string value in property.Choices)
                {
                    string meaning = help.Values.FirstOrDefault(v => v.Name == value)?.Meaning
                        ?? throw new InvalidOperationException($"No meaning for {row.Key}={value}.");
                    lines.Add($"   {value}");
                    lines.Add($"     {Escape(meaning)}");
                }
                lines.Add(Gap);
                break;
            case StyledThemePropertyKind.Font:
                string cell = row.Key == ThemeProperties.CellFontKey
                    ? "cell for the built-in cell font" : "cell for the UI font";
                Prose(lines, $"Valid values: {cell}, or 1 to 8 references to .ttf, .otf, .ttc and .tvf files. See "
                    + "{font list:FontList}, {TVF bitmap fonts:TvfFonts} and {importing a font:ImportFont}.");
                break;
            case StyledThemePropertyKind.Asset:
                Prose(lines, "Valid values: a relative path of a .png inside the theme's folder, up to 1 MiB and "
                    + "1024 x 1024 pixels. See {importing a logo:ImportLogo}.");
                break;
        }
        string inLight = Escape(EditSession.Show(row, property.Value)), inDark = Escape(EditSession.Show(row, dark.GetProperty(row.Key).Value));
        Prose(lines, inLight == inDark
            ? $"Built-in value in Modern Light and Modern Dark: {inLight}."
            : $"Built-in values: {inLight} in Modern Light, {inDark} in Modern Dark.");
    }

    private static void Inherits(List<string> lines, ThemeProperty row) => Prose(lines, "Inheritance and reset: " + (row.Kind switch
    {
        PropertyKind.Id or PropertyKind.Name => "each theme has its own. It is not inherited and F4 does not apply.",
        PropertyKind.Description => "it is not inherited and F4 does not apply. Edit the text to change it.",
        PropertyKind.Parent => "this key defines the inheritance, so it is not inherited and F4 does not apply.",
        _ when row.IsLogoOption => "with an own logo, F4 returns the format's default, never the parent's value. Without one the "
            + "parent's whole logo applies.",
        _ when row.Key == ThemeProperties.LogoPathKey => "a logo is inherited as a whole. F4 removes this theme's logo and its "
            + "options, so the parent's whole logo applies.",
        _ when row.Key == ThemeProperties.SemiboldKey => "F4 removes this theme's face. An own UI font resets an inherited "
            + "semibold face to Automatic.",
        _ => "without a value of its own the theme uses its parent's. F4 removes this theme's value.",
    }) + " See {inheritance:Inheritance}.");

    private static string Section(ThemeProperty row) => row switch
    {
        { IsCell: true } => "{classic cell attributes:CellAttributes}, {Contrast:Contrast}",
        { IsColour: true } => $"{{{row.Group}:{GroupSymbol(row.Group)}}}, {{Contrast:Contrast}}",
        { IsTyped: false } => "{Theme files:ThemeFiles}",
        _ when row.Group == ThemeProperties.Metadata => "{Theme files:ThemeFiles}",
        _ when row.IsIn(PropertyHelp.MetricsGroup) => "{Metrics:Metrics}",
        _ when row.IsIn(PropertyHelp.FramesGroup) => "{Frames:Frames}",
        _ when row.IsIn(PropertyHelp.ControlsGroup) => "{Controls:Controls}",
        _ when row.IsIn(PropertyHelp.MenusGroup) => "{Menus, bars and desktop:Menus}",
        _ when row.IsIn(PropertyHelp.DecorationGroup) => "{Decoration:Decoration}",
        _ when row.IsIn(PropertyHelp.TypographyGroup) => "{Typography:Typography}",
        _ => "{Assets and logo:Assets}",
    };

    private static string Name(ThemeProperty row) => row.IsCell ? row.Label[2..].Trim() : row.Label;

    private static string GroupSymbol(string group) => "G_" + Regex.Replace(group, "[^A-Za-z0-9]", "");

    private static string Linked(string text) => Regex.Replace(text, @"\{([^}]+)\}", m => KeyLink(m.Groups[1].Value));

    private static string KeyLink(string key) => ThemeProperties.Rows.Any(row => row.Key == key)
        ? $"{{{key}:{Symbol(key)}}}"
        : throw new InvalidOperationException($"'{key}' is no property.");

    private static string Escape(string text) => text.Replace("{", "{{");

    private static void Topic(List<string> lines, string symbol, ushort context, string title)
    {
        lines.Add($".topic {symbol}={context}");
        lines.Add($" {title}");
        lines.Add(Gap);
    }

    private static void Links(List<string> lines, IEnumerable<ThemeProperty> rows)
    {
        foreach (ThemeProperty row in rows)
        {
            lines.Add($"   {Name(row)}");
            lines.Add($"     {KeyLink(row.Key)}");
        }
        lines.Add(Gap);
    }

    // A wrapped paragraph. A link is never broken, and no line starts like a directive.
    private static void Prose(List<string> lines, string text, bool last = false)
    {
        var line = new StringBuilder();
        foreach (Match word in Regex.Matches(text, @"(?:\{[^{}]*\}|[^\s])+"))
        {
            if (line.Length > 0 && line.Length + 1 + word.Length > ProseWidth && word.Value[0] != '.')
            {
                lines.Add(line.ToString());
                line.Clear();
            }
            if (line.Length > 0) line.Append(' ');
            line.Append(word.Value);
        }
        lines.Add(line.ToString());
        lines.Add(last ? "" : Gap);
    }
}
