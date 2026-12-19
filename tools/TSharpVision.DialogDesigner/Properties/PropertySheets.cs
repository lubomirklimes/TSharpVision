using TSharpVision.DialogDesigner.Editing;
using TSharpVision.DialogDesigner.Metadata;
using TSharpVision.DialogDesigner.Model;
using static TSharpVision.DialogDesigner.Properties.PropertyParsers;

namespace TSharpVision.DialogDesigner.Properties;

/// <summary>
/// What the property sheets need from the running designer to offer identifier pickers:
/// <see cref="Pick"/> opens the constants manager as a picker for a category
/// (program, category, current text → chosen identifier, empty for none, or null when cancelled).
/// Without it, command and help-context fields are plain input lines.
/// </summary>
public sealed class IdentifierServices
{
    public Func<TSharpVision.TProgram, ConstantCategory, string, string> Pick { get; init; }
}

/// <summary>Builds the property sheets of controls, dialogs and resource entries.</summary>
public static class PropertySheets
{
    /// <summary>
    /// The sheet of a control. <paramref name="copy"/> is a clone the sheet writes to;
    /// <paramref name="dialog"/> is used to check links (it is not changed);
    /// <paramref name="constants"/> are the document's constants, which commands and help
    /// contexts may name besides the built-in commands.
    /// </summary>
    public static PropertySheet ForControl(DesignControlData copy, DesignDialogData dialog,
                                           IReadOnlyCollection<DesignConstItem> constants = null,
                                           IdentifierServices services = null)
    {
        var sheet = new PropertySheet(DocumentEditor.DisplayName(copy.ControlType));
        sheet.Text("~N~ame", () => copy.Name, Setter(OptionalIdentifier, v => copy.Name = v), 32);
        sheet.Text("~P~osition X, Y, W, H", () => FormatPositionAndSize(copy.Bounds),
                   Setter(PositionAndSize, v => copy.Bounds = v), 24);

        switch (copy)
        {
            case DesignLabelData l:
                sheet.Text("~T~ext", () => l.Text, Setter(AnyText, v => l.Text = v));
                sheet.Text("~L~ink to control", () => l.LinkedControl,
                           Setter(Link(dialog, copy, null), v => l.LinkedControl = v), 32);
                break;

            case DesignStaticTextData s:
                sheet.Text("~T~ext", () => s.Text, Setter(AnyText, v => s.Text = v), 255);
                break;

            case DesignButtonData b:
                sheet.Text("~T~itle", () => b.Text, Setter(AnyText, v => b.Text = v));
                CommandField(sheet, () => b.Command, Setter(CommandName(constants), v => b.Command = v), services);
                sheet.Flag("~D~efault button", () => b.IsDefault, v => b.IsDefault = v);
                sheet.Text("Other ~f~lags", () => FormatOptional(b.Flags), Setter(OptionalIntIn(0, 255), v => b.Flags = v), 8);
                break;

            case DesignInputLineData i:
                sheet.Text("~M~ax length", () => FormatOptional(i.MaxLength), Setter(OptionalIntIn(1, 32767), v => i.MaxLength = v), 8);
                sheet.Text("~V~alidator", () => FormatValidator(i.Validator), Setter(Validator, v => i.Validator = v), 128);
                break;

            case DesignInputLongData il:
                sheet.Text("~R~ange min, max", () => FormatRange(il.Min, il.Max),
                           Setter(OptionalRange, v => { il.Min = v.Min; il.Max = v.Max; }), 48);
                sheet.Text("~M~ax length", () => FormatOptional(il.MaxLength), Setter(OptionalIntIn(1, 32767), v => il.MaxLength = v), 8);
                break;

            case DesignMemoData m:
                sheet.Lines("~T~ext", () => SplitLines(m.Text), v => { m.Text = v.Count == 0 ? null : string.Join("\n", v); return null; }, 3);
                sheet.Text("~B~uffer size", () => FormatOptional(m.BufferSize), Setter(OptionalIntIn(1, 65535), v => m.BufferSize = v), 8);
                sheet.Text("~H~orizontal scroll bar", () => m.HorizontalScrollBar,
                           Setter(Link(dialog, copy, DesignControlType.ScrollBar), v => m.HorizontalScrollBar = v), 32);
                sheet.Text("~V~ertical scroll bar", () => m.VerticalScrollBar,
                           Setter(Link(dialog, copy, DesignControlType.ScrollBar), v => m.VerticalScrollBar = v), 32);
                break;

            case DesignListBoxData lb:
                sheet.Lines("~I~tems", () => lb.Items, v => { lb.Items = v; return null; });
                sheet.Text("~C~olumns", () => FormatOptional(lb.Columns), Setter(OptionalIntIn(1, 255), v => lb.Columns = v), 8);
                sheet.Text("~V~ertical scroll bar", () => lb.VerticalScrollBar,
                           Setter(Link(dialog, copy, DesignControlType.ScrollBar), v => lb.VerticalScrollBar = v), 32);
                sheet.Text("~H~orizontal scroll bar", () => lb.HorizontalScrollBar,
                           Setter(Link(dialog, copy, DesignControlType.ScrollBar), v => lb.HorizontalScrollBar = v), 32);
                break;

            case DesignMultiCheckBoxesData mc:
                sheet.Lines("~I~tems", () => mc.Items, v => ItemsSetter(mc, v), 3);
                sheet.Text("~S~tates", () => mc.States, Setter(OptionalText, v => mc.States = v), 16);
                sheet.Text("States ~p~er item", () => FormatOptional(mc.SelRange), Setter(OptionalIntIn(1, 255), v => mc.SelRange = v), 8);
                sheet.Text("~F~lags", () => FormatOptional(mc.Flags), Setter(OptionalIntIn(0, 65535), v => mc.Flags = v), 8);
                sheet.Text("Initial ~v~alue", () => FormatOptional(mc.Value), Setter(OptionalLong, v => mc.Value = v), 12);
                break;

            case DesignClusterData cl:
                sheet.Lines("~I~tems", () => cl.Items, v => ItemsSetter(cl, v));
                sheet.Text("Initial ~v~alue", () => FormatOptional(cl.Value), Setter(OptionalLong, v => cl.Value = v), 12);
                break;

            case DesignScrollBarData sb:
                sheet.Text("~R~ange min, max", () => FormatRange(sb.MinValue, sb.MaxValue),
                           Setter(OptionalRange, v => { sb.MinValue = v.Min; sb.MaxValue = v.Max; }), 48);
                sheet.Text("Initial ~v~alue", () => FormatOptional(sb.Value), Setter(OptionalLong, v => sb.Value = v), 12);
                break;
        }

        sheet.Advanced = ViewFields(copy, constants, services);
        return sheet;
    }

