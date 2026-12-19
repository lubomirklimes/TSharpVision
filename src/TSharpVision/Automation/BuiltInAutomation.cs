#pragma warning disable TSVAUTO001 // the experimental automation API refers to itself
using System.Globalization;
using TSharpVision.Constants;

namespace TSharpVision.Automation;

/// <summary>
/// Descriptions and actions of the Core controls, read from each control's own model (never from screen cells).
/// A provider registered for one of these types replaces its entry here.
/// </summary>
internal static class BuiltInAutomation
{
    internal static string Plain(string? text) => (text ?? string.Empty).Replace("~", string.Empty);

    // Only labels, buttons, clusters, menus and the status line read ~ as a hotkey marker; static text, titles and list
    // items draw it, so there it is part of the text (a file name such as BACKUP~1.TXT).
    internal static string TextOf(TStaticText text)
    {
        text.GetText(out string value);
        return text is TLabel ? Plain(value) : value ?? string.Empty;
    }

    // ── describe ──────────────────────────────────────────────────────────────

    internal static void Describe(TView view, AutomationNodeBuilder node)
    {
        // A count that is there already comes from a provider that calls this.
        long? before = node.ItemCount;
        int listed = node.Items.Count;
        node.ItemCount = null;
        node.FrameworkDescribes = true;
        try { DescribeView(view, node); }
        finally { node.FrameworkDescribes = false; }
        node.KnownItemCount = node.ItemCount;
        node.FrameworkItems = listed == 0 ? node.Items.Count : -1;
        // Two counts: the provider has items besides those of the control, and may not list all.
        if (before != null && node.ItemCount != null && (before != node.ItemCount || (listed != 0 && before > listed))) node.Omission |= AutomationOmission.Items;
        node.ItemCount ??= before;
    }

    private static void DescribeView(TView view, AutomationNodeBuilder node)
    {
        switch (view)
        {
            case TProgram:
                node.Role = AutomationRole.Application;
                break;
            case TDeskTop:
                node.Role = AutomationRole.Desktop;
                break;
            case TDialog dialog:
                node.Role = AutomationRole.Dialog;
                node.Name = dialog.GetTitle(255) ?? string.Empty;
                break;
            case TComboBoxDropDown popup:
                // The open dropdown of a combo box: a modal popup on the desktop named after its combo box. Its list
                // child is an ordinary ListBox (Select moves the highlight, Invoke commits it); Collapse is Esc.
                node.Role = AutomationRole.Window;
                node.Name = NameOf(popup.Combo);
                node.Actions |= AutomationActions.Collapse;
                break;
            case THistoryWindow { Opener: { } history } popup when string.IsNullOrEmpty(popup.GetTitle(255)):
                // The open list of a history button, named after its input line. Invoke on an entry takes it; Collapse is Esc.
                node.Role = AutomationRole.Window;
                node.Name = NameOf(history.Link);
                node.Actions |= AutomationActions.Collapse;
                break;
            case TWindow window:
                node.Role = AutomationRole.Window;
                if (window is THistoryWindow { Opener: not null }) node.Actions |= AutomationActions.Collapse;
                node.Name = window.GetTitle(255) ?? string.Empty;
                break;
            case TMenuView menu:
                DescribeMenu(menu, node);
                break;
            case TStatusLine status:
                DescribeStatusLine(status, node);
                break;
            case TButton button:
                node.Role = AutomationRole.Button;
                node.Name = Plain(button.Title);
                if (button.AmDefault) node.States |= AutomationStates.Default;
                node.Actions |= AutomationActions.Invoke;
                break;
            case TLabel label:
                node.Role = AutomationRole.Label;
                node.Name = TextOf(label);
                break;
            case TStaticText text:
                node.Role = AutomationRole.Text;
                node.Name = TextOf(text);
                break;
            case TInputLine input:
                node.Role = AutomationRole.InputLine;
                if (input.HoldsSecret) node.States |= AutomationStates.Password;
                else node.Value = input.Data;
                node.Actions |= AutomationActions.SetText;
                break;
            case TCluster cluster:
                DescribeCluster(cluster, node);
                break;
            case TListViewer list:
                DescribeList(list, node);
                break;
            case TScrollBar bar:
                node.Role = AutomationRole.ScrollBar;
                node.Value = bar.value.ToString(CultureInfo.InvariantCulture);
                break;
            case TProgressBar progress:
                node.Role = AutomationRole.ProgressBar;
                if (progress.IsIndeterminate) node.States |= AutomationStates.Indeterminate;
                else node.Value = progress.Percent.ToString(CultureInfo.InvariantCulture) + "%";
                break;
            case TEditor:
                node.Role = AutomationRole.Editor;   // its text is document content: not exposed
                break;
            case TComboBox combo:
                DescribeComboBox(combo, node);
                break;
            case TOutlineViewer outline:
                DescribeOutline(outline, node);
                break;
            case THistory history:
                DescribeHistory(history, node);
                break;
            case THelpViewer help:
                DescribeHelp(help, node);
                break;
            case TFileInfoPane pane:
                // The file name and the line below it. The path above them is not told.
                node.Role = AutomationRole.Text;
                (node.Name, node.Value) = pane.ShownFile;
                break;
            case TIndicator indicator:
                node.Role = AutomationRole.Text;
                node.Value = indicator.ShownState;
                break;
            case TGroupBox { Title.Length: > 0 } box:
                node.Role = AutomationRole.Group;
                node.Name = box.Title;   // drawn as it is: a ~ is part of it
                break;
            case TGroup:
                node.Role = AutomationRole.Group;
                break;
            default:
                node.Role = AutomationRole.Unknown;
                break;
        }
    }

    // ── identity ──────────────────────────────────────────────────────────────

    /// <summary>What must still be true of a view beside its number: a button or a history may have been given another meaning.</summary>
    internal static AutomationEvidence? EvidenceOf(TView view, TAutomation automation) => view switch
    {
        TButton button => new(AutomationItemIdentity.None) { Command = button.Command, Text = button.Title },
        THistory history => new(AutomationItemIdentity.None) { Command = history.HistoryId, Object = history.Link is { } input ? automation.NumberOf(input) : 0 },
        _ => null,
    };

