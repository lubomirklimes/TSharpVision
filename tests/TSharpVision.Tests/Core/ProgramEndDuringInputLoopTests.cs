using TSharpVision.Constants;
using TSharpVision.Tests.Dialogs;
using TSharpVision.Tests.Infrastructure;
using Xunit;
using static TSharpVision.Tests.Dialogs.ComboInput;

namespace TSharpVision.Tests.Core;

/// <summary>
/// TV20-R3b.3: the program is asked to end (native close, a host that takes its window back) while a view waits for the
/// pointer or a key. In a modal dialog GetEvent then answers cmCancel at once and pumps no more, so a loop that waits for
/// the button's release would never see it: the application hung with a busy processor.
/// </summary>
[Collection("NonParallel")]
public sealed class ProgramEndDuringInputLoopTests : IDisposable
{
    private sealed class App : TProgram
    {
        public readonly Queue<Action> Steps = new();
        private int _calls;

        public App() => Pending = default;

        protected override int GetIdleWaitTimeout() => 0;

        public override void GetEvent(ref TEvent @event)
        {
            if (++_calls > 5000) throw new InvalidOperationException("The loop does not end.");
            base.GetEvent(ref @event);
            if (@event.What == Events.evNothing && Steps.Count > 0) Steps.Dequeue()();
        }
    }

    private readonly DriverScope _driver = new(80, 25);
    private readonly App _app;

    public ProgramEndDuringInputLoopTests()
    {
        ResetQueue();
        _app = new App();
    }

    public void Dispose()
    {
        _app.ShutDown();
        ResetQueue();
        _driver.Dispose();
    }

    private static TEvent Quit()
    {
        TEvent quit = default;
        quit.What = Events.evCommand;
        quit.message.command = Views.cmQuit;
        return quit;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_button_held_in_a_dialog_does_not_keep_the_program_from_ending(bool nested)
    {
        var dialog = new TDialog(new TRect(10, 4, 50, 14), "Held");
        dialog.Insert(new TButton(new TRect(2, 5, 12, 7), "O~K~", Views.cmOK, ButtonConstants.bfDefault));
        ushort result = 0;
        // A step that opens a dialog returns only when it ends: the next ones run in that dialog's loop.
        if (nested) _app.Steps.Enqueue(() => _app.DeskTop!.ExecView(new TDialog(new TRect(1, 1, 40, 10), "Outer")));
        _app.Steps.Enqueue(() => result = _app.DeskTop!.ExecView(dialog));
        _app.Steps.Enqueue(() => Send(Mouse(Events.evMouseDown, dialog.MakeGlobal(new TPoint(4, 5)))));
        _app.Steps.Enqueue(() => Send(Quit()));
        Assert.Equal(Views.cmQuit, _app.Execute());
        Assert.Equal(Views.cmCancel, result); // the button was not pressed by it
        Assert.Null(TView.ModalTopView);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_window_that_is_moved_does_not_keep_the_program_from_ending(bool keys)
    {
        var window = new TWindow(new TRect(4, 2, 40, 12), "Moved", 1);
        _app.DeskTop!.Insert(window);
        TRect before = window.GetBounds();
        _app.Steps.Enqueue(() =>
        {
            if (!keys) { Send(Mouse(Events.evMouseDown, window.MakeGlobal(new TPoint(20, 0)))); return; }
            TEvent move = default;
            move.What = Events.evCommand;
            move.message.command = Views.cmResize;
            Send(move);
        });
        _app.Steps.Enqueue(() => _app.EndModal(Views.cmQuit)); // as a host does it: no event
        Assert.Equal(Views.cmQuit, _app.Execute());
        Assert.False(window.GetState(Views.sfDragging));
        Assert.Equal(before, window.GetBounds());
    }
}
