using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.Tvf;

#pragma warning disable TSVTHEME001 // The experimental document's own internal helpers.

namespace TSharpVision.Drivers.SDL.Themes;

/// <summary>The file operations of the theme document: bounded reads, atomic replace, asset paths.</summary>
internal static class ThemeFiles
{
    private static readonly string[] DeviceNames =
    [
        "con", "prn", "aux", "nul",
        "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9",
        "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9",
    ];

    internal static bool IsFailure(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException
            or System.Security.SecurityException;

    internal static string Describe(Exception ex) => ex switch
    {
        UnauthorizedAccessException => "access is denied",
        FileNotFoundException => "the file does not exist",
        DirectoryNotFoundException => "the folder does not exist",
        _ => ex.Message,
    };

    /// <summary>Why <paramref name="id"/> cannot be a new theme's id and folder name, or null when it can.</summary>
    internal static string? FolderNameError(string id)
    {
        if (!StyledThemeLoader.IsValidId(id)) return $"id '{id}' must be 1-48 characters a-z, 0-9 and '-', starting with a letter or digit";
        if (StyledTheme.IsReservedId(id)) return $"id '{id}' is reserved for a built-in theme";
        if (Array.IndexOf(DeviceNames, id) >= 0) return $"id '{id}' is a Windows device name and cannot be a folder";
        return null;
    }

    /// <summary>A theme file's bytes, with the loader's size and link rules.</summary>
    internal static byte[] ReadThemeFile(string file)
    {
        try
        {
            if (StyledThemeLoader.IsReparsePoint(file) || StyledThemeLoader.IsReparsePoint(Path.GetDirectoryName(file)!))
                throw new StyledThemeDocumentException($"'{file}' is a symbolic link or junction; themes may not be links");
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > StyledThemeLoader.MaxThemeFileBytes)
                throw new StyledThemeDocumentException($"'{file}' is larger than {StyledThemeLoader.MaxThemeFileBytes / 1024} KiB");
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            return bytes;
        }
        catch (Exception ex) when (IsFailure(ex))
        {
            throw new StyledThemeDocumentException($"cannot read '{file}': {Describe(ex)}");
        }
    }

    /// <summary>
    /// The referenced assets as (normalized relative path, full path), each once, checked by the loader's rules.
    /// Without those of <paramref name="staged"/>, which are not files yet.
    /// </summary>
    internal static List<(string Relative, string Full)> Assets(string folder, ThemeDocumentJson json,
        IReadOnlyList<(string Name, byte[] Bytes)>? staged = null)
    {
        var found = new List<(string Relative, string Full)>();
        foreach (string reference in json.AssetPaths())
        {
            if (staged != null && staged.Any(s => s.Name.Equals(reference, ThemeFolderSet.PathComparison))) continue;
            if (!StyledThemePaths.TryResolveAsset(folder, reference, out string full, out string? error))
                throw new StyledThemeDocumentException($"asset '{reference}': {error}");
            long limit = StyledThemePaths.IsFontExtension(reference) ? StyledThemeLoader.MaxBytesFor(reference) : StyledPngDecoder.MaxBytes;
            if (new FileInfo(full).Length > limit)
                throw new StyledThemeDocumentException($"asset '{reference}' is larger than {limit / 1024} KiB");
            if (!found.Any(f => f.Full.Equals(full, ThemeFolderSet.PathComparison)))
                found.Add((reference.Replace('\\', '/'), full));
        }
        return found;
    }

