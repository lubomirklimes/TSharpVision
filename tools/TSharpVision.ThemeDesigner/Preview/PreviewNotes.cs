using TSharpVision.Drivers.SDL.Themes;

namespace TSharpVision.ThemeDesigner.Preview;

/// <summary>
/// What the live sample cannot show of the selected property by itself, said instead of faked: a state that needs the
/// pointer, a press or the caret, or a setting that the theme's other settings switch off.
/// </summary>
internal static class PreviewNotes
{
    /// <param name="document">The edited theme.</param>
    /// <param name="key">The selected key.</param>
    /// <param name="sampleHasMenu">The sample is large enough for its open menu.</param>
    /// <param name="sampleHasDetails">The sample is large enough for its inactive window.</param>
    /// <returns>The note, or an empty text when the sample shows the property.</returns>
    public static string For(StyledThemeDocument document, string key, bool sampleHasMenu, bool sampleHasDetails)
    {
        string Choice(string name) => document.GetProperty("decoration." + name).Value?.ToString() ?? "";
        bool square = Choice("corners") == "square", traffic = Choice("windowButtons") == "traffic";
        bool coloured = Choice("hotkeyEmphasis") != "underline";

        if (!sampleHasMenu && key is "colors.menu" or "colors.menuBorder" or "colors.barOpen" or "metrics.menuRadius"
            or "decoration.barHighlight" or "decoration.menuAttachment")
            return "Alt+M in the sample opens its menu.";
        if (!sampleHasDetails && key is "colors.link" or "colors.titleInactive" or "colors.titleTextInactive"
            || !sampleHasDetails && key.StartsWith("cellPalette.", StringComparison.Ordinal))
            return "Enlarge the window to see this one.";
        return key switch
        {
            "id" or "name" or "description" => "Not a visual property.",

            "colors.accentHover" or "colors.fieldBorderHover" or "colors.buttonHover" or "colors.buttonBorderHover"
                or "colors.checkHover" or "colors.listHover" or "colors.thumbHover" or "colors.barHover"
                or "colors.closeButtonHover" or "colors.iconOnHover" => "Point into the sample to see hover.",
            "colors.accentPressed" or "colors.buttonPressed" => "Hold a sample button to see this.",
            "colors.caret" => "Click a sample field to see the caret.",

            "colors.trafficClose" or "colors.trafficMinimize" or "colors.trafficZoom" or "colors.trafficBorder"
                or "colors.trafficIcon" or "colors.trafficInactive" when !traffic => "Needs windowButtons: traffic.",
            "colors.trafficIcon" => "Point at a light to see its mark.",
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

            "assets.logo.path" or "assets.logo.placement" or "assets.logo.opacity"
                or "assets.logo.maxWidthCells" or "assets.logo.maxHeightCells"
                when document.GetProperty("assets.logo.path").Value == null => "This theme has no logo.",
            "assets.logo.maxWidthCells" or "assets.logo.maxHeightCells" => "Limited here by the sample's desktop.",
            _ => "",
        };
    }
}
