// TSharpVision Resource Compiler
// AST → TSharpVision object graph builder.
using TSharpVision.Constants;

namespace TSharpVision.ResourceCompiler;

/// <summary>
/// Converts a parsed <see cref="TrcFile"/> AST into TSharpVision runtime
/// objects (<see cref="TDialog"/>, <see cref="TMenuBar"/>,
/// <see cref="TStatusLine"/>) that can be serialised via
/// <see cref="TResourceFile"/>.
/// Errors are appended to <paramref name="diagnostics"/>; the builder
/// continues on non-fatal errors and may return partial results.
/// </summary>
public sealed class Builder
{
    private readonly List<Diagnostic>       _diag;
    private readonly Dictionary<string,int> _consts;

    public Builder(List<Diagnostic> diagnostics)
    {
        _diag   = diagnostics;
        _consts = new Dictionary<string, int>(StringComparer.Ordinal);
    }

    // Public entry point

    /// <summary>
    /// Builds a list of (key, TStreamable) pairs from the parsed file.
    /// Returns an empty list when fatal errors prevent building.
    /// </summary>
    public List<(string key, TStreamable obj)> Build(TrcFile file)
    {
        _consts.Clear();
        foreach (var c in file.Consts)
            _consts[c.Name] = c.Value;

        var seenKeys = new HashSet<string>(StringComparer.Ordinal);
        var result   = new List<(string, TStreamable)>();

        foreach (var res in file.Resources)
        {
            if (!seenKeys.Add(res.Key))
            {
                _diag.Add(new Diagnostic(DiagnosticCodes.DuplicateResourceKey,
                    $"Duplicate resource key '{res.Key}'", res.Line, res.Column));
                continue;
            }

            TStreamable? obj = res.Kind switch
            {
                ResourceKind.Dialog    => BuildDialog(res),
                ResourceKind.Menu      => BuildMenuBar(res),
                ResourceKind.StatusBar => BuildStatusLine(res),
                ResourceKind.Strings   => BuildStrings(res),
                _                      => null,
            };

            if (obj != null) result.Add((res.Key, obj));
        }

        return result;
    }

    // Dialog

    private TDialog? BuildDialog(ResourceDecl res)
    {
        var body = res.Dialog;

        if (body?.Bounds == null)
        {
            _diag.Add(new Diagnostic(DiagnosticCodes.MissingRequiredBounds,
                $"Dialog '{res.Key}' is missing required 'bounds' field",
                res.Line, res.Column));
            return null;
        }

        var rect  = MakeRect(body.Bounds);
        var title = body.Title ?? string.Empty;
        var dlg   = new TDialog(rect, title);

        if (body.Palette != null)
        {
            // TPalette is not TStreamable; palette cannot be embedded in .tvr.
            // Validate the name for documentation purposes and emit TRC0209
            // for unrecognized names.
            if (!CommandIds.IsKnownPaletteName(body.Palette))
            {
                _diag.Add(new Diagnostic(DiagnosticCodes.UnknownPaletteName,
                    $"Unknown dialog palette name '{body.Palette}'. " +
                    $"Known names: {string.Join(", ", CommandIds.PaletteNames)}.",
                    res.Line, res.Column));
            }
            // No runtime effect: TDialog.GetPalette() returns a fixed class-static palette.
        }

        if (!string.IsNullOrEmpty(body.Help))
            dlg.helpCtx = ResolveHelp(body.Help, res.Line, res.Column);
        if (body.Options.HasValue)
            dlg.options = (ushort)body.Options.Value;

        BuildControls(body.Controls, dlg);
        return dlg;
    }

    // Controls

