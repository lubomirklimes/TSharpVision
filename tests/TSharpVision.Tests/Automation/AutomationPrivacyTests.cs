// TV20-R4a: what automation tells about a masked input line. The secrets are synthetic, and no assertion prints one.
#pragma warning disable TSVAUTO001
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TSharpVision;
using TSharpVision.Automation;
using TSharpVision.Constants;
using TSharpVision.Semantics;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Automation;

[Collection("NonParallel")]
public sealed class AutomationPrivacyTests : IDisposable
{
    private const string Short = "q7";
    private const string Long = "zebra-quartz-vexed-jumping-foxglove-0123456789-lantern";

    private readonly DriverScope _driver = new(100, 40);
    private readonly TProgram _app;
    private readonly TAutomation _automation;
    private readonly TDialog _dialog = new(new TRect(2, 2, 62, 30), "Sign in");
    private readonly TInputLine _user = new(new TRect(14, 2, 40, 3), 80);
    private readonly TInputLine _pin = new(new TRect(14, 4, 40, 5), 80);
    private readonly TInputLine _after = new(new TRect(14, 6, 40, 7), 80);

    public AutomationPrivacyTests()
    {
        TEventQueue.Resume();
        TEventQueue.ClearPosted();
        _app = new TProgram();
        _automation = new TAutomation(_app);
        _dialog.Insert(_user);
        _dialog.Insert(new TLabel(new TRect(2, 2, 13, 3), "~U~ser:", _user));
        _dialog.Insert(_pin);
        _dialog.Insert(new TLabel(new TRect(2, 4, 13, 5), "~P~in:", _pin));
        _dialog.Insert(_after);
        _dialog.Insert(new TLabel(new TRect(2, 6, 13, 7), "~N~ote:", _after));
        _app.DeskTop!.Insert(_dialog);
        _user.SetData("visible-user");
    }

    public void Dispose()
    {
        _app.ShutDown();
        TEventQueue.ClearPosted();
        _driver.Dispose();
    }

    private void Mask(string secret)
    {
        _pin.PasswordChar = '*';
        _pin.SetData(secret);
        _pin.Select();
        _pin.SelectAll(true);
    }

