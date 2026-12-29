// TV20-R4c.1 (R4b3-05): the open list of a masked line or combo box tells nothing, however deep a custom window nests it and
// whatever is captured alone. The secrets are synthetic, and no assertion prints one.
#pragma warning disable TSVAUTO001
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using TSharpVision;
using TSharpVision.Automation;
using TSharpVision.Constants;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Automation;

[Collection("NonParallel")]
public sealed class AutomationNestedPopupPrivacyTests : IDisposable
{
    private const ushort Id = 77;
    private const string Secret = "synthetic-zebra-quartz";

    private readonly DriverScope _driver = new(100, 40);
    private readonly TProgram _app;
    private readonly TAutomation _automation;
    private readonly TDialog _dialog = new(new TRect(2, 2, 62, 30), "Sign in");
    private readonly TInputLine _line = new(new TRect(4, 2, 40, 3), 80);

    public AutomationNestedPopupPrivacyTests()
    {
        TEventQueue.Resume();
        TEventQueue.ClearPosted();
        THistoryList.Clear();
        _app = new TProgram();
        _automation = new TAutomation(_app);
        _dialog.Insert(_line);
        _dialog.Insert(new TLabel(new TRect(2, 1, 13, 2), "~C~ode:", _line));
        _app.DeskTop!.Insert(_dialog);
        THistoryList.Add(Id, Secret);
        _line.SetData("first");
    }

    public void Dispose()
    {
        _app.ShutDown();
        TEventQueue.ClearPosted();
        THistoryList.Clear();
        _driver.Dispose();
    }

    private sealed class DeepViewer(TRect bounds, TScrollBar? h, TScrollBar? v, ushort id) : THistoryViewer(bounds, h, v, id);

    // An application's own list window: the viewer and its scroll bars lie inside groups of their own.
    private sealed class DeepWindow(TRect bounds, ushort id) : THistoryWindow(bounds, id)
    {
        public static int Depth;
        public readonly List<TView> Parts = new();
        private List<TView>? _made;

        public override THistoryViewer InitViewer(TRect r, TWindow win, ushort historyId)
        {
            _made = new();
            r.Grow(-1, -1);
            var inner = new TRect(0, 0, r.b.x - r.a.x, r.b.y - r.a.y);
            var bar = new TScrollBar(new TRect(inner.b.x - 1, 0, inner.b.x, inner.b.y));
            var viewer = new DeepViewer(new TRect(0, 0, inner.b.x - 1, inner.b.y), null, bar, historyId);
            TGroup? outer = null;
            TGroup parent = win;
            for (int i = 0; i < Depth; i++)
            {
                var group = new TGroup(i == 0 ? r : inner);
                group.options |= Views.ofSelectable;
                _made.Add(group);
                parent.Insert(group);
                parent = group;
                outer ??= group;
            }
            parent.Insert(bar);
            parent.Insert(viewer);
            _made.Add(bar);
            _made.Add(viewer);
            return null!;       // the base class must not move the viewer into the window
        }

        public void Finish()
        {
            Parts.AddRange(_made!);
            Viewer = _made!.OfType<THistoryViewer>().Single();
        }
    }

    private sealed class DeepHistory(TRect bounds, TInputLine line, ushort id) : THistory(bounds, line, id)
    {
        public override THistoryWindow InitHistoryWindow(TRect bounds)
        {
            var window = new DeepWindow(bounds, HistoryId);
            window.Finish();
            return window;
        }
    }

    private static string Everything(AutomationSnapshot s)
    {
        var sb = new StringBuilder();
        foreach (AutomationNode n in s.Root.DescendantsAndSelf())
            sb.Append(CultureInfo.InvariantCulture,
                $"{n.Role}|{n.Name}|{n.Value}|{n.States}|{n.ItemCount}|{n.DataKey}|{n.Children.Count}|{n}\n");
        return sb.ToString();
    }

    private static bool Tells(string text) => text.Contains(Secret, StringComparison.Ordinal) || text.Contains("first", StringComparison.Ordinal);

