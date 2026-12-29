using System.Globalization;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Glyphs;

/// <summary>One step applied to one glyph, and what it cost.</summary>
/// <param name="Glyph">The result, of the same cell size.</param>
/// <param name="Clipped">Ink pixels the step pushed out of the cell (overflow).</param>
/// <param name="Removed">Ink pixels the step erased on purpose, as crop or erosion does.</param>
/// <param name="Notes">What the step noticed, such as a closed hole.</param>
internal sealed record StepOutcome(TvfGlyph Glyph, int Clipped, int Removed, IReadOnlyList<string> Notes);

/// <summary>
/// One geometric or morphological operation on a fixed-cell glyph, written as text such as <c>rotate:90</c> or
/// <c>translate:1,-2</c>. The same text is read by the editor, the command line, batches and recipes, so one parser
/// and one implementation serve them all. Every step keeps the cell size: TVF is fixed-cell, so a glyph never gets
/// dimensions of its own. A step that would push ink out of the cell reports it in <see cref="StepOutcome.Clipped"/>;
/// the caller's <see cref="OverflowPolicy"/> decides whether that is refused.
/// </summary>
internal sealed record GlyphTransform(string Name, IReadOnlyList<int> Numbers, IReadOnlyList<string> Words)
{
    public const int MaxSteps = 32;

    /// <summary>The operations, their argument syntax and what they do, for help text and error messages.</summary>
    public static readonly (string Name, string Syntax, string Meaning)[] Catalog =
    [
        ("translate", "translate:DX,DY", "move the ink DX pixels right and DY down"),
        ("flip-h", "flip-h[:cell|ink]", "mirror left to right, across the cell (default) or within the ink box"),
        ("flip-v", "flip-v[:cell|ink]", "mirror top to bottom, across the cell (default) or within the ink box"),
        ("rotate", "rotate:90|180|270", "turn the ink box clockwise about its own center; the cell does not turn"),
        ("scale", "scale:K[,bottom|center|top]", "enlarge the ink box K times (1-8), nearest neighbor; the bottom row stays by default"),
        ("resample", "resample:W,H[,bottom|center|top]", "resample the ink box to W x H pixels, nearest neighbor"),
        ("shear", "shear:STEP[,PIVOT]", "slant: each STEP rows above PIVOT (default the baseline row) move one pixel right; a negative STEP slants left"),
        ("invert", "invert", "exchange ink and paper over the whole cell"),
        ("align", "align:H,V[,MARGIN]", "place the ink box: H left|center|right|keep, V top|middle|bottom|baseline|keep"),
        ("baseline", "baseline[:OFFSET]", "stand the ink on the baseline, OFFSET rows lower"),
        ("crop", "crop:X,Y,W,H", "keep only the ink inside the rectangle; the rest is erased and counted"),
        ("clear", "clear:X,Y,W,H", "erase the rectangle"),
        ("keep-rows", "keep-rows:FIRST,LAST", "erase every row outside FIRST-LAST, for example to take a mark from a letter"),
        ("clear-rows", "clear-rows:FIRST,LAST", "erase the rows FIRST-LAST, for example to take the mark off a letter"),
        ("delete-row", "delete-row:Y", "remove row Y; the rows above move down one"),
        ("insert-row", "insert-row:Y", "double row Y; it and the rows above move up one"),
        ("elide", "elide:N", "shorten by N rows, each taken from a run of identical rows, so stroke weight stays"),
        ("thicken-h", "thicken-h:N[,right|left|both]", "widen every vertical stroke by N pixels"),
        ("thicken-v", "thicken-v:N[,down|up|both]", "thicken every horizontal stroke by N pixels"),
        ("dilate", "dilate:cross|square|h|v[,N]", "grow the ink by the element, N times"),
        ("erode", "erode:cross|square|h|v[,N[,paper|extend]]", "shrink the ink by the element; outside counts as paper or as the edge pixel"),
        ("outline", "outline[:outer|inner[,cross|square]]", "the ring just outside the ink, or the edge pixels of the ink (a hollow glyph)"),
    ];

