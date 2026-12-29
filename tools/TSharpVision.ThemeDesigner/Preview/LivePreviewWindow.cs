using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.HelpSystem;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.ThemeDesigner.Preview;

/// <summary>
/// The live preview's window: in the editor's own look, with two lines of truth about what the sample shows, and the
/// sample in the edited theme. The sample is a picture (TV20-R3a.0): the window takes the keys and the mouse, not it.
/// </summary>
internal sealed class LivePreviewWindow : TDialog
{
    private const int SampleTop = 3;

    private readonly Action<LivePreviewWindow> _closed;
    private readonly FileStream _helpStream;
    private readonly THelpFile _helpFile;
    private readonly TParamText _state, _note;
    private bool _shutDown;

    /// <param name="bounds">On the desktop.</param>
    /// <param name="closed">Called when the window is gone.</param>
    /// <param name="scratchDirectory">This process's own folder, for the sample's empty help file.</param>
    public LivePreviewWindow(TRect bounds, Action<LivePreviewWindow> closed, string scratchDirectory)
        : base(bounds, "Live preview")
    {
        _closed = closed;
        helpCtx = HelpTopics.LivePreview;
        flags = (byte)(Tv.wfMove | Tv.wfClose);
        options |= Tv.ofFirstClick; // the close box answers the click that came from the editor
        // The help viewer needs a help file object: an empty one that deletes itself, in no theme's folder.
        _helpStream = new FileStream(Path.Combine(scratchDirectory, $".sample-{Guid.NewGuid():N}.hlp"),
            FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 4096, FileOptions.DeleteOnClose);
        THelpFile.RegisterStreamableTypes();
        _helpFile = new THelpFile(new Fpstream(_helpStream));

        _state = new TParamText(new TRect(1, 1, size.x - 1, 2), "", 0) { growMode = Tv.gfGrowHiX };
        _note = new TParamText(new TRect(1, 2, size.x - 1, 3), "", 0) { growMode = Tv.gfGrowHiX };
        Insert(_state);
        Insert(_note);
        View = new StyledThemePreviewView(new TRect(1, SampleTop, size.x - 1, size.y - 1),
            root => LiveSample.Compose(root, _helpFile))
        {
            growMode = (byte)(Tv.gfGrowHiX | Tv.gfGrowHiY),
        };
        Insert(View);
    }

    public StyledThemePreviewView View { get; }

    /// <summary>The first line: what is shown.</summary>
    public string StateText { get; private set; } = "";

    /// <summary>The second: what is not.</summary>
    public string NoteText { get; private set; } = "";

    // TV20-R2c: the sample is laid out in the preview's own cells, which need not be the window's.
    public (bool Menu, bool Details) SampleShows => View.Diagnostics is { } d
        ? LiveSample.Shows(d.Columns, d.Rows)
        : LiveSample.Shows(View.size.x, View.size.y);

    public void Say(string state, string note)
    {
        if (state != StateText)
        {
            StateText = state;
            _state.SetText(Fit(state, _state.size.x));
        }
        if (note != NoteText)
        {
            NoteText = note;
            _note.SetText(Fit(note, _note.size.x));
        }
    }

    public override void ChangeBounds(TRect bounds)
    {
        base.ChangeBounds(bounds);
        if (_shutDown || _state == null) return;
        _state.SetText(Fit(StateText, _state.size.x));
        _note.SetText(Fit(NoteText, _note.size.x));
    }

    public override void HandleEvent(ref TEvent @event)
    {
        if (@event.What == Constants.Events.evCommand && @event.message.command == Tv.cmCancel && (state & Tv.sfModal) == 0)
        {
            ClearEvent(ref @event);
            Close();
            return;
        }
        base.HandleEvent(ref @event);
    }

    public override void ShutDown()
    {
        if (_shutDown) return;
        _shutDown = true;
        View.ShutDown();
        base.ShutDown();
        _helpStream.Dispose();
        _closed(this);
    }

    // One row: the start of a message says what it is.
    private static string Fit(string text, int width)
    {
        text = text.Replace('\n', ' ');
        int room = width - 1;
        return room > 1 && text.Length > room ? text[..(room - 1)] + "…" : text;
    }
}
