using System.Security.Cryptography;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.Drivers.SDL.Tests.Unicode;
using TSharpVision.Drivers.SDL.Themes;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20-R2b runtime corrections without a GPU: a bundled outline UI font replaced under the same name, length and write
/// time is another typography after an explicit reload (R0-037a); the theme grid resolver keys its TVF header and
/// TrueType pixel-face results by the face's content, so such a replacement is read again after a reload (R2a D-4); a
/// held UI face that could not be read fails exactly as a missing file. Fonts are synthetic.
/// </summary>
[Collection("SDL initialization")]
public sealed class RuntimeCorrectionsR2bTests
{
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    // Same length, other bytes: the loader checks only the signature and size of a UI font.
    private static readonly byte[] FontA = [0, 1, 0, 0, 0, 0, 0, 1];
    private static readonly byte[] FontB = [0, 1, 0, 0, 0, 0, 0, 2];
    private static readonly byte[] BoldA = [0, 1, 0, 0, 0, 0, 1, 1];
    private static readonly byte[] BoldB = [0, 1, 0, 0, 0, 0, 1, 2];

    // ── R0-037a: bundled outline UI fonts are known by content ─────────────────────────────

    [Fact]
    public void A_bundled_outline_UI_font_replaced_under_the_same_name_length_and_time_is_another_theme_after_reload()
    {
        using var files = new ThemeTestFiles();
        string folder = files.Theme("brand", ThemeTestFiles.Json("brand",
            extra: """ "typography": { "uiFont": "ui.ttf", "uiFontSemibold": "ui-bold.ttf" } """));
        string regular = Path.Combine(folder, "ui.ttf"), semibold = Path.Combine(folder, "ui-bold.ttf");
        File.WriteAllBytes(regular, FontA);
        File.WriteAllBytes(semibold, BoldA);
        DateTime stamp = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(regular, stamp);
        File.SetLastWriteTimeUtc(semibold, stamp);

        var target = new ThemeTestFiles.Target();
        var manager = new StyledThemeManager(target, files.Root);
        Assert.True(manager.Apply("brand").Success);
        StyledTheme before = manager.ActiveTheme!;
        Assert.Equal(regular, before.Typography.RegularPath);
        Assert.Equal(Hash(FontA), before.Typography.RegularContent);
        Assert.Equal(Hash(BoldA), before.Typography.SemiboldContent);

        // Unchanged: the live instance is kept.
        Assert.True(manager.ReloadActive().Success);
        Assert.Same(before, manager.ActiveTheme);

        // Other bytes of the same length under the same names and write time.
        File.WriteAllBytes(regular, FontB);
        File.WriteAllBytes(semibold, BoldB);
        File.SetLastWriteTimeUtc(regular, stamp);
        File.SetLastWriteTimeUtc(semibold, stamp);
        Assert.Equal(new FileInfo(regular).Length, FontA.Length);
        Assert.True(manager.ReloadActive().Success);
        StyledTheme after = manager.ActiveTheme!;
        Assert.NotEqual(before, after);
        Assert.NotEqual(before.Typography, after.Typography);
        Assert.Equal(before.Typography.RegularPath, after.Typography.RegularPath);
        Assert.Equal(Hash(FontB), after.Typography.RegularContent);
        Assert.Equal(Hash(BoldB), after.Typography.SemiboldContent);
        Assert.Same(after, target.Applied[^1]);

        // Only the semibold face replaced: still another typography.
        File.WriteAllBytes(semibold, BoldA);
        File.SetLastWriteTimeUtc(semibold, stamp);
        Assert.True(manager.ReloadActive().Success);
        Assert.NotEqual(after.Typography, manager.ActiveTheme!.Typography);
        Assert.Equal(Hash(FontB), manager.ActiveTheme!.Typography.RegularContent);
        Assert.Equal(Hash(BoldA), manager.ActiveTheme!.Typography.SemiboldContent);
    }

    [Fact]
    public void A_document_snapshot_holds_the_new_bytes_of_an_outline_font_replaced_with_the_same_length_and_time()
    {
        // TV20-R2b review follow-up: the designer's snapshot cache was keyed by path, length and write time.
        using var files = new ThemeTestFiles();
        string folder = files.Theme("brand", ThemeTestFiles.Json("brand", extra: """ "typography": { "uiFont": "ui.ttf" } """));
        string regular = Path.Combine(folder, "ui.ttf");
        File.WriteAllBytes(regular, FontA);
        DateTime stamp = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(regular, stamp);
        StyledThemeDocument document = StyledThemeDocument.Open(Path.Combine(folder, "theme.json"));

        StyledThemeSnapshot first = document.CreateSnapshot();
        Assert.Equal(FontA, first.Fonts[first.Theme.Typography.RegularPath!]);
        Assert.Same(first.Fonts[first.Theme.Typography.RegularPath!], document.CreateSnapshot().Fonts[first.Theme.Typography.RegularPath!]);

        File.WriteAllBytes(regular, FontB);
        File.SetLastWriteTimeUtc(regular, stamp);
        StyledThemeSnapshot second = document.CreateSnapshot();

        Assert.NotEqual(first.Theme.Typography.RegularPath, second.Theme.Typography.RegularPath);
        Assert.Equal(FontB, second.Fonts[second.Theme.Typography.RegularPath!]);
    }

