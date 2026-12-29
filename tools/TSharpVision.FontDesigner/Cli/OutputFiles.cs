using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Cli;

/// <summary>
/// The files a command or a batch will write, held in memory until all of them are known to be good. Then each is
/// written to a temporary file beside its target and moved into place: a file is replaced whole or not at all, a TVF
/// is read back before it can replace anything, and an existing file is replaced only with explicit permission.
/// </summary>
/// <remarks>
/// Paths are compared after resolving symbolic links of the file and its folder, so that a link cannot make an
/// output replace an input. Hard links and other aliases the file system does not report are not detected as the
/// same file, but they cannot change an input either: an output is never written in place. Its bytes go to a new
/// temporary file, the existing directory entry is renamed aside and the temporary file renamed into its place, so a
/// second hard link of the old file (an input under another name) keeps the old content; only the link between the
/// two names ends. An existing file that is replaced is first moved aside; if a later file of the same commit cannot
/// be placed, every replaced file is moved back, every new one removed and every folder the commit created removed
/// again when it is empty. A crash of the process during the moves can still leave the set half written: the
/// guarantee is per commit, not across a power failure.
/// </remarks>
internal sealed class OutputFiles
{
    private readonly List<Pending> _pending = [];
    private readonly HashSet<string> _inputs = new(CliPaths.Comparer);

    private sealed record Pending(string Display, string FullPath, byte[] Bytes, string Role);

    public IEnumerable<FileIdentity> Identities => _pending.Select(p => new FileIdentity(p.Role, p.Display, p.Bytes));

    public int Count => _pending.Count;

    /// <summary>A new set that may write none of the files this one reads: for a report written after it.</summary>
    public OutputFiles ForReport()
    {
        var set = new OutputFiles();
        set._inputs.UnionWith(_inputs);
        return set;
    }

    /// <summary>A file that is read, and so may not be written by the same command.</summary>
    public void Read(string fullPath)
    {
        _inputs.Add(fullPath);
        _inputs.Add(Canonical(fullPath));
    }

    /// <summary>For tests: called with each target just before it is placed; an exception there acts as a failed write.</summary>
    internal static Action<string>? BeforePlace { get; set; }

    /// <summary>The path with symbolic links of the file and of its folders resolved, as far as they exist.</summary>
    public static string Canonical(string fullPath)
    {
        try
        {
            string path = Path.GetFullPath(fullPath);
            string? directory = Path.GetDirectoryName(path);
            if (directory != null)
            {
                string resolved = CanonicalDirectory(directory);
                path = Path.Combine(resolved, Path.GetFileName(path));
            }
            var file = new FileInfo(path);
            if (file.Exists && file.LinkTarget != null && file.ResolveLinkTarget(returnFinalTarget: true) is { } target)
                path = Path.GetFullPath(target.FullName);
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return fullPath;
        }

        static string CanonicalDirectory(string directory)
        {
            string? parent = Path.GetDirectoryName(directory);
            string here = parent == null ? directory : Path.Combine(CanonicalDirectory(parent), Path.GetFileName(directory));
            var info = new DirectoryInfo(here);
            if (info.Exists && info.LinkTarget != null && info.ResolveLinkTarget(returnFinalTarget: true) is { } target)
                return Path.GetFullPath(target.FullName);
            return here;
        }
    }

    private bool IsInput(string fullPath) => _inputs.Contains(fullPath) || _inputs.Contains(Canonical(fullPath));

    /// <exception cref="CliUsageException">Two outputs of one path, or an output that is also an input.</exception>
    public void Add(string display, string fullPath, byte[] bytes, string role)
    {
        string canonical = Canonical(fullPath);
        if (_pending.Any(p => CliPaths.Comparer.Equals(p.FullPath, fullPath) || CliPaths.Comparer.Equals(Canonical(p.FullPath), canonical)))
            throw new CliUsageException($"'{display}' is written twice.");
        _pending.Add(new Pending(display, fullPath, bytes, role));
    }

    private readonly List<(string Display, string FullPath, bool Overwrite)> _reserved = [];

    /// <summary>
    /// A file written after these, such as the report: it is checked with them, so that the fonts are not written when
    /// the report could not be.
    /// </summary>
    public void Reserve(string display, string fullPath, bool overwrite) => _reserved.Add((display, fullPath, overwrite));

