// TV20-R4b.2: an ordinary application driven only through the public automation API, as a test of its own would: capture, resolve
// an assigned name or a data key, perform a verified action, wait until the program has settled, look again. No Task.Delay, no polling.
#pragma warning disable TSVAUTO001
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using TSharpVision;
using TSharpVision.Automation;
using TSharpVision.Constants;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Automation;

[Collection("NonParallel")]
public sealed class AutomationWorkflowTests : IDisposable
{
    private const ushort Edit = 211, Delete = 212, Saved = 2201, Logged = 2202;

    private sealed class Order(string id, string customer)
    {
        public readonly string Id = id;
        public string Customer = customer;
    }

    private sealed class OrderList : TListViewer
    {
        public readonly List<Order> Orders = new() { new("4711", "Smith"), new("4712", "Smith"), new("4713", "Jones") };
        public Action<Order>? Open;
        public OrderList() : base(new TRect(2, 2, 40, 10), 1, null, null) => SetRange(Orders.Count);
        public Order? Current => focused < Orders.Count ? Orders[focused] : null;
        public override string GetText(int item, int maxChars) => (uint)item < (uint)Orders.Count ? Orders[item].Customer : "";
        public override void SelectItem(int item) => Open?.Invoke(Orders[item]);
    }

    private sealed class OrderKeys : BuiltInAutomationProvider
    {
        public override string? GetDataKey(TView view, string item) =>
            int.TryParse(item, NumberStyles.None, CultureInfo.InvariantCulture, out int i) && view is OrderList list && i < list.Orders.Count
                ? list.Orders[i].Id : null;
    }

    private sealed class OrderApp : LiveApp
    {
        public readonly OrderList List = new OrderList().Named("orders");
        public readonly TStaticText Log = new TStaticText(new TRect(2, 11, 40, 12), "").Named("log");
        public readonly List<string> Events = new();

        public OrderApp()
        {
            TWindow window = new TWindow(new TRect(1, 1, 60, 30), "Orders", 0).Named("main");
            window.Insert(List);
            window.Insert(Log);
            window.Insert(new TButton(new TRect(2, 14, 14, 16), "Edit", Edit, ButtonConstants.bfNormal).Named("main.edit"));
            window.Insert(new TButton(new TRect(16, 14, 28, 16), "Delete", Delete, ButtonConstants.bfNormal).Named("main.delete"));
            DeskTop!.Insert(window);
            List.Select();
            List.Open = Ask;
            OnCommand = Handle;
            // An order of Jones may not be deleted: known only when the loop is idle.
            OnIdle = () =>
            {
                if (List.Current is { Customer: not "Jones" }) EnableCommand(Delete); else DisableCommand(Delete);
            };
        }

        private void Handle(ushort command)
        {
            if (command == Edit) Ask(List.Current!);
            if (command == Delete && Confirm("Delete?"))
            {
                List.Orders.Remove(List.Current!);
                List.SetRange(List.Orders.Count);
                List.DrawView();
            }
            if (command == Saved) Put(Logged);                     // forwards
            if (command == Logged) Events.Add("logged");
        }

        private void Ask(Order order)
        {
            var dialog = new TDialog(new TRect(8, 5, 58, 18), "Order").Named("edit");
            var customer = new TInputLine(new TRect(12, 2, 40, 3), 30).Named("edit.customer");
            customer.SetData(order.Customer);
            dialog.Insert(customer);
            dialog.Insert(new TLabel(new TRect(2, 2, 11, 3), "~C~ustomer", customer));
            dialog.Insert(new TButton(new TRect(2, 8, 12, 10), "OK", Views.cmOK, ButtonConstants.bfDefault).Named("ok"));
            dialog.Insert(new TButton(new TRect(14, 8, 26, 10), "Cancel", Views.cmCancel, ButtonConstants.bfNormal).Named("cancel"));
            dialog.SelectNext(false);
            ushort result = DeskTop!.ExecView(dialog);
            string typed = customer.Data;
            dialog.ShutDown();
            if (result != Views.cmOK || (typed != order.Customer && !Confirm("Save?"))) return;
            order.Customer = typed;
            List.DrawView();
            Put(Saved);
        }

        // Its buttons are called like those of the other dialog: only the scope tells them apart.
        private bool Confirm(string question)
        {
            var dialog = new TDialog(new TRect(20, 9, 50, 17), question).Named("confirm");
            dialog.Insert(new TButton(new TRect(2, 4, 12, 6), "OK", Views.cmOK, ButtonConstants.bfDefault).Named("ok"));
            dialog.Insert(new TButton(new TRect(14, 4, 26, 6), "Cancel", Views.cmCancel, ButtonConstants.bfNormal).Named("cancel"));
            ushort result = DeskTop!.ExecView(dialog);
            dialog.ShutDown();
            return result == Views.cmOK;
        }
    }

    private readonly LiveProgram<OrderApp> _live = new(() => new OrderApp());
    private TAutomation Automation => _live.Automation;

    public AutomationWorkflowTests() => Automation.Register<OrderList>(new OrderKeys());

    public void Dispose()
    {
        TView.EnableCommand(Delete);
        _live.Dispose();
    }

    private static AutomationSelector Named(string name, string? within = null) =>
        new() { AssignedName = name, Within = within == null ? null : new() { AssignedName = within } };

    private static AutomationSelector Row(string id) => new() { DataKey = id, Within = Named("orders") };

