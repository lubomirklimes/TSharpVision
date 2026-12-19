using System.Diagnostics.CodeAnalysis;

namespace TSharpVision;

/// <summary>
/// Exact colors of one help viewer's page, for an application that wants help on a page of its own. They are explicit
/// cell colors: no theme or cell palette remaps them and nothing outside that viewer changes. The frame and scrollbars
/// keep the application's palette or theme.
/// </summary>
/// <remarks>Experimental: it can change until it is declared stable.</remarks>
[Experimental(DiagnosticId)]
public sealed class THelpColors
{
    /// <summary>The diagnostic to suppress to opt in to this API.</summary>
    public const string DiagnosticId = "TSVHELP001";

    /// <summary>Creates the colors of a help page.</summary>
    /// <param name="background">The page.</param>
    /// <param name="text">The topic text.</param>
    /// <param name="link">A link.</param>
    /// <param name="selectedText">The text of the selected link, which Enter follows.</param>
    /// <param name="selectedBackground">The background of the selected link.</param>
    public THelpColors(TColorRGB background, TColorRGB text, TColorRGB link, TColorRGB selectedText, TColorRGB selectedBackground)
    {
        Background = background;
        Text = text;
        Link = link;
        SelectedText = selectedText;
        SelectedBackground = selectedBackground;
    }

    /// <summary>Dark text and blue links on a light yellow page; each pair reads at more than 4.5:1.</summary>
    public static THelpColors LightYellow { get; } = new(
        new TColorRGB(0xFF, 0xF8, 0xD6), new TColorRGB(0x26, 0x24, 0x1E), new TColorRGB(0x0B, 0x4F, 0xA8),
        new TColorRGB(0xFF, 0xFF, 0xFF), new TColorRGB(0x1E, 0x5A, 0xA8));

    /// <summary>The page.</summary>
    public TColorRGB Background { get; }

    /// <summary>The topic text.</summary>
    public TColorRGB Text { get; }

    /// <summary>A link.</summary>
    public TColorRGB Link { get; }

    /// <summary>The text of the selected link.</summary>
    public TColorRGB SelectedText { get; }

    /// <summary>The background of the selected link.</summary>
    public TColorRGB SelectedBackground { get; }
}