    // Two passes: scroll bars first (list boxes and memos receive them in their
    // constructors), then every control in source order, then label links.
    private void BuildControls(List<ControlDecl> controls, TDialog dlg)
    {
        var byId = new Dictionary<string, ControlDecl>(StringComparer.Ordinal);
        foreach (var ctrl in controls)
        {
            if (string.IsNullOrEmpty(ctrl.Id)) continue;
            if (!byId.TryAdd(ctrl.Id, ctrl))
                _diag.Add(new Diagnostic(DiagnosticCodes.DuplicateControlId,
                    $"Duplicate control id '{ctrl.Id}'", ctrl.Line, ctrl.Column));
        }

        var scrollBars = new Dictionary<ControlDecl, TScrollBar>();
        foreach (var ctrl in controls)
        {
            if (ctrl.Kind == ControlKind.ScrollBar && ctrl.Bounds != null)
                scrollBars[ctrl] = BuildScrollBar(ctrl, MakeRect(ctrl.Bounds));
        }

        var views = new Dictionary<ControlDecl, TView>();
        foreach (var ctrl in controls)
        {
            ValidateAttributes(ctrl);
            var view = BuildControl(ctrl, byId, scrollBars);
            if (view == null) continue;
            ApplyViewAttributes(ctrl, view);
            views[ctrl] = view;
            dlg.Insert(view);
        }

        foreach (var ctrl in controls)
        {
            if (ctrl.Kind != ControlKind.Label || string.IsNullOrEmpty(ctrl.Link)) continue;
            if (!views.TryGetValue(ctrl, out var labelView) || labelView is not TLabel label) continue;
            var target = ResolveControl(ctrl.Link, "link", ctrl, byId);
            if (target != null && views.TryGetValue(target, out var targetView))
                label.Link = targetView;
        }
    }

    private TView? BuildControl(ControlDecl ctrl,
                                Dictionary<string, ControlDecl> byId,
                                Dictionary<ControlDecl, TScrollBar> scrollBars)
    {
        if (ctrl.Bounds == null)
        {
            _diag.Add(new Diagnostic(DiagnosticCodes.MissingRequiredBounds,
                $"Control '{ctrl.Kind}' at line {ctrl.Line} is missing required 'bounds' attribute",
                ctrl.Line, ctrl.Column));
            return null;
        }

        var rect = MakeRect(ctrl.Bounds);

        switch (ctrl.Kind)
        {
            case ControlKind.Button:     return BuildButton(ctrl, rect);
            case ControlKind.Static:     return new TStaticText(rect, ctrl.Title);
            case ControlKind.Label:      return new TLabel(rect, ctrl.Title, null);
            case ControlKind.Input:      return BuildInput(ctrl, rect);
            case ControlKind.Checkbox:   return ApplyClusterValue(ctrl, BuildCheckbox(ctrl, rect));
            case ControlKind.Radio:      return ApplyClusterValue(ctrl, BuildRadio(ctrl, rect));
            case ControlKind.MultiCheck: return ApplyClusterValue(ctrl, BuildMultiCheck(ctrl, rect));
            case ControlKind.ScrollBar:  return scrollBars[ctrl];
            case ControlKind.InputLong:  return BuildInputLong(ctrl, rect);
            case ControlKind.ListBox:
                return BuildListBox(ctrl, rect,
                    ResolveScrollBar(ctrl.HScroll, "hscroll", ctrl, byId, scrollBars),
                    ResolveScrollBar(ctrl.VScroll, "vscroll", ctrl, byId, scrollBars));
            case ControlKind.Memo:
                return BuildMemo(ctrl, rect,
                    ResolveScrollBar(ctrl.HScroll, "hscroll", ctrl, byId, scrollBars),
                    ResolveScrollBar(ctrl.VScroll, "vscroll", ctrl, byId, scrollBars));
            default:
                _diag.Add(new Diagnostic(DiagnosticCodes.UnknownControlKind,
                    $"Unknown control kind '{ctrl.Kind}'", ctrl.Line, ctrl.Column));
                return null;
        }
    }

    private ControlDecl? ResolveControl(string name, string attribute, ControlDecl owner,
                                        Dictionary<string, ControlDecl> byId)
    {
        if (byId.TryGetValue(name, out var target)) return target;
        _diag.Add(new Diagnostic(DiagnosticCodes.UnknownControlId,
            $"'{attribute}' refers to unknown control id '{name}'", owner.Line, owner.Column));
        return null;
    }

    private TScrollBar? ResolveScrollBar(string? name, string attribute, ControlDecl owner,
                                         Dictionary<string, ControlDecl> byId,
                                         Dictionary<ControlDecl, TScrollBar> scrollBars)
    {
        if (string.IsNullOrEmpty(name)) return null;
        var target = ResolveControl(name, attribute, owner, byId);
        if (target == null) return null;
        if (scrollBars.TryGetValue(target, out var sb)) return sb;
        _diag.Add(new Diagnostic(DiagnosticCodes.InvalidAttribute,
            $"'{attribute}' must refer to a scrollbar, but '{name}' is a {target.Kind}",
            owner.Line, owner.Column));
        return null;
    }

