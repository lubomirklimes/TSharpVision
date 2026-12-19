using System.Text;
using TSharpVision;
using TSharpVision.Automation;
using TSharpVision.Constants;
using TSharpVision.HexView;
using TSharpVision.TableView;

namespace AutomationProbe;

/// <summary>An ordinary application. It knows nothing of the scenarios; the names it gives its views are all it does for them.</summary>
internal sealed class ProbeApp : TApplication
{
    public const ushort Edit = 211, Delete = 212, Never = 213, Forward = 2201, Forwarded = 2202, Count = 2203, Other = 2204, Confirmed = 2205;
    private const ushort NameHistory = 40, SecretHistory = 41;

    private readonly Secrets _secrets;
    private readonly string _helpPath;
    private Fpstream? _help;

    public readonly OrderList Orders = Named(new OrderList(new TRect(2, 2, 30, 8)), "orders");
    public readonly Dictionary<ushort, int> Handled = new();
    public readonly List<string> Log = new();

    public readonly TInputLine FullName = Named(new TInputLine(new TRect(12, 1, 30, 2), 12), "person.name");
    public readonly TInputLine Age = Named(new TInputLine(new TRect(12, 3, 20, 4), 3) { Validator = new TFilterValidator("0123456789") }, "person.age");
    public readonly TCheckBoxes Options = Named(new TCheckBoxes(new TRect(2, 5, 20, 8), new TSItem("~R~ush", new TSItem("~G~ift", new TSItem("~I~nsured", null)))), "options");
    public readonly TRadioButtons Size = Named(new TRadioButtons(new TRect(22, 5, 36, 8), new TSItem("~S~mall", new TSItem("~M~edium", new TSItem("~L~arge", null)))), "size");
    public readonly TComboBox Color = Named(new TComboBox(new TRect(2, 9, 20, 10), new[] { "Red", "Green", "Blue" }), "color");
    public readonly TComboBox City = Named(new TComboBox(new TRect(22, 9, 40, 10), new[] { "Brno", "Praha" }, editable: true, maxLength: 10), "city");
    public readonly TListBox Plain = Named(new TListBox(new TRect(42, 1, 56, 4), 1, null), "plain");
    public readonly TOutline Tree = Named(new TOutline(new TRect(42, 5, 60, 10), null, null,
        new TNode("root", new TNode("branch", new TNode("leaf", null, new TNode("twig", null, null)), null, false), null)), "tree");
    public readonly THelpViewer Help;

    public readonly Gauge Level = Named(new Gauge(new TRect(2, 1, 20, 2)), "gauge");
    public readonly FineGauge Fine = Named(new FineGauge(new TRect(2, 3, 20, 4)), "gauge.fine");
    public readonly Troublemaker Trouble = Named(new Troublemaker(new TRect(2, 5, 20, 6)), "trouble");
    public readonly SwitchButton CountButton = Named(new SwitchButton(new TRect(2, 14, 14, 16), "Count", Count), "main.count");

    public readonly ReportingTable Table = Named(new ReportingTable(new TRect(1, 1, 40, 12)), "table");
    public readonly ReportingHex Hex = Named(new ReportingHex(new TRect(42, 1, 92, 12)), "hex");

    public readonly TInputLine Password = Named(new TInputLine(new TRect(14, 1, 50, 2), 60) { PasswordChar = '*' }, "password");
    public readonly TInputLine Phrase = Named(new TInputLine(new TRect(14, 3, 50, 4), 60), "phrase");
    public readonly TComboBox SecretChoice;

    /// <summary>Set to keep the event loop from ever running out of work.</summary>
    public volatile bool Busy;

