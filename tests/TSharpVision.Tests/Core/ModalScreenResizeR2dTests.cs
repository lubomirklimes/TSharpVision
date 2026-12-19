using TSharpVision.Constants;
using TSharpVision.Tests.Dialogs;
using TSharpVision.Tests.Infrastructure;
using Xunit;
using static TSharpVision.Tests.Dialogs.ComboInput;

namespace TSharpVision.Tests.Core;

/// <summary>
/// TV20-R2d (R2A-N11): a screen resize that arrives while a dialog is modal. The driver has replaced the screen buffer
/// by then; when the program did not take the new one, everything went on drawing into the old one and the cell text was
/// gone for good (the styled text, which is not drawn from the cells, stayed).
/// </summary>
[Collection("NonParallel")]
public sealed class ModalScreenResizeR2dTests : IDisposable
{
    private readonly DriverScope _driver = new(80, 25);
    private readonly ComboApp _app;

    public ModalScreenResizeR2dTests()
    {
        ResetQueue();
        _app = new ComboApp();
    }

    public void Dispose()
    {
        _app.ShutDown();
        ResetQueue();
        _driver.Dispose();
    }

    private static TDialog Message(string text)
    {
        var dialog = new TDialog(new TRect(20, 8, 60, 16), "Modal") { options = Views.ofCentered | Views.ofSelectable };
        dialog.Insert(new TStaticText(new TRect(2, 2, 38, 3), text));
        dialog.Insert(new TButton(new TRect(2, 5, 12, 7), "O~K~", Views.cmOK, ButtonConstants.bfDefault));
        return dialog;
    }

    private ushort Execute(TDialog dialog)
    {
        ushort result = _app.DeskTop!.ExecView(dialog);
        Assert.False(_app.TimedOut);
        Assert.Equal(0, _app.StepsLeft);
        return result;
    }

    // The buffer the driver presents, not the one the program believes in.
    private static string Screen()
    {
        ScreenBuffer screen = TScreen.ScreenBuffer!;
        var rows = new List<string>();
        for (uint y = 0; y < screen.Height; y++)
            rows.Add(string.Concat(Enumerable.Range(0, (int)screen.Width).Select(x => screen.GetChar((uint)x, y).Character)));
        return string.Join('\n', rows);
    }

    private void Resize(ushort columns, ushort rows) => _app.Step(() => _driver.Driver.SimulateResize(columns, rows));

    private void ScreenShows(string text, int columns, int rows, int resizes) => _app.Step(() =>
    {
        Assert.Equal((columns, rows), (_app.size.x, _app.size.y));
        Assert.Same(TScreen.ScreenBuffer, _app.buffer);
        Assert.Contains(text, Screen());
        Assert.Equal(resizes, _app.ResizeCommands);
    });

    [Fact]
    public void The_text_of_a_modal_dialog_survives_a_larger_and_a_restored_screen()
    {
        string before = "";
        _app.Step(() => before = Screen());
        for (int cycle = 0; cycle < 3; cycle++)
        {
            Resize(120, 40);
            ScreenShows("a line of cell text", 120, 40, 2 * cycle + 1);
            Resize(80, 25);
            ScreenShows("a line of cell text", 80, 25, 2 * cycle + 2);
            _app.Step(() => Assert.Equal(before, Screen()));
        }
        _app.Step(() => Send(Key(Keys.kbEnter)));
        Assert.Equal(Views.cmOK, Execute(Message("a line of cell text")));

        // The reported symptom: the next dialog had no text either.
        _app.Step(() => Assert.Contains("the next dialog", Screen()));
        _app.Step(() => Send(Key(Keys.kbEsc)));
        Assert.Equal(Views.cmCancel, Execute(Message("the next dialog")));
    }