    /// <summary>What tells the item from others now, or null when there is no such item.</summary>
    internal static AutomationEvidence? EvidenceOf(TView view, string item, TAutomation automation)
    {
        switch (view)
        {
            case TComboBox combo:
                return TryIndex(item, combo.Items.Count, out _) ? EvidenceOf(combo) : null;
            case TOutlineViewer outline:
                if (!FindOutlineNode(outline, item, out TNode? node, out _).Succeeded) return null;
                // GetText is application code, so the data is looked at after it, last of all.
                AutomationEvidence evidence = EvidenceOf(outline, node!, automation);
                return StandsForOneRow(outline, node!) && IsDataOf(outline, item, node!) ? evidence : TextOnly;
            case TCluster cluster:
                return TryIndex(item, cluster.Strings.Count, out _) ? TextOnly : null;
            case TListViewer list:
                return TryIndex(item, list.range, out _) ? EvidenceOf(list) : null;
            case TMenuView menu:
                return FindMenuItem(menu.Menu, item) is { } entry ? EvidenceOf(entry, automation) : null;
            case TStatusLine status:
                return FindStatusItem(status, item) is { } shortcut ? EvidenceOf(shortcut, automation) : null;
            case THelpViewer help:
                return TryIndex(item, help.topic.GetNumCrossRefs(), out int link) ? EvidenceOf(help, link, automation) : null;
            default:
                return null;
        }
    }

    // Lists and clusters read their texts from collections the application may change at any time without a trace.
    private static AutomationEvidence TextOnly { get; } = new(AutomationItemIdentity.Checked);

    // The items of a combo box are its own copy, replaced as a whole.
    private static AutomationEvidence EvidenceOf(TComboBox combo) => new(AutomationItemIdentity.Exact) { Revision = combo.ItemsVersion };

    // The list of an open dropdown shows the items of its combo box.
    private static AutomationEvidence EvidenceOf(TListViewer list) =>
        list is TComboBoxList { owner: TComboBoxDropDown popup } ? EvidenceOf(popup.Combo) : TextOnly;

    // For a node that is an object of the data and displayed once.
    private static AutomationEvidence EvidenceOf(TOutlineViewer outline, TNode node, TAutomation automation) =>
        new(AutomationItemIdentity.Exact) { Object = automation.NumberOf(node), Text = outline.GetText(node) };

    // The linked nodes of a TOutline are its data. Another viewer, or a subclass that answers GetRoot or GetChild itself,
    // may make up its nodes as it is asked, or use one object for several items.
    private static bool IsDataOf(TOutlineViewer outline, string path, TNode node)
    {
        TNode? data = (outline as TOutline)?.root;
        foreach (string part in path.Split('/').Skip(1))
        {
            data = data?.childList;
            for (int i = int.Parse(part, NumberStyles.None, CultureInfo.InvariantCulture); i > 0 && data != null; i--) data = data.next;
        }
        return ReferenceEquals(data, node);
    }

    // Parents may share their children.
    private static bool StandsForOneRow(TOutlineViewer outline, TNode node)
    {
        int rows = 0;
        outline.FirstReadOnly((_, n, _, _, _, _) => ReferenceEquals(n, node) && ++rows > 1);
        return rows == 1;
    }

    // The link object of the shown topic. A topic that is shown again is read again, so its links are other ones then.
    private static AutomationEvidence EvidenceOf(THelpViewer help, int i, TAutomation automation) => help.LinkAt(i) is { } link
        ? new(AutomationItemIdentity.Exact) { Object = automation.NumberOf(link), Revision = automation.NumberOf(help.topic), Command = link.@ref, Text = help.LinkText(i) }
        : new(AutomationItemIdentity.Positional);

    private static AutomationEvidence EvidenceOf(TMenuItem entry, TAutomation automation) =>
        new(AutomationItemIdentity.Exact) { Object = automation.NumberOf(entry), Command = entry.Command, Text = entry.Name };

    private static AutomationEvidence EvidenceOf(TStatusItem entry, TAutomation automation) =>
        new(AutomationItemIdentity.Exact) { Object = automation.NumberOf(entry), Command = entry.Command, Text = entry.Text };

    // TMonoSelector derives from TCluster directly but holds one attribute: pressing an option chooses it and unmarks the
    // others, and none is marked while the attribute is not one of its four.
    private static bool IsSingleChoice(TCluster cluster) => cluster is TRadioButtons or TMonoSelector;

    private static void DescribeCluster(TCluster cluster, AutomationNodeBuilder node)
    {
        bool radio = IsSingleChoice(cluster);
        node.Role = radio ? AutomationRole.RadioGroup : AutomationRole.CheckBoxGroup;
        node.ItemCount = cluster.Strings.Count;
        bool focused = (cluster.state & Views.sfFocused) != 0;
        List<long> shown = Window(0, cluster.Strings.Count, cluster.sel, cluster.Strings.Count, node.RoomForItems, out bool cut);
        if (cut) node.MarkItemsTruncated(radio ? AutomationOmission.RadioButtons : AutomationOmission.CheckBoxes);
        foreach (int i in shown)
        {
            AutomationNodeBuilder? item = node.AddItem(i.ToString(CultureInfo.InvariantCulture),
                radio ? AutomationRole.RadioButton : AutomationRole.CheckBox, Plain(cluster.GetItemText(i)));
            if (item == null) break;
            item.Evidence = TextOnly;
            item.States = AutomationStates.Visible;
            if (cluster.ButtonState(i)) item.States |= AutomationStates.Enabled;
            if (cluster.MultiMark(i) != 0) item.States |= AutomationStates.Checked;
            if (i == cluster.sel) item.States |= AutomationStates.Current | (focused ? AutomationStates.Focused : 0);
            if (cluster is TMultiCheckBoxes) item.Value = cluster.MultiMark(i).ToString(CultureInfo.InvariantCulture);
            item.Actions = radio ? AutomationActions.Select : AutomationActions.Toggle;
        }
    }