    /// <summary>The text that reads back as this step.</summary>
    public string Text
    {
        get
        {
            string N(int i) => Numbers[i].ToString(CultureInfo.InvariantCulture);
            IEnumerable<string> args = Name switch
            {
                // The order of the syntax: words first where the syntax puts them first.
                "align" => [Words[0], Words[1], N(0)],
                "dilate" => [Words[0], N(0)],
                "erode" => [Words[0], N(0), Words[1]],
                _ => Numbers.Select((_, i) => N(i)).Concat(Words),
            };
            string[] list = [.. args];
            return list.Length == 0 ? Name : $"{Name}:{string.Join(',', list)}";
        }
    }

    public override string ToString() => Text;

    /// <summary>Whether the step may erase ink on purpose, so that a preview and an explicit acceptance are due.</summary>
    public bool IsDestructive => Name is "crop" or "clear" or "keep-rows" or "clear-rows" or "delete-row" or "elide" or "erode"
        or "outline" or "resample" or "invert";

    /// <exception cref="GlyphOperationException">Not an operation, or wrong arguments. The message names the syntax.</exception>
    public static GlyphTransform Parse(string text)
    {
        string trimmed = text.Trim();
        int colon = trimmed.IndexOf(':');
        string name = colon < 0 ? trimmed : trimmed[..colon];
        string[] args = colon < 0 ? [] : trimmed[(colon + 1)..].Split(',', StringSplitOptions.TrimEntries);
        (string Name, string Syntax, string Meaning) entry = Array.Find(Catalog, c => c.Name == name);
        if (entry.Name == null)
            throw new GlyphOperationException("invalid-operation",
                $"'{name}' is not a glyph operation; the operations are {string.Join(", ", Catalog.Select(c => c.Name))}.");
        try
        {
            GlyphTransform step = Read(name, args);
            step.Validate();
            return step;
        }
        catch (FormatException)
        {
            throw new GlyphOperationException("invalid-operation", $"'{trimmed}' does not match {entry.Syntax}.");
        }
    }

    /// <exception cref="GlyphOperationException">Too many steps, or one that cannot be read.</exception>
    public static IReadOnlyList<GlyphTransform> ParseAll(IEnumerable<string> texts)
    {
        var steps = new List<GlyphTransform>();
        foreach (string text in texts)
        {
            if (steps.Count == MaxSteps) throw new GlyphOperationException("invalid-operation", $"At most {MaxSteps} operations are applied at once.");
            steps.Add(Parse(text));
        }
        return steps;
    }

