using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.Editing;
using TSharpVision.ThemeDesigner.Views;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.ThemeDesigner.Preview;

/// <summary>
/// The live preview of the open document, unsaved edits and the picker's candidate included. It only reads: it takes
/// immutable snapshots from the document, and it never commits, saves, writes a theme, or applies one to the driver.
/// </summary>
internal sealed class LivePreview(string scratchDirectory)
{
    /// <summary>The desktop width from which the window has a place of its own beside the editor.</summary>
    public const int DockWidth = EditorWindow.MinWidth + 42;

    private const int MaxWidth = 78;

    private EditorWindow? _editor;
    private StyledThemeSnapshot? _committed; // the last good state of the document
    private string? _stale;                  // why that is not its state now
    private bool _candidate;
    private IReadOnlyList<StyledThemePreviewFinding>? _pushedFindings; // TV20-R2c: last list given to the session
    private string? _candidateInvalid;
    private (TRect Bounds, bool Shadow, TPoint Desk)? _undocked;
    private bool _quitting;
    private bool _pairBarShown;

    public LivePreviewWindow? Window { get; private set; }

    public bool IsDocked => _undocked != null;

    /// <summary>TV20-R2c: what the open preview renders with, or null without one.</summary>
    public StyledThemePreviewDiagnostics? Diagnostics => Window?.View.Diagnostics;

    /// <summary>The application shuts down: nothing is laid out or focused any more.</summary>
    public void Quit() => _quitting = true;

    /// <summary>
    /// F9: opens it beside the editor, which keeps the focus, or over it on a narrow screen. When it is open, brings
    /// the snapshot up to date and activates it. <see cref="Switch"/> is the way back.
    /// </summary>
    /// <exception cref="IOException">The window's scratch file cannot be created.</exception>
    public void Show(TDeskTop desk, EditorWindow editor)
    {
        if (Window is { } shown)
        {
            Refresh();
            shown.Select();
            return;
        }
        var bounds = Bounds(desk.size, out _, out bool beside);
        _pairBarShown = editor.PairBarShown;
        var window = new LivePreviewWindow(bounds, Closed, scratchDirectory);
        Window = window;
        Follow(editor);
        // Before it is inserted, so that its first frame already has the theme and its own place.
        Arrange(desk);
        if (beside)
        {
            // Inserting a selectable window makes it current for a moment, and deactivating the editor changes what
            // it shows (scroll bars). Beside it, the editor is never left.
            ushort options = window.options;
            window.options = (ushort)(options & ~Tv.ofSelectable);
            desk.Insert(window);
            window.options = options;
            editor.MakeFirst();
        }
        else desk.Insert(window);
        Refresh();
    }

    /// <summary>
    /// F6: selects the other of the two windows, which brings it to the front. Nothing is opened, closed, composed or
    /// refreshed.
    /// </summary>
    /// <returns>False when there is no preview.</returns>
    public bool Switch(TDeskTop desk, EditorWindow editor)
    {
        if (Window is not { } window) return false;
        if (ReferenceEquals(desk.current, window)) editor.Select();
        else window.Select();
        return true;
    }

    /// <summary>The document that is previewed.</summary>
    public void Follow(EditorWindow? editor)
    {
        if (ReferenceEquals(editor, _editor)) return;
        if (_editor is { } old)
        {
            old.Session.CandidateTried = null;
            if (old.Session.SetPreviewFindings([])) old.RefreshProblems();
            _pushedFindings = null;
        }
        _editor = editor;
        _undocked = null; // that was the other window's
        _committed = null;
        _stale = null;
        if (Window == null || editor == null) return;
        editor.Session.CandidateTried = Candidate;
        Refresh();
    }

    /// <summary>The document's committed state changed: an edit, undo, redo, save, revert, parent.</summary>
    public void Refresh()
    {
        if (Window is not { } window || _editor is not { } editor) return;
        _candidate = false;
        _candidateInvalid = null;
        EditSession session = editor.Session;
        try
        {
            _committed = session.Document.CreateSnapshot();
            // Text that is not a value yet is not in the document, so it cannot be shown.
            _stale = session.Problems.FirstOrDefault(problem => problem.IsError)?.Text;
        }
        catch (StyledThemeDocumentException ex)
        {
            _stale = ex.Errors.FirstOrDefault() ?? ex.Message;
        }
        window.View.Theme = _committed;
        Describe();
    }

