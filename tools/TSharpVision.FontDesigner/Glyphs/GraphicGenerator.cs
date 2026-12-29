using System.Globalization;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Glyphs;

/// <summary>The families of graphic glyphs the generator draws.</summary>
internal enum GraphicKind { Box, Blocks, Shades, Symbols }

/// <summary>The settings of a generator run.</summary>
/// <param name="Existing">What happens to characters the font already maps; by default they are kept.</param>
/// <param name="Geometry">Explicit box-line settings; null measures the font's own ─ │ ═ ║ ━ ┃, or uses the default.</param>
/// <param name="GeometryFrom">A font whose lines to measure instead of the document's (same cell size).</param>
/// <param name="ShadeTiles">An explicit tile per shade, as art rows joined by '/'.</param>
/// <param name="ShadePhase">The phase (x, y) of the shade tiles.</param>
/// <param name="AllowSeam">Accept a shade tile that does not divide the cell (reported).</param>
/// <param name="Symbols">Symbol settings.</param>
internal sealed record GraphicOptions(
    ExistingPolicy Existing = ExistingPolicy.Skip,
    BoxGeometry.Settings? Geometry = null,
    TvfFont? GeometryFrom = null,
    IReadOnlyDictionary<int, string>? ShadeTiles = null,
    (int X, int Y) ShadePhase = default,
    bool AllowSeam = false,
    SymbolOptions? Symbols = null);

/// <summary>One generated glyph before it is put into a font.</summary>
internal sealed record GeneratedGlyph(int Scalar, TvfGlyph Glyph, Construction Construction, IReadOnlyList<string> Notes);

/// <summary>
/// Puts generated graphic glyphs into a font: every character of a family the cell can draw, or a chosen subset.
/// Characters the font already maps are kept unless replacing was asked for; what the cell cannot draw is reported,
/// not drawn badly; and the assembled structures are validated after the glyphs are in place.
/// </summary>
internal static class GraphicGenerator
{
    public static string Name(GraphicKind kind) => kind switch
    {
        GraphicKind.Box => "box",
        GraphicKind.Blocks => "blocks",
        GraphicKind.Shades => "shades",
        _ => "symbols",
    };

    public static GraphicKind ParseKind(string text) => text.ToLowerInvariant() switch
    {
        "box" or "box-drawing" => GraphicKind.Box,
        "blocks" or "block" => GraphicKind.Blocks,
        "shades" or "shade" or "shading" => GraphicKind.Shades,
        "symbols" or "symbol" or "arrows" => GraphicKind.Symbols,
        _ => throw new GlyphOperationException("invalid-operation", $"Unknown generator '{text}'; use box, blocks, shades or symbols."),
    };

    public static IReadOnlyCollection<int> Supported(GraphicKind kind) => kind switch
    {
        GraphicKind.Box => BoxDrawing.Supported,
        GraphicKind.Blocks => BlockElements.Supported,
        GraphicKind.Shades => Shades.Supported,
        _ => Symbols.Supported,
    };

    /// <summary>The generator family of a character, or null.</summary>
    public static GraphicKind? KindOf(int scalar) =>
        BoxDrawing.Supports(scalar) ? GraphicKind.Box
        : BlockElements.Supports(scalar) ? GraphicKind.Blocks
        : Shades.Supports(scalar) ? GraphicKind.Shades
        : Symbols.Supports(scalar) ? GraphicKind.Symbols
        : null;

    /// <summary>The geometry a run uses, and how it was found.</summary>
    public static (BoxGeometry Geometry, IReadOnlyList<string> Notes) Geometry(TvfFont font, GraphicOptions options)
    {
        if (options.Geometry is { } settings && (settings.Row != null || settings.Column != null || settings.Rows != null || settings.Columns != null))
            return (BoxGeometry.Default(font.Width, font.Height, settings), ["box geometry given explicitly"]);
        TvfFont source = options.GeometryFrom ?? font;
        if (source.Width != font.Width || source.Height != font.Height)
            throw new GlyphOperationException("incompatible-geometry",
                $"The geometry font is {source.Width}x{source.Height}; the document is {font.Width}x{font.Height}.");
        return BoxGeometry.Measure(source, options.Geometry);
    }