    private static GlyphTransform Read(string name, string[] args)
    {
        int Number(int i) => i < args.Length && int.TryParse(args[i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int n)
            ? n : throw new FormatException();
        void Count(int least, int most)
        {
            if (args.Length < least || args.Length > most || args.Any(a => a.Length == 0)) throw new FormatException();
        }
        string Word(int i, string fallback, params string[] choices)
        {
            string word = i < args.Length ? args[i] : fallback;
            return choices.Contains(word) ? word : throw new FormatException();
        }
        switch (name)
        {
            case "translate": Count(2, 2); return new(name, [Number(0), Number(1)], []);
            case "flip-h" or "flip-v": Count(0, 1); return new(name, [], [Word(0, "cell", "cell", "ink")]);
            case "rotate": Count(1, 1); return new(name, [Number(0)], []);
            case "scale": Count(1, 2); return new(name, [Number(0)], [Word(1, "bottom", "bottom", "center", "top")]);
            case "resample": Count(2, 3); return new(name, [Number(0), Number(1)], [Word(2, "bottom", "bottom", "center", "top")]);
            case "shear": Count(1, 2); return new(name, args.Length == 2 ? [Number(0), Number(1)] : [Number(0)], []);
            case "invert": Count(0, 0); return new(name, [], []);
            case "align":
                Count(2, 3);
                return new(name, args.Length == 3 ? [Number(2)] : [0],
                    [Word(0, "", "left", "center", "right", "keep"), Word(1, "", "top", "middle", "bottom", "baseline", "keep")]);
            case "baseline": Count(0, 1); return new(name, [args.Length == 1 ? Number(0) : 0], []);
            case "crop" or "clear": Count(4, 4); return new(name, [Number(0), Number(1), Number(2), Number(3)], []);
            case "keep-rows" or "clear-rows": Count(2, 2); return new(name, [Number(0), Number(1)], []);
            case "delete-row" or "insert-row" or "elide": Count(1, 1); return new(name, [Number(0)], []);
            case "thicken-h": Count(1, 2); return new(name, [Number(0)], [Word(1, "right", "right", "left", "both")]);
            case "thicken-v": Count(1, 2); return new(name, [Number(0)], [Word(1, "down", "down", "up", "both")]);
            case "dilate": Count(1, 2); return new(name, [args.Length == 2 ? Number(1) : 1], [Word(0, "", "cross", "square", "h", "v")]);
            case "erode":
                Count(1, 3);
                return new(name, [args.Length >= 2 ? Number(1) : 1], [Word(0, "", "cross", "square", "h", "v"), Word(2, "paper", "paper", "extend")]);
            default: // outline
                Count(0, 2);
                return new(name, [], [Word(0, "outer", "outer", "inner"), Word(1, "cross", "cross", "square")]);
        }
    }

    private void Validate()
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new GlyphOperationException("invalid-operation", message);
        }
        const int max = TvfFormat.MaxSide;
        switch (Name)
        {
            case "translate": Check(Math.Abs(Numbers[0]) <= max && Math.Abs(Numbers[1]) <= max, $"translate moves at most {max} pixels."); break;
            case "rotate": Check(Numbers[0] is 90 or 180 or 270, "rotate takes 90, 180 or 270 (clockwise)."); break;
            case "scale": Check(Numbers[0] is >= 1 and <= 8, "scale takes a whole factor 1-8."); break;
            case "resample": Check(Numbers[0] is >= 1 and <= TvfFormat.MaxSide && Numbers[1] is >= 1 and <= TvfFormat.MaxSide, $"resample takes a size of 1-{max} pixels."); break;
            case "shear":
                Check(Numbers[0] != 0 && Math.Abs(Numbers[0]) <= max, $"shear takes a step of 1-{max} rows, negative to slant left.");
                Check(Numbers.Count == 1 || Numbers[1] is >= 0 and < TvfFormat.MaxSide, "the shear pivot is a row of the cell.");
                break;
            case "align": Check(Numbers[0] is >= 0 and <= max, $"the align margin is 0-{max}."); break;
            case "baseline": Check(Math.Abs(Numbers[0]) <= max, $"the baseline offset is at most {max} rows."); break;
            case "crop" or "clear": Check(Numbers[2] >= 1 && Numbers[3] >= 1, $"{Name} takes a rectangle of at least 1x1."); break;
            case "keep-rows" or "clear-rows": Check(Numbers[0] >= 0 && Numbers[1] >= Numbers[0], $"{Name} takes FIRST,LAST rows with FIRST <= LAST."); break;
            case "delete-row" or "insert-row": Check(Numbers[0] >= 0, "a row is 0 or more."); break;
            case "elide": Check(Numbers[0] is >= 1 and <= max, $"elide removes 1-{max} rows."); break;
            case "thicken-h" or "thicken-v": Check(Numbers[0] is >= 1 and <= 8, $"{Name} adds 1-8 pixels."); break;
            case "dilate" or "erode": Check(Numbers[0] is >= 1 and <= 8, $"{Name} repeats 1-8 times."); break;
        }
    }

    /// <summary>The step on one glyph of a cell whose baseline is <paramref name="baseline"/> (rows above it).</summary>
    /// <exception cref="GlyphOperationException">The step cannot be done on this glyph at all, such as elide without repeated rows.</exception>
    public StepOutcome Apply(TvfGlyph glyph, int baseline)
    {
        int w = glyph.Width, h = glyph.Height;
        InkBox? ink = Bitmaps.Ink(glyph);
        int count = Bitmaps.Count(glyph);
        switch (Name)
        {
            case "translate": return Moved(glyph, Numbers[0], Numbers[1]);
            case "flip-h":
                if (Words[0] == "cell" || ink is not { } fh) return Same(TvfGlyph.Create(w, h, (x, y) => glyph[w - 1 - x, y]));
                return Same(TvfGlyph.Create(w, h, (x, y) => x >= fh.X && x <= fh.Right && glyph[fh.X + fh.Right - x, y]));
            case "flip-v":
                if (Words[0] == "cell" || ink is not { } fv) return Same(TvfGlyph.Create(w, h, (x, y) => glyph[x, h - 1 - y]));
                return Same(TvfGlyph.Create(w, h, (x, y) => y >= fv.Y && y <= fv.Bottom && glyph[x, fv.Y + fv.Bottom - y]));
            case "rotate": return ink is { } r ? Rotate(glyph, r, Numbers[0]) : Same(glyph);
            case "scale":
                return ink is { } s ? Resample(glyph, s, s.Width * Numbers[0], s.Height * Numbers[0], Words[0]) : Same(glyph);
            case "resample": return ink is { } rs ? Resample(glyph, rs, Numbers[0], Numbers[1], Words[0]) : Same(glyph);
            case "shear":
            {
                int step = Numbers[0], pivot = Numbers.Count > 1 ? Numbers[1] : Math.Clamp(baseline - 1, 0, h - 1);
                var canvas = new Canvas(w, h);
                for (int y = 0; y < h; y++)
                {
                    // Floor division: rows above the pivot move right for a positive step, rows below move left.
                    int shift = (int)Math.Floor((pivot - y) / (double)Math.Abs(step)) * Math.Sign(step);
                    for (int x = 0; x < w; x++)
                        if (glyph[x, y]) canvas.Set(x + shift, y);
                }
                return new StepOutcome(canvas.ToGlyph(), canvas.Outside, 0, []);
            }
            case "invert": return new StepOutcome(glyph.Inverted(), 0, count, []);
            case "align":
            {
                if (ink is not { } a) return Same(glyph);
                int margin = Numbers[0];
                int x0 = Words[0] switch
                {
                    "left" => margin,
                    "right" => w - margin - a.Width,
                    "center" => (w - a.Width) / 2,
                    _ => a.X,
                };
                int y0 = Words[1] switch
                {
                    "top" => margin,
                    "bottom" => h - margin - a.Height,
                    "middle" => (h - a.Height) / 2,
                    "baseline" => baseline - a.Height - margin,
                    _ => a.Y,
                };
                return Moved(glyph, x0 - a.X, y0 - a.Y);
            }
            case "baseline":
                return ink is { } b ? Moved(glyph, 0, baseline - 1 + Numbers[0] - b.Bottom) : Same(glyph);
            case "crop": return Erased(glyph, Bitmaps.KeepRect(glyph, Numbers[0], Numbers[1], Numbers[2], Numbers[3]), count);
            case "clear": return Erased(glyph, Bitmaps.ClearRect(glyph, Numbers[0], Numbers[1], Numbers[2], Numbers[3]), count);
            case "keep-rows": return Erased(glyph, Bitmaps.KeepRows(glyph, Numbers[0], Numbers[1]), count);
            case "clear-rows": return Erased(glyph, Bitmaps.ClearRows(glyph, Numbers[0], Numbers[1]), count);
            case "delete-row":
                RequireRow(Numbers[0], h);
                return Erased(glyph, Bitmaps.DeleteRow(glyph, Numbers[0]), count);
            case "insert-row":
            {
                RequireRow(Numbers[0], h);
                (TvfGlyph made, int lost) = Bitmaps.InsertRow(glyph, Numbers[0]);
                return new StepOutcome(made, lost, 0, []);
            }
            case "elide":
            {
                IReadOnlyList<int> rows = Bitmaps.ElidableRows(glyph, Numbers[0]);
                if (rows.Count < Numbers[0])
                    throw new GlyphOperationException("no-room",
                        $"The glyph has {rows.Count} repeated row(s); elide:{Numbers[0]} would change its strokes. Edit it, or remove rows explicitly with delete-row.");
                TvfGlyph made = glyph;
                foreach (int row in rows) made = Bitmaps.DeleteRow(made, row);
                return new StepOutcome(made, 0, 0, [$"rows {string.Join(", ", rows)} removed from runs of identical rows"]);
            }
            case "thicken-h" or "thicken-v":
            {
                bool horizontal = Name == "thicken-h";
                int direction = Words[0] switch { "right" or "down" => 1, "left" or "up" => -1, _ => 0 };
                (TvfGlyph made, int clipped) = Morphology.Dilate(glyph, StructuringElement.Line(horizontal, Numbers[0], direction));
                return Shaped(glyph, made, clipped, 0);
            }
            case "dilate":
            {
                (TvfGlyph made, int clipped) = Morphology.Dilate(glyph, StructuringElement.Named(Words[0])!, Numbers[0]);
                return Shaped(glyph, made, clipped, 0);
            }
            case "erode":
            {
                TvfGlyph made = Morphology.Erode(glyph, StructuringElement.Named(Words[0])!, Numbers[0], Words[1] == "extend");
                return Shaped(glyph, made, 0, count - Bitmaps.Count(made));
            }
            default: // outline
            {
                StructuringElement element = StructuringElement.Named(Words[1])!;
                if (Words[0] == "inner")
                {
                    TvfGlyph made = Morphology.InnerOutline(glyph, element);
                    return Shaped(glyph, made, 0, count - Bitmaps.Count(made));
                }
                (TvfGlyph ring, int clipped) = Morphology.OuterOutline(glyph, element);
                return Shaped(glyph, ring, clipped, count);
            }
        }
    }

    private static StepOutcome Same(TvfGlyph glyph) => new(glyph, 0, 0, []);

    private static StepOutcome Moved(TvfGlyph glyph, int dx, int dy)
    {
        var canvas = new Canvas(glyph.Width, glyph.Height);
        canvas.Stamp(glyph, dx, dy);
        return new StepOutcome(canvas.ToGlyph(), canvas.Outside, 0, []);
    }

    private static StepOutcome Erased(TvfGlyph before, TvfGlyph after, int count) =>
        new(after, 0, count - Bitmaps.Count(after), []);

    private static StepOutcome Shaped(TvfGlyph before, TvfGlyph after, int clipped, int removed) =>
        new(after, clipped, removed, [.. Topology.Of(before, after).Changes()]);

    private static void RequireRow(int row, int height)
    {
        if (row >= height) throw new GlyphOperationException("invalid-operation", $"Row {row} is outside the cell (rows 0-{height - 1}).");
    }

    // Turn the ink box about its own center. Centers are compared doubled, so that half pixels stay integers; an odd
    // difference rounds toward the top left, the same way every time.
    private static StepOutcome Rotate(TvfGlyph glyph, InkBox box, int degrees)
    {
        bool quarter = degrees != 180;
        int rw = quarter ? box.Height : box.Width, rh = quarter ? box.Width : box.Height;
        int x0 = FloorHalf(2 * box.X + box.Width - 1 - (rw - 1)), y0 = FloorHalf(2 * box.Y + box.Height - 1 - (rh - 1));
        var canvas = new Canvas(glyph.Width, glyph.Height);
        for (int y = 0; y < rh; y++)
            for (int x = 0; x < rw; x++)
            {
                (int sx, int sy) = degrees switch
                {
                    90 => (y, box.Height - 1 - x),
                    270 => (box.Width - 1 - y, x),
                    _ => (box.Width - 1 - x, box.Height - 1 - y),
                };
                if (glyph[box.X + sx, box.Y + sy]) canvas.Set(x0 + x, y0 + y);
            }
        List<string> notes = quarter && glyph.Width != glyph.Height
            ? [$"the {box.Width}x{box.Height} ink box became {rw}x{rh} in a {glyph.Width}x{glyph.Height} cell; pixels are square and nothing was stretched"]
            : [];
        return new StepOutcome(canvas.ToGlyph(), canvas.Outside, 0, notes);
    }

    private static StepOutcome Resample(TvfGlyph glyph, InkBox box, int width, int height, string anchor)
    {
        if (width > TvfFormat.MaxSide || height > TvfFormat.MaxSide)
            throw new GlyphOperationException("clipping", $"The result would be {width}x{height} pixels, larger than any cell.");
        int x0 = FloorHalf(2 * box.X + box.Width - 1 - (width - 1));
        int y0 = anchor switch
        {
            "top" => box.Y,
            "center" => FloorHalf(2 * box.Y + box.Height - 1 - (height - 1)),
            _ => box.Bottom - height + 1,
        };
        var canvas = new Canvas(glyph.Width, glyph.Height);
        var sampled = new bool[box.Width * box.Height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                // Nearest neighbor by integers: the source pixel whose span holds this pixel's left/top edge.
                int sx = x * box.Width / width, sy = y * box.Height / height;
                sampled[sy * box.Width + sx] = true;
                if (glyph[box.X + sx, box.Y + sy]) canvas.Set(x0 + x, y0 + y);
            }
        int dropped = 0;
        for (int y = 0; y < box.Height; y++)
            for (int x = 0; x < box.Width; x++)
                if (!sampled[y * box.Width + x] && glyph[box.X + x, box.Y + y]) dropped++;
        List<string> notes = dropped > 0 ? [$"{dropped} ink pixel(s) of the source were not sampled; strokes may be lost"] : [];
        TvfGlyph made = canvas.ToGlyph();
        notes.AddRange(Topology.Of(glyph, made).Changes());
        return new StepOutcome(made, canvas.Outside, dropped, notes);
    }

    private static int FloorHalf(int doubled) => (int)Math.Floor(doubled / 2.0);
}

