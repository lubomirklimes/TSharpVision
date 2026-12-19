using System.Text;
using TSharpVision.DialogDesigner.Model;
using TSharpVision.ResourceCompiler;

namespace TSharpVision.DialogDesigner.Document;

/// <summary>Line ending, indentation and byte-order mark of a <c>.trc</c> file.</summary>
public sealed class TrcTextStyle
{
    /// <summary>Line ending used for new lines.</summary>
    public string NewLine { get; init; } = "\r\n";

    /// <summary>One level of indentation used for new statements.</summary>
    public string IndentUnit { get; init; } = "  ";

    /// <summary>The file starts with a UTF-8 byte-order mark.</summary>
    public bool HasBom { get; init; }

    /// <summary>The style of a new file.</summary>
    public static TrcTextStyle Default { get; } = new();

    /// <summary>Detects the style of <paramref name="text"/> (decoded, without the BOM).</summary>
    public static TrcTextStyle Detect(string text, bool hasBom)
    {
        string newLine = "\r\n";
        int nl = text.IndexOf('\n');
        if (nl >= 0)
            newLine = nl > 0 && text[nl - 1] == '\r' ? "\r\n" : "\n";

        string indent = "  ";
        int pos = 0;
        while (pos < text.Length)
        {
            int lineEnd = text.IndexOf('\n', pos);
            if (lineEnd < 0) lineEnd = text.Length;
            int i = pos;
            while (i < lineEnd && (text[i] == ' ' || text[i] == '\t')) i++;
            if (i > pos && i < lineEnd && text[i] != '\r')
            {
                indent = text.Substring(pos, i - pos);
                break;
            }
            pos = lineEnd + 1;
        }

        return new TrcTextStyle { NewLine = newLine, IndentUnit = indent, HasBom = hasBom };
    }
}

/// <summary>
/// The model cannot be written back without losing source text (for example a changed
/// statement that contains a comment). The file is not written.
/// </summary>
public sealed class TrcWriteException : Exception
{
    public TrcWriteException(string message) : base(message) { }
}

/// <summary>
/// Writes a <see cref="DesignDocument"/> back into the <c>.trc</c> text it was read from,
/// changing only the statements and attributes whose meaning changed.
/// <para>
/// Unchanged statements are copied byte for byte with their comments and spacing.
/// A changed title or attribute is replaced in place; removed statements take their
/// leading comments with them (a comment block separated by a blank line stays);
/// new statements are written in canonical form with the file's indentation and line
/// ending. When a change cannot be applied without dropping a comment inside the
/// statement, <see cref="TrcWriteException"/> is thrown instead of rewriting the text.
/// </para>
/// </summary>
public sealed class TrcSourceWriter
{
    private readonly string _src;
    private readonly SourceMap _map;
    private readonly TrcTextStyle _style;
    private readonly AstFormatter _formatter;
    private readonly HashSet<object> _used = new(ReferenceEqualityComparer.Instance);

    private TrcSourceWriter(string source, SourceMap map, TrcTextStyle style)
    {
        _src = source;
        _map = map;
        _style = style;
        _formatter = new AstFormatter(style.IndentUnit, style.NewLine);
    }

    /// <summary>
    /// Produces the new source text for <paramref name="doc"/>. <paramref name="source"/>
    /// and <paramref name="ast"/> are the text and tree the elements' origins refer to.
    /// </summary>
    public static string Write(string source, TrcFile ast, SourceMap map, DesignDocument doc, TrcTextStyle style)
    {
        var w = new TrcSourceWriter(source ?? string.Empty, map ?? new SourceMap(), style ?? TrcTextStyle.Default);
        return w.WriteFile(ast ?? new TrcFile(), doc);
    }

    /// <summary>Canonical text of a document that has no source yet.</summary>
    public static string WriteNew(DesignDocument doc, TrcTextStyle style)
        => Write(string.Empty, new TrcFile(), new SourceMap(), doc, style);

    // ── Containers ────────────────────────────────────────────────────────

    /// <summary>One statement of the new text: an original statement (patched) or a new one.</summary>
    private sealed class Piece
    {
        public int OrigIndex = -1;
        public Func<string> Patched;              // original statement text with changes applied
        public Func<string, string> Render;       // new statement: indent → text (first line unindented)
        public bool BlankLineBefore;              // new top-level resources are separated by a blank line
    }

    private readonly record struct Span(int Start, int End);

