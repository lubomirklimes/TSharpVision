using System.Security.Cryptography;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.Tvf;

namespace TSharpVision.Drivers.SDL.Themes;

// The document's current state as an immutable theme for a preview. It is the evaluation that Save and the
// diagnostics use; nothing is parsed, merged or validated a second time, and nothing is written.
public sealed partial class StyledThemeDocument
{
    private const string MemoryFontPrefix = "memory-";

    // What fonts that the newest snapshot does not use may hold (a picker's candidates). A dropped one is read again.
    private const long MaxUnusedFontBytes = 32L << 20;

    // By path: the bytes last read there, their stamp and their identity, so that a drag does not read or hash a font
    // again for each step.
    private readonly Dictionary<string, (byte[] Bytes, long Length, DateTime Written, string Identity)> _fontContent =
        new(StringComparer.FromComparison(ThemeFolderSet.PathComparison));

    /// <summary>
    /// The theme as it is now, resolved exactly as <see cref="Save"/> and a reload would resolve it: unsaved edits,
    /// inherited values and imports that are not saved yet included. An open <see cref="BeginEdit"/> step counts, so a
    /// candidate can be taken before <see cref="CancelEdit"/>. The document, its history and the disk stay unchanged.
    /// </summary>
    /// <returns>An immutable snapshot, independent of later edits.</returns>
    /// <exception cref="StyledThemeDocumentException">
    /// The document has <see cref="Errors"/>, or a font it uses cannot be read.
    /// </exception>
    public StyledThemeSnapshot CreateSnapshot()
    {
        // A referenced file can change under the same name; its content is what a save and reload would show.
        if (ReferencedFiles(_state).Any(file => !_imports.ContainsKey(file))) _evaluation = null;
        Evaluation now = Current;
        if (now.Errors.Count > 0) throw new StyledThemeDocumentException([.. now.Errors]);
        if (now.Theme is not { } theme) throw new StyledThemeDocumentException("the theme does not resolve");

        var fonts = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        StyledTheme held = theme;
        StyledTypography text = theme.Typography;
        if (!text.CellFont && text.RegularPath != null)
        {
            held = held with
            {
                Typography = text with
                {
                    RegularPath = Hold(text.RegularPath, text.RegularContent),
                    SemiboldPath = text.SemiboldPath is { } semibold ? Hold(semibold, text.SemiboldContent) : null,
                    RegularContent = "", // the held path is the content's identity
                    SemiboldContent = "",
                },
            };
        }
        if (theme.CellFace is { } face) held = held with { CellFace = new StyledCellFace(Hold(face.Path, face.Content)) };
        DropUnusedFonts(fonts);
        return new StyledThemeSnapshot(held, fonts);

        string Hold(string path, string? content = null)
        {
            (byte[] bytes, string identity) = FontContent(path, content);
            fonts[identity] = bytes;
            return identity;
        }
    }

    private void DropUnusedFonts(Dictionary<string, byte[]> used)
    {
        long unused = 0;
        foreach (var held in _fontContent.Values)
            if (!used.ContainsKey(held.Identity)) unused += held.Bytes.Length;
        if (unused <= MaxUnusedFontBytes) return;
        foreach ((string path, var held) in _fontContent)
            if (!used.ContainsKey(held.Identity)) _fontContent.Remove(path);
    }

    /// <summary>The bytes of all fonts kept for snapshots. Tests.</summary>
    internal long HeldFontBytes => _fontContent.Values.Sum(held => (long)held.Bytes.Length);

    // content: the SHA-256 the evaluation found for a bundled outline font (TV20-R2b, R0-037a), or null/empty. When
    // known, it decides whether the held bytes are current, so a file replaced with the same length and time is read again.
    private (byte[] Bytes, string Identity) FontContent(string path, string? content = null)
    {
        try
        {
            bool known = _fontContent.TryGetValue(path, out var held);
            byte[]? staged = StagedFont(path);
            long length = -1;
            DateTime written = default;
            byte[]? read = null;
            if (staged != null)
            {
                if (known && ReferenceEquals(held.Bytes, staged)) return (staged, held.Identity);
            }
            else if (TvfFormat.IsTvfPath(path))
            {
                // A TVF is known by its content alone. It is small, so it is read and compared, and
                // hashed again only when it differs.
                read = SdlTvfFile.ReadBytes(path);
                if (known && held.Bytes.AsSpan().SequenceEqual(read)) return (held.Bytes, held.Identity);
            }
            else
            {
                var info = new FileInfo(path);
                (length, written) = (info.Length, info.LastWriteTimeUtc);
                bool same = known && content is { Length: > 0 }
                    ? held.Identity.StartsWith($"{MemoryFontPrefix}{content}/", StringComparison.Ordinal)
                    : known && held.Length == length && held.Written == written;
                if (same) return (held.Bytes, held.Identity);
                if (length > StyledThemeLoader.MaxFontBytes)
                    throw new StyledThemeDocumentException($"font '{Path.GetFileName(path)}' is too large");
            }
            byte[] bytes = staged ?? read ?? File.ReadAllBytes(path);
            string identity = $"{MemoryFontPrefix}{Convert.ToHexStringLower(SHA256.HashData(bytes))}/{Path.GetFileName(path)}";
            _fontContent[path] = (bytes, length, written, identity);
            return (bytes, identity);
        }
        catch (Exception ex) when (ThemeFiles.IsFailure(ex) || ex is TvfException)
        {
            throw new StyledThemeDocumentException($"cannot read font '{Path.GetFileName(path)}': {ThemeFiles.Describe(ex)}");
        }
    }
}
