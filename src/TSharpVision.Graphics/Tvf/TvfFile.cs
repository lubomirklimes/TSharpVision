namespace TSharpVision.Tvf;

/// <summary>Writes a font file so that its name never leads to a part of one.</summary>
internal static class TvfFile
{
    /// <param name="path">The file.</param>
    /// <param name="content">The whole content.</param>
    /// <param name="put">Replaces the last step, from the temporary to the final file (tests).</param>
    public static void Write(string path, byte[] content, Action<string, string>? put = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        string full = Path.GetFullPath(path);
        // A rename would replace a link, not the file behind it.
        if (new FileInfo(full).LinkTarget != null) full = File.ResolveLinkTarget(full, returnFinalTarget: true)!.FullName;
        bool exists = File.Exists(full);
        // Unix renames over a file that may not be written; writing to it would have failed.
        if ((exists || Directory.Exists(full)) && (File.GetAttributes(full) & (FileAttributes.ReadOnly | FileAttributes.Directory)) != 0)
            throw new UnauthorizedAccessException($"Access to the path '{full}' is denied.");

        string temporary = Path.Combine(Path.GetDirectoryName(full)!, $".{Path.GetFileName(full)}.{Guid.NewGuid():N}.tmp");
        bool created = false, whole = false;
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                stream.Write(content);
                stream.Flush(flushToDisk: true);
            }
            whole = true;
            if (exists && !OperatingSystem.IsWindows()) File.SetUnixFileMode(temporary, File.GetUnixFileMode(full));
            (put ?? Put)(temporary, full);
        }
        catch when (created)
        {
            try
            {
                // Windows can fail after the old file has lost its name. Then the new one takes it.
                if (whole && exists && !File.Exists(full)) File.Move(temporary, full);
                else File.Delete(temporary);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }   // the first error matters
            throw;
        }
    }

    private static void Put(string temporary, string full)
    {
        // Windows: Replace keeps the attributes and access rules of the file.
        if (OperatingSystem.IsWindows() && File.Exists(full)) File.Replace(temporary, full, null, ignoreMetadataErrors: true);
        else File.Move(temporary, full, overwrite: true);
    }
}
