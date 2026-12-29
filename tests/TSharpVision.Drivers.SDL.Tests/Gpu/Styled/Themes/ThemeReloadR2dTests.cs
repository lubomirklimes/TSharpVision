using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.Tests;

#pragma warning disable TSVTHEME001 // The experimental preview API under test.

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>TV20-R2d: what File > Reload from disk reads besides the JSON, and what must not outlive it.</summary>
[Collection("SDL initialization")]
public sealed class ThemeReloadR2dTests
{
    // Two files of one size and one time stamp: only their content tells them apart.
    private static byte[] Font(byte tag) => [0, 1, 0, 0, tag, 0, 0, 0];

    private static byte[] Png(byte tag) => Convert.FromBase64String(tag == 1
        ? "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGP4z8AAAAMBAQDJ/pLvAAAAAElFTkSuQmCC"
        : "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGNg+M8AAAICAQB7CYF4AAAAAElFTkSuQmCC");

    private static string Theme(ThemeTestFiles work, string more = "")
    {
        string folder = Directory.CreateDirectory(Path.Combine(work.Root, "themes", "brand")).FullName;
        string file = Path.Combine(folder, "theme.json");
        File.WriteAllText(file,
            $$"""{ "schemaVersion": 1, "id": "brand", "name": "Brand", "baseTheme": "modern-light"{{more}} }""");
        return file;
    }

    private static void Write(string file, byte[] content)
    {
        File.WriteAllBytes(file, content);
        File.SetLastWriteTimeUtc(file, new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc));
    }

    [Fact]
    public void A_replaced_font_and_logo_are_read_again()
    {
        using var work = new ThemeTestFiles();
        string file = Theme(work, """, "typography": { "uiFont": "a.ttf" }, "assets": { "logo": { "path": "a.png" } }""");
        string folder = Path.GetDirectoryName(file)!;
        Write(Path.Combine(folder, "a.ttf"), Font(1));
        Write(Path.Combine(folder, "a.png"), Png(1));
        using var h = new DesignerHarness(work.Root, openPath: file);
        StyledThemeSnapshot? before = null;
        h.Key(Keys.kbF9)
            .Do(() =>
            {
                before = h.App.Live.Window!.View.Theme;
                Assert.Equal(Font(1), Assert.Single(before!.Fonts).Value);
                Write(Path.Combine(folder, "a.ttf"), Font(2));
                Write(Path.Combine(folder, "a.png"), Png(2));
            })
            .Alt('F').Type("r")
            .Do(() =>
            {
                StyledThemeSnapshot after = h.App.Live.Window!.View.Theme!;
                Assert.Equal(Font(2), Assert.Single(after.Fonts).Value);
                Assert.NotEqual(Assert.Single(before!.Fonts).Key, Assert.Single(after.Fonts).Key);
                Assert.NotNull(after.Theme.Logo);
                Assert.NotEqual(before.Theme.Logo, after.Theme.Logo);
                Assert.False(h.Editor.Session.IsDirty);
            })
            .Alt('X').Run();
    }

    [Fact]
    public void Findings_of_the_old_document_do_not_come_along()
    {
        using var work = new ThemeTestFiles();
        string file = Theme(work);
        using var h = new DesignerHarness(work.Root, openPath: file);
        h.Key(Keys.kbF9)
            .Do(() =>
            {
                h.Editor.Session.SetPreviewFindings([new StyledThemePreviewFinding("RW01", "typography.cellFont", false, "of the old file")]);
                h.Editor.RefreshProblems();
                Assert.Contains(h.Editor.Session.Problems, p => p.Text.Contains("of the old file", StringComparison.Ordinal));
            })
            .Alt('F').Type("r")
            .Do(() => { }).Do(() => { }) // the preview has described the new theme
            .Do(() => Assert.DoesNotContain(h.Editor.Session.Problems, p => p.Text.Contains("of the old file", StringComparison.Ordinal)))
            .Alt('X').Run();
    }
}
