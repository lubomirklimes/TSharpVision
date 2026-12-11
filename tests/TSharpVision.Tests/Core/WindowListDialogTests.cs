// Core's reusable Window List (TWindowListDialog) on a plain TApplication: enumeration from the desktop ring,
// states and distinct titles, default selection, the real modal run with the keyboard, refusals, stale windows, sizes
// down to small screens, and its eight translations (hot letters unique in each language).
using System.Text.RegularExpressions;
using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.Tests.Infrastructure;
using Xunit;
using static TSharpVision.Tests.Dialogs.ComboInput;

namespace TSharpVision.Tests.Core;

[Collection("NonParallel")]
public sealed class WindowListDialogTests : IDisposable
{
    private readonly DriverScope _driver;
    private readonly TApplication _app;

    public WindowListDialogTests() : this(80, 25) { }

    internal WindowListDialogTests(int cols, int rows)
    {
        _driver = new DriverScope((ushort)cols, (ushort)rows);
        ResetQueue();
        _app = new TApplication();
    }

    public void Dispose()
    {
        _app.ShutDown();
        ResetQueue();
        _driver.Dispose();
    }

    internal TDeskTop Desk => _app.DeskTop!;

    private static string TextOf(TStaticText t) { t.GetText(out string s); return s; }

    internal TWindow Open(string title, ushort number = Views.wnNoNumber, bool minimizable = true, int x = 2)
    {
        var w = new TWindow(new TRect(x, 2, x + 30, 12), title, number);
        if (minimizable) w.flags |= Views.wfMinimize;
        Desk.Insert(w);
        return w;
    }

    [Fact]
    public void Zero_windows_list_nothing_and_say_so_and_switch_or_minimize_do_nothing()
    {
        var dialog = new TWindowListDialog(Desk);
        try
        {
            Assert.Empty(dialog.Entries);
            Assert.Equal(-1, dialog.SelectedIndex);
            Assert.Null(dialog.Selected);
            bool said = false;
            dialog.ForEachView(v => said |= v is TStaticText t && TextOf(t) == "No windows are open.");
            Assert.True(said);
        }
        finally { dialog.ShutDown(); }
        Assert.Null(TWindowListDialog.ApplyAction(Desk, Views.cmOK, null));
        Assert.Null(TWindowListDialog.ApplyAction(Desk, Views.cmWindowListMinimize, null));
    }

    [Fact]
    public void One_window_is_listed_and_selected()
    {
        TWindow w = Open("Only");
        var dialog = new TWindowListDialog(Desk);
        try
        {
            Assert.Equal("Only - Normal", Assert.Single(dialog.Entries).Text);
            Assert.Same(w, dialog.Selected!.Window);
        }
        finally { dialog.ShutDown(); }
    }

    [Fact]
    public void Three_windows_shown_front_to_back_then_minimized_with_states_numbers_and_distinct_titles()
    {
        TWindow a = Open("Notes");
        TWindow b = Open("Notes", x: 5);
        TWindow c = Open("Numbered", 2, x: 8);
        var hidden = Open("App hidden", minimizable: false);
        var plain = new TView(new TRect(0, 0, 1, 1)) { options = Views.ofSelectable };
        Desk.Insert(plain);
        hidden.Hide();
        b.Zoom();
        Assert.True(a.Minimize());

        IReadOnlyList<TWindowListEntry> entries = TWindowListDialog.Enumerate(Desk);
        Assert.Equal(new[] { c, b, a }, entries.Select(e => e.Window));
        Assert.Equal(new[] { "2 Numbered - Normal", "Notes - Zoomed", "Notes (2) - Minimized" }, entries.Select(e => e.Text));
        Assert.Equal(new[] { TWindowListState.Normal, TWindowListState.Zoomed, TWindowListState.Minimized }, entries.Select(e => e.State));
        Assert.Equal(TWindowListState.Zoomed, TWindowListDialog.StateOf(b));
        Assert.Empty(TWindowListDialog.Enumerate(null));

        // The current view is not a window: the list opens on the front window; then on the current window.
        var dialog = new TWindowListDialog(Desk);
        try { Assert.Same(c, dialog.Selected!.Window); }
        finally { dialog.ShutDown(); }
        b.Select();
        dialog = new TWindowListDialog(Desk);
        try { Assert.Same(b, dialog.Selected!.Window); }
        finally { dialog.ShutDown(); }
    }

