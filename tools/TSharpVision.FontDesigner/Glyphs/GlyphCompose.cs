using System.Globalization;
using System.Text;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Glyphs;

/// <summary>
/// The fonts an operation may read: the document being built and named reference fonts, which are never changed. A
/// reference is chosen by name, explicitly; nothing is read from a reference that was not named.
/// </summary>
internal sealed class FontSet(TvfFont document, IReadOnlyDictionary<string, TvfFont>? references = null)
{
    public const string DocumentName = "document";

    public TvfFont Document { get; set; } = document;

    public IReadOnlyDictionary<string, TvfFont> References { get; } = references ?? new Dictionary<string, TvfFont>();

    /// <exception cref="GlyphOperationException">No reference of that name.</exception>
    public TvfFont Font(string? name) =>
        name is null or DocumentName ? Document
        : References.GetValueOrDefault(name) ?? throw new GlyphOperationException("missing-source",
            $"No reference font is named '{name}'{(References.Count > 0 ? $"; the references are {string.Join(", ", References.Keys.Order(StringComparer.Ordinal))}" : "")}.");
}

/// <summary>
/// A glyph named by its character (<c>A</c>, <c>U+0041</c>) or its ID (<c>#12</c>), in the document or in a named
/// reference font.
/// </summary>
internal sealed record GlyphRef(string? Font, int? Scalar, int? Id)
{
    /// <exception cref="GlyphOperationException">Neither a character, a code point nor a glyph ID.</exception>
    public static GlyphRef Parse(string text, string? font = null)
    {
        if (text.StartsWith('#') && int.TryParse(text.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int id))
            return new GlyphRef(font, null, id);
        try { return new GlyphRef(font, FontEdits.ParseScalar(text), null); }
        catch (FontEditException)
        {
            throw new GlyphOperationException("invalid-operation", $"'{text}' is not a glyph: give one character, a code point such as U+0041, or a glyph ID such as #12.");
        }
    }

    public string FontName => Font ?? FontSet.DocumentName;

    public override string ToString() => (Font is { } f ? f + ":" : "") + (Id is { } i ? $"#{i}" : $"U+{Scalar:X4}");

    /// <exception cref="GlyphOperationException">The font, the character or the glyph is not there.</exception>
    public (TvfFont Font, int Id, TvfGlyph Glyph) Resolve(FontSet fonts)
    {
        TvfFont font = fonts.Font(Font);
        int id;
        if (Id is { } given) id = given;
        else if (!font.Unicode.TryGetValue(Scalar!.Value, out id))
            throw new GlyphOperationException("missing-source", $"{Describe(Scalar.Value)} is not mapped in {FontName}.");
        TvfGlyph glyph = font.Glyphs.GetValueOrDefault(id) ?? throw new GlyphOperationException("missing-source", $"Glyph {id} does not exist in {FontName}.");
        return (font, id, glyph);
    }

    public ConstructionSource Source(FontSet fonts)
    {
        (TvfFont font, int id, _) = Resolve(fonts);
        int? scalar = Scalar ?? font.Unicode.Where(e => e.Value == id).Select(e => (int?)e.Key).FirstOrDefault();
        return new ConstructionSource(FontName, id, scalar);
    }

    public static string Describe(int scalar) =>
        Rune.IsControl(new Rune(scalar)) || Rune.IsWhiteSpace(new Rune(scalar)) ? $"U+{scalar:X4}" : $"U+{scalar:X4} {new Rune(scalar)}";
}

/// <summary>How a component's pixels combine with what is already in the glyph.</summary>
internal enum BlendMode
{
    /// <summary>Union: ink where either is ink.</summary>
    Or,
    /// <summary>Intersection: ink only where both are ink.</summary>
    And,
    /// <summary>Exclusive or: ink where exactly one is ink.</summary>
    Xor,
    /// <summary>The component's ink becomes paper.</summary>
    Subtract,
    /// <summary>Within the component's placed cell, the component's pixels, ink and paper, replace what was there.</summary>
    Replace,
}

