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

/// <summary>One theme as TVDemo lists it. <paramref name="Folder"/> is an external theme's folder, which stays the same
/// when its file becomes unreadable and the entry gets another id.</summary>
internal sealed record DemoThemeInfo(string Id, string Name, string Source, bool Valid, string Detail, string? Folder = null);

/// <summary>The narrow theme seam TVDemo uses (PresentationThemeController over the public IPresentationThemeService).</summary>
internal interface IDemoThemeController
{
    IReadOnlyList<DemoThemeInfo> Themes { get; }
    string ActiveId { get; }

    /// <summary>The id of the entry the active theme is listed under: another one than <see cref="ActiveId"/> while its
    /// file is invalid and the last good version stays on screen.</summary>
    string ActiveEntryId => ActiveId;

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
                DeskTop?.ForEachView(v => (v as ThemeDialog)?.Refresh(message, toActive: !ok));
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
        dialog.CentreIn(DeskTop.size);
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
/// <para>A theme with a font-owned grid changes the number of cells on the screen while the dialog is open. The dialog
/// then stays where it is if it still fits, else it moves into the desktop. On a desktop smaller than its usual size it
/// gets smaller, down to <see cref="MinW"/> x <see cref="MinH"/>, and it grows back with the desktop.</para>
/// </remarks>
internal sealed class ThemeDialog : TDialog
{
    public const int W = 66, H = 20;
    public const int MinW = 36, MinH = 13;
    private readonly IDemoThemeController _themes;
    private readonly Action _commandsChanged;
    private readonly ThemeList _list;
    private readonly DetailsList _details;
    private readonly TParamText _status;
    private readonly TScrollBar _listBar, _detailsBar;
    private readonly TLabel _detailsLabel;
    private readonly TButton _apply, _reload, _rescan, _close;
    private IReadOnlyList<DemoThemeInfo> _entries = [];
    private string _message = "";

    public ThemeDialog(IDemoThemeController themes, Action commandsChanged)
        : base(new TRect(0, 0, W, H), "Theme")
    {
        _themes = themes;
        _commandsChanged = commandsChanged;

        // The bounds of the usual size; Arrange has them for every other one.
        _listBar = new TScrollBar(new TRect(37, 2, 38, 12));
        Insert(_listBar);
        _list = new ThemeList(new TRect(2, 2, 37, 12), _listBar, ShowDetails);
        Insert(_list);
        Insert(new TLabel(new TRect(1, 1, 20, 2), "~T~hemes", _list));
        _detailsBar = new TScrollBar(new TRect(63, 2, 64, 12));
        Insert(_detailsBar);
        _details = new DetailsList(new TRect(39, 2, 63, 12), _detailsBar);
        Insert(_details);
        // Not D: the menu bar sees Alt+D first and opens Demo.
        _detailsLabel = new TLabel(new TRect(38, 1, 50, 2), "Detai~l~s", _details);
        Insert(_detailsLabel);
        _status = new TParamText(new TRect(2, 13, 64, 16), "", 0);
        Insert(_status);
        _apply = new TButton(new TRect(2, 17, 14, 19), "~A~pply", ThemeCmd.Apply, ButtonConstants.bfDefault);
        _reload = new TButton(new TRect(15, 17, 34, 19), "~R~eload current", ThemeCmd.Reload, ButtonConstants.bfNormal);
        _rescan = new TButton(new TRect(35, 17, 52, 19), "Re~s~can folder", ThemeCmd.Rescan, ButtonConstants.bfNormal);
        _close = new TButton(new TRect(53, 17, 64, 19), "~C~lose", Views.cmCancel, ButtonConstants.bfNormal);
        foreach (TButton button in new[] { _apply, _reload, _rescan, _close }) Insert(button);
        Refresh(themes.Status);
        _list.Select();
    }

    /// <summary>The listed themes (tests).</summary>
    internal IReadOnlyList<DemoThemeInfo> Entries => _entries;

    internal ThemeList List => _list;

    /// <summary>The focused theme's details, wrapped (tests).</summary>
    internal DetailsList Details => _details;

    internal string StatusText { get { _status.GetText(out string s); return s; } }