    private static void DescribeList(TListViewer list, AutomationNodeBuilder node)
    {
        node.Role = AutomationRole.ListBox;
        node.ItemCount = list.range;
        if (list.range <= 0) return;
        if (list.focused >= 0 && list.focused < list.range) node.Value = ListText(list, list.focused);

        // The visible window and the focused item; never the whole data set.
        int visible = Math.Max(1, list.size.y) * Math.Max(1, list.numCols);
        int from = Math.Clamp(list.topItem, 0, list.range - 1);
        int to = (int)Math.Min(list.range, (long)from + visible);
        List<long> indices = Window(from, to, list.focused, list.range, node.RoomForItems, out bool cut);
        if (cut) node.MarkItemsTruncated(AutomationOmission.ListItems);
        else if (indices.Count < list.range) node.Omission |= AutomationOmission.ListItems;

        bool focused = (list.state & Views.sfFocused) != 0;
        foreach (int i in indices)
        {
            string text = ListText(list, i);
            AutomationNodeBuilder? item = node.AddItem(i.ToString(CultureInfo.InvariantCulture), AutomationRole.ListItem, text);
            if (item == null) break;
            if (list is not TComboBoxList && MayBeCut(text)) item.Omission |= AutomationOmission.NameEnd;
            item.States = AutomationStates.Visible | AutomationStates.Enabled;
            item.Evidence = EvidenceOf(list);
            if (list.IsSelected(i)) item.States |= AutomationStates.Selected;
            if (i == list.focused) item.States |= AutomationStates.Current | (focused ? AutomationStates.Focused : 0);
            item.Actions = AutomationActions.Select | AutomationActions.Invoke;
        }
    }

    /// <summary>
    /// The positions to list, ascending: the window [<paramref name="from"/>, <paramref name="to"/>) and the current item wherever it is.
    /// When <paramref name="room"/> is too small for all, the first ones and always the current one.
    /// </summary>
    internal static List<long> Window(long from, long to, long current, long count, int room, out bool cut)
    {
        var positions = new List<long>();
        bool hasCurrent = current >= 0 && current < count, outside = hasCurrent && (current < from || current >= to);
        long wanted = Math.Max(0, to - from) + (outside ? 1 : 0);
        cut = wanted > room;
        if (room <= 0) return positions;
        if (outside && current < from) positions.Add(current);
        for (long i = from; i < to && positions.Count < room; i++) positions.Add(i);
        if (outside && current >= to && positions.Count < room) positions.Add(current);
        else if (hasCurrent && positions[^1] < current) positions[^1] = current;
        return positions;
    }

    private const int MaxListText = 255;

    // An open dropdown draws its items cut to its width; the combo box has them whole.
    private static string ListText(TListViewer list, int i) =>
        list is TComboBoxList dropdown ? dropdown.FullText(i) : list.GetText(i, MaxListText);

    // The limit is one of characters or of cells, as the list understands it. The first character left out may be a tab of up to 8 cells.
    private static bool MayBeCut(string text) => text.Length >= MaxListText || CellText.Measure(text) >= MaxListText - 8;

    // The accessible name of a control: the text of a label linked to it in its owner, else null.
    private static string? NameOf(TView? view)
    {
        if (view?.owner is not TGroup group) return null;
        TView? first = group.First();
        TView? p = first;
        while (p != null)
        {
            if (p is TLabel label && ReferenceEquals(label.Link, view)) return TextOf(label);
            p = p.Next;
            if (ReferenceEquals(p, first)) break;
        }
        return null;
    }

    private static void DescribeComboBox(TComboBox combo, AutomationNodeBuilder node)
    {
        node.Role = AutomationRole.ComboBox;
        // Logical items only: the field, the inner input line and the arrow are parts of this one control, not
        // controls of their own, so they are not captured (no second input line, no unnamed arrow).
        node.IncludeSubviews = false;
        node.Value = combo.Text;
        bool open = combo.IsDropDownOpen;
        node.States |= open ? AutomationStates.Expanded : AutomationStates.Collapsed;
        if (!open) node.Actions |= AutomationActions.Expand;
        if (combo.IsEditable) node.Actions |= AutomationActions.SetText;

        // The items are in memory and a closed combo box has no viewport: the first ones up to the collection limit,
        // and the selected one when it lies beyond.
        IReadOnlyList<string> items = combo.Items;
        node.ItemCount = items.Count;
        int selected = combo.SelectedIndex;
        List<long> indices = Window(0, items.Count, selected, items.Count, node.RoomForItems, out bool cut);
        foreach (int i in indices)
            if (!AddComboItem(combo, node, items, i, selected)) return;
        if (cut) node.MarkItemsTruncated(AutomationOmission.ListItems);
    }

    private static bool AddComboItem(TComboBox combo, AutomationNodeBuilder node, IReadOnlyList<string> items, int index, int selected)
    {
        AutomationNodeBuilder? item = node.AddItem(index.ToString(CultureInfo.InvariantCulture), AutomationRole.ListItem, items[index]);
        if (item == null) return false;
        item.States = AutomationStates.Visible | AutomationStates.Enabled;
        item.Evidence = EvidenceOf(combo);
        if (index == selected) item.States |= AutomationStates.Selected;
        item.Actions = AutomationActions.Select;
        return true;
    }

    // The button beside an input line that opens the list of its earlier texts. The texts are told only while the list is open.
    private static void DescribeHistory(THistory history, AutomationNodeBuilder node)
    {
        node.Role = AutomationRole.Custom;
        node.Name ??= NameOf(history.Link);
        if (!history.LinkAllowsHistory) node.States &= ~AutomationStates.Enabled;
        node.States |= history.IsOpen ? AutomationStates.Expanded : AutomationStates.Collapsed;
        // The line takes the focus first, so it must be able to.
        if (history.CanOpen && (history.Link!.state & Views.sfVisible) != 0 && (history.Link.options & Views.ofSelectable) != 0)
            node.Actions |= AutomationActions.Expand;
    }

    // The heading of the topic that is shown and its links, which the keyboard reaches wherever the page is scrolled.
    private static void DescribeHelp(THelpViewer help, AutomationNodeBuilder node)
    {
        node.Role = AutomationRole.Custom;
        node.Value = help.TopicHeading;
        int links = help.topic.GetNumCrossRefs(), current = help.selected - 1;
        node.ItemCount = links;
        bool focused = (help.state & Views.sfFocused) != 0;
        List<long> shown = Window(0, links, current, links, node.RoomForItems, out bool cut);
        foreach (int i in shown)
        {
            AutomationNodeBuilder? item = node.AddItem(i.ToString(CultureInfo.InvariantCulture), AutomationRole.ListItem, help.LinkText(i));
            if (item == null) break;
            item.Evidence = EvidenceOf(help, i, item.Automation);
            item.States = AutomationStates.Visible;
            if (i == current) item.States |= AutomationStates.Current | (focused ? AutomationStates.Focused : 0);
            if (help.LinkAt(i) == null) continue;
            item.States |= AutomationStates.Enabled;
            item.Actions = AutomationActions.Select | AutomationActions.Invoke;
        }
        if (cut) node.MarkItemsTruncated(AutomationOmission.ListItems);
    }