/// <summary>One piece of a composed glyph.</summary>
/// <param name="Source">A glyph to take, or null when <paramref name="Art"/> gives the pixels.</param>
/// <param name="Art">Declared pixels (# and .), placed at (<paramref name="Dx"/>, <paramref name="Dy"/>) of the cell.</param>
/// <param name="Transforms">Steps applied to the source in its own cell before it is placed.</param>
/// <param name="Dx">Pixels right of where it is placed.</param>
/// <param name="Dy">Pixels down from where it is placed.</param>
/// <param name="Mode">How it combines.</param>
internal sealed record GlyphComponent(GlyphRef? Source, IReadOnlyList<string>? Art, IReadOnlyList<GlyphTransform> Transforms,
    int Dx, int Dy, BlendMode Mode)
{
    public const int MaxComponents = 16;

    public override string ToString() =>
        $"{(Source?.ToString() ?? "bitmap")}{(Transforms.Count > 0 ? " " + string.Join(" ", Transforms) : "")}"
        + $"{(Dx != 0 || Dy != 0 ? $" @{Dx},{Dy}" : "")} {GlyphCompose.Name(Mode)}";
}

/// <summary>A composed bitmap and what was found while making it.</summary>
internal sealed record Composed(TvfGlyph Glyph, int Clipped, IReadOnlyList<string> Notes, IReadOnlyList<ConstructionSource> Sources);

