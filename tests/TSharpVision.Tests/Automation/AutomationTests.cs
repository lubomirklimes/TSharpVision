// TV20f: driver-neutral semantic snapshots, providers and actions (TSharpVision.Automation). Headless (NullDriver),
// single UI thread; the loop is pumped by hand where an action queues a command.
#pragma warning disable TSVAUTO001
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TSharpVision;
using TSharpVision.Automation;
using TSharpVision.Constants;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Automation;

[Collection("NonParallel")]
public sealed class AutomationTests : IDisposable
{
    private const string Secret = "hunter2-correct-horse";
    private readonly DriverScope _driver = new(100, 40);
    private readonly TestApp _app;
    private readonly TAutomation _automation;

    public AutomationTests()
    {
        TEventQueue.Resume();
        TEventQueue.ClearPosted();
        _app = new TestApp();
        _automation = new TAutomation(_app);
    }

    public void Dispose()
    {
        _app.ShutDown();
        TEventQueue.ClearPosted();
        _driver.Dispose();
    }

    // ── fixtures ──────────────────────────────────────────────────────────────

    private sealed class TestApp : TProgram
    {
        public List<ushort> Commands { get; } = new();

        public override TMenuBar InitMenuBar(TRect r)
        {
            r.b.y = r.a.y + 1;
            return new TMenuBar(r, new TMenu(
                new TMenuItem("~F~ile", Keys.kbNoKey, new TMenu(
                    new TMenuItem("~O~pen...", 2001, Keys.kbF3, 0, null,
                    new TMenuItem("~S~ave", 2002, Keys.kbF2, 0, null,
                    TMenuItem.NewLine()))))));
        }

        public override void HandleEvent(ref TEvent ev)
        {
            if (ev.What == Events.evCommand && ev.message.command >= 2000) Commands.Add(ev.message.command);
            base.HandleEvent(ref ev);
        }
    }

    private sealed class RecordingDialog : TDialog
    {
        public RecordingDialog(TRect bounds, string title) : base(bounds, title) { }
        public List<ushort> Commands { get; } = new();
        public override void HandleEvent(ref TEvent ev)
        {
            if (ev.What == Events.evCommand) Commands.Add(ev.message.command);
            base.HandleEvent(ref ev);
        }
    }

    private sealed class NumberList : TListViewer
    {
        public NumberList(TRect bounds, int count) : base(bounds, 1, null, null) => SetRange(count);
        public override string GetText(int item, int maxLen) => "Item " + item;
        public List<int> Selected { get; } = new();
        public override void SelectItem(int item) { Selected.Add(item); base.SelectItem(item); }
    }

    private sealed class DigitsValidator : TValidator
    {
        public override bool IsValidInput(string? s, bool suppressFill) => (s ?? "").All(char.IsDigit);
        public override bool IsValid(string? s) => !string.IsNullOrEmpty(s) && s.All(char.IsDigit);
    }

    private sealed class Login
    {
        public RecordingDialog Dialog = null!;
        public TInputLine Name = null!, Password = null!, Age = null!;
        public TCheckBoxes Options = null!;
        public TRadioButtons Mode = null!;
        public NumberList List = null!;
        public TButton Ok = null!, Cancel = null!, Disabled = null!;
    }

    private Login OpenLogin(string title = "Login")
    {
        var l = new Login { Dialog = new RecordingDialog(new TRect(2, 2, 62, 30), title) };
        TDialog d = l.Dialog;
        l.Name = new TInputLine(new TRect(14, 2, 40, 3), 30);
        d.Insert(l.Name);
        d.Insert(new TLabel(new TRect(2, 2, 13, 3), "~N~ame:", l.Name));
        l.Password = new TInputLine(new TRect(14, 4, 40, 5), 40) { PasswordChar = '*' };
        d.Insert(l.Password);
        d.Insert(new TLabel(new TRect(2, 4, 13, 5), "~P~assword:", l.Password));
        l.Age = new TInputLine(new TRect(14, 6, 24, 7), 5) { Validator = new DigitsValidator() };
        l.Age.options |= Views.ofValidate;
        d.Insert(l.Age);
        d.Insert(new TLabel(new TRect(2, 6, 13, 7), "~A~ge:", l.Age));
        l.Options = new TCheckBoxes(new TRect(2, 8, 30, 10), new TSItem("~R~emember me", new TSItem("~A~dmin", null)));
        l.Options.SetButtonState(0b10, false);
        d.Insert(l.Options);
        l.Mode = new TRadioButtons(new TRect(32, 8, 58, 10), new TSItem("~L~ocal", new TSItem("~D~omain", null)));
        d.Insert(l.Mode);
        l.List = new NumberList(new TRect(2, 11, 30, 16), 100_000);
        l.List.options |= Views.ofSelectable;
        d.Insert(l.List);
        d.Insert(new TStaticText(new TRect(32, 11, 58, 12), "Enter your credentials."));
        l.Ok = new TButton(new TRect(2, 24, 12, 26), "~O~K", Views.cmOK, ButtonConstants.bfDefault);
        d.Insert(l.Ok);
        l.Cancel = new TButton(new TRect(14, 24, 24, 26), "Cancel", Views.cmCancel, ButtonConstants.bfNormal);
        d.Insert(l.Cancel);
        l.Disabled = new TButton(new TRect(26, 24, 38, 26), "~H~elp", 2050, ButtonConstants.bfNormal);
        l.Disabled.SetState(Views.sfDisabled, true);
        d.Insert(l.Disabled);
        d.SelectNext(false);
        _app.DeskTop!.Insert(d);
        return l;
    }

