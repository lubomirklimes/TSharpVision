using TSharpVision.Drivers.SDL.Themes;

namespace TSharpVision.ThemeDesigner.Preview;

/// <summary>
/// What the live sample cannot show of the selected property, said instead of faked: a state that needs the pointer, a
/// press or the caret, which a picture does not have (Apply saved shows them on the designer itself), or a setting that
/// the theme's other settings switch off.
/// </summary>
internal static class PreviewNotes
{
    /// <param name="document">The edited theme.</param>
    /// <param name="key">The selected key.</param>
    /// <param name="sampleHasMenu">The sample is large enough for its open menu.</param>
    /// <param name="sampleHasDetails">The sample is large enough for its inactive window.</param>
    /// <param name="rendered">What the renderer says it shows, or null when it says nothing.</param>
    /// <param name="stale">The sample is the last valid state, not the document's.</param>
    /// <returns>The note, or an empty text when the sample shows the property.</returns>
    public static string For(StyledThemeDocument document, string key, bool sampleHasMenu, bool sampleHasDetails,
        StyledThemePreviewDiagnostics? rendered = null, bool stale = false)
    {
        string Choice(string name) => document.GetProperty("decoration." + name).Value?.ToString() ?? "";
        bool square = Choice("corners") == "square", traffic = Choice("windowButtons") == "traffic";
        bool coloured = Choice("hotkeyEmphasis") != "underline";

        if (!sampleHasMenu && key is "colors.menu" or "colors.menuBorder" or "colors.barOpen" or "metrics.menuRadius"
            or "decoration.barHighlight" or "decoration.menuAttachment")
            return "Enlarge the window to see the menu.";
        if (!sampleHasDetails && key is "colors.link" or "colors.titleInactive" or "colors.titleTextInactive"
            || !sampleHasDetails && key.StartsWith("cellPalette.", StringComparison.Ordinal))
            return "Enlarge the window to see this one.";
        return key switch
        {
            "id" or "name" or "description" or "appearance" => "Not a visual property.",
            "colors.closeButton" => "Reserved: not drawn in version 2.0.",

            "colors.accentHover" or "colors.fieldBorderHover" or "colors.buttonHover" or "colors.buttonBorderHover"
                or "colors.checkHover" or "colors.listHover" or "colors.thumbHover" or "colors.barHover"
                or "colors.closeButtonHover" or "colors.iconOnHover" => "Hover: see it with Shift+F9.",
            "colors.accentPressed" or "colors.buttonPressed" => "Pressed: see it with Shift+F9.",
            "colors.caret" => "Caret: see it with Shift+F9.",

            "colors.trafficClose" or "colors.trafficMinimize" or "colors.trafficZoom" or "colors.trafficBorder"
                or "colors.trafficIcon" or "colors.trafficInactive" when !traffic => "Needs windowButtons: traffic.",
            "colors.trafficIcon" => "Marks on hover: see with Shift+F9.",
            "colors.icon" or "decoration.closeIcon" or "decoration.zoomIcon" when traffic => "Not used by traffic buttons.",
            "colors.hotkey" or "colors.hotkeyOnAccent" or "colors.barHotkey" when !coloured =>
                "Not used by underlined hotkeys.",
            "colors.bevelLight" or "colors.bevelDark"
                when Choice("buttons") != "bevel" && Choice("fields") != "sunken" && Choice("windowButtons") != "bevel" =>
                "Needs bevel buttons or sunken fields.",
            "colors.buttonShadow" when Choice("buttons") != "flat" => "Needs flat buttons.",
            "colors.desktopPattern" when Choice("desktopPattern") == "none" => "Needs desktopPattern: checker.",

            "metrics.controlRadius" or "metrics.windowRadius" or "metrics.menuRadius" when square =>
                "Not used by square corners.",
            "metrics.focusRingWidth" or "metrics.focusRingGap" when Choice("focus") == "dotted" => "Not used by dotted focus.",
            "metrics.shadowOffset" or "colors.windowShadow" when Choice("shadows") == "none" => "Needs a shadow style.",
            "metrics.windowCloseInset" when Choice("windowButtonPlacement") is not ("frame" or "left") =>
                "Needs placement: frame or left.",
            "metrics.windowZoomInset" when Choice("windowButtonPlacement") != "frame" => "Needs placement: frame.",
            "typography.titleSizeScale" when document.GetProperty("typography.titleWeight").Value?.ToString() == "activeSemibold" =>
                "Not used by activeSemibold titles.",
            "typography.titleCentering" or "typography.titleOffset"
                when document.GetProperty("typography.sizeScale").Value?.ToString() == "1" =>
                "Shows only at a text size below 1.",

            // TV20-R2c: the preview renders typography in its own cells; what it actually used is in Ctrl+T.
            "typography.cellGrid" => CellGrid(document.GetProperty("typography.cellGrid").Value?.ToString() == "font",
                rendered?.GridState, rendered?.IsCurrent == true, stale),
            "typography.graphicGlyphs" when document.GetProperty("typography.cellFont").Value == null =>
                "Needs a cellFont: built-in is drawn.",
            "typography.graphicGlyphs" => "See the frames; Ctrl+T counts gaps.",
            "typography.pixelScaling" or "typography.pixelGridWidth" or "typography.pixelGridHeight" =>
                "Ctrl+T shows the pixel fit used.",
            "typography.boldSynthesis" => "See the semibold titles and buttons.",

            "assets.logo.path" or "assets.logo.placement" or "assets.logo.opacity"
                or "assets.logo.maxWidthCells" or "assets.logo.maxHeightCells"
                when document.GetProperty("assets.logo.path").Value == null => "This theme has no logo.",
            "assets.logo.maxWidthCells" or "assets.logo.maxHeightCells" => "Limited here by the sample's desktop.",
            _ => "",
        };
    }

    /// <summary>
    /// TV20-R2d-B (A3): the setting and what became of it. The decision is the renderer's own
    /// (<see cref="StyledThemePreviewDiagnostics.GridState"/>); nothing is worked out again here.
    /// </summary>
    /// <param name="wanted">The document asks for the font's own grid.</param>
    /// <param name="state">The renderer's decision, or null without a report.</param>
    /// <param name="current">The report describes the newest edit.</param>
    /// <param name="stale">The sample is the last valid state.</param>
    internal static string CellGrid(bool wanted, string? state, bool current, bool stale)
    {
        if (state == null) return wanted ? "Font grid set; not rendered yet." : "Base grid set; not rendered yet.";
        if (stale) // what the sample still shows, whatever the document says now
            return state == "applied" ? "Last valid state: font grid; Ctrl+T." : "Last valid state: base cell; Ctrl+T.";
        if (!current) return wanted ? "Font grid set; not drawn yet; Ctrl+T." : "Base grid set; not drawn yet; Ctrl+T.";
        return state switch
        {
            "applied" => "The font's cell, own grid; Ctrl+T.",
            "pending" => "Font grid being checked; Ctrl+T.",
            "refused" => "Font grid refused, base cell; Ctrl+T.",
            "unavailable" => "Font grid unavailable; Ctrl+T.",
            _ => "The base font's cell; Ctrl+T shows it.",
        };
    }
}
