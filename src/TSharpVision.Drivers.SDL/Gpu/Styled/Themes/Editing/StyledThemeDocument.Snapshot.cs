using System.Security.Cryptography;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Tvf;

namespace TSharpVision.Drivers.SDL.Themes;

// The document's current state as an immutable theme for a preview. It is the evaluation that Save and the
// diagnostics use; nothing is parsed, merged or validated a second time, and nothing is written.
public sealed partial class StyledThemeDocument
{
    private const string MemoryFontPrefix = "memory-";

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
                    RegularPath = Hold(text.RegularPath),
                    SemiboldPath = text.SemiboldPath is { } semibold ? Hold(semibold) : null,
                    RegularContent = "", // the held path is the content's identity
                    SemiboldContent = "",
                },
            };
        }
        if (theme.CellFace is { } face) held = held with { CellFace = new StyledCellFace(Hold(face.Path)) };
        return new StyledThemeSnapshot(held, fonts);

        string Hold(string path)
        {
            (byte[] bytes, string identity) = FontContent(path);
            fonts[identity] = bytes;
            return identity;
        }
    }

    private (byte[] Bytes, string Identity) FontContent(string path)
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
                read = TvfReader.ReadBytes(path);
                if (known && held.Bytes.AsSpan().SequenceEqual(read)) return (held.Bytes, held.Identity);
            }
            else
            {
                var info = new FileInfo(path);
                (length, written) = (info.Length, info.LastWriteTimeUtc);
                if (known && held.Length == length && held.Written == written) return (held.Bytes, held.Identity);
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