    private string WriteContainer(int regionStart, int regionEnd, IReadOnlyList<Span> orig,
                                  List<Piece> target, string closingIndent, bool topLevel)
    {
        bool unchangedOrder = target.Count == orig.Count;
        for (int i = 0; unchangedOrder && i < target.Count; i++)
            unchangedOrder = target[i].OrigIndex == i;

        var sb = new StringBuilder();
        if (unchangedOrder)
        {
            int pos = regionStart;
            for (int i = 0; i < orig.Count; i++)
            {
                sb.Append(_src, pos, orig[i].Start - pos);
                sb.Append(target[i].Patched());
                pos = orig[i].End;
            }
            sb.Append(_src, pos, regionEnd - pos);
            return sb.ToString();
        }

        string childIndent = orig.Count > 0
            ? LineIndent(orig[0].Start) ?? closingIndent + _style.IndentUnit
            : topLevel ? string.Empty : closingIndent + _style.IndentUnit;

        // Split the text around the original statements into chunks.
        int n = orig.Count;
        var detached = new string[n];
        var attached = new string[n];
        var trailing = new string[n];
        string head, tail;

        if (n == 0)
        {
            string gap = _src.Substring(regionStart, regionEnd - regionStart);
            int nl = gap.IndexOf('\n');
            if (topLevel)
            {
                head = gap;
                tail = string.Empty;
            }
            else if (nl >= 0)
            {
                int cut = nl > 0 && gap[nl - 1] == '\r' ? nl - 1 : nl;
                head = gap[..cut];
                tail = gap[cut..];
            }
            else
            {
                head = string.Empty;
                tail = target.Count > 0 ? _style.NewLine + closingIndent : gap;
            }
        }
        else
        {
            string gap0 = _src.Substring(regionStart, orig[0].Start - regionStart);
            string lead0;
            if (topLevel) { head = string.Empty; lead0 = gap0; }
            else SplitAtLineEnd(gap0, out head, out lead0);
            SplitLeading(lead0, out detached[0], out attached[0]);

            for (int i = 1; i < n; i++)
            {
                string gap = _src.Substring(orig[i - 1].End, orig[i].Start - orig[i - 1].End);
                SplitAtLineEnd(gap, out trailing[i - 1], out string lead);
                SplitLeading(lead, out detached[i], out attached[i]);
            }

            string last = _src.Substring(orig[n - 1].End, regionEnd - orig[n - 1].End);
            SplitAtLineEnd(last, out trailing[n - 1], out tail);
        }

        sb.Append(head);
        var keptIndexes = new HashSet<int>(target.Where(p => p.OrigIndex >= 0).Select(p => p.OrigIndex));

        // Comment blocks of removed statements that are separated from them by a blank line stay in place.
        var preservedBefore = new Dictionary<int, StringBuilder>();
        string pendingDetached = null;
        for (int i = 0; i < n; i++)
        {
            if (keptIndexes.Contains(i))
            {
                if (pendingDetached != null)
                {
                    preservedBefore[i] = new StringBuilder(pendingDetached);
                    pendingDetached = null;
                }
                continue;
            }
            if (HasComment(detached[i]))
                pendingDetached = (pendingDetached ?? string.Empty) + TrimTrailingNewLine(detached[i]);
        }

        foreach (var piece in target)
        {
            if (piece.OrigIndex >= 0)
            {
                int i = piece.OrigIndex;
                if (preservedBefore.TryGetValue(i, out var keep))
                    AppendOnNewLine(sb, keep.ToString(), topLevel);
                string chunk = detached[i] + attached[i];
                if (topLevel && sb.Length == 0)
                    chunk = chunk.TrimStart('\r', '\n');
                else if (sb.Length > 0 && !StartsWithNewLine(chunk) && !EndsWithNewLine(sb))
                    chunk = _style.NewLine + (topLevel ? _style.NewLine : string.Empty) + chunk.TrimStart(' ', '\t');
                sb.Append(chunk).Append(piece.Patched()).Append(trailing[i]);
            }
            else
            {
                string text = piece.Render(childIndent);
                if (topLevel && (sb.Length == 0 || EndsWithNewLine(sb)))
                {
                    if (sb.Length > 0 && piece.BlankLineBefore && !EndsWithBlankLine(sb))
                        sb.Append(_style.NewLine);
                    sb.Append(childIndent).Append(text);
                }
                else
                {
                    sb.Append(_style.NewLine);
                    if (piece.BlankLineBefore) sb.Append(_style.NewLine);
                    sb.Append(childIndent).Append(text);
                }
            }
        }

        if (pendingDetached != null)
            AppendOnNewLine(sb, pendingDetached, topLevel);

        if (topLevel && n == 0 && target.Count > 0)
            sb.Append(_style.NewLine);
        sb.Append(tail);
        return sb.ToString();
    }