    /// <summary>Help context, TView fields and the disabled state of a control.</summary>
    private static PropertySheet ViewFields(DesignControlData c, IReadOnlyCollection<DesignConstItem> constants,
                                            IdentifierServices services)
    {
        var sheet = new PropertySheet("View Fields");
        HelpField(sheet, () => c.Help, Setter(HelpContext(constants), v => c.Help = v), services);
        FlagsField(sheet, "~O~ptions", FlagGroup.Options, () => c.Options, v => c.Options = v,
                   () => RuntimeDefaults.ForControl(c, FlagGroupId.Options));
        FlagsField(sheet, "~E~vent mask", FlagGroup.EventMask, () => c.EventMask, v => c.EventMask = v,
                   () => RuntimeDefaults.ForControl(c, FlagGroupId.EventMask));
        FlagsField(sheet, "~G~row mode", FlagGroup.GrowMode, () => c.GrowMode, v => c.GrowMode = v,
                   () => RuntimeDefaults.ForControl(c, FlagGroupId.GrowMode));
        FlagsField(sheet, "D~r~ag mode", FlagGroup.DragMode, () => c.DragMode, v => c.DragMode = v,
                   () => RuntimeDefaults.ForControl(c, FlagGroupId.DragMode));
        sheet.Flag("~D~isabled", () => c.Disabled, v => c.Disabled = v);
        return sheet;
    }

