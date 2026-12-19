using System.Text;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Editing;

/// <summary>One proposed accented glyph. It is not in the font until it is accepted.</summary>
/// <param name="Scalar">The accented letter.</param>
/// <param name="BaseId">The glyph it was made from, which stays as it is.</param>
/// <param name="Glyph">The candidate.</param>
/// <param name="IsSafe">No row of the letter was removed and the mark stands clear of it.</param>
/// <param name="Note">How it was made.</param>
internal sealed record DiacriticCandidate(int Scalar, int BaseId, TvfGlyph Glyph, bool IsSafe, string Note);

/// <summary>
/// The opt-in authoring command that proposes Czech letters from the font's own base letters. It is no part of
/// rendering, it never replaces a glyph or a mapping, and it proposes nothing for a letter that is already mapped.
/// </summary>
internal static class CzechDiacritics
{
    public const string Letters = "ÁČĎÉĚÍŇÓŘŠŤÚŮÝŽáčďéěíňóřšťúůýž";

    private const char Acute = '́', Caron = '̌', Ring = '̊', DotlessI = 'ı';

    // Largest first.
    private static readonly string[][] s_acute = [[".#", "#."], ["##"]];
    private static readonly string[][] s_caron = [["#.#", ".#."], ["#.#"]];
    private static readonly string[][] s_ring = [[".#.", "#.#", ".#."], ["##", "##"], ["##"]];

    public static IReadOnlyList<DiacriticCandidate> Propose(TvfFont font)
    {
        var proposed = new List<DiacriticCandidate>();
        foreach (char letter in Letters)
        {
            if (font.Unicode.ContainsKey(letter)) continue; // what is there is never replaced
            string parts = letter.ToString().Normalize(NormalizationForm.FormD);
            char plain = parts[0], mark = parts[1];
            bool dotless = plain == 'i' && font.Unicode.ContainsKey(DotlessI);
            if (!font.Unicode.TryGetValue(dotless ? DotlessI : plain, out int id)) continue;
            TvfGlyph body = font.Glyphs[id];
            if (body.IsBlank) continue;

            string? removedDot = null;
            if (plain == 'i' && !dotless)
            {
                if (WithoutDot(body) is { } bare) body = bare;
                else removedDot = "The dot of the i could not be told apart; ";
            }
            DiacriticCandidate candidate = letter is 'ď' or 'ť'
                ? Beside(letter, id, body)
                : Above(font, letter, id, body, mark);
            if (removedDot != null) candidate = candidate with { IsSafe = false, Note = removedDot + candidate.Note };
            proposed.Add(candidate);
        }
        return proposed;
    }

    /// <summary>The accepted candidates as new glyphs with their mappings, in one step.</summary>
    public static TvfFont Accept(TvfFont font, IEnumerable<DiacriticCandidate> accepted)
    {
        TvfFont next = font;
        foreach (DiacriticCandidate candidate in accepted)
        {
            if (next.Unicode.ContainsKey(candidate.Scalar)) continue;
            (next, int id) = FontEdits.Add(next, candidate.Glyph);
            next = FontEdits.MapScalar(next, candidate.Scalar, id);
        }
        return next;
    }

    private static TvfGlyph? WithoutDot(TvfGlyph glyph)
    {
        if (glyph.InkRows() is not { } ink) return null;
        int dotEnd = ink.Top;
        while (dotEnd < ink.Bottom && !IsEmptyRow(glyph, dotEnd)) dotEnd++;
        bool separate = dotEnd < ink.Bottom && (dotEnd - ink.Top) * 2 < ink.Bottom - dotEnd + 1;
        return separate ? TvfGlyph.Create(glyph.Width, glyph.Height, (x, y) => y >= dotEnd && glyph[x, y]) : null;
    }

