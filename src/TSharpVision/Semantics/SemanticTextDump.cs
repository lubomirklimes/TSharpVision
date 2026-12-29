using System.Globalization;
using System.Text;

namespace TSharpVision.Semantics;

/// <summary>
/// Deterministic text form of a snapshot for golden tests and diagnostics. Ids are renumbered in paint order (#1, #2,
/// …) so a dump does not depend on how many views a table has seen. Masked values never appear: a masked node prints
/// <c>&lt;masked&gt;</c> and has no value in the snapshot to print anyway. The caret, the selection and the overflow
/// arrows of a node with <see cref="SemanticContent.Secret"/>, and the current row and scroll position of a list that
/// belongs to one, are in the snapshot, because the renderer paints them, but they tell about the secret and are not
/// printed.
/// </summary>
internal static class SemanticTextDump
{
    public static string Format(SemanticSnapshot snapshot, bool includeVisible = true)
    {
        var sb = new StringBuilder();
        var local = new Dictionary<SemanticId, int>();
        ReadOnlySpan<SemanticNode> nodes = snapshot.Nodes;
        for (int i = 0; i < nodes.Length; i++) local[nodes[i].Id] = i + 1;
        sb.Append(CultureInfo.InvariantCulture, $"snapshot {snapshot.Columns}x{snapshot.Rows} nodes={nodes.Length}\n");
        for (int i = 0; i < nodes.Length; i++)
        {
            ref readonly SemanticNode n = ref nodes[i];
            sb.Append(' ', n.Depth * 2);
            sb.Append(CultureInfo.InvariantCulture, $"#{i + 1} {n.Role} ({n.TypeName}) [{n.Bounds}] {n.Treatment}");
            AppendState(sb, n.State);
            if (includeVisible)
            {
                sb.Append(CultureInfo.InvariantCulture, $" vis={snapshot.VisibleArea(n)}");
                ReadOnlySpan<CellRect> shadow = snapshot.ShadowOf(n);
                if (!shadow.IsEmpty)
                {
                    long area = 0;
                    foreach (CellRect r in shadow) area += r.Area;
                    sb.Append(CultureInfo.InvariantCulture, $" shadow={area}");
                }
            }
            AppendContent(sb, n, local);
            sb.Append('\n');
            bool secret = n.Content is { Secret: true };
            foreach (SemanticPart p in snapshot.PartsOf(n))
            {
                if (secret && (p.Role is SemanticRole.ScrollBack or SemanticRole.ScrollForward || n.Role == SemanticRole.ScrollBar)) continue;
                sb.Append(' ', n.Depth * 2 + 4);
                sb.Append(CultureInfo.InvariantCulture, $"- {p.Role} [{p.Bounds}] {p.Treatment}");
                if (p.Index >= 0 && !secret) sb.Append(CultureInfo.InvariantCulture, $" i={p.Index}");
                AppendState(sb, secret ? p.State & ~(SemanticState.Current | SemanticState.Focused | SemanticState.Selected) : p.State);
                if (p.Text != null) sb.Append(" \"").Append(Escape(p.Text)).Append('"');
                if (p.HotkeyOffset >= 0) sb.Append(CultureInfo.InvariantCulture, $" hk={p.HotkeyOffset}+{p.HotkeyLength}");
                if (p.Detail != null) sb.Append(" detail=\"").Append(Escape(p.Detail)).Append('"');
                if (p.Command != 0) sb.Append(CultureInfo.InvariantCulture, $" cmd={p.Command}");
                if (p.Value != 0) sb.Append(CultureInfo.InvariantCulture, $" v={p.Value}");
                sb.Append('\n');
            }
        }
        return sb.ToString();
    }

    private static void AppendState(StringBuilder sb, SemanticState state)
    {
        if (state == SemanticState.None) return;
        sb.Append(" {");
        bool first = true;
        foreach (SemanticState flag in Enum.GetValues<SemanticState>())
        {
            if (flag == SemanticState.None || (state & flag) == 0) continue;
            if (!first) sb.Append(',');
            sb.Append(flag);
            first = false;
        }
        sb.Append('}');
    }

    private static void AppendContent(StringBuilder sb, in SemanticNode n, Dictionary<SemanticId, int> local)
    {
        SemanticContent? c = n.Content;
        bool masked = c is { Secret: true };
        if (masked || (n.State & SemanticState.Masked) != 0) sb.Append(" value=<masked>");
        if (c == null) return;
        if (c.Text != null) sb.Append(" \"").Append(Escape(c.Text)).Append('"');
        if (c.HotkeyOffset >= 0) sb.Append(CultureInfo.InvariantCulture, $" hk={c.HotkeyOffset}+{c.HotkeyLength}");
        if (c.Value != null) sb.Append(" value=\"").Append(Escape(c.Value)).Append('"');
        if (c.Command != 0) sb.Append(CultureInfo.InvariantCulture, $" cmd={c.Command}");
        if (!masked && c.CaretColumn >= 0) sb.Append(CultureInfo.InvariantCulture, $" caret={c.CaretColumn}");
        if (!masked && c.SelectionEnd > c.SelectionStart) sb.Append(CultureInfo.InvariantCulture, $" sel={c.SelectionStart}..{c.SelectionEnd}");
        if (!masked && n.Role == SemanticRole.ScrollBar)
            sb.Append(CultureInfo.InvariantCulture, $" value={c.RangeValue} range={c.RangeMin}..{c.RangeMax} page={c.PageStep}");
        if (!masked && n.Role is SemanticRole.ListBox or SemanticRole.CheckBoxGroup or SemanticRole.RadioGroup or SemanticRole.MultiCheckGroup)
            sb.Append(CultureInfo.InvariantCulture, $" items={c.ItemCount} current={c.CurrentItem}");
        if (!masked && n.Role == SemanticRole.ListBox) sb.Append(CultureInfo.InvariantCulture, $" top={c.TopItem}");
        if (n.Role is SemanticRole.CheckBoxGroup or SemanticRole.RadioGroup or SemanticRole.MultiCheckGroup)
            sb.Append(CultureInfo.InvariantCulture, $" value={c.RangeValue}");
        if (c.Number != 0) sb.Append(CultureInfo.InvariantCulture, $" n={c.Number}");
        if (!c.Link.IsNone)
            sb.Append(local.TryGetValue(c.Link, out int target) ? $" link=#{target}" : " link=<not shown>");
    }

    private static string Escape(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char ch in s)
        {
            if (ch == '"' || ch == '\\') sb.Append('\\').Append(ch);
            else if (ch < ' ') sb.Append(CultureInfo.InvariantCulture, $"\\x{(int)ch:X2}");
            else sb.Append(ch);
        }
        return sb.ToString();
    }
}
