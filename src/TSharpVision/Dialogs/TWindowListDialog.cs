using TSharpVision.Constants;

namespace TSharpVision;

// The reusable Window List. It lists a desktop's shown windows and its
// minimized windows from the desktop's own child ring, and switches to, restores or minimizes the chosen one. Core
// supplies only the dialog and its entry points; an application decides how to open it (TVDemo: Window > Window
// list..., Alt+0), so no Core application gains a menu item or accelerator.

/// <summary>How a window is listed by <see cref="TWindowListDialog"/>.</summary>
public enum TWindowListState
{
    /// <summary>Shown at its own size.</summary>
    Normal,
    /// <summary>Shown and zoomed to its maximum size (<see cref="Views.wfZoom"/>).</summary>
    Zoomed,
    /// <summary>Minimized (<see cref="TWindow.IsMinimized"/>).</summary>
    Minimized,
}

/// <summary>One row of <see cref="TWindowListDialog"/>: a desktop window, its state and the text it is listed with.</summary>
public sealed class TWindowListEntry
{
    /// <summary>Creates a row for <paramref name="window"/>.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="window"/> or <paramref name="text"/> is null.</exception>
    public TWindowListEntry(TWindow window, string text, TWindowListState state)
    {
        Window = window ?? throw new ArgumentNullException(nameof(window));
        Text = text ?? throw new ArgumentNullException(nameof(text));
        State = state;
    }

    /// <summary>The listed window.</summary>
    public TWindow Window { get; }

    /// <summary>The row text: the window's number and title (made distinct among equal titles) and its state.</summary>
    public string Text { get; }

    /// <summary>The window's state when the list was read.</summary>
    public TWindowListState State { get; }
}

/// <summary>
/// Modal Window List of a <see cref="TDeskTop"/>: its shown selectable windows front to back, then its minimized
/// windows. <b>Switch to</b> (Enter, double-click) restores a minimized window or focuses a shown one, <b>Minimize</b>
/// minimizes the selected window when it permits it, <b>Cancel</b> (Esc) changes nothing.
/// </summary>
/// <remarks>
/// <para>The dialog only chooses: it ends with <see cref="Views.cmOK"/>, <see cref="Views.cmWindowListMinimize"/> or
/// <see cref="Views.cmCancel"/>, and <see cref="ApplyAction"/> changes the chosen window after the dialog has left the
/// desktop, so no window changes state under a modal view. <see cref="Run"/> does both. It works with the keyboard alone,
/// also when every window is minimized, and the dialog itself is never minimizable.</para>
/// <para>Windows an application hid itself (<see cref="TView.Hide"/>), modal views, non-window views and the list
/// itself are never listed. Text is localized through <see cref="TSharpVisionIntl"/> (<c>WinList_*</c> keys).</para>
/// </remarks>
public class TWindowListDialog : TDialog
{
    /// <summary>The largest size of the dialog (it shrinks to a smaller desktop, down to 40 by 12).</summary>
    public const int MaxWidth = 56, MaxHeight = 17;

    private readonly TListBox _list;

    /// <summary>Creates the list of <paramref name="desktop"/>'s windows, starting on its current window (else on the
    /// front shown window, or the first minimized window when none is shown).</summary>
    /// <exception cref="ArgumentNullException"><paramref name="desktop"/> is null.</exception>
    public TWindowListDialog(TDeskTop desktop)
        : this(Enumerate(desktop ?? throw new ArgumentNullException(nameof(desktop))), Bounds(desktop))
    {
        // Otherwise row 0: the front shown window, or the first minimized one when none is shown.
        int start = EntryIndexOf(desktop.current);
        if (start > 0) SelectIndex(start);
    }

