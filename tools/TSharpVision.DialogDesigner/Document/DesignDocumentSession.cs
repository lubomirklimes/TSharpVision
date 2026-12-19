using TSharpVision.DialogDesigner.Model;
using TSharpVision.ResourceCompiler;

namespace TSharpVision.DialogDesigner.Document;

/// <summary>
/// One open <c>.trc</c> document: the model being edited, the source it came from, its
/// undo history and its file. Independent of the user interface, so every workflow
/// (edit, undo, save, reload) can be exercised headless.
/// </summary>
public sealed class DesignDocumentSession
{
    private readonly DocumentHistory<DesignDocument> _history = new();
    private DesignDocument _txBefore;
    private string _txCanonical;

    /// <summary>The model; replaced (not mutated) by undo, redo and reload.</summary>
    public DesignDocument Document { get; private set; }

    /// <summary>Text, syntax tree and style of the file as last read or written.</summary>
    public TrcSource Source { get; private set; }

    /// <summary>Full path of the file; <c>null</c> for a document that was never saved.</summary>
    public string FilePath { get; private set; }

    public bool IsUntitled => FilePath == null;

    /// <summary>
    /// Unsaved changes exist (undoing back to the saved state clears this). An imported
    /// document is dirty until it is saved, since its content exists in no <c>.trc</c> file.
    /// </summary>
    public bool IsDirty => !_history.IsAtSavedBaseline || _imported;

    private bool _imported;

    public bool CanUndo => _history.CanUndo;
    public bool CanRedo => _history.CanRedo;
    public string UndoLabel => _history.UndoLabel;

    /// <summary>Number of steps Undo can take back.</summary>
    public int UndoCount => _history.UndoCount;
    public string RedoLabel => _history.RedoLabel;

    /// <summary>Keep <c>&lt;name&gt;.bak</c> when an existing file is overwritten.</summary>
    public bool CreateBackup { get; set; } = true;

    /// <summary>Raised after the model was replaced or changed (edit, undo, redo, reload, save).</summary>
    public event Action Changed;

    private DesignDocumentSession(DesignDocument doc, TrcSource source, string path)
    {
        Document = doc;
        Source = source;
        FilePath = path;
    }

    /// <summary>A new, unsaved document with one empty dialog.</summary>
    public static DesignDocumentSession CreateNew()
        => new(DesignDocument.CreateDefault(), TrcSource.Empty(), null);

    /// <summary>A new, unsaved document with no resources (after Close).</summary>
    public static DesignDocumentSession CreateEmpty()
        => new(new DesignDocument(), TrcSource.Empty(), null);

    /// <summary>A new, unsaved document holding <paramref name="doc"/> (used by .svd import).</summary>
    public static DesignDocumentSession CreateFrom(DesignDocument doc)
        => new(doc, TrcSource.Empty(), null) { _imported = true };

    /// <summary>Opens a file. Throws <see cref="TrcLoadException"/> or an I/O exception.</summary>
    public static DesignDocumentSession Open(string path)
    {
        string full = Path.GetFullPath(path);
        byte[] bytes = File.ReadAllBytes(full);
        var (source, doc) = TrcSource.Load(bytes);
        return new DesignDocumentSession(doc, source, full);
    }

    // ── Editing ───────────────────────────────────────────────────────────

    /// <summary>
    /// Applies <paramref name="edit"/> to the model as one undoable step. When the edit
    /// leaves the model as it was, nothing is recorded (inspecting never dirties).
    /// Edits with the same <paramref name="kind"/> and non-null <paramref name="groupKey"/>
    /// in a row form a single undo step.
    /// </summary>
    public bool Edit(string kind, string label, Action<DesignDocument> edit, string groupKey = null)
    {
        BeginEdit(kind, label, groupKey);
        try
        {
            edit(Document);
        }
        catch
        {
            // Restore the state before the failed edit; the exception goes to the caller.
            Document = _txBefore;
            _history.Cancel();
            _txBefore = null;
            Changed?.Invoke();
            throw;
        }
        return EndEdit();
    }

    /// <summary>
    /// Starts an edit made directly on <see cref="Document"/> (for example by the design
    /// surface while the mouse drags). Finish it with <see cref="EndEdit"/>.
    /// </summary>
    public void BeginEdit(string kind, string label, string groupKey = null)
    {
        _txBefore = Document.Clone();
        _txCanonical = Canonical(Document);
        _history.Begin(kind, label, groupKey, _txBefore);
    }

    /// <summary>Records the edit begun by <see cref="BeginEdit"/>; returns false when nothing changed.</summary>
    public bool EndEdit()
    {
        if (_txBefore == null) return false;
        bool changed = !string.Equals(_txCanonical, Canonical(Document), StringComparison.Ordinal);
        _txBefore = null;
        if (!changed)
        {
            _history.Cancel();
            return false;
        }
        _history.Commit();
        Changed?.Invoke();
        return true;
    }

    /// <summary>Abandons the edit begun by <see cref="BeginEdit"/> and restores the state before it.</summary>
    public void CancelEdit()
    {
        if (_txBefore == null) return;
        Document = _txBefore;
        _txBefore = null;
        _history.Cancel();
        Changed?.Invoke();
    }

    /// <summary>Ends keyboard grouping, so the next nudge starts a new undo step.</summary>
    public void BreakUndoGroup() => _history.BreakGroup();

    private static string Canonical(DesignDocument doc)
        => new AstFormatter().Format(TrcModelMapper.ToAst(doc));

    public bool Undo()
    {
        var state = _history.Undo(Document.Clone());
        if (state == null) return false;
        Document = state.Clone();
        Changed?.Invoke();
        return true;
    }