    [Fact]
    public void A_dialog_over_a_dialog_takes_one_resize_once()
    {
        var inner = new TDialog(new TRect(2, 1, 32, 6), "Inner") { options = Views.ofSelectable };
        inner.Insert(new TStaticText(new TRect(2, 2, 28, 3), "the inner dialog"));
        _app.Step(() => Assert.Equal(Views.cmCancel, _app.DeskTop!.ExecView(inner)));
        Resize(100, 30);
        ScreenShows("the outer dialog", 100, 30, 1);
        ScreenShows("the inner dialog", 100, 30, 1);
        _app.Step(() => Send(Key(Keys.kbEsc)));
        ScreenShows("the outer dialog", 100, 30, 1);
        _app.Step(() => Send(Key(Keys.kbEsc)));
        Execute(Message("the outer dialog"));
    }

    [Fact]
    public void A_modal_dialog_stays_reachable_on_a_smaller_screen()
    {
        TDialog dialog = Message("still here");
        dialog.options = Views.ofSelectable;
        dialog.MoveTo(38, 14);
        Resize(60, 16);
        _app.Step(() =>
        {
            TPoint desk = _app.DeskTop!.size;
            TRect bounds = dialog.GetBounds();
            Assert.Equal((desk.x, desk.y), (bounds.b.x, bounds.b.y));
            Assert.Equal((40, 8), (dialog.size.x, dialog.size.y));
        });
        ScreenShows("still here", 60, 16, 1);
        Resize(80, 25); // it keeps the place where the smaller screen put it
        ScreenShows("still here", 80, 25, 2);
        _app.Step(() => Send(Key(Keys.kbEsc)));
        Execute(dialog);
    }

    [Fact]
    public void A_resize_while_a_button_is_held_waits_for_the_release_and_is_not_lost()
    {
        TDialog dialog = Message("held");
        _app.Step(() => Send(Mouse(Events.evMouseDown, dialog.MakeGlobal(new TPoint(4, 5)))));
        _app.Step(() =>
        {
            _driver.Driver.SimulateResize(100, 30);
            _driver.Driver.SimulateResize(110, 32);
            Send(Mouse(Events.evMouseMove, new TPoint(0, 0)), Mouse(Events.evMouseMove, new TPoint(1, 0)), Mouse(Events.evMouseUp, new TPoint(1, 0)));
        });
        // Two resizes met in one wait are one command: the program reads the newest screen.
        ScreenShows("held", 110, 32, 1);
        _app.Step(() => Send(Key(Keys.kbEsc)));
        Execute(dialog);
    }

    // TV20-R3b.3: the same for the loop that waits for a key (Ctrl+F5).
    [Fact]
    public void A_resize_while_a_window_is_moved_by_keys_waits_for_the_next_key_and_is_not_lost()
    {
        var window = new TWindow(new TRect(4, 2, 40, 12), "Moved", 1);
        _app.DeskTop!.Insert(window);
        _app.Step(() => { TEvent move = default; move.What = Events.evCommand; move.message.command = Views.cmResize; Send(move); });
        _app.Step(() =>
        {
            _driver.Driver.SimulateResize(100, 30);
            _driver.Driver.SimulateResize(110, 32);
            Send(Key(Keys.kbRight));
        });
        _app.Step(() =>
        {
            Assert.Equal((5, 0), (window.origin.x, _app.ResizeCommands)); // still moving: each wait hands it to the next
            Send(Key(Keys.kbEnter));
        });
        ScreenShows("Moved", 110, 32, 1);
        _app.Step(() => _app.EndModal(Views.cmQuit));
        Assert.Equal(Views.cmQuit, _app.Execute());
        Assert.False(_app.TimedOut);
    }

    [Fact]
    public void A_dropdown_in_a_modal_dialog_closes_and_the_program_is_resized_once()
    {
        var d = new ComboDialog();
        d.Encoding.SelectedIndex = 0;
        d.Encoding.Select();
        _app.Step(() => Send(AltDown));
        _app.Step(() => Assert.True(d.Encoding.IsDropDownOpen));
        Resize(100, 30);
        _app.Step(() => Assert.False(d.Encoding.IsDropDownOpen));
        ScreenShows("UTF-8", 100, 30, 1);
        _app.Step(() => Send(Key(Keys.kbEsc)));
        Execute(d.Dialog);
    }
}