    public ProbeApp(Secrets secrets, string helpPath)
    {
        _secrets = secrets;
        _helpPath = helpPath;
        DisableCommand(Never);
        Named(MenuBar!, "menu");
        Named(StatusLine!, "status");

        TWindow main = Window("main", "Orders", new TRect(0, 0, 60, 20));
        main.Insert(Orders);
        main.Insert(Named(new TButton(new TRect(2, 10, 14, 12), "Edit", Edit, ButtonConstants.bfNormal), "main.edit"));
        main.Insert(Named(new TButton(new TRect(16, 10, 28, 12), "Delete", Delete, ButtonConstants.bfNormal), "main.delete"));
        main.Insert(Named(new TButton(new TRect(30, 10, 42, 12), "Never", Never, ButtonConstants.bfNormal), "main.never"));
        main.Insert(CountButton);
        main.Insert(Named(new TButton(new TRect(16, 14, 28, 16), "Other", Other, ButtonConstants.bfNormal), "main.other"));
        main.Insert(Named(new TButton(new TRect(30, 14, 42, 16), "Forward", Forward, ButtonConstants.bfNormal), "main.forward"));
        Orders.Open = Ask;
        Orders.Changed();

        TWindow person = Window("person", "Person", new TRect(5, 2, 75, 36));
        person.Insert(FullName);
        person.Insert(new TLabel(new TRect(1, 1, 11, 2), "~N~ame", FullName));
        person.Insert(Named(new THistory(new TRect(31, 1, 34, 2), FullName, NameHistory), "person.name.history"));
        person.Insert(Age);
        person.Insert(new TLabel(new TRect(1, 3, 11, 4), "~A~ge", Age));
        person.Insert(Options);
        person.Insert(new TLabel(new TRect(1, 4, 11, 5), "O~p~tions", Options));
        person.Insert(Size);
        person.Insert(Color);
        person.Insert(City);
        person.Insert(Plain);
        person.Insert(Tree);
        Options.SetButtonState(4, false);
        var words = new TStringCollection();
        foreach (string word in new[] { "alpha", "beta", "gamma" }) words.Insert(word);
        Plain.NewList(words);
        Help = Named(OpenHelp(new TRect(2, 12, 40, 20)), "help");
        person.Insert(Help);
        THistoryList.Add(NameHistory, "Earlier");

        TWindow custom = Window("custom", "Custom", new TRect(10, 4, 60, 16));
        custom.Insert(Level);
        custom.Insert(Fine);
        custom.Insert(Trouble);
        custom.Insert(Named(new TStaticText(new TRect(2, 7, 20, 8), "one"), "twin"));
        custom.Insert(Named(new TStaticText(new TRect(2, 8, 20, 9), "two"), "twin"));

        TWindow data = Window("data", "Data", new TRect(2, 8, 98, 24));
        data.Insert(Table);
        data.Insert(new TLabel(new TRect(1, 0, 10, 1), "~T~able", Table));
        data.Insert(Hex);

        TWindow vault = Window("vault", "Vault", new TRect(12, 6, 80, 20));
        SecretChoice = Named(new TComboBox(new TRect(14, 5, 50, 6), Enumerable.Range(0, Secrets.Choices).Select(i => secrets.Choice + i), editable: true), "choice");
        vault.Insert(Password);
        vault.Insert(new TLabel(new TRect(1, 1, 13, 2), "Pass~w~ord", Password));
        vault.Insert(Phrase);
        vault.Insert(new TLabel(new TRect(1, 3, 13, 4), "P~h~rase", Phrase));
        vault.Insert(Named(new NestedHistory(new TRect(51, 3, 54, 4), Phrase, SecretHistory), "phrase.history"));
        vault.Insert(SecretChoice);
        Password.Validator = new QuotingValidator { Field = Password };
        Password.SetData(secrets.Password);
        MaskChoice();

        main.Select();
        Orders.Select();
    }

    /// <summary>All that the controls hold and what was handled, to compare; it is never written anywhere.</summary>
    public string State() => string.Join('|',
        Orders.focused, string.Join(',', Orders.Orders.Select(o => o.Id + o.Customer)), Plain.focused, FullName.Data, Age.Data, Options.value, Size.value,
        Color.SelectedIndex, Color.Text, City.Text, Tree.root!.childList!.expanded, Tree.foc, Help.selected, Help.topic.GetHashCode(), Level.Level, Fine.Level,
        Table.CurrentRow, Table.CurrentColumn, Hex.TopOffset, Password.Data, Phrase.Data, SecretChoice.SelectedIndex, SecretChoice.Text,
        string.Join(',', Handled.OrderBy(h => h.Key).Select(h => $"{h.Key}={h.Value}")), string.Join(',', Log));