    private TWindowListDialog(IReadOnlyList<TWindowListEntry> entries, TRect bounds)
        : base(bounds, TSharpVisionIntl.Get("WinList_Title", "Window List"))
    {
        Entries = entries;
        options |= Views.ofCentered;
        int w = size.x, h = size.y;
        var bar = new TScrollBar(new TRect(w - 4, 3, w - 3, h - 5));
        Insert(bar);
        _list = new TListBox(new TRect(3, 3, w - 4, h - 5), 1, bar);
        var items = new TStringCollection();
        foreach (TWindowListEntry e in entries) items.Insert(e.Text);
        _list.NewList(items);
        Insert(new TLabel(new TRect(2, 2, w - 3, 3), TSharpVisionIntl.Get("WinList_Label_Windows", "~W~indows (front to back):"), _list));
        Insert(_list);
        if (entries.Count == 0)
            Insert(new TStaticText(new TRect(3, h - 5, w - 3, h - 4), TSharpVisionIntl.Get("WinList_Empty", "No windows are open.")));
        // Three equal buttons across the dialog (16 columns at the full width: room for the longest translation).
        int bw = (w - 8) / 3, x = 3;
        Insert(new TButton(new TRect(x, h - 3, x + bw, h - 1),
            TSharpVisionIntl.Get("WinList_Btn_SwitchTo", "~S~witch to"), Views.cmOK, ButtonConstants.bfDefault));
        x += bw + 1;
        Insert(new TButton(new TRect(x, h - 3, x + bw, h - 1),
            TSharpVisionIntl.Get("WinList_Btn_Minimize", "~M~inimize"), Views.cmWindowListMinimize, ButtonConstants.bfNormal));
        x += bw + 1;
        Insert(new TButton(new TRect(x, h - 3, x + bw, h - 1),
            TSharpVisionIntl.Get("Btn_Cancel", "~C~ancel"), Views.cmCancel, ButtonConstants.bfNormal));
        _list.Select();
    }

    /// <summary>The listed windows, in list order.</summary>
    public IReadOnlyList<TWindowListEntry> Entries { get; }

    /// <summary>The index of the selected row, or -1 when the list is empty.</summary>
    public int SelectedIndex => Entries.Count == 0 ? -1 : Math.Clamp(_list.focused, 0, Entries.Count - 1);

    /// <summary>The selected row, or null when the list is empty.</summary>
    public TWindowListEntry? Selected => SelectedIndex < 0 ? null : Entries[SelectedIndex];

    /// <summary>Selects row <paramref name="index"/> (clamped to the list).</summary>
    public void SelectIndex(int index)
    {
        if (Entries.Count > 0) _list.FocusItemNum(Math.Clamp(index, 0, Entries.Count - 1));
    }

    private int EntryIndexOf(TView? window)
    {
        for (int i = 0; i < Entries.Count; i++)
            if (ReferenceEquals(Entries[i].Window, window)) return i;
        return -1;
    }

    private static TRect Bounds(TGroup desktop) =>
        new(0, 0, Math.Clamp(desktop.size.x - 2, 40, MaxWidth), Math.Clamp(desktop.size.y - 2, 12, MaxHeight));

    /// <inheritdoc />
    public override void HandleEvent(ref TEvent @event)
    {
        base.HandleEvent(ref @event);
        if (@event.What == Events.evCommand && @event.message.command == Views.cmWindowListMinimize)
        {
            EndModal(Views.cmWindowListMinimize);
            ClearEvent(ref @event);
        }
        else if (@event.What == Events.evBroadcast && @event.message.command == Views.cmListItemSelected
                 && ReferenceEquals(@event.message.infoPtr, _list))
        {
            EndModal(Views.cmOK);
            ClearEvent(ref @event);
        }
    }

    /// <summary>How <paramref name="window"/> is listed: minimized, zoomed to its maximum size, or normal.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="window"/> is null.</exception>
    public static TWindowListState StateOf(TWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (window.IsMinimized) return TWindowListState.Minimized;
        if ((window.flags & Views.wfZoom) != 0)
        {
            TPoint min = default, max = default;
            window.SizeLimits(ref min, ref max);
            if (window.size == max) return TWindowListState.Zoomed;
        }
        return TWindowListState.Normal;
    }

