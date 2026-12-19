// TSharpVision Resource Compiler — AstFormatter
// Canonical .trc formatter: parses the AST and re-emits deterministic text.
//
// Design notes:
// - Format(TrcFile) strips comments. It is a canonicalizer, not a lossless printer.
// - Format(TrcFile) output uses LF line endings and 2 spaces per indentation level.
// - Output is deterministic and idempotent: format(format(x)) == format(x).
// - Top-level resource order is preserved (not sorted).
// - const declarations are preserved in declaration order.
// - The statement-level methods (FormatControl, FormatControlAttributes, …) produce the
//   canonical text of a single statement. Source-preserving editors use them to write
//   only the statements and attributes that changed.
using System.Text;

namespace TSharpVision.ResourceCompiler;

/// <summary>
/// Canonical AST-based formatter for .trc source files.
/// Converts a <see cref="TrcFile"/> AST back to deterministic .trc text.
/// <para>
/// <b>Comments are stripped</b> by <see cref="Format(TrcFile)"/>. The formatter is a
/// canonicalizer, not a lossless round-trip printer.
/// </para>
/// </summary>
public sealed class AstFormatter
{
    private readonly string _indentUnit;
    private readonly string _newLine;

    /// <summary>Creates the canonical formatter (2-space indentation, LF line endings).</summary>
    public AstFormatter() : this("  ", "\n") { }

    /// <summary>Creates a formatter with the given indentation unit and line ending.</summary>
    public AstFormatter(string indentUnit, string newLine)
    {
        _indentUnit = indentUnit ?? "  ";
        _newLine    = newLine ?? "\n";
    }

    /// <summary>
    /// Re-emits <paramref name="ast"/> as canonical .trc text.
    /// </summary>
    public string Format(TrcFile ast)
    {
        var sb = new StringBuilder();
        bool wroteAnything = false;

        // 1. const declarations (original order, no sorting).
        foreach (var c in ast.Consts)
        {
            sb.Append(FormatConst(c)).Append(_newLine);
            wroteAnything = true;
        }

        // 2. Resource declarations (original order, one blank line between items).
        foreach (var r in ast.Resources)
        {
            if (wroteAnything) sb.Append(_newLine);
            sb.Append(FormatResource(r, string.Empty)).Append(_newLine);
            wroteAnything = true;
        }

        return sb.ToString();
    }

    // ── Multi-line blocks ─────────────────────────────────────────────────

    /// <summary>
    /// Formats a complete resource declaration starting at <paramref name="indent"/>,
    /// without a trailing line ending.
    /// </summary>
    public string FormatResource(ResourceDecl r, string indent)
    {
        var sb = new StringBuilder();
        sb.Append(indent).Append(FormatResourceHeader(r)).Append(_newLine);
        string inner = indent + _indentUnit;

        switch (r.Kind)
        {
            case ResourceKind.Dialog:    WriteDialog(sb, r.Dialog, inner);       break;
            case ResourceKind.Menu:      WriteMenu(sb, r.Menu, inner);           break;
            case ResourceKind.StatusBar: WriteStatusBar(sb, r.StatusBar, inner); break;
            case ResourceKind.Strings:   WriteStrings(sb, r.Strings, inner);     break;
        }

        sb.Append(indent).Append('}');
        return sb.ToString();
    }

    /// <summary>
    /// Formats a menu entry (item, separator or a submenu with its children) at
    /// <paramref name="indent"/>, without a trailing line ending.
    /// </summary>
    public string FormatMenuEntry(MenuItemDecl item, string indent)
    {
        var sb = new StringBuilder();
        WriteMenuItem(sb, item, indent);
        sb.Length -= _newLine.Length;
        return sb.ToString();
    }

    /// <summary>
    /// Formats a status range with its items at <paramref name="indent"/>, without a trailing line ending.
    /// </summary>
    public string FormatStatusRange(StatusRangeDecl range, string indent)
    {
        var sb = new StringBuilder();
        sb.Append(indent).Append(FormatStatusRangeHeader(range)).Append(_newLine);
        foreach (var item in range.Items)
            sb.Append(indent).Append(_indentUnit).Append(FormatStatusItem(item)).Append(_newLine);
        sb.Append(indent).Append('}');
        return sb.ToString();
    }

