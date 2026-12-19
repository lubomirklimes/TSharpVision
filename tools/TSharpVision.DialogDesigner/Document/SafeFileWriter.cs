namespace TSharpVision.DialogDesigner.Document;

/// <summary>
/// Writes a file so that the destination is either the old or the complete new content.
/// <para>
/// The bytes go to a temporary file in the destination folder, are flushed to disk and
/// read back for comparison; then the temporary file replaces the destination in one
/// rename. When a backup is requested, the previous content is kept as
/// <c>&lt;name&gt;.bak</c>. On any failure the temporary file is removed and the
/// destination is left as it was.
/// </para>
/// <para>
/// The same rules hold on Windows, Linux and macOS (see <c>docs/tools.md</c>, "Saving files"):
/// </para>
/// <list type="bullet">
/// <item>A destination that is read-only (Windows read-only attribute; on Unix no write
/// permission for the current user) is never replaced, and neither is a read-only
/// <c>.bak</c> when a backup is requested. Unix <c>rename</c> would replace such a file
/// silently, because it needs only write access to the folder, so this is checked
/// explicitly before anything is written.</item>
/// <item>A destination that another program holds open exclusively is not replaced. Windows
/// enforces this itself; on Unix the check honours the advisory lock that .NET (and other
/// <c>flock</c> users) take for <see cref="FileShare.None"/>. Programs that hold a file
/// open without a lock keep reading the old content after the replacement.</item>
/// <item>A replaced file keeps its permissions: on Unix the destination's file mode is copied
/// to the temporary file before the rename; on Windows <see cref="File.Replace(string, string, string, bool)"/>
/// keeps the destination's attributes and access rules.</item>
/// <item>If the replacement fails half way and the destination name is left empty, the
/// previous content is restored from the backup, or else the complete new content is put
/// in place; the destination is never left missing or partial.</item>
/// </list>
/// </summary>
public static class SafeFileWriter
{
    /// <summary>Path of the backup kept for <paramref name="path"/>.</summary>
    public static string BackupPathOf(string path) => path + ".bak";

    /// <summary>
    /// Writes <paramref name="content"/> to <paramref name="path"/>.
    /// <paramref name="validate"/> (optional) checks the temporary file before it
    /// replaces the destination; returning an error message aborts the write.
    /// </summary>
    /// <exception cref="SafeFileWriteException">The file could not be written; the destination is unchanged.</exception>
    public static void Write(string path, byte[] content, bool backup, Func<string, string> validate = null)
        => Write(path, content, backup, validate, ReplaceDestination);

    /// <summary>
    /// As <see cref="Write(string, byte[], bool, Func{string, string})"/>, with the final
    /// replacement step supplied by the caller (tests use it to fail the replacement
    /// deterministically). <paramref name="replace"/> receives the temporary file, the
    /// destination and the backup path (or <see langword="null"/>).
    /// </summary>
    internal static void Write(string path, byte[] content, bool backup, Func<string, string> validate,
        Action<string, string, string> replace)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(replace);

        string full = Path.GetFullPath(path);
        string dir = Path.GetDirectoryName(full);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            throw new SafeFileWriteException($"The folder '{dir}' does not exist.", null);

        string backupPath = backup ? BackupPathOf(full) : null;
        bool exists = File.Exists(full);
        if (exists)
            EnsureReplaceable(full, backupPath);   // fail early, before a temporary file exists

        string temp = Path.Combine(dir, "." + Path.GetFileName(full) + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp");
        bool replacing = false;
        try
        {
            using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(content, 0, content.Length);
                fs.Flush(flushToDisk: true);
            }

            if (!File.ReadAllBytes(temp).AsSpan().SequenceEqual(content))
                throw new SafeFileWriteException($"The data written to '{temp}' did not read back identically.", null);

            string problem = validate?.Invoke(temp);
            if (problem != null)
                throw new SafeFileWriteException(problem, null);

            if (exists)
            {
                // Checked again: the file may have been locked or protected while we wrote.
                EnsureReplaceable(full, backupPath);
                CopyPermissions(full, temp);
                replacing = true;
                replace(temp, full, backupPath);
            }
            else
            {
                // No overwrite: a file created by someone else meanwhile is not clobbered.
                File.Move(temp, full);
            }
        }
        catch (SafeFileWriteException)
        {
            Recover(full, temp, backupPath, replacing);
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Recover(full, temp, backupPath, replacing);
            throw new SafeFileWriteException($"Cannot write '{full}': {ex.Message}", ex);
        }
    }

    /// <summary>The real replacement: one atomic rename (plus a hard link or copy for the backup on Unix).</summary>
    private static void ReplaceDestination(string temp, string full, string backupPath)
        => File.Replace(temp, full, backupPath, ignoreMetadataErrors: true);

    /// <summary>
    /// Refuses a destination (or backup) that must not be replaced, with the same result on
    /// every platform. See the class remarks.
    /// </summary>
    private static void EnsureReplaceable(string full, string backupPath)
    {
        try
        {
            if (IsReadOnly(full))
                throw new SafeFileWriteException($"Cannot write '{full}': the file is read-only.", null);
            if (backupPath != null && File.Exists(backupPath) && IsReadOnly(backupPath))
                throw new SafeFileWriteException($"Cannot write '{full}': the backup file '{backupPath}' is read-only.", null);

            // An exclusive open fails while another handle holds the file (Windows sharing
            // rules) or holds an advisory lock on it (Unix flock, as .NET uses for FileShare).
            using (new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.None)) { }
        }
        catch (SafeFileWriteException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new SafeFileWriteException($"Cannot write '{full}': the file is in use or cannot be opened ({ex.Message})", ex);
        }
    }

    private static bool IsReadOnly(string path) => (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0;

    /// <summary>On Unix a rename installs the temporary file's mode; give it the destination's.</summary>
    private static void CopyPermissions(string from, string to)
    {
        if (OperatingSystem.IsWindows()) return;   // File.Replace keeps the destination's attributes and ACL
        File.SetUnixFileMode(to, File.GetUnixFileMode(from));
    }

    /// <summary>
    /// After a failure: makes sure the destination name holds complete content, then removes
    /// the temporary file if it is still there.
    /// </summary>
    private static void Recover(string full, string temp, string backupPath, bool replacing)
    {
        if (replacing && !File.Exists(full))
        {
            // The replacement stopped after the destination was moved away (Windows ReplaceFile
            // can do that). Put complete content back: the old one if a backup holds it, else
            // the verified new one.
            try
            {
                if (backupPath != null && File.Exists(backupPath))
                    File.Copy(backupPath, full, overwrite: false);
                else if (File.Exists(temp))
                    File.Move(temp, full);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Nothing more can be done here; the temporary file is kept below so no data is lost.
                return;
            }
        }
        DeleteTemp(temp);
    }

    private static void DeleteTemp(string temp)
    {
        try
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The temporary file stays behind; the destination is intact, which is what matters.
        }
    }
}

/// <summary>A file could not be written; the destination was not changed.</summary>
public sealed class SafeFileWriteException : Exception
{
    public SafeFileWriteException(string message, Exception inner) : base(message, inner) { }
}
