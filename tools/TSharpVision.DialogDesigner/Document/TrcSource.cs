using System.Text;
using TSharpVision.DialogDesigner.Model;
using TSharpVision.ResourceCompiler;

namespace TSharpVision.DialogDesigner.Document;

/// <summary>
/// The text of a <c>.trc</c> file together with its syntax tree, its style and the links
/// from model elements to syntax nodes. Immutable: saving produces a new instance.
/// </summary>
public sealed class TrcSource
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public string       Text  { get; }
    public TrcFile      Ast   { get; }
    public SourceMap    Map   { get; }
    public TrcTextStyle Style { get; }

    private TrcSource(string text, TrcFile ast, SourceMap map, TrcTextStyle style)
    {
        Text = text;
        Ast = ast;
        Map = map;
        Style = style;
    }

    /// <summary>Source of a document that was never saved.</summary>
    public static TrcSource Empty(TrcTextStyle style = null)
        => new(string.Empty, new TrcFile(), new SourceMap(), style ?? TrcTextStyle.Default);

    /// <summary>
    /// Decodes and parses a file. Throws <see cref="TrcLoadException"/> when the bytes are
    /// not valid UTF-8, the text does not parse, or the designer cannot represent it.
    /// </summary>
    public static (TrcSource Source, DesignDocument Document) Load(byte[] bytes)
    {
        bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        string text;
        try
        {
            text = StrictUtf8.GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
        }
        catch (DecoderFallbackException ex)
        {
            throw new TrcLoadException(
                $"The file is not valid UTF-8 (byte offset {ex.Index}). Convert it to UTF-8 before opening it.",
                Array.Empty<Diagnostic>());
        }

        var (ast, diagnostics) = Parse(text);
        if (diagnostics.Count > 0)
            throw new TrcLoadException("The file has syntax errors.", diagnostics);

        var map = new SourceMap();
        DesignDocument doc;
        try
        {
            doc = TrcModelMapper.FromAst(ast, map);
        }
        catch (TrcMappingException ex)
        {
            throw new TrcLoadException(ex.Message,
                new[] { new Diagnostic(DiagnosticCodes.MissingRequiredBounds, ex.Message, ex.Line, ex.Column) });
        }

        return (new TrcSource(text, ast, map, TrcTextStyle.Detect(text, bom)), doc);
    }

    /// <summary>Lexes and parses <paramref name="text"/>.</summary>
    public static (TrcFile Ast, List<Diagnostic> Diagnostics) Parse(string text)
    {
        var diagnostics = new List<Diagnostic>();
        var tokens = new Lexer(text, diagnostics).Tokenize();
        var ast = new Parser(tokens, diagnostics).ParseFile();
        return (ast, diagnostics);
    }

    /// <summary>The file bytes for <paramref name="text"/> in this source's encoding (BOM kept).</summary>
    public byte[] Encode(string text)
    {
        byte[] body = StrictUtf8.GetBytes(text);
        if (!Style.HasBom) return body;
        var all = new byte[body.Length + 3];
        all[0] = 0xEF; all[1] = 0xBB; all[2] = 0xBF;
        body.CopyTo(all, 3);
        return all;
    }

    /// <summary>
    /// Writes <paramref name="doc"/> into this source and checks the result: the new text
    /// must parse without errors and say exactly what the model says. On success returns
    /// the new source, with every model element (new ones too) linked to its statement.
    /// Throws <see cref="TrcWriteException"/> when the text cannot be produced safely.
    /// </summary>
    public TrcSource Render(DesignDocument doc)
    {
        string text = TrcSourceWriter.Write(Text, Ast, Map, doc, Style);

        var (ast, diagnostics) = Parse(text);
        if (diagnostics.Count > 0)
            throw new TrcWriteException(
                "The rewritten source would not parse (" + diagnostics[0] + "); the file was not written.");

        string expected = new AstFormatter().Format(TrcModelMapper.ToAst(doc));
        string actual;
        try
        {
            actual = new AstFormatter().Format(TrcModelMapper.ToAst(TrcModelMapper.FromAst(ast, new SourceMap())));
        }
        catch (TrcMappingException ex)
        {
            throw new TrcWriteException("The rewritten source is incomplete: " + ex.Message);
        }
        if (!string.Equals(expected, actual, StringComparison.Ordinal))
            throw new TrcWriteException(
                "The rewritten source does not match the design (" + FirstDifference(expected, actual) +
                "); the file was not written.");

        return new TrcSource(text, ast, Rebind(doc, ast), Style);
    }

    private static string FirstDifference(string a, string b)
    {
        int line = 1;
        int n = Math.Min(a.Length, b.Length);
        for (int i = 0; i < n; i++)
        {
            if (a[i] != b[i]) return "first difference at canonical line " + line;
            if (a[i] == '\n') line++;
        }
        return "the texts differ in length";
    }

    /// <summary>Links the model elements to the nodes of the freshly parsed text (same structure).</summary>
    private static SourceMap Rebind(DesignDocument doc, TrcFile ast)
    {
        var map = new SourceMap();
        SourceRef Link(SourceRef r, object node)
        {
            // A copied element may share its origin with the original: give it its own.
            if (r == null || map.Contains(r)) r = new SourceRef();
            map.Set(r, node);
            return r;
        }

        for (int i = 0; i < doc.Constants.Count; i++)
            doc.Constants[i].Origin = Link(doc.Constants[i].Origin, ast.Consts[i]);

        for (int i = 0; i < doc.Resources.Count; i++)
        {
            var r = doc.Resources[i];
            var node = ast.Resources[i];
            r.Origin = Link(r.Origin, node);
            switch (r)
            {
                case DesignDialogData d:
                    for (int c = 0; c < d.Controls.Count; c++)
                        d.Controls[c].Origin = Link(d.Controls[c].Origin, node.Dialog.Controls[c]);
                    break;
                case DesignMenuData m:
                    RebindMenu(m.Items, node.Menu.Items, Link);
                    break;
                case DesignStatusBarData s:
                    for (int g = 0; g < s.Ranges.Count; g++)
                    {
                        var range = s.Ranges[g];
                        var rn = node.StatusBar.Ranges[g];
                        range.Origin = Link(range.Origin, rn);
                        for (int k = 0; k < range.Items.Count; k++)
                            range.Items[k].Origin = Link(range.Items[k].Origin, rn.Items[k]);
                    }
                    break;
                case DesignStringTableData t:
                    for (int e = 0; e < t.Entries.Count; e++)
                        t.Entries[e].Origin = Link(t.Entries[e].Origin, node.Strings.Entries[e]);
                    break;
            }
        }
        return map;
    }

    private static void RebindMenu(List<DesignMenuEntry> entries, List<MenuItemDecl> nodes,
                                   Func<SourceRef, object, SourceRef> link)
    {
        for (int i = 0; i < entries.Count; i++)
        {
            entries[i].Origin = link(entries[i].Origin, nodes[i]);
            RebindMenu(entries[i].Children, nodes[i].Children, link);
        }
    }
}

/// <summary>A file could not be opened; <see cref="Diagnostics"/> lists the problems with their positions.</summary>
public sealed class TrcLoadException : Exception
{
    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    public TrcLoadException(string message, IReadOnlyList<Diagnostic> diagnostics) : base(message)
        => Diagnostics = diagnostics;
}
