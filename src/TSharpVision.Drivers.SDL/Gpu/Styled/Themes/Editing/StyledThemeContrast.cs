using System.Diagnostics.CodeAnalysis;

namespace TSharpVision.Drivers.SDL.Themes;

/// <summary>
/// One measured colour pair of a theme, as <see cref="StyledThemeDocument.GetContrast"/> returns it. Translucent
/// colours are composited over the surface below them.
/// </summary>
[Experimental(StyledThemeDocument.DiagnosticId)]
public sealed class StyledThemeContrast
{
    internal StyledThemeContrast(string usage, string foregroundKey, string backgroundKey, double ratio, double minimum,
        bool isAdvisory)
    {
        Usage = usage;
        ForegroundKey = foregroundKey;
        BackgroundKey = backgroundKey;
        Ratio = ratio;
        Minimum = minimum;
        IsAdvisory = isAdvisory;
    }

    /// <summary>Where the pair is drawn, for example <c>menu item, hover</c>.</summary>
    public string Usage { get; }

    /// <summary>The colour key of the text or mark.</summary>
    public string ForegroundKey { get; }

    /// <summary>The colour key of the surface it is drawn on.</summary>
    public string BackgroundKey { get; }

    /// <summary>The WCAG 2.x contrast ratio, 1 to 21.</summary>
    public double Ratio { get; }

    /// <summary>The ratio this pair should reach.</summary>
    public double Minimum { get; }

    /// <summary>
    /// True for a note (disabled text, marks that are not text, pairs that only raw-cell views use), false for a
    /// readability warning. Neither blocks saving.
    /// </summary>
    public bool IsAdvisory { get; }
}
