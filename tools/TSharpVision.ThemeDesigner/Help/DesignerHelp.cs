using TSharpVision.Constants;
using TSharpVision.Drivers;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.ThemeDesigner.HelpSystem;

/// <summary>
/// The Designer's manual: <c>Help/theme-designer.hlp</c> beside the executable, in one modal help window over whatever
/// asked for it. Modal, so that closing it returns to exactly the control that had the focus, in a dialog too, and
/// nothing can be edited under it. The file is opened on first use and read only when a topic is shown or on the first
/// search.
/// </summary>
internal sealed class DesignerHelp(Func<IPresentationThemeService?> themes) : IDisposable
{
    public const string FileName = "theme-designer.hlp";

    private THelpCollection? _help;

    /// <summary>Where the manual is looked for. A test points it elsewhere.</summary>
    internal string ManualPath { get; set; } = Path.Combine(AppContext.BaseDirectory, "Help", FileName);

    public DesignerHelpWindow? Window { get; private set; }

    /// <summary>Shows a topic, in the open window when there is one.</summary>
    /// <param name="desk">The desktop.</param>
    /// <param name="context">The topic. One the manual does not have shows the Contents.</param>
    /// <param name="search">Ask for the words to search at once.</param>
    public void Show(TDeskTop desk, ushort context, bool search = false)
    {
        if (Window is { } open)
        {
            // Not under one of its own search dialogs.
            if (ReferenceEquals(desk.current, open)) open.Show(context);
            return;
        }
        if (Manual(desk) is not { } manual) return;
        if (manual.FindContext(context) == null) context = HelpTopics.Contents;

        var window = new DesignerHelpWindow(manual, context, desk.size, PageColors());
        Window = window;
        try
        {
            if (search)
            {
                TEvent find = default;
                find.What = Events.evCommand;
                find.message.command = Tv.cmHelpSearch;
                desk.PutEvent(ref find); // the first event of the window's own loop
            }
            desk.ExecView(window);
        }
        finally
        {
            Window = null;
            window.ShutDown();
        }
    }

    public void Dispose()
    {
        _help?.Dispose();
        _help = null;
    }

    // The Designer's own choice: a light yellow page in the two modern looks. Every other look, a previewed theme
    // included, keeps its own help colors.
    private THelpColors? PageColors() =>
        themes()?.ActiveThemeId is "modern-light" or "modern-dark" ? THelpColors.LightYellow : null;

    private THelpCollection? Manual(TDeskTop desk)
    {
        if (_help != null) return _help;
        var help = new THelpCollection();
        try
        {
            help.Open(ManualPath, "Theme Designer");
            return _help = help;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            help.Dispose();
            MsgBox.MessageBox(desk, $"Help cannot be opened. The Designer needs Help/{FileName} next to its executable.\n{ex.Message}",
                (ushort)(MsgBox.mfError | MsgBox.mfOKButton));
            return null;
        }
    }
}
