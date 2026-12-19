namespace TSharpVision.Drivers.SDL.Rendering.Fonts;

/// <summary>What a font folder holds: its font files, and its subfolders with the target of those that are links.</summary>
internal sealed record FontFolderContent(IReadOnlyList<string> Files, IReadOnlyList<(string Path, string? LinkTarget)> Folders);

/// <summary>
/// Installed fonts where distributions do not agree on the layout (Linux and other systems without a font folder of their
/// own). Font folders are searched with their subfolders, in a fixed order and with limits.
/// </summary>
internal static class SdlFontFolders
{
    // Per root: a current directory or a link can lead anywhere, and the search runs when a program starts.
    internal const int MaxDepth = 8;
    internal const int MaxFolders = 2000;
    internal const int MaxEntriesPerFolder = 20000;

    private static readonly object Gate = new();
    private static IReadOnlyList<string>? _installed;
    private static long _installedAt;

    /// <summary>Whether <see cref="Installed"/> applies to this system. Windows and macOS have fixed font folders.</summary>
    internal static bool Applies => !OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS();

    /// <summary>
    /// The font files of <see cref="LinuxRoots()"/>. Kept for a few seconds, because one start or one theme list asks many
    /// times; a font installed later is found by the next reload.
    /// </summary>
    internal static IReadOnlyList<string> Installed()
    {
        lock (Gate)
        {
            if (_installed == null || Environment.TickCount64 - _installedAt > 5000)
            {
                _installed = Walk(LinuxRoots(), Read);
                _installedAt = Environment.TickCount64;
            }
            return _installed;
        }
    }