    private async Task Do(AutomationSelector selector, AutomationActions action, string? text = null)
    {
        AutomationResult result = await Automation.PerformVerifiedAsync(await _live.Node(selector), action, text, _live.Deadline);
        Assert.Equal(AutomationResult.Success, result);
        await _live.Settled();
    }

    private async Task<string?> Modal() => (await Automation.CaptureAsync()) is { ModalView: { } modal } ui ? ui.Find(modal)!.AssignedName : null;

    [Fact]
    public async Task AnOrderIsSelectedByKeyEditedAndConfirmedThroughNestedDialogs()
    {
        await _live.Settled();
        await Do(Row("4712"), AutomationActions.Select);
        await Do(Named("main.edit"), AutomationActions.Invoke);
        Assert.Equal("edit", await Modal());
        Assert.Equal("Smith", (await _live.Node("edit.customer")).Value);
        await Do(Named("edit.customer"), AutomationActions.SetText, "Miller");
        await Do(Named("ok", "edit"), AutomationActions.Invoke);
        Assert.Equal("confirm", await Modal());
        await Do(Named("ok", "confirm"), AutomationActions.Invoke);

        Assert.Null(await Modal());
        Assert.Equal("Miller", (await _live.Node(Row("4712"))).Name);
        Assert.Equal("Smith", (await _live.Node(Row("4711"))).Name);
        Assert.Equal(new[] { "logged" }, await _live.On(() => _live.App.Events.ToArray()));    // the forwarded command too
    }

    [Fact]
    public async Task ACanceledDialogChangesNothing()
    {
        await _live.Settled();
        await Do(Row("4711"), AutomationActions.Select);
        foreach (string leave in new[] { "edit", "confirm" })
        {
            await Do(Named("main.edit"), AutomationActions.Invoke);
            await Do(Named("edit.customer"), AutomationActions.SetText, "Nobody");
            if (leave == "confirm") await Do(Named("ok", "edit"), AutomationActions.Invoke);
            await Do(Named("cancel", leave), AutomationActions.Invoke);
            Assert.Null(await Modal());
        }
        Assert.Equal("Smith", (await _live.Node(Row("4711"))).Name);
        Assert.Empty(await _live.On(() => _live.App.Events.ToArray()));
    }

    [Fact]
    public async Task AnActionThatRunsItsDialogItselfIsNotAwaitedFirst()
    {
        await _live.Settled();
        // Opening an item calls the application, which runs the dialog: the action ends only with it.
        Task<AutomationResult> open = Automation.PerformVerifiedAsync(await _live.Node(Row("4713")), AutomationActions.Invoke, cancellationToken: _live.Deadline);
        await _live.Settled();
        Assert.Equal("edit", await Modal());
        Assert.False(open.IsCompleted);
        Assert.Equal("Jones", (await _live.Node("edit.customer")).Value);
        await Do(Named("cancel", "edit"), AutomationActions.Invoke);
        Assert.True((await open).Succeeded);
        Assert.Null(await Modal());
    }

    [Fact]
    public async Task ACommandThatIdleWorkSwitchesIsSeenWhenTheProgramHasSettled()
    {
        await _live.Settled();
        for (int i = 0; i < 5; i++)
        {
            await Do(Row("4713"), AutomationActions.Select);
            AutomationNode delete = await _live.Node("main.delete");
            Assert.False(delete.Has(AutomationStates.Enabled));
            Assert.Equal(AutomationStatus.Disabled, (await Automation.PerformVerifiedAsync(delete, AutomationActions.Invoke)).Status);
            await Do(Row("4711"), AutomationActions.Select);
            Assert.True((await _live.Node("main.delete")).Has(AutomationStates.Enabled));
        }
        AutomationNode second = await _live.Node(Row("4712"));
        await Do(Named("main.delete"), AutomationActions.Invoke);
        await Do(Named("ok", "confirm"), AutomationActions.Invoke);
        AutomationSnapshot ui = await Automation.CaptureAsync();
        Assert.Equal(AutomationMatchStatus.NotFound, ui.Resolve(Row("4711")).Status);
        Assert.Equal("0", ui.Resolve(Row("4712")).Node!.Id.Item);  // moved up: the old node is stale, the key finds it
        Assert.Equal(AutomationStatus.Stale, (await Automation.PerformVerifiedAsync(second, AutomationActions.Select)).Status);
    }

    [Fact]
    public async Task TheProgramIsLeftFromItsStatusLineAndTheWaitEndsWithIt()
    {
        await _live.Settled();
        AutomationNode exit = await _live.Node(new AutomationSelector { Role = AutomationRole.StatusItem, Name = "Alt-X Exit" });
        Assert.True((await Automation.PerformVerifiedAsync(exit, AutomationActions.Invoke)).Succeeded);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(_live.Settled);
        _live.Ended();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Automation.CaptureAsync());
    }

    [Fact]
    public async Task TheProgramIsLeftWhileTwoDialogsAreOpen()
    {
        await _live.Settled();
        await Do(Named("main.edit"), AutomationActions.Invoke);
        await Do(Named("edit.customer"), AutomationActions.SetText, "X");
        await Do(Named("ok", "edit"), AutomationActions.Invoke);
        Assert.Equal("confirm", await Modal());
        Assert.True((await Automation.PerformVerifiedAsync(
            await _live.Node(new AutomationSelector { Role = AutomationRole.StatusItem, Name = "Alt-X Exit" }), AutomationActions.Invoke)).Succeeded);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(_live.Settled);
        _live.Ended();
    }
}