    // A preorder prefix of the displayed tree (nodes reachable through expanded ancestors), nested as the tree is.
    // Collapsed subtrees are never entered, so a lazy viewer is not asked for children only to be inspected. The walk
    // stops at the first limit (items per tree, capture node budget, nesting depth), which keeps positions exact.
    private sealed class OutlineWalk(TOutlineViewer outline, int maxItems, int maxDepth, bool focused)
    {
        private readonly Dictionary<TNode, AutomationNodeBuilder> _listed = new(ReferenceEqualityComparer.Instance);
        private int _position = -1;
        private int _added;

        public bool Stopped { get; private set; }

        public string? FocusedText { get; private set; }

        public void Visit(TNode node, TNode? data, string path, AutomationNodeBuilder parent, int level)
        {
            if (Stopped) return;
            if (_added >= maxItems || level >= maxDepth) { Stopped = true; return; }
            AutomationNodeBuilder? item = parent.AddItem(path, AutomationRole.TreeItem, outline.GetText(node));
            if (item == null) { Stopped = true; return; }
            _added++;
            int position = ++_position;
            if (_listed.TryAdd(node, item)) item.Evidence = ReferenceEquals(node, data) ? EvidenceOf(outline, node, item.Automation) : TextOnly;
            else item.Evidence = _listed[node].Evidence = TextOnly;

            item.States = AutomationStates.Visible | AutomationStates.Enabled;
            item.Actions = AutomationActions.Select | AutomationActions.Invoke;
            if (outline.IsSelected(position)) item.States |= AutomationStates.Selected;
            if (position == outline.foc)
            {
                FocusedText = outline.GetText(node);
                item.States |= AutomationStates.Current | (focused ? AutomationStates.Focused : 0);
            }
            if (!outline.HasChildren(node)) return;
            if (!outline.IsExpanded(node))
            {
                item.States |= AutomationStates.Collapsed;
                item.Actions |= AutomationActions.Expand;
                item.Omission |= AutomationOmission.TreeItems;
                return;
            }
            item.States |= AutomationStates.Expanded;
            item.Actions |= AutomationActions.Collapse;
            int count = outline.GetNumChildren(node);
            item.ItemCount = item.KnownItemCount = count;
            TNode? childData = data?.childList;
            TNode? child = null;
            for (int i = 0; i < count && !Stopped; i++, childData = childData?.next)
            {
                child = outline.NextChild(node, i, child);
                if (child != null) Visit(child, childData, path + "/" + i.ToString(CultureInfo.InvariantCulture), item, level + 1);
            }
            if (item.Items.Count < count) item.Omission |= AutomationOmission.TreeItems;
        }
    }

    private static void DescribeOutline(TOutlineViewer outline, AutomationNodeBuilder node)
    {
        node.Role = AutomationRole.Tree;
        node.ItemCount = outline.limit.y;   // displayed rows as of the control's last Update(); nothing is scanned
        TNode? root = outline.GetRoot();
        if (root == null) return;
        var walk = new OutlineWalk(outline, node.MaxItems, node.MaxItemDepth, (outline.state & Views.sfFocused) != 0);
        walk.Visit(root, (outline as TOutline)?.root, "0", node, 0);
        if (walk.Stopped) node.MarkItemsTruncated(AutomationOmission.TreeItems);
        string? focusedText = walk.FocusedText;
        if (focusedText == null && walk.Stopped && outline.foc >= 0 && outline.foc < outline.limit.y
            && outline.GetNode(outline.foc) is TNode focusedNode)
            focusedText = outline.GetText(focusedNode);
        node.Value = focusedText;
    }

    private static void DescribeMenu(TMenuView menu, AutomationNodeBuilder node)
    {
        node.Role = menu is TMenuBar ? AutomationRole.MenuBar : AutomationRole.Menu;
        AddMenuItems(menu.Menu, menu.Current, node, prefix: null, new List<TMenu>());
    }

    // above: the menus on the way to this one. A menu that leads to itself is described once on each way.
    private static void AddMenuItems(TMenu? menu, TMenuItem? current, AutomationNodeBuilder parent, string? prefix, List<TMenu> above)
    {
        if (menu == null) return;
        above.Add(menu);
        AddEntries(menu, current, parent, prefix, above);
        above.RemoveAt(above.Count - 1);
    }