    // Attributes added for the visual designer are checked against the control kind;
    // the original attributes (bounds, command, default, validator, items) keep their
    // lenient behaviour so existing scripts compile unchanged.
    private void ValidateAttributes(ControlDecl ctrl)
    {
        void Reject(bool present, string name)
        {
            if (present)
                _diag.Add(new Diagnostic(DiagnosticCodes.InvalidAttribute,
                    $"Attribute '{name}' is not valid for '{KindKeyword(ctrl.Kind)}'", ctrl.Line, ctrl.Column));
        }

        var k = ctrl.Kind;
        bool cluster = k is ControlKind.Checkbox or ControlKind.Radio or ControlKind.MultiCheck;
        Reject(ctrl.Flags.HasValue && k is not (ControlKind.Button or ControlKind.MultiCheck), "flags");
        Reject(ctrl.MaxLen.HasValue && k is not (ControlKind.Input or ControlKind.InputLong), "maxlen");
        Reject(ctrl.Link != null && k != ControlKind.Label, "link");
        Reject(ctrl.HScroll != null && k is not (ControlKind.ListBox or ControlKind.Memo), "hscroll");
        Reject(ctrl.VScroll != null && k is not (ControlKind.ListBox or ControlKind.Memo), "vscroll");
        Reject(ctrl.Columns.HasValue && k != ControlKind.ListBox, "columns");
        Reject(ctrl.Range != null && k is not (ControlKind.ScrollBar or ControlKind.InputLong), "range");
        Reject(ctrl.Value.HasValue && !cluster && k != ControlKind.ScrollBar, "value");
        Reject(ctrl.BufSize.HasValue && k != ControlKind.Memo, "bufsize");
        Reject(ctrl.States != null && k != ControlKind.MultiCheck, "states");
        Reject(ctrl.SelRange.HasValue && k != ControlKind.MultiCheck, "selrange");
        Reject(ctrl.Validator != null && k == ControlKind.InputLong, "validator");

        if (ctrl.Range != null && ctrl.Range.Min > ctrl.Range.Max)
            _diag.Add(new Diagnostic(DiagnosticCodes.InvalidAttribute,
                $"range min ({ctrl.Range.Min}) must be <= max ({ctrl.Range.Max})", ctrl.Line, ctrl.Column));
        if (k == ControlKind.ScrollBar && ctrl.Range != null && ctrl.Value.HasValue
            && (ctrl.Value < ctrl.Range.Min || ctrl.Value > ctrl.Range.Max))
            _diag.Add(new Diagnostic(DiagnosticCodes.InvalidAttribute,
                $"scrollbar value ({ctrl.Value}) is outside its range", ctrl.Line, ctrl.Column));
        if (ctrl.Columns is < 1 or > 255)
            _diag.Add(new Diagnostic(DiagnosticCodes.InvalidAttribute,
                "columns must be between 1 and 255", ctrl.Line, ctrl.Column));
        if (ctrl.MaxLen is < 1)
            _diag.Add(new Diagnostic(DiagnosticCodes.InvalidAttribute,
                "maxlen must be at least 1", ctrl.Line, ctrl.Column));
        if (ctrl.BufSize is < 1)
            _diag.Add(new Diagnostic(DiagnosticCodes.InvalidAttribute,
                "bufsize must be at least 1", ctrl.Line, ctrl.Column));
        if (ctrl.SelRange is < 1 or > 255)
            _diag.Add(new Diagnostic(DiagnosticCodes.InvalidAttribute,
                "selrange must be between 1 and 255", ctrl.Line, ctrl.Column));
    }

    private void ApplyViewAttributes(ControlDecl ctrl, TView view)
    {
        if (!string.IsNullOrEmpty(ctrl.Help))
            view.helpCtx = ResolveHelp(ctrl.Help, ctrl.Line, ctrl.Column);
        if (ctrl.Options.HasValue)   view.options   = (ushort)ctrl.Options.Value;
        if (ctrl.EventMask.HasValue) view.eventMask = (ushort)ctrl.EventMask.Value;
        if (ctrl.GrowMode.HasValue)  view.growMode  = (byte)ctrl.GrowMode.Value;
        if (ctrl.DragMode.HasValue)  view.dragMode  = (byte)ctrl.DragMode.Value;
        if (ctrl.Disabled)           view.state    |= Views.sfDisabled;
    }

