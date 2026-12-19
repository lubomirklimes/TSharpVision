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
    private const int MaxMenuDepth = 4;

    internal static string Plain(string? text) => (text ?? string.Empty).Replace("~", string.Empty);

    internal static string TextOf(TStaticText text)
    {
        text.GetText(out string value);
        return Plain(value);
    }

    // ── describe ──────────────────────────────────────────────────────────────

    internal static void Describe(TView view, AutomationNodeBuilder node)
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
                node.Name = Plain(dialog.GetTitle(255));
                break;
            case TComboBoxDropDown popup:
                // The open dropdown of a combo box: a modal popup on the desktop named after its combo box. Its list
                // child is an ordinary ListBox (Select moves the highlight, Invoke commits it); Collapse is Esc.
                node.Role = AutomationRole.Window;
                node.Name = NameOf(popup.Combo);
                node.Actions |= AutomationActions.Collapse;
                break;
            case TWindow window:
                node.Role = AutomationRole.Window;
                node.Name = Plain(window.GetTitle(255));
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
                if (input.PasswordChar != null) node.States |= AutomationStates.Password;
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
            case TGroup:
                node.Role = AutomationRole.Group;
                break;
            default:
                node.Role = AutomationRole.Unknown;
                break;
        }
    }

    private static void DescribeCluster(TCluster cluster, AutomationNodeBuilder node)
    {
        bool radio = cluster is TRadioButtons;
        node.Role = radio ? AutomationRole.RadioGroup : AutomationRole.CheckBoxGroup;
        node.ItemCount = cluster.Strings.Count;
        bool focused = (cluster.state & Views.sfFocused) != 0;
        for (int i = 0; i < cluster.Strings.Count; i++)
        {
            AutomationNodeBuilder? item = node.AddItem(i.ToString(CultureInfo.InvariantCulture),
                radio ? AutomationRole.RadioButton : AutomationRole.CheckBox, Plain(cluster.GetItemText(i)));
            if (item == null) break;
            item.States = AutomationStates.Visible;
            if (cluster.ButtonState(i)) item.States |= AutomationStates.Enabled;
            if (cluster.MultiMark(i) != 0) item.States |= AutomationStates.Checked;
            if (i == cluster.sel) item.States |= AutomationStates.Selected | (focused ? AutomationStates.Focused : 0);
            if (cluster is TMultiCheckBoxes) item.Value = cluster.MultiMark(i).ToString(CultureInfo.InvariantCulture);
            item.Actions = radio ? AutomationActions.Select : AutomationActions.Toggle;
        }
    }

    private static void DescribeList(TListViewer list, AutomationNodeBuilder node)
    {
        node.Role = AutomationRole.ListBox;
        node.ItemCount = list.range;
        if (list.range <= 0) return;
        if (list.focused >= 0 && list.focused < list.range) node.Value = Plain(list.GetText(list.focused, 255));

        // The visible window and the focused item; never the whole data set.
        int visible = Math.Max(1, list.size.y) * Math.Max(1, list.numCols);
        int from = Math.Clamp(list.topItem, 0, list.range - 1);
        int to = Math.Min(list.range, from + visible);
        var indices = new List<int>();
        if (list.focused >= 0 && list.focused < list.range && (list.focused < from || list.focused >= to))
            indices.Add(list.focused);
        for (int i = from; i < to; i++) indices.Add(i);
        indices.Sort();

        bool focused = (list.state & Views.sfFocused) != 0;
        foreach (int i in indices)
        {
            AutomationNodeBuilder? item = node.AddItem(i.ToString(CultureInfo.InvariantCulture), AutomationRole.ListItem,
                Plain(list.GetText(i, 255)));
            if (item == null) break;
            item.States = AutomationStates.Visible | AutomationStates.Enabled;
            if (list.IsSelected(i)) item.States |= AutomationStates.Selected;
            if (i == list.focused && focused) item.States |= AutomationStates.Focused;
            item.Actions = AutomationActions.Select | AutomationActions.Invoke;
        }
    }

    // The accessible name of a control: the text of a label linked to it in its owner, else null.
    private static string? NameOf(TView view)
    {
        if (view.owner is not TGroup group) return null;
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
        int limit = node.MaxItems;
        bool selectedBeyond = selected >= limit;
        int head = Math.Min(items.Count, selectedBeyond ? limit - 1 : limit);
        for (int i = 0; i < head; i++)
            if (!AddComboItem(node, items, i, selected)) return;
        if (selectedBeyond && !AddComboItem(node, items, selected, selected)) return;
        if (head + (selectedBeyond ? 1 : 0) < items.Count) node.MarkItemsTruncated();
    }

    private static bool AddComboItem(AutomationNodeBuilder node, IReadOnlyList<string> items, int index, int selected)
    {
        AutomationNodeBuilder? item = node.AddItem(index.ToString(CultureInfo.InvariantCulture), AutomationRole.ListItem, items[index]);
        if (item == null) return false;
        item.States = AutomationStates.Visible | AutomationStates.Enabled;
        if (index == selected) item.States |= AutomationStates.Selected;
        item.Actions = AutomationActions.Select;
        return true;
    }

    // A preorder prefix of the displayed tree (nodes reachable through expanded ancestors), nested as the tree is.
    // Collapsed subtrees are never entered, so a lazy viewer is not asked for children only to be inspected. The walk
    // stops at the first limit (items per tree, capture node budget, nesting depth), which keeps positions exact.
    private sealed class OutlineWalk(TOutlineViewer outline, int maxItems, int maxDepth, bool focused)
    {
        private int _position = -1;
        private int _added;

        public bool Stopped { get; private set; }

        public string? FocusedText { get; private set; }

        public void Visit(TNode node, string path, AutomationNodeBuilder parent, int level)
        {
            if (Stopped) return;
            if (_added >= maxItems || level >= maxDepth) { Stopped = true; return; }
            AutomationNodeBuilder? item = parent.AddItem(path, AutomationRole.TreeItem, outline.GetText(node));
            if (item == null) { Stopped = true; return; }
            _added++;
            int position = ++_position;

            item.States = AutomationStates.Visible | AutomationStates.Enabled;
            item.Actions = AutomationActions.Select | AutomationActions.Invoke;
            if (outline.IsSelected(position)) item.States |= AutomationStates.Selected;
            if (position == outline.foc)
            {
                FocusedText = outline.GetText(node);
                if (focused) item.States |= AutomationStates.Focused;
            }
            if (!outline.HasChildren(node)) return;
            if (!outline.IsExpanded(node))
            {
                item.States |= AutomationStates.Collapsed;
                item.Actions |= AutomationActions.Expand;
                return;
            }
            item.States |= AutomationStates.Expanded;
            item.Actions |= AutomationActions.Collapse;
            int count = outline.GetNumChildren(node);
            item.ItemCount = count;
            for (int i = 0; i < count && !Stopped; i++)
            {
                TNode? child = outline.GetChild(node, i);
                if (child != null) Visit(child, path + "/" + i.ToString(CultureInfo.InvariantCulture), item, level + 1);
            }
        }
    }

    private static void DescribeOutline(TOutlineViewer outline, AutomationNodeBuilder node)
    {
        node.Role = AutomationRole.Tree;
        node.ItemCount = outline.limit.y;   // displayed rows as of the control's last Update(); nothing is scanned
        TNode? root = outline.GetRoot();
        if (root == null) return;
        var walk = new OutlineWalk(outline, node.MaxItems, node.MaxItemDepth, (outline.state & Views.sfFocused) != 0);
        walk.Visit(root, "0", node, 0);
        if (walk.Stopped) node.MarkItemsTruncated();
        string? focusedText = walk.FocusedText;
        if (focusedText == null && walk.Stopped && outline.foc >= 0 && outline.foc < outline.limit.y
            && outline.GetNode(outline.foc) is TNode focusedNode)
            focusedText = outline.GetText(focusedNode);
        node.Value = focusedText;
    }

    private static void DescribeMenu(TMenuView menu, AutomationNodeBuilder node)
    {
        node.Role = menu is TMenuBar ? AutomationRole.MenuBar : AutomationRole.Menu;
        AddMenuItems(menu.Menu, menu.Current, node, prefix: null, depth: 0);
    }

    private static void AddMenuItems(TMenu? menu, TMenuItem? current, AutomationNodeBuilder parent, string? prefix, int depth)
    {
        int index = 0;
        for (TMenuItem? entry = menu?.Items; entry != null; entry = entry.Next, index++)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue;   // separator
            string key = prefix == null ? index.ToString(CultureInfo.InvariantCulture) : prefix + "/" + index.ToString(CultureInfo.InvariantCulture);
            AutomationNodeBuilder? item = parent.AddItem(key, AutomationRole.MenuItem, Plain(entry.Name));
            if (item == null) return;
            item.HelpContext = entry.HelpCtx;
            item.States = AutomationStates.Visible;
            if (IsAvailable(entry)) item.States |= AutomationStates.Enabled;
            if (ReferenceEquals(entry, current)) item.States |= AutomationStates.Selected;
            if (entry.IsSubMenu)
            {
                item.States |= AutomationStates.HasSubmenu;
                if (depth + 1 < MaxMenuDepth) AddMenuItems(entry.SubMenu, null, item, key, depth + 1);
            }
            else
            {
                item.Actions = AutomationActions.Invoke;
            }
        }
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
            item.States = AutomationStates.Visible;
            if (TView.CommandEnabled(entry.Command)) item.States |= AutomationStates.Enabled;
            item.Actions = AutomationActions.Invoke;
        }
    }

    // ── perform ───────────────────────────────────────────────────────────────

    internal static AutomationResult Perform(TView view, string? item, AutomationActions action, string? text)
    {
        if (item == null)
        {
            switch (action)
            {
                case AutomationActions.Focus:
                    return FocusView(view);
                case AutomationActions.Invoke when view is TButton button:
                    button.Press();
                    return AutomationResult.Success;
                case AutomationActions.SetText when view is TInputLine input:
                    return SetText(input, text);
                case AutomationActions.SetText when view is TComboBox combo:
                    return SetComboText(combo, text);
                case AutomationActions.Expand when view is TComboBox combo:
                    return ExpandComboBox(combo);
                case AutomationActions.Collapse when view is TComboBoxDropDown popup:
                    popup.Combo.CloseDropDown();   // as Esc: closes before the next event, nothing is committed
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
            _ => new(AutomationStatus.NotFound, $"{view.GetType().Name} has no item {item}."),
        };
    }

    internal static AutomationResult FocusView(TView view)
    {
        if ((view.options & Views.ofSelectable) == 0) return AutomationResult.Unsupported($"{view.GetType().Name} cannot take the focus.");
        return view.Focus() ? AutomationResult.Success
                            : new(AutomationStatus.Refused, "The focus could not move: the current control refused to release it.");
    }

    private static AutomationResult SetText(TInputLine input, string? text)
    {
        if (text == null) return new(AutomationStatus.InvalidArgument, "SetText needs a text.");
        if (text.Length > input.MaxLen) return new(AutomationStatus.InvalidArgument, $"The text is longer than {input.MaxLen} characters.");
        // What typing would be held to: the validator's input check. The full check still runs when focus leaves.
        if (input.Validator != null && !input.Validator.IsValidInput(text, true))
            return new(AutomationStatus.Refused, "The input line's validator rejected the text.");
        AutomationResult focus = FocusView(input);
        if (!focus.Succeeded) return focus;
        input.SetData(text);
        input.DrawView();
        return AutomationResult.Success;
    }

    private static bool TryIndex(string item, int count, out int index) =>
        int.TryParse(item, NumberStyles.None, CultureInfo.InvariantCulture, out index) && index >= 0 && index < count;

    private static AutomationResult PerformCluster(TCluster cluster, string item, AutomationActions action)
    {
        if (!TryIndex(item, cluster.Strings.Count, out int i)) return new(AutomationStatus.NotFound, $"No option {item}.");
        AutomationActions supported = cluster is TRadioButtons ? AutomationActions.Select : AutomationActions.Toggle;
        if (action != supported) return AutomationResult.Unsupported();
        if (!cluster.ButtonState(i)) return new(AutomationStatus.Disabled, $"Option {item} is disabled.");
        // The hotkey path of TCluster: focus (which may be refused), move to the option, press it.
        AutomationResult focus = FocusView(cluster);
        if (!focus.Succeeded) return focus;
        cluster.sel = i;
        cluster.MovedTo(i);
        cluster.Press(i);
        cluster.DrawView();
        return AutomationResult.Success;
    }

    private static AutomationResult PerformList(TListViewer list, string item, AutomationActions action)
    {
        if (!TryIndex(item, list.range, out int i)) return new(AutomationStatus.NotFound, $"No list item {item}.");
        if (action is not (AutomationActions.Select or AutomationActions.Invoke)) return AutomationResult.Unsupported();
        AutomationResult focus = FocusView(list);
        if (!focus.Succeeded) return focus;
        list.FocusItemNum(i);
        if (action == AutomationActions.Invoke) list.SelectItem(i);
        return AutomationResult.Success;
    }

    private static AutomationResult SetComboText(TComboBox combo, string? text)
    {
        if (!combo.IsEditable)
            return AutomationResult.Unsupported("A non-editable combo box shows only its items; use Select on an item.");
        if (text == null) return new(AutomationStatus.InvalidArgument, "SetText needs a text.");
        if (text.Length > combo.MaxLength) return new(AutomationStatus.InvalidArgument, $"The text is longer than {combo.MaxLength} characters.");
        AutomationResult focus = FocusView(combo);
        if (!focus.Succeeded) return focus;
        combo.Text = text;   // the selection follows the text and TextChanged/SelectionChanged are raised, as for typing
        return AutomationResult.Success;
    }

    private static AutomationResult ExpandComboBox(TComboBox combo)
    {
        if (combo.IsDropDownOpen) return AutomationResult.Success;
        // As a click: focus first (a veto ends it), then open. The dropdown runs its own modal loop, so it is opened
        // from the event loop on its next pass, never inside this action; OpenDropDown re-checks the control then.
        AutomationResult focus = FocusView(combo);
        if (!focus.Succeeded) return focus;
        combo.Post(() => combo.OpenDropDown());
        return AutomationResult.Success;
    }

    private static AutomationResult PerformComboItem(TComboBox combo, string item, AutomationActions action)
    {
        if (!TryIndex(item, combo.Items.Count, out int i)) return new(AutomationStatus.NotFound, $"No combo box item {item}.");
        if (action != AutomationActions.Select) return AutomationResult.Unsupported();
        AutomationResult focus = FocusView(combo);
        if (!focus.Succeeded) return focus;
        // What the selection keys of a closed combo box and a committed dropdown choice do: an immediate selection
        // (an editable combo box takes the item as its text).
        combo.SelectedIndex = i;
        return AutomationResult.Success;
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
        for (int k = 1; k < parts.Length; k++)
        {
            if (!outline.HasChildren(current)) return new(AutomationStatus.NotFound, $"No tree node {path}.");
            if (!outline.IsExpanded(current))
                return new(AutomationStatus.Hidden, $"Tree node {path} is inside a collapsed node; expand it first.");
            if (!TryIndex(parts[k], outline.GetNumChildren(current), out int index))
                return new(AutomationStatus.NotFound, $"No tree node {path}.");
            current = outline.GetChild(current, index);
            if (current == null) return new(AutomationStatus.NotFound, $"No tree node {path}.");
        }
        TNode target = current;
        int found = -1;
        outline.FirstThat((_, n, _, p, _, _) =>
        {
            if (!ReferenceEquals(n, target)) return false;
            found = p;
            return true;
        });
        if (found < 0) return new(AutomationStatus.NotFound, $"No tree node {path}.");
        node = target;
        position = found;
        return AutomationResult.Success;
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

        AutomationResult focus = FocusView(outline);
        if (!focus.Succeeded) return focus;
        // The node becomes the focused one, as the arrow keys or a click make it, then the action is the control's own:
        // Enter calls Selected; '+', '-' or a click on the graph call Adjust and Update.
        outline.AdjustFocus(position);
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
                }
                break;
        }
        outline.DrawView();
        return AutomationResult.Success;
    }

    private static AutomationResult PerformMenu(TMenuView menu, string item, AutomationActions action)
    {
        TMenuItem? entry = FindMenuItem(menu.Menu, item);
        if (entry == null) return new(AutomationStatus.NotFound, $"No menu item {item}.");
        if (action != AutomationActions.Invoke || entry.IsSubMenu) return AutomationResult.Unsupported();
        if (!IsAvailable(entry)) return new(AutomationStatus.Disabled, $"Menu item \"{Plain(entry.Name)}\" is disabled.");
        PutCommand(menu, entry.Command);
        return AutomationResult.Success;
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

    private static AutomationResult PerformStatus(TStatusLine status, string item, AutomationActions action)
    {
        if (!int.TryParse(item, NumberStyles.None, CultureInfo.InvariantCulture, out int index)) return new(AutomationStatus.NotFound, $"No status item {item}.");
        TStatusItem? entry = status.Items;
        for (int i = 0; i < index && entry != null; i++) entry = entry.Next;
        if (entry == null || string.IsNullOrEmpty(entry.Text)) return new(AutomationStatus.NotFound, $"No status item {item}.");
        if (action != AutomationActions.Invoke) return AutomationResult.Unsupported();
        if (!TView.CommandEnabled(entry.Command)) return new(AutomationStatus.Disabled, $"Status item \"{Plain(entry.Text)}\" is disabled.");
        PutCommand(status, entry.Command);
        return AutomationResult.Success;
    }

    // As a click on the item does: the command is queued for the program's loop, not handled inline.
    private static void PutCommand(TView source, ushort command)
    {
        TEvent ev = default;
        ev.What = Events.evCommand;
        ev.message.command = command;
        source.PutEvent(ref ev);
    }
}