    /// <summary>
    /// The rows for <paramref name="desktop"/>: its shown selectable windows front to back, then its minimized windows in
    /// desktop order, read in one pass over the desktop's child ring. Equal titles get a " (2)", " (3)"... suffix; a
    /// numbered window is prefixed with its number. Empty for a null desktop.
    /// </summary>
    public static IReadOnlyList<TWindowListEntry> Enumerate(TGroup? desktop)
    {
        if (desktop == null) return [];
        var shown = new List<TWindow>();
        var minimized = new List<TWindow>();
        for (TView? p = desktop.First(); p != null; p = p.NextView())
        {
            if (p is not TWindow w || (w.state & Views.sfModal) != 0) continue;
            if (w.IsMinimized) minimized.Add(w);
            else if ((w.state & Views.sfVisible) != 0 && (w.options & Views.ofSelectable) != 0) shown.Add(w);
        }
        shown.AddRange(minimized);
        string untitled = TSharpVisionIntl.Get("WinList_Untitled", "(untitled)");
        string item = TSharpVisionIntl.Get("WinList_Item", "{0} - {1}");
        string duplicate = TSharpVisionIntl.Get("WinList_Duplicate", "{0} ({1})");
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var entries = new List<TWindowListEntry>(shown.Count);
        foreach (TWindow w in shown)
        {
            string title = w.GetTitle(short.MaxValue) is { Length: > 0 } t ? t : untitled;
            if (w.number != Views.wnNoNumber && w.number != 0) title = $"{w.number} {title}";
            int n = seen.TryGetValue(title, out int c) ? c + 1 : 1;
            seen[title] = n;
            string distinct = n > 1 ? string.Format(duplicate, title, n) : title;
            TWindowListState state = StateOf(w);
            entries.Add(new TWindowListEntry(w, string.Format(item, distinct, StateText(state)), state));
        }
        return entries;
    }

    private static string StateText(TWindowListState state) => state switch
    {
        TWindowListState.Zoomed => TSharpVisionIntl.Get("WinList_State_Zoomed", "Zoomed"),
        TWindowListState.Minimized => TSharpVisionIntl.Get("WinList_State_Minimized", "Minimized"),
        _ => TSharpVisionIntl.Get("WinList_State_Normal", "Normal"),
    };

    /// <summary>
    /// Applies the command a Window List ended with to <paramref name="window"/>, after the dialog has left the desktop:
    /// <see cref="Views.cmOK"/> restores a minimized window or focuses a shown one; <see cref="Views.cmWindowListMinimize"/>
    /// minimizes it. Returns null when it was applied (or there was nothing to do: Cancel, no window, already minimized),
    /// else the localized reason it was refused: the window is no longer on <paramref name="desktop"/>, or it cannot be
    /// minimized (<see cref="TWindow.Minimize"/> returned false). A refused request changes nothing.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="desktop"/> is null.</exception>
    public static string? ApplyAction(TDeskTop desktop, ushort command, TWindow? window)
    {
        ArgumentNullException.ThrowIfNull(desktop);
        if (window == null || (command != Views.cmOK && command != Views.cmWindowListMinimize)) return null;
        // The window may have closed meanwhile: act only on a window still on this desktop.
        if (!ReferenceEquals(window.owner, desktop))
            return TSharpVisionIntl.Get("WinList_Err_Closed", "The window is no longer open.");
        if (command == Views.cmOK)
        {
            if (window.IsMinimized) window.Restore();
            else window.Focus();
            return null;
        }
        if (window.IsMinimized || window.Minimize()) return null;
        return string.Format(TSharpVisionIntl.Get("WinList_Err_CannotMinimize", "\"{0}\" cannot be minimized."),
            window.GetTitle(short.MaxValue));
    }

    /// <summary>
    /// Opens the Window List of <paramref name="desktop"/> modally, then applies the choice (<see cref="ApplyAction"/>);
    /// a refusal is shown in a message box. Returns the command the list ended with.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="desktop"/> is null.</exception>
    public static ushort Run(TDeskTop desktop)
    {
        ArgumentNullException.ThrowIfNull(desktop);
        var dialog = new TWindowListDialog(desktop);
        ushort result;
        TWindow? chosen;
        try
        {
            result = desktop.ExecView(dialog);
            chosen = dialog.Selected?.Window;
        }
        finally { dialog.ShutDown(); }
        if (ApplyAction(desktop, result, chosen) is { } refusal)
            MsgBox.MessageBox(desktop, refusal, MsgBox.mfInformation | MsgBox.mfOKButton);
        return result;
    }
}