    // Everything a snapshot says, in one text.
    private static string Everything(AutomationSnapshot s)
    {
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"count={s.Count} truncated={s.IsTruncated} focused={s.Focused?.Id}\n");
        foreach (AutomationNode n in s.Root.DescendantsAndSelf())
            sb.Append(CultureInfo.InvariantCulture,
                $"{n.Id}|{n.Role}|{n.Name}|{n.Value}|{n.TypeName}|{n.States}|{n.Actions}|{n.Bounds?.a.x},{n.Bounds?.a.y},{n.Bounds?.b.x},{n.Bounds?.b.y}|{n.HelpContext}|{n.ItemCount}|{n.Children.Count}|{n}\n");
        return sb.ToString();
    }

    private static void AssertNoSecret(string text) =>
        Assert.False(text.Contains(Short, StringComparison.Ordinal) || text.Contains(Long, StringComparison.Ordinal)
            || text.Contains(Long[..8], StringComparison.Ordinal), "a synthetic secret, or its beginning, was exported");

    private AutomationNode Pin(AutomationSnapshot s) => s.FindAll(AutomationRole.InputLine).Concat(s.FindAll(AutomationRole.Custom))
        .Single(n => n.Has(AutomationStates.Password));

    // Puts the text, and numbers made from its length, into every property a provider can set.
    private sealed class HostileProvider(bool throws = false) : AutomationProvider
    {
        public override void Describe(TView view, AutomationNodeBuilder node)
        {
            string text = ((TInputLine)view).Data;
            node.Role = AutomationRole.Custom;
            node.Name = text;
            node.Value = text;
            node.HelpContext = (ushort)text.Length;
            node.ItemCount = text.Length;
            node.Bounds = new TRect(0, 0, text.Length, 1);
            for (int i = 0; i < text.Length * 10; i++)
            {
                AutomationNodeBuilder? item = node.AddItem(text[..1] + i, AutomationRole.ListItem, text);
                if (item == null) break;
                item.Value = text;
                item.AddItem("inner", AutomationRole.Text, text);
            }
            if (throws) throw new ArgumentException("cannot describe " + text, new FormatException(text));
        }

        public override AutomationResult Perform(TView view, string? item, AutomationActions action, string? text)
        {
            string data = ((TInputLine)view).Data;
            return action switch
            {
                AutomationActions.Invoke => throw new ArgumentException("cannot act on " + data, new FormatException(data)),
                AutomationActions.Select => AutomationResult.Unsupported(data),
                AutomationActions.Toggle => new(AutomationStatus.Success, data),
                _ => new(AutomationStatus.Refused, data),
            };
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASnapshotIsTheSameForAShortAndALongSecret(bool hostileProvider)
    {
        _automation.MaxItemsPerCollection = 50;
        if (hostileProvider) _automation.Register<TInputLine>(new HostileProvider());
        Mask(Short);
        string shortText = Everything(_automation.Capture());
        Mask(Long);
        string longText = Everything(_automation.Capture());

        AssertNoSecret(shortText);
        AssertNoSecret(longText);
        Assert.True(shortText == longText, "the snapshot depends on the secret");
    }

    [Fact]
    public void AProviderOfAMaskedLineKeepsItsRoleAndActionsAndTheLabelStaysTheName()
    {
        _automation.Register<TInputLine>(new HostileProvider());
        Mask(Long);
        AutomationSnapshot s = _automation.Capture();
        AutomationNode pin = Pin(s);
        Assert.Equal(AutomationRole.Custom, pin.Role);
        Assert.True(pin.Name == "Pin:", "the name is not the label's");
        Assert.True(pin.Value is null, "a value was exported");
        Assert.Null(pin.ItemCount);
        Assert.Empty(pin.Children);
        Assert.True(pin.Has(AutomationStates.Password | AutomationStates.Focused));
        Assert.False(pin.Has(AutomationStates.Truncated));

        // The provider is still trusted for lines that hide nothing.
        AutomationNode user = s.FindAll(AutomationRole.Custom, "visible-user").Single();
        Assert.Equal("visible-user", user.Value);
        Assert.NotEmpty(user.Children);
    }

    [Fact]
    public void AMaskedLineCapturedAloneHasNoNameOfItsProvider()
    {
        _automation.Register<TInputLine>(new HostileProvider());
        Mask(Long);
        AutomationSnapshot s = _automation.Capture(_pin);
        Assert.True(s.Root.Name is null, "the provider's name was exported");
        AssertNoSecret(Everything(s));
    }

    [Fact]
    public void ALineStaysAPasswordWhileItsTextIsShown()
    {
        Mask(Long);
        _pin.PasswordChar = null;   // "show password"
        AutomationNode pin = Pin(_automation.Capture());
        Assert.True(pin.Value is null, "a value was exported");

        // An ordinary line is not affected.
        Assert.Equal("visible-user", _automation.Capture().Find(AutomationRole.InputLine, "User:")!.Value);
    }

    [Fact]
    public void MessagesOfAProviderAboutAMaskedLineAreWithheld()
    {
        _automation.Register<TInputLine>(new HostileProvider());
        Mask(Long);
        AutomationId pin = Pin(_automation.Capture()).Id;

        foreach ((AutomationActions action, AutomationStatus status) in new[]
        {
            (AutomationActions.Select, AutomationStatus.Unsupported),
            (AutomationActions.Toggle, AutomationStatus.Success),
            (AutomationActions.SetText, AutomationStatus.Refused),
        })
        {
            AutomationResult r = _automation.Perform(pin, action, "x");
            Assert.Equal(status, r.Status);
            AssertNoSecret(r.ToString());
            Assert.Equal(status != AutomationStatus.Success, r.Message != null);
        }

        // The same provider's messages about an ordinary line arrive.
        AutomationId user = _automation.Capture().FindAll(AutomationRole.Custom, "visible-user").Single().Id;
        Assert.Equal("visible-user", _automation.Perform(user, AutomationActions.SetText, "x").Message);
    }

    // Masks the line itself before it answers, and refuses the focus with a reason of its own.
    private sealed class MaskingProvider(bool masks) : AutomationProvider
    {
        public override void Describe(TView view, AutomationNodeBuilder node) => node.Role = AutomationRole.Custom;

        public override AutomationResult Perform(TView view, string? item, AutomationActions action, string? text)
        {
            var line = (TInputLine)view;
            if (masks) line.PasswordChar = '*';
            return AutomationResult.Unsupported("not for " + line.Data);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AMessageIsWithheldWhenTheLineIsMaskedDuringTheActionAndAReasonedRefusalOfTheFocusStands(bool masks)
    {
        var line = new TInputLine(new TRect(14, 8, 40, 9), 80);
        _dialog.Insert(line);
        line.SetData(Long);
        _user.Select();
        _automation.Register<TInputLine>(new MaskingProvider(masks));
        AutomationResult r = _automation.Perform(_automation.Capture(line).Root.Id, AutomationActions.Focus);
        Assert.Equal(AutomationStatus.Unsupported, r.Status);
        if (masks) AssertNoSecret(r.ToString());
        else Assert.Equal("not for " + Long, r.Message);
        Assert.True((_user.state & Views.sfFocused) != 0);
    }

    [Fact]
    public void ExceptionsFromApplicationCodeAboutAMaskedLineAreWithheld()
    {
        Mask(Long);
        AutomationId pin = Pin(_automation.Capture()).Id;
        _automation.Register<TInputLine>(new HostileProvider(throws: true));

        AssertWithheld(Record.Exception(() => { _automation.Perform(pin, AutomationActions.Invoke); }), nameof(ArgumentException));
        AssertWithheld(Record.Exception(() => { _automation.Capture(_pin); }), nameof(ArgumentException));

        // An ordinary line keeps the exception of its provider.
        Assert.Throws<ArgumentException>(() => _automation.Capture(_user));
    }

    // Assert.Throws would print an exception of another type, and with it the secret it quotes.
    private static void AssertWithheld(Exception? ex, string original)
    {
        Assert.True(ex is InvalidOperationException, "the exception of the application code was not replaced");
        Assert.True(ex!.InnerException is null, "the original exception is attached");
        AssertNoSecret(ex.ToString());
        Assert.Contains(original, ex.Message);
    }

    private sealed class LeaveValidator : TValidator
    {
        public override bool IsValid(string? s) => throw new FormatException("bad text " + Long);
    }

    [Theory]
    [InlineData(AutomationActions.Focus)]
    [InlineData(AutomationActions.SetText)]
    public void ALeftMaskedLineIsWithheldWhenTheActionIsForAnotherLine(AutomationActions action)
    {
        Mask(Long);
        AutomationId user = _automation.Capture(_user).Root.Id;
        _pin.Validator = new LeaveValidator();
        _pin.options |= Views.ofValidate;
        AssertWithheld(Record.Exception(() => { _automation.Perform(user, action, "x"); }), nameof(FormatException));
        _pin.Validator = null;
    }

    private sealed class DescribeOnly : AutomationProvider
    {
        public override void Describe(TView view, AutomationNodeBuilder node) => node.Role = AutomationRole.InputLine;
    }

    private sealed class ThrowingFocusLine(TRect bounds) : TInputLine(bounds, 80)
    {
        public bool Armed;

        public override void SetState(ushort aState, bool enable)
        {
            base.SetState(aState, enable);
            if (Armed && enable && aState == Views.sfFocused) throw new FormatException("bad text " + Data);
        }
    }

    [Fact]
    public void AFocusHandlerThatQuotesTheTextIsWithheldBehindAProviderThatOnlyDescribes()
    {
        var line = new ThrowingFocusLine(new TRect(14, 8, 40, 9)) { PasswordChar = '*' };
        _dialog.Insert(line);
        line.SetData(Long);
        _user.Select();
        _automation.Register<TInputLine>(new DescribeOnly());
        AutomationId id = _automation.Capture(line).Root.Id;
        line.Armed = true;
        AssertWithheld(Record.Exception(() => { _automation.Perform(id, AutomationActions.Focus); }), nameof(FormatException));
        line.Armed = false;
    }

    [Fact]
    public void ARefusedFocusOfAMaskedLineIsExplainedByTheFramework()
    {
        Mask(Short);
        _user.Select();
        _user.Validator = new NeverValid();
        _user.options |= Views.ofValidate;
        AutomationId pin = Pin(_automation.Capture()).Id;
        string? builtIn = _automation.Perform(pin, AutomationActions.Focus).Message;
        _automation.Register<TInputLine>(new DescribeOnly());
        AutomationResult r = _automation.Perform(pin, AutomationActions.Focus);
        Assert.Equal(AutomationStatus.Refused, r.Status);
        Assert.Equal(builtIn, r.Message);
        _user.Validator = null;
    }

    private sealed class NeverValid : TValidator
    {
        public override bool IsValid(string? s) => false;
    }

    private sealed class QuotingValidator : TValidator
    {
        public override bool IsValidInput(string? s, bool suppressFill) => throw new FormatException("bad text " + Long);
    }

    [Fact]
    public async Task AValidatorThatQuotesTheTextIsWithheldThroughTheAsyncFormToo()
    {
        Mask(Long);
        _pin.Validator = new QuotingValidator();
        AutomationId pin = Pin(_automation.Capture()).Id;
        Task<AutomationResult> pending = _automation.PerformAsync(pin, AutomationActions.SetText, "abc");
        for (int i = 0; i < 6 && !pending.IsCompleted; i++)
        {
            TEvent ev = default;
            _app.GetEvent(ref ev);
        }
        Assert.True(SpinWait.SpinUntil(() => pending.IsCompleted, 5000));
        AssertWithheld(await Record.ExceptionAsync(() => pending), nameof(FormatException));
    }

    [Fact]
    public void TheCapacityOfAMaskedLineIsNotTold()
    {
        Mask(Short);
        AutomationSnapshot s = _automation.Capture();
        string tooLong = new('x', 200);
        AutomationResult masked = _automation.Perform(Pin(s).Id, AutomationActions.SetText, tooLong);
        AutomationResult plain = _automation.Perform(s.Find(AutomationRole.InputLine, "User:")!.Id, AutomationActions.SetText, tooLong);
        Assert.Equal(AutomationStatus.InvalidArgument, masked.Status);
        Assert.DoesNotContain("79", masked.Message);
        Assert.Contains("79", plain.Message);
        Assert.True(_pin.Data == Short, "a refused text changed the line");
    }

    [Fact]
    public void AMaskedLineCanStillBeWritten()
    {
        Mask(Short);
        AutomationResult r = _automation.Perform(Pin(_automation.Capture()).Id, AutomationActions.SetText, Long);
        Assert.True(r.Succeeded);
        Assert.True(_pin.Data == Long, "the text was not written");
        AssertNoSecret(r.ToString() + Everything(_automation.Capture()));
    }

    [Fact]
    public void AComboBoxWhoseFieldIsMaskedExportsNeitherTextNorItems()
    {
        var combo = new TComboBox(new TRect(14, 8, 40, 9), new List<string> { Long, "other" }, editable: true);
        _dialog.Insert(combo);
        TInputLine field = Fields(combo).Single();
        field.PasswordChar = '*';
        combo.Text = Long;
        AutomationNode node = _automation.Capture(combo).Root;
        Assert.True(node.Has(AutomationStates.Password));
        AssertNoSecret(Everything(_automation.Capture()));
        Assert.Empty(node.Children);
    }

    [Theory]
    [InlineData(AutomationActions.Toggle)]
    [InlineData(AutomationActions.Select)]
    public void AskingForItemsOfAMaskedComboBoxDoesNotTellHowManyThereAre(AutomationActions action)
    {
        var combo = new TComboBox(new TRect(14, 8, 40, 9), new List<string> { "a", "b", Long }, editable: true);
        _dialog.Insert(combo);
        Fields(combo).Single().PasswordChar = '*';
        long view = _automation.Capture(combo).Root.Id.View;
        int selected = combo.SelectedIndex;
        AutomationResult[] answers = new[] { "0", "2", "3", "99", "x" }.Select(i => _automation.Perform(new AutomationId(view, i), action)).ToArray();
        Assert.Equal(AutomationStatus.Unsupported, answers[0].Status);
        Assert.Single(answers.Distinct());
        Assert.Equal(selected, combo.SelectedIndex);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(40)]   // with a scroll bar
    public void TheOpenDropdownOfAMaskedComboBoxTellsNothing(int items)
    {
        List<string> list = Enumerable.Range(0, items - 1).Select(i => "entry " + i).Append(Long).ToList();
        var combo = new TComboBox(new TRect(14, 8, 40, 9), list, editable: true);
        _dialog.Insert(combo);
        Fields(combo).Single().PasswordChar = '*';
        combo.Text = Long;
        combo.Select();
        string text = "";
        int popups = 0, placed = 0;
        combo.Post(() =>
        {
            AutomationSnapshot s = _automation.Capture();
            text = Everything(s);
            popups = s.Root.DescendantsAndSelf().Count(n => n.TypeName == "TComboBoxDropDown" && n.Has(AutomationStates.Password) && n.Children.Count == 0
                && n.Bounds == null);   // its size would tell the number of items and the width of the longest
            TView part = ((TGroup)_app.DeskTop!.current!).First()!;
            for (TView? p = part; p != null; p = ReferenceEquals(p.Next, part) ? null : p.Next)
                if (_automation.Capture(p).Root.Bounds != null) placed++;
            combo.CloseDropDown();
        });
        combo.OpenDropDown();
        Assert.Equal(0, placed);
        Assert.Equal(1, popups);
        AssertNoSecret(text);
        Assert.False(text.Contains("entry ", StringComparison.Ordinal), "the items were exported");
    }

    [Fact]
    public void ADisabledMaskedComboBoxDrawsTheMask()
    {
        var combo = new TComboBox(new TRect(14, 8, 40, 9), new List<string> { "other" }, editable: true);
        _dialog.Insert(combo);
        TInputLine field = Fields(combo).Single();
        field.PasswordChar = '*';
        combo.Text = Short;
        combo.SetState(Views.sfDisabled, true);
        _app.Redraw();
        TPoint p = field.MakeGlobal(new TPoint(0, 0));
        var row = new StringBuilder();
        for (int x = 0; x < field.size.x; x++) row.Append(TScreen.ScreenBuffer!.Data[p.y * 100 + p.x + x].Character);
        Assert.True(row.ToString().Trim() == "**", "the disabled field does not show one mask character per character");
    }

    private static IEnumerable<TInputLine> Fields(TGroup group)
    {
        TView? first = group.First(), p = first;
        while (p != null)
        {
            if (p is TInputLine line) yield return line;
            p = p.Next;
            if (ReferenceEquals(p, first)) yield break;
        }
    }

    [Fact]
    public void ADiagnosticDumpDoesNotTellTheLengthOfASecret()
    {
        Mask(Short);
        string shortText = SemanticTextDump.Format(SemanticCapture.Capture(_app));
        SemanticSnapshot longSnapshot;
        Mask(Long);
        string longText = SemanticTextDump.Format(longSnapshot = SemanticCapture.Capture(_app));
        AssertNoSecret(shortText + longText);
        Assert.True(shortText == longText, "the dump depends on the secret");

        // The renderer still gets what it has to paint.
        SemanticNode pin = longSnapshot.Nodes.ToArray().Single(n => (n.State & SemanticState.Masked) != 0);
        Assert.True(pin.Content!.CaretColumn > 0);
        Assert.True(pin.Content.SelectionEnd > pin.Content.SelectionStart);
    }

    // ── histories (TV20-R4b.3) ────────────────────────────────────────────────

    private THistory HistoryOf(TInputLine line, ushort id = 7)
    {
        THistoryList.Clear();
        var history = new THistory(new TRect(41, 2, 44, 3), line, id);
        _dialog.Insert(history);
        return history;
    }

    [Fact]
    public void AnOpenHistoryListTellsNothingAnyMoreWhenItsLineIsMasked()
    {
        THistory history = HistoryOf(_user);
        THistoryList.Add(7, Long);
        _user.SetData(Short);
        Assert.True(_automation.Perform(_automation.Capture(history).Root.Id, AutomationActions.Expand).Succeeded);
        string before = "", after = "", alone = "";
        AutomationStatus known = default, unknown = default, closed = default;
        _app.Post(() =>
        {
            var window = (THistoryWindow)TView.ModalTopView!;
            AutomationId list = _automation.Capture(window.Viewer).Root.Id;
            before = Everything(_automation.Capture());
            _user.PasswordChar = '*';
            after = Everything(_automation.Capture());
            alone = Everything(_automation.Capture(window.Viewer));
            known = _automation.Perform(list with { Item = "0" }, AutomationActions.Select).Status;
            unknown = _automation.Perform(list with { Item = "99" }, AutomationActions.Select).Status;
            closed = _automation.Perform(_automation.Capture(window).Root.Id, AutomationActions.Collapse).Status;
            if (window.endState == 0) window.EndModal(Views.cmCancel);
        });
        while (TEventQueue.DeliverPostedEvent()) { }
        THistoryList.Clear();
        Assert.True(before.Contains(Short, StringComparison.Ordinal), "the open list of an ordinary line");
        AssertNoSecret(after);
        AssertNoSecret(alone);
        Assert.Contains(nameof(THistoryWindow), after);
        Assert.DoesNotContain(nameof(THistoryViewer), after);
        Assert.Equal((known, AutomationStatus.Success), (unknown, closed));
    }

    // A masked line that fails when it gets the focus, quoting its text.
    private sealed class FailingPin() : TInputLine(new TRect(1, 1, 20, 2), 80)
    {
        public bool Armed;
        public override void SetState(ushort aState, bool enable)
        {
            base.SetState(aState, enable);
            if (Armed && aState == Views.sfFocused) throw new FormatException("bad " + Data);
        }
    }

    [Fact]
    public void OpeningAHistoryWhoseLineIsBesideAMaskedOneWithholdsItsFailure()
    {
        var group = new TGroup(new TRect(1, 10, 50, 18));
        group.options |= Views.ofSelectable;
        var line = new TInputLine(new TRect(1, 3, 20, 4), 40);
        var pin = new FailingPin { PasswordChar = '*' };
        group.Insert(line);
        group.Insert(pin);
        _dialog.Insert(group);
        THistory history = HistoryOf(line);                        // the button is outside of the group
        pin.SetData(Long);
        pin.Select();
        _user.Select();
        AutomationId id = _automation.Capture(history).Root.Id;
        pin.Armed = true;
        Exception? failure = Record.Exception(() => _automation.Perform(id, AutomationActions.Expand));
        pin.Armed = false;
        AssertNoSecret(Assert.IsType<InvalidOperationException>(failure).ToString());
    }

    // ── TMonoSelector ─────────────────────────────────────────────────────────

    [Fact]
    public void AMonoSelectorIsARadioGroupThatMayHaveNoChoice()
    {
        var mono = new TMonoSelector(new TRect(2, 10, 22, 14));
        _dialog.Insert(mono);
        mono.value = 0x55;   // none of its four attributes
        AutomationNode node = _automation.Capture(mono).Root;
        Assert.Equal(AutomationRole.RadioGroup, node.Role);
        Assert.Equal(new[] { "Normal", "Highlight", "Underline", "Inverse" }, node.Children.Select(c => c.Name));
        Assert.All(node.Children, c =>
        {
            Assert.Equal(AutomationRole.RadioButton, c.Role);
            Assert.Equal(AutomationActions.Select, c.Actions);
            Assert.False(c.Has(AutomationStates.Checked));
        });

        Assert.True(_automation.Perform(node.Children[3].Id, AutomationActions.Select).Succeeded);
        Assert.Equal(0x70u, mono.value);
        // Choosing the marked option again leaves it marked.
        Assert.True(_automation.Perform(node.Children[3].Id, AutomationActions.Select).Succeeded);
        AutomationNode again = _automation.Capture(mono).Root;
        Assert.Equal("Inverse", Assert.Single(again.Children, c => c.Has(AutomationStates.Checked)).Name);
        Assert.Equal(AutomationStatus.Unsupported, _automation.Perform(node.Children[0].Id, AutomationActions.Toggle).Status);
    }
}
