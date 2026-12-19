using System.Globalization;
using System.Text;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Glyphs;

/// <summary>The marks the accent composer can place.</summary>
internal enum Mark { Acute, Grave, Caron, Circumflex, Diaeresis, Ring, Tilde, Macron, Breve, Dot, Cedilla, Ogonek }

/// <summary>Where a mark goes relative to its letter.</summary>
internal enum MarkPlacement
{
    /// <summary>Over the letter.</summary>
    Above,
    /// <summary>Under the letter, attached to its foot.</summary>
    Below,
    /// <summary>To the right of the letter's top, as the caron of ď, ť, ľ and Ľ is drawn.</summary>
    Beside,
}

/// <summary>What the composer may do when a mark does not fit over the letter as it is.</summary>
internal enum RoomPolicy
{
    /// <summary>Only free rows are used: nothing of the letter moves or changes.</summary>
    Reject,
    /// <summary>The letter may move down into free rows above the baseline (or within its descender). The default.</summary>
    Shift,
    /// <summary>
    /// As Shift, and the letter may also lose rows that repeat an identical neighbor, which keeps its stroke weight.
    /// Such a candidate is reported as shortened and is never accepted by default.
    /// </summary>
    Elide,
}

/// <summary>The settings of accent composition. Every one has a stated default; nothing depends on a platform.</summary>
/// <param name="Room">What may happen to the letter to make room.</param>
/// <param name="Gap">Blank rows between a mark above and the letter; 0 is tried after it only where the mark does not touch.</param>
/// <param name="AllowTouch">Whether a mark may touch its letter (a candidate that does is still reported).</param>
/// <param name="BesideLetters">Lowercase or uppercase letters whose caron goes beside them, as an apostrophe-like stroke.</param>
/// <param name="MarkFont">A reference font to take marks from after the document's own, or null.</param>
/// <param name="Art">Declared marks that replace every other source, as rows of # and .</param>
/// <param name="Templates">Whether the built-in templates may be used when the fonts have no mark.</param>
internal sealed record AccentOptions(
    RoomPolicy Room = RoomPolicy.Shift, int Gap = 1, bool AllowTouch = false, string BesideLetters = "dtlL",
    string? MarkFont = null, IReadOnlyDictionary<Mark, IReadOnlyList<string>>? Art = null, bool Templates = true);

/// <summary>A proposed accented letter. It is not in the font until it is applied.</summary>
/// <param name="Scalar">The accented letter.</param>
/// <param name="BaseId">The base letter's glyph in the document, which stays as it is.</param>
/// <param name="Glyph">The result, or null when it was refused.</param>
/// <param name="IsSafe">Nothing of the letter was removed and every mark stands clear: accepted by default.</param>
/// <param name="Note">What was done, or why it was refused, with what to do instead.</param>
internal sealed record AccentProposal(int Scalar, int? BaseId, TvfGlyph? Glyph, bool IsSafe, string Note, Construction? Construction);

/// <summary>
/// Assisted construction of accented letters from a base letter and marks. Unicode decomposition suggests the parts;
/// the bitmap placement is decided here, from the letter's ink, the cell, the baseline and the rules in
/// <see cref="AccentOptions"/>. A mark is never clipped and a letter is never shortened silently: a candidate that
/// cannot be made under the options is refused with the alternatives, and one that changed the letter is marked.
/// </summary>
internal static class AccentComposer
{
    /// <summary>The Czech and Slovak accented letters, as a convenient set; any set of letters may be given.</summary>
    public const string CzechSlovak = "ÁÄČĎÉĚÍĹĽŇÓÔŔŘŠŤÚŮÝŽáäčďéěíĺľňóôŕřšťúůýž";

    private static readonly Dictionary<int, Mark> s_combining = new()
    {
        [0x0301] = Mark.Acute, [0x0300] = Mark.Grave, [0x030C] = Mark.Caron, [0x0302] = Mark.Circumflex, [0x0308] = Mark.Diaeresis,
        [0x030A] = Mark.Ring, [0x0303] = Mark.Tilde, [0x0304] = Mark.Macron, [0x0306] = Mark.Breve, [0x0307] = Mark.Dot,
        [0x0327] = Mark.Cedilla, [0x0328] = Mark.Ogonek,
    };

