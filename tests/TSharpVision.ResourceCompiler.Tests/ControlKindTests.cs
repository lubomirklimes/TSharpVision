using System.IO;
using System.Linq;
using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.ResourceCompiler;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.ResourceCompiler;

/// <summary>
/// List boxes, memos, scroll bars, long-integer input lines, multi-state check boxes,
/// control links and view fields: parsing, checking, building, formatting and the
/// round trip through a compiled <c>.tvr</c>.
/// </summary>
[Collection("NonParallel")]
public sealed class ControlKindTests : IDisposable
{
    private readonly DriverScope _driver = new();

    public void Dispose()
    {
        _driver.Dispose();
        Pstream.DeInitTypes();
        StreamableRegistration.RegisterAll();
    }

    private const string AllKinds = """
        const hcName = 200;
        resource dialog "dialog.kinds" {
          bounds (0, 0, 70, 22);
          title "Kinds";
          help hcName;
          label "~N~ame" bounds=(2, 1, 8, 2) link=Name;
          input "" bounds=(9, 1, 30, 2) id=Name maxlen=30 help=hcName;
          inputlong bounds=(34, 1, 42, 2) range=(-5, 150);
          listbox bounds=(2, 3, 20, 8) items=("a", "b", "c") columns=2 vscroll=ListBar;
          scrollbar bounds=(20, 3, 21, 8) id=ListBar range=(0, 10) value=3;
          scrollbar bounds=(23, 8, 45, 9) id=MemoH;
          scrollbar bounds=(45, 3, 46, 8) id=MemoV;
          memo "first\nsecond" bounds=(23, 3, 45, 8) hscroll=MemoH vscroll=MemoV bufsize=2048;
          multicheck "States" bounds=(48, 3, 66, 5) items=("~X~", "~Y~") states=" +-" selrange=3 flags=515 value=5;
          button "~A~pply" bounds=(22, 17, 34, 19) command=cmOK disabled options=1 growmode=4;
        }
        """;

    private static (TrcFile Ast, List<Diagnostic> Diag) Parse(string src)
    {
        var diag = new List<Diagnostic>();
        var ast = new Parser(new Lexer(src, diag).Tokenize(), diag).ParseFile();
        return (ast, diag);
    }

    private static (TDialog? Dialog, List<Diagnostic> Diag) Build(string src)
    {
        var (ast, diag) = Parse(src);
        StreamableRegistration.RegisterAll();
        var built = new Builder(diag).Build(ast);
        return (built.Select(b => b.obj).OfType<TDialog>().FirstOrDefault(), diag);
    }

    private static List<TView> Views(TGroup g)
    {
        var list = new List<TView>();
        g.ForEachView(v => list.Add(v));
        return list;
    }

    [Fact]
    public void AllKinds_ParseWithoutDiagnostics()
    {
        var (ast, diag) = Parse(AllKinds);
        Assert.Empty(diag);
        var controls = ast.Resources.Single().Dialog!.Controls;
        Assert.Equal(new[] { ControlKind.Label, ControlKind.Input, ControlKind.InputLong, ControlKind.ListBox, ControlKind.ScrollBar,
                             ControlKind.ScrollBar, ControlKind.ScrollBar, ControlKind.Memo, ControlKind.MultiCheck, ControlKind.Button },
                     controls.Select(c => c.Kind));
        Assert.Equal(-5, controls[2].Range!.Min);
        Assert.Equal(" +-", controls[8].States);
    }

    [Fact]
    public void AllKinds_BuildRuntimeViews()
    {
        var (built, diag) = Build(AllKinds);
        Assert.Empty(diag);
        var dialog = Assert.IsType<TDialog>(built);
        try
        {
            var views = Views(dialog);
            var label = views.OfType<TLabel>().Single();
            var name = views.OfType<TInputLine>().First(v => v.MaxLen == 29);
            Assert.Same(name, label.Link);
            Assert.Equal(200, name.helpCtx);
            Assert.Equal(200, dialog.helpCtx);

            var longInput = views.OfType<TInputLine>().Single(v => v != name);
            Assert.IsType<TRangeValidator>(longInput.Validator);

            var list = views.OfType<TListBox>().Single();
            Assert.NotNull(list.vScrollBar);
            Assert.Equal(2, list.numCols);

            var memo = views.OfType<TMemo>().Single();
            Assert.NotNull(memo.hScrollBar);
            Assert.NotNull(memo.vScrollBar);

            var multi = views.OfType<TMultiCheckBoxes>().Single();
            Assert.Equal(5u, multi.value);

            var apply = views.OfType<TButton>().Single();
            Assert.True(apply.GetState(TSharpVision.Constants.Views.sfDisabled));
            Assert.Equal(4, apply.growMode);
        }
        finally
        {
            dialog.ShutDown();
        }
    }

