using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace TSharpVision.Drivers.SDL.Themes;

/// <summary>The type of a <c>metrics</c>, <c>decoration</c>, <c>typography</c> or <c>assets.logo</c> value.</summary>
[Experimental(StyledThemeDocument.DiagnosticId)]
public enum StyledThemePropertyKind
{
    /// <summary>A number within an inclusive range.</summary>
    Number,

    /// <summary>One name of a closed, case-sensitive set.</summary>
    Choice,

    /// <summary>One font reference, or an ordered fallback list.</summary>
    Font,

    /// <summary>The path of a file inside the theme's folder.</summary>
    Asset,
}

/// <summary>An immutable typed theme value. Compared by value; a font string equals a list of that one entry.</summary>
[Experimental(StyledThemeDocument.DiagnosticId)]
public sealed class StyledThemeValue : IEquatable<StyledThemeValue>
{
    private readonly double _number;
    private readonly string? _text; // a choice's name or an asset's path
    private readonly IReadOnlyList<string>? _fonts;

    private StyledThemeValue(StyledThemePropertyKind kind, double number = 0, string? text = null,
        IReadOnlyList<string>? fonts = null, bool isList = false)
    {
        Kind = kind;
        _number = number;
        _text = text;
        _fonts = fonts;
        IsList = isList;
    }

    /// <summary>A number. The range is checked when it is set on a property.</summary>
    /// <param name="value">The number.</param>
    public static StyledThemeValue FromNumber(double value) => new(StyledThemePropertyKind.Number, number: value);

    /// <summary>A choice. The name is checked when it is set on a property.</summary>
    /// <param name="value">The exact value name.</param>
    public static StyledThemeValue FromChoice(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new(StyledThemePropertyKind.Choice, text: value);
    }

    /// <summary>A theme-relative file, for example the logo's. Its rules are checked when it is set on a property.</summary>
    /// <param name="path">The path inside the theme's folder.</param>
    public static StyledThemeValue FromAsset(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return new(StyledThemePropertyKind.Asset, text: path);
    }

    /// <summary>
    /// Font references in order: <c>system:&lt;file&gt;</c>, a path inside the theme folder, or <c>cell</c> alone.
    /// </summary>
    /// <param name="references">The references. Their rules are checked when they are set on a property.</param>
    public static StyledThemeValue FromFonts(IEnumerable<string> references)
    {
        ArgumentNullException.ThrowIfNull(references);
        string[] fonts = references.ToArray();
        if (Array.IndexOf(fonts, null) >= 0) throw new ArgumentException("A font reference is null.", nameof(references));
        return CreateFonts(fonts, isList: fonts.Length != 1);
    }

    /// <summary>The type of the value.</summary>
    public StyledThemePropertyKind Kind { get; }

    /// <summary>The number.</summary>
    /// <exception cref="InvalidOperationException">The value is not a number.</exception>
    public double Number => Kind == StyledThemePropertyKind.Number ? _number : throw WrongKind();

    /// <summary>The choice's name.</summary>
    /// <exception cref="InvalidOperationException">The value is not a choice.</exception>
    public string Choice => Kind == StyledThemePropertyKind.Choice ? _text! : throw WrongKind();

    /// <summary>The asset's path, as written.</summary>
    /// <exception cref="InvalidOperationException">The value is not an asset.</exception>
    public string AssetPath => Kind == StyledThemePropertyKind.Asset ? _text! : throw WrongKind();

    /// <summary>The font references, in fallback order.</summary>
    /// <exception cref="InvalidOperationException">The value is not a font value.</exception>
    public IReadOnlyList<string> Fonts => _fonts ?? throw WrongKind();

    // How the file spells a font value: an array, or one string. Not part of equality: both mean the same.
    internal bool IsList { get; }

    internal StyledThemeValue AsList(bool isList) => isList == IsList ? this : new(Kind, fonts: Fonts, isList: isList);

    internal static StyledThemeValue CreateFonts(IEnumerable<string> references, bool isList) =>
        new(StyledThemePropertyKind.Font, fonts: Array.AsReadOnly(references.ToArray()), isList: isList);

    /// <inheritdoc/>
    public bool Equals(StyledThemeValue? other) =>
        other != null && Kind == other.Kind && _number.Equals(other._number) && _text == other._text
        && (_fonts == null ? other._fonts == null : other._fonts != null && _fonts.SequenceEqual(other._fonts));

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as StyledThemeValue);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Kind);
        hash.Add(_number);
        hash.Add(_text);
        if (_fonts != null)
            foreach (string font in _fonts) hash.Add(font);
        return hash.ToHashCode();
    }

    /// <summary>Text for display, culture-invariant. Not a storage format.</summary>
    public override string ToString() => Kind switch
    {
        StyledThemePropertyKind.Number => _number.ToString("R", CultureInfo.InvariantCulture),
        StyledThemePropertyKind.Choice or StyledThemePropertyKind.Asset => _text!,
        _ => string.Join(" > ", _fonts!),
    };

    private InvalidOperationException WrongKind() => new($"The value is a {Kind}.");
}