    private static readonly Dictionary<Mark, int[]> s_spacing = new()
    {
        [Mark.Acute] = [0x00B4, 0x02CA], [Mark.Grave] = [0x0060, 0x02CB], [Mark.Caron] = [0x02C7], [Mark.Circumflex] = [0x02C6, 0x005E],
        [Mark.Diaeresis] = [0x00A8], [Mark.Ring] = [0x02DA], [Mark.Tilde] = [0x02DC, 0x007E], [Mark.Macron] = [0x00AF, 0x02C9],
        [Mark.Breve] = [0x02D8], [Mark.Dot] = [0x02D9], [Mark.Cedilla] = [0x00B8], [Mark.Ogonek] = [0x02DB],
    };

    // Project-authored templates, largest first. Each is scaled by whole pixels for large cells.
    private static readonly Dictionary<Mark, string[][]> s_templates = new()
    {
        [Mark.Acute] = [[".#", "#."], ["#"]],
        [Mark.Grave] = [["#.", ".#"], ["#"]],
        [Mark.Caron] = [["#.#", ".#."], ["#.#"]],
        [Mark.Circumflex] = [[".#.", "#.#"], ["#.#"]],
        [Mark.Diaeresis] = [["#..#"], ["#.#"]],
        [Mark.Ring] = [[".#.", "#.#", ".#."], ["##", "##"], ["#"]],
        [Mark.Tilde] = [[".#.#", "#.#."], [".##", "##."]],
        [Mark.Macron] = [["####"], ["###"], ["##"]],
        [Mark.Breve] = [["#..#", ".##."]],
        [Mark.Dot] = [["#"]],
        [Mark.Cedilla] = [["#.", ".#", "#."], ["#.", ".#"], ["#"]],
        [Mark.Ogonek] = [[".#", "#.", ".#"], [".#", "#."], ["#"]],
        // Marks of an apostrophe's shape for the caron beside a letter.
    };

    private static readonly string[][] s_beside = [["#", "#"], ["#"]];

    public static Mark? ParseMark(string name) => Enum.GetValues<Mark>().Cast<Mark?>().FirstOrDefault(m => Name(m!.Value) == name);

    public static string Name(Mark mark) => mark.ToString().ToLowerInvariant();

    public static MarkPlacement PlacementOf(Mark mark) => mark is Mark.Cedilla or Mark.Ogonek ? MarkPlacement.Below : MarkPlacement.Above;

    /// <summary>
    /// The base letter and the supported marks of an accented letter by canonical decomposition, or null when it has
    /// none, or has a mark this composer does not place. Decomposition only suggests the parts.
    /// </summary>
    public static (int Base, IReadOnlyList<Mark> Marks)? Decompose(int scalar)
    {
        string text = new Rune(scalar).ToString().Normalize(NormalizationForm.FormD);
        var runes = text.EnumerateRunes().Select(r => r.Value).ToList();
        if (runes.Count < 2) return null;
        var marks = new List<Mark>();
        foreach (int r in runes.Skip(1))
        {
            if (!s_combining.TryGetValue(r, out Mark mark)) return null;
            marks.Add(mark);
        }
        return (runes[0], marks);
    }

    /// <summary>Proposals for the given letters, in their order. Letters already mapped are skipped unless <paramref name="includeMapped"/>.</summary>
    public static IReadOnlyList<AccentProposal> Propose(FontSet fonts, IEnumerable<int> letters, AccentOptions options, bool includeMapped = false)
    {
        var proposals = new List<AccentProposal>();
        foreach (int scalar in letters.Distinct())
        {
            if (!includeMapped && fonts.Document.Unicode.ContainsKey(scalar)) continue;
            proposals.Add(Make(fonts, scalar, null, null, options));
        }
        return proposals;
    }

