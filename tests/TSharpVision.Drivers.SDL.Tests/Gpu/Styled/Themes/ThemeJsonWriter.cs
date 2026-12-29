using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using TSharpVision.Drivers.SDL.Gpu.Styled;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-7, test-only: writes a resolved <see cref="StyledTheme"/> as a complete, self-contained schema-v1
/// <c>theme.json</c> (every colour token, all 16 cell colours, every decoration, every non-null metric, the typography).
/// Used once to export the four former built-ins (TV20e-7), and by the round-trip test that
/// proves each shipped file writes back to an equal theme. Font paths cannot be recovered from a resolved record, so the
/// caller passes the <c>uiFont</c> value (a string, a list, or null to leave the base's font).
/// </summary>
internal static class ThemeJsonWriter
{
    // JSON names of each decoration enum, by underlying value (the loader's tables, in declaration order).
    private static readonly Dictionary<Type, string[]> s_enumNames = new()
    {
        [typeof(StyledCornerStyle)] = ["rounded", "square"],
        [typeof(StyledButtonStyle)] = ["flat", "bevel", "outline"],
        [typeof(StyledShadowStyle)] = ["soft", "hard", "none"],
        [typeof(StyledWindowButtonStyle)] = ["round", "square", "bevel", "traffic"],
        [typeof(StyledCheckMarkStyle)] = ["check", "cross", "fill"],
        [typeof(StyledTitleAlignment)] = ["center", "left"],
        [typeof(StyledTitleBarStyle)] = ["panel", "fullRow"],
        [typeof(StyledTitleFill)] = ["solid", "lines"],
        [typeof(StyledWindowFrameStyle)] = ["hairline", "sizing"],
        [typeof(StyledCloseIcon)] = ["cross", "bar"],
        [typeof(StyledZoomIcon)] = ["square", "triangle", "nested"],
        [typeof(StyledDefaultButtonStyle)] = ["accent", "border"],
        [typeof(StyledFieldStyle)] = ["flat", "sunken"],
        [typeof(StyledCheckBoxStyle)] = ["accent", "plain"],
        [typeof(StyledScrollBarStyle)] = ["rounded", "boxed"],
        [typeof(StyledArrowStyle)] = ["chevron", "triangle"],
        [typeof(StyledFocusStyle)] = ["ring", "dotted"],
        [typeof(StyledBarHighlightStyle)] = ["pill", "inverse"],
        [typeof(StyledDesktopPattern)] = ["none", "checker"],
        [typeof(StyledWindowButtonPlacement)] = ["center", "edge", "frame", "left"],
        [typeof(StyledListFrameStyle)] = ["outset", "inset"],
        [typeof(StyledHotkeyEmphasis)] = ["color", "underline", "colorAndUnderline"],
        [typeof(StyledMenuAttachment)] = ["floating", "attached", "overlappingBorder"],
        [typeof(StyledTextRendering)] = ["smooth", "crisp"],
        [typeof(StyledTitleWeight)] = ["regular", "semibold", "activeSemibold"],
        [typeof(StyledTitleCentering)] = ["line", "ink"],
        [typeof(StyledGraphicGlyphs)] = ["builtIn", "fontPreferred", "fontOnly"],
        [typeof(StyledPixelScaling)] = ["fit", "uniform", "independent"],
        [typeof(StyledBoldSynthesis)] = ["auto", "none"],
        [typeof(StyledCellGrid)] = ["base", "font"],
    };

    public static string Name<T>(T value) where T : struct, Enum => s_enumNames[typeof(T)][Convert.ToInt32(value)];

    public static string Color(uint rgba) => (rgba & 0xFF) == 0xFF ? $"#{rgba >> 8:X6}" : $"#{rgba:X8}";

    /// <param name="uiFont">null: no <c>uiFont</c> key; "cell"; a string; or a string array (fallback list).</param>
    public static string Write(StyledTheme t, string baseTheme, object? uiFont)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteString("$schema", "../theme.schema.json");
            w.WriteNumber("schemaVersion", 1);
            w.WriteString("id", t.Id);
            w.WriteString("name", t.Name);
            if (t.Description.Length > 0) w.WriteString("description", t.Description);
            w.WriteString("baseTheme", baseTheme);
            w.WriteString("appearance", t.IsDark ? "dark" : "light");

            w.WriteStartObject("colors");
            foreach (StyledThemeTokens.ColorToken token in StyledThemeTokens.Colors) w.WriteString(token.Name, Color(token.Get(t)));
            w.WriteEndObject();

            w.WriteStartObject("cellPalette");
            for (int i = 0; i < StyledCellPalette.Count; i++)
                w.WriteString(StyledCellPalette.Names[i], $"#{t.CellPalette[i] & 0xFFFFFF:X6}");
            w.WriteEndObject();

