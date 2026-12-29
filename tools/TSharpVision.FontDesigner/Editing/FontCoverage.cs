using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Editing;

/// <summary>A repertoire file that cannot be used: the line and the reason.</summary>
internal sealed class RepertoireException(string file, int line, string problem)
    : Exception(line > 0 ? $"{file}, line {line}: {problem}" : $"{file}: {problem}");

/// <summary>
/// The characters a font is required to have, from a repertoire file. Nothing here knows a platform or a character
/// set: a repertoire is a list of Unicode scalars, some of which are expected without ink.
/// </summary>
/// <param name="Scalars">Every required scalar, ascending.</param>
/// <param name="Blank">The required scalars whose glyph is expected without ink.</param>
/// <param name="Duplicates">Scalars that the file names more than once; each is required once.</param>
internal sealed record Repertoire(ImmutableSortedSet<int> Scalars, ImmutableSortedSet<int> Blank, int Duplicates)
{
    public const int MaxFileBytes = 1024 * 1024;
    public const int MaxScalars = 0x110000;

    /// <summary>Whether a scalar's glyph is expected blank: listed as such, or white space.</summary>
    public bool ExpectsBlank(int scalar) => Blank.Contains(scalar) || Rune.IsWhiteSpace(new Rune(scalar));

    /// <exception cref="RepertoireException">Unreadable or invalid.</exception>
    public static Repertoire ReadFile(string path)
    {
        string name = Path.GetFileName(path);
        byte[] bytes;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > MaxFileBytes) throw new RepertoireException(name, 0, "the file is larger than 1 MiB");
            bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new RepertoireException(name, 0, $"the file cannot be read ({ex.Message})");
        }
        string text;
        try
        {
            ReadOnlySpan<byte> span = bytes;
            if (span.StartsWith("\uFEFF"u8)) span = span[3..];
            text = FontBuilding.StrictUtf8.GetString(span);
        }
        catch (DecoderFallbackException) { throw new RepertoireException(name, 0, "the file is not valid UTF-8"); }
        return Parse(text, name);
    }

    /// <summary>
    /// The text format: one item per line or several separated by white space or commas. <c>U+0041</c> is a scalar,
    /// <c>U+0041-U+005A</c> or <c>U+0041..U+005A</c> a range. <c>chars: ÁÉ</c> requires each character after the colon
    /// (white space on that line is ignored). <c>blank: U+0020</c> requires scalars whose glyph is expected without
    /// ink. <c>#</c> starts a comment, except on a <c>chars:</c> line.
    /// </summary>
    /// <exception cref="RepertoireException">Invalid.</exception>
    public static Repertoire Parse(string text, string file)
    {
        var scalars = ImmutableSortedSet.CreateBuilder<int>();
        var blank = ImmutableSortedSet.CreateBuilder<int>();
        int duplicates = 0;
        string[] lines = text.Split('\n');
        for (int index = 0; index < lines.Length; index++)
        {
            int number = index + 1;
            string line = lines[index].TrimEnd('\r');
            string trimmed = line.TrimStart();
            if (trimmed.StartsWith("chars:", StringComparison.Ordinal))
            {
                string literal = trimmed["chars:".Length..];
                for (int at = 0; at < literal.Length;)
                {
                    if (Rune.DecodeFromUtf16(literal.AsSpan(at), out Rune rune, out int used) != System.Buffers.OperationStatus.Done)
                        throw new RepertoireException(file, number, "a chars: line has a lone surrogate");
                    at += used;
                    if (Rune.IsWhiteSpace(rune)) continue;
                    if (Rune.IsControl(rune)) throw new RepertoireException(file, number, $"U+{rune.Value:X4} is a control character");
                    Add(rune.Value, false);
                }
                continue;
            }

            bool isBlank = false;
            int hash = trimmed.IndexOf('#');
            string body = hash >= 0 ? trimmed[..hash] : trimmed;
            if (body.StartsWith("blank:", StringComparison.Ordinal))
            {
                isBlank = true;
                body = body["blank:".Length..];
            }
            else if (body.Contains(':'))
            {
                throw new RepertoireException(file, number, $"'{body.Trim()}' is not an item; the directives are chars: and blank:");
            }
            foreach (string token in body.Split([' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries))
            {
                (int first, int last) = Range(token, number);
                if ((long)scalars.Count + (last - first) >= MaxScalars) throw new RepertoireException(file, number, "too many scalars");
                for (int scalar = first; scalar <= last; scalar++)
                    if (Rune.IsValid(scalar))
                        Add(scalar, isBlank);
            }
        }
        return new Repertoire(scalars.ToImmutable(), blank.ToImmutable(), duplicates);

        void Add(int scalar, bool expectedBlank)
        {
            if (!scalars.Add(scalar)) duplicates++;
            if (expectedBlank) blank.Add(scalar);
        }

        (int, int) Range(string token, int line)
        {
            string[] ends = token.Contains("..", StringComparison.Ordinal)
                ? token.Split("..", StringSplitOptions.None)
                : token.Split('-');
            if (ends.Length is < 1 or > 2) throw new RepertoireException(file, line, $"'{token}' is not a scalar or a range");
            int first = Scalar(ends[0], token, line, requirePrefix: true);
            int last = ends.Length == 2 ? Scalar(ends[1], token, line, requirePrefix: false) : first;
            if (last < first) throw new RepertoireException(file, line, $"'{token}' ends before it starts");
            if (ends.Length == 1 && !Rune.IsValid(first))
                throw new RepertoireException(file, line, $"U+{first:X4} is a surrogate, not a Unicode scalar");
            return (first, last); // a range skips the surrogates inside it
        }

        int Scalar(string value, string token, int line, bool requirePrefix)
        {
            bool prefixed = value.StartsWith("U+", StringComparison.OrdinalIgnoreCase);
            if (!prefixed && requirePrefix)
                throw new RepertoireException(file, line, $"'{token}' is not a scalar such as U+0041; literal text goes on a chars: line");
            string hex = prefixed ? value[2..] : value;
            if (hex.Length is < 1 or > 6
                || !int.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int scalar)
                || scalar > 0x10FFFF)
                throw new RepertoireException(file, line, $"'{token}' is not a Unicode code point");
            return scalar;
        }
    }
}

/// <summary>How one required scalar is served.</summary>
internal enum CoverageState
{
    /// <summary>Mapped to a glyph of the expected kind: ink, or blank where blank is expected.</summary>
    Covered,
    /// <summary>Not in the Unicode map.</summary>
    Missing,
    /// <summary>Mapped to a glyph without ink, while ink is expected.</summary>
    BlankGlyph,
    /// <summary>Mapped to a glyph with ink, while blank is expected.</summary>
    UnexpectedInk,
    /// <summary>Mapped to the glyph of U+FFFD, which stands for a character the font does not have.</summary>
    Replacement,
}

/// <param name="Scalar">The required scalar.</param>
/// <param name="State">How it is served.</param>
/// <param name="GlyphId">Its glyph, when it is mapped.</param>
internal sealed record CoverageEntry(int Scalar, CoverageState State, int? GlyphId);

/// <summary>The structure of a font's mappings, in counts, and the entries that deserve a look.</summary>
internal sealed record MappingStatistics(
    int Glyphs, int BlankGlyphs, int UnicodeEntries, int MappedGlyphs, int Aliases, int UnmappedGlyphs, int UnreachableGlyphs,
    int LegacyMaps, int LegacyEntries, IReadOnlyList<int> AliasedGlyphs, IReadOnlyList<int> Unmapped, IReadOnlyList<int> Unreachable,
    IReadOnlyList<int> BlankMappedScalars, IReadOnlyList<int> ControlScalars, IReadOnlyList<int> Noncharacters)
{
    /// <summary>Counts and lists of a font. Every list is ascending.</summary>
    public static MappingStatistics Of(TvfFont font)
    {
        ILookup<int, int> names = font.Unicode.ToLookup(e => e.Value, e => e.Key);
        HashSet<int> inMaps = [.. font.LegacyMaps.Values.SelectMany(m => m.Entries.Values)];
        int[] unmapped = [.. font.Glyphs.Keys.Where(id => !names.Contains(id))];
        int[] aliased = [.. names.Where(g => g.Skip(1).Any()).Select(g => g.Key).Order()];
        return new MappingStatistics(
            Glyphs: font.Glyphs.Count,
            BlankGlyphs: font.Glyphs.Values.Count(g => g.IsBlank),
            UnicodeEntries: font.Unicode.Count,
            MappedGlyphs: names.Count,
            Aliases: font.Unicode.Count - names.Count,
            UnmappedGlyphs: unmapped.Length,
            UnreachableGlyphs: unmapped.Count(id => !inMaps.Contains(id)),
            LegacyMaps: font.LegacyMaps.Count,
            LegacyEntries: font.LegacyMaps.Values.Sum(m => m.Entries.Count),
            AliasedGlyphs: aliased,
            Unmapped: unmapped,
            Unreachable: [.. unmapped.Where(id => !inMaps.Contains(id))],
            BlankMappedScalars: [.. font.Unicode.Where(e => font.Glyphs[e.Value].IsBlank && !Rune.IsWhiteSpace(new Rune(e.Key))).Select(e => e.Key)],
            ControlScalars: [.. font.Unicode.Keys.Where(s => s is <= 0x1F or (>= 0x7F and <= 0x9F))],
            Noncharacters: [.. font.Unicode.Keys.Where(IsNoncharacter)]);
    }

    public static bool IsNoncharacter(int scalar) => scalar is >= 0xFDD0 and <= 0xFDEF || (scalar & 0xFFFE) == 0xFFFE;
}

/// <summary>A font measured against a repertoire. Structural only: it says what is mapped, not what looks right.</summary>
internal sealed record CoverageResult(Repertoire Repertoire, IReadOnlyList<CoverageEntry> Entries)
{
    public int Required => Entries.Count;

    public int Count(CoverageState state) => Entries.Count(e => e.State == state);

    public bool Complete => Entries.All(e => e.State == CoverageState.Covered);

    public IEnumerable<CoverageEntry> Problems => Entries.Where(e => e.State != CoverageState.Covered);

    /// <summary>Every required scalar, in ascending order.</summary>
    public static CoverageResult Analyze(TvfFont font, Repertoire repertoire)
    {
        int? replacement = font.Unicode.TryGetValue(0xFFFD, out int fffd) ? fffd : null;
        var entries = new List<CoverageEntry>(repertoire.Scalars.Count);
        foreach (int scalar in repertoire.Scalars)
        {
            if (!font.Unicode.TryGetValue(scalar, out int id))
            {
                entries.Add(new CoverageEntry(scalar, CoverageState.Missing, null));
                continue;
            }
            bool blank = font.Glyphs[id].IsBlank, expected = repertoire.ExpectsBlank(scalar);
            CoverageState state = scalar != 0xFFFD && id == replacement ? CoverageState.Replacement
                : blank == expected ? CoverageState.Covered
                : blank ? CoverageState.BlankGlyph
                : CoverageState.UnexpectedInk;
            entries.Add(new CoverageEntry(scalar, state, id));
        }
        return new CoverageResult(repertoire, entries);
    }

    public static string StateName(CoverageState state) => state switch
    {
        CoverageState.Covered => "covered",
        CoverageState.Missing => "missing",
        CoverageState.BlankGlyph => "blank-glyph",
        CoverageState.UnexpectedInk => "unexpected-ink",
        _ => "replacement",
    };
}