    [SystemFontsFact]
    public void A_held_UI_face_that_could_not_be_read_fails_as_a_missing_file()
    {
        using var r = new SDLGpuRenderer(IntPtr.Zero, new SDLGpuOptions(), null, 20);
        r.LoadFontForTesting(1f);   // SDL_ttf is initialised by the renderer
        string mono = SdlFontLocator.ProbeFontPath()!;
        IReadOnlyList<SdlFallbackFont> chain = SdlFallbackFontChain.Resolve();
        byte[] font = PixelFontFixture.TtfBytes();
        const string regular = "theme/ui.ttf", semibold = "theme/ui-bold.ttf";

        // The regular face: the constructor fails (the renderer then reports the fallback reason and uses the system UI font).
        var unread = new Dictionary<string, byte[]> { [regular] = [] };
        var ex = Assert.Throws<InvalidOperationException>(() =>
            new SdlUiTextRasterizer(regular, null, mono, 12, r.CellHeight, chain, themeFontCellWidth: r.CellWidth, memoryFonts: unread));
        Assert.Contains("could not be read", ex.Message);

        // The semibold face: the regular face draws semibold text, as when its file does not open.
        var held = new Dictionary<string, byte[]> { [regular] = font, [semibold] = [] };
        using (var text = new SdlUiTextRasterizer(regular, semibold, mono, 12, r.CellHeight, chain, themeFontCellWidth: r.CellWidth, memoryFonts: held))
        {
            Assert.Equal("regular face (semibold did not open)", text.SemiboldKind);
            Assert.NotNull(text.RasterizeText("Abc", StyledFontWeight.Semibold, 0, -1, 0));
            Assert.Equal(regular, text.RegularPath);
        }

        // Both held: drawn from memory, the paths stay the faces' identities.
        held[semibold] = font;
        using (var text = new SdlUiTextRasterizer(regular, semibold, mono, 12, r.CellHeight, chain, themeFontCellWidth: r.CellWidth, memoryFonts: held,
                   titleScale: 0.8f))
        {
            Assert.Equal("own file", text.SemiboldKind);
            Assert.Equal(semibold, text.SemiboldPath);
            Assert.NotNull(text.RasterizeText("Abc", StyledFontWeight.Title, 0, -1, 0));
            Assert.True(text.OpenFonts >= 3);   // regular, semibold and title handles over the held bytes
        }
    }

    // ── R2a D-4: grid results are kept per content ──────────────────────────────────────────

    private static StyledTheme GridTheme(string path, string content, StyledPixelScaling scaling = StyledPixelScaling.Fit,
        int? gridW = null, int? gridH = null) => StyledTheme.Light with
        {
            CellFace = new StyledCellFace(path, content),
            Typography = StyledTheme.Light.Typography with
            {
                CellGrid = StyledCellGrid.Font,
                PixelScaling = scaling,
                PixelGridWidth = gridW,
                PixelGridHeight = gridH,
            },
        };

    [Fact]
    public void A_TVF_replaced_with_the_same_length_and_time_is_read_again_by_content()
    {
        using var files = new ThemeTestFiles();
        string path = Path.Combine(files.Root, "cell.tvf");
        byte[] first = PixelFontFixture.Of(8, 10, 8).TvfBytes();
        byte[] second = PixelFontFixture.Of(8, 10, 7).TvfBytes();   // another baseline, the same size of file
        Assert.Equal(first.Length, second.Length);
        Assert.NotEqual(first, second);
        DateTime stamp = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.WriteAllBytes(path, first);
        File.SetLastWriteTimeUtc(path, stamp);

        var resolver = new SdlThemeGridResolver();
        StyledTheme before = GridTheme(path, Hash(first));
        for (int i = 0; i < 3; i++) Assert.Equal(SdlBitmapGrid.Create(8, 10, 8, 2, 2), resolver.Resolve(before, 16, 20, NoFaceCheck).Grid);
        Assert.Equal(1, resolver.BitmapReads);

        File.WriteAllBytes(path, second);
        File.SetLastWriteTimeUtc(path, stamp);
        // The reload's theme carries the new content: the header is read again and the new grid answered.
        StyledTheme after = GridTheme(path, Hash(second));
        Assert.Equal(SdlBitmapGrid.Create(8, 10, 7, 2, 2), resolver.Resolve(after, 16, 20, NoFaceCheck).Grid);
        Assert.Equal(2, resolver.BitmapReads);
        Assert.Equal(SdlBitmapGrid.Create(8, 10, 7, 2, 2), resolver.Resolve(after, 16, 20, NoFaceCheck).Grid);
        Assert.Equal(2, resolver.BitmapReads);   // and kept: not read per lookup
    }

