using TSharpVision.Constants;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests;

/// <summary>TV20e-8d-4c: every screen of the workflows at representative sizes: nothing clipped, nothing overlapping.</summary>
public sealed class WorkflowLayoutTests
{
    [Theory]
    [InlineData(80, 25)]
    [InlineData(100, 30)]
    [InlineData(120, 37)]
    [InlineData(160, 48)]
    public void Every_screen_fits_without_overlap_or_clipped_text(int columns, int rows)
    {
        using var work = new Workspace();
        TvfFont sample = TvfReader.ReadFile(Synthetic.Sample);
        string donor = work.File("donor.tvf", TvfWriter.Write(sample));
        TvfFont conflict = FontEdits.SetGlyph(sample, sample.Unicode['A'], sample.Glyphs[sample.Unicode['A']].Inverted());
        conflict = FontEdits.MapScalar(conflict, 'Α', sample.Unicode['A']);
        string working = work.File("working.tvf", TvfWriter.Write(conflict));
        string raw = work.File("rows.bin", Synthetic.Rows(8, 8, 256));
        string ttf = Synthetic.RepositoryFile("themes/atari-8/atarcc__.ttf");
        using var h = new FontDesignerHarness(columns: (ushort)columns, rows: (ushort)rows);
        var problems = new List<string>();

        void Check(string screen) => h.Do(() =>
        {
            var shown = (TWindow)((TView?)h.Modal() ?? h.App.DeskTop!.current!);
            Inspect(screen, shown, h.App.DeskTop!.size, problems);
        }, screen);

        Check("welcome");
        h.Key(Keys.kbCtrlN);
        Check("new");
        h.Key(Keys.kbEsc).Key(Keys.kbF9);
        Check("source");
        h.Type(raw).Key(Keys.kbEnter).WaitFor(() => ((Wizard.InterpretStep)h.Modal()!).Preview != null);
        Check("interpret");
        h.Key(Keys.kbEnter).WaitForPreview();
        Check("configure raw");
        h.Key(Keys.kbEnter);
        Check("destination");
        h.Key(Keys.kbEsc).Key(Keys.kbF9).Type(ttf).Key(Keys.kbEnter).Key(Keys.kbEnter).WaitForPreview();
        Check("configure outline");
        h.Key(Keys.kbEsc).Key(Keys.kbF3).Type(working).Key(Keys.kbEnter);
        h.Key(Keys.kbF7).Type(donor).Key(Keys.kbEnter);
        Check("reference");
        h.Key(Keys.kbShiftF7).Do(() =>
        {
            var compare = (Dialogs.CompareDialog)h.Modal()!;
            compare.List.Show(compare.List.range, compare.Shown.ToList().FindIndex(r => r.Key == 'A'));
        });
        Check("compare");
        h.Key(Keys.kbAltR);
        Check("review");
        h.Key(Keys.kbEsc).Key(Keys.kbEsc).Key(Keys.kbAltX).Run();

        Assert.True(problems.Count == 0, string.Join('\n', problems));
    }

    [Theory]
    [InlineData(80, 25)]
    [InlineData(100, 30)]
    [InlineData(120, 37)]
    [InlineData(160, 48)]
    public void Every_mapping_step_fits_without_overlap_or_clipped_text(int columns, int rows)
    {
        using var work = new Workspace();
        string raw = work.File("screen.bin", ScreenLayoutFont.Bytes(MappingTest.Sample));
        using var h = new FontDesignerHarness(columns: (ushort)columns, rows: (ushort)rows);
        var problems = new List<string>();

        void Check(string screen) => h.Do(() =>
        {
            var shown = (TWindow)((TView?)h.Modal() ?? h.App.DeskTop!.current!);
            Inspect(screen, shown, h.App.DeskTop!.size, problems);
        }, screen);

        h.Key(Keys.kbF9).Type(raw).Key(Keys.kbEnter).Key(Keys.kbEnter).FinishImport();
        void FitsTheStatusLine() => h.Do(() =>
        {
            int room = h.Editor.size.x - 4;
            if (h.Editor.StatusText.Length > room) problems.Add($"status longer than {room}: {h.Editor.StatusText}");
            if (h.Editor.TextPreview.Notice.Length + 1 > room) problems.Add($"notice longer than {room}");
        });

        FitsTheStatusLine();
        h.Key(Keys.kbShiftF8);
        Check("profile");
        h.Key(Keys.kbEnter);
        Check("match");
        h.Key(Keys.kbEnter);
        Check("review");
        h.Key(Keys.kbEnter);
        Check("apply");
        h.Key(Keys.kbEnter);
        FitsTheStatusLine();
        h.Key(Keys.kbAltX).ClickButton("No").Run();

        Assert.True(problems.Count == 0, string.Join('\n', problems));
    }

    private static void Inspect(string screen, TWindow window, TPoint room, List<string> problems)
    {
        if (window.origin.x < 0 || window.origin.y < 0 || window.origin.x + window.size.x > room.x || window.origin.y + window.size.y > room.y)
            problems.Add($"{screen}: the window {window.size.x}x{window.size.y} leaves the desktop {room.x}x{room.y}");

        var views = new List<(TView View, TRect At)>();
        window.ForEachView(view =>
        {
            if (view is not TFrame) views.Add((view, view.GetBounds()));
        });
        for (int i = 0; i < views.Count; i++)
        {
            (TView view, TRect at) = views[i];
            string name = $"{screen}: {view.GetType().Name} {Caption(view)} at {at.a.x},{at.a.y}-{at.b.x},{at.b.y}";
            if (at.b.x <= at.a.x || at.b.y <= at.a.y) problems.Add($"{name} has no room");
            if (at.a.x < 1 || at.a.y < 1 || at.b.x > window.size.x - 1 || at.b.y > window.size.y - 1)
                problems.Add($"{name} leaves the {window.size.x}x{window.size.y} window");

            switch (view)
            {
                case TButton button when button.Title.Replace("~", "").Length + 2 > view.size.x:
                    problems.Add($"{name} clips its title");
                    break;
                case TLabel label:
                    label.GetText(out string caption);
                    if (caption.Replace("~", "").Length + 1 > view.size.x) problems.Add($"{name} clips its label");
                    break;
                case TStaticText text:
                    text.GetText(out string shown);
                    if (RowsNeeded(shown, view.size.x) > view.size.y) problems.Add($"{name} clips its text");
                    break;
            }

            for (int k = i + 1; k < views.Count; k++)
            {
                TRect other = views[k].At;
                if (at.a.x < other.b.x && other.a.x < at.b.x && at.a.y < other.b.y && other.a.y < at.b.y)
                    problems.Add($"{name} overlaps {views[k].View.GetType().Name} {Caption(views[k].View)} at {other.a.x},{other.a.y}");
            }
        }
    }

    private static string Caption(TView view)
    {
        if (view is TButton button) return $"'{button.Title}'";
        if (view is not TStaticText text) return "";
        text.GetText(out string shown);
        return $"'{shown}'";
    }

    // TStaticText's wrapping: at blanks, never at the last column.
    private static int RowsNeeded(string text, int width)
    {
        if (text.Length == 0) return 0;
        int rows = 0;
        foreach (string line in text.TrimEnd('\n').Split('\n'))
        {
            rows++;
            int used = 0;
            foreach (string word in line.Split(' '))
            {
                int wanted = used == 0 ? word.Length : used + 1 + word.Length;
                if (wanted <= width) used = wanted;
                else
                {
                    rows++;
                    used = word.Length;
                }
            }
        }
        return rows;
    }
}