    /// <summary>One glyph of a family for a font's cell, without touching the font. Throws when the cell cannot draw it.</summary>
    public static GeneratedGlyph Generate(TvfFont font, int scalar, GraphicOptions options, BoxGeometry? geometry = null)
    {
        geometry ??= Geometry(font, options).Geometry;
        var parameters = new SortedDictionary<string, string>(StringComparer.Ordinal) { ["cell"] = $"{font.Width}x{font.Height}" };
        GraphicKind kind = KindOf(scalar) ?? throw new GlyphOperationException("unsupported", $"U+{scalar:X4} is not a character any generator draws.");
        TvfGlyph glyph;
        IReadOnlyList<string> notes;
        switch (kind)
        {
            case GraphicKind.Box:
            {
                (glyph, IReadOnlyList<string> problems) = BoxDrawing.Generate(scalar, geometry);
                if (problems.Count > 0)
                    throw new GlyphOperationException("unsupported", $"U+{scalar:X4} does not validate in this cell: {string.Join("; ", problems)}.");
                parameters["arms"] = BoxDrawing.ArmsOf(scalar).ToString();
                parameters["geometry"] = geometry.Describe();
                notes = [];
                break;
            }
            case GraphicKind.Blocks:
                (glyph, notes) = BlockElements.Generate(scalar, font.Width, font.Height);
                parameters["rounding"] = "floor(n*k/8), up when the remainder exceeds 4";
                break;
            case GraphicKind.Shades:
            {
                ShadePattern pattern = options.ShadeTiles != null && options.ShadeTiles.TryGetValue(scalar, out string? art)
                    ? Shades.Parse(Shades.Name(scalar), art, options.ShadePhase.X, options.ShadePhase.Y)
                    : Shades.Choose(scalar, font.Width, font.Height, options.AllowSeam) with { PhaseX = options.ShadePhase.X, PhaseY = options.ShadePhase.Y };
                (glyph, notes) = Shades.Generate(pattern, font.Width, font.Height, options.AllowSeam);
                parameters["tile"] = string.Join("/", Bitmaps.ToArt(pattern.Tile));
                parameters["phase"] = $"{pattern.PhaseX},{pattern.PhaseY}";
                parameters["density"] = Shades.Density(glyph).ToString("0.###", CultureInfo.InvariantCulture);
                break;
            }
            default:
            {
                SymbolOptions symbols = options.Symbols ?? new SymbolOptions();
                (glyph, notes) = Symbols.Generate(scalar, font.Width, font.Height, font.Baseline, geometry, symbols);
                parameters["margin"] = symbols.Margin.ToString(CultureInfo.InvariantCulture);
                parameters["stroke"] = symbols.Stroke.ToString(CultureInfo.InvariantCulture);
                parameters["head"] = symbols.Head.ToString(CultureInfo.InvariantCulture);
                if (symbols.Axis is { } axis) parameters["axis"] = axis.ToString(CultureInfo.InvariantCulture);
                break;
            }
        }
        return new GeneratedGlyph(scalar, glyph, Construction.Of("generated", Name(kind), parameters), notes);
    }

    /// <summary>
    /// Generates the chosen characters (all of the family when <paramref name="scalars"/> is null) into a font. Every
    /// character is generated first, so a refusal changes nothing; characters the cell cannot draw are refused when
    /// asked for by name and reported when asked for as a family.
    /// </summary>
    public static OperationResult Apply(TvfFont font, GraphicKind kind, IReadOnlyCollection<int>? scalars, GraphicOptions options)
    {
        var work = new FontWork(font);
        (BoxGeometry geometry, IReadOnlyList<string> geometryNotes) = Geometry(font, options);
        if (kind == GraphicKind.Box || kind == GraphicKind.Symbols)
            foreach (string note in geometryNotes) work.Note("geometry", "", note);
        bool named = scalars != null;
        var made = new List<GeneratedGlyph>();
        foreach (int scalar in scalars ?? Supported(kind))
        {
            if (KindOf(scalar) != kind)
                throw new GlyphOperationException("unsupported", $"U+{scalar:X4} is not drawn by the {Name(kind)} generator.");
            if (font.Unicode.ContainsKey(scalar) && options.Existing == ExistingPolicy.Skip)
            {
                work.Note("kept-existing", FontWork.Scalar(scalar), $"U+{scalar:X4} is already mapped; it was kept.");
                continue;
            }
            try
            {
                made.Add(Generate(font, scalar, options, geometry));
            }
            catch (GlyphOperationException ex) when (!named && ex.Code is "unsupported" or "incompatible-geometry")
            {
                work.Note("not-generated", FontWork.Scalar(scalar), ex.Message);
            }
        }
        foreach (GeneratedGlyph glyph in made)
        {
            work.Put(glyph.Scalar, glyph.Glyph, glyph.Construction, options.Existing);
            // A block boundary between pixels and a shade that shows a seam are approximations; other notes describe the drawing.
            string code = kind is GraphicKind.Blocks or GraphicKind.Shades ? "approximate" : "note";
            foreach (string note in glyph.Notes) work.Note(code, FontWork.Scalar(glyph.Scalar), note);
        }
        TvfFont result = work.Font;
        TvfGlyph? Of(int s) => result.GetGlyph(s);
        IReadOnlyList<string> checks = kind switch
        {
            GraphicKind.Box => CheckFrames(result),
            GraphicKind.Blocks => BlockElements.CheckSet(Of),
            GraphicKind.Shades => Shades.CheckSet(Of),
            _ => [],
        };
        foreach (string check in checks) work.Note("structure", "", check);
        return work.Result();
    }

    /// <summary>The seams of the box frames whose characters are all in the font.</summary>
    public static IReadOnlyList<string> CheckFrames(TvfFont font)
    {
        var problems = new List<string>();
        foreach ((string name, string[] rows) in BoxDrawing.Frames)
        {
            if (rows.SelectMany(r => r).Where(c => c != ' ').Distinct().Any(c => font.GetGlyph(c) == null)) continue;
            (_, IReadOnlyList<string> seams, int pieces) = BoxDrawing.Assemble(c => font.GetGlyph(c), rows, font.Width, font.Height);
            foreach (string seam in seams) problems.Add($"{name} frame: {seam}");
            // A double frame is an outer ring and one inner ring per box; the other frames are one connected line.
            int expected = name == "double" ? 5 : 1;
            if (seams.Count == 0 && pieces != expected)
                problems.Add($"{name} frame: {pieces} separate pieces of line, expected {expected}");
        }
        return problems;
    }
}
