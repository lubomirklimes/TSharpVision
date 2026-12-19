using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Editing;

/// <summary>The font being edited, its undo history and its file. Fonts are immutable, so a step is a reference.</summary>
internal sealed class FontSession
{
    public const int MaxSteps = 500;

    private readonly List<TvfFont> _undo = [], _redo = [];
    private TvfFont? _saved;
    private byte[]? _savedBytes;
    private TvfFont? _strokeStart;

    /// <param name="font">The font.</param>
    /// <param name="path">Its file, or null for a new or imported font.</param>
    /// <param name="bytes">That file's content.</param>
    /// <param name="unsaved">True for an import: it has to be saved to exist.</param>
    public FontSession(TvfFont font, string? path = null, byte[]? bytes = null, bool unsaved = false)
    {
        Current = font;
        FilePath = path;
        _savedBytes = bytes;
        _saved = unsaved ? null : font;
    }

    public TvfFont Current { get; private set; }

    public string? FilePath { get; private set; }

    public bool IsDirty => !ReferenceEquals(Current, _saved);

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    public event Action? Changed;

    /// <exception cref="TvfException">Unreadable or not a valid TVF.</exception>
    public static FontSession Open(string path)
    {
        try
        {
            string full = Path.GetFullPath(path);
            byte[] bytes = TvfReader.ReadBytes(full);
            return new FontSession(TvfReader.Read(bytes), full, bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new TvfException($"the file could not be read ({ex.Message})", ex);
        }
    }

    /// <summary>One undo step, or part of the open stroke. An edit that changes nothing is none.</summary>
    public void Apply(TvfFont next)
    {
        if (ReferenceEquals(next, Current)) return;
        TvfFont before = Current;
        Current = next;
        if (_strokeStart == null) Record(before);
        Changed?.Invoke();
    }

    /// <summary>Until <see cref="EndStroke"/> the edits are one step: a drag of the mouse.</summary>
    public void BeginStroke() => _strokeStart ??= Current;

    public void EndStroke()
    {
        if (_strokeStart is not { } start) return;
        _strokeStart = null;
        if (ReferenceEquals(start, Current)) return;
        Record(start);
        Changed?.Invoke();
    }

    public bool Undo() => Step(_undo, _redo);

    public bool Redo() => Step(_redo, _undo);

    /// <exception cref="TvfException">Invalid, changed on disk, or not writable. The document stays unsaved.</exception>
    public void Save()
    {
        if (FilePath is not { } path) throw new TvfException("the font has no file yet; use Save As");
        EndStroke();
        try
        {
            if (_savedBytes != null && (!File.Exists(path) || new FileInfo(path).Length != _savedBytes.Length
                    || !File.ReadAllBytes(path).AsSpan().SequenceEqual(_savedBytes)))
                throw new TvfException("the file changed on disk since it was read; use Save As");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new TvfException($"the file could not be read ({ex.Message})", ex);
        }
        WriteTo(path);
    }

    /// <summary>Writes another file. The caller has asked before an existing one is replaced.</summary>
    /// <exception cref="TvfException">Invalid, not a .tvf name, or not writable.</exception>
    public void SaveAs(string path)
    {
        EndStroke();
        string full;
        try { full = Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            throw new TvfException($"'{path}' is not a valid file name", ex);
        }
        if (!TvfFormat.IsTvfPath(full)) throw new TvfException("the file name must end in .tvf");
        WriteTo(full);
    }

    private void WriteTo(string path)
    {
        byte[] bytes = TvfWriter.Write(Current);
        WriteWhole(path, bytes);
        FilePath = path;
        _savedBytes = bytes;
        _saved = Current;
        Changed?.Invoke();
    }

    /// <summary>The file is replaced whole or not at all.</summary>
    /// <exception cref="TvfException">Not writable.</exception>
    public static void WriteWhole(string path, byte[] bytes)
    {
        string full = Path.GetFullPath(path);
        string temporary = Path.Combine(Path.GetDirectoryName(full)!, $".{Path.GetFileName(full)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, full, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new TvfException($"the file could not be written ({ex.Message})", ex);
        }
        finally
        {
            try
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private void Record(TvfFont before)
    {
        _undo.Add(before);
        if (_undo.Count > MaxSteps) _undo.RemoveAt(0);
        _redo.Clear();
    }

    private bool Step(List<TvfFont> from, List<TvfFont> to)
    {
        EndStroke();
        if (from.Count == 0) return false;
        to.Add(Current);
        Current = from[^1];
        from.RemoveAt(from.Count - 1);
        Changed?.Invoke();
        return true;
    }
}
