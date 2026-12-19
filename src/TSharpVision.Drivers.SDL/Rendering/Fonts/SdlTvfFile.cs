using TSharpVision.Tvf;

namespace TSharpVision.Drivers.SDL.Rendering.Fonts;

/// <summary>Reads the bytes of a TVF file before they are parsed: the themes hash them, compare them and keep them in memory.</summary>
internal static class SdlTvfFile
{
    /// <summary>A file's content, never more than the format's largest.</summary>
    /// <exception cref="TvfException">Unreadable or too large.</exception>
    public static byte[] ReadBytes(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > TvfFormat.MaxFileBytes)
                throw new TvfException($"the file is larger than {TvfFormat.MaxFileBytes >> 20} MiB");
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            return bytes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new TvfException($"the file could not be read ({ex.Message})", ex);
        }
    }
}