    /// <summary>The two lines above the sample. Cheap; asked on idle for the selection and the renderer's report.</summary>
    public void Describe()
    {
        if (Window is not { } window || _editor is not { } editor) return;
        EditSession session = editor.Session;
        string state;
        if (_candidateInvalid is { } invalid) state = $"STALE: {invalid}";
        else if (_stale is { } stale) state = _committed == null ? $"No preview: {stale}" : $"STALE: {stale}";
        else if (_candidate) state = "Candidate: OK sets it, Cancel drops it";
        else state = session.IsDirty ? "Unsaved state, not the file" : "As saved";

        (bool menu, bool details) = window.SampleShows;
        // TV20-R2c: the renderer's findings join the Validation list (read only: no edit, no undo step, never saved),
        // once they describe what is shown now.
        // Only for the document's own state: a picker candidate or the last valid state behind a stale edit is not
        // the document, so its findings are not put in the document's list.
        IReadOnlyList<StyledThemePreviewFinding> findings = [];
        if (window.View.Diagnostics is { } diagnostics)
        {
            findings = diagnostics.Findings;
            bool document = !_candidate && _stale == null && _candidateInvalid == null;
            // The same list object again (the view caches it): nothing to compare, nothing allocated on idle.
            if (diagnostics.IsCurrent && document && !ReferenceEquals(findings, _pushedFindings))
            {
                _pushedFindings = findings;
                if (session.SetPreviewFindings(findings)) editor.RefreshProblems();
            }
        }
        // The selected property's hint always shows (R2a acceptance 2). What the renderer says (a font that did not open,
        // a finding on this property) takes the line only without a hint; with one, the first line points to Ctrl+T,
        // where, as in Validation, the whole text is readable.
        // The view's problem (no GPU, a failed draw, a theme font that did not open) says the preview is not exactly the
        // theme: it always takes the line, as before R2c. Otherwise the property's hint comes before a renderer finding
        // on that property, which then is pointed to on the first line (whole text in Ctrl+T and Validation).
        string key = editor.Current?.Key ?? "";
        string? finding = findings.FirstOrDefault(f => f.Property == key)?.Text;
        string hint = key.Length > 0 ? PreviewNotes.For(session.Document, key, menu, details,
            window.View.Diagnostics, stale: _stale != null || _candidateInvalid != null) : "";
        string note = window.View.Problem ?? (hint.Length > 0 ? hint : finding ?? "");
        if (window.View.Problem == null && hint.Length > 0 && finding != null) state += "; renderer note: Ctrl+T";
        if (note.Length == 0 && findings.Count > 0)
            note = $"{findings.Count} renderer {(findings.Count == 1 ? "finding" : "findings")} in Validation; Ctrl+T shows the typography.";
        window.Say(state, note);
    }

    /// <summary>The screen or the windows changed: beside the editor from <see cref="DockWidth"/> columns.</summary>
    public void Arrange(TDeskTop desk)
    {
        if (Window is not { } window || _editor is not { } editor || _quitting) return;
        TRect bounds = Bounds(desk.size, out int editorWidth, out bool beside);
        if (beside)
        {
            _undocked ??= (editor.GetBounds(), (editor.state & Tv.sfShadow) != 0, desk.size);
            // Side by side, neither may dim the other's edge: the sample's colours are what is judged.
            editor.SetState(Tv.sfShadow, false);
            window.SetState(Tv.sfShadow, false);
            editor.Locate(new TRect(0, 0, editorWidth, desk.size.y));
        }
        else
        {
            Undock(desk.size);
            window.SetState(Tv.sfShadow, true);
        }
        window.Locate(bounds);
    }

    /// <summary>
    /// Where the editor goes when the preview beside it closes, or null while they are not side by side. A window that
    /// replaces the editor starts there, so that closing the preview gives it back.
    /// </summary>
    public TRect? UndockedBounds(TPoint desk) => _undocked is { } before ? Restored(before.Bounds, before.Desk, desk) : null;

    private static TRect Restored(TRect bounds, TPoint then, TPoint now) => then == now ? bounds : new TRect(0, 0, now.x, now.y);

    public void Close() => Window?.Close();

    private void Closed(LivePreviewWindow window)
    {
        if (!ReferenceEquals(window, Window)) return;
        Window = null;
        _candidate = false;
        _committed = null;
        if (_editor is not { } editor) return;
        editor.Session.CandidateTried = null;
        if (editor.Session.SetPreviewFindings([]) && !_quitting) editor.RefreshProblems();
        _pushedFindings = null;
        if (!_quitting && editor.owner is { } desk)
        {
            Undock(desk.size);
            editor.Select();
            if (_pairBarShown) editor.RestorePairBar();
        }
        _editor = null;
    }

    private void Undock(TPoint desk)
    {
        if (_undocked is not { } before || _editor is not { } editor) return;
        _undocked = null;
        editor.Locate(Restored(before.Bounds, before.Desk, desk));
        editor.SetState(Tv.sfShadow, before.Shadow);
    }

    private static TRect Bounds(TPoint desk, out int editorWidth, out bool beside)
    {
        beside = desk.x >= DockWidth;
        int width = Math.Min(MaxWidth, beside ? desk.x - EditorWindow.MinWidth : desk.x);
        editorWidth = desk.x - width;
        return new TRect(desk.x - width, 0, desk.x, desk.y);
    }

    // The picker's transient layer. It ends with the next Refresh, which every end of the picker makes.
    private void Candidate(StyledThemeSnapshot? snapshot, string? invalid)
    {
        if (Window is not { } window) return;
        _candidateInvalid = invalid;
        if (snapshot != null)
        {
            _candidate = true;
            window.View.Theme = snapshot;
        }
        Describe();
    }
}
