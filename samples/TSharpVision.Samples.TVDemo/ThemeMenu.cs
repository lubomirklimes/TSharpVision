using TSharpVision.Constants;

namespace TSharpVision.Samples.TVDemo;

// Options/Theme... and Options/Reload current theme.
//
// TVDemo talks to themes only through IDemoThemeController, so these sources stay driver-agnostic (they are also
// compiled into TSharpVision.Tests, which does not reference the SDL driver). Program.cs installs
// PresentationThemeController, an adapter over Core's public IPresentationThemeService. As with
// Options/Physical palette, the items exist only when the active driver offers themes when the menu bar is built:
// other drivers show an unchanged Options menu.
//
// A theme switch changes only how the GPU presents the existing views: no view is recreated or redrawn, open dialogs
// keep focus, selection, values, cursor, scroll positions and z-order. Reload is an explicit command; nothing watches
// the themes folder.
internal static class ThemeCmd
{
    public const ushort Dialog = 380, Reload = 381, Apply = 382, Rescan = 383;
}

/// <summary>One theme as TVDemo lists it.</summary>
internal sealed record DemoThemeInfo(string Id, string Name, string Source, bool Valid, string Detail);

/// <summary>The narrow theme seam TVDemo uses (PresentationThemeController over the public IPresentationThemeService).</summary>
internal interface IDemoThemeController
{
    IReadOnlyList<DemoThemeInfo> Themes { get; }
    string ActiveId { get; }
    bool CanReload { get; }
    string Status { get; }
    string? Directory { get; }
    (bool Ok, string Message) Apply(string id);
    (bool Ok, string Message) Reload();
    (bool Ok, string Message) Rescan();
}

public partial class TVDemoApp
{
    /// <summary>Creates the theme controller for the active driver (null: themes unavailable). Set before the app is created.</summary>
    internal static Func<IDemoThemeController?>? ThemeControllerFactory { get; set; }

    private IDemoThemeController? _themeController;

    internal IDemoThemeController? ThemeController => _themeController;

    // Appends Theme... and Reload current theme after the given Options item when a controller exists.
    private TMenuItem WithThemeItems(TMenuItem first)
    {
        _themeController = ThemeControllerFactory?.Invoke();
        if (_themeController == null) return first;
        first.Next = new TMenuItem("~T~heme...", ThemeCmd.Dialog, Keys.kbNoKey);
        first.Next.Next = new TMenuItem("~R~eload current theme", ThemeCmd.Reload, Keys.kbNoKey);
        UpdateThemeCommands();
        return first;
    }

    // Reload is meaningful for external themes only.
    private void UpdateThemeCommands()
    {
        if (_themeController == null) return;
        if (_themeController.CanReload) EnableCommand(ThemeCmd.Reload);
        else DisableCommand(ThemeCmd.Reload);
    }

    private bool HandleThemeCommand(ushort command)
    {
        if (_themeController == null) return false;
        switch (command)
        {
            case ThemeCmd.Dialog:
                OpenThemeDialog();
                return true;
            case ThemeCmd.Reload:
            {
                (bool ok, string message) = _themeController.Reload();
                UpdateThemeCommands();
                DeskTop?.ForEachView(v => (v as ThemeDialog)?.Refresh(message));
                MsgBox.MessageBox(DeskTop!, message, (ushort)(MsgBox.mfOKButton | (ok ? MsgBox.mfInformation : MsgBox.mfError)));
                return true;
            }
            default:
                return false;
        }
    }

    private void OpenThemeDialog()
    {
        if (DeskTop == null || _themeController == null) return;
        ThemeDialog? open = null;
        DeskTop.ForEachView(v => open ??= v as ThemeDialog);
        if (open != null) { open.Select(); return; }
        var dialog = new ThemeDialog(_themeController, UpdateThemeCommands);
        dialog.MoveTo(Math.Max(0, (DeskTop.size.x - dialog.size.x) / 2), Math.Max(0, (DeskTop.size.y - dialog.size.y) / 2));
        DeskTop.Insert(DemoWindows.AllowMinimize(dialog));
    }
}

/// <summary>
/// Modeless theme chooser: built-in and discovered themes with their status, Apply (or Enter / double-click), Reload
/// current theme, Rescan folder. Stays open while the rest of TVDemo is used, so every demo can be tried per theme.
/// </summary>
/// <remarks>
/// Close is a <c>cmCancel</c> button, as in TVDemo's other modeless dialogs (<c>GrayGalleryDialog</c>): a
/// button's <c>cmClose</c> carries the button as <c>infoPtr</c>, which <c>TWindow</c> ignores, and <c>TDialog</c> ends
/// only a modal dialog on <c>cmCancel</c>. So the dialog closes itself on <c>cmCancel</c> while it is not modal (the
/// Close button by mouse, Enter or Alt+C, and Esc); run modally, <c>TDialog</c> ends it as usual. Closing never applies,
/// reloads or reverts a theme: the active theme stays whatever the last successful Apply chose.
/// </remarks>
internal sealed class ThemeDialog : TDialog
{
    public const int W = 66, H = 20;
    private readonly IDemoThemeController _themes;
    private readonly Action _commandsChanged;
    private readonly ThemeList _list;
    private readonly TParamText _details;
    private readonly TParamText _status;
    private IReadOnlyList<DemoThemeInfo> _entries = [];