    /// <summary>The middle of a desktop of this size, as large as it can be there.</summary>
    public void CentreIn(TPoint desk)
    {
        TRect fitted = Fitted(new TPoint(0, 0), desk);
        fitted.Move((Math.Max(0, desk.x - fitted.b.x)) / 2, (Math.Max(0, desk.y - fitted.b.y)) / 2);
        ChangeBounds(fitted);
    }

    // The usual size or what there is of it, moved only as far as it must be to lie in the desktop. On a desktop smaller
    // than the minimum the top left corner stays in sight, with the title, the close mark and the list.
    private static TRect Fitted(TPoint at, TPoint desk)
    {
        int w = Math.Clamp(desk.x, MinW, W), h = Math.Clamp(desk.y, MinH, H);
        int x = Math.Clamp(at.x, 0, Math.Max(0, desk.x - w)), y = Math.Clamp(at.y, 0, Math.Max(0, desk.y - h));
        return new TRect(x, y, x + w, y + h);
    }

    // The minimum also where the desktop is smaller, or moving the window there would shrink it further.
    public override void SizeLimits(ref TPoint min, ref TPoint max)
    {
        base.SizeLimits(ref min, ref max);
        min = new TPoint(MinW, MinH);
        max = new TPoint(Math.Max(max.x, MinW), Math.Max(max.y, MinH));
    }

    private TPoint _place;
    private TPoint? _pushedTo;

    // The desktop asks this when its own size changed, and only then. It computes; nothing is applied or announced.
    public override void CalcBounds(ref TRect bounds, TPoint delta)
    {
        if (owner is { } desk)
        {
            // Where the user or CentreIn put the dialog, not where a smaller desktop has pushed it since: it goes back
            // there when the desktop grows again.
            if (_pushedTo != origin) _place = origin;
            bounds = Fitted(_place, desk.size);
            _pushedTo = bounds.a;
        }
        else base.CalcBounds(ref bounds, delta);
    }

    public override void ChangeBounds(TRect bounds)
    {
        TPoint before = size;
        base.ChangeBounds(bounds);
        if (size != before) Arrange();
    }

    // The two lists share the width, the buttons take a second row where one is too narrow, and in little height the
    // status has one row (a longer message is whole in the details).
    private void Arrange()
    {
        int w = size.x, h = size.y;
        bool oneRow = w >= W;
        int buttons = oneRow ? h - 3 : h - 5;
        int statusRows = buttons - 1 - 3 - 1 - 2 >= 5 ? 3 : 1;
        int status = buttons - 1 - statusRows, bottom = status - 1, split = w * 37 / W;
        Lock();
        _listBar.Locate(new TRect(split, 2, split + 1, bottom));
        _list.Locate(new TRect(2, 2, split, bottom));
        _detailsLabel.Locate(new TRect(split + 1, 1, split + 13, 2));
        _detailsBar.Locate(new TRect(w - 3, 2, w - 2, bottom));
        _details.Locate(new TRect(split + 2, 2, w - 3, bottom));
        _status.Locate(new TRect(2, status, w - 2, status + statusRows));
        _apply.MoveTo(2, buttons);
        _reload.MoveTo(15, buttons);
        _rescan.MoveTo(oneRow ? 35 : 2, h - 3);
        _close.MoveTo(oneRow ? 53 : 20, h - 3);
        _list.KeepInSight();
        // Wrapped again for the new width, with a message that no longer fits its rows in front.
        string text = _details.Text;
        _details.Show(TooLong(_message) && !text.StartsWith(_message, StringComparison.Ordinal) ? $"{_message}\n\n{text}" : text);
        Unlock();
        DrawView();
    }

    private bool TooLong(string message) =>
        message.Length > 0 && DetailsList.Wrap(message, _status.size.x).Count > _status.size.y;