    private TView ApplyClusterValue(ControlDecl ctrl, TCluster cluster)
    {
        if (ctrl.Value.HasValue) cluster.value = (uint)ctrl.Value.Value;
        return cluster;
    }

    private static string KindKeyword(ControlKind kind) => kind switch
    {
        ControlKind.Button     => "button",
        ControlKind.Static     => "static",
        ControlKind.Label      => "label",
        ControlKind.Input      => "input",
        ControlKind.Checkbox   => "checkbox",
        ControlKind.Radio      => "radio",
        ControlKind.ListBox    => "listbox",
        ControlKind.Memo       => "memo",
        ControlKind.ScrollBar  => "scrollbar",
        ControlKind.InputLong  => "inputlong",
        ControlKind.MultiCheck => "multicheck",
        _                      => kind.ToString(),
    };

    private TScrollBar BuildScrollBar(ControlDecl ctrl, TRect rect)
    {
        var sb = new TScrollBar(rect);
        if (ctrl.Range != null || ctrl.Value.HasValue)
        {
            int min = ctrl.Range != null ? (int)ctrl.Range.Min : 0;
            int max = ctrl.Range != null ? (int)ctrl.Range.Max : 0;
            int val = ctrl.Value.HasValue ? (int)ctrl.Value.Value : min;
            sb.SetParams(val, min, max, 1, 1);
        }
        return sb;
    }

    private TListBox BuildListBox(ControlDecl ctrl, TRect rect, TScrollBar? hScroll, TScrollBar? vScroll)
    {
        ushort columns = (ushort)Math.Clamp(ctrl.Columns ?? 1, 1, 255);
        var lb = new TListBox(rect, columns, vScroll);
        if (hScroll != null) lb.hScrollBar = hScroll;
        if (ctrl.Items != null && ctrl.Items.Count > 0)
        {
            var list = new TStringCollection();
            foreach (var item in ctrl.Items) list.Insert(item);
            lb.NewList(list);
        }
        return lb;
    }

    private const int DefaultMemoBufferSize = 1024;

    private TMemo BuildMemo(ControlDecl ctrl, TRect rect, TScrollBar? hScroll, TScrollBar? vScroll)
    {
        int text = ctrl.HasTitle ? ctrl.Title.Length : 0;
        uint size = (uint)Math.Max(ctrl.BufSize ?? DefaultMemoBufferSize, 1);
        if (text > size)
        {
            _diag.Add(new Diagnostic(DiagnosticCodes.InvalidAttribute,
                $"memo text ({text} characters) does not fit bufsize ({size})", ctrl.Line, ctrl.Column));
            text = (int)size;
        }
        var memo = new TMemo(rect, hScroll, vScroll, null, size);
        if (text > 0)
        {
            var data = new TMemoData(size) { length = (uint)text };
            ctrl.Title.CopyTo(0, data.buffer, 0, text);
            memo.SetData(data);
        }
        return memo;
    }

    private TInputLine BuildInputLong(ControlDecl ctrl, TRect rect)
    {
        int maxLen = ctrl.MaxLen ?? 11;
        var input = new TInputLine(rect, maxLen);
        long min = ctrl.Range?.Min ?? int.MinValue;
        long max = ctrl.Range?.Max ?? int.MaxValue;
        input.Validator = new TRangeValidator(min, max);
        return input;
    }

    private TMultiCheckBoxes BuildMultiCheck(ControlDecl ctrl, TRect rect)
    {
        string states = ctrl.States ?? " X";
        int selRange = ctrl.SelRange ?? Math.Max(states.Length, 1);
        ushort flags = (ushort)(ctrl.Flags ?? TMultiCheckBoxes.cfTwoBits);
        if (states.Length == 0)
        {
            _diag.Add(new Diagnostic(DiagnosticCodes.InvalidAttribute,
                "multicheck states must contain at least one character", ctrl.Line, ctrl.Column));
            states = " ";
        }
        return new TMultiCheckBoxes(rect, BuildTSItemList(ctrl), (byte)Math.Clamp(selRange, 1, 255), flags, states);
    }