    [Fact]
    public void Untitled_windows_have_a_name()
    {
        Open("");
        Assert.Equal("(untitled) - Normal", Assert.Single(TWindowListDialog.Enumerate(Desk)).Text);
    }

    [Fact]
    public void All_minimized_the_list_starts_on_the_first_minimized_window_and_enter_restores_it()
    {
        TWindow a = Open("A");
        TWindow b = Open("B", x: 6);
        Assert.True(b.Minimize() && a.Minimize());
        Assert.Null(Desk.current);

        Send(Key(Keys.kbEnter));
        Assert.Equal(Views.cmOK, TWindowListDialog.Run(Desk));
        Assert.IsNotType<TWindowListDialog>(TView.ModalTopView);
        Assert.Single(new[] { a, b }, w => !w.IsMinimized);
        Assert.NotNull(Desk.current);
        Assert.IsNotType<TWindowListDialog>(Desk.current);
    }

    [Fact]
    public void Keyboard_only_switch_minimize_and_cancel_in_the_real_modal_list()
    {
        TWindow a = Open("A");
        TWindow b = Open("B", x: 6);              // current
        Assert.True(b.Minimize());                // a is current again

        Send(Key(Keys.kbDown), Key(Keys.kbEnter)); // down to B (minimized) and switch to it
        Assert.Equal(Views.cmOK, TWindowListDialog.Run(Desk));
        Assert.False(b.IsMinimized);
        Assert.Same(b, Desk.current);

        Send(Key(Keys.kbAltM));                    // Minimize button on the current (B)
        Assert.Equal(Views.cmWindowListMinimize, TWindowListDialog.Run(Desk));
        Assert.True(b.IsMinimized);

        Send(Key(Keys.kbEsc));
        Assert.Equal(Views.cmCancel, TWindowListDialog.Run(Desk));
        Assert.True(b.IsMinimized);
        Assert.Same(a, Desk.current);
        var windows = new List<TView>();
        Desk.ForEachView(v => windows.Add(v));
        Assert.DoesNotContain(windows, v => v is TWindowListDialog);
    }

    [Fact]
    public void Repeated_minimize_and_restore_keep_the_window_and_its_bounds()
    {
        TWindow a = Open("A");
        TRect bounds = a.GetBounds();
        for (int i = 0; i < 5; i++)
        {
            Assert.Null(TWindowListDialog.ApplyAction(Desk, Views.cmWindowListMinimize, a));
            Assert.True(a.IsMinimized);
            Assert.Null(TWindowListDialog.ApplyAction(Desk, Views.cmOK, a));
            Assert.False(a.IsMinimized);
            Assert.Equal(bounds, a.GetBounds());
        }
    }

    [Fact]
    public void Refusals_change_nothing_and_are_reported()
    {
        TWindow plain = Open("Plain", minimizable: false);
        Assert.Equal("\"Plain\" cannot be minimized.", TWindowListDialog.ApplyAction(Desk, Views.cmWindowListMinimize, plain));
        Assert.False(plain.IsMinimized);
        Assert.True((plain.state & Views.sfVisible) != 0);

        plain.Close();
        Assert.Equal("The window is no longer open.", TWindowListDialog.ApplyAction(Desk, Views.cmOK, plain));
        Assert.Null(TWindowListDialog.ApplyAction(Desk, Views.cmCancel, plain));
    }