    public bool Redo()
    {
        var state = _history.Redo(Document.Clone());
        if (state == null) return false;
        Document = state.Clone();
        Changed?.Invoke();
        return true;
    }

    // ── Text, validation, saving ──────────────────────────────────────────

    /// <summary>The source text the document would be saved as (throws <see cref="TrcWriteException"/>).</summary>
    public string RenderText() => Source.Render(Document).Text;

    /// <summary>
    /// Compiler diagnostics of the current model (undefined commands, broken links,
    /// invalid ranges …), without writing anything.
    /// </summary>
    public IReadOnlyList<Diagnostic> Validate()
    {
        string text;
        try
        {
            text = RenderText();
        }
        catch (TrcWriteException ex)
        {
            return new[] { new Diagnostic("TRC0000", ex.Message, 0, 0) };
        }
        var (ast, diagnostics) = TrcSource.Parse(text);
        if (diagnostics.Count == 0)
            new Builder(diagnostics).Build(ast);
        return diagnostics;
    }

    /// <summary>
    /// Writes the document to its file. Throws <see cref="InvalidOperationException"/> for an
    /// untitled document, <see cref="TrcWriteException"/> when the text cannot be produced
    /// safely, <see cref="SafeFileWriteException"/> when the file cannot be written.
    /// </summary>
    public void Save()
    {
        if (FilePath == null) throw new InvalidOperationException("The document has no file name yet; use Save As.");
        WriteTo(FilePath);
    }

    /// <summary>
    /// Writes the document to <paramref name="path"/> and makes it the document's file.
    /// An existing different file is replaced only when <paramref name="overwrite"/> is true
    /// (the caller asks the user); otherwise <see cref="IOException"/> is thrown.
    /// </summary>
    public void SaveAs(string path, bool overwrite)
    {
        string full = Path.GetFullPath(path);
        bool sameFile = FilePath != null && IsSameFile(full, FilePath);
        if (!sameFile && File.Exists(full) && !overwrite)
            throw new IOException($"'{full}' already exists.");
        WriteTo(full);
        FilePath = full;
    }

    /// <summary>
    /// Whether two full paths name the same file. Paths that differ only in letter case are
    /// the same file on a case-insensitive file system (Windows, macOS by default) but two
    /// different files on a case-sensitive one (Linux): the folder listing tells which.
    /// </summary>
    private static bool IsSameFile(string a, string b)
    {
        if (string.Equals(a, b, StringComparison.Ordinal)) return true;
        if (!string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return false;
        string nameA = Path.GetFileName(a), nameB = Path.GetFileName(b);
        if (string.Equals(nameA, nameB, StringComparison.Ordinal))
            return OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();   // only the folder spelling differs
        try
        {
            // A case-insensitive folder stores one spelling; two listed spellings are two files.
            var names = Directory.EnumerateFiles(Path.GetDirectoryName(a)).Select(Path.GetFileName).ToHashSet(StringComparer.Ordinal);
            return !(names.Contains(nameA) && names.Contains(nameB));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;   // when in doubt, treat it as another file: the caller then asks before overwriting
        }
    }

    private void WriteTo(string path)
    {
        var rendered = Source.Render(Document);
        byte[] bytes = rendered.Encode(rendered.Text);
        SafeFileWriter.Write(path, bytes, CreateBackup, temp =>
        {
            // Re-read the written file through the normal loader: it must open as the same design.
            try
            {
                var (_, reread) = TrcSource.Load(File.ReadAllBytes(temp));
                return Canonical(reread) == Canonical(Document) ? null : "The written file does not read back as the same design.";
            }
            catch (TrcLoadException ex)
            {
                return "The written file does not read back: " + ex.Message;
            }
        });
        Source = rendered;
        _history.MarkSaved();
        _imported = false;
        Changed?.Invoke();
    }

    /// <summary>
    /// Re-reads the file, discarding unsaved changes and the undo history. Throws when the
    /// file cannot be opened; the current document then stays as it was.
    /// </summary>
    public void Reload()
    {
        if (FilePath == null) throw new InvalidOperationException("The document has no file to reload.");
        var (source, doc) = TrcSource.Load(File.ReadAllBytes(FilePath));
        Source = source;
        Document = doc;
        _history.Clear();
        Changed?.Invoke();
    }

    // ── Compilation ───────────────────────────────────────────────────────

    /// <summary>
    /// Compiles the current model (saved or not) to <paramref name="tvrPath"/>. The output
    /// is first written next to the destination and moved over it only when compilation
    /// succeeded, so a failed compile never damages an existing <c>.tvr</c>.
    /// </summary>
    public CompileResult CompileTo(string tvrPath)
    {
        string text = RenderText();
        string full = Path.GetFullPath(tvrPath);
        string dir = Path.GetDirectoryName(full);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            return Failed($"The folder '{dir}' does not exist.");

        string temp = Path.Combine(dir, "." + Path.GetFileName(full) + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp");
        try
        {
            var result = Compiler.CompileSource(text, temp);
            if (!result.Success) return result;
            // Same guarantees as saving the script: read-only or locked outputs are refused on
            // every platform, the output keeps its permissions, a failure keeps the old file.
            SafeFileWriter.Write(full, File.ReadAllBytes(temp), backup: false);
            return result;
        }
        catch (SafeFileWriteException ex)
        {
            return Failed(ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Failed($"Cannot write '{full}': {ex.Message}");
        }
        finally
        {
            try
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The temporary file stays; the destination is untouched.
            }
        }
    }

    private static CompileResult Failed(string message)
        => new(new List<Diagnostic> { new("TRC0000", message, 0, 0) }, 0);
}
