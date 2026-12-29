using System.Text.Json;

namespace TSharpVision.FontDesigner.Formats;

/// <summary>A font file format the Font Designer reads or writes besides TVF. See docs/font-designer-cli.md.</summary>
internal enum FontFormat
{
    /// <summary>TrueType outlines made from the pixels (export); TrueType read back as pixels (import, pixel fonts only).</summary>
    TrueType,
    /// <summary>Glyph bitmaps without a header.</summary>
    Raw,
    /// <summary>A PNG glyph atlas for machines: glyph pixels only, optionally with a metadata sidecar.</summary>
    Atlas,
    /// <summary>A PNG specimen for people: grid and labels. Export only.</summary>
    Specimen,
    /// <summary>PC Screen Font version 1.</summary>
    Psf1,
    /// <summary>PC Screen Font version 2.</summary>
    Psf2,
    /// <summary>Glyph Bitmap Distribution Format 2.1, fixed cell.</summary>
    Bdf,
}

/// <summary>What became of one kind of information in a conversion.</summary>
internal enum ConversionCategory
{
    /// <summary>Carried over as it is.</summary>
    Exact,
    /// <summary>Carried over in another but equivalent form, such as a canonical order.</summary>
    Normalized,
    /// <summary>Changed on purpose, by a stated rule or option, such as glyphs renumbered or aliases duplicated.</summary>
    Transformed,
    /// <summary>Present in the source, but the target format has no place for it. It is not written.</summary>
    Unsupported,
    /// <summary>Present in the source and not recoverable from the result.</summary>
    Lost,
    /// <summary>The source has no such information; a stated default or the user's value was used.</summary>
    Defaulted,
    /// <summary>The source has it, but it could not be interpreted, such as a Unicode sequence TVF cannot hold.</summary>
    Unresolved,
}

/// <param name="Category">What became of it.</param>
/// <param name="Code">A stable code for scripts, such as <c>legacy-maps</c>.</param>
/// <param name="Message">A sentence for people.</param>
internal sealed record ConversionItem(ConversionCategory Category, string Code, string Message);

/// <summary>A conversion that strict mode refuses, or that cannot be done at all. Nothing was written.</summary>
/// <param name="message">Why.</param>
/// <param name="report">What the conversion had found before it stopped, or null.</param>
/// <param name="strict">Refused only because strict mode does not allow the losses in <paramref name="report"/>.</param>
internal sealed class ConversionRefusedException(string message, ConversionReport? report = null, bool strict = false) : Exception(message)
{
    public ConversionReport? Report { get; } = report;

    /// <summary>The conversion was possible, but would lose something that strict mode requires to keep.</summary>
    public bool Strict { get; } = strict && report != null;
}

/// <summary>
/// What a conversion preserved, changed, defaulted and dropped, in the order it was found. Deterministic: no times,
/// no paths. Under strict mode a conversion with <see cref="Losses"/> is refused.
/// </summary>
internal sealed class ConversionReport(string direction, FontFormat format)
{
    private readonly List<ConversionItem> _items = [];

    /// <summary><c>export</c> or <c>import</c>.</summary>
    public string Direction { get; } = direction;

    public FontFormat Format { get; } = format;

    public IReadOnlyList<ConversionItem> Items => _items;

    /// <summary>What strict mode refuses: unsupported, lost or unresolved information.</summary>
    public IEnumerable<ConversionItem> Losses =>
        _items.Where(i => i.Category is ConversionCategory.Unsupported or ConversionCategory.Lost or ConversionCategory.Unresolved);

    public bool Lossless => !Losses.Any();

    public ConversionReport Add(ConversionCategory category, string code, string message)
    {
        _items.Add(new ConversionItem(category, code, message));
        return this;
    }

    public ConversionReport Exact(string code, string message) => Add(ConversionCategory.Exact, code, message);

    public ConversionReport Normalized(string code, string message) => Add(ConversionCategory.Normalized, code, message);

    public ConversionReport Transformed(string code, string message) => Add(ConversionCategory.Transformed, code, message);

    public ConversionReport Unsupported(string code, string message) => Add(ConversionCategory.Unsupported, code, message);

    public ConversionReport Lost(string code, string message) => Add(ConversionCategory.Lost, code, message);