    public ThemeDialog(IDemoThemeController themes, Action commandsChanged)
        : base(new TRect(0, 0, W, H), "Theme")
    {
        _themes = themes;
        _commandsChanged = commandsChanged;

        var bar = new TScrollBar(new TRect(37, 2, 38, 12));
        Insert(bar);
        _list = new ThemeList(new TRect(2, 2, 37, 12), bar, ShowDetails);
        Insert(_list);
        Insert(new TLabel(new TRect(1, 1, 20, 2), "~T~hemes", _list));
        Insert(new TStaticText(new TRect(40, 1, 64, 2), "Details"));
        _details = new TParamText(new TRect(40, 2, 64, 12), "", 0);
        Insert(_details);
        _status = new TParamText(new TRect(2, 13, 64, 16), "", 0);
        Insert(_status);
        Insert(new TButton(new TRect(2, 17, 14, 19), "~A~pply", ThemeCmd.Apply, ButtonConstants.bfDefault));
        Insert(new TButton(new TRect(15, 17, 34, 19), "~R~eload current", ThemeCmd.Reload, ButtonConstants.bfNormal));
        Insert(new TButton(new TRect(35, 17, 52, 19), "Re~s~can folder", ThemeCmd.Rescan, ButtonConstants.bfNormal));
        Insert(new TButton(new TRect(53, 17, 64, 19), "~C~lose", Views.cmCancel, ButtonConstants.bfNormal));
        Refresh(themes.Status);
        _list.Select();
    }

    /// <summary>The listed themes (tests).</summary>
    internal IReadOnlyList<DemoThemeInfo> Entries => _entries;

    internal ThemeList List => _list;

    internal string StatusText { get { _status.GetText(out string s); return s; } }

    /// <summary>Rebuilds the list from the controller (active mark, validity) and shows <paramref name="message"/>.</summary>
    public void Refresh(string message)
    {
        string? focusedId = _list.focused >= 0 && _list.focused < _entries.Count ? _entries[_list.focused].Id : null;
        _entries = _themes.Themes;
        var items = new TStringCollection();
        foreach (DemoThemeInfo t in _entries)
        {
            char mark = t.Id == _themes.ActiveId ? TSharpVisionGlyphs.RadioChecked : ' ';
            items.Insert($"({mark}) {t.Name}{(t.Valid ? "" : "  [invalid]")}");
        }
        _list.NewList(items);
        int index = 0;
        for (int i = 0; i < _entries.Count; i++)
            if (_entries[i].Id == (focusedId ?? _themes.ActiveId)) { index = i; break; }
        if (_entries.Count > 0) _list.FocusItem(index);
        ShowDetails(index);
        _status.SetText(message);
        _commandsChanged();
    }

    private void ShowDetails(int index)
    {
        if (index < 0 || index >= _entries.Count) { _details.SetText(""); return; }
        DemoThemeInfo t = _entries[index];
        _details.SetText($"{t.Id}\n{t.Source}{(t.Valid ? "" : ", invalid")}\n\n{t.Detail}");
    }

    public override void HandleEvent(ref TEvent ev)
    {
        if (ev.What == Events.evCommand)
        {
            switch (ev.message.command)
            {
                case ThemeCmd.Apply: ApplyFocused(); ClearEvent(ref ev); return;
                case ThemeCmd.Rescan: Refresh(_themes.Rescan().Message); ClearEvent(ref ev); return;
                case ThemeCmd.Reload:
                    Refresh(_themes.Reload().Message);
                    ClearEvent(ref ev);
                    return;
                case Views.cmCancel when (state & Views.sfModal) == 0:
                    ClearEvent(ref ev);
                    Close();
                    return;
            }
        }
        else if (ev.What == Events.evBroadcast && ev.message.command == Views.cmListItemSelected && ReferenceEquals(ev.message.infoPtr, _list))
        {
            ApplyFocused();
            ClearEvent(ref ev);
            return;
        }
        base.HandleEvent(ref ev);
    }

    private void ApplyFocused()
    {
        if (_list.focused < 0 || _list.focused >= _entries.Count) return;
        bool styled = DemoPresentation.Styled;
        Refresh(_themes.Apply(_entries[_list.focused].Id).Message);
        // Showcase dialogs pick their colours by presentation (ShowcasePalette.ClassicLook): redraw them once
        // when the switch crosses Classic <-> Styled. A switch between styled themes redraws nothing.
        if (styled != DemoPresentation.Styled)
        {
            TGroup top = this;
            while (top.owner != null) top = top.owner;
            top.Redraw();
        }
    }

    /// <summary>A list box that reports focus moves (details follow the keyboard; Enter / double-click applies).</summary>
    internal sealed class ThemeList(TRect bounds, TScrollBar bar, Action<int> focusChanged) : TListBox(bounds, 1, bar)
    {
        public override void FocusItem(int item)
        {
            base.FocusItem(item);
            focusChanged(item);
        }
    }
}