    private void AppendOnNewLine(StringBuilder sb, string text, bool topLevel)
    {
        if (sb.Length > 0 && !StartsWithNewLine(text) && !EndsWithNewLine(sb))
            sb.Append(_style.NewLine);
        if (topLevel && sb.Length == 0 && StartsWithNewLine(text))
            text = text.TrimStart('\r', '\n');
        sb.Append(text);
    }

    /// <summary>Splits a gap into the rest of the previous line and the text from its line ending on.</summary>
    private static void SplitAtLineEnd(string gap, out string sameLine, out string rest)
    {
        int nl = gap.IndexOf('\n');
        if (nl < 0) { sameLine = string.Empty; rest = gap; return; }
        int cut = nl > 0 && gap[nl - 1] == '\r' ? nl - 1 : nl;
        sameLine = gap[..cut];
        rest = gap[cut..];
    }

    /// <summary>
    /// Splits the text before a statement at its last blank line: what precedes the blank line
    /// is "detached" (a section comment), the rest belongs to the statement.
    /// </summary>
    private static void SplitLeading(string lead, out string detached, out string attached)
    {
        int lastBlankEnd = -1;
        int lineStart = 0;
        for (int i = 0; i < lead.Length; i++)
        {
            if (lead[i] != '\n') continue;
            // The line [lineStart, i) ends here; it is blank when it holds only whitespace.
            bool blank = true;
            for (int j = lineStart; j < i; j++)
                if (lead[j] != ' ' && lead[j] != '\t' && lead[j] != '\r') { blank = false; break; }
            if (blank && lineStart > 0) lastBlankEnd = i > 0 && lead[i - 1] == '\r' ? i - 1 : i;
            lineStart = i + 1;
        }
        if (lastBlankEnd < 0) { detached = string.Empty; attached = lead; return; }
        detached = lead[..lastBlankEnd];
        attached = lead[lastBlankEnd..];
    }

    private static string TrimTrailingNewLine(string s)
    {
        if (s.EndsWith("\r\n", StringComparison.Ordinal)) return s[..^2];
        if (s.EndsWith('\n')) return s[..^1];
        return s;
    }

    private static bool StartsWithNewLine(string s) => s.Length > 0 && (s[0] == '\n' || s[0] == '\r');
    private static bool EndsWithNewLine(StringBuilder sb) => sb.Length > 0 && sb[^1] == '\n';
    private static bool EndsWithBlankLine(StringBuilder sb)
    {
        int i = sb.Length - 1;
        if (i < 0 || sb[i] != '\n') return false;
        i--;
        if (i >= 0 && sb[i] == '\r') i--;
        while (i >= 0 && (sb[i] == ' ' || sb[i] == '\t')) i--;
        return i < 0 || sb[i] == '\n';
    }

    /// <summary>Whitespace before <paramref name="pos"/> on its line, or null when other text precedes it.</summary>
    private string LineIndent(int pos)
    {
        int i = pos;
        while (i > 0 && (_src[i - 1] == ' ' || _src[i - 1] == '\t')) i--;
        if (i > 0 && _src[i - 1] != '\n') return null;
        return _src.Substring(i, pos - i);
    }

    /// <summary>True when the text holds a comment (outside string literals).</summary>
    private static bool HasComment(string text) => ContainsComment(text, 0, text.Length);

    private static bool ContainsComment(string s, int start, int end)
    {
        bool inString = false;
        for (int i = start; i < end; i++)
        {
            char c = s[i];
            if (inString)
            {
                if (c == '\\') i++;
                else if (c == '"') inString = false;
                continue;
            }
            if (c == '"') inString = true;
            else if (c == '/' && i + 1 < end && (s[i + 1] == '/' || s[i + 1] == '*')) return true;
        }
        return false;
    }

    private static string NewPieceText(string text, string indent)
        => text.StartsWith(indent, StringComparison.Ordinal) ? text[indent.Length..] : text.TrimStart(' ', '\t');

    // ── File ──────────────────────────────────────────────────────────────