    private TButton BuildButton(ControlDecl ctrl, TRect rect)
    {
        ushort cmd   = ResolveCommand(ctrl.Command, ctrl.Line, ctrl.Column);
        byte   flags = ctrl.IsDefault
            ? ButtonConstants.bfDefault
            : ButtonConstants.bfNormal;
        if (ctrl.Flags.HasValue) flags |= (byte)ctrl.Flags.Value;
        return new TButton(rect, ctrl.Title, cmd, flags);
    }

    private TInputLine BuildInput(ControlDecl ctrl, TRect rect)
    {
        int maxLen = ctrl.MaxLen ?? rect.b.x - rect.a.x;
        if (!ctrl.MaxLen.HasValue && maxLen < 2) maxLen = 80;
        var input = new TInputLine(rect, maxLen);
        if (ctrl.Validator != null)
            input.Validator = BuildValidator(ctrl.Validator);
        return input;
    }

    private TCheckBoxes BuildCheckbox(ControlDecl ctrl, TRect rect)
        => new TCheckBoxes(rect, BuildTSItemList(ctrl));

    private TRadioButtons BuildRadio(ControlDecl ctrl, TRect rect)
        => new TRadioButtons(rect, BuildTSItemList(ctrl));

    // Validators

    private TValidator? BuildValidator(ValidatorNode node)
    {
        switch (node)
        {
            case FilterValidatorNode fv:  return new TFilterValidator(fv.ValidChars);
            case RangeValidatorNode rv:   return new TRangeValidator(rv.Min, rv.Max);
            case PictureValidatorNode pv: return new TPXPictureValidator(pv.Pic);
            default:
                _diag.Add(new Diagnostic(DiagnosticCodes.UnsupportedValidator,
                    $"Unrecognised validator type '{node.GetType().Name}'",
                    node.Line, node.Column));
                return null;
        }
    }

    // Menu

    private static readonly TRect DefaultMenuRect = new TRect(0, 0, 80, 1);

    private TMenuBar? BuildMenuBar(ResourceDecl res)
    {
        var body = res.Menu;
        if (body == null) return null;
        var rect = body.Bounds != null ? MakeRect(body.Bounds) : DefaultMenuRect;
        TMenuItem? itemList = BuildMenuItemList(body.Items, res.Line, res.Column);
        return new TMenuBar(rect, new TMenu(itemList));
    }

    private TMenuItem? BuildMenuItemList(List<MenuItemDecl> decls, int errLine, int errCol)
    {
        TMenuItem? head = null, tail = null;
        foreach (var decl in decls)
        {
            TMenuItem? item = BuildMenuItemDecl(decl);
            if (item == null) continue;
            if (head == null) { head = item; tail = item; }
            else if (tail != null) { tail.Next = item; tail = item; }
        }
        return head;
    }

    private TMenuItem BuildMenuItemDecl(MenuItemDecl decl)
    {
        if (decl.Kind == MenuItemKind.Separator)
            return TMenuItem.NewLine();

        if (decl.Kind == MenuItemKind.Submenu)
        {
            if (decl.Children.Count == 0)
                _diag.Add(new Diagnostic(DiagnosticCodes.EmptySubmenu,
                    $"Submenu '{decl.Title}' has no items", decl.Line, decl.Column));
            TMenuItem? childList = BuildMenuItemList(decl.Children, decl.Line, decl.Column);
            return new TMenuItem(decl.Title ?? string.Empty, Keys.kbNoKey, new TMenu(childList), Views.hcNoContext, null);
        }

        // Item
        ushort cmd     = ResolveCommand(decl.Command, decl.Line, decl.Column);
        ushort keyCode = ResolveKeyCode(decl.Key, decl.Line, decl.Column);
        return new TMenuItem(decl.Title, cmd, keyCode, Views.hcNoContext, null, null);
    }

    // StatusBar

    private static readonly TRect DefaultStatusRect = new TRect(0, 24, 80, 25);