    private void Pump(int passes = 6)
    {
        for (int i = 0; i < passes; i++)
        {
            TEvent ev = default;
            _app.GetEvent(ref ev);
            if (ev.What != Events.evNothing) _app.HandleEvent(ref ev);
        }
    }

    private AutomationNode DialogNode(AutomationSnapshot s, string title = "Login") =>
        Assert.Single(s.FindAll(AutomationRole.Dialog, title));

    // ── hierarchy, roles, names, state ────────────────────────────────────────

    [Fact]
    public void SnapshotDescribesTheTreeWithRolesNamesStatesAndBounds()
    {
        Login l = OpenLogin();
        AutomationSnapshot s = _automation.Capture();

        Assert.Equal(AutomationRole.Application, s.Root.Role);
        AutomationNode desktop = Assert.Single(s.Root.Children, c => c.Role == AutomationRole.Desktop);
        AutomationNode dialog = Assert.Single(desktop.Children, c => c.Role == AutomationRole.Dialog);
        Assert.Equal("Login", dialog.Name);
        Assert.True(dialog.Has(AutomationStates.Visible | AutomationStates.Enabled | AutomationStates.Active));

        // Tab (insertion) order, labels give names, frames are decoration.
        Assert.Equal(
            new[] { AutomationRole.InputLine, AutomationRole.Label, AutomationRole.InputLine, AutomationRole.Label,
                    AutomationRole.InputLine, AutomationRole.Label, AutomationRole.CheckBoxGroup, AutomationRole.RadioGroup,
                    AutomationRole.ListBox, AutomationRole.Text, AutomationRole.Button, AutomationRole.Button, AutomationRole.Button },
            dialog.Children.Select(c => c.Role));
        AutomationNode name = dialog.Find(AutomationRole.InputLine, "Name:")!;
        Assert.Equal(new TRect(16, 5, 42, 6), name.Bounds);          // screen cells: desktop (0,1) + dialog (2,2) + (14,2)
        Assert.True(name.Has(AutomationStates.Focused));             // SelectNext(false) chose the first control
        Assert.Same(name, s.Focused);
        Assert.Equal("Enter your credentials.", dialog.Find(AutomationRole.Text)!.Name);

        AutomationNode ok = dialog.Find(AutomationRole.Button, "OK")!;
        Assert.True(ok.Has(AutomationStates.Default));
        Assert.Equal(AutomationActions.Invoke | AutomationActions.Focus, ok.Actions);
        AutomationNode help = dialog.Find(AutomationRole.Button, "Help")!;
        Assert.False(help.Has(AutomationStates.Enabled));

        AutomationNode options = dialog.Find(AutomationRole.CheckBoxGroup)!;
        Assert.Equal(new[] { "Remember me", "Admin" }, options.Children.Select(c => c.Name));
        Assert.True(options.Children[0].Has(AutomationStates.Enabled));
        Assert.False(options.Children[1].Has(AutomationStates.Enabled));

        AutomationNode menu = s.Find(AutomationRole.MenuBar)!;
        AutomationNode file = Assert.Single(menu.Children);
        Assert.True(file.Has(AutomationStates.HasSubmenu));
        Assert.Equal(new[] { "Open...", "Save" }, file.Children.Select(c => c.Name));   // separator skipped
        Assert.NotNull(s.Find(AutomationRole.StatusLine));
        _ = l;
    }