    [Fact]
    public void AllKinds_SurviveTvrRoundTrip()
    {
        string tvr = Path.Combine(Path.GetTempPath(), "kinds-" + Guid.NewGuid().ToString("N")[..8] + ".tvr");
        try
        {
            var result = Compiler.CompileSource(AllKinds, tvr);
            Assert.True(result.Success, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
            StreamableRegistration.RegisterAll();
            var fp = new Fpstream(tvr);
            try
            {
                var dialog = Assert.IsType<TDialog>(new TResourceFile(fp).Get("dialog.kinds"));
                var views = Views(dialog);
                Assert.Single(views.OfType<TMemo>());
                Assert.Single(views.OfType<TListBox>());
                Assert.Equal(3, views.OfType<TScrollBar>().Count());
                Assert.Same(views.OfType<TInputLine>().First(v => v.MaxLen == 29), views.OfType<TLabel>().Single().Link);
                dialog.ShutDown();
            }
            finally
            {
                fp.Close();
            }
        }
        finally
        {
            File.Delete(tvr);
        }
    }

    [Fact]
    public void Formatter_RoundTripsNewAttributes()
    {
        var (ast, _) = Parse(AllKinds);
        string formatted = new AstFormatter().Format(ast);
        var (again, diag) = Parse(formatted);
        Assert.Empty(diag);
        Assert.Equal(formatted, new AstFormatter().Format(again));
        Assert.Contains("inputlong bounds=(34, 1, 42, 2) range=(-5, 150);", formatted);
        Assert.Contains("multicheck \"States\" bounds=(48, 3, 66, 5) items=(\"~X~\", \"~Y~\") value=5 states=\" +-\" selrange=3 flags=515;", formatted);
    }

    [Fact]
    public void Formatter_KeepsOldSyntaxUnchanged()
    {
        const string old = "resource dialog \"d\" {\n  bounds (0, 0, 40, 12);\n  title \"T\";\n\n  static \"x\" bounds=(1, 1, 5, 2);\n  button \"~O~K\" bounds=(2, 8, 12, 10) command=cmOK default;\n}\n";
        var (ast, _) = Parse(old);
        Assert.Equal(old, new AstFormatter().Format(ast));
    }

    [Theory]
    [InlineData("label \"x\" bounds=(1, 1, 5, 2) link=Missing;", DiagnosticCodes.UnknownControlId)]
    [InlineData("listbox bounds=(1, 1, 9, 5) vscroll=Nope;", DiagnosticCodes.UnknownControlId)]
    [InlineData("static \"a\" bounds=(1, 1, 5, 2) id=A; static \"b\" bounds=(1, 2, 5, 3) id=A;", DiagnosticCodes.DuplicateControlId)]
    [InlineData("listbox bounds=(1, 1, 9, 5) states=\"ab\";", DiagnosticCodes.InvalidAttribute)]
    [InlineData("inputlong bounds=(1, 1, 9, 2) validator=filter(\"a\");", DiagnosticCodes.InvalidAttribute)]
    [InlineData("static \"a\" bounds=(1, 1, 5, 2) help=hcMissing;", DiagnosticCodes.UndefinedHelpContext)]
    public void InvalidUse_IsDiagnosed(string control, string code)
    {
        var (_, diag) = Build($"resource dialog \"d\" {{ bounds (0, 0, 40, 12); {control} }}");
        Assert.Contains(diag, d => d.Code == code);
        Assert.All(diag, d => Assert.True(d.Line > 0 && d.Column > 0));
    }

    [Fact]
    public void ScrollLinkToNonScrollBar_IsDiagnosed()
    {
        var (_, diag) = Build("resource dialog \"d\" { bounds (0, 0, 40, 12); static \"a\" bounds=(1, 1, 5, 2) id=A; listbox bounds=(1, 2, 9, 5) vscroll=A; }");
        Assert.Contains(diag, d => d.Code == DiagnosticCodes.InvalidAttribute && d.Message.Contains("scrollbar"));
    }

    [Fact]
    public void LinkToLaterControl_IsResolved()
    {
        var (built, diag) = Build("resource dialog \"d\" { bounds (0, 0, 40, 12); label \"~N~\" bounds=(1, 1, 5, 2) link=N; input \"\" bounds=(6, 1, 20, 2) id=N; }");
        Assert.Empty(diag);
        var dialog = Assert.IsType<TDialog>(built);
        Assert.NotNull(Views(dialog).OfType<TLabel>().Single().Link);
        dialog.ShutDown();
    }

    [Fact]
    public void Spans_AreRecorded_ForStatementsAndAttributes()
    {
        const string src = "resource dialog \"d\" {\n  bounds (0, 0, 40, 12);\n  static \"x\" bounds=(1, 1, 5, 2) help=7;\n}\n";
        var (ast, diag) = Parse(src);
        Assert.Empty(diag);
        var ctrl = ast.Resources[0].Dialog!.Controls[0];
        var syntax = Assert.IsType<StatementSyntax>(ctrl.Syntax);
        Assert.Equal("static \"x\" bounds=(1, 1, 5, 2) help=7;", src[syntax.Start..syntax.End]);
        Assert.Equal("\"x\"", src[syntax.TitleStart..syntax.TitleEnd]);
        Assert.Equal(new[] { "bounds=(1, 1, 5, 2)", "help=7" },
                     syntax.Attributes.Select(a => src[a.Start..a.End]));
    }

    [Fact]
    public void Lexer_TokenOffsets_PointIntoSource()
    {
        const string src = "const  cmX = 1000;";
        var tokens = new Lexer(src, new List<Diagnostic>()).Tokenize();
        var x = tokens.Single(t => t.Value == "cmX");
        Assert.Equal("cmX", src[x.Offset..x.EndOffset]);
    }
}
