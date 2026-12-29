// TV20f example: how an integration test drives an ordinary application through TSharpVision.Automation.
// The application runs its real event loop on its own thread (as it would in production); the test thread never
// touches a view. It finds controls by role and name in immutable snapshots and acts through PerformAsync, which
// the loop delivers on the UI thread (through the modal dialog's loop while the dialog runs).
#pragma warning disable TSVAUTO001
using System;
using System.Threading;
using System.Threading.Tasks;
using TSharpVision;
using TSharpVision.Automation;
using TSharpVision.Constants;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Automation;

[Collection("NonParallel")]
public sealed class AutomationDialogFlowExampleTests : IDisposable
{
    private readonly DriverScope _driver = new(80, 25);

    public AutomationDialogFlowExampleTests()
    {
        TEventQueue.Resume();
        TEventQueue.ClearPosted();
    }

    public void Dispose()
    {
        TEventQueue.ClearPosted();
        _driver.Dispose();
    }

    /// <summary>The application under test: it asks for a user name at startup.</summary>
    private sealed class SignInApp : TProgram
    {
        public ushort DialogResult { get; private set; }
        public string? EnteredUser { get; private set; }
        public bool Remember { get; private set; }

        public void AskForUser()
        {
            var dialog = new TDialog(new TRect(10, 5, 60, 16), "Sign in");
            var user = new TInputLine(new TRect(12, 2, 40, 3), 30);
            dialog.Insert(user);
            dialog.Insert(new TLabel(new TRect(2, 2, 11, 3), "~U~ser:", user));
            var remember = new TCheckBoxes(new TRect(2, 4, 30, 5), new TSItem("~R~emember me", null));
            dialog.Insert(remember);
            dialog.Insert(new TButton(new TRect(2, 7, 12, 9), "~O~K", Views.cmOK, ButtonConstants.bfDefault));
            dialog.Insert(new TButton(new TRect(14, 7, 24, 9), "Cancel", Views.cmCancel, ButtonConstants.bfNormal));
            dialog.SelectNext(false);

            DialogResult = DeskTop!.ExecView(dialog);
            EnteredUser = user.Data;
            Remember = remember.value == 1;
            dialog.ShutDown();
        }
    }

    /// <summary>Captures until <paramref name="ready"/> holds (the loop needs a few passes to get there).</summary>
    private static async Task<AutomationSnapshot> WaitFor(TAutomation automation, Func<AutomationSnapshot, bool> ready)
    {
        for (int i = 0; i < 400; i++)
        {
            AutomationSnapshot snapshot = await automation.CaptureAsync();
            if (ready(snapshot)) return snapshot;
            await Task.Delay(5);
        }
        throw new TimeoutException("The UI never reached the expected state.");
    }

    [Fact]
    public async Task ADialogFlowIsDrivenThroughSnapshotsAndActions()
    {
        SignInApp? app = null;
        TAutomation? automation = null;
        Exception? loopFailure = null;
        using var started = new ManualResetEventSlim();

        var loop = new Thread(() =>
        {
            try
            {
                app = new SignInApp();                  // the UI thread is the one that builds and runs the program
                automation = new TAutomation(app);
                app.Post(app.AskForUser);               // opens the modal dialog on the first pass
                started.Set();
                app.Run();
            }
            catch (Exception ex) { loopFailure = ex; started.Set(); }
            finally { app?.ShutDown(); }
        }) { IsBackground = true, Name = "UI" };
        loop.Start();
        Assert.True(started.Wait(5000));

        // 1. Find the dialog and its controls by role and accessible name.
        AutomationSnapshot snapshot = await WaitFor(automation!, s => s.Find(AutomationRole.Dialog, "Sign in") != null);
        AutomationNode dialog = snapshot.Find(AutomationRole.Dialog, "Sign in")!;
        Assert.True(dialog.Has(AutomationStates.Modal));
        AutomationNode user = dialog.Find(AutomationRole.InputLine, "User:")!;
        AutomationNode remember = dialog.Find(AutomationRole.CheckBox, "Remember me")!;
        AutomationNode ok = dialog.Find(AutomationRole.Button, "OK")!;

        // 2. Act as a user would; each call returns once the UI thread performed it.
        Assert.True((await automation!.PerformAsync(user.Id, AutomationActions.SetText, "alice")).Succeeded);
        Assert.True((await automation.PerformAsync(remember.Id, AutomationActions.Toggle)).Succeeded);

        // 3. Inspect the result in a fresh snapshot before confirming.
        AutomationNode filled = (await automation.CaptureAsync()).Find(user.Id)!;
        Assert.Equal("alice", filled.Value);
        Assert.True((await automation.CaptureAsync()).Find(remember.Id)!.Has(AutomationStates.Checked));

        // 4. Confirm. (The status item is found now and used after the dialog closes.)
        AutomationNode? menuStatus = snapshot.Find(AutomationRole.StatusItem, "Alt-X Exit");
        Assert.NotNull(menuStatus);

        Assert.True((await automation.PerformAsync(ok.Id, AutomationActions.Invoke)).Succeeded);
        await WaitFor(automation, s => s.Find(AutomationRole.Dialog, "Sign in") == null);
        Assert.Equal(AutomationStatus.Stale, (await automation.PerformAsync(ok.Id, AutomationActions.Invoke)).Status);

        // 5. Quit through the status line, as Alt+X would.
        Assert.True((await automation.PerformAsync(menuStatus!.Id, AutomationActions.Invoke)).Succeeded);
        Assert.True(loop.Join(5000), "the application did not quit");

        Assert.Null(loopFailure);
        Assert.Equal(Views.cmOK, app!.DialogResult);
        Assert.Equal("alice", app.EnteredUser);
        Assert.True(app.Remember);
    }
}