/// <summary>
/// Transformations applied to glyphs of a font, and the cell changes that only a whole font can make. A multi-glyph
/// operation is all or nothing: if one glyph is refused, none changes.
/// </summary>
internal static class GlyphTransforms
{
    /// <summary>The steps applied in order to one glyph, with the totals and notes of every step.</summary>
    public static StepOutcome Run(TvfGlyph glyph, int baseline, IReadOnlyList<GlyphTransform> steps)
    {
        int clipped = 0, removed = 0;
        var notes = new List<string>();
        TvfGlyph current = glyph;
        foreach (GlyphTransform step in steps)
        {
            StepOutcome outcome = step.Apply(current, baseline);
            clipped += outcome.Clipped;
            removed += outcome.Removed;
            notes.AddRange(outcome.Notes.Select(n => $"{step.Text}: {n}"));
            if (outcome.Clipped > 0) notes.Add($"{step.Text}: {outcome.Clipped} pixel(s) left the cell");
            current = outcome.Glyph;
        }
        return new StepOutcome(current, clipped, removed, notes);
    }

    /// <summary>
    /// The steps applied to each of <paramref name="ids"/>, in place, as one operation. Under
    /// <see cref="OverflowPolicy.Reject"/> a glyph that would lose ink outside the cell stops the whole operation.
    /// </summary>
    /// <exception cref="GlyphOperationException">A glyph is missing, or would be clipped under Reject.</exception>
    public static OperationResult Apply(TvfFont font, IReadOnlyList<int> ids, IReadOnlyList<GlyphTransform> steps, OverflowPolicy overflow)
    {
        if (steps.Count == 0) throw new GlyphOperationException("invalid-operation", "No operation was given.");
        var work = new FontWork(font);
        var refused = new List<string>();
        var parameters = new Dictionary<string, string> { ["steps"] = string.Join(" ", steps.Select(s => s.Text)), ["overflow"] = Name(overflow) };
        foreach (int id in ids.Distinct().Order())
        {
            TvfGlyph glyph = font.Glyphs.GetValueOrDefault(id) ?? throw new GlyphOperationException("missing-source", $"Glyph {id} does not exist.");
            StepOutcome outcome = Run(glyph, font.Baseline, steps);
            if (outcome.Clipped > 0 && overflow == OverflowPolicy.Reject)
            {
                refused.Add($"glyph {id} ({outcome.Clipped} px)");
                continue;
            }
            foreach (string note in outcome.Notes) work.Note(outcome.Clipped > 0 && note.Contains("left the cell") ? "clipped" : "note", FontWork.Id(id), note);
            work.Replace(id, outcome.Glyph, Construction.Of("transformed", "transform", parameters,
                [new ConstructionSource(FontSet.DocumentName, id, Scalars(font, id).Select(s => (int?)s).FirstOrDefault())]),
                outcome.Clipped, outcome.Removed);
        }
        if (refused.Count > 0)
            throw new GlyphOperationException("clipping",
                $"Ink would leave the cell of {refused.Count} glyph(s): {string.Join(", ", refused.Take(8))}{(refused.Count > 8 ? ", ..." : "")}. "
                + "Nothing was changed. Choose other steps, or allow clipping explicitly.");
        return work.Result();
    }