    // Lowercase d and t take their caron as a small stroke at the upper right.
    private static DiacriticCandidate Beside(int scalar, int id, TvfGlyph body)
    {
        (int top, int bottom) = body.InkRows()!.Value;
        int rows = Math.Max(2, (bottom - top + 1) / 4);
        int rightOfTop = -1;
        for (int y = top; y < top + rows; y++)
            for (int x = 0; x < body.Width; x++)
                if (body[x, y]) rightOfTop = Math.Max(rightOfTop, x);
        int column = rightOfTop + 2;
        bool clear = column < body.Width;
        if (!clear) column = body.Width - 1;
        TvfGlyph made = TvfGlyph.Create(body.Width, body.Height,
            (x, y) => body[x, y] || (x == column && y >= top && y < top + rows));
        if (made.Equals(body))
            return new DiacriticCandidate(scalar, id, made, false, "No free column for the caron; edit this candidate.");
        return new DiacriticCandidate(scalar, id, made, clear,
            clear ? "Caron as a stroke at the right." : "The caron touches the letter; check it.");
    }

    private static DiacriticCandidate Above(TvfFont font, int scalar, int id, TvfGlyph body, char mark)
    {
        var shapes = new List<bool[][]>();
        if (OwnMark(font, mark) is { } own) shapes.Add(own);
        string[][] drawn = mark switch { Acute => s_acute, Caron => s_caron, _ => s_ring };
        int scale = Math.Max(1, body.Height / 20);
        shapes.AddRange(drawn.Select(shape => Scaled(shape, scale)).Where(shape => shape[0].Length <= body.Width));
        if (shapes.Count == 0) shapes.Add([[true]]);

        (int top, int bottom) = body.InkRows()!.Value;
        // A letter may move down only into free rows above the baseline, or below it when it already descends.
        int floor = bottom < font.Baseline ? font.Baseline - 1 : body.Height - 1;
        int movable = Math.Max(0, floor - bottom);
        List<int> repeated = [];
        for (int y = top + 1; y <= bottom; y++)
            if (SameRows(body, y, y - 1)) repeated.Add(y);

        // The largest mark that stands clear: over a free row, or in the last one where the letter has a hole, as
        // the ring in a capital U does.
        foreach (bool[][] shape in shapes)
        {
            foreach (int gap in (int[])[1, 0])
            {
                int moved = Math.Max(0, shape.Length + gap - top);
                if (moved > movable) continue;
                if (gap == 0 && Touches(body, shape)) continue;
                return new DiacriticCandidate(scalar, id, Compose(body, shape, gap, moved, []), true,
                    moved > 0 ? $"The letter moved down {moved} row(s)." : "The mark fits in free rows.");
            }
        }

        foreach ((int gap, bool remove) in new[] { (1, true), (0, false), (0, true) })
        {
            foreach (bool[][] shape in shapes)
            {
                int deficit = Math.Max(0, shape.Length + gap - top);
                int moved = Math.Min(deficit, movable), cut = deficit - moved;
                if (cut > (remove ? repeated.Count : 0)) continue;
                string note = cut > 0 ? $"{cut} repeated row(s) of the letter removed; check it."
                    : "The mark touches the letter; check it.";
                return new DiacriticCandidate(scalar, id, Compose(body, shape, gap, moved, repeated.Take(cut).ToArray()),
                    false, note);
            }
        }

        bool[][] smallest = shapes[^1];
        int missing = Math.Max(0, smallest.Length - top);
        int shift = Math.Min(missing, movable);
        int remove2 = Math.Min(missing - shift, bottom - top);
        int from = top + Math.Max(1, (bottom - top + 1 - remove2) / 2);
        return new DiacriticCandidate(scalar, id, Compose(body, smallest, 0, shift, Enumerable.Range(from, remove2).ToArray()),
            false, "No room for a mark: the letter was shortened. Edit this candidate.");
    }

