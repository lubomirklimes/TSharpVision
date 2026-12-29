using System.Diagnostics.CodeAnalysis;

namespace TSharpVision.Drivers.SDL.Themes;

/// <summary>
/// One typed theme property as it was when <see cref="StyledThemeDocument.GetProperty"/> returned it. It does not
/// follow later edits.
/// </summary>
[Experimental(StyledThemeDocument.DiagnosticId)]
public sealed class StyledThemeProperty
{
    internal StyledThemeProperty(string key, string section, StyledThemePropertyKind kind)
    {
        Key = key;
        Section = section;
        Kind = kind;
    }

    /// <summary>
    /// <c>section.name</c>, for example <c>metrics.controlRadius</c>; for a root key (<c>appearance</c>) just the name.
    /// </summary>
    public string Key { get; }

    /// <summary><c>metrics</c>, <c>decoration</c>, <c>typography</c> or <c>assets.logo</c>; empty for a root key (<c>appearance</c>).</summary>
    public string Section { get; }

    /// <summary>The type of the property.</summary>
    public StyledThemePropertyKind Kind { get; }

    /// <summary>The smallest number allowed, or null when the property is not a number.</summary>
    public double? Minimum { get; internal init; }

    /// <summary>The largest number allowed, or null when the property is not a number.</summary>
    public double? Maximum { get; internal init; }

    /// <summary>True when the number has to be a whole one.</summary>
    public bool IsInteger { get; internal init; }

    /// <summary>The allowed names of a choice, the original default first; empty for other properties.</summary>
    public IReadOnlyList<string> Choices { get; internal init; } = [];

    /// <summary>
    /// The value in effect. Null when no theme of the chain sets it and the renderer chooses (a radius formula, the
    /// whole scroll-bar cell, the system UI font, the built-in cell font). Fonts are given as declared, not as the
    /// installed file found.
    /// </summary>
    public StyledThemeValue? Value { get; internal init; }

    /// <summary>
    /// The parent's value, with the same meaning of null. It is also what <see cref="Value"/> becomes on a reset,
    /// except for <c>typography.uiFontSemibold</c> while the theme sets its own <c>uiFont</c>, which clears it, and for
    /// a logo option while the theme sets its own <c>assets.logo.path</c>, which takes nothing from the parent's logo:
    /// such an option resets to the format's default.
    /// </summary>
    public StyledThemeValue? InheritedValue { get; internal init; }

    /// <summary>True when this theme sets the value itself, also when it equals the parent's.</summary>
    public bool IsOverridden { get; internal init; }

    /// <summary>True when the entry differs from the saved file (or, before the first save, from inheriting).</summary>
    public bool IsEdited { get; internal init; }

    /// <summary>The document error that names this property, or null.</summary>
    public string? Error { get; internal init; }
}