    /// <summary>Fills the phrase's history; the phrase is not masked yet.</summary>
    public void FillPhrase()
    {
        THistoryList.Add(SecretHistory, _secrets.Entry);
        THistoryList.Add(SecretHistory, _secrets.OtherEntry);
        Phrase.SetData("visible");
    }

    /// <summary>Masks the text of the editable combo box as an application does: its input line is a part of it.</summary>
    private void MaskChoice()
    {
        SecretChoice.SelectedIndex = 3;
        TView? first = SecretChoice.First();
        for (TView? v = first; v != null; v = ReferenceEquals(v.Next, first) ? null : v.Next)
            if (v is TInputLine line) line.PasswordChar = '*';
    }

    private static T Named<T>(T view, string name) where T : TView
    {
        view.SetAutomationName(name);
        return view;
    }

    private TWindow Window(string name, string title, TRect bounds)
    {
        TWindow window = Named(new TWindow(bounds, title, 0), name);
        DeskTop!.Insert(window);
        return window;
    }

    public override TMenuBar InitMenuBar(TRect r)
    {
        r.b.y = r.a.y + 1;
        var recent = new TMenu(new TMenuItem("~F~orward it", Forward, Keys.kbNoKey));
        var locked = new TMenuItem("~L~ocked", Keys.kbNoKey, new TMenu(new TMenuItem("~I~nside", Count, Keys.kbNoKey))) { Disabled = true };
        TSubMenu file = new TSubMenu("~F~ile", Keys.kbNoKey)
            + new TMenuItem("~C~ount", Count, Keys.kbNoKey)
            + new TMenuItem("~N~ever", Never, Keys.kbNoKey)
            + TMenuItem.NewLine()
            + new TMenuItem("~R~ecent", Keys.kbNoKey, recent)
            + locked;
        return new TMenuBar(r, file);
    }

    public override TStatusLine InitStatusLine(TRect r)
    {
        r.a.y = r.b.y - 1;
        return new TStatusLine(r, new TStatusDef(0, 0xFFFF)
            + new TStatusItem("~F5~ Count", Keys.kbF5, Count)
            + new TStatusItem("~F6~ Never", Keys.kbF6, Never)
            + new TStatusItem("~Alt-X~ Exit", Keys.kbAltX, Views.cmQuit));
    }

    public override void HandleEvent(ref TEvent ev)
    {
        if (ev.What == Events.evCommand && ev.message.command is Edit or Delete or Forward or Forwarded or Count or Other or Confirmed)
        {
            ushort command = ev.message.command;
            ClearEvent(ref ev);
            Handled[command] = Handled.GetValueOrDefault(command) + 1;
            if (command == Edit) Ask(Orders.Current!);
            if (command == Delete) Remove(Orders.Current!);
            if (command == Forward) PutEvent(Events.evCommand, Forwarded, null);
            if (command == Confirmed) Log.Add("confirmed");
            return;
        }
        base.HandleEvent(ref ev);
    }

    public override void Idle()
    {
        base.Idle();
        // An order of Jones may not be deleted. The application finds that out when it is idle, as Turbo Vision programs do.
        if (Orders.Current is { Customer: not "Jones" }) EnableCommand(Delete); else DisableCommand(Delete);
        if (Busy) Post(static () => { });
    }

    private void Remove(Order order)
    {
        if (!Confirm("Delete?")) return;
        Orders.Orders.Remove(order);
        Orders.Changed();
        Log.Add("deleted " + order.Id);
    }

    private void Ask(Order order)
    {
        var dialog = Named(new TDialog(new TRect(10, 5, 60, 18), "Order"), "edit");
        var customer = Named(new TInputLine(new TRect(12, 2, 40, 3), 30), "edit.customer");
        customer.SetData(order.Customer);
        dialog.Insert(customer);
        dialog.Insert(new TLabel(new TRect(1, 2, 11, 3), "~C~ustomer", customer));
        AddAnswers(dialog, 8);
        dialog.SelectNext(false);
        ushort answer = DeskTop!.ExecView(dialog);
        string typed = customer.Data;
        dialog.ShutDown();
        if (answer != Views.cmOK || (typed != order.Customer && !Confirm("Save?")))
        {
            Log.Add("left " + order.Id);
            return;
        }
        order.Customer = typed;
        Orders.Changed();
        PutEvent(Events.evCommand, Confirmed, null);
    }