    [Fact]
    public void IdentityIsStableAcrossCapturesAndDistinguishesDuplicateNames()
    {
        Login a = OpenLogin("First");
        Login b = OpenLogin("Second");
        AutomationSnapshot s1 = _automation.Capture();
        AutomationSnapshot s2 = _automation.Capture();

        IReadOnlyList<AutomationNode> oks = s1.FindAll(AutomationRole.Button, "OK");
        Assert.Equal(2, oks.Count);
        Assert.NotEqual(oks[0].Id, oks[1].Id);
        AutomationNode firstOk = DialogNode(s1, "First").Find(AutomationRole.Button, "OK")!;   // scoped search
        Assert.Equal(firstOk.Id, DialogNode(s2, "First").Find(AutomationRole.Button, "OK")!.Id);
        Assert.Equal("Second", s1.Find(DialogNode(s1, "Second").Find(AutomationRole.Button, "OK")!.Id)!.Parent!.Name);
        _ = (a, b);
    }

    [Fact]
    public void PasswordTextNeverAppearsInSnapshotsWhileOrdinaryInputDoes()
    {
        Login l = OpenLogin();
        l.Name.SetData("alice");
        l.Password.SetData(Secret);
        AutomationSnapshot s = _automation.Capture();

        AutomationNode password = DialogNode(s).Find(AutomationRole.InputLine, "Password:")!;
        Assert.True(password.Has(AutomationStates.Password));
        Assert.Null(password.Value);
        Assert.Equal("alice", DialogNode(s).Find(AutomationRole.InputLine, "Name:")!.Value);
        Assert.DoesNotContain(s.Root.DescendantsAndSelf(), n =>
            (n.Name ?? "").Contains(Secret) || (n.Value ?? "").Contains(Secret) || n.ToString().Contains(Secret));

        // Writing it is allowed, as typing is; nothing reads it back.
        Assert.True(_automation.Perform(password.Id, AutomationActions.SetText, Secret + "!").Succeeded);
        Assert.Equal(Secret + "!", l.Password.Data);
        Assert.Null(_automation.Capture().Find(password.Id)!.Value);
    }

    [Fact]
    public void HiddenViewsAreOmittedUnlessRequestedAndThenReportedNotVisible()
    {
        Login l = OpenLogin();
        l.Mode.Hide();
        Assert.Null(DialogNode(_automation.Capture()).Find(AutomationRole.RadioGroup));

        _automation.IncludeHidden = true;
        AutomationNode mode = DialogNode(_automation.Capture()).Find(AutomationRole.RadioGroup)!;
        Assert.False(mode.Has(AutomationStates.Visible));
        Assert.False(mode.Children[0].Has(AutomationStates.Visible));
        Assert.Equal(AutomationStatus.Hidden, _automation.Perform(mode.Children[0].Id, AutomationActions.Select).Status);
    }

    [Fact]
    public void LargeListsExposeTheirCountButOnlyTheVisibleWindow()
    {
        Login l = OpenLogin();
        l.List.FocusItemNum(50_000);
        AutomationNode list = DialogNode(_automation.Capture()).Find(AutomationRole.ListBox)!;
        Assert.Equal(100_000, list.ItemCount);
        Assert.Equal("Item 50000", list.Value);
        Assert.InRange(list.Children.Count, 1, l.List.size.y + 1);
        Assert.Contains(list.Children, c => c.Id.Item == "50000" && c.Has(AutomationStates.Selected));

        _automation.MaxItemsPerCollection = 2;
        AutomationSnapshot cut = _automation.Capture();
        AutomationNode capped = DialogNode(cut).Find(AutomationRole.ListBox)!;
        Assert.Equal(2, capped.Children.Count);
        Assert.True(capped.Has(AutomationStates.Truncated));
        Assert.True(cut.IsTruncated);
    }

    // ── actions ───────────────────────────────────────────────────────────────