    private static void AddEntries(TMenu menu, TMenuItem? current, AutomationNodeBuilder parent, string? prefix, List<TMenu> above)
    {
        int index = 0;
        for (TMenuItem? entry = menu.Items; entry != null; entry = entry.Next, index++)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue;   // separator
            string key = prefix == null ? index.ToString(CultureInfo.InvariantCulture) : prefix + "/" + index.ToString(CultureInfo.InvariantCulture);
            AutomationNodeBuilder? item = parent.AddItem(key, AutomationRole.MenuItem, Plain(entry.Name));
            if (item == null) return;
            item.HelpContext = entry.HelpCtx;
            item.Evidence = EvidenceOf(entry, item.Automation);
            item.States = AutomationStates.Visible;
            if (IsAvailable(entry)) item.States |= AutomationStates.Enabled;
            if (ReferenceEquals(entry, current)) item.States |= AutomationStates.Current | (parent.States & AutomationStates.Focused);
            if (entry.IsSubMenu)
            {
                item.States |= AutomationStates.HasSubmenu;
                if (above.Count < parent.MaxItemDepth && !above.Contains(entry.SubMenu!)) AddMenuItems(entry.SubMenu, null, item, key, above);
                else if (HasNamedItem(entry.SubMenu!)) item.MarkItemsTruncated(AutomationOmission.MenuItems);
            }
            else
            {
                item.Actions = AutomationActions.Invoke;
            }
        }
    }

    private static bool HasNamedItem(TMenu menu)
    {
        for (TMenuItem? entry = menu.Items; entry != null; entry = entry.Next)
            if (!string.IsNullOrEmpty(entry.Name)) return true;
        return false;
    }

    private static bool IsAvailable(TMenuItem entry) =>
        !entry.Disabled && (entry.Command == 0 || TView.CommandEnabled(entry.Command));

    private static void DescribeStatusLine(TStatusLine status, AutomationNodeBuilder node)
    {
        node.Role = AutomationRole.StatusLine;
        int index = 0;
        for (TStatusItem? entry = status.Items; entry != null; entry = entry.Next, index++)
        {
            if (string.IsNullOrEmpty(entry.Text)) continue;   // a key binding without text is not shown
            AutomationNodeBuilder? item = node.AddItem(index.ToString(CultureInfo.InvariantCulture), AutomationRole.StatusItem, Plain(entry.Text));
            if (item == null) return;
            item.Evidence = EvidenceOf(entry, item.Automation);
            item.States = AutomationStates.Visible;
            if (TView.CommandEnabled(entry.Command)) item.States |= AutomationStates.Enabled;
            item.Actions = AutomationActions.Invoke;
        }
    }

    // ── perform ───────────────────────────────────────────────────────────────

    internal static AutomationResult Perform(TView view, string? item, AutomationActions action, string? text)
    {
        if (IsClosing(view)) return Closing;
        if (item == null)
        {
            switch (action)
            {
                case AutomationActions.Focus:
                    return FocusView(view);
                case AutomationActions.Invoke when view is TButton button:
                    return PressButton(button);
                case AutomationActions.SetText when view is TInputLine input:
                    return SetText(input, text);
                case AutomationActions.SetText when view is TComboBox combo:
                    return SetComboText(combo, text);
                case AutomationActions.Expand when view is TComboBox combo:
                    return ExpandComboBox(combo);
                case AutomationActions.Collapse when view is TComboBoxDropDown popup:
                    popup.Combo.CloseDropDown();   // as Esc: closes before the next event, nothing is committed
                    return AutomationResult.Success;
                case AutomationActions.Expand when view is THistory history:
                    return ExpandHistory(history);
                case AutomationActions.Collapse when view is THistoryWindow { Opener: not null } popup:
                    if (!ReferenceEquals(TView.ModalTopView, popup)) return new(AutomationStatus.Refused, "The history list is not open.");
                    popup.EndModal(Views.cmCancel);
                    return AutomationResult.Success;
                default:
                    return AutomationResult.Unsupported();
            }
        }

        return view switch
        {
            TComboBox combo => PerformComboItem(combo, item, action),
            TOutlineViewer outline => PerformOutline(outline, item, action),
            TCluster cluster => PerformCluster(cluster, item, action),
            TListViewer list => PerformList(list, item, action),
            TMenuView menu => PerformMenu(menu, item, action),
            TStatusLine status => PerformStatus(status, item, action),
            THelpViewer help => PerformHelpLink(help, item, action),
            _ => new(AutomationStatus.NotFound, $"{view.GetType().Name} has no item {item}."),
        };
    }

    // A dropdown or history list whose choice was made, or that was canceled, closes when the loop runs next.
    private static bool IsClosing(TView view)
    {
        for (TView? v = view; v != null; v = v.owner)
            if (v is TComboBoxDropDown { endState: not 0 } or THistoryWindow { endState: not 0 }) return true;
        return false;
    }

    private static AutomationResult Closing => new(AutomationStatus.Refused, "The list is closing: it was committed or canceled already.");

    internal static AutomationResult FocusView(TView view, bool forAnotherAction = false)
    {
        if ((view.options & Views.ofSelectable) == 0) return AutomationResult.Unsupported($"{view.GetType().Name} cannot take the focus.");
        if (!view.Focus()) return new(AutomationStatus.Refused, "The focus could not move: the current control refused to release it.");
        if (TAutomation.IsVerifying)
        {
            AutomationResult still = TAutomation.CheckTarget(view, view.FindProgram());
            return still.Succeeded && !forAnotherAction && !IsCurrent(view)
                ? new(AutomationStatus.Refused, "The focus moved on to another control.")
                : still;
        }
        return view.FindProgram() != null
            ? AutomationResult.Success
            : new(AutomationStatus.Stale, $"The {view.GetType().Name} was closed while the focus moved to it.");
    }

    // Whether keys and commands go to the view: it is the current one of its owner, and so on up to the modal view or the program.
    private static bool IsCurrent(TView view)
    {
        for (TView v = view; v.owner != null && !ReferenceEquals(v, TView.ModalTopView); v = v.owner)
            if (!ReferenceEquals(v.owner.current, v)) return false;
        return true;
    }

    private static AutomationResult PressButton(TButton button)
    {
        // The command goes to the active window, so the button's own window has to be it, as after a click.
        TView? window = button.owner;
        while (window is not (null or TWindow)) window = window.owner;
        TProgram program = button.FindProgram()!;
        if (program.HasWaitingOrHeldEvent) return TAutomation.EventWaits;
        if (window != null)
        {
            if (!window.Focus()) return new(AutomationStatus.Refused, "The button's window could not become active: the current control refused to release the focus.");
        }
        AutomationResult ready = IsReady();
        if (!ready.Succeeded) return ready;
        button.Press(() => (ready = IsReady()).Succeeded);
        return ready;

        // Asked after each step that ran application code: the focus change and the recording of the history.
        AutomationResult IsReady()
        {
            AutomationResult still = TAutomation.CheckTarget(button, program);
            if (!still.Succeeded) return still;
            // The button itself follows its command only when the loop is idle.
            if (!TView.CommandEnabled(button.Command)) return new(AutomationStatus.Disabled, $"The command of button \"{Plain(button.Title)}\" is disabled.");
            // A tool window that cannot be selected sends its commands to the active one on purpose.
            if (TAutomation.IsVerifying && window != null && (window.options & Views.ofSelectable) != 0 && (button.Flags & ButtonConstants.bfBroadcast) == 0 && !IsCurrent(window))
                return new(AutomationStatus.Refused, "Another window became active and would get the command.");
            return program.HasWaitingOrHeldEvent ? TAutomation.EventWaits : AutomationResult.Success;
        }
    }

    // What the keyboard and the clipboard cannot enter into a single-line field: control characters, line and paragraph
    // separators, halves of surrogate pairs.
    private static bool IsSingleLineText(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsControl(c) || c is '\u2028' or '\u2029') return false;
            if (!char.IsSurrogate(c)) continue;
            if (!char.IsHighSurrogate(c) || i + 1 == text.Length || !char.IsLowSurrogate(text[i + 1])) return false;
            i++;
        }
        return true;
    }

    private static AutomationResult NotSingleLine =>
        new(AutomationStatus.InvalidArgument, "The text has a control character, a line break or half of a surrogate pair, which cannot be typed into the field.");

    /// <summary>
    /// Moves the focus to <paramref name="view"/> for an action on it, then checks again what the application code that ran
    /// meanwhile may have changed: the view must still be reachable, and <paramref name="same"/> must still find the item the
    /// action was asked for. An action never falls through to another item.
    /// </summary>
    internal static AutomationResult FocusForAction(TView view, Func<bool>? same = null)
    {
        TProgram? program = view.FindProgram();
        AutomationResult focus = FocusView(view, forAnotherAction: true);
        return focus.Succeeded && program != null ? CheckStill(view, program, same) : focus;
    }

    private static AutomationResult CheckStill(TView view, TProgram program, Func<bool>? same)
    {
        AutomationResult still = TAutomation.CheckReachable(view, program);
        if (!still.Succeeded) return still;
        if (same != null && !same()) return ChangedMeanwhile;
        if (IsClosing(view)) return Closing;
        return TAutomation.CheckTarget(view, program);   // last: same() calls the control's own code
    }

    // After the control was told to move to the item: a verified action also makes sure that it went there and not elsewhere.
    private static AutomationResult CheckArrived(TView view, TProgram program, Func<bool> same, Func<bool> isThere)
    {
        AutomationResult still = CheckStill(view, program, same);
        return still.Succeeded && TAutomation.IsVerifying && !isThere()
            ? new(AutomationStatus.Refused, "The control moved to another item than the one asked for.")
            : still;
    }

    private static AutomationResult ChangedMeanwhile =>
        new(TAutomation.IsVerifying ? AutomationStatus.Stale : AutomationStatus.Refused, "The items changed while the control took the focus or moved to the item; capture again.");

    private static AutomationResult SetText(TInputLine input, string? text)
    {
        if (text == null) return new(AutomationStatus.InvalidArgument, "SetText needs a text.");
        AutomationResult accepted = Accepts();
        if (!accepted.Succeeded) return accepted;
        AutomationResult focus = FocusForAction(input);
        if (!focus.Succeeded) return focus;
        accepted = Accepts();   // the focus change may have given the line another limit or validator
        if (!accepted.Succeeded) return accepted;
        input.SetData(text);
        input.DrawView();
        return AutomationResult.Success;

        AutomationResult Accepts()
        {
            if (!IsSingleLineText(text)) return NotSingleLine;
            if (text.Length > input.MaxLen)
                return new(AutomationStatus.InvalidArgument, input.HoldsSecret
                    ? "The text is longer than the input line accepts."   // the capacity of a secret is not told either
                    : $"The text is longer than {input.MaxLen} characters.");
            // What typing would be held to: the validator's input check. The full check still runs when focus leaves.
            return input.Validator == null || input.Validator.IsValidInput(text, true)
                ? AutomationResult.Success
                : new(AutomationStatus.Refused, "The input line's validator rejected the text.");
        }
    }

    private static bool TryIndex(string item, int count, out int index) =>
        int.TryParse(item, NumberStyles.None, CultureInfo.InvariantCulture, out index) && index >= 0 && index < count;

    private static AutomationResult PerformCluster(TCluster cluster, string item, AutomationActions action)
    {
        if (!TryIndex(item, cluster.Strings.Count, out int i)) return new(AutomationStatus.NotFound, $"No option {item}.");
        AutomationActions supported = IsSingleChoice(cluster) ? AutomationActions.Select : AutomationActions.Toggle;
        if (action != supported) return AutomationResult.Unsupported();
        if (!cluster.ButtonState(i)) return new(AutomationStatus.Disabled, $"Option {item} is disabled.");
        // The hotkey path of TCluster: focus (which may be refused), move to the option, press it.
        TProgram program = cluster.FindProgram()!;
        string? option = cluster.Strings[i];
        bool Same() => i < cluster.Strings.Count && cluster.Strings[i] == option;
        AutomationResult still = FocusForAction(cluster, Same);
        if (still.Succeeded && !cluster.ButtonState(i)) still = new(AutomationStatus.Disabled, $"Option {item} is disabled.");
        if (!still.Succeeded) return still;
        cluster.sel = i;
        cluster.MovedTo(i);
        still = CheckStill(cluster, program, Same);
        if (still.Succeeded && !cluster.ButtonState(i)) still = new(AutomationStatus.Disabled, $"Option {item} is disabled.");
        if (!still.Succeeded) return still;
        cluster.Press(i);
        cluster.DrawView();
        return AutomationResult.Success;
    }

    private static AutomationResult PerformList(TListViewer list, string item, AutomationActions action)
    {
        if (!TryIndex(item, list.range, out int i)) return new(AutomationStatus.NotFound, $"No list item {item}.");
        if (action is not (AutomationActions.Select or AutomationActions.Invoke)) return AutomationResult.Unsupported();
        TProgram program = list.FindProgram()!;
        if (action == AutomationActions.Invoke && program.HasWaitingOrHeldEvent) return TAutomation.EventWaits;
        int range = list.range;
        string text = list.GetText(i, 255);
        // A list may load more rows when it gets the focus or its last row does; the item asked for is still there.
        bool Same() => list.range >= range && list.GetText(i, 255) == text;
        AutomationResult still = FocusForAction(list, Same);
        if (!still.Succeeded) return still;
        list.FocusItemNum(i);
        if (action == AutomationActions.Invoke || TAutomation.IsVerifying)
        {
            still = CheckArrived(list, program, Same, () => list.focused == i);
            if (!still.Succeeded) return still;
        }
        if (action == AutomationActions.Invoke)
        {
            if (program.HasWaitingOrHeldEvent) return TAutomation.EventWaits;
            // An open history list takes its entry as Enter does; SelectItem means nothing to it.
            if (list is THistoryViewer && TView.ModalTopView is THistoryWindow popup && TAutomation.IsInside(list, popup)) popup.EndModal(Views.cmOK);
            else list.SelectItem(i);
        }
        return AutomationResult.Success;
    }

    private static AutomationResult SetComboText(TComboBox combo, string? text)
    {
        AutomationResult accepted = Accepts();
        if (!accepted.Succeeded) return accepted;
        AutomationResult focus = FocusForAction(combo);
        if (!focus.Succeeded) return focus;
        accepted = Accepts();
        if (!accepted.Succeeded) return accepted;
        combo.Text = text!;   // the selection follows the text and TextChanged/SelectionChanged are raised, as for typing
        return AutomationResult.Success;

        AutomationResult Accepts()
        {
            if (!combo.IsEditable)
                return AutomationResult.Unsupported("A non-editable combo box shows only its items; use Select on an item.");
            if (text == null) return new(AutomationStatus.InvalidArgument, "SetText needs a text.");
            if (!IsSingleLineText(text)) return NotSingleLine;
            return text.Length <= combo.MaxLength ? AutomationResult.Success
                : new(AutomationStatus.InvalidArgument, combo.HoldsSecret
                    ? "The text is longer than the combo box accepts."
                    : $"The text is longer than {combo.MaxLength} characters.");
        }
    }

    private static AutomationResult ExpandComboBox(TComboBox combo)
    {
        if (combo.IsDropDownOpen) return AutomationResult.Success;
        // As a click: focus first (a veto ends it), then open. The dropdown runs its own modal loop, so it is opened
        // from the event loop on its next pass, never inside this action; OpenDropDown re-checks the control then.
        AutomationResult focus = FocusForAction(combo);
        if (!focus.Succeeded) return focus;
        combo.Post(() => combo.OpenDropDown());
        return AutomationResult.Success;
    }

    private static AutomationResult ExpandHistory(THistory history)
    {
        if (history.IsOpen) return AutomationResult.Success;
        if (!history.CanOpen) return NoHistory;
        // As a click: the input line takes the focus first (a veto ends it), then the list opens. It runs its own modal loop,
        // so the event loop opens it on its next pass, if the button can still be reached then.
        TProgram program = history.FindProgram()!;
        AutomationResult focus = FocusForAction(history.Link!);
        if (focus.Succeeded) focus = TAutomation.CheckTarget(history, program);
        if (!focus.Succeeded) return focus;
        if (!history.CanOpen) return NoHistory;
        bool verifying = TAutomation.IsVerifying;
        (TInputLine? line, ushort id) = (history.Link, history.HistoryId);
        history.Post(() =>
        {
            if (verifying && !(ReferenceEquals(history.Link, line) && history.HistoryId == id)) return;   // it is another history by now
            if (TAutomation.CheckReachable(history, program).Succeeded) history.OpenList();
        });
        return AutomationResult.Success;
    }

    private static AutomationResult NoHistory => new(AutomationStatus.Disabled, "The history list cannot be opened now.");

    private static AutomationResult PerformHelpLink(THelpViewer help, string item, AutomationActions action)
    {
        if (!TryIndex(item, help.topic.GetNumCrossRefs(), out int i)) return new(AutomationStatus.NotFound, $"No help link {item}.");
        if (action is not (AutomationActions.Select or AutomationActions.Invoke)) return AutomationResult.Unsupported();
        if (help.LinkAt(i) is not { } link) return new(AutomationStatus.Disabled, $"Help link {item} leads nowhere.");
        TProgram program = help.FindProgram()!;
        if (action == AutomationActions.Invoke && program.HasWaitingOrHeldEvent) return TAutomation.EventWaits;
        THelpTopic topic = help.topic;
        int target = link.@ref;
        bool Same() => ReferenceEquals(help.topic, topic) && ReferenceEquals(help.LinkAt(i), link) && link.@ref == target;
        AutomationResult still = FocusForAction(help, Same);
        if (!still.Succeeded) return still;
        help.SelectLink(i);   // as Tab; scrolling to it tells the scroll bars
        still = CheckArrived(help, program, Same, () => help.selected == i + 1);
        if (!still.Succeeded || action == AutomationActions.Select) return still;
        if (program.HasWaitingOrHeldEvent) return TAutomation.EventWaits;
        help.NavigateTo(target);   // as Enter
        return AutomationResult.Success;
    }

    private static AutomationResult PerformComboItem(TComboBox combo, string item, AutomationActions action)
    {
        if (!TryIndex(item, combo.Items.Count, out int i)) return new(AutomationStatus.NotFound, $"No combo box item {item}.");
        if (action != AutomationActions.Select) return AutomationResult.Unsupported();
        int count = combo.Items.Count;
        string text = combo.Items[i];
        AutomationResult focus = FocusForAction(combo, () => combo.Items.Count >= count && combo.Items[i] == text);
        if (!focus.Succeeded) return focus;
        // What the selection keys of a closed combo box and a committed dropdown choice do: an immediate selection
        // (an editable combo box takes the item as its text).
        combo.SelectedIndex = i;
        return TAutomation.IsVerifying && combo.SelectedIndex != i
            ? new(AutomationStatus.Refused, "The combo box did not keep the selection.")
            : AutomationResult.Success;
    }

    // Finds the node at a child-index path ("0" = root, "0/2" = its third child, ...) among the displayed nodes.
    private static AutomationResult FindOutlineNode(TOutlineViewer outline, string path, out TNode? node, out int position)
    {
        node = null;
        position = -1;
        string[] parts = path.Split('/');
        foreach (string part in parts)
            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out _))
                return new(AutomationStatus.NotFound, $"No tree node {path}.");
        TNode? current = parts[0] == "0" ? outline.GetRoot() : null;
        if (current == null) return new(AutomationStatus.NotFound, $"No tree node {path}.");
        int row = 0;   // counted along the path, because one node object may stand for several rows
        for (int k = 1; k < parts.Length; k++)
        {
            if (!outline.HasChildren(current)) return new(AutomationStatus.NotFound, $"No tree node {path}.");
            if (!outline.IsExpanded(current))
                return new(AutomationStatus.Hidden, $"Tree node {path} is inside a collapsed node; expand it first.");
            if (!TryIndex(parts[k], outline.GetNumChildren(current), out int index))
                return new(AutomationStatus.NotFound, $"No tree node {path}.");
            row++;
            TNode? child = null;
            for (int i = 0; i < index; i++)
            {
                child = outline.NextChild(current, i, child);
                row += CountRows(outline, child);
            }
            current = outline.NextChild(current, index, child);
            if (current == null) return new(AutomationStatus.NotFound, $"No tree node {path}.");
        }
        node = current;
        position = row;
        return AutomationResult.Success;
    }

    // The displayed rows of a node and of what is below it.
    private static int CountRows(TOutlineViewer outline, TNode? node)
    {
        if (node == null) return 0;
        int rows = 1;
        if (!outline.HasChildren(node) || !outline.IsExpanded(node)) return rows;
        int count = outline.GetNumChildren(node);
        TNode? child = null;
        for (int i = 0; i < count; i++)
        {
            child = outline.NextChild(node, i, child);
            rows += CountRows(outline, child);
        }
        return rows;
    }

    private static AutomationResult PerformOutline(TOutlineViewer outline, string item, AutomationActions action)
    {
        if (action is not (AutomationActions.Select or AutomationActions.Invoke or AutomationActions.Expand or AutomationActions.Collapse))
            return AutomationResult.Unsupported();
        AutomationResult lookup = FindOutlineNode(outline, item, out TNode? node, out int position);
        if (!lookup.Succeeded) return lookup;
        bool expand = action == AutomationActions.Expand;
        if (action is AutomationActions.Expand or AutomationActions.Collapse && !outline.HasChildren(node!))
            return AutomationResult.Unsupported($"Tree node {item} has no children to {(expand ? "expand" : "collapse")}.");

        TProgram program = outline.FindProgram()!;
        if (action == AutomationActions.Invoke && program.HasWaitingOrHeldEvent) return TAutomation.EventWaits;
        // The path must still lead to the same node object; its row is taken anew.
        bool Same() => FindOutlineNode(outline, item, out TNode? now, out position).Succeeded && ReferenceEquals(now, node);
        AutomationResult still = FocusForAction(outline, Same);
        if (!still.Succeeded) return still;
        // The node becomes the focused one, as the arrow keys or a click make it, then the action is the control's own:
        // Enter calls Selected; '+', '-' or a click on the graph call Adjust and Update.
        // Without an Update after the data changed the control does not know the row yet and would take its last one.
        if (position >= outline.limit.y) return ChangedMeanwhile;
        outline.AdjustFocus(position);
        if (action != AutomationActions.Select || TAutomation.IsVerifying)
        {
            still = CheckArrived(outline, program, Same, () => outline.foc == position);
            if (still.Succeeded && action == AutomationActions.Invoke && program.HasWaitingOrHeldEvent) still = TAutomation.EventWaits;
            if (!still.Succeeded) return still;
            if (TAutomation.IsVerifying && !ReferenceEquals(outline.GetNode(position), node)) return ChangedMeanwhile;
        }
        switch (action)
        {
            case AutomationActions.Invoke:
                outline.Selected(position);
                break;
            case AutomationActions.Expand:
            case AutomationActions.Collapse:
                if (outline.IsExpanded(node!) != expand)
                {
                    outline.Adjust(node!, expand);
                    outline.Update();
                    if (TAutomation.IsVerifying && outline.IsExpanded(node!) != expand)
                        return new(AutomationStatus.Refused, $"The tree did not {(expand ? "expand" : "collapse")} the node.");
                }
                break;
        }
        outline.DrawView();
        return AutomationResult.Success;
    }

    private static AutomationResult PerformMenu(TMenuView menu, string item, AutomationActions action)
    {
        TMenuItem? entry = FindMenuItem(menu.Menu, item);
        if (entry == null || string.IsNullOrEmpty(entry.Name)) return new(AutomationStatus.NotFound, $"No menu item {item}.");
        if (action != AutomationActions.Invoke || entry.IsSubMenu) return AutomationResult.Unsupported();
        if (!IsAvailable(entry)) return new(AutomationStatus.Disabled, $"Menu item \"{Plain(entry.Name)}\" is disabled.");
        // An accelerator key reaches the item there, so a positional action does too; the menu itself cannot be opened.
        if (TAutomation.IsVerifying)
            for (int end = item.LastIndexOf('/'); end > 0; end = item.LastIndexOf('/', end - 1))
                if (FindMenuItem(menu.Menu, item[..end]) is { Disabled: true })
                    return new(AutomationStatus.Disabled, $"Menu item \"{Plain(entry.Name)}\" is in a disabled submenu.");
        return PutCommand(menu, entry.Command);
    }

    private static TMenuItem? FindMenuItem(TMenu? menu, string path)
    {
        TMenuItem? found = null;
        foreach (string part in path.Split('/'))
        {
            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int index)) return null;
            found = menu?.Items;
            for (int i = 0; i < index && found != null; i++) found = found.Next;
            if (found == null) return null;
            menu = found.SubMenu;
        }
        return found;
    }

    private static TStatusItem? FindStatusItem(TStatusLine status, string item)
    {
        if (!int.TryParse(item, NumberStyles.None, CultureInfo.InvariantCulture, out int index)) return null;
        TStatusItem? entry = status.Items;
        for (int i = 0; i < index && entry != null; i++) entry = entry.Next;
        return entry;
    }

    private static AutomationResult PerformStatus(TStatusLine status, string item, AutomationActions action)
    {
        TStatusItem? entry = FindStatusItem(status, item);
        if (entry == null || string.IsNullOrEmpty(entry.Text)) return new(AutomationStatus.NotFound, $"No status item {item}.");
        if (action != AutomationActions.Invoke) return AutomationResult.Unsupported();
        if (!TView.CommandEnabled(entry.Command)) return new(AutomationStatus.Disabled, $"Status item \"{Plain(entry.Text)}\" is disabled.");
        return PutCommand(status, entry.Command);
    }

    // As a click on the item does: the command is queued for the program's loop, not handled inline.
    private static AutomationResult PutCommand(TView source, ushort command)
    {
        if (source.FindProgram() is { HasWaitingOrHeldEvent: true }) return TAutomation.EventWaits;
        TEvent ev = default;
        ev.What = Events.evCommand;
        ev.message.command = command;
        source.PutEvent(ref ev);
        return AutomationResult.Success;
    }
}
