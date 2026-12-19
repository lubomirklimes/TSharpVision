using System.Collections.Immutable;

namespace TSharpVision.Tvf;

/// <summary>
/// A bitmap font of the TVF format: glyphs of one cell size, a Unicode map and legacy maps. A font is immutable and always
/// valid, so it can always be saved. <see cref="Load(string)"/> reads one, <see cref="TvfFontBuilder"/> makes one. It is
/// data only: what draws it, and in which size, is the matter of a driver or an application.
/// </summary>
public sealed class TvfFont
{
    internal TvfFont(int width, int height, int baseline, TvfMetadata metadata, int sourceWidth, int sourceHeight,
        ImmutableSortedDictionary<int, TvfGlyph> glyphs, ImmutableSortedDictionary<int, int> unicode,
        ImmutableSortedDictionary<string, TvfLegacyMap> legacyMaps)
    {
        Width = width;
        Height = height;
        Baseline = baseline;
        Metadata = metadata;
        SourceWidth = sourceWidth;
        SourceHeight = sourceHeight;
        GlyphTable = glyphs;
        UnicodeTable = unicode;
        LegacyMapTable = legacyMaps;
    }

    /// <summary>The width of every glyph in pixels, 1-64.</summary>
    public int Width { get; }

    /// <summary>The height of every glyph in pixels, 1-64.</summary>
    public int Height { get; }

    /// <summary>The number of rows above the baseline, from 1 to <see cref="Height"/>.</summary>
    public int Baseline { get; }

    /// <summary>Name, description, source and attribution.</summary>
    public TvfMetadata Metadata { get; }

    /// <summary>The glyph width of the font this one was imported from. 0: unknown.</summary>
    public int SourceWidth { get; }

    /// <summary>The glyph height of the font this one was imported from. 0: unknown.</summary>
    public int SourceHeight { get; }

    /// <summary>The glyphs by their ID, in ascending order. An ID says nothing about a character.</summary>
    public IReadOnlyDictionary<int, TvfGlyph> Glyphs => GlyphTable;

    /// <summary>
    /// The glyph ID of each mapped character (a Unicode scalar value), in ascending order. A character that is not here is
    /// missing from the font, which is not the same as one with a blank glyph.
    /// </summary>
    public IReadOnlyDictionary<int, int> Unicode => UnicodeTable;

    /// <summary>The legacy maps by name.</summary>
    public IReadOnlyDictionary<string, TvfLegacyMap> LegacyMaps => LegacyMapTable;

    internal ImmutableSortedDictionary<int, TvfGlyph> GlyphTable { get; }

    internal ImmutableSortedDictionary<int, int> UnicodeTable { get; }

    internal ImmutableSortedDictionary<string, TvfLegacyMap> LegacyMapTable { get; }

    /// <summary>
    /// The glyph of a character, or null when the font has none for it. A mapped blank glyph is not null
    /// (<see cref="TvfGlyph.IsBlank"/>).
    /// </summary>
    /// <param name="scalar">A Unicode scalar value, such as <c>'A'</c> or <c>rune.Value</c>.</param>
    public TvfGlyph? GetGlyph(int scalar) => UnicodeTable.TryGetValue(scalar, out int id) ? GlyphTable[id] : null;

    /// <summary>
    /// The glyph of a code in a legacy map, with ink and paper exchanged where the map says so. Null when the font has no
    /// such map or the code has no glyph.
    /// </summary>
    public TvfGlyph? GetLegacyGlyph(string mapName, int code)
    {
        if (!LegacyMapTable.TryGetValue(mapName, out TvfLegacyMap? map) || !map.TryResolve(code, out int id, out bool inverse)) return null;
        TvfGlyph glyph = GlyphTable[id];
        return inverse ? glyph.Inverted() : glyph;
    }

    /// <summary>Reads a font from a file.</summary>
    /// <exception cref="TvfException">The content is no valid TVF, or larger than the format allows.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The file may not be read.</exception>
    public static TvfFont Load(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.CanSeek && stream.Length > TvfFormat.MaxFileBytes) throw TvfReader.TooLarge();
        return Load(stream);
    }

    /// <summary>
    /// Reads a font from a stream, from its position to its end. The stream need not be seekable and stays open. Reading
    /// ends soon after the largest size of the format.
    /// </summary>
    /// <exception cref="TvfException">The content is no valid TVF, or larger than the format allows.</exception>
    public static TvfFont Load(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var content = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int count;
        while ((count = stream.Read(buffer)) > 0)
        {
            if (content.Length + count > TvfFormat.MaxFileBytes) throw TvfReader.TooLarge();
            content.Write(buffer, 0, count);
        }
        return Load(content.GetBuffer().AsSpan(0, (int)content.Length));
    }

    /// <summary>Reads a font from the bytes of a whole file. They are copied.</summary>
    /// <exception cref="TvfException">The bytes are no valid TVF.</exception>
    public static TvfFont Load(ReadOnlySpan<byte> file) => TvfReader.Read(file);

    /// <summary>
    /// Writes the font to a file. It is written whole to a temporary file in the same folder, which then takes the place
    /// of an existing file: after an error, such as a full disk, that file is as it was. In the rare case that Windows fails
    /// between the two, the new one is there.
    /// </summary>
    /// <remarks>
    /// The folder must allow a new file. A replaced file keeps its permissions, and a symbolic link stays one: the file it
    /// leads to is replaced. Another hard link to the file keeps the old content. On Windows a file that another program has
    /// open cannot be replaced, unless that program allows deleting it. The path must name an ordinary file, not a device; use
    /// <see cref="Save(Stream)"/> for anything else.
    /// </remarks>
    /// <exception cref="IOException">The file cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The file may not be written.</exception>
    public void Save(string path) => TvfFile.Write(path, ToArray());

    /// <summary>Writes the font to a stream, which stays open.</summary>
    public void Save(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        stream.Write(ToArray());
    }

    /// <summary>
    /// The bytes of the font's file. A font has one encoding only: the same font gives the same bytes, and a loaded file its
    /// own.
    /// </summary>
    public byte[] ToArray() => TvfWriter.Write(this);

    /// <summary>A builder that starts with everything this font has. This font does not change.</summary>
    public TvfFontBuilder ToBuilder() => new(this);
}