    [Fact]
    public void ActionsGoThroughTheControlsAndSnapshotsFollowTheChange()
    {
        Login l = OpenLogin();
        AutomationNode dialog = DialogNode(_automation.Capture());
        AutomationNode name = dialog.Find(AutomationRole.InputLine, "Name:")!;
        AutomationNode remember = dialog.Find(AutomationRole.CheckBox, "Remember me")!;
        AutomationNode domain = dialog.Find(AutomationRole.RadioButton, "Domain")!;
        AutomationNode list = dialog.Find(AutomationRole.ListBox)!;

        Assert.True(_automation.Perform(name.Id, AutomationActions.SetText, "bob").Succeeded);
        Assert.True(_automation.Perform(remember.Id, AutomationActions.Toggle).Succeeded);
        Assert.True(_automation.Perform(domain.Id, AutomationActions.Select).Succeeded);
        Assert.True(_automation.Perform(list.Children[3].Id, AutomationActions.Invoke).Succeeded);

        Assert.Equal("bob", l.Name.Data);
        Assert.Equal(1u, l.Options.value);
        Assert.Equal(1u, l.Mode.value);
        Assert.Equal(3, l.List.focused);
        Assert.Equal(new[] { 3 }, l.List.Selected);

        AutomationNode after = DialogNode(_automation.Capture());
        Assert.True(after.Find(AutomationRole.CheckBox, "Remember me")!.Has(AutomationStates.Checked));
        Assert.True(after.Find(AutomationRole.RadioButton, "Domain")!.Has(AutomationStates.Checked));
        Assert.True(after.Find(AutomationRole.ListBox)!.Has(AutomationStates.Focused));   // focus followed the action

        Assert.True(_automation.Perform(dialog.Find(AutomationRole.Button, "OK")!.Id, AutomationActions.Invoke).Succeeded);
        Assert.Empty(l.Dialog.Commands);            // queued like a click, not handled inline
        Pump();
        Assert.Contains(Views.cmOK, l.Dialog.Commands);
    }

    [Fact]
    public void DisabledInvalidStaleAndUnknownTargetsAreReportedAndChangeNothing()
    {
        Login l = OpenLogin();
        AutomationNode dialog = DialogNode(_automation.Capture());

        Assert.Equal(AutomationStatus.Disabled, _automation.Perform(dialog.Find(AutomationRole.Button, "Help")!.Id, AutomationActions.Invoke).Status);
        Assert.Equal(AutomationStatus.Disabled, _automation.Perform(dialog.Find(AutomationRole.CheckBox, "Admin")!.Id, AutomationActions.Toggle).Status);
        Assert.Equal(0u, l.Options.value);

        AutomationNode age = dialog.Find(AutomationRole.InputLine, "Age:")!;
        Assert.Equal(AutomationStatus.Refused, _automation.Perform(age.Id, AutomationActions.SetText, "12a").Status);
        Assert.Equal(AutomationStatus.InvalidArgument, _automation.Perform(age.Id, AutomationActions.SetText, "123456").Status);
        Assert.Equal(AutomationStatus.Unsupported, _automation.Perform(age.Id, AutomationActions.Toggle).Status);
        Assert.Equal(AutomationStatus.InvalidArgument, _automation.Perform(age.Id, AutomationActions.Toggle | AutomationActions.Focus).Status);
        Assert.Equal("", l.Age.Data);

        // A validating control keeps the focus while its text is invalid, as it would for a user.
        Assert.True(_automation.Perform(age.Id, AutomationActions.Focus).Succeeded);
        Assert.Equal(AutomationStatus.Refused, _automation.Perform(dialog.Find(AutomationRole.InputLine, "Name:")!.Id, AutomationActions.Focus).Status);
        Assert.True((l.Age.state & Views.sfFocused) != 0);

        Assert.Equal(AutomationStatus.NotFound, _automation.Perform(new AutomationId(987654), AutomationActions.Invoke).Status);
        Assert.Equal(AutomationStatus.NotFound, _automation.Perform(dialog.Find(AutomationRole.ListBox)!.Id with { Item = "200000" }, AutomationActions.Select).Status);

        AutomationId ok = dialog.Find(AutomationRole.Button, "OK")!.Id;
        l.Dialog.ShutDown();
        Assert.Equal(AutomationStatus.Stale, _automation.Perform(ok, AutomationActions.Invoke).Status);
    }

    [Fact]
    public void MenuAndStatusItemsInvokeEnabledCommandsOnly()
    {
        AutomationSnapshot s = _automation.Capture();
        AutomationNode open = s.Find(AutomationRole.MenuItem, "Open...")!;
        AutomationNode save = s.Find(AutomationRole.MenuItem, "Save")!;
        TView.DisableCommand(2002);
        try
        {
            AutomationSnapshot again = _automation.Capture();
            Assert.False(again.Find(save.Id)!.Has(AutomationStates.Enabled));
            Assert.Equal(AutomationStatus.Disabled, _automation.Perform(save.Id, AutomationActions.Invoke).Status);
            Assert.True(_automation.Perform(open.Id, AutomationActions.Invoke).Succeeded);
            Pump();
            Assert.Equal(new ushort[] { 2001 }, _app.Commands);
            Assert.Equal(AutomationStatus.Unsupported,
                _automation.Perform(s.Find(AutomationRole.MenuItem, "File")!.Id, AutomationActions.Invoke).Status);
        }
        finally
        {
            TView.EnableCommand(2002);
        }
    }