            StyledMetrics m = t.Metrics;
            w.WriteStartObject("metrics");
            Num(w, "controlRadius", m.ControlRadius);
            Num(w, "windowRadius", m.WindowRadius);
            Num(w, "menuRadius", m.MenuRadius);
            Num(w, "borderWidth", m.BorderWidth);
            Num(w, "focusRingWidth", m.FocusRingWidth);
            Num(w, "focusRingGap", m.FocusRingGap);
            Num(w, "shadowOffset", m.ShadowOffset);
            Num(w, "verticalScrollBarThickness", m.VerticalScrollBarThickness);
            Num(w, "horizontalScrollBarThickness", m.HorizontalScrollBarThickness);
            Num(w, "windowCloseInset", m.WindowCloseInset);
            Num(w, "windowZoomInset", m.WindowZoomInset);
            w.WriteEndObject();

            StyledDecoration d = t.Decoration;
            w.WriteStartObject("decoration");
            w.WriteString("corners", Name(d.Corners));
            w.WriteString("buttons", Name(d.Buttons));
            w.WriteString("shadows", Name(d.Shadows));
            w.WriteString("windowButtons", Name(d.WindowButtons));
            w.WriteString("checkMark", Name(d.CheckMark));
            w.WriteString("titleAlignment", Name(d.TitleAlignment));
            w.WriteString("titleBar", Name(d.TitleBar));
            w.WriteString("titleFill", Name(d.TitleFill));
            w.WriteString("windowFrame", Name(d.WindowFrame));
            w.WriteString("closeIcon", Name(d.CloseIcon));
            w.WriteString("zoomIcon", Name(d.ZoomIcon));
            w.WriteString("defaultButton", Name(d.DefaultButton));
            w.WriteString("fields", Name(d.Fields));
            w.WriteString("checkBoxes", Name(d.CheckBoxes));
            w.WriteString("scrollBars", Name(d.ScrollBars));
            w.WriteString("arrows", Name(d.Arrows));
            w.WriteString("focus", Name(d.Focus));
            w.WriteString("barHighlight", Name(d.BarHighlight));
            w.WriteString("desktopPattern", Name(d.DesktopPattern));
            w.WriteString("windowButtonPlacement", Name(d.WindowButtonPlacement));
            w.WriteString("listFrame", Name(d.ListFrame));
            w.WriteString("hotkeyEmphasis", Name(d.HotkeyEmphasis));
            w.WriteString("menuAttachment", Name(d.MenuAttachment));
            w.WriteEndObject();

            StyledTypography y = t.Typography;
            w.WriteStartObject("typography");
            switch (uiFont)
            {
                case null: break;
                case string s: w.WriteString("uiFont", s); break;
                case string[] list:
                    w.WriteStartArray("uiFont");
                    foreach (string s in list) w.WriteStringValue(s);
                    w.WriteEndArray();
                    break;
                default: throw new ArgumentException("uiFont must be null, a string or a string array", nameof(uiFont));
            }
            if (t.CellFace is { } face) w.WriteString("cellFont", Path.GetFileName(face.Path)); // TV20e-8d-3
            Num(w, "sizeScale", y.SizeScale);
            w.WriteString("rendering", Name(y.Rendering));
            Num(w, "titleSizeScale", y.TitleSizeScale);
            if (y.TitleWeight is { } tw) w.WriteString("titleWeight", Name(tw));
            w.WriteString("titleCentering", Name(y.TitleCentering));
            Num(w, "titleOffset", y.TitleOffset);
            if (y.GraphicGlyphs != StyledGraphicGlyphs.BuiltIn) w.WriteString("graphicGlyphs", Name(y.GraphicGlyphs)); // TV20-R1e.1
            // TV20-R1e.2
            if (y.PixelScaling != StyledPixelScaling.Fit) w.WriteString("pixelScaling", Name(y.PixelScaling));
            if (y.PixelGridWidth is int gw) w.WriteNumber("pixelGridWidth", gw);
            if (y.PixelGridHeight is int gh) w.WriteNumber("pixelGridHeight", gh);
            if (y.BoldSynthesis != StyledBoldSynthesis.Auto) w.WriteString("boldSynthesis", Name(y.BoldSynthesis));
            if (y.CellGrid != StyledCellGrid.Base) w.WriteString("cellGrid", Name(y.CellGrid));
            w.WriteEndObject();

            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray()).Replace("\r\n", "\n") + "\n";
    }

    // Floats are written in their shortest decimal form (0.8f as 0.8), which the loader parses back to the same float.
    private static void Num(Utf8JsonWriter w, string name, float? value)
    {
        if (value is not { } v) return;
        w.WritePropertyName(name);
        w.WriteRawValue(v.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
    }
}