    /// <summary>
    /// One accented letter. <paramref name="baseRef"/> and <paramref name="marks"/> override what decomposition
    /// suggests; with neither, the letter must decompose into a base and supported marks.
    /// </summary>
    public static AccentProposal Make(FontSet fonts, int scalar, GlyphRef? baseRef, IReadOnlyList<(Mark Mark, MarkPlacement? Placement)>? marks,
        AccentOptions options)
    {
        TvfFont font = fonts.Document;
        string name = GlyphRef.Describe(scalar);
        var parts = Decompose(scalar);
        if (baseRef == null && parts == null)
            return Refused(scalar, null, $"{name} has no decomposition into a letter and supported marks; draw it, or give its base and marks explicitly.");
        baseRef ??= new GlyphRef(null, parts!.Value.Base, null);
        IReadOnlyList<(Mark Mark, MarkPlacement? Placement)> wanted = marks ?? [.. parts!.Value.Marks.Select(m => (m, (MarkPlacement?)null))];
        if (wanted.Count == 0) return Refused(scalar, null, $"{name}: no mark was given.");

        int baseScalar = baseRef.Scalar ?? -1;
        bool above = wanted.Any(m => (m.Placement ?? Default(m.Mark, baseScalar, options)) == MarkPlacement.Above);
        // i and j take marks above without their dot: the dotless letter when the font has it, else the dot removed.
        GlyphRef body = baseRef;
        string? dotNote = null;
        if (above && baseRef.Font == null && baseScalar is 'i' or 'j')
        {
            int dotless = baseScalar == 'i' ? 0x0131 : 0x0237;
            if (font.Unicode.ContainsKey(dotless)) body = new GlyphRef(null, dotless, null);
            else dotNote = "dot";
        }
        TvfGlyph glyph;
        int baseId;
        ConstructionSource bodySource;
        try
        {
            (TvfFont bodyFont, baseId, glyph) = body.Resolve(fonts);
            bodySource = body.Source(fonts);
            if (!ReferenceEquals(bodyFont, font))
                glyph = FontEdits.TryFit(glyph, bodyFont.Baseline, font.Width, font.Height, font.Baseline)
                    ?? throw new GlyphOperationException("incompatible-geometry", $"{body} does not fit the {font.Width}x{font.Height} cell.");
        }
        catch (GlyphOperationException ex)
        {
            return Refused(scalar, null, $"{name}: {ex.Message}");
        }
        if (glyph.IsBlank) return Refused(scalar, baseId, $"{name}: the base letter {body} is blank.");
        var notes = new List<string>();
        var sources = new List<ConstructionSource> { bodySource };
        bool safe = true;
        if (dotNote != null)
        {
            if (WithoutDot(glyph) is { } bare)
            {
                glyph = bare;
                notes.Add("the dot of the base letter was removed");
            }
            else
            {
                safe = false;
                notes.Add("the dot of the base letter could not be told apart and was kept; check it");
            }
        }

        var parameters = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["base"] = body.ToString(),
            ["room"] = options.Room.ToString().ToLowerInvariant(),
            ["gap"] = options.Gap.ToString(CultureInfo.InvariantCulture),
        };
        int markIndex = 0;
        foreach ((Mark mark, MarkPlacement? requested) in wanted)
        {
            MarkPlacement placement = requested ?? Default(mark, baseScalar, options);
            IReadOnlyList<(TvfGlyph Shape, string From)> shapes = Shapes(fonts, mark, placement, scalar, options, sources);
            if (shapes.Count == 0)
                return Refused(scalar, baseId, $"{name}: no {Name(mark)} is available: the fonts have none and templates are off. Give one as art.");
            Placed? placed = placement switch
            {
                MarkPlacement.Below => Below(font, glyph, shapes, mark == Mark.Ogonek),
                MarkPlacement.Beside => Beside(glyph, shapes, options),
                _ => Above(font, glyph, shapes, options),
            };
            if (placed == null)
            {
                string alternatives = placement == MarkPlacement.Above && options.Room != RoomPolicy.Elide
                    ? "allow the letter to be shortened (room elide), give a smaller mark as art, transform the base first, or draw it"
                    : "give a smaller mark as art, transform the base first, or draw it";
                return Refused(scalar, baseId, $"{name}: the {Name(mark)} does not fit {Describe(placement)} the letter in the {font.Width}x{font.Height} cell; {alternatives}.");
            }
            glyph = placed.Glyph;
            safe &= placed.Safe;
            notes.Add($"{Name(mark)} {Describe(placement)} ({placed.From}): {placed.Note}");
            parameters[$"mark{++markIndex}"] = $"{Name(mark)} {Describe(placement)} {placed.From} at {placed.At}";
        }
        Construction construction = Construction.Of("composed", "accent", parameters, sources);
        return new AccentProposal(scalar, baseId, glyph, safe, string.Join("; ", notes), construction);
    }

    /// <summary>The accepted proposals as glyphs, in one operation. Mapped letters follow <paramref name="existing"/>.</summary>
    public static OperationResult Apply(TvfFont font, IEnumerable<AccentProposal> accepted, ExistingPolicy existing = ExistingPolicy.Skip)
    {
        var work = new FontWork(font);
        foreach (AccentProposal proposal in accepted)
        {
            if (proposal.Glyph is not { } glyph || proposal.Construction is not { } construction) continue;
            work.Put(proposal.Scalar, glyph, construction, existing);
            if (!proposal.IsSafe) work.Note("check", FontWork.Scalar(proposal.Scalar), $"{GlyphRef.Describe(proposal.Scalar)}: {proposal.Note}");
        }
        return work.Result();
    }

    private static MarkPlacement Default(Mark mark, int baseScalar, AccentOptions options) =>
        mark == Mark.Caron && baseScalar > 0 && baseScalar < 0x10000 && options.BesideLetters.Contains((char)baseScalar)
            ? MarkPlacement.Beside
            : PlacementOf(mark);

    private static string Describe(MarkPlacement placement) => placement switch
    {
        MarkPlacement.Below => "below",
        MarkPlacement.Beside => "beside",
        _ => "above",
    };

    private static AccentProposal Refused(int scalar, int? baseId, string why) => new(scalar, baseId, null, false, why, null);

    private sealed record Placed(TvfGlyph Glyph, bool Safe, string Note, string From, string At);

    // The candidate shapes of a mark, best first: declared art, the document's own mark (a spacing accent, or the mark
    // of an accented letter it has), the reference font's, then the templates.
    private static IReadOnlyList<(TvfGlyph, string)> Shapes(FontSet fonts, Mark mark, MarkPlacement placement, int target,
        AccentOptions options, List<ConstructionSource> sources)
    {
        var shapes = new List<(TvfGlyph, string)>();
        if (options.Art?.GetValueOrDefault(mark) is { } art)
        {
            shapes.Add((Bitmaps.Piece(art), "declared"));
            return shapes;
        }
        TvfFont font = fonts.Document;
        foreach ((TvfFont from, string name) in new[] { (font, FontSet.DocumentName) }
                     .Concat(options.MarkFont is { } reference ? [(fonts.Font(reference), reference)] : []))
        {
            if (placement == MarkPlacement.Beside)
            {
                foreach (int apostrophe in new[] { 0x2019, 0x0027 })
                    if (OwnMark(from, apostrophe) is { } a)
                    {
                        shapes.Add((a.Shape, $"{name} U+{apostrophe:X4}"));
                        sources.Add(new ConstructionSource(name, a.Id, apostrophe));
                    }
                continue;
            }
            if (FromLetter(from, mark, placement, char.IsUpper(char.ConvertFromUtf32(target), 0)) is { } letter)
            {
                shapes.Add((letter.Shape, $"{name} {GlyphRef.Describe(letter.Scalar)}"));
                sources.Add(new ConstructionSource(name, letter.Id, letter.Scalar));
            }
            foreach (int spacing in s_spacing[mark])
                if (OwnMark(from, spacing) is { } own)
                {
                    shapes.Add((own.Shape, $"{name} U+{spacing:X4}"));
                    sources.Add(new ConstructionSource(name, own.Id, spacing));
                    break;
                }
        }
        if (options.Templates)
        {
            int scale = Math.Max(1, (font.Height + 8) / 16);
            foreach (string[] template in placement == MarkPlacement.Beside ? s_beside : s_templates[mark])
            {
                TvfGlyph shape = Scaled(Bitmaps.Piece(template), scale);
                if (shape.Width <= font.Width) shapes.Add((shape, scale > 1 ? $"template x{scale}" : "template"));
            }
        }
        return shapes;
    }

    // A spacing mark glyph, cut to its ink, when it is small enough to be a mark.
    private static (TvfGlyph Shape, int Id)? OwnMark(TvfFont font, int scalar)
    {
        if (!font.Unicode.TryGetValue(scalar, out int id)) return null;
        TvfGlyph glyph = font.Glyphs[id];
        if (Bitmaps.Ink(glyph) is not { } box || box.Height > Math.Max(3, glyph.Height / 4)) return null;
        return (Bitmaps.Crop(glyph)!, id);
    }

    // The mark of an accented letter the font has, as the letter minus its base when the base is inside it unchanged,
    // or, for a mark above, the top piece of ink separated from the rest by a blank row. Same case first.
    private static (TvfGlyph Shape, int Id, int Scalar)? FromLetter(TvfFont font, Mark mark, MarkPlacement placement, bool upper)
    {
        foreach (bool sameCase in new[] { true, false })
            foreach ((int scalar, int id) in font.Unicode)
            {
                if (Decompose(scalar) is not { } parts || parts.Marks.Count != 1 || parts.Marks[0] != mark) continue;
                if (char.IsUpper(char.ConvertFromUtf32(scalar), 0) != upper == sameCase) continue;
                if (PlacementOf(mark) != placement) continue;
                TvfGlyph letter = font.Glyphs[id];
                if (font.GetGlyph(parts.Base) is { } bare && !bare.IsBlank && Bitmaps.Overlap(letter, bare) == Bitmaps.Count(bare))
                {
                    TvfGlyph rest = TvfGlyph.Create(letter.Width, letter.Height, (x, y) => letter[x, y] && !bare[x, y]);
                    if (Bitmaps.Crop(rest) is { } diff && Bitmaps.Components(rest) <= 2) return (diff, id, scalar);
                }
                if (placement == MarkPlacement.Above && TopPiece(letter) is { } top) return (top, id, scalar);
            }
        return null;
    }

    private static TvfGlyph? TopPiece(TvfGlyph glyph)
    {
        if (glyph.InkRows() is not { } ink) return null;
        int end = ink.Top;
        while (end <= ink.Bottom && !Bitmaps.RowEmpty(glyph, end)) end++;
        if (end > ink.Bottom || (end - ink.Top) * 2 >= ink.Bottom - ink.Top + 1) return null;
        return Bitmaps.Crop(Bitmaps.KeepRows(glyph, ink.Top, end - 1));
    }

    // The letter without a small separate piece at its top: an i or j without its dot.
    private static TvfGlyph? WithoutDot(TvfGlyph glyph)
    {
        if (glyph.InkRows() is not { } ink) return null;
        int end = ink.Top;
        while (end < ink.Bottom && !Bitmaps.RowEmpty(glyph, end)) end++;
        bool separate = end < ink.Bottom && (end - ink.Top) * 2 < ink.Bottom - end + 1;
        return separate ? Bitmaps.ClearRows(glyph, ink.Top, end - 1) : null;
    }

    private static TvfGlyph Scaled(TvfGlyph shape, int scale) =>
        scale == 1 ? shape : TvfGlyph.Create(shape.Width * scale, shape.Height * scale, (x, y) => shape[x / scale, y / scale]);

    // An odd remainder leans right, as an acute does.
    private static int CenteredLeft(InkBox box, int markWidth, int width) =>
        Math.Clamp((2 * box.X + box.Width + 1 - markWidth) / 2, 0, Math.Max(0, width - markWidth));

    private static Placed? Above(TvfFont font, TvfGlyph body, IReadOnlyList<(TvfGlyph Shape, string From)> shapes, AccentOptions options)
    {
        InkBox box = Bitmaps.Ink(body)!.Value;
        int floor = box.Bottom < font.Baseline ? font.Baseline - 1 : body.Height - 1;
        int movable = options.Room == RoomPolicy.Reject ? 0 : Math.Max(0, floor - box.Bottom);
        int[] gaps = options.Gap > 0 ? [options.Gap, 0] : [0];
        // The largest mark that fits clear of the letter, the letter moved down at most into free rows.
        foreach ((TvfGlyph shape, string from) in shapes)
            foreach (int gap in gaps)
            {
                int deficit = Math.Max(0, shape.Height + gap - box.Y);
                if (deficit > movable) continue;
                TvfGlyph moved = Shift(body, deficit);
                if (Put(moved, shape, gap, out TvfGlyph made, out string at) is not { } touches) continue;
                if (touches && !options.AllowTouch) continue;
                string note = (deficit > 0 ? $"the letter moved down {deficit} row(s)" : "fits in free rows")
                    + (touches ? "; the mark touches the letter" : "");
                return new Placed(made, !touches, note, from, at);
            }
        if (options.Room != RoomPolicy.Elide) return null;
        // Shortened: rows that repeat a neighbor are removed, so the stroke weight stays. Never safe.
        foreach ((TvfGlyph shape, string from) in shapes)
            foreach (int gap in gaps)
            {
                int deficit = Math.Max(0, shape.Height + gap - box.Y);
                int moved = Math.Min(deficit, movable), cut = deficit - moved;
                IReadOnlyList<int> rows = Bitmaps.ElidableRows(body, cut);
                if (rows.Count < cut) continue;
                TvfGlyph shortened = body;
                foreach (int row in rows) shortened = Bitmaps.DeleteRow(shortened, row);
                shortened = Shift(shortened, moved);
                if (Put(shortened, shape, gap, out TvfGlyph made, out string at) is not { } touches) continue;
                if (touches && !options.AllowTouch) continue;
                return new Placed(made, false, $"{cut} repeated row(s) of the letter removed (rows {string.Join(", ", rows)})"
                    + (moved > 0 ? $", moved down {moved}" : "") + "; check it", from, at);
            }
        return null;
    }

    private static TvfGlyph Shift(TvfGlyph glyph, int down) =>
        down == 0 ? glyph : TvfGlyph.Create(glyph.Width, glyph.Height, (x, y) => glyph[x, y - down]);

    // The mark over the letter's ink with the given gap; null when it does not fit; else whether it touches.
    private static bool? Put(TvfGlyph body, TvfGlyph shape, int gap, out TvfGlyph made, out string at)
    {
        InkBox box = Bitmaps.Ink(body)!.Value;
        int top = box.Y - gap - shape.Height, left = CenteredLeft(box, shape.Width, body.Width);
        made = body;
        at = $"{left},{top}";
        if (top < 0) return null;
        var mark = new Canvas(body.Width, body.Height);
        mark.Stamp(shape, left, top);
        if (mark.Outside > 0) return null;
        TvfGlyph piece = mark.ToGlyph();
        if (Bitmaps.Overlap(body, piece) > 0) return null;
        made = TvfGlyph.Create(body.Width, body.Height, (x, y) => body[x, y] || piece[x, y]);
        return Bitmaps.Near(body, piece);
    }

    private static Placed? Below(TvfFont font, TvfGlyph body, IReadOnlyList<(TvfGlyph Shape, string From)> shapes, bool atRight)
    {
        InkBox box = Bitmaps.Ink(body)!.Value;
        int bottomRow = box.Bottom, rightFoot = -1, leftFoot = body.Width;
        for (int x = 0; x < body.Width; x++)
            if (body[x, bottomRow])
            {
                rightFoot = Math.Max(rightFoot, x);
                leftFoot = Math.Min(leftFoot, x);
            }
        foreach ((TvfGlyph shape, string from) in shapes)
        {
            int top = bottomRow + 1;
            if (top + shape.Height > body.Height || shape.Width > body.Width) continue;
            // A cedilla hangs from the middle of the foot, an ogonek from its right end; both are attached by design.
            int left = atRight
                ? Math.Clamp(rightFoot - shape.Width + 1, 0, body.Width - shape.Width)
                : Math.Clamp((leftFoot + rightFoot + 1 - shape.Width) / 2, 0, body.Width - shape.Width);
            var mark = new Canvas(body.Width, body.Height);
            mark.Stamp(shape, left, top);
            if (mark.Outside > 0) continue;
            TvfGlyph piece = mark.ToGlyph();
            TvfGlyph made = TvfGlyph.Create(body.Width, body.Height, (x, y) => body[x, y] || piece[x, y]);
            bool descends = top + shape.Height - 1 >= font.Baseline;
            return new Placed(made, true, descends ? "hangs below the baseline" : "fits above the baseline", from, $"{left},{top}");
        }
        return null;
    }

    private static Placed? Beside(TvfGlyph body, IReadOnlyList<(TvfGlyph Shape, string From)> shapes, AccentOptions options)
    {
        InkBox box = Bitmaps.Ink(body)!.Value;
        foreach ((TvfGlyph shape, string from) in shapes)
        {
            int right = -1;
            for (int y = box.Y; y < box.Y + shape.Height && y < body.Height; y++)
                for (int x = 0; x < body.Width; x++)
                    if (body[x, y]) right = Math.Max(right, x);
            foreach (int gap in new[] { 1, 0 })
            {
                int left = right + 1 + gap;
                if (left + shape.Width > body.Width) continue;
                var mark = new Canvas(body.Width, body.Height);
                mark.Stamp(shape, left, box.Y);
                if (mark.Outside > 0) continue;
                TvfGlyph piece = mark.ToGlyph();
                bool touches = Bitmaps.Near(body, piece);
                if (touches && !options.AllowTouch && gap == 0) continue;
                TvfGlyph made = TvfGlyph.Create(body.Width, body.Height, (x, y) => body[x, y] || piece[x, y]);
                return new Placed(made, !touches, touches ? "beside the letter, touching it" : "beside the letter's top", from, $"{left},{box.Y}");
            }
        }
        return null;
    }
}