    // ── Dialog ────────────────────────────────────────────────────────────

    private void WriteDialog(StringBuilder sb, DialogBody? d, string indent)
    {
        if (d == null) return;

        var fields = FormatDialogFields(d);
        foreach (var (_, text) in fields)
            sb.Append(indent).Append(text).Append(_newLine);

        // Blank line between header fields and controls when both exist.
        if (d.Controls.Count > 0 && fields.Count > 0)
            sb.Append(_newLine);

        foreach (var ctrl in d.Controls)
            sb.Append(indent).Append(FormatControl(ctrl)).Append(_newLine);
    }

    /// <summary>
    /// Canonical header field statements of a dialog body in canonical order
    /// (bounds, title, palette, help, options), each with its field name.
    /// </summary>
    public static List<(string Name, string Text)> FormatDialogFields(DialogBody d)
    {
        var fields = new List<(string, string)>();
        if (d.Bounds != null)  fields.Add(("bounds",  "bounds " + FormatBounds(d.Bounds) + ";"));
        if (d.Title != null)   fields.Add(("title",   "title " + QuoteString(d.Title) + ";"));
        if (d.Palette != null) fields.Add(("palette", "palette " + d.Palette + ";"));
        if (d.Help != null)    fields.Add(("help",    "help " + d.Help + ";"));
        if (d.Options != null) fields.Add(("options", "options " + d.Options.Value + ";"));
        return fields;
    }

    /// <summary>Canonical <c>bounds (…);</c> field statement, or null when <paramref name="bounds"/> is null.</summary>
    public static string? FormatBoundsField(BoundsNode? bounds)
        => bounds == null ? null : "bounds " + FormatBounds(bounds) + ";";