    private static TvfGlyph Compose(TvfGlyph body, bool[][] mark, int gap, int moved, int[] removed)
    {
        int width = body.Width, height = body.Height;
        (int top, int bottom) = body.InkRows()!.Value;
        int left = width, right = -1;
        for (int y = top; y <= bottom; y++)
            for (int x = 0; x < width; x++)
                if (body[x, y]) (left, right) = (Math.Min(left, x), Math.Max(right, x));

        var pixels = new bool[width * height];
        int target = bottom + moved, newTop = target;
        for (int y = bottom; y >= top; y--)
        {
            if (removed.Contains(y)) continue;
            if ((uint)target < (uint)height)
            {
                for (int x = 0; x < width; x++) pixels[target * width + x] = body[x, y];
                newTop = target;
            }
            target--;
        }
        int markWidth = mark[0].Length;
        int markLeft = MarkLeft(left, right, markWidth, width);
        int markTop = Math.Max(0, newTop - gap - mark.Length);
        for (int y = 0; y < mark.Length && markTop + y < height; y++)
            for (int x = 0; x < markWidth && markLeft + x < width; x++)
                if (mark[y][x]) pixels[(markTop + y) * width + markLeft + x] = true;
        return TvfGlyph.Create(width, height, (x, y) => pixels[y * width + x]);
    }

    // An odd pixel leans right, as the acute does.
    private static int MarkLeft(int left, int right, int markWidth, int width) =>
        Math.Clamp((left + right + 2 - markWidth) / 2, 0, Math.Max(0, width - markWidth));

    // Whether a mark that sits straight on the letter would have a pixel beside one of the letter's, diagonals too.
    private static bool Touches(TvfGlyph body, bool[][] mark)
    {
        (int top, int bottom) = body.InkRows()!.Value;
        int left = body.Width, right = -1;
        for (int y = top; y <= bottom; y++)
            for (int x = 0; x < body.Width; x++)
                if (body[x, y]) (left, right) = (Math.Min(left, x), Math.Max(right, x));
        int markLeft = MarkLeft(left, right, mark[0].Length, body.Width);
        bool[] last = mark[^1];
        for (int x = 0; x < last.Length; x++)
            if (last[x] && (body[markLeft + x - 1, top] || body[markLeft + x, top] || body[markLeft + x + 1, top]))
                return true;
        return false;
    }

    // The font's own spacing or combining mark, cropped, when it is small enough to be one.
    private static bool[][]? OwnMark(TvfFont font, char mark)
    {
        char spacing = mark switch { Acute => '´', Caron => 'ˇ', Ring => '˚', _ => mark };
        TvfGlyph? glyph = font.GlyphForScalar(mark) ?? font.GlyphForScalar(spacing);
        if (glyph?.InkRows() is not { } ink || ink.Bottom - ink.Top + 1 > Math.Max(3, glyph.Height / 4)) return null;
        int[] columns = [.. Enumerable.Range(0, glyph.Width)
            .Where(x => Enumerable.Range(ink.Top, ink.Bottom - ink.Top + 1).Any(y => glyph[x, y]))];
        return [.. Enumerable.Range(ink.Top, ink.Bottom - ink.Top + 1)
            .Select(y => Enumerable.Range(columns[0], columns[^1] - columns[0] + 1).Select(x => glyph[x, y]).ToArray())];
    }

    private static bool[][] Scaled(string[] shape, int scale) =>
        [.. Enumerable.Range(0, shape.Length * scale).Select(y =>
            Enumerable.Range(0, shape[0].Length * scale).Select(x => shape[y / scale][x / scale] == '#').ToArray())];

    private static bool IsEmptyRow(TvfGlyph glyph, int y) => !glyph.Rows.Slice(y * glyph.RowBytes, glyph.RowBytes).ContainsAnyExcept((byte)0);

    private static bool SameRows(TvfGlyph glyph, int a, int b) =>
        glyph.Rows.Slice(a * glyph.RowBytes, glyph.RowBytes).SequenceEqual(glyph.Rows.Slice(b * glyph.RowBytes, glyph.RowBytes));
}