    // ── modal loops ───────────────────────────────────────────────────────────

    private sealed class ScriptedDialog : TDialog
    {
        private readonly DateTime _deadline = DateTime.UtcNow.AddSeconds(10);
        public ScriptedDialog(TRect bounds) : base(bounds, "Confirm") { }
        public Action? Script { get; set; }
        public override void GetEvent(ref TEvent ev)
        {
            Script?.Invoke();
            Script = null;
            base.GetEvent(ref ev);
            if (DateTime.UtcNow > _deadline) EndModal(Views.cmCancel);
        }
    }

    [Fact]
    public void WhileAModalDialogRunsOnlyItsControlsAndTheStatusLineAreReachable()
    {
        Login l = OpenLogin();
        AutomationId outside = DialogNode(_automation.Capture()).Find(AutomationRole.Button, "OK")!.Id;
        var modal = new ScriptedDialog(new TRect(10, 10, 50, 20));
        modal.Insert(new TButton(new TRect(2, 6, 12, 8), "~Y~es", Views.cmYes, ButtonConstants.bfDefault));
        AutomationResult blocked = default, inside = default;
        AutomationSnapshot? during = null;
        modal.Script = () =>
        {
            during = _automation.Capture();
            blocked = _automation.Perform(outside, AutomationActions.Invoke);
            inside = _automation.Perform(during.Find(AutomationRole.Button, "Yes")!.Id, AutomationActions.Invoke);
        };

        ushort result = _app.DeskTop!.ExecView(modal);

        Assert.Equal(AutomationStatus.Blocked, blocked.Status);
        Assert.True(inside.Succeeded);
        Assert.Equal(Views.cmYes, result);                     // the press ended the modal loop the ordinary way
        Assert.True(during!.Find(AutomationRole.Dialog, "Confirm")!.Has(AutomationStates.Modal));
        Assert.Empty(l.Dialog.Commands);
        modal.ShutDown();
    }

    // ── providers ─────────────────────────────────────────────────────────────

    /// <summary>A control from "another library": unknown to Core.</summary>
    private class GaugeView : TView
    {
        public GaugeView(TRect bounds) : base(bounds) => options |= Views.ofSelectable;
        public int Level { get; set; } = 3;
        public int Resets { get; private set; }
        public void Reset() { Level = 0; Resets++; }
    }

    private sealed class FancyGauge : GaugeView
    {
        public FancyGauge(TRect bounds) : base(bounds) { }
    }

    private sealed class GaugeProvider(string label) : AutomationProvider
    {
        public int Describes { get; private set; }
        public override void Describe(TView view, AutomationNodeBuilder node)
        {
            Describes++;
            var gauge = (GaugeView)view;
            node.Role = AutomationRole.Custom;
            node.Name ??= label;
            node.Value = gauge.Level.ToString();
            node.Actions |= AutomationActions.Invoke;
        }

        public override AutomationResult Perform(TView view, string? item, AutomationActions action, string? text)
        {
            if (item != null || action != AutomationActions.Invoke) return AutomationResult.Unsupported();
            ((GaugeView)view).Reset();
            return AutomationResult.Success;
        }
    }

