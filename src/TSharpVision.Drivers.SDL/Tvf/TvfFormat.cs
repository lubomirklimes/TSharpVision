using System.Text;

namespace TSharpVision.Tvf;

/// <summary>A font that is no valid TVF, with the reason. The message names no path.</summary>
internal sealed class TvfException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The constants and rules of TVF version 1, shared by reader and writer. See docs/tvf-format.md.</summary>
internal static class TvfFormat
{
    public const string Extension = ".tvf";
    public const int Version = 1;
    public const int HeaderSize = 48;
    public const int CrcOffset = 12;
    public const int MaxSide = 64;
    public const int MaxGlyphs = 65536;
    public const int MaxGlyphId = 0xFFFFFF;
    public const int MaxUnicodeEntries = 131072;
    public const int MaxMaps = 16;
    public const int MaxMapName = 32;
    public const int MaxFileBytes = 16 * 1024 * 1024;

    public static ReadOnlySpan<byte> Magic => "TVF\x1A"u8;

    public static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static readonly (string Name, int MaxBytes)[] Strings =
        [("family", 256), ("description", 4096), ("source", 4096), ("attribution", 1024)];

    private static readonly uint[] s_crcTable = BuildCrcTable();

    public static bool IsTvfPath(string path) => path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

    public static bool IsScalar(long value) => value is >= 0 and <= 0x10FFFF and not (>= 0xD800 and <= 0xDFFF);

    public static string? MapNameError(string name)
    {
        bool valid = name.Length is >= 1 and <= MaxMapName && char.IsAsciiLetterOrDigit(name[0])
            && name.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '-' or '.');
        return valid ? null : $"a map name has 1-{MaxMapName} characters a-z, 0-9, '-' and '.', starting with a letter or digit";
    }

    public static string? StringError(int index, string value)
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
    public static uint Crc(ReadOnlySpan<byte> file)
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
