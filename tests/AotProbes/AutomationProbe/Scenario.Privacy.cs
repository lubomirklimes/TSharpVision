using System.Text;
using TSharpVision;
using TSharpVision.Automation;
using TSharpVision.Constants;
using static TSharpVision.Automation.AutomationActions;

namespace AutomationProbe;

// Texts that nothing may tell. The messages say only whether something was told, never what.
internal sealed partial class Scenario
{
    private bool Tells(AutomationSnapshot ui)
    {
        var all = new StringBuilder();
        foreach (AutomationNode n in ui.Root.DescendantsAndSelf())
            all.Append(Transcript.Describe(n)).Append('|').Append(n).Append('|').Append(n.Name).Append('|').Append(n.Value).Append('|').Append(n.DataKey).Append('\n');
        return secrets.AreIn(all.ToString()) || all.ToString().Contains(Secrets.Choices.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    private bool Tells(AutomationResult result) => secrets.AreIn($"{result} {result.Message}");

    private Task<AutomationSnapshot> Alone(TView view) => InTime(t => automation.CaptureAsync(view, t), "a capture");

    // What a masked control may say of itself: that it is one, where it is, what may be done with it.
    private static bool SaysNothing(AutomationNode node) =>
        node.Has(AutomationStates.Password) && node.Value == null && node.DataKey == null && node.ItemCount == null && node.Children.Count == 0;

    private async Task Privacy()
    {
        log.Section("privacy: fields");
        AutomationSnapshot ui = await Capture();
        log.Check("no masked text in the snapshot", !Tells(ui));
        AutomationNode password = One(ui, Named("password"), "the field"), choice = One(ui, Named("choice"), "the combo box");
        log.Check("the masked line says nothing of its text", SaysNothing(password));
        log.Check("the masked combo box says nothing of its choices", SaysNothing(choice));
        await Refused("a choice of the masked combo box by its place", AutomationStatus.Unsupported, choice, Select);
        AutomationResult known = await InTime(t => automation.PerformAsync(choice.Id with { Item = "0" }, Select, cancellationToken: t), "the action");
        AutomationResult unknown = await InTime(t => automation.PerformAsync(choice.Id with { Item = "999999" }, Select, cancellationToken: t), "the action");
        log.Equal("a choice that exists and one that does not get the same answer", known, unknown);

        AutomationResult result = await Perform(password, SetText, secrets.Password);
        log.Check("the password can be entered", result.Succeeded && !Tells(result) && await Read(() => app.Password.Data == secrets.Password));
        result = await Perform(password, SetText, new string('x', 100));
        log.Check("a text that is too long does not tell the limit", result.Status == AutomationStatus.InvalidArgument && !$"{result.Message}".Contains("60", StringComparison.Ordinal), result.Message);
        await Quiet("an exception of a validator that quotes the text", () => automation.PerformVerifiedAsync(password, SetText, "break"));

        log.Section("privacy: a careless provider");
        var careless = new CarelessProvider();
        automation.Register<TInputLine>(careless);
        ui = await Capture();
        log.Check("a provider that tells the text in every way", !Tells(ui) && SaysNothing(One(ui, Named("password"), "the field")));
        result = await Perform(One(ui, Named("password"), "the field"), SetText, "x");
        log.Check("and in its answer", result.Status == AutomationStatus.Refused && !Tells(result), result.Message);
        careless.Throws = true;
        await Quiet("and in its exception", () => automation.CaptureAsync(app.Password));
        automation.Unregister(typeof(TInputLine));

        log.Section("privacy: open lists");
        // An application's own history window, whose list lies in a group of a group; the line is masked while it is open.
        await Change(app.FillPhrase);
        await Do("phrase.history", Expand);
        log.Equal("the application's window is open", nameof(NestedHistoryWindow), await Modal());
        NestedHistoryWindow window = await Read(() => Find<NestedHistoryWindow>(app)) ?? throw new ScenarioException("the window is not there");
        TView[] parts = [window, window.Outer!, window.Inner!, window.Viewer!];
        // Also shows that a text that is told would be noticed.
        AutomationSnapshot ordinary = await Alone(window.Viewer!);
        log.Equal("an ordinary history tells its entries", "3 True", $"{ordinary.Root.ItemCount} {Tells(ordinary)}");
        await Change(() => app.Phrase.PasswordChar = '*');
        ui = await Capture();
        log.Snapshot("with the masked history open", ui);
        log.Check("nothing in the whole snapshot", !Tells(ui));
        foreach (TView part in parts)
        {
            AutomationSnapshot alone = await Alone(part);
            log.Check($"nothing in the {part.GetType().Name} alone", !Tells(alone) && SaysNothing(alone.Root));
        }
        AutomationNode list = (await Alone(window.Viewer!)).Root;
        result = await InTime(t => automation.PerformAsync(list.Id with { Item = "0" }, Select, cancellationToken: t), "the action");
        log.Check("an entry cannot be asked for", !result.Succeeded && !Tells(result), Text(result));
        await Do(new AutomationSelector { TypeName = nameof(NestedHistoryWindow) }, Collapse);
        log.Equal("the list can be closed", "none", await Modal());

        await Do("choice", Expand);
        ui = await Capture();
        log.Equal("the dropdown is open", "TComboBoxDropDown", await Modal());
        TGroup dropdown = await Read(() => Find<TGroup>(app, "TComboBoxDropDown")) ?? throw new ScenarioException("the dropdown is not there");
        AutomationSnapshot whole = await Alone(dropdown);
        log.Check("nothing in the masked dropdown, not even its place", !Tells(ui) && !Tells(whole) && SaysNothing(whole.Root) && whole.Root.Bounds == null);
        TView? inside = await Read(() => dropdown.FirstThat(static (v, _) => v is TListViewer, null));
        log.Check("nothing in its list alone", inside != null && await Alone(inside) is var single && !Tells(single) && SaysNothing(single.Root));
        await Do(new AutomationSelector { TypeName = "TComboBoxDropDown" }, Collapse);
        log.Equal("it is closed", "none", await Modal());
        log.Check("nothing that was written so far held one of them", log.Leaks == 0);
    }

    private async Task Quiet(string what, Func<Task> action)
    {
        try { await action(); }
        catch (Exception ex)
        {
            // Everything a log of the exception would show.
            log.Check(what, !secrets.AreIn(ex.ToString()) && ex.InnerException == null, secrets.AreIn(ex.Message) ? "withheld" : $"{ex.GetType().Name}, {ex.Message}");
            return;
        }
        log.Check(what, false, "nothing was thrown");
    }

    private static T? Find<T>(TGroup group, string? type = null) where T : TView
    {
        TView? first = group.First();
        for (TView? v = first; v != null; v = ReferenceEquals(v.Next, first) ? null : v.Next)
        {
            if (v is T found && (type == null || v.GetType().Name == type)) return found;
            if (v is TGroup inner && Find<T>(inner, type) is { } below) return below;
        }
        return null;
    }
}
