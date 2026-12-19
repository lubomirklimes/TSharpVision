using TSharpVision.Constants;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests;

/// <summary>
/// TV20e-8d-4c: the report's manual walk-through, key for key, on the shipped sample. It proves that the checklist
/// can be followed; it is no acceptance by a person.
/// </summary>
public sealed class WalkthroughTests
{
    [Fact]
    public void The_manual_checklist_can_be_followed()
    {
        using var work = new Workspace();
        string mine = work.At("mine.tvf"), copy = work.At("working.tvf");
        var bars = new byte[2048];
        for (int i = 0; i < bars.Length; i++) bars[i] = (byte)(0x80 >> (i % 8));
        string raw = work.File("bars.bin", bars);
        TvfFont sample = TvfReader.ReadFile(Synthetic.Sample);
        int a = sample.Unicode['A'], caron = sample.Unicode[0x10D];
        using var h = new FontDesignerHarness();

        // 1. create, draw, map, save, reopen
        h.Key(Keys.kbEnter).Key(Keys.kbEnter)
            .Key(Keys.kbEnter).Type(" ").Key(Keys.kbCtrlU).Type("U+0041").Key(Keys.kbEnter)
            .Key(Keys.kbF2).Type(mine).Key(Keys.kbEnter)
            .Key(Keys.kbF3).Type(mine).Key(Keys.kbEnter)
            .Do(() => Assert.True(h.Editor.Session.Current.GlyphForScalar('A')![0, 0]));

        // 2. a raw import, the wrong candidate first, then Back
        h.Key(Keys.kbF9).Type(raw).Key(Keys.kbEnter).Key(Keys.kbDown).Key(Keys.kbEnter).WaitForPreview()
            .Do(() => Assert.Contains("128 glyphs 8x16", h.Screen()))
            .Key(Keys.kbAltK).Key(Keys.kbUp).Key(Keys.kbEnter).FinishImport()
            .Do(() => Assert.Equal((8, 256), (h.Editor.Session.Current.Height, h.Editor.Session.Current.Glyphs.Count)));

        // 3. a working copy of the sample: another A that Alpha shares, and no small c with caron
        h.Key(Keys.kbF3).Type(Synthetic.Sample).Key(Keys.kbEnter).ClickButton("No")
            .Command(Cmd.SaveAs).Type(copy).Key(Keys.kbEnter)
            .Key(Keys.kbRight, a).Key(Keys.kbEnter).Type(" ")
            .Key(Keys.kbCtrlU).Type("U+0391").Key(Keys.kbEnter)
            .Key(Keys.kbAltG).Key(Keys.kbRight, caron - a)
            .Key(Keys.kbAltA).Type("r")
            .Do(() => Assert.False(h.Editor.Session.Current.Unicode.ContainsKey(0x10D)));

        // 4. compare with the sample, copy what is missing, resolve the shared A, recover with Undo
        h.Key(Keys.kbF7).Type(Synthetic.Sample).Key(Keys.kbEnter)
            .ClickButton("Compare / Merge...")
            .Key(Keys.kbAltM).Key(Keys.kbAltA)
            .Do(() => Assert.Equal(sample.Glyphs[caron], h.Editor.Session.Current.GlyphForScalar(0x10D)))
            .Do(() =>
            {
                var compare = (Dialogs.CompareDialog)h.Modal()!;
                compare.List.Show(compare.List.range, compare.Shown.ToList().FindIndex(row => row.Key == 'A'));
                compare.List.Select();
            })
            .Key(Keys.kbAltR).Key(Keys.kbDown, 2).Key(Keys.kbEnter).Key(Keys.kbAltA).ClickButton("OK")
            .Do(() =>
            {
                TvfFont split = h.Editor.Session.Current;
                Assert.Equal(sample.Glyphs[a], split.GlyphForScalar('A'));
                Assert.NotEqual(sample.Glyphs[a], split.GlyphForScalar(0x391));
            })
            .Key(Keys.kbCtrlZ)
            .Do(() => Assert.Equal(a, h.Editor.Session.Current.Unicode['A']))
            .Key(Keys.kbEsc).Key(Keys.kbF2)
            .Key(Keys.kbAltX).Run();

        TvfFont saved = TvfReader.ReadFile(copy);
        Assert.Equal(sample.Glyphs[caron], saved.GlyphForScalar(0x10D));
        Assert.Equal(sample.Glyphs, TvfReader.ReadFile(Synthetic.Sample).Glyphs);
    }

    [Fact]
    public void Welcome_stays_centered_when_the_desktop_changes_size()
    {
        using var h = new FontDesignerHarness();

        h.Do(() =>
            {
                TDeskTop desk = h.App.DeskTop!;
                TRect before = desk.GetBounds();
                desk.ChangeBounds(new TRect(0, 1, 100, 29));
                Assert.Equal(((100 - Views.WelcomeWindow.Width) / 2, (28 - Views.WelcomeWindow.Height) / 2),
                    (h.App.Welcome!.origin.x, h.App.Welcome.origin.y));
                desk.ChangeBounds(before);
            })
            .Key(Keys.kbAltX).Run();
    }
}