/// <summary>
/// Composition of components into one fixed-cell glyph. Components are read from the fonts as they are when the call
/// starts and are never changed. A component from a font of another cell is placed as a copy is: centered across and
/// on the baseline, then moved by its offset.
/// </summary>
internal static class GlyphCompose
{
    /// <exception cref="GlyphOperationException">A missing source, too many components, or clipping under Reject.</exception>
    public static Composed Compose(FontSet fonts, int width, int height, int baseline, IReadOnlyList<GlyphComponent> components,
        OverflowPolicy overflow)
    {
        if (components.Count == 0) throw new GlyphOperationException("invalid-operation", "A composition needs at least one component.");
        if (components.Count > GlyphComponent.MaxComponents)
            throw new GlyphOperationException("invalid-operation", $"A composition has at most {GlyphComponent.MaxComponents} components.");
        var result = new Canvas(width, height);
        var notes = new List<string>();
        var sources = new List<ConstructionSource>();
        int clipped = 0;
        for (int index = 0; index < components.Count; index++)
        {
            GlyphComponent component = components[index];
            (Canvas placed, int fromX, int fromY, int fromWidth, int fromHeight, string? moved) = Place(fonts, component, width, height, baseline, sources);
            if (moved != null) notes.Add($"component {index + 1}: {moved}");
            if (placed.Outside > 0)
            {
                notes.Add($"component {index + 1} ({component}): {placed.Outside} pixel(s) outside the cell");
                clipped += placed.Outside;
            }
            TvfGlyph before = result.ToGlyph(), piece = placed.ToGlyph();
            if (component.Mode == BlendMode.Or && index > 0)
            {
                int overlap = Bitmaps.Overlap(before, piece), contacts = Bitmaps.Contacts(before, piece);
                if (overlap > 0) notes.Add($"component {index + 1} ({component}) overlaps existing ink at {overlap} pixel(s)");
                else if (contacts > 0) notes.Add($"component {index + 1} ({component}) touches existing ink ({contacts} contact(s))");
            }
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    bool a = before[x, y], b = piece[x, y];
                    bool inside = x >= fromX && x < fromX + fromWidth && y >= fromY && y < fromY + fromHeight;
                    result.Set(x, y, component.Mode switch
                    {
                        BlendMode.Or => a | b,
                        BlendMode.And => a & b,
                        BlendMode.Xor => a ^ b,
                        BlendMode.Subtract => a & !b,
                        _ => inside ? b : a,
                    });
                }
        }
        if (clipped > 0 && overflow == OverflowPolicy.Reject)
            throw new GlyphOperationException("clipping", $"{clipped} pixel(s) of the components fall outside the {width}x{height} cell: {string.Join("; ", notes.Where(n => n.Contains("outside")))}. Nothing was changed.");
        return new Composed(result.ToGlyph(), clipped, notes, sources);
    }

    // The component's ink on a canvas of the target cell, and the rectangle its own cell covers there.
    private static (Canvas, int, int, int, int, string?) Place(FontSet fonts, GlyphComponent component, int width, int height, int baseline,
        List<ConstructionSource> sources)
    {
        TvfGlyph glyph;
        int sourceBaseline;
        int x = component.Dx, y = component.Dy;
        string? moved = null;
        if (component.Source is { } source)
        {
            (TvfFont font, int id, TvfGlyph found) = source.Resolve(fonts);
            sources.Add(source.Source(fonts));
            glyph = found;
            sourceBaseline = font.Baseline;
            if (found.Width != width || found.Height != height || font.Baseline != baseline)
            {
                (int px, int py) = FontEdits.Placement(found.Width, font.Baseline, width, baseline);
                x += px;
                y += py;
                moved = $"{source} is {found.Width}x{found.Height} baseline {font.Baseline}; placed centered on baseline {baseline} ({px},{py})";
            }
        }
        else
        {
            glyph = Bitmaps.Piece(component.Art ?? throw new GlyphOperationException("invalid-operation", "A component needs a source or a bitmap."));
            sourceBaseline = glyph.Height;
        }
        if (component.Transforms.Count > 0)
        {
            StepOutcome outcome = GlyphTransforms.Run(glyph, sourceBaseline, component.Transforms);
            if (outcome.Clipped > 0)
                throw new GlyphOperationException("clipping", $"{component}: the transforms push {outcome.Clipped} pixel(s) out of the source's own cell.");
            glyph = outcome.Glyph;
        }
        var canvas = new Canvas(width, height);
        canvas.Stamp(glyph, x, y);
        return (canvas, x, y, glyph.Width, glyph.Height, moved);
    }

    public static string Name(BlendMode mode) => mode.ToString().ToLowerInvariant();

    public static BlendMode ParseMode(string? text) => text switch
    {
        null or "or" => BlendMode.Or,
        "and" => BlendMode.And,
        "xor" => BlendMode.Xor,
        "subtract" => BlendMode.Subtract,
        "replace" => BlendMode.Replace,
        _ => throw new GlyphOperationException("invalid-operation", $"The blend mode is or, and, xor, subtract or replace, not '{text}'."),
    };

    /// <summary>
    /// A component written on one line, as the command line and the editor take it:
    /// <c>SOURCE[;font=NAME][;dx=N][;dy=N][;mode=MODE][;t=STEP]...</c> where SOURCE is a character, U+XXXX, #ID, or
    /// <c>art=ROW/ROW</c> with # and . for declared pixels.
    /// </summary>
    public static GlyphComponent ParseComponent(string text)
    {
        string[] parts = text.Split(';', StringSplitOptions.TrimEntries);
        if (parts.Length == 0 || parts[0].Length == 0) throw new GlyphOperationException("invalid-operation", "A component starts with its source.");
        string? font = null, art = null;
        int dx = 0, dy = 0;
        BlendMode mode = BlendMode.Or;
        var steps = new List<string>();
        foreach (string part in parts.Skip(1))
        {
            int eq = part.IndexOf('=');
            if (eq <= 0) throw new GlyphOperationException("invalid-operation", $"'{part}' is not NAME=VALUE; a component takes font=, dx=, dy=, mode= and t=.");
            string key = part[..eq], value = part[(eq + 1)..];
            switch (key)
            {
                case "font": font = value; break;
                case "dx": dx = Number(value, "dx"); break;
                case "dy": dy = Number(value, "dy"); break;
                case "mode": mode = ParseMode(value); break;
                case "t": steps.Add(value); break;
                default: throw new GlyphOperationException("invalid-operation", $"A component takes font=, dx=, dy=, mode= and t=, not '{key}='.");
            }
        }
        if (parts[0].StartsWith("art=", StringComparison.Ordinal)) art = parts[0][4..];
        GlyphRef? source = art == null ? GlyphRef.Parse(parts[0], font) : null;
        if (art != null) Bitmaps.Piece(art.Split('/')); // ragged or oversized art is malformed input, refused here
        return new GlyphComponent(source, art?.Split('/'), GlyphTransform.ParseAll(steps), dx, dy, mode);

        static int Number(string value, string name) =>
            int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int n) && Math.Abs(n) <= TvfFormat.MaxSide
                ? n : throw new GlyphOperationException("invalid-operation", $"{name} takes a whole number of pixels, not '{value}'.");
    }
}