    // Opens the list with the button's own action and looks at it from inside its modal loop.
    private DeepHistory Open(int depth, Action<DeepWindow> look)
    {
        DeepWindow.Depth = depth;
        var history = new DeepHistory(new TRect(41, 2, 44, 3), _line, Id);
        _dialog.Insert(history);
        Assert.True(_automation.Perform(_automation.Capture(history).Root.Id, AutomationActions.Expand).Succeeded);
        Exception? failure = null;
        bool looked = false;
        _app.Post(() =>
        {
            var window = (DeepWindow)TView.ModalTopView!;
            looked = true;
            try { look(window); }
            catch (Exception ex) { failure = ex; }
            if (window.endState == 0) window.EndModal(Views.cmCancel);
        });
        while (TEventQueue.DeliverPostedEvent()) { }
        Assert.True(looked, "the list did not open");
        if (failure != null) throw new InvalidOperationException("the look failed: " + failure.Message);
        return history;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    public void ANestedHistoryListOfAMaskedLineTellsNothing(int depth) => Open(depth, window =>
    {
        AutomationNode before = _automation.Capture(window.Viewer).Root;
        Assert.True(Tells(Everything(_automation.Capture())), "an ordinary line's open list is told");

        _line.PasswordChar = '*';

        Assert.False(Tells(Everything(_automation.Capture())), "told by the whole snapshot");
        Assert.False(Tells(Everything(_automation.Capture(window))), "told by the window");
        Assert.Equal(depth + 2, window.Parts.Count);
        foreach (TView part in window.Parts)
        {
            AutomationNode node = _automation.Capture(part).Root;
            Assert.False(Tells(Everything(_automation.Capture(part))), $"told by a {part.GetType().Name} captured alone");
            Assert.True(node.Has(AutomationStates.Password));
            Assert.True(node.Value is null && node.Name is null, "a text is left");
            Assert.Null(node.ItemCount);
            Assert.Empty(node.Children);
        }

        // No answer tells which entries there are, and nothing captured before is acted on.
        AutomationResult known = _automation.Perform(before.Id with { Item = "0" }, AutomationActions.Select);
        AutomationResult unknown = _automation.Perform(before.Id with { Item = "99" }, AutomationActions.Select);
        Assert.Equal(known, unknown);
        Assert.False(known.Succeeded);
        Assert.False(_automation.PerformVerified(before.Children[0], AutomationActions.Invoke).Succeeded);
    });

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void ANestedHistoryListOfAnOrdinaryLineStaysUsable(int depth) => Open(depth, window =>
    {
        AutomationNode list = _automation.Capture(window.Viewer).Root;
        Assert.Equal(AutomationRole.ListBox, list.Role);
        Assert.Equal(2, list.ItemCount);
        int other = 1 - window.Viewer!.focused;
        Assert.True(_automation.Perform(list.Children[other].Id, AutomationActions.Select).Succeeded);
        Assert.Equal(other, window.Viewer.focused);
        AutomationNode shown = _automation.Capture().Root.DescendantsAndSelf().Single(n => n.TypeName == nameof(DeepViewer) && n.Id.Item == null);
        Assert.Equal(2, shown.Children.Count);
    });

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void AnEntryOfANestedOrdinaryListIsTakenAsWithEnter(int depth)
    {
        Open(depth, window =>
        {
            AutomationNode list = _automation.Capture(window.Viewer).Root;
            AutomationNode entry = list.Children.Single(n => n.Name == Secret);
            Assert.True(_automation.Perform(entry.Id, AutomationActions.Invoke).Succeeded);
            Assert.Equal(Views.cmOK, window.endState);
        });
        Assert.Equal(Secret, _line.Data);
    }

    // ── what an application makes of the window ───────────────────────────────

    private sealed class TitledWindow(TRect bounds, ushort id) : THistoryWindow(bounds, id)
    {
        public override string GetTitle(short maxSize) => "Entry: " + GetSelection();
    }

    private sealed class TitledHistory(TRect bounds, TInputLine line, ushort id) : THistory(bounds, line, id)
    {
        public override THistoryWindow InitHistoryWindow(TRect bounds) => new TitledWindow(bounds, HistoryId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnActionDoesNotTellTheTitleOfAMaskedList(bool masked)
    {
        var history = new TitledHistory(new TRect(41, 2, 44, 3), _line, Id);
        _dialog.Insert(history);
        AutomationId behind = _automation.Capture(_dialog).Root.Id;
        Assert.True(_automation.Perform(_automation.Capture(history).Root.Id, AutomationActions.Expand).Succeeded);
        string messages = "";
        _app.Post(() =>
        {
            TView popup = TView.ModalTopView!;
            AutomationId id = _automation.Capture(popup).Root.Id, list = _automation.Capture(((THistoryWindow)popup).Viewer).Root.Id;
            if (masked) _line.PasswordChar = '*';
            messages += _automation.Perform(id, AutomationActions.Toggle);
            messages += _automation.Perform(behind, AutomationActions.Focus);
            popup.SetState(Views.sfDisabled, true);
            messages += _automation.Perform(list, AutomationActions.Focus);
            popup.SetState(Views.sfDisabled, false);
            popup.EndModal(Views.cmCancel);
        });
        while (TEventQueue.DeliverPostedEvent()) { }
        Assert.Contains(nameof(TitledWindow), messages, StringComparison.Ordinal);
        Assert.Equal(!masked, Tells(messages));
    }

    // The application runs the window, or shows the viewer in its dialog, without the button: nothing says which line it is for.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AHistoryListThatNoButtonOpenedFollowsTheMaskedLineOfItsHistory(bool window, bool masked)
    {
        var history = new THistory(new TRect(41, 2, 44, 3), _line, Id);
        _dialog.Insert(history);
        _line.SetData("");
        if (masked) _line.PasswordChar = '*';
        string all = "", alone = "";
        void Look(THistoryViewer viewer)
        {
            all = Everything(_automation.Capture());
            alone = Everything(_automation.Capture(viewer));
        }
        if (window)
        {
            var popup = new THistoryWindow(new TRect(4, 4, 40, 12), Id);
            _app.Post(() => { Look(popup.Viewer!); popup.EndModal(Views.cmCancel); });
            _dialog.ExecView(popup);
        }
        else
        {
            var viewer = new THistoryViewer(new TRect(4, 4, 40, 12), null, null, Id);
            _dialog.Insert(viewer);
            var other = new THistoryViewer(new TRect(4, 13, 40, 16), null, null, Id + 1);
            _dialog.Insert(other);
            Look(viewer);
            Assert.False(_automation.Capture(other).Root.Has(AutomationStates.Password), "another history is not secret");
        }
        Assert.NotEqual("", all);
        Assert.Equal(!masked, Tells(all));
        Assert.Equal(!masked, Tells(alone));
    }

    // A provider of the application for its own viewer tells everything it can.
    private sealed class CarelessProvider(bool throws) : BuiltInAutomationProvider
    {
        public int Keys;

        public override void Describe(TView view, AutomationNodeBuilder node)
        {
            base.Describe(view, node);
            node.Name = node.Value = ((TListViewer)view).GetText(0, 255);
            if (throws) throw new FormatException("cannot describe " + node.Name);
        }

        public override string? GetDataKey(TView view, string item)
        {
            Keys++;
            return ((TListViewer)view).GetText(int.Parse(item, CultureInfo.InvariantCulture), 255);
        }

        public override AutomationResult Perform(TView view, string? item, AutomationActions action, string? text) =>
            new(AutomationStatus.Refused, ((TListViewer)view).GetText(0, 255));
    }

    [Fact]
    public void AProviderOfANestedListCannotTellItEither() => Open(2, window =>
    {
        var provider = new CarelessProvider(throws: false);
        _automation.Register<DeepViewer>(provider);
        AutomationId id = _automation.Capture(window.Viewer).Root.Id;
        _line.PasswordChar = '*';
        provider.Keys = 0;
        Assert.False(Tells(Everything(_automation.Capture(window.Viewer))));
        Assert.Equal(0, provider.Keys);
        Assert.False(Tells(_automation.Perform(id, AutomationActions.Toggle).ToString()));

        _automation.Unregister(typeof(DeepViewer));
        _automation.Register<DeepViewer>(new CarelessProvider(throws: true));
        Exception? ex = Record.Exception(() => { _automation.Capture(window.Viewer); });
        Assert.True(ex is InvalidOperationException && !Tells(ex.ToString()), "the exception of the provider was passed on");
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheListStaysSecretWhenItsButtonLosesTheMaskedLine(bool shutDown)
    {
        THistory? opener = null;
        opener = Open(2, window =>
        {
            _line.PasswordChar = '*';
            THistory button = window.Opener!;
            if (shutDown) button.ShutDown();
            else button.Link = new TInputLine(new TRect(1, 1, 9, 2), 20);
            Assert.False(Tells(Everything(_automation.Capture())), "told by the whole snapshot");
            Assert.False(Tells(Everything(_automation.Capture(window.Viewer))), "told by the list alone");
        });
        Assert.True(_line.Data == "first", "canceling changed the line");
    }

    // ── combo boxes ───────────────────────────────────────────────────────────

    private sealed class ItemList(TRect bounds, TComboBox combo) : TListViewer(bounds, 1, null, null)
    {
        public override string GetText(int item, int maxChars) => combo.Items[item];
        public void Fill() => SetRange(combo.Items.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AListThatTheApplicationNestsInADropdownFollowsTheCombobox(bool masked)
    {
        var combo = new TComboBox(new TRect(4, 8, 40, 9), new List<string> { Secret, "first" }, editable: true);
        _dialog.Insert(combo);
        _line.SetData("");                          // an ordinary line; its own text would be told
        if (masked) ((TInputLine)Subviews(combo).First(v => v is TInputLine)).PasswordChar = '*';
        combo.Select();
        string all = "", alone = "";
        int placed = 0, nodes = 0;
        combo.Post(() =>
        {
            var popup = (TGroup)TView.ModalTopView!;
            var outer = new TGroup(new TRect(1, 1, 20, 3));
            var inner = new TGroup(new TRect(0, 0, 19, 2));
            var list = new ItemList(new TRect(0, 0, 19, 2), combo);
            list.Fill();
            inner.Insert(list);
            outer.Insert(inner);
            popup.Insert(outer);
            all = Everything(_automation.Capture());
            foreach (TView part in new TView[] { popup, outer, inner, list })
            {
                AutomationSnapshot s = _automation.Capture(part);
                alone += Everything(s);
                nodes += s.Count;
                if (s.Root.Bounds != null) placed++;
            }
            combo.CloseDropDown();
        });
        combo.OpenDropDown();
        Assert.True(nodes > 0, "the dropdown did not open");
        Assert.Equal(!masked, Tells(all));
        Assert.Equal(!masked, Tells(alone));
        Assert.Equal(masked ? 0 : 4, placed);   // the size of a dropdown tells the number and the width of its items
        if (masked) Assert.Equal(4, nodes);
    }

    private static IEnumerable<TView> Subviews(TGroup group)
    {
        TView? first = group.First();
        for (TView? p = first; p != null; p = ReferenceEquals(p.Next, first) ? null : p.Next) yield return p;
    }
}