    [Fact]
    public void ProvidersAreExplicitScopedPerInstanceAndResolvedByMostDerivedType()
    {
        var window = new TWindow(new TRect(0, 0, 40, 10), "Gauges", 0);
        var plain = new GaugeView(new TRect(1, 1, 10, 2));
        var fancy = new FancyGauge(new TRect(1, 3, 10, 4));
        window.Insert(plain);
        window.Insert(fancy);
        _app.DeskTop!.Insert(window);

        // Unregistered: described generically, no actions beyond focus.
        AutomationNode before = _automation.Capture().Find(AutomationRole.Window, "Gauges")!;
        Assert.All(before.Children, c => Assert.Equal(AutomationRole.Unknown, c.Role));

        var baseProvider = new GaugeProvider("gauge");
        var fancyProvider = new GaugeProvider("fancy");
        _automation.Register<GaugeView>(baseProvider);
        _automation.Register<FancyGauge>(fancyProvider);
        Assert.Throws<InvalidOperationException>(() => _automation.Register<GaugeView>(new GaugeProvider("dup")));
        Assert.Throws<ArgumentException>(() => _automation.Register(typeof(string), baseProvider));

        AutomationNode after = _automation.Capture().Find(AutomationRole.Window, "Gauges")!;
        Assert.Equal(new[] { "gauge", "fancy" }, after.Children.Select(c => c.Name));
        Assert.All(after.Children, c => Assert.Equal(AutomationRole.Custom, c.Role));
        Assert.Equal("GaugeView", after.Children[0].TypeName);

        Assert.True(_automation.Perform(after.Children[1].Id, AutomationActions.Invoke).Succeeded);
        Assert.Equal(1, fancy.Resets);
        Assert.Equal(0, plain.Resets);

        // Another automation instance (another app or test) sees none of these registrations.
        var other = new TAutomation(_app);
        Assert.All(other.Capture().Find(AutomationRole.Window, "Gauges")!.Children, c => Assert.Equal(AutomationRole.Unknown, c.Role));
        Assert.Equal(AutomationStatus.NotFound, other.Perform(after.Children[1].Id, AutomationActions.Invoke).Status);

        Assert.True(_automation.Unregister(typeof(FancyGauge)));
        Assert.Equal("gauge", _automation.Capture().Find(AutomationRole.Window, "Gauges")!.Children[1].Name);   // falls back to the base provider
        Assert.False(_automation.Unregister(typeof(FancyGauge)));
    }

    [Fact]
    public void ARegisteredProviderReplacesTheBuiltInDescriptionOfACoreControl()
    {
        OpenLogin();
        _automation.Register<TButton>(new GaugeLabelForButtons());
        Assert.All(DialogNode(_automation.Capture()).FindAll(AutomationRole.Custom), n => Assert.StartsWith("button:", n.Name));
        Assert.Empty(DialogNode(_automation.Capture()).FindAll(AutomationRole.Button));
    }

    private sealed class GaugeLabelForButtons : AutomationProvider
    {
        public override void Describe(TView view, AutomationNodeBuilder node)
        {
            node.Role = AutomationRole.Custom;
            node.Name = "button:" + ((TButton)view).Title;
        }
    }

    [Fact]
    public void ProviderCannotLeakAPasswordValue()
    {
        OpenLogin();
        _automation.Register<TInputLine>(new LeakyInputProvider());
        AutomationNode password = DialogNode(_automation.Capture()).FindAll(AutomationRole.InputLine)
            .Single(n => n.Has(AutomationStates.Password));
        Assert.Null(password.Value);
    }

    private sealed class LeakyInputProvider : AutomationProvider
    {
        public override void Describe(TView view, AutomationNodeBuilder node)
        {
            var input = (TInputLine)view;
            node.Role = AutomationRole.InputLine;
            node.Value = input.Data;   // a careless provider that ignores PasswordChar
        }
    }

    // ── threads and lifetime ─────────────────────────────────────────────────

    [Fact]
    public async Task CaptureAndPerformAreUiThreadOnlyAndTheAsyncFormsMarshal()
    {
        OpenLogin();
        Exception? error = null;
        Task<AutomationSnapshot>? pending = null;
        var worker = new Thread(() =>
        {
            try { _automation.Capture(); } catch (Exception ex) { error = ex; }
            pending = _automation.CaptureAsync();
        });
        worker.Start();
        Assert.True(worker.Join(5000));
        Assert.IsType<InvalidOperationException>(error);
        Assert.False(pending!.IsCompleted);

        Pump(1);
        Assert.True(SpinWait.SpinUntil(() => pending.IsCompleted, 5000));
        Assert.True(pending.IsCompletedSuccessfully);
        Assert.Equal("Login", DialogNode(await pending).Name);
    }

    [Fact]
    public void SnapshotsStayValidAfterTheirViewsAreGone()
    {
        Login l = OpenLogin();
        AutomationSnapshot s = _automation.Capture();
        l.Dialog.ShutDown();
        AutomationNode dialog = DialogNode(s);            // still readable: no live references
        Assert.Equal("Name:", dialog.Find(AutomationRole.InputLine, "Name:")!.Name);
        Assert.Empty(_automation.Capture().FindAll(AutomationRole.Dialog, "Login"));
        Assert.Throws<InvalidOperationException>(() => _automation.Capture(l.Dialog));
    }
}