    [Fact]
    public void The_list_is_never_minimizable_never_lists_itself_and_never_lists_a_modal_dialog()
    {
        Open("A");
        var dialog = new TWindowListDialog(Desk);
        try
        {
            Assert.False(dialog.CanMinimize);
            Assert.Equal(0, dialog.flags & Views.wfMinimize);
        }
        finally { dialog.ShutDown(); }
        var modal = new ModalProbe();
        modal.Body = () =>
        {
            Assert.DoesNotContain(TWindowListDialog.Enumerate(Desk), e => ReferenceEquals(e.Window, modal));
            Assert.Single(TWindowListDialog.Enumerate(Desk));
        };
        Desk.ExecView(modal);
    }

    private sealed class ModalProbe : TDialog
    {
        public Action? Body;
        public ModalProbe() : base(new TRect(10, 5, 40, 12), "Modal") { }
        public override ushort Execute() { Body?.Invoke(); return Views.cmCancel; }
    }

    public static TheoryData<string> Languages()
    {
        var data = new TheoryData<string>();
        foreach (string language in TSharpVisionLocalization.BuiltInLanguages) data.Add(language);
        return data;
    }

    private static readonly Regex HotkeyMarker = new("~([^~]+)~", RegexOptions.CultureInvariant);

    [Theory]
    [MemberData(nameof(Languages))]
    public void Each_language_translates_the_list_with_unique_hot_letters_that_fit_its_buttons(string language)
    {
        var provider = TSharpVisionIntl.CreateBuiltInProvider(language);
        Assert.NotNull(provider);
        using var intl = new IntlProviderScope(provider!);
        Open("Doc");
        var dialog = new TWindowListDialog(Desk);
        try
        {
            var hot = new List<string>();
            dialog.ForEachView(v =>
            {
                string? text = v switch { TButton b => b.Title, TLabel l => TextOf(l), _ => null };
                if (text == null) return;
                Match m = HotkeyMarker.Match(text);
                Assert.True(m.Success, $"{language}: '{text}' has no hot letter");
                hot.Add(m.Groups[1].Value.ToUpperInvariant());
                if (v is TButton button)
                    Assert.True(text.Replace("~", "").Length <= button.size.x - 2, $"{language}: '{text}' does not fit {button.size.x}");
            });
            Assert.Equal(4, hot.Count);                       // label + Switch to + Minimize + Cancel
            Assert.Equal(hot.Count, hot.Distinct().Count());
            if (language != "en")
                Assert.NotEqual("Window List", dialog.GetTitle(short.MaxValue));
        }
        finally { dialog.ShutDown(); }
    }
}

// Sizes need their own screen: no shared 80x25 scope is created for them.
[Collection("NonParallel")]
public sealed class WindowListDialogSizeTests
{
    [Theory]
    [InlineData(80, 25)]
    [InlineData(60, 16)]
    [InlineData(44, 14)]
    public void The_dialog_fits_the_desktop_with_every_control_inside_its_frame(int cols, int rows)
    {
        using var scope = new WindowListDialogTests(cols, rows);
        for (int i = 0; i < 3; i++) scope.Open($"W{i}", x: i);
        var dialog = new TWindowListDialog(scope.Desk);
        try
        {
            Assert.True(dialog.size.x <= scope.Desk.size.x && dialog.size.y <= scope.Desk.size.y,
                $"{dialog.size.x}x{dialog.size.y} on {scope.Desk.size.x}x{scope.Desk.size.y}");
            Assert.True(dialog.size.x <= TWindowListDialog.MaxWidth && dialog.size.y <= TWindowListDialog.MaxHeight);
            dialog.ForEachView(v => Assert.True(v is TFrame || (v.origin.x >= 1 && v.origin.y >= 1
                && v.origin.x + v.size.x <= dialog.size.x - 1 && v.origin.y + v.size.y <= dialog.size.y - 1)));
        }
        finally { dialog.ShutDown(); }
    }
}