    /// <summary>
    /// A structural cell change: <paramref name="left"/>, <paramref name="top"/>, <paramref name="right"/> and
    /// <paramref name="bottom"/> pixels added (negative: removed) at each edge, with the baseline moving with the top.
    /// Every glyph moves by (left, top). The only way glyph operations change a cell: one glyph never gets a size of
    /// its own.
    /// </summary>
    /// <exception cref="GlyphOperationException">An impossible cell, or ink cut off under Reject.</exception>
    public static OperationResult PadCell(TvfFont font, int left, int top, int right, int bottom, OverflowPolicy overflow)
    {
        int width = font.Width + left + right, height = font.Height + top + bottom, baseline = font.Baseline + top;
        if (width is < 1 or > TvfFormat.MaxSide || height is < 1 or > TvfFormat.MaxSide)
            throw new GlyphOperationException("incompatible-geometry", $"The cell would be {width}x{height}; a cell is 1-{TvfFormat.MaxSide} on each side.");
        if (baseline < 1 || baseline > height)
            throw new GlyphOperationException("incompatible-geometry", $"The baseline would be at {baseline}, outside 1-{height}.");
        var glyphs = new Dictionary<int, TvfGlyph>();
        var lost = new List<string>();
        int clippedTotal = 0;
        foreach ((int id, TvfGlyph glyph) in font.Glyphs)
        {
            var canvas = new Canvas(width, height);
            canvas.Stamp(glyph, left, top);
            if (canvas.Outside > 0) lost.Add($"glyph {id} ({canvas.Outside} px)");
            clippedTotal += canvas.Outside;
            glyphs[id] = canvas.ToGlyph();
        }
        if (lost.Count > 0 && overflow == OverflowPolicy.Reject)
            throw new GlyphOperationException("clipping",
                $"The smaller cell would cut ink from {lost.Count} glyph(s): {string.Join(", ", lost.Take(8))}{(lost.Count > 8 ? ", ..." : "")}. Nothing was changed.");
        TvfFont next;
        try
        {
            next = FontBuilding.Create(width, height, baseline, font.Metadata, glyphs, font.Unicode, font.LegacyMaps.Values,
                font.SourceWidth, font.SourceHeight);
        }
        catch (TvfException ex) { throw new GlyphOperationException("incompatible-geometry", ex.Message); }
        var findings = new List<OperationFinding>
        {
            new("cell-changed", "", $"Cell {font.Width}x{font.Height} baseline {font.Baseline} -> {width}x{height} baseline {baseline}."),
        };
        if (clippedTotal > 0) findings.Add(new OperationFinding("clipped", "", $"{clippedTotal} pixel(s) were cut from {lost.Count} glyph(s), as clipping was allowed."));
        var changed = font.Glyphs.Select(g => new GlyphChange(g.Key, g.Value, next.Glyphs[g.Key], 0, 0)).ToList();
        return new OperationResult(font, next, changed, [], [], findings, new SortedDictionary<int, Construction>());
    }

    public static string Name(OverflowPolicy policy) => policy == OverflowPolicy.Clip ? "clip" : "reject";

    public static OverflowPolicy ParseOverflow(string? text) => text switch
    {
        null or "reject" => OverflowPolicy.Reject,
        "clip" => OverflowPolicy.Clip,
        _ => throw new GlyphOperationException("invalid-operation", $"The overflow policy is reject or clip, not '{text}'."),
    };

    private static IEnumerable<int> Scalars(TvfFont font, int id) => font.Unicode.Where(e => e.Value == id).Select(e => e.Key);
}