    internal static IReadOnlyList<string> LinuxRoots() =>
        LinuxRoots(Environment.GetEnvironmentVariable, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    /// <summary>System folders first, then the user's. The XDG rules ignore a path that is not absolute.</summary>
    internal static IReadOnlyList<string> LinuxRoots(Func<string, string?> environment, string home)
    {
        var roots = new List<string> { "/usr/share/fonts", "/usr/local/share/fonts" };
        void Add(string? data)
        {
            if (data is ['/', ..] && data.TrimEnd('/') + "/fonts" is var fonts && !roots.Contains(fonts)) roots.Add(fonts);
        }
        foreach (string data in (environment("XDG_DATA_DIRS") ?? "").Split(':')) Add(data);
        Add(environment("XDG_DATA_HOME"));
        if (home.Length > 0)
        {
            Add(home + "/.local/share");
            roots.Add(home + "/.fonts");
        }
        return roots;
    }

    /// <summary>
    /// The font files below <paramref name="roots"/>: root by root, upper folders first, by name within a folder. A folder
    /// that is reached twice, also through links, is read once; one that cannot be read is left out. A root inside another
    /// root is left to its own turn, because the limits may end the outer one before it is complete.
    /// </summary>
    internal static List<string> Walk(IEnumerable<string> roots, Func<string, FontFolderContent?> read)
    {
        var found = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string[] starts = [.. roots.Select(Path.TrimEndingDirectorySeparator)];
        foreach (string root in starts)
        {
            var pending = new Queue<(string Path, string Identity, int Depth)>();
            pending.Enqueue((root, root, 0));
            for (int folders = 0; folders < MaxFolders && pending.TryDequeue(out var folder);)
            {
                if (folder.Depth > 0 && starts.Contains(folder.Identity) || !seen.Add(folder.Identity)) continue;
                folders++;
                if (read(folder.Path) is not { } content) continue;
                found.AddRange(content.Files.Order(StringComparer.Ordinal));
                if (folder.Depth == MaxDepth) continue;
                foreach ((string path, string? target) in content.Folders.OrderBy(f => f.Path, StringComparer.Ordinal))
                    pending.Enqueue((path, target ?? folder.Identity + path[folder.Path.Length..], folder.Depth + 1));
            }
        }
        return found;
    }

    internal static FontFolderContent? Read(string folder)
    {
        try
        {
            var files = new List<string>();
            var folders = new List<(string, string?)>();
            foreach (FileSystemInfo entry in new DirectoryInfo(folder).EnumerateFileSystemInfos().Take(MaxEntriesPerFolder))
            {
                bool link = (entry.Attributes & FileAttributes.ReparsePoint) != 0;
                if (entry is DirectoryInfo) folders.Add((entry.FullName, link ? LinkTarget(entry)?.FullName : null));
                else if (IsFontFile(entry.Name) && (!link || LinkTarget(entry) is { Exists: true })) files.Add(entry.FullName);
            }
            return new FontFolderContent(files, folders);
        }
        catch (Exception ex) when (IsUnreadable(ex)) { return null; }
    }

    private static FileSystemInfo? LinkTarget(FileSystemInfo link)
    {
        try { return link.ResolveLinkTarget(returnFinalTarget: true); }
        catch (Exception ex) when (IsUnreadable(ex)) { return null; }
    }

    private static bool IsUnreadable(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException;

    private static bool IsFontFile(string name) =>
        name.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".ttc", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(".otf", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The first of <paramref name="names"/> that is installed. The exact spelling is preferred, then any case: the same
    /// font is <c>arial.ttf</c> on one system and <c>Arial.ttf</c> on another.
    /// </summary>
    internal static string? Find(IReadOnlyList<string> installed, params ReadOnlySpan<string> names)
    {
        foreach (string name in names)
            foreach (StringComparison comparison in (ReadOnlySpan<StringComparison>)[StringComparison.Ordinal, StringComparison.OrdinalIgnoreCase])
                foreach (string file in installed)
                    if (Path.GetFileName(file.AsSpan()).Equals(name, comparison)) return file;
        return null;
    }

    private static readonly string[] StyleWords =
        ["bold", "italic", "oblique", "light", "thin", "medium", "black", "heavy", "condensed", "narrow"];
    private static readonly string[] StyleSuffixes = ["B", "BI", "RI", "I", "L", "LI", "M", "MI", "C", "Th", "Bd", "It"];

    /// <summary>
    /// The file whose name fits <paramref name="fontName"/> best: the name itself or its regular face, then a longer name
    /// (a face whose style was not asked for last), then a shorter one. The first file wins among equals.
    /// </summary>
    internal static string? BestNameMatch(string fontName, IEnumerable<string> files)
    {
        string wanted = SdlFontLocator.NormalizeFontName(Path.GetFileNameWithoutExtension(fontName));
        if (wanted.Length == 0) return null;
        string? best = null;
        (int, int, int) bestRank = default;
        foreach (string file in files)
        {
            string stem = Path.GetFileNameWithoutExtension(file);
            if (Rank(wanted, stem) is { } rank && (best == null || rank.CompareTo(bestRank) < 0)) (best, bestRank) = (file, rank);
        }
        return best;
    }

    private static (int Kind, int Styled, int Distance)? Rank(string wanted, string stem)
    {
        string name = SdlFontLocator.NormalizeFontName(stem);
        if (name.Length == 0) return null;
        if (name == wanted) return (0, 0, 0);
        int at = name.IndexOf(wanted, StringComparison.Ordinal);
        if (at < 0) return wanted.Contains(name, StringComparison.Ordinal) ? (2, 0, wanted.Length - name.Length) : null;
        string rest = name.Remove(at, wanted.Length);
        if (rest is "regular" or "r" or "book" or "roman") return (0, 0, 1);
        string suffix = stem[(stem.LastIndexOf('-') + 1)..];
        bool styled = StyleWords.Any(word => rest.Contains(word, StringComparison.Ordinal))
            || StyleSuffixes.Contains(suffix) && rest.EndsWith(suffix, StringComparison.OrdinalIgnoreCase);
        return (1, styled ? 1 : 0, rest.Length);
    }

    /// <summary>A known regular monospace face, wherever it is installed.</summary>
    internal static string? DefaultMonospace(IReadOnlyList<string> installed) => Find(installed,
        "DejaVuSansMono.ttf", "LiberationMono-Regular.ttf", "NotoSansMono-Regular.ttf", "UbuntuMono-R.ttf", "FreeMono.ttf",
        "Hack-Regular.ttf", "JetBrainsMono-Regular.ttf", "CascadiaMono-Regular.ttf");

    /// <summary>A known proportional face; its heavier face only from the same folder.</summary>
    internal static (string? Regular, string? Semibold) UiFont(IReadOnlyList<string> installed)
    {
        foreach ((string regular, string heavier) in (ReadOnlySpan<(string, string)>)[
            ("NotoSans-Regular.ttf", "NotoSans-SemiBold.ttf"), ("DejaVuSans.ttf", "DejaVuSans-Bold.ttf"),
            ("LiberationSans-Regular.ttf", "LiberationSans-Bold.ttf")])
        {
            if (Find(installed, regular) is not { } path) continue;
            string? folder = Path.GetDirectoryName(path);
            return (path, Find([.. installed.Where(f => Path.GetDirectoryName(f) == folder)], heavier));
        }
        return (null, null);
    }

    /// <summary>Adds an installed font for each role that has no existing file among <paramref name="candidates"/>.</summary>
    internal static IReadOnlyList<SdlFallbackFont> WithInstalled(
        IReadOnlyList<SdlFallbackFont> candidates, Func<string, bool> exists, Func<IReadOnlyList<string>> installed)
    {
        var chain = new List<SdlFallbackFont>();
        foreach (SdlFallbackFontRole role in (ReadOnlySpan<SdlFallbackFontRole>)[SdlFallbackFontRole.Emoji, SdlFallbackFontRole.Cjk, SdlFallbackFontRole.Symbol])
        {
            SdlFallbackFont[] known = [.. candidates.Where(c => c.Role == role)];
            chain.AddRange(known);
            if (known.Any(c => exists(c.Path))) continue;
            string name = role switch
            {
                SdlFallbackFontRole.Emoji => "NotoColorEmoji.ttf",
                SdlFallbackFontRole.Cjk => "NotoSansCJK-Regular.ttc",
                _ => "DejaVuSans.ttf",
            };
            if (Find(installed(), name) is { } path) chain.Add(new SdlFallbackFont(role, path));
        }
        return chain;
    }
}