    private string WriteFile(TrcFile ast, DesignDocument doc)
    {
        var origNodes = new List<(object Node, Span Span)>();
        foreach (var c in ast.Consts)    if (c.Syntax != null) origNodes.Add((c, new Span(c.Syntax.Start, c.Syntax.End)));
        foreach (var r in ast.Resources) if (r.Syntax != null) origNodes.Add((r, new Span(r.Syntax.Start, r.Syntax.End)));
        origNodes.Sort((a, b) => a.Span.Start.CompareTo(b.Span.Start));
        var index = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < origNodes.Count; i++) index[origNodes[i].Node] = i;

        var target = new List<Piece>();
        foreach (var r in doc.Resources)
        {
            var node = Claim<ResourceDecl>(r.Origin, index);
            if (node != null)
                target.Add(new Piece { OrigIndex = index[node], Patched = () => PatchResource(node, r) });
            else
                target.Add(new Piece
                {
                    BlankLineBefore = true,
                    Render = indent => NewPieceText(_formatter.FormatResource(TrcModelMapper.ToResource(r), indent), indent),
                });
        }

        int lastConst = -1;
        foreach (var c in doc.Constants)
        {
            var node = Claim<ConstDirective>(c.Origin, index);
            Piece piece;
            int at;
            if (node != null)
            {
                var cc = c;
                piece = new Piece { OrigIndex = index[node], Patched = () => PatchConst(node, cc) };
                at = target.FindIndex(p => p.OrigIndex >= 0 && origNodes[p.OrigIndex].Span.Start > node.Syntax.Start
                                           && origNodes[p.OrigIndex].Node is ResourceDecl);
                if (at < 0) at = target.Count;
            }
            else
            {
                var cc = c;
                piece = new Piece { Render = _ => AstFormatter.FormatConst(TrcModelMapper.ToConst(cc)) };
                at = lastConst + 1;
            }
            at = Math.Max(at, lastConst + 1);
            target.Insert(at, piece);
            lastConst = at;
        }