    /// <summary>Rebuilds the list from the controller (active mark, validity) and shows <paramref name="message"/>.</summary>
    /// <param name="message">The outcome to report.</param>
    /// <param name="toActive">Focuses the active theme's entry: after a failed reload, which is about that one.</param>
    public void Refresh(string message, bool toActive = false)
    {
        DemoThemeInfo? focused = _list.focused >= 0 && _list.focused < _entries.Count ? _entries[_list.focused] : null;
        _entries = _themes.Themes;
        string active = _themes.ActiveEntryId;
        var items = new TStringCollection();
        foreach (DemoThemeInfo t in _entries)
        {
            // "!": this theme is on screen, in its last good version, and its file cannot be used now.
            char mark = t.Id != active ? ' ' : t.Valid ? TSharpVisionGlyphs.RadioChecked : '!';
            items.Insert($"({mark}) {t.Name}{(t.Valid ? "" : "  [invalid]")}");
        }
        _list.NewList(items);
        // The same entry, or the one its folder has now (a broken file changes the id), else the active theme's: never
        // just the first one, which the next Enter would apply.
        int index = toActive ? -1 : IndexOf(t => t.Id == focused?.Id);
        if (index < 0 && !toActive && focused?.Folder is { } folder) index = IndexOf(t => t.Folder == folder);
        if (index < 0) index = Math.Max(0, IndexOf(t => t.Id == active));
        if (_entries.Count > 0) _list.FocusItem(index);
        ShowDetails(index);
        _message = message;
        _status.SetText(message);
        // A message longer than its rows is read whole in the details.
        if (TooLong(message)) _details.Show($"{message}\n\n{Describe(index)}");
        _commandsChanged();
    }

    private int IndexOf(Func<DemoThemeInfo, bool> wanted)
    {
        for (int i = 0; i < _entries.Count; i++)
            if (wanted(_entries[i])) return i;
        return -1;
    }

    private void ShowDetails(int index) => _details.Show(Describe(index));

    private string Describe(int index)
    {
        if (index < 0 || index >= _entries.Count) return "";
        DemoThemeInfo t = _entries[index];
        string name = t.Name.Length > 28 ? t.Name + "\n" : ""; // cut in the list
        return $"{name}{t.Id}\n{t.Source}{(t.Valid ? "" : ", invalid")}\n\n{t.Detail}";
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
                    (bool ok, string message) = _themes.Reload();
                    Refresh(message, toActive: !ok);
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

    /// <summary>
    /// Text to read: the wrapped rows of a description or of a theme's diagnostics, as long as they are. Tab or Alt+L
    /// goes there, the arrow and page keys and the wheel scroll it.
    /// </summary>
    internal sealed class DetailsList(TRect bounds, TScrollBar bar) : TListViewer(bounds, 1, null, bar)
    {
        private List<string> _rows = [];

        /// <summary>The wrapped rows (tests).</summary>
        internal IReadOnlyList<string> Rows => _rows;

        /// <summary>What is shown, before wrapping.</summary>
        internal string Text { get; private set; } = "";

        public void Show(string text)
        {
            Text = text;
            _rows = Wrap(text, size.x - 1); // a list row starts with a blank
            topItem = 0;
            focused = 0;
            SetRange(_rows.Count);
            if (_rows.Count > 0) FocusItem(0);
            DrawView();
        }

        public override string GetText(int item, int maxLen) => item >= 0 && item < _rows.Count ? _rows[item] : "";

        // It has no choice to mark: the bar shows only while the keys scroll it.
        public override bool IsSelected(int item) => false;

        internal static List<string> Wrap(string text, int width)
        {
            var rows = new List<string>();
            foreach (string line in text.ReplaceLineEndings("\n").Split('\n'))
            {
                string rest = line.TrimEnd();
                while (rest.Length > width)
                {
                    int cut = rest.LastIndexOf(' ', width);
                    if (cut <= 0) cut = char.IsHighSurrogate(rest[width - 1]) ? width - 1 : width; // a path, a key
                    rows.Add(rest[..cut].TrimEnd());
                    rest = rest[cut..].TrimStart();
                }
                rows.Add(rest);
            }
            return rows;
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

        /// <summary>After a change of height: the focused row in sight, no row empty below the last. The focus stays.</summary>
        public void KeepInSight()
        {
            if (range <= 0 || size.y <= 0) return;
            topItem = Math.Clamp(topItem, 0, Math.Max(0, range - size.y));
            SetRange(range); // the scroll bar's page
            base.FocusItem(focused);
            DrawView(); // another first row with the same focus is not drawn by any of these
        }
    }
}