    // ── Typed fields ──────────────────────────────────────────────────────

    /// <summary>
    /// A bit-mask field edited with the flags editor. The value stays a number (decimal or
    /// 0x hex when typed by a script), checked against the field's unsigned width.
    /// </summary>
    internal static void FlagsField(PropertySheet sheet, string label, FlagGroup group, Func<int?> get, Action<int?> set,
                                    Func<int?> defaultValue)
    {
        sheet.Picked(label, () => FormatOptional(get()), Setter(OptionalIntIn(0, group.MaxValue), set), 8,
            new FieldPicker
            {
                Kind = PickerKind.Flags,
                Group = group,
                Display = text =>
                {
                    var (ok, v, _) = OptionalInt(text ?? string.Empty);
                    return !ok ? text : group.Display(v);
                },
                Pick = (app, text) => FlagsEditorDialog.Edit(app, group, text, defaultValue()),
            });
    }

    /// <summary>A command field: typed, or chosen from the commands with the picker.</summary>
    private static void CommandField(PropertySheet sheet, Func<string> get, Func<string, string> set, IdentifierServices services)
    {
        if (services?.Pick == null)
        {
            sheet.Text("~C~ommand", get, set, 32);
            return;
        }
        sheet.Picked("~C~ommand", get, set, 32, new FieldPicker
        {
            Kind = PickerKind.Command,
            Pick = (app, text) => services.Pick(app, ConstantCategory.Command, text),
        });
    }

    /// <summary>A help-context field: typed (identifier or number), or chosen with the picker.</summary>
    private static void HelpField(PropertySheet sheet, Func<string> get, Func<string, string> set, IdentifierServices services)
    {
        if (services?.Pick == null)
        {
            sheet.Text("~H~elp context", get, set, 32);
            return;
        }
        sheet.Picked("~H~elp context", get, set, 32, new FieldPicker
        {
            Kind = PickerKind.HelpContext,
            Pick = (app, text) => services.Pick(app, ConstantCategory.HelpContext, text),
        });
    }

    /// <summary>
    /// The key of a menu item or status item: typed (any name the compiler accepts, kept as
    /// typed), or chosen with the key picker, which also captures a key press. The picker
    /// needs no document services, so it is always offered. The label's hot key is Y:
    /// Alt+K is the OK button of the property dialog.
    /// </summary>
    private static void KeyField(PropertySheet sheet, Func<string> get, Func<string, string> set)
        => sheet.Picked("Ke~y~", get, set, 16, new FieldPicker
        {
            Kind = PickerKind.Key,
            Pick = KeyPickerDialog.Pick,
        });

    /// <summary>The sheet of a dialog (key, title, size, palette, help, options).</summary>
    public static PropertySheet ForDialog(DesignDialogData copy, IReadOnlyCollection<DesignConstItem> constants = null,
                                          IdentifierServices services = null)
    {
        var sheet = new PropertySheet("Dialog");
        sheet.Text("~R~esource name", () => copy.Key, Setter(RequiredText, v => copy.Key = v), 64);
        sheet.Text("~T~itle", () => copy.Title, Setter(AnyText, v => copy.Title = v));
        sheet.Text("~B~ounds X, Y, W, H", () => FormatPositionAndSize(copy.Bounds), Setter(DialogBounds, v => copy.Bounds = v), 24);
        sheet.Text("~P~alette", () => copy.Palette, Setter(Palette, v => copy.Palette = v), 24);
        HelpField(sheet, () => copy.Help, Setter(HelpContext(constants), v => copy.Help = v), services);
        FlagsField(sheet, "~O~ptions", FlagGroup.Options, () => copy.Options, v => copy.Options = v,
                   () => RuntimeDefaults.ForDialog(FlagGroupId.Options));
        return sheet;
    }