    [Fact]
    public void A_TVF_changed_without_a_reload_is_never_remembered_under_the_loaded_content()
    {
        // Review follow-up: the result is stored under the content actually read, not the hash the theme was loaded with.
        using var files = new ThemeTestFiles();
        string path = Path.Combine(files.Root, "cell.tvf");
        byte[] first = PixelFontFixture.Of(8, 10, 8).TvfBytes();
        byte[] second = PixelFontFixture.Of(8, 10, 7).TvfBytes();
        File.WriteAllBytes(path, second);   // the file changed after the theme (hash of first) was loaded

        var resolver = new SdlThemeGridResolver();
        StyledTheme loaded = GridTheme(path, Hash(first));
        Assert.Equal(SdlBitmapGrid.Create(8, 10, 7, 2, 2), resolver.Resolve(loaded, 16, 20, NoFaceCheck).Grid);

        File.WriteAllBytes(path, first);    // restored: the loaded hash is right again, and so must be the answer
        Assert.Equal(SdlBitmapGrid.Create(8, 10, 8, 2, 2), resolver.Resolve(loaded, 16, 20, NoFaceCheck).Grid);
        Assert.Equal(SdlBitmapGrid.Create(8, 10, 8, 2, 2), resolver.Resolve(loaded, 16, 20, NoFaceCheck).Grid);
        Assert.Equal(2, resolver.BitmapReads);
    }

    [Fact]
    public void A_TrueType_pixel_face_replaced_with_the_same_length_and_time_is_checked_again_by_content()
    {
        using var files = new ThemeTestFiles();
        string path = Path.Combine(files.Root, "cell.ttf");
        byte[] first = [1, 0, 0, 0], second = [2, 0, 0, 0];
        DateTime stamp = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.WriteAllBytes(path, first);
        File.SetLastWriteTimeUtc(path, stamp);
        // The check answers from the bytes it is given: baseline 13 for the first file, 12 for the second.
        (int, string?) Check(byte[] bytes, int w, int h) => (bytes[0] == 1 ? 13 : 12, null);

        var resolver = new SdlThemeGridResolver();
        StyledTheme before = GridTheme(path, Hash(first), StyledPixelScaling.Uniform, 8, 16);
        Assert.Equal(SdlBitmapGrid.Nearest(8, 16, 13, 16, 32, false), resolver.Resolve(before, 16, 32, Check).Grid);
        Assert.Equal(SdlBitmapGrid.Nearest(8, 16, 13, 16, 32, false), resolver.Resolve(before, 16, 32, Check).Grid);
        Assert.Equal(1, resolver.FaceChecks);

        File.WriteAllBytes(path, second);
        File.SetLastWriteTimeUtc(path, stamp);
        StyledTheme after = GridTheme(path, Hash(second), StyledPixelScaling.Uniform, 8, 16);
        Assert.Equal(SdlBitmapGrid.Nearest(8, 16, 12, 16, 32, false), resolver.Resolve(after, 16, 32, Check).Grid);
        Assert.Equal(2, resolver.FaceChecks);
        Assert.Equal(SdlBitmapGrid.Nearest(8, 16, 12, 16, 32, false), resolver.Resolve(after, 16, 32, Check).Grid);
        Assert.Equal(2, resolver.FaceChecks);

        // The first content again (e.g. the file restored and reloaded): its remembered answer, no new check.
        Assert.Equal(SdlBitmapGrid.Nearest(8, 16, 13, 16, 32, false), resolver.Resolve(before, 16, 32, Check).Grid);
        Assert.Equal(2, resolver.FaceChecks);
    }

    [Fact]
    public void A_pending_check_keyed_by_content_is_collected_once_and_never_started_twice()
    {
        using var files = new ThemeTestFiles();
        string path = Path.Combine(files.Root, "cell.ttf");
        byte[] bytes = [1, 0, 0, 0];
        File.WriteAllBytes(path, bytes);
        StyledTheme theme = GridTheme(path, Hash(bytes), StyledPixelScaling.Uniform, 8, 16);
        var answer = new TaskCompletionSource<(int, string?)>();
        int started = 0;
        Task<(int, string?)> Start(byte[] b, int w, int h) { started++; return answer.Task; }

        var resolver = new SdlThemeGridResolver();
        Assert.Contains(SdlThemeGridResolver.PendingProblem, resolver.Resolve(theme, 16, 32, Start, TimeSpan.Zero).Reason);
        Assert.Contains(SdlThemeGridResolver.PendingProblem, resolver.Resolve(theme, 16, 32, Start, TimeSpan.Zero).Reason);
        Assert.Equal(1, started);
        Assert.Equal(1, resolver.PendingChecks);
        Assert.False(resolver.CollectFinishedChecks());
        answer.SetResult((13, null));
        Assert.True(resolver.CollectFinishedChecks());
        Assert.Equal(0, resolver.PendingChecks);
        Assert.Null(resolver.Resolve(theme, 16, 32, Start, TimeSpan.Zero).Reason);
        Assert.Equal(1, started);
    }

    private static (int, string?) NoFaceCheck(byte[] bytes, int w, int h) => throw new InvalidOperationException("no check expected");
}
