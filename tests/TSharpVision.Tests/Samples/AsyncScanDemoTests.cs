// Sample: TVDemo Controls > Async file scan. File reads are replaced by TaskCompletionSource objects so each
// step is completed by the test; nothing touches the disk.
using TSharpVision.Constants;
using TSharpVision.Samples.TVDemo;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Samples;

[Collection("NonParallel")]
public sealed class AsyncScanDemoTests : IDisposable
{
    private readonly DriverScope _driver = new();
    private readonly App _app;
    private readonly AsyncScanDialog _dialog;
    private readonly List<TaskCompletionSource<long>> _reads = new();

    public AsyncScanDemoTests()
    {
        TEventQueue.Resume();
        TEventQueue.ClearPosted();
        _app = new App();
        _dialog = new AsyncScanDialog(new TRect(0, 0, 60, 13), "folder");
        _dialog.ListFiles = _ => new[] { "a.txt", "b.txt", "c.txt", "d.txt" };
        _dialog.ReadFile = (_, token) =>
        {
            var read = new TaskCompletionSource<long>();
            token.Register(() => read.TrySetCanceled(token));
            _reads.Add(read);
            return read.Task;
        };
        _app.DeskTop!.Insert(_dialog);
    }

    public void Dispose()
    {
        _app.ShutDown();
        TEventQueue.ClearPosted();
        _driver.Dispose();
    }

    private sealed class App : TProgram
    {
        public List<Exception> Failures { get; } = new();
        public override void HandleAsyncFailure(TView source, Exception exception) => Failures.Add(exception);
    }

    private void Command(ushort command)
    {
        TEvent ev = default;
        ev.What = Events.evCommand;
        ev.message.command = command;
        _dialog.HandleEvent(ref ev);
    }

    private void PumpUntil(Func<bool> done)
    {
        for (int i = 0; i < 20000 && !done(); i++)
        {
            TEvent ev = default;
            _app.GetEvent(ref ev);
            if (ev.What != Events.evNothing) _app.HandleEvent(ref ev);
            if (!done() && TEventQueue.PostedCount == 0) Thread.Yield();
        }
        Assert.True(done(), "the scan did not reach the expected state");
    }

    private string StatusText() { _dialog.Status.GetText(out string text); return text; }

    [Fact]
    public void ScanUpdatesProgressOnTheUiThreadAndFinishes()
    {
        Command(AsyncScanDialog.cmStart);
        Assert.True(_dialog.IsRunning);
        PumpUntil(() => _reads.Count == 1);                  // the listing came back through the queue
        Assert.Equal("Reading a.txt (1 of 4)", StatusText());

        for (int i = 0; i < 4; i++)
        {
            PumpUntil(() => _reads.Count == i + 1);
            _reads[i].SetResult(100);
        }
        PumpUntil(() => _dialog.Scan!.IsCompleted);

        Assert.True(_dialog.Scan!.IsCompletedSuccessfully);
        Assert.Equal(4, _dialog.Progress.Value);
        Assert.Equal("Done: 4 files, 400 bytes.", StatusText());
        Assert.False(_dialog.IsRunning);
    }

    [Fact]
    public void StopCancelsTheScanAndKeepsTheDialogUsable()
    {
        Command(AsyncScanDialog.cmStart);
        PumpUntil(() => _reads.Count == 1);
        _reads[0].SetResult(10);
        PumpUntil(() => _reads.Count == 2);

        Command(AsyncScanDialog.cmStop);
        PumpUntil(() => _dialog.Scan!.IsCompleted);

        Assert.True(_dialog.Scan!.IsCanceled);
        Assert.Equal("Stopped after 10 bytes.", StatusText());
        Assert.Empty(_app.Failures);
        Assert.False(_dialog.IsRunning);
    }

    [Fact]
    public void ExpectedFailureIsShownInPlaceAndStartRetries()
    {
        _dialog.SimulateFailure = true;
        Command(AsyncScanDialog.cmStart);
        for (int i = 0; i < 2; i++)
        {
            PumpUntil(() => _reads.Count == i + 1);
            _reads[i].SetResult(1);
        }
        PumpUntil(() => _dialog.Scan!.IsCompleted);
        Assert.StartsWith("Failed: Simulated read failure on c.txt.", StatusText());
        Assert.Empty(_app.Failures);                         // handled by the sample, not by the hook

        _dialog.SimulateFailure = false;
        _reads.Clear();
        Command(AsyncScanDialog.cmStart);                    // retry
        for (int i = 0; i < 4; i++)
        {
            PumpUntil(() => _reads.Count == i + 1);
            _reads[i].SetResult(1);
        }
        PumpUntil(() => _dialog.Scan!.IsCompleted);
        Assert.Equal("Done: 4 files, 4 bytes.", StatusText());
    }

    [Fact]
    public void ClosingTheDialogDuringAReadCancelsItWithoutTouchingTheClosedDialog()
    {
        Command(AsyncScanDialog.cmStart);
        PumpUntil(() => _reads.Count == 1);
        string before = StatusText();

        _dialog.ShutDown();                                  // what Close does after the modal loop ends
        PumpUntil(() => _dialog.Scan!.IsCompleted);

        Assert.True(_dialog.Scan!.IsCanceled);
        Assert.True(_reads[0].Task.IsCanceled);              // the read itself was canceled
        Assert.Equal(before, StatusText());                  // no update after close
        Assert.Empty(_app.Failures);
    }

    [Fact]
    public void UnexpectedFailureGoesToTheProgramHook()
    {
        Command(AsyncScanDialog.cmStart);
        PumpUntil(() => _reads.Count == 1);
        _reads[0].SetException(new UnauthorizedAccessException("denied"));
        PumpUntil(() => _app.Failures.Count == 1);
        Assert.IsType<UnauthorizedAccessException>(_app.Failures[0]);
        Assert.True(_dialog.Scan!.IsFaulted);
        Assert.False(_dialog.IsRunning);
    }
}