    /// <summary>The sheet of a menu item or submenu.</summary>
    public static PropertySheet ForMenuEntry(DesignMenuEntry copy, IReadOnlyCollection<DesignConstItem> constants = null,
                                             IdentifierServices services = null)
    {
        var sheet = new PropertySheet(copy.Kind == DesignMenuEntryKind.Submenu ? "Submenu" : "Menu Item");
        sheet.Text("~T~itle", () => copy.Title, Setter(RequiredText, v => copy.Title = v));
        if (copy.Kind == DesignMenuEntryKind.Item)
        {
            CommandField(sheet, () => copy.Command, Setter(CommandName(constants), v => copy.Command = v), services);
            KeyField(sheet, () => copy.KeyText, Setter(OptionalKey, v => copy.KeyText = v));
        }
        return sheet;
    }

    /// <summary>The sheet of a status range (help-context range).</summary>
    public static PropertySheet ForStatusRange(DesignStatusRange copy)
    {
        var sheet = new PropertySheet("Status Range");
        sheet.Text("~F~rom help context", () => copy.Min.ToString(), Setter(UShort, v => copy.Min = v), 8);
        sheet.Text("~T~o help context", () => copy.Max.ToString(), Setter(UShort, v => copy.Max = v), 8);
        return sheet;
    }

    /// <summary>The sheet of a status item.</summary>
    public static PropertySheet ForStatusItem(DesignStatusItem copy, IReadOnlyCollection<DesignConstItem> constants = null,
                                              IdentifierServices services = null)
    {
        var sheet = new PropertySheet("Status Item");
        sheet.Text("~T~ext", () => copy.Text, Setter(AnyText, v => copy.Text = v));
        CommandField(sheet, () => copy.Command, Setter(CommandName(constants), v => copy.Command = v), services);
        KeyField(sheet, () => copy.KeyText, Setter(OptionalKey, v => copy.KeyText = v));
        return sheet;
    }

    /// <summary>The sheet of a string table entry.</summary>
    public static PropertySheet ForStringEntry(DesignStringEntry copy)
    {
        var sheet = new PropertySheet("String");
        sheet.Text("~K~ey", () => copy.Key, Setter(RequiredText, v => copy.Key = v), 64);
        sheet.Text("~V~alue", () => copy.Value, Setter(AnyText, v => copy.Value = v), 255);
        return sheet;
    }

    // ── Parsers specific to these sheets ──────────────────────────────────

    /// <summary>
    /// A command: nothing, a built-in command name (<c>cmOK</c> …) or a constant of the
    /// document, exactly what the compiler accepts.
    /// </summary>
    internal static Func<string, (bool, string, string)> CommandName(IReadOnlyCollection<DesignConstItem> constants)
        => text =>
        {
            var (ok, name, error) = OptionalIdentifier(text);
            if (!ok || name == null) return (ok, name, error);
            bool known = ResourceCompiler.CommandIds.TryResolve(name, null, out _)
                         || (constants?.Any(c => c.Name == name) ?? false);
            return known
                ? (true, name, null)
                : (false, null, $"'{name}' is not a built-in command; choose it with the picker or declare it under Edit, Constants");
        };

    /// <summary>A help context: nothing, a number, <c>hcNoContext</c> or a constant of the document.</summary>
    internal static Func<string, (bool, string, string)> HelpContext(IReadOnlyCollection<DesignConstItem> constants)
        => text =>
        {
            var (ok, value, error) = OptionalSymbolOrNumber(text);
            if (ok && value != null && char.IsDigit(value[0]))
                return int.Parse(value, System.Globalization.CultureInfo.InvariantCulture) <= IdentifierCatalog.MaxValue
                    ? (true, value, null)
                    : (false, null, $"a help context number must be between 0 and {IdentifierCatalog.MaxValue}");
            if (!ok || value == null) return (ok, value, error);
            bool known = value == "hcNoContext" || (constants?.Any(c => c.Name == value) ?? false);
            return known
                ? (true, value, null)
                : (false, null, $"'{value}' is not declared; choose it with the picker or add it under Edit, Constants");
        };