    public ConversionReport Defaulted(string code, string message) => Add(ConversionCategory.Defaulted, code, message);

    public ConversionReport Unresolved(string code, string message) => Add(ConversionCategory.Unresolved, code, message);

    /// <exception cref="ConversionRefusedException">Strict, and something would be lost.</exception>
    public void Enforce(bool strict)
    {
        if (!strict || Lossless) return;
        throw new ConversionRefusedException(
            $"The {FormatNames.Name(Format)} {Direction} would not preserve everything (--strict): "
            + string.Join("; ", Losses.Select(l => l.Message)), this, strict: true);
    }

    public static string CategoryName(ConversionCategory category) => category switch
    {
        ConversionCategory.Exact => "exact",
        ConversionCategory.Normalized => "normalized",
        ConversionCategory.Transformed => "transformed",
        ConversionCategory.Unsupported => "unsupported",
        ConversionCategory.Lost => "lost",
        ConversionCategory.Defaulted => "defaulted",
        _ => "unresolved",
    };

    /// <summary>The report's <c>conversion</c> object.</summary>
    public void Write(Utf8JsonWriter w, string name = "conversion")
    {
        w.WriteStartObject(name);
        w.WriteString("direction", Direction);
        w.WriteString("format", FormatNames.Name(Format));
        w.WriteBoolean("lossless", Lossless);
        w.WriteStartArray("items");
        foreach (ConversionItem item in _items)
        {
            w.WriteStartObject();
            w.WriteString("category", CategoryName(item.Category));
            w.WriteString("code", item.Code);
            w.WriteString("message", item.Message);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    }

    /// <summary>One line per item, the losses first: for standard output and the GUI's summary.</summary>
    public IEnumerable<string> Text()
    {
        foreach (ConversionItem item in _items.OrderBy(i => Rank(i.Category)))
            yield return $"{CategoryName(item.Category)}: {item.Message}";

        static int Rank(ConversionCategory c) => c switch
        {
            ConversionCategory.Lost => 0,
            ConversionCategory.Unsupported => 1,
            ConversionCategory.Unresolved => 2,
            ConversionCategory.Transformed => 3,
            ConversionCategory.Defaulted => 4,
            ConversionCategory.Normalized => 5,
            _ => 6,
        };
    }
}

/// <summary>The names of formats on the command line, in manifests and in reports.</summary>
internal static class FormatNames
{
    public static readonly (string Name, FontFormat Format)[] Export =
    [
        ("ttf", FontFormat.TrueType), ("raw", FontFormat.Raw), ("atlas", FontFormat.Atlas), ("specimen", FontFormat.Specimen),
        ("psf1", FontFormat.Psf1), ("psf2", FontFormat.Psf2), ("bdf", FontFormat.Bdf),
    ];

    /// <summary>The interchange imports. The original import profiles (rows, outline, ...) keep their own names.</summary>
    public static readonly (string Name, FontFormat Format)[] Import =
    [
        ("pixel-ttf", FontFormat.TrueType), ("raw", FontFormat.Raw), ("atlas", FontFormat.Atlas),
        ("psf", FontFormat.Psf2), ("bdf", FontFormat.Bdf),
    ];

    public static string Name(FontFormat format) => format switch
    {
        FontFormat.TrueType => "ttf",
        FontFormat.Raw => "raw",
        FontFormat.Atlas => "atlas",
        FontFormat.Specimen => "specimen",
        FontFormat.Psf1 => "psf1",
        FontFormat.Psf2 => "psf2",
        _ => "bdf",
    };

    public static FontFormat? ExportFormat(string name) =>
        Export.FirstOrDefault(f => f.Name == name) is { Name: not null } found ? found.Format : null;

    public static FontFormat? ImportFormat(string name) =>
        Import.FirstOrDefault(f => f.Name == name) is { Name: not null } found ? found.Format : null;

    /// <summary>The usual extension of an export, with its period.</summary>
    public static string Extension(FontFormat format) => format switch
    {
        FontFormat.TrueType => ".ttf",
        FontFormat.Raw => ".bin",
        FontFormat.Atlas or FontFormat.Specimen => ".png",
        FontFormat.Psf1 or FontFormat.Psf2 => ".psf",
        _ => ".bdf",
    };
}