    /// <summary>Writes every file, or none: on a failure the new files are removed again.</summary>
    /// <exception cref="CliFailure">An output exists without permission, is an input, is not a valid TVF, or cannot be written.</exception>
    public void Commit(bool overwrite)
    {
        foreach ((string display, string fullPath, bool replace) in _reserved)
        {
            if (IsInput(fullPath))
                throw new CliFailure("output-is-input", $"'{display}' is also an input of this command. Nothing was written.");
            if (_pending.Any(p => CliPaths.Comparer.Equals(Canonical(p.FullPath), Canonical(fullPath))))
                throw new CliFailure("output-twice", $"'{display}' is both the report and an output. Nothing was written.");
            if (Directory.Exists(fullPath)) throw new CliFailure("output-is-directory", $"'{display}' is a directory. Nothing was written.");
            if (File.Exists(fullPath) && !replace)
                throw new CliFailure("output-exists", $"'{display}' already exists. Nothing was written. Use --overwrite to replace it.");
        }
        foreach (Pending file in _pending)
        {
            if (IsInput(file.FullPath))
                throw new CliFailure("output-is-input", $"'{file.Display}' is also an input of this command. Write to another file.");
            if (Directory.Exists(file.FullPath)) throw new CliFailure("output-is-directory", $"'{file.Display}' is a directory.");
            if (File.Exists(file.FullPath) && !overwrite)
                throw new CliFailure("output-exists", $"'{file.Display}' already exists. Nothing was written. Use --overwrite to replace it.");
            if (TvfFormat.IsTvfPath(file.FullPath))
            {
                try { TvfFont.Load(file.Bytes); }
                catch (TvfException ex) { throw new CliFailure("invalid-output", $"'{file.Display}' would not be a valid TVF: {ex.Message}."); }
            }
        }

        var temporaries = new List<(Pending File, string Temporary)>();
        // Folders this commit created, deepest first: a failed commit removes them again when they are empty.
        var created = new List<string>();
        // Placed files, with where the file they replaced was moved aside (null: there was none).
        var placed = new List<(Pending File, string? Backup)>();
        string? pendingBackup = null;
        Pending? moving = null;
        try
        {
            foreach (Pending file in _pending)
            {
                string directory = Path.GetDirectoryName(file.FullPath)!;
                for (string? missing = directory; missing != null && !Directory.Exists(missing); missing = Path.GetDirectoryName(missing))
                    created.Add(missing);
                Directory.CreateDirectory(directory);
                string temporary = Path.Combine(directory, $".{Path.GetFileName(file.FullPath)}.{Guid.NewGuid():N}.tmp");
                // Listed before it is written, so that a failure in the middle of writing removes it too.
                temporaries.Add((file, temporary));
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(file.Bytes);
                    stream.Flush(flushToDisk: true);
                }
            }
            foreach ((Pending file, string temporary) in temporaries)
            {
                moving = file;
                BeforePlace?.Invoke(file.FullPath);
                if (File.Exists(file.FullPath))
                {
                    string backup = Path.Combine(Path.GetDirectoryName(file.FullPath)!, $".{Path.GetFileName(file.FullPath)}.{Guid.NewGuid():N}.bak");
                    File.Move(file.FullPath, backup);
                    pendingBackup = backup; // only once the original has really moved aside
                }
                File.Move(temporary, file.FullPath);
                placed.Add((file, pendingBackup));
                pendingBackup = null;
                moving = null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            foreach ((_, string temporary) in temporaries) TryDelete(temporary);
            // A file moved aside whose replacement did not arrive goes back first.
            int restored = 0, lost = 0;
            if (moving != null && pendingBackup != null)
            {
                if (TryRestore(pendingBackup, moving.FullPath)) restored++;
                else lost++;
            }
            for (int i = placed.Count - 1; i >= 0; i--)
            {
                (Pending file, string? backup) = placed[i];
                if (backup == null) TryDelete(file.FullPath);
                else if (TryRestore(backup, file.FullPath)) restored++;
                else lost++;
            }
            foreach (string folder in created.OrderByDescending(f => f.Length)) TryRemoveEmptyFolder(folder);
            throw new CliFailure("write-failed", $"The outputs could not be written ({ex.Message}). New files were removed"
                + (restored > 0 ? $" and {restored} replaced files were restored" : "")
                + (lost > 0 ? $"; {lost} replaced files could not be restored and are kept beside their targets as .bak files" : "")
                + ".");
        }
        foreach ((_, string? backup) in placed)
            if (backup != null)
                TryDelete(backup);
    }

    private static bool TryRestore(string backup, string target)
    {
        try
        {
            File.Move(backup, target, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private static void TryRemoveEmptyFolder(string path)
    {
        try
        {
            if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any()) Directory.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
