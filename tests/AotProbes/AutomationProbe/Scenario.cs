using TSharpVision.Automation;

namespace AutomationProbe;

/// <summary>What is made to go wrong on purpose, to show that it is noticed.</summary>
internal enum Injection { None, Model, Provider, Leak, Unsettled, Hang }

/// <summary>A step of the scenario could not be done; the rest makes no sense then.</summary>
internal sealed class ScenarioException(string message) : Exception(message);

/// <summary>
/// The other side: it runs on a thread of its own and knows the program through <see cref="TAutomation"/>. What the application's
/// objects hold is read (on the UI thread) only to compare it with what automation says.
/// </summary>
internal sealed partial class Scenario(ProbeApp app, TAutomation automation, Transcript log, Secrets secrets, Injection injection, Task ended)
{
    /// <summary>Longest that one wait may take. A wait that ends by it is a failure, never an answer.</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    // ── what a consumer writes for itself ─────────────────────────────────────

    private static AutomationSelector Named(string name, string? within = null) =>
        new() { AssignedName = name, Within = within == null ? null : new() { AssignedName = within } };

    private static AutomationSelector Row(string owner, string key) => new() { DataKey = key, Within = Named(owner) };

    private static AutomationSelector Item(string owner, string name) => new() { Name = name, Within = Named(owner) };

    private static async Task<T> InTime<T>(Func<CancellationToken, Task<T>> start, string what)
    {
        using var deadline = new CancellationTokenSource(Limit);
        try { return await start(deadline.Token); }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested) { throw new ScenarioException(what + " took too long"); }
    }

    private Task<AutomationSnapshot> Capture() => InTime(t => automation.CaptureAsync(cancellationToken: t), "a capture");

    private Task Settled() => InTime(async t => { await automation.WaitForSettledAsync(t); return true; }, "settling");

    /// <summary>The one node the selector means. Everything else ends the scenario and says why.</summary>
    private static AutomationNode One(AutomationSnapshot ui, AutomationSelector selector, string what)
    {
        AutomationMatch match = ui.Resolve(selector);
        return match.IsFound ? match.Node : throw new ScenarioException($"{what} is {match.Status}");
    }

    private async Task<AutomationNode> Node(AutomationSelector selector) => One(await Capture(), selector, Text(selector));

    private Task<AutomationNode> Node(string name) => Node(Named(name));

    private static string Text(AutomationSelector s) =>
        string.Join(' ', new[] { s.AssignedName, s.Role?.ToString(), s.Name, s.TypeName, s.DataKey }.Where(p => p != null))
        + (s.Within == null ? "" : " in " + Text(s.Within));

    private Task<AutomationResult> Perform(AutomationNode node, AutomationActions action, string? text = null) =>
        InTime(t => automation.PerformVerifiedAsync(node, action, text, t), $"{action}");

    /// <summary>The ordinary step: look, find, act on exactly that, wait until the program has dealt with it.</summary>
    private async Task Do(AutomationSelector selector, AutomationActions action, string? text = null)
    {
        AutomationResult result = await Perform(await Node(selector), action, text);
        log.Check($"{action} {Text(selector)}", result.Succeeded, Text(result));
        if (!result.Succeeded) throw new ScenarioException("the step was not accepted");
        await Settled();
    }

    private Task Do(string name, AutomationActions action, string? text = null) => Do(Named(name), action, text);

    /// <summary>A step that must not be accepted, and that must have changed nothing in the application.</summary>
    private async Task Refused(string what, AutomationStatus status, AutomationNode node, AutomationActions action, string? text = null)
    {
        string before = await Read(app.State);
        AutomationResult result = await Perform(node, action, text);
        await Settled();
        bool same = await Read(app.State) == before;
        log.Check(what, result.Status == status && same, same ? Text(result) : $"{result.Status}, but the application changed");
    }

    private static string Text(AutomationResult r) => r.Message == null ? $"{r.Status}" : $"{r.Status}, {r.Message}";

    /// <summary>Reads the application's own objects.</summary>
    private Task<T> Read<T>(Func<T> read) => InTime(async t =>
    {
        T value = default!;
        await app.InvokeAsync(() => value = read(), t);
        return value;
    }, "reading");

    /// <summary>Changes the application from inside, as its own code would.</summary>
    private Task Change(Action change) => Read(() => { change(); return true; });

    private async Task<string> Modal()
    {
        AutomationSnapshot ui = await Capture();
        return ui.ModalView is { } id ? ui.Find(id)?.AssignedName ?? ui.Find(id)?.TypeName ?? "unknown" : "none";
    }

    /// <summary>Waits for what the event loop does not know of; the application tells when there may be something new.</summary>
    private Task<AutomationSnapshot> Until(ChangeSignal changes, Func<AutomationSnapshot, bool> there, string what) => InTime(async t =>
    {
        while (true)
        {
            Task next = changes.Next;       // before looking, so that nothing is missed in between
            AutomationSnapshot ui = await automation.CaptureAsync(cancellationToken: t);
            if (there(ui)) return ui;
            await next.WaitAsync(t);
        }
    }, what);

    private async Task Throws<T>(string what, Func<Task> action) where T : Exception
    {
        try { await action(); }
        catch (T ex) { log.Check(what, true, typeof(T) == typeof(OperationCanceledException) ? "canceled" : $"{ex.GetType().Name}, {ex.Message}"); return; }
        log.Check(what, false, "nothing was thrown");
    }

    // ── the run ───────────────────────────────────────────────────────────────

    /// <summary>Returns whether it came to its end; the checks are counted by the transcript.</summary>
    public async Task<bool> RunAsync()
    {
        try
        {
            await Settled();
            await Startup();
            await Selectors();
            await Buttons();
            await Fields();
            await Lists();
            await MenusAndHelp();
            await Dialogs();
            await Histories();
            await CustomProviders();
            await Extensions();
            await Sharing();
            await Privacy();
            await Ordering();
            await WaitingAndCanceling();
            await Termination();
            return true;
        }
        catch (Exception ex)
        {
            log.Check("the scenario comes to its end", false, $"{ex.GetType().Name}, {ex.Message}");
            app.Post(EndNow);
            return false;
        }
    }

    // As Alt-X does; every dialog that is open ends with it.
    private void EndNow() => app.PutEvent(TSharpVision.Constants.Events.evCommand, TSharpVision.Constants.Views.cmQuit, null);
}