    private TStatusLine? BuildStatusLine(ResourceDecl res)
    {
        var body = res.StatusBar;
        if (body == null) return null;
        var rect = body.Bounds != null ? MakeRect(body.Bounds) : DefaultStatusRect;

        if (body.Ranges.Count == 0)
        {
            _diag.Add(new Diagnostic(DiagnosticCodes.EmptyStatusRange,
                $"StatusBar '{res.Key}' has no ranges", res.Line, res.Column));
            return new TStatusLine(rect, new TStatusDef(0, 0xFFFF, null, null));
        }

        TStatusDef? firstDef = null, lastDef = null;
        foreach (var rng in body.Ranges)
        {
            if (rng.Min > rng.Max)
                _diag.Add(new Diagnostic(DiagnosticCodes.InvalidStatusRange,
                    $"Status range min ({rng.Min}) must be <= max ({rng.Max})",
                    rng.Line, rng.Column));

            TStatusItem? firstItem = null, lastItem = null;
            foreach (var sd in rng.Items)
            {
                ushort cmd     = ResolveCommand(sd.Command, sd.Line, sd.Column);
                ushort keyCode = ResolveKeyCode(sd.Key, sd.Line, sd.Column);
                var si = new TStatusItem(sd.Text, keyCode, cmd);
                if (firstItem == null) { firstItem = si; lastItem = si; }
                else if (lastItem != null) { lastItem.Next = si; lastItem = si; }
            }

            var def = new TStatusDef((ushort)rng.Min, (ushort)rng.Max, firstItem, null);
            if (firstDef == null) { firstDef = def; lastDef = def; }
            else if (lastDef != null) { lastDef.Next = def; lastDef = def; }
        }

        return firstDef == null ? null : new TStatusLine(rect, firstDef);
    }

    // Strings

    private TStringResource? BuildStrings(ResourceDecl res)
    {
        if (res.Strings == null) return null;
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in res.Strings.Entries)
        {
            if (values.ContainsKey(entry.Key))
            {
                _diag.Add(new Diagnostic(DiagnosticCodes.DuplicateField,
                    $"Duplicate string key '{entry.Key}'", entry.Line, entry.Column));
                continue;
            }

            values[entry.Key] = entry.Value;
        }

        return new TStringResource(values);
    }

    // Shared helpers

    private ushort ResolveCommand(string? identifier, int line, int col)
    {
        if (string.IsNullOrEmpty(identifier)) return 0;
        if (CommandIds.TryResolve(identifier, _consts, out ushort code)) return code;
        _diag.Add(new Diagnostic(DiagnosticCodes.UndefinedCommand,
            $"Undefined command identifier '{identifier}'. " +
            "Declare it with 'const NAME = VALUE;' or use a built-in name.",
            line, col));
        return 0;
    }

    private ushort ResolveHelp(string text, int line, int col)
    {
        if (int.TryParse(text, out int number)) return (ushort)number;
        if (text == "hcNoContext") return Views.hcNoContext;
        if (_consts.TryGetValue(text, out int value)) return (ushort)value;
        _diag.Add(new Diagnostic(DiagnosticCodes.UndefinedHelpContext,
            $"Undefined help context identifier '{text}'. Declare it with 'const NAME = VALUE;'.",
            line, col));
        return Views.hcNoContext;
    }

    private ushort ResolveKeyCode(string? keyText, int line, int col)
    {
        if (string.IsNullOrEmpty(keyText)) return Keys.kbNoKey;
        if (CommandIds.TryResolveKey(keyText, out ushort kc)) return kc;
        _diag.Add(new Diagnostic(DiagnosticCodes.UnknownKeyName,
            $"Unknown key name '{keyText}'. Key will be set to kbNoKey.", line, col));
        return Keys.kbNoKey;
    }

    private TSItem BuildTSItemList(ControlDecl ctrl)
    {
        if (ctrl.Items == null || ctrl.Items.Count == 0)
        {
            _diag.Add(new Diagnostic(DiagnosticCodes.EmptyItemList,
                $"'{ctrl.Kind}' control requires at least one item in 'items=(...)'",
                ctrl.Line, ctrl.Column));
            return new TSItem("(empty)", null);
        }
        TSItem? head = null;
        for (int i = ctrl.Items.Count - 1; i >= 0; i--)
            head = new TSItem(ctrl.Items[i], head);
        return head ?? throw new InvalidOperationException("The parsed item list was unexpectedly empty.");
    }

    private static TRect MakeRect(BoundsNode b) =>
        new TRect(b.X1, b.Y1, b.X2, b.Y2);
}