    /// <summary>The source keyword of a control kind.</summary>
    public static string ControlKeyword(ControlKind kind) => kind switch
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
        _                      => "static",
    };

    /// <summary>Canonical single-line text of a control statement, including the closing <c>;</c>.</summary>
    public static string FormatControl(ControlDecl ctrl)
    {
        var sb = new StringBuilder();
        sb.Append(ControlKeyword(ctrl.Kind));
        if (ctrl.HasTitle)
            sb.Append(' ').Append(QuoteString(ctrl.Title));
        foreach (var (_, text) in FormatControlAttributes(ctrl))
            sb.Append(' ').Append(text);
        sb.Append(';');
        return sb.ToString();
    }

    /// <summary>
    /// Canonical attributes of a control in canonical order, each with its name
    /// (the name matches <see cref="AttributeSyntax.Name"/> of parsed attributes).
    /// </summary>
    public static List<(string Name, string Text)> FormatControlAttributes(ControlDecl ctrl)
    {
        var a = new List<(string, string)>();

        if (ctrl.Bounds != null)
            a.Add(("bounds", "bounds=" + FormatBounds(ctrl.Bounds)));
        if (!string.IsNullOrEmpty(ctrl.Command))
            a.Add(("command", "command=" + ctrl.Command));
        if (ctrl.IsDefault)
            a.Add(("default", "default"));
        if (ctrl.Validator != null)
            a.Add(("validator", FormatValidator(ctrl.Validator)));
        if (ctrl.Items != null && ctrl.Items.Count > 0)
            a.Add(("items", "items=" + FormatItems(ctrl.Items)));

        if (!string.IsNullOrEmpty(ctrl.Id))      a.Add(("id", "id=" + ctrl.Id));
        if (!string.IsNullOrEmpty(ctrl.Link))    a.Add(("link", "link=" + ctrl.Link));
        if (!string.IsNullOrEmpty(ctrl.HScroll)) a.Add(("hscroll", "hscroll=" + ctrl.HScroll));
        if (!string.IsNullOrEmpty(ctrl.VScroll)) a.Add(("vscroll", "vscroll=" + ctrl.VScroll));
        if (ctrl.Columns.HasValue)   a.Add(("columns", "columns=" + ctrl.Columns.Value));
        if (ctrl.MaxLen.HasValue)    a.Add(("maxlen", "maxlen=" + ctrl.MaxLen.Value));
        if (ctrl.Range != null)      a.Add(("range", $"range=({ctrl.Range.Min}, {ctrl.Range.Max})"));
        if (ctrl.Value.HasValue)     a.Add(("value", "value=" + ctrl.Value.Value));
        if (ctrl.BufSize.HasValue)   a.Add(("bufsize", "bufsize=" + ctrl.BufSize.Value));
        if (ctrl.States != null)     a.Add(("states", "states=" + QuoteString(ctrl.States)));
        if (ctrl.SelRange.HasValue)  a.Add(("selrange", "selrange=" + ctrl.SelRange.Value));
        if (ctrl.Flags.HasValue)     a.Add(("flags", "flags=" + ctrl.Flags.Value));
        if (!string.IsNullOrEmpty(ctrl.Help)) a.Add(("help", "help=" + ctrl.Help));
        if (ctrl.Options.HasValue)   a.Add(("options", "options=" + ctrl.Options.Value));
        if (ctrl.EventMask.HasValue) a.Add(("eventmask", "eventmask=" + ctrl.EventMask.Value));
        if (ctrl.GrowMode.HasValue)  a.Add(("growmode", "growmode=" + ctrl.GrowMode.Value));
        if (ctrl.DragMode.HasValue)  a.Add(("dragmode", "dragmode=" + ctrl.DragMode.Value));
        if (ctrl.Disabled)           a.Add(("disabled", "disabled"));

        return a;
    }

    private static string FormatItems(List<string> items)
    {
        var sb = new StringBuilder("(");
        for (int i = 0; i < items.Count; i++)
        {
            if (i > 0) sb.Append(", ");
            sb.Append(QuoteString(items[i]));
        }
        return sb.Append(')').ToString();
    }

    private static string FormatValidator(ValidatorNode v)
    {
        return v switch
        {
            FilterValidatorNode f  => $"validator=filter({QuoteString(f.ValidChars)})",
            RangeValidatorNode  r  => $"validator=range({r.Min}, {r.Max})",
            PictureValidatorNode p => $"validator=picture({QuoteString(p.Pic)})",
            _                      => string.Empty,
        };
    }

    // ── Menu ──────────────────────────────────────────────────────────────

    private void WriteMenu(StringBuilder sb, MenuBody? m, string indent)
    {
        if (m == null) return;

        if (m.Bounds != null)
            sb.Append(indent).Append(FormatBoundsField(m.Bounds)).Append(_newLine);

        if (m.Items.Count > 0 && m.Bounds != null)
            sb.Append(_newLine);

        foreach (var item in m.Items)
            WriteMenuItem(sb, item, indent);
    }

    private void WriteMenuItem(StringBuilder sb, MenuItemDecl item, string indent)
    {
        switch (item.Kind)
        {
            case MenuItemKind.Separator:
            case MenuItemKind.Item:
                sb.Append(indent).Append(FormatMenuItem(item)).Append(_newLine);
                break;

            case MenuItemKind.Submenu:
                sb.Append(indent).Append(FormatSubmenuHeader(item)).Append(_newLine);
                foreach (var child in item.Children)
                    WriteMenuItem(sb, child, indent + _indentUnit);
                sb.Append(indent).Append('}').Append(_newLine);
                break;
        }
    }

    /// <summary>Canonical text of a menu item or separator statement.</summary>
    public static string FormatMenuItem(MenuItemDecl item)
    {
        if (item.Kind == MenuItemKind.Separator) return "separator;";
        var sb = new StringBuilder("item ").Append(QuoteString(item.Title));
        foreach (var (_, text) in FormatMenuItemAttributes(item))
            sb.Append(' ').Append(text);
        return sb.Append(';').ToString();
    }

    /// <summary>Canonical attributes (<c>command</c>, <c>key</c>) of a menu item.</summary>
    public static List<(string Name, string Text)> FormatMenuItemAttributes(MenuItemDecl item)
        => FormatCommandKey(item.Command, item.Key);

    /// <summary>Canonical header of a submenu: <c>submenu "Title" {</c>.</summary>
    public static string FormatSubmenuHeader(MenuItemDecl item)
        => "submenu " + QuoteString(item.Title) + " {";

    // ── StatusBar ─────────────────────────────────────────────────────────

    private void WriteStatusBar(StringBuilder sb, StatusBarBody? s, string indent)
    {
        if (s == null) return;

        if (s.Bounds != null)
            sb.Append(indent).Append(FormatBoundsField(s.Bounds)).Append(_newLine);

        if (s.Ranges.Count > 0 && s.Bounds != null)
            sb.Append(_newLine);

        foreach (var range in s.Ranges)
            sb.Append(FormatStatusRange(range, indent)).Append(_newLine);
    }

    /// <summary>Canonical header of a status range: <c>range MIN MAX {</c>.</summary>
    public static string FormatStatusRangeHeader(StatusRangeDecl range)
        => "range " + range.Min + " " + range.Max + " {";

    /// <summary>Canonical text of a status item statement.</summary>
    public static string FormatStatusItem(StatusItemDecl item)
    {
        var sb = new StringBuilder("item ").Append(QuoteString(item.Text));
        foreach (var (_, text) in FormatStatusItemAttributes(item))
            sb.Append(' ').Append(text);
        return sb.Append(';').ToString();
    }

    /// <summary>Canonical attributes (<c>command</c>, <c>key</c>) of a status item.</summary>
    public static List<(string Name, string Text)> FormatStatusItemAttributes(StatusItemDecl item)
        => FormatCommandKey(item.Command, item.Key);

    private static List<(string, string)> FormatCommandKey(string? command, string? key)
    {
        var a = new List<(string, string)>();
        if (!string.IsNullOrEmpty(command)) a.Add(("command", "command=" + command));
        if (!string.IsNullOrEmpty(key))     a.Add(("key", "key=" + QuoteString(key)));
        return a;
    }

    // ── Strings ───────────────────────────────────────────────────────────

    private void WriteStrings(StringBuilder sb, StringsBody? s, string indent)
    {
        if (s == null) return;

        foreach (var entry in s.Entries)
            sb.Append(indent).Append(FormatStringEntry(entry)).Append(_newLine);
    }

    /// <summary>Canonical text of a string table entry: <c>Key = "value";</c>.</summary>
    public static string FormatStringEntry(StringEntryDecl entry)
        => (IsIdentifier(entry.Key) ? entry.Key : QuoteString(entry.Key))
           + " = " + QuoteString(entry.Value) + ";";

    // ── Top level ─────────────────────────────────────────────────────────

    /// <summary>Canonical text of a const directive: <c>const NAME = VALUE;</c>.</summary>
    public static string FormatConst(ConstDirective c)
        => "const " + c.Name + " = " + c.Value + ";";

    /// <summary>Canonical header of a resource: <c>resource KIND "key" {</c>.</summary>
    public static string FormatResourceHeader(ResourceDecl r)
    {
        string kindStr = r.Kind switch
        {
            ResourceKind.Dialog    => "dialog",
            ResourceKind.Menu      => "menu",
            ResourceKind.StatusBar => "statusbar",
            ResourceKind.Strings   => "strings",
            _                      => "dialog",
        };
        return "resource " + kindStr + " " + QuoteString(r.Key) + " {";
    }

    // ── Helpers ───────────────────────────────────────────────────────────

    /// <summary>Canonical <c>(X1, Y1, X2, Y2)</c> text.</summary>
    public static string FormatBounds(BoundsNode b)
        => $"({b.X1}, {b.Y1}, {b.X2}, {b.Y2})";

    /// <summary>
    /// Wraps <paramref name="s"/> in double quotes and escapes special characters.
    /// </summary>
    public static string QuoteString(string? s)
    {
        if (s == null) return "\"\"";
        var sb = new StringBuilder(s.Length + 2);
        sb.Append('"');
        foreach (char c in s)
        {
            switch (c)
            {
                case '"':  sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n");  break;
                case '\r': sb.Append("\\r");  break;
                case '\t': sb.Append("\\t");  break;
                default:   sb.Append(c);      break;
            }
        }
        sb.Append('"');
        return sb.ToString();
    }

    /// <summary>True when <paramref name="s"/> can be written as an unquoted identifier.</summary>
    public static bool IsIdentifier(string s)
    {
        if (string.IsNullOrEmpty(s)) return false;
        if (s[0] != '_' && !char.IsLetter(s[0])) return false;
        for (int i = 1; i < s.Length; i++)
            if (s[i] != '_' && !char.IsLetterOrDigit(s[i]))
                return false;
        return true;
    }
}