    private static (bool, string, string) RequiredText(string text)
        => text.Length == 0 ? (false, null, "is required") : (true, text, null);

    private static (bool, int, string) UShort(string text)
    {
        var (ok, v, error) = Int(text);
        if (!ok) return (false, 0, error);
        return v is >= 0 and <= 65535 ? (true, v, null) : (false, 0, "must be between 0 and 65535");
    }

    private static (bool, DesignRect, string) DialogBounds(string text)
    {
        var (ok, r, error) = PositionAndSize(text);
        if (!ok) return (ok, r, error);
        if (r.Width < Geometry.MinDialogWidth || r.Height < Geometry.MinDialogHeight)
            return (false, null, $"the size must be at least {Geometry.MinDialogWidth} x {Geometry.MinDialogHeight}");
        return (true, r, null);
    }

    private static (bool, string, string) Palette(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return (true, null, null);
        return ResourceCompiler.CommandIds.IsKnownPaletteName(text)
            ? (true, text, null)
            : (false, null, "must be wpGrayDialog, wpBlueDialog, wpCyanDialog, wpGreenDialog or empty");
    }

    private static Func<string, (bool, string, string)> Link(DesignDialogData dialog, DesignControlData self, DesignControlType? requiredType)
        => text =>
        {
            var (ok, name, error) = OptionalIdentifier(text);
            if (!ok || name == null) return (ok, name, error);
            var target = dialog.FindControlByName(name);
            if (target == null || target.Id == self.Id) return (false, null, $"there is no other control named '{name}'");
            if (requiredType.HasValue && target.ControlType != requiredType)
                return (false, null, $"'{name}' is not a scroll bar");
            return (true, name, null);
        };

    private static string ItemsSetter(DesignClusterData cluster, List<string> items)
    {
        if (items.Count == 0) return "at least one item is required";
        if (items.Count > 32) return "a cluster holds at most 32 items";
        cluster.Items = items;
        return null;
    }

    private static List<string> SplitLines(string text)
        => string.IsNullOrEmpty(text) ? new List<string>() : text.Replace("\r\n", "\n").Split('\n').ToList();

    // Validator text: "filter ABC", "picture ###", "range 0, 100" or empty.
    private static string FormatValidator(DesignValidator v) => v?.Kind switch
    {
        DesignValidatorKind.Filter  => "filter " + v.Text,
        DesignValidatorKind.Picture => "picture " + v.Text,
        DesignValidatorKind.Range   => $"range {v.Min}, {v.Max}",
        _                           => string.Empty,
    };

    private static (bool, DesignValidator, string) Validator(string text)
    {
        string t = text.TrimStart();
        if (t.Trim().Length == 0) return (true, new DesignValidator(), null);
        int space = t.IndexOf(' ');
        string kind = (space < 0 ? t : t[..space]).ToLowerInvariant();
        string arg = space < 0 ? string.Empty : t[(space + 1)..];
        switch (kind)
        {
            case "filter":
                return arg.Length == 0 ? (false, null, "a filter needs its valid characters")
                    : (true, new DesignValidator { Kind = DesignValidatorKind.Filter, Text = arg }, null);
            case "picture":
                return arg.Length == 0 ? (false, null, "a picture needs its mask")
                    : (true, new DesignValidator { Kind = DesignValidatorKind.Picture, Text = arg }, null);
            case "range":
                var (ok, range, error) = OptionalRange(arg);
                if (!ok || range.Min == null) return (false, null, error ?? "a range needs 'min, max'");
                return (true, new DesignValidator { Kind = DesignValidatorKind.Range, Min = range.Min.Value, Max = range.Max.Value }, null);
            default:
                return (false, null, "must start with filter, picture or range");
        }
    }
}