    // Its buttons are named like those of the other dialog.
    private bool Confirm(string question)
    {
        var dialog = Named(new TDialog(new TRect(20, 9, 50, 17), question), "confirm");
        AddAnswers(dialog, 4);
        ushort answer = DeskTop!.ExecView(dialog);
        dialog.ShutDown();
        return answer == Views.cmOK;
    }

    private static void AddAnswers(TDialog dialog, int y)
    {
        dialog.Insert(Named(new TButton(new TRect(2, y, 12, y + 2), "OK", Views.cmOK, ButtonConstants.bfDefault), "ok"));
        dialog.Insert(Named(new TButton(new TRect(14, y, 26, y + 2), "Cancel", Views.cmCancel, ButtonConstants.bfNormal), "cancel"));
    }

    private THelpViewer OpenHelp(TRect bounds)
    {
        var stream = new Fpstream(_helpPath);
        var file = new THelpFile(stream);
        Put(1, "\n Contents\nread more here\n", (16, 4, 2));
        Put(2, "Second page\nand back again\n", (16, 4, 1));
        file.Flush();
        stream.Close();
        _help = new Fpstream(_helpPath);
        return new THelpViewer(bounds, null, null, new THelpFile(_help), 1);

        void Put(ushort number, string text, (ushort Offset, byte Length, ushort Topic) link)
        {
            var topic = new THelpTopic();
            byte[] bytes = Encoding.ASCII.GetBytes(text);
            topic.AddParagraph(new TParagraph { text = bytes, size = (ushort)bytes.Length, wrap = false });
            topic.AddCrossRef(new TCrossRef { @ref = link.Topic, offset = link.Offset, length = link.Length });
            file.RecordPositionInIndex(number);
            file.PutTopic(topic);
        }
    }

    public override void ShutDown()
    {
        _help?.Close();
        _help = null;
        base.ShutDown();
    }
}

/// <summary>A button that the application can give another command.</summary>
internal sealed class SwitchButton(TRect bounds, string title, ushort command) : TButton(bounds, title, command, ButtonConstants.bfNormal)
{
    public void SwitchTo(ushort command) => Command = command;
}

/// <summary>
/// What an application offers when others wait for work outside its event loop: something that is told of every change. The
/// framework's settled wait does not cover the reading of data.
/// </summary>
internal sealed class ChangeSignal
{
    private TaskCompletionSource _next = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Completes with the next change after this call.</summary>
    public Task Next => Volatile.Read(ref _next).Task;

    public void Raise() => Interlocked.Exchange(ref _next, new(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
}

internal sealed class ReportingTable(TRect bounds) : TTableView(bounds, null, null)
{
    public readonly ChangeSignal Changes = new();
    protected override void OnViewChanged() => Changes?.Raise();
}

internal sealed class ReportingHex(TRect bounds) : THexView(bounds, null)
{
    public readonly ChangeSignal Changes = new();
    protected override void OnViewChanged() => Changes?.Raise();
}

/// <summary>Rows that are made when they are read, and only after the gate has been opened.</summary>
internal sealed class ItemSource(long count, string prefix, Task gate) : ITableDataSource
{
    public IReadOnlyList<TableColumn> Columns { get; } = [new("Number", 10), new("Title", 16)];
    public long? RowCount => count;
    public int RowsRead;

    public async ValueTask<TableRowBlock> ReadRowsAsync(long start, int wanted, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        int n = (int)Math.Min(wanted, count - start);
        Interlocked.Add(ref RowsRead, n);
        var rows = new TableRow[n];
        for (int i = 0; i < n; i++)
            rows[i] = new TableRow(new[] { new TableCell($"{start + i}"), new TableCell($"Title {prefix}{start + i}") }, tag: prefix + (start + i));
        return new TableRowBlock(start, rows, start + n >= count);
    }
}

internal sealed class ByteSource(byte[] bytes, Task gate) : IHexDataSource
{
    public long? Length => bytes.Length;

    public async ValueTask<int> ReadAsync(long offset, Memory<byte> destination, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        int n = (int)Math.Min(destination.Length, bytes.Length - offset);
        bytes.AsMemory((int)offset, n).CopyTo(destination);
        return n;
    }
}