        return WriteContainer(0, _src.Length, origNodes.Select(o => o.Span).ToList(), target, string.Empty, topLevel: true);
    }

    /// <summary>
    /// The original node of <paramref name="origin"/> when it belongs to this container and was not
    /// claimed yet (a copied element shares its origin; only the first one keeps the source text).
    /// </summary>
    private T Claim<T>(SourceRef origin, Dictionary<object, int> container) where T : class
    {
        var node = _map.Get<T>(origin);
        if (node == null || !container.ContainsKey(node) || !_used.Add(node)) return null;
        return node;
    }

    private string Original(StatementSyntax s) => _src.Substring(s.Start, s.End - s.Start);

    private string ReplaceWhole(StatementSyntax s, string canonical, string what)
    {
        if (ContainsComment(_src, s.Start, s.End))
            throw new TrcWriteException(
                $"The changed {what} at offset {s.Start} contains a comment inside the statement; " +
                "move the comment out of the statement or edit the source by hand.");
        return canonical;
    }

    private string PatchConst(ConstDirective node, DesignConstItem c)
    {
        var want = TrcModelMapper.ToConst(c);
        string wantText = AstFormatter.FormatConst(want);
        if (AstFormatter.FormatConst(node) == wantText) return Original(node.Syntax);

        // Replace only the name and value tokens, so spacing and comments inside the
        // statement stay as they are (a rename or a new value touches nothing else).
        var syn = node.Syntax;
        var diagnostics = new List<Diagnostic>();
        var tokens = new Lexer(Original(syn), diagnostics).Tokenize();
        if (diagnostics.Count == 0 && tokens.Count >= 5
            && tokens[0].Kind == TokenKind.Identifier && tokens[0].Value == "const"
            && tokens[1].Kind == TokenKind.Identifier && tokens[2].Kind == TokenKind.Equals
            && tokens[3].Kind == TokenKind.Integer && tokens[4].Kind == TokenKind.Semicolon)
        {
            var e = new Edits();
            if (node.Name != want.Name)
                e.Replace(syn.Start + tokens[1].Offset, syn.Start + tokens[1].EndOffset, want.Name);
            if (node.Value != want.Value)
                e.Replace(syn.Start + tokens[3].Offset, syn.Start + tokens[3].EndOffset,
                          want.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return e.Apply(_src, syn.Start, syn.End);
        }
        return ReplaceWhole(syn, wantText, "constant");
    }

    // ── Edits inside one statement ────────────────────────────────────────

    private sealed class Edits
    {
        private readonly List<(int Pos, int Len, string Text)> _list = new();
        public void Replace(int start, int end, string text) => _list.Add((start, end - start, text));
        public void Insert(int pos, string text) => _list.Add((pos, 0, text));

        public string Apply(string src, int start, int end)
        {
            var sb = new StringBuilder();
            int pos = start;
            foreach (var (p, len, text) in _list.OrderBy(e => e.Pos).ThenBy(e => e.Len))
            {
                sb.Append(src, pos, p - pos).Append(text);
                pos = p + len;
            }
            sb.Append(src, pos, end - pos);
            return sb.ToString();
        }
    }

    /// <summary>
    /// Patches the title and <c>name=value</c> attributes of a single-line statement
    /// (control, menu item, status item). Attributes keep their order and spacing;
    /// removed ones disappear with the space before them; new ones are appended.
    /// </summary>
    private void PatchAttributes(Edits edits, StatementSyntax syn,
                                 List<(string Name, string Text)> before,
                                 List<(string Name, string Text)> after)
    {
        var oldText = before.ToDictionary(a => a.Name, a => a.Text, StringComparer.Ordinal);
        var newText = after.ToDictionary(a => a.Name, a => a.Text, StringComparer.Ordinal);
        int insertAt = syn.TitleEnd >= 0 ? syn.TitleEnd : -1;

        foreach (var attr in syn.Attributes)
        {
            insertAt = Math.Max(insertAt, attr.End);
            if (newText.TryGetValue(attr.Name, out string want))
            {
                if (!oldText.TryGetValue(attr.Name, out string had) || had != want)
                    edits.Replace(attr.Start, attr.End, want);
            }
            else
            {
                int from = attr.Start;
                while (from > syn.Start && (_src[from - 1] == ' ' || _src[from - 1] == '\t')) from--;
                edits.Replace(from, attr.End, string.Empty);
            }
        }

        var present = new HashSet<string>(syn.Attributes.Select(a => a.Name), StringComparer.Ordinal);
        if (insertAt < 0) insertAt = KeywordEnd(syn.Start);
        foreach (var (name, text) in after)
            if (!present.Contains(name))
                edits.Insert(insertAt, " " + text);
    }

    private int KeywordEnd(int start)
    {
        int i = start;
        while (i < _src.Length && (char.IsLetterOrDigit(_src[i]) || _src[i] == '_')) i++;
        return i;
    }

    private void PatchTitle(Edits edits, StatementSyntax syn, string want)
        => edits.Replace(syn.TitleStart, syn.TitleEnd, AstFormatter.QuoteString(want));

    // ── Dialog ────────────────────────────────────────────────────────────

    private string PatchResource(ResourceDecl node, DesignResource r)
    {
        var syn = node.Syntax;
        var newDecl = TrcModelMapper.ToResource(r);

        string header = _src.Substring(syn.Start, syn.BodyStart - syn.Start);
        if (node.Key != newDecl.Key)
        {
            var e = new Edits();
            PatchTitle(e, syn, newDecl.Key);
            header = e.Apply(_src, syn.Start, syn.BodyStart);
        }

        string closingIndent = LineIndent(syn.Start) ?? string.Empty;
        string body = r switch
        {
            DesignDialogData d      => WriteDialogBody(node, d, closingIndent),
            DesignMenuData m        => WriteMenuBody(node, m, closingIndent),
            DesignStatusBarData s   => WriteStatusBody(node, s, closingIndent),
            DesignStringTableData t => WriteStringsBody(node, t, closingIndent),
            _                       => _src.Substring(syn.BodyStart, syn.BodyEnd - syn.BodyStart),
        };
        return header + body + _src.Substring(syn.BodyEnd, syn.End - syn.BodyEnd);
    }

    /// <summary>
    /// Header fields (<c>bounds</c>, <c>title</c> …) of a block: kept ones in source order,
    /// new ones right after them. Returns the pieces; <paramref name="spans"/> gets the originals.
    /// </summary>
    private List<Piece> FieldPieces(List<FieldDecl> origFields, List<(string Name, string Text)> wanted,
                                    List<(object Node, Span Span)> spans, Func<FieldDecl, string> canonicalOf)
    {
        var pieces = new List<Piece>();
        var want = wanted.ToDictionary(f => f.Name, f => f.Text, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in origFields)
        {
            spans.Add((f, new Span(f.Syntax.Start, f.Syntax.End)));
            if (!want.TryGetValue(f.Name, out string text) || !seen.Add(f.Name)) continue;
            var field = f;
            var piece = new Piece
            {
                Patched = () => canonicalOf(field) == text ? Original(field.Syntax) : PatchField(field, text),
            };
            pieces.Add(piece);
            _fieldNodes[piece] = f;   // OrigIndex is set by ResolveFieldIndexes once all spans are known
        }
        foreach (var (name, text) in wanted)
            if (!seen.Contains(name))
            {
                var t = text;
                pieces.Add(new Piece { Render = _ => t });
            }
        return pieces;
    }

    private readonly Dictionary<Piece, FieldDecl> _fieldNodes = new();

    /// <summary>
    /// A changed header field (<c>help hcX;</c>, <c>options 5;</c> …): when the statement has
    /// one value, only that value is replaced; otherwise the whole field is rewritten.
    /// </summary>
    private string PatchField(FieldDecl field, string canonical)
    {
        var syn = field.Syntax;
        string prefix = field.Name + " ";
        if (syn.Attributes.Count == 1 && syn.Attributes[0].Name.Length == 0
            && canonical.StartsWith(prefix, StringComparison.Ordinal) && canonical.EndsWith(';')
            && !ContainsComment(_src, syn.Attributes[0].Start, syn.Attributes[0].End))
        {
            string value = canonical[prefix.Length..^1];
            var e = new Edits();
            e.Replace(syn.Attributes[0].Start, syn.Attributes[0].End, value);
            return e.Apply(_src, syn.Start, syn.End);
        }
        return ReplaceWhole(syn, canonical, "field");
    }

    private static List<(object Node, Span Span)> SortSpans(List<(object Node, Span Span)> spans)
    {
        spans.Sort((a, b) => a.Span.Start.CompareTo(b.Span.Start));
        return spans;
    }

    private List<Piece> ResolveFieldIndexes(List<Piece> pieces, Dictionary<object, int> index)
    {
        foreach (var p in pieces)
            if (_fieldNodes.TryGetValue(p, out var f)) p.OrigIndex = index[f];
        return pieces;
    }

    private static Dictionary<object, int> IndexOf(List<(object Node, Span Span)> spans)
    {
        var index = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < spans.Count; i++) index[spans[i].Node] = i;
        return index;
    }

    private string WriteDialogBody(ResourceDecl node, DesignDialogData d, string closingIndent)
    {
        var body = node.Dialog ?? new DialogBody();
        var newBody = TrcModelMapper.ToResource(d).Dialog;
        var spans = new List<(object Node, Span Span)>();

        var origCanonical = AstFormatter.FormatDialogFields(body).ToDictionary(f => f.Name, f => f.Text, StringComparer.Ordinal);
        var fields = FieldPieces(body.Fields, AstFormatter.FormatDialogFields(newBody), spans,
                                 f => origCanonical.TryGetValue(f.Name, out var t) ? t : null);
        foreach (var c in body.Controls)
            if (c.Syntax != null) spans.Add((c, new Span(c.Syntax.Start, c.Syntax.End)));
        SortSpans(spans);
        var index = IndexOf(spans);
        var target = ResolveFieldIndexes(fields, index);

        foreach (var ctrl in d.Controls)
        {
            var orig = Claim<ControlDecl>(ctrl.Origin, index);
            var model = ctrl;
            if (orig != null)
                target.Add(new Piece { OrigIndex = index[orig], Patched = () => PatchControl(orig, model) });
            else
                target.Add(new Piece { Render = _ => AstFormatter.FormatControl(TrcModelMapper.ToControl(model)) });
        }

        var syn = node.Syntax;
        return WriteContainer(syn.BodyStart, syn.BodyEnd, spans.Select(s => s.Span).ToList(), target, closingIndent, topLevel: false);
    }

    private string PatchControl(ControlDecl orig, DesignControlData model)
    {
        var want = TrcModelMapper.ToControl(model);
        string wantText = AstFormatter.FormatControl(want);
        if (AstFormatter.FormatControl(orig) == wantText) return Original(orig.Syntax);

        var syn = orig.Syntax;
        if (orig.Kind != want.Kind || orig.HasTitle != want.HasTitle)
            return ReplaceWhole(syn, wantText, "control");

        var e = new Edits();
        if (want.HasTitle && orig.Title != want.Title) PatchTitle(e, syn, want.Title);
        PatchAttributes(e, syn, AstFormatter.FormatControlAttributes(orig), AstFormatter.FormatControlAttributes(want));
        return e.Apply(_src, syn.Start, syn.End);
    }

    // ── Menu ──────────────────────────────────────────────────────────────

    private string WriteMenuBody(ResourceDecl node, DesignMenuData m, string closingIndent)
    {
        var body = node.Menu ?? new MenuBody();
        var spans = new List<(object Node, Span Span)>();
        var wanted = new List<(string, string)>();
        if (m.Bounds != null)
            wanted.Add(("bounds", AstFormatter.FormatBoundsField(TrcModelMapper.ToResource(m).Menu.Bounds)));
        var fields = FieldPieces(body.Fields, wanted, spans, f => AstFormatter.FormatBoundsField(body.Bounds));
        foreach (var item in body.Items)
            if (item.Syntax != null) spans.Add((item, new Span(item.Syntax.Start, item.Syntax.End)));
        SortSpans(spans);
        var index = IndexOf(spans);
        var target = ResolveFieldIndexes(fields, index);
        AddMenuEntryPieces(target, m.Items, index);

        var syn = node.Syntax;
        return WriteContainer(syn.BodyStart, syn.BodyEnd, spans.Select(s => s.Span).ToList(), target, closingIndent, topLevel: false);
    }

    private void AddMenuEntryPieces(List<Piece> target, List<DesignMenuEntry> entries, Dictionary<object, int> index)
    {
        foreach (var entry in entries)
        {
            var orig = Claim<MenuItemDecl>(entry.Origin, index);
            var model = entry;
            if (orig != null && KindOf(model) == orig.Kind)
                target.Add(new Piece { OrigIndex = index[orig], Patched = () => PatchMenuEntry(orig, model) });
            else
                target.Add(new Piece
                {
                    Render = indent => NewPieceText(_formatter.FormatMenuEntry(TrcModelMapper.ToMenuEntry(model), indent), indent),
                });
        }
    }

    private static MenuItemKind KindOf(DesignMenuEntry e) => e.Kind switch
    {
        DesignMenuEntryKind.Separator => MenuItemKind.Separator,
        DesignMenuEntryKind.Submenu   => MenuItemKind.Submenu,
        _                             => MenuItemKind.Item,
    };

    private string PatchMenuEntry(MenuItemDecl orig, DesignMenuEntry model)
    {
        var syn = orig.Syntax;
        var want = TrcModelMapper.ToMenuEntry(model);
        switch (orig.Kind)
        {
            case MenuItemKind.Separator:
                return Original(syn);

            case MenuItemKind.Item:
            {
                string wantText = AstFormatter.FormatMenuItem(want);
                if (AstFormatter.FormatMenuItem(orig) == wantText) return Original(syn);
                var e = new Edits();
                if (orig.Title != want.Title) PatchTitle(e, syn, want.Title);
                PatchAttributes(e, syn, AstFormatter.FormatMenuItemAttributes(orig), AstFormatter.FormatMenuItemAttributes(want));
                return e.Apply(_src, syn.Start, syn.End);
            }

            default:
            {
                string header = _src.Substring(syn.Start, syn.BodyStart - syn.Start);
                if (orig.Title != want.Title)
                {
                    var e = new Edits();
                    PatchTitle(e, syn, want.Title);
                    header = e.Apply(_src, syn.Start, syn.BodyStart);
                }
                var spans = orig.Children.Where(c => c.Syntax != null)
                                .Select(c => ((object)c, new Span(c.Syntax.Start, c.Syntax.End))).ToList();
                var index = IndexOf(spans);
                var target = new List<Piece>();
                AddMenuEntryPieces(target, model.Children, index);
                string body = WriteContainer(syn.BodyStart, syn.BodyEnd, spans.Select(s => s.Item2).ToList(),
                                             target, LineIndent(syn.Start) ?? string.Empty, topLevel: false);
                return header + body + _src.Substring(syn.BodyEnd, syn.End - syn.BodyEnd);
            }
        }
    }

    // ── Status line ───────────────────────────────────────────────────────

    private string WriteStatusBody(ResourceDecl node, DesignStatusBarData s, string closingIndent)
    {
        var body = node.StatusBar ?? new StatusBarBody();
        var spans = new List<(object Node, Span Span)>();
        var wanted = new List<(string, string)>();
        if (s.Bounds != null)
            wanted.Add(("bounds", AstFormatter.FormatBoundsField(TrcModelMapper.ToResource(s).StatusBar.Bounds)));
        var fields = FieldPieces(body.Fields, wanted, spans, f => AstFormatter.FormatBoundsField(body.Bounds));
        foreach (var range in body.Ranges)
            if (range.Syntax != null) spans.Add((range, new Span(range.Syntax.Start, range.Syntax.End)));
        SortSpans(spans);
        var index = IndexOf(spans);
        var target = ResolveFieldIndexes(fields, index);

        foreach (var range in s.Ranges)
        {
            var orig = Claim<StatusRangeDecl>(range.Origin, index);
            var model = range;
            if (orig != null)
                target.Add(new Piece { OrigIndex = index[orig], Patched = () => PatchStatusRange(orig, model) });
            else
                target.Add(new Piece
                {
                    Render = indent => NewPieceText(_formatter.FormatStatusRange(TrcModelMapper.ToStatusRange(model), indent), indent),
                });
        }

        var syn = node.Syntax;
        return WriteContainer(syn.BodyStart, syn.BodyEnd, spans.Select(x => x.Span).ToList(), target, closingIndent, topLevel: false);
    }

    private string PatchStatusRange(StatusRangeDecl orig, DesignStatusRange model)
    {
        var syn = orig.Syntax;
        string header = _src.Substring(syn.Start, syn.BodyStart - syn.Start);
        if (orig.Min != model.Min || orig.Max != model.Max)
        {
            if (ContainsComment(_src, syn.Start, syn.BodyStart))
                throw new TrcWriteException(
                    $"The changed status range at offset {syn.Start} has a comment in its header; edit the source by hand.");
            header = AstFormatter.FormatStatusRangeHeader(TrcModelMapper.ToStatusRange(model));
        }

        var spans = orig.Items.Where(i => i.Syntax != null)
                        .Select(i => ((object)i, new Span(i.Syntax.Start, i.Syntax.End))).ToList();
        var index = IndexOf(spans);
        var target = new List<Piece>();
        foreach (var item in model.Items)
        {
            var o = Claim<StatusItemDecl>(item.Origin, index);
            var m = item;
            if (o != null)
                target.Add(new Piece { OrigIndex = index[o], Patched = () => PatchStatusItem(o, m) });
            else
                target.Add(new Piece { Render = _ => AstFormatter.FormatStatusItem(TrcModelMapper.ToStatusItem(m)) });
        }
        string body = WriteContainer(syn.BodyStart, syn.BodyEnd, spans.Select(x => x.Item2).ToList(),
                                     target, LineIndent(syn.Start) ?? string.Empty, topLevel: false);
        return header + body + _src.Substring(syn.BodyEnd, syn.End - syn.BodyEnd);
    }

    private string PatchStatusItem(StatusItemDecl orig, DesignStatusItem model)
    {
        var syn = orig.Syntax;
        var want = TrcModelMapper.ToStatusItem(model);
        if (AstFormatter.FormatStatusItem(orig) == AstFormatter.FormatStatusItem(want)) return Original(syn);
        var e = new Edits();
        if (orig.Text != want.Text) PatchTitle(e, syn, want.Text);
        PatchAttributes(e, syn, AstFormatter.FormatStatusItemAttributes(orig), AstFormatter.FormatStatusItemAttributes(want));
        return e.Apply(_src, syn.Start, syn.End);
    }

    // ── Strings ───────────────────────────────────────────────────────────

    private string WriteStringsBody(ResourceDecl node, DesignStringTableData t, string closingIndent)
    {
        var body = node.Strings ?? new StringsBody();
        var spans = body.Entries.Where(e => e.Syntax != null)
                        .Select(e => ((object)e, new Span(e.Syntax.Start, e.Syntax.End))).ToList();
        var index = IndexOf(spans);
        var target = new List<Piece>();
        foreach (var entry in t.Entries)
        {
            var orig = Claim<StringEntryDecl>(entry.Origin, index);
            var model = entry;
            if (orig != null)
                target.Add(new Piece { OrigIndex = index[orig], Patched = () => PatchStringEntry(orig, model) });
            else
                target.Add(new Piece { Render = _ => AstFormatter.FormatStringEntry(TrcModelMapper.ToStringEntry(model)) });
        }
        var syn = node.Syntax;
        return WriteContainer(syn.BodyStart, syn.BodyEnd, spans.Select(x => x.Item2).ToList(), target, closingIndent, topLevel: false);
    }

    private string PatchStringEntry(StringEntryDecl orig, DesignStringEntry model)
    {
        var syn = orig.Syntax;
        var want = TrcModelMapper.ToStringEntry(model);
        if (orig.Key == want.Key && orig.Value == want.Value) return Original(syn);
        if (orig.Key != want.Key)
            return ReplaceWhole(syn, AstFormatter.FormatStringEntry(want), "string entry");
        var e = new Edits();
        PatchTitle(e, syn, want.Value);
        return e.Apply(_src, syn.Start, syn.End);
    }
}
