using System.Text;

namespace TSharpVision.Tvf;

/// <summary>The name, the version and the limits of the TVF format (TSharpVision Font). See docs/tvf-format.md.</summary>
public static class TvfFormat
{
    /// <summary>The extension of a TVF file, with the dot.</summary>
    public const string Extension = ".tvf";

    /// <summary>The version that this library reads and writes.</summary>
    public const int Version = 1;

    /// <summary>The largest width and height of a glyph in pixels.</summary>
    public const int MaxSide = 64;

    /// <summary>The largest number of glyphs.</summary>
    public const int MaxGlyphs = 65536;

    /// <summary>The largest glyph ID.</summary>
    public const int MaxGlyphId = 0xFFFFFF;

    /// <summary>The largest number of entries in the Unicode map.</summary>
    public const int MaxUnicodeEntries = 131072;

    /// <summary>The largest number of legacy maps.</summary>
    public const int MaxLegacyMaps = 16;

    /// <summary>The largest length of the name of a legacy map.</summary>
    public const int MaxLegacyMapName = 32;

    /// <summary>The largest size of a file in bytes.</summary>
    public const int MaxFileBytes = 16 * 1024 * 1024;

    internal const int HeaderSize = 48;
    internal const int CrcOffset = 12;

    internal static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    internal static readonly (string Name, int MaxBytes)[] Strings =
        [("family", 256), ("description", 4096), ("source", 4096), ("attribution", 1024)];

    private static readonly uint[] s_crcTable = BuildCrcTable();

    internal static ReadOnlySpan<byte> Magic => "TVF\x1A"u8;

    /// <summary>Whether a file name ends in <c>.tvf</c>, in any case.</summary>
    public static bool IsTvfPath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether data starts as a TVF file of any version does. It can still be damaged or of a newer version.</summary>
    public static bool HasSignature(ReadOnlySpan<byte> data) => data.StartsWith(Magic);

    // ── The rules that reader, builder and metadata share ────────────────────
    // Each returns the reason, or null.

    internal static string? CellError(int width, int height, int baseline)
    {
        if (width is < 1 or > MaxSide || height is < 1 or > MaxSide)
            return $"a glyph size of {width}x{height} is outside 1-{MaxSide}";
        return baseline < 1 || baseline > height ? $"the baseline {baseline} is outside 1-{height}" : null;
    }

    internal static string? LegacyMapNameError(string name)
    {
        bool valid = name.Length is >= 1 and <= MaxLegacyMapName && char.IsAsciiLetterOrDigit(name[0])
            && name.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '-' or '.');
        return valid ? null : $"a map name has 1-{MaxLegacyMapName} characters a-z, 0-9, '-' and '.', starting with a letter or digit";
    }

    internal static string? StringError(int index, string value)
    {
        (string name, int max) = Strings[index];
        if (index == 0 && value.Length == 0) return "the family name is empty";
        if (value.StartsWith('\uFEFF')) return $"the {name} starts with a byte order mark";
        foreach (char c in value)
            if (char.IsControl(c) && !(index > 0 && c == '\n'))
                return $"the {name} has a control character";
        int bytes;
        try { bytes = StrictUtf8.GetByteCount(value); }
        catch (EncoderFallbackException) { return $"the {name} is not valid Unicode"; }
        return bytes > max ? $"the {name} is longer than {max} UTF-8 bytes" : null;
    }

    /// <summary>CRC-32 (zlib, PNG) of a whole file, its own field counted as zero.</summary>
    internal static uint Crc(ReadOnlySpan<byte> file)
    {
        uint crc = 0xFFFFFFFF;
        for (int i = 0; i < file.Length; i++)
        {
            byte value = i is >= CrcOffset and < CrcOffset + 4 ? (byte)0 : file[i];
            crc = s_crcTable[(crc ^ value) & 0xFF] ^ (crc >> 8);
        }
        return crc ^ 0xFFFFFFFF;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < table.Length; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }
}