    /// <summary>A font to import, with the runtime's extension, size, signature and link rules.</summary>
    internal static byte[] ReadFont(string file)
    {
        try
        {
            if (!StyledThemePaths.IsFontExtension(file))
                throw new StyledThemeDocumentException($"'{file}' is not a .ttf, .otf, .ttc or .tvf file");
            if (StyledThemeLoader.IsReparsePoint(file))
                throw new StyledThemeDocumentException($"'{file}' is a symbolic link; choose the font file itself");
            if (TvfFormat.IsTvfPath(file)) return ReadTvf(file);
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > StyledThemeLoader.MaxFontBytes)
                throw new StyledThemeDocumentException($"'{file}' is larger than {StyledThemeLoader.MaxFontBytes >> 20} MiB");
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            if (!StyledThemeLoader.IsFontSignature(bytes))
                throw new StyledThemeDocumentException($"'{file}' is not a TrueType/OpenType font");
            return bytes;
        }
        catch (Exception ex) when (IsFailure(ex))
        {
            throw new StyledThemeDocumentException($"cannot read '{file}': {Describe(ex)}");
        }
    }

    // Parsed whole, so that what is staged is what the runtime reads.
    private static byte[] ReadTvf(string file)
    {
        try
        {
            byte[] bytes = SdlTvfFile.ReadBytes(file);
            TvfFont.Load(bytes);
            return bytes;
        }
        catch (TvfException ex)
        {
            throw new StyledThemeDocumentException($"'{file}' is not a usable TVF font: {ex.Message}");
        }
    }

    /// <summary>A logo to import, with the runtime's extension, size and link rules, decoded by its decoder.</summary>
    internal static byte[] ReadLogo(string file)
    {
        try
        {
            if (!file.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                throw new StyledThemeDocumentException($"'{file}' is not a .png file (the theme format takes PNG only)");
            if (StyledThemeLoader.IsReparsePoint(file))
                throw new StyledThemeDocumentException($"'{file}' is a symbolic link; choose the image file itself");
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > StyledPngDecoder.MaxBytes)
                throw new StyledThemeDocumentException($"'{file}' is larger than {StyledPngDecoder.MaxBytes / 1024} KiB");
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            _ = StyledPngDecoder.Decode(bytes);
            return bytes;
        }
        catch (InvalidDataException ex)
        {
            throw new StyledThemeDocumentException($"'{file}': {ex.Message}");
        }
        catch (Exception ex) when (IsFailure(ex))
        {
            throw new StyledThemeDocumentException($"cannot read '{file}': {Describe(ex)}");
        }
    }

    internal static (string Stem, string Extension) SafeFontName(string fileName) => SafeName(fileName, "font");

    /// <summary>
    /// An imported file's name as stem and lower-case extension (the schema's), with what some operating system refuses
    /// in a name, or the theme format refuses in a path, replaced.
    /// </summary>
    internal static (string Stem, string Extension) SafeName(string fileName, string fallback)
    {
        const int MaxStem = 80; // a reference has at most 200 characters
        string extension = Path.GetExtension(fileName).ToLowerInvariant();
        var stem = new System.Text.StringBuilder();
        foreach (System.Text.Rune rune in fileName[..^extension.Length].EnumerateRunes())
        {
            if (stem.Length + rune.Utf16SequenceLength > MaxStem) break;
            bool unsafeInAName = System.Text.Rune.IsControl(rune) || rune == System.Text.Rune.ReplacementChar
                || "<>:\"/\\|?*".Contains(rune.ToString(), StringComparison.Ordinal);
            stem.Append(unsafeInAName ? "-" : rune.ToString());
        }
        string safe = stem.ToString().Trim(' ', '.');
        bool device = DeviceNames.Contains(safe.Split('.')[0].TrimEnd(' '), StringComparer.OrdinalIgnoreCase);
        return (safe.Length == 0 || device ? fallback : safe, extension);
    }

    /// <summary>Whether <paramref name="path"/> is a real file with exactly <paramref name="bytes"/>.</summary>
    internal static bool Holds(string path, byte[] bytes) =>
        File.Exists(path) && !StyledThemeLoader.IsReparsePoint(path) && new FileInfo(path).Length == bytes.Length
        && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes);

    /// <summary>
    /// Adds a file whole, never over another: false when it is already there with this content.
    /// </summary>
    internal static bool AddFile(string file, byte[] bytes)
    {
        string temporary = Path.Combine(Path.GetDirectoryName(file)!, $".{Guid.NewGuid():N}.tmp");
        try
        {
            if (Path.Exists(file))
            {
                if (Holds(file, bytes)) return false;
                throw new StyledThemeDocumentException($"'{file}' appeared with other content; it is never overwritten. Import the file again");
            }
            WriteNew(temporary, bytes);
            File.Move(temporary, file, overwrite: false);
            return true;
        }
        catch (Exception ex) when (IsFailure(ex))
        {
            throw new StyledThemeDocumentException($"cannot copy the file to '{file}': {Describe(ex)}");
        }
        finally
        {
            try
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
            catch (Exception ex) when (IsFailure(ex)) { }
        }
    }

    /// <summary>
    /// Creates the folders between <paramref name="root"/> and <paramref name="relative"/>, refusing a link among them,
    /// and lists the ones it made.
    /// </summary>
    internal static void CreateFolders(string root, string relative, List<string> created)
    {
        string[] parts = relative.Split('/', '\\');
        string at = root;
        try
        {
            foreach (string part in parts[..^1])
            {
                at = Path.Combine(at, part);
                if (!Directory.Exists(at))
                {
                    Directory.CreateDirectory(at);
                    created.Add(at);
                }
                else if (StyledThemeLoader.IsReparsePoint(at))
                    throw new StyledThemeDocumentException($"'{at}' is a symbolic link or junction; themes may not be links");
            }
        }
        catch (Exception ex) when (IsFailure(ex))
        {
            throw new StyledThemeDocumentException($"cannot create '{at}': {Describe(ex)}");
        }
    }

    /// <summary>Removes the folders of <see cref="CreateFolders"/> that are still empty.</summary>
    internal static void TakeBackFolders(List<string> created)
    {
        for (int i = created.Count - 1; i >= 0; i--)
        {
            try { Directory.Delete(created[i], recursive: false); }
            catch (Exception ex) when (IsFailure(ex)) { }
        }
    }

    /// <summary>Removes a file this save added, unless someone has changed it since.</summary>
    internal static void TakeBack(string file, byte[] bytes)
    {
        try
        {
            if (Holds(file, bytes)) File.Delete(file);
        }
        catch (Exception ex) when (IsFailure(ex)) { }
    }

    internal static void WriteNew(string path, byte[] bytes)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }

    /// <summary>Replaces <paramref name="file"/> whole or not at all: a flushed, verified sibling is moved over it.</summary>
    internal static void Replace(string file, byte[] bytes)
    {
        string temporary = Path.Combine(Path.GetDirectoryName(file)!, $".{Path.GetFileName(file)}.{Guid.NewGuid():N}.tmp");
        try
        {
            if ((File.GetAttributes(file) & FileAttributes.ReadOnly) != 0)
                throw new StyledThemeDocumentException($"'{file}' is read-only; use Save As");
            WriteNew(temporary, bytes);
            if (!File.ReadAllBytes(temporary).AsSpan().SequenceEqual(bytes))
                throw new StyledThemeDocumentException($"cannot save '{file}': the written data did not read back");
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temporary, File.GetUnixFileMode(file));
            File.Move(temporary, file, overwrite: true);
        }
        catch (Exception ex) when (IsFailure(ex))
        {
            throw new StyledThemeDocumentException($"cannot save '{file}': {Describe(ex)}");
        }
        finally
        {
            try
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
            catch (Exception ex) when (IsFailure(ex)) { }
        }
    }
}
