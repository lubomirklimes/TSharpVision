using System.Reflection;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-1, device-free: the external theme format (schema v1), strict validation, path safety, inheritance, discovery
/// and the runtime manager (apply, explicit reload, last-known-good, no disk reads without an explicit command).
/// </summary>
public sealed class StyledThemeEngineTests
{
    /// <summary>The repository root (tests run from tests/&lt;project&gt;/bin/&lt;cfg&gt;/&lt;tfm&gt;).</summary>
    internal static string RepositoryRoot()
    {
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        Assert.True(System.IO.File.Exists(Path.Combine(root, "TSharpVision.slnx")), $"repository root not found from {AppContext.BaseDirectory}");
        return root;
    }

    private static StyledThemeLoadResult Load(ThemeTestFiles files, string folder, string json) => StyledThemeLoader.Load(files.Theme(folder, json));

    private static void AssertError(StyledThemeLoadResult r, string fragment)
    {
        Assert.False(r.IsValid);
        Assert.Contains(r.Errors, e => e.Contains(fragment, StringComparison.Ordinal));
    }

    // ── Tokens and built-ins ─────────────────────────────────────────────────

    [Fact]
    public void The_token_table_covers_every_colour_of_the_theme_record_by_its_camel_case_name()
    {
        string[] props = typeof(StyledTheme).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.PropertyType == typeof(uint)).Select(p => char.ToLowerInvariant(p.Name[0]) + p.Name[1..]).Order().ToArray();
        Assert.Equal(props, StyledThemeTokens.Colors.Select(c => c.Name).Order().ToArray());
        foreach (StyledThemeTokens.ColorToken t in StyledThemeTokens.Colors)
        {
            StyledTheme changed = t.With(StyledTheme.Light, 0x12345678);
            Assert.Equal(0x12345678u, t.Get(changed));
            Assert.Equal(t.Get(StyledTheme.Dark), t.Get(t.With(StyledTheme.Dark, t.Get(StyledTheme.Dark))));
        }
    }

    [Fact]
    public void Built_in_themes_keep_the_modern_defaults_and_reserved_ids()
    {
        foreach (StyledTheme t in new[] { StyledTheme.Light, StyledTheme.Dark })
        {
            Assert.Same(StyledMetrics.Modern, t.Metrics);
            Assert.Same(StyledDecoration.Modern, t.Decoration);
            Assert.Same(StyledTypography.System, t.Typography);
            Assert.Null(t.Logo);
            Assert.Equal(StyledThemeSource.BuiltIn, t.Source);
        }
        Assert.Equal(5f, StyledMetrics.Modern.ControlRadius);
        Assert.Equal(1f, StyledMetrics.Modern.BorderWidth);
        Assert.Equal(2f, StyledMetrics.Modern.FocusRingWidth);
        Assert.Equal(2.5f, StyledMetrics.Modern.FocusRingGap);
        Assert.Null(StyledMetrics.Modern.WindowRadius);
        foreach (string id in new[] { "classic", "modern-light", "light", "dark", "experimental-alt", "Modern" })
            Assert.True(StyledTheme.IsReservedId(id), id);
        Assert.False(StyledTheme.IsReservedId("acme"));
    }

    // ── Format and validation ────────────────────────────────────────────────

    [Fact]
    public void A_complete_theme_parses_colours_metrics_decoration_typography_and_logo()
    {
        using var files = new ThemeTestFiles();
        files.WriteFile("acme", "logo.png", ThemeTestFiles.Png(40, 20));
        files.WriteFile("acme", "fonts/Brand.ttf", ThemeTestFiles.FakeFont());
        var r = Load(files, "acme", ThemeTestFiles.Json("acme", extra: """
            "appearance": "dark", "description": "x",
            "colors": { "accent": "#112233", "focusRing": "#11223380" },
            "metrics": { "controlRadius": 2, "windowRadius": 0, "menuRadius": 3, "borderWidth": 2, "focusRingWidth": 1.5, "focusRingGap": 1 },
            "decoration": { "corners": "square", "buttons": "bevel", "shadows": "hard", "windowButtons": "square", "checkMark": "cross", "titleAlignment": "left" },
            "typography": { "uiFont": "fonts/Brand.ttf", "sizeScale": 0.8 },
            "assets": { "logo": { "path": "logo.png", "placement": "top-left", "maxWidthCells": 10, "maxHeightCells": 3, "opacity": 0.5 } }
            """));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        StyledThemeDefinition d = r.Definition!;
        Assert.Equal(0x112233FFu, d.Colors["accent"]);
        Assert.Equal(0x11223380u, d.Colors["focusRing"]);
        Assert.True(d.IsDark);
        Assert.Equal(StyledButtonStyle.Bevel, d.Buttons);
        Assert.Equal(StyledLogoPlacement.TopLeft, d.Logo!.Placement);
        Assert.Equal(40, d.Logo.Image.Width);
        Assert.EndsWith("Brand.ttf", d.Typography!.UiFont);
        Assert.Equal(0.8f, d.Typography.SizeScale);

        StyledThemeCatalog c = StyledThemeCatalog.Build([r], files.Root, []);
        StyledTheme t = c.Find("acme")!.Theme!;
        Assert.Equal(0x112233FFu, t.Accent);
        Assert.Equal(StyledTheme.Light.Panel, t.Panel);          // inherited
        Assert.True(t.IsDark);
        Assert.Equal(0f, t.Metrics.WindowRadius);
        Assert.Equal(StyledCornerStyle.Square, t.Decoration.Corners);
        Assert.Equal("modern-light", t.BaseId);
        Assert.Equal(StyledThemeSource.External, t.Source);
    }

    [Theory]
    [InlineData("""{ "id": "a", "name": "A", "baseTheme": "modern-light" }""", "schemaVersion is required")]
    [InlineData("""{ "schemaVersion": 2, "id": "a", "name": "A", "baseTheme": "modern-light" }""", "unsupported schemaVersion 2")]
    [InlineData("""{ "schemaVersion": 1, "name": "A", "baseTheme": "modern-light" }""", "id is required")]
    [InlineData("""{ "schemaVersion": 1, "id": "Bad Id", "name": "A", "baseTheme": "modern-light" }""", "must be 1-48 characters")]
    [InlineData("""{ "schemaVersion": 1, "id": "light", "name": "A", "baseTheme": "modern-light" }""", "reserved for a built-in")]
    [InlineData("""{ "schemaVersion": 1, "id": "a", "baseTheme": "modern-light" }""", "name is required")]
    [InlineData("""{ "schemaVersion": 1, "id": "a", "name": "A" }""", "baseTheme is required")]
    [InlineData("""{ "schemaVersion": 1, "id": "a", "name": "A", "baseTheme": "classic" }""", "baseTheme 'classic'")]
    [InlineData("""{ "schemaVersion": 1, "id": "a", "name": "A", "baseTheme": "modern-light", "shader": "x" }""", "unknown key 'shader'")]
    [InlineData("""{ "schemaVersion": 1, "id": "a", "name": "A", "baseTheme": "modern-light", "colors": { "accnt": "#000000" } }""", "colors.accnt: unknown color token")]
    [InlineData("""{ "schemaVersion": 1, "id": "a", "name": "A", "baseTheme": "modern-light", "colors": { "accent": "red" } }""", "colors.accent: expected")]
    [InlineData("""{ "schemaVersion": 1, "id": "a", "name": "A", "baseTheme": "modern-light", "colors": { "accent": "#12345" } }""", "colors.accent: expected")]
    [InlineData("""{ "schemaVersion": 1, "id": "a", "name": "A", "baseTheme": "modern-light", "metrics": { "controlRadius": 99 } }""", "controlRadius: expected a number from 0 to 24")]
    [InlineData("""{ "schemaVersion": 1, "id": "a", "name": "A", "baseTheme": "modern-light", "metrics": { "focusRingWidth": 0 } }""", "focusRingWidth: expected a number from 1")]
    [InlineData("""{ "schemaVersion": 1, "id": "a", "name": "A", "baseTheme": "modern-light", "metrics": { "borderWidth": "1" } }""", "borderWidth: expected a number")]
    [InlineData("""{ "schemaVersion": 1, "id": "a", "name": "A", "baseTheme": "modern-light", "metrics": { "blur": 1 } }""", "metrics.blur: unknown metric")]
    [InlineData("""{ "schemaVersion": 1, "id": "a", "name": "A", "baseTheme": "modern-light", "decoration": { "corners": "round" } }""", "corners: expected one of rounded, square")]
    [InlineData("""{ "schemaVersion": 1, "id": "a", "name": "A", "baseTheme": "modern-light", "appearance": "dim" }""", "appearance must be")]
    [InlineData("""{ "schemaVersion": 1, "id": "a", "name": "A", "baseTheme": "modern-light", "typography": { "sizeScale": 1.5 } }""", "sizeScale: expected a number from 0.7 to 1")]
    [InlineData("""{ "schemaVersion": 1, "id": "a", "name": "A", "baseTheme": "modern-light", "assets": { "icons": {} } }""", "assets.icons: unsupported asset")]
    [InlineData("""{ "schemaVersion": 1, "id": "a", "name": "A", "baseTheme": "modern-light", "assets": { "logo": { "path": "logo.svg" } } }""", "only PNG images are supported")]
    [InlineData("""[1, 2]""", "the root must be a JSON object")]
    [InlineData("""{ "schemaVersion": 1, """, "is not valid JSON")]
    public void Invalid_theme_files_are_rejected_with_a_specific_reason(string json, string fragment)
    {
        using var files = new ThemeTestFiles();
        AssertError(Load(files, "t", json), fragment);
    }

    [Fact]
    public void Oversized_theme_files_and_missing_files_are_rejected_before_parsing()
    {
        using var files = new ThemeTestFiles();
        string big = ThemeTestFiles.Json("big", extra: $"\"description\": \"{new string('x', StyledThemeLoader.MaxThemeFileBytes)}\"");
        AssertError(Load(files, "big", big), "larger than 64 KiB");
        AssertError(StyledThemeLoader.Load(files.Folder("empty")), "theme.json not found");
    }

    // ── Paths and assets ─────────────────────────────────────────────────────

    [Theory]
    [InlineData("../outside.png", "may not contain '..'")]
    [InlineData("img/../../outside.png", "may not contain '..'")]
    [InlineData("./logo.png", "may not contain '..'")]
    [InlineData("C:/Windows/logo.png", "absolute paths are not allowed")]
    [InlineData("/etc/logo.png", "absolute paths are not allowed")]
    [InlineData("\\\\server\\share\\logo.png", "absolute paths are not allowed")]
    [InlineData("logo.png:stream.png", "absolute paths are not allowed")]
    [InlineData("missing.png", "'missing.png' not found in the theme folder")]
    public void Asset_paths_must_stay_inside_the_theme_folder(string path, string fragment)
    {
        using var files = new ThemeTestFiles();
        files.WriteFile("t", "logo.png", ThemeTestFiles.Png(4, 4));
        System.IO.File.WriteAllBytes(Path.Combine(files.Root, "outside.png"), ThemeTestFiles.Png(4, 4));
        string escaped = path.Replace("\\", "\\\\");
        var r = Load(files, "t", ThemeTestFiles.Json("t", extra: $$"""
            "assets": { "logo": { "path": "{{escaped}}" } }
            """));
        AssertError(r, fragment);
        Assert.DoesNotContain(r.Errors, e => e.Contains(files.Root, StringComparison.OrdinalIgnoreCase));   // no absolute path leaks
    }

    [Fact]
    public void A_symbolic_link_out_of_the_theme_folder_is_refused_when_the_platform_allows_creating_one()
    {
        using var files = new ThemeTestFiles();
        string outside = files.Folder("outside");
        System.IO.File.WriteAllBytes(Path.Combine(outside, "logo.png"), ThemeTestFiles.Png(4, 4));
        string theme = files.Theme("t", ThemeTestFiles.Json("t", extra: """ "assets": { "logo": { "path": "linked/logo.png" } } """));
        try { Directory.CreateSymbolicLink(Path.Combine(theme, "linked"), outside); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            // Creating links needs Developer Mode or elevation on Windows: the junction-free path rules are covered above.
            Assert.True(StyledThemeLoader.IsReparsePoint(theme) == false);
            return;
        }
        AssertError(StyledThemeLoader.Load(theme), "symbolic link or junction");
    }

    [Fact]
    public void Corrupt_oversized_and_unsupported_images_are_rejected()
    {
        using var files = new ThemeTestFiles();
        string Logo(string folder, byte[] png)
        {
            files.WriteFile(folder, "logo.png", png);
            return ThemeTestFiles.Json(folder, extra: """ "assets": { "logo": { "path": "logo.png" } } """);
        }
        byte[] good = ThemeTestFiles.Png(8, 8);
        byte[] badCrc = (byte[])good.Clone();
        badCrc[^20] ^= 0x5A;
        AssertError(Load(files, "crc", Logo("crc", badCrc)), "corrupt");
        AssertError(Load(files, "text", Logo("text", "not a png"u8.ToArray())), "not a PNG file");
        AssertError(Load(files, "huge", Logo("huge", ThemeTestFiles.Png(1025, 1))), "at most 1024x1024");
        var big = new byte[StyledPngDecoder.MaxBytes + 1];
        good.CopyTo(big, 0);
        AssertError(Load(files, "bytes", Logo("bytes", big)), "larger than 1024 KiB");
        Assert.True(Load(files, "ok", Logo("ok", good)).IsValid);
        Assert.True(Load(files, "rgb", Logo("rgb", ThemeTestFiles.Png(3, 2, 0xFF0000FF, colorType: 2))).IsValid);
    }

    [Fact]
    public void The_png_decoder_reads_rgba_and_rgb_pixels_exactly()
    {
        StyledThemeImage a = StyledPngDecoder.Decode(ThemeTestFiles.Png(3, 2, 0x11223344));
        Assert.Equal((3, 2), (a.Width, a.Height));
        Assert.Equal(new byte[] { 0x11, 0x22, 0x33, 0x44 }, a.Rgba[..4]);
        StyledThemeImage b = StyledPngDecoder.Decode(ThemeTestFiles.Png(2, 2, 0xAABBCCFF, colorType: 2));
        Assert.Equal(new byte[] { 0xAA, 0xBB, 0xCC, 0xFF }, b.Rgba[^4..]);
        Assert.Equal(a, StyledPngDecoder.Decode(ThemeTestFiles.Png(3, 2, 0x11223344)));   // content equality
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void Fonts_are_checked_by_extension_magic_and_location_and_a_missing_system_font_is_only_a_warning()
    {
        using var files = new ThemeTestFiles();
        files.WriteFile("f", "fake.ttf", "<html>"u8.ToArray());
        AssertError(Load(files, "f", ThemeTestFiles.Json("f", extra: """ "typography": { "uiFont": "fake.ttf" } """)), "is not a TrueType/OpenType font");
        AssertError(Load(files, "g", ThemeTestFiles.Json("g", extra: """ "typography": { "uiFont": "font.woff2" } """)), "expected a .ttf, .otf, .ttc or .tvf file");
        AssertError(Load(files, "h", ThemeTestFiles.Json("h", extra: """ "typography": { "uiFont": "system:../x.ttf" } """)), "'system:' takes a font file name");
        AssertError(Load(files, "i", ThemeTestFiles.Json("i", extra: """ "typography": { "uiFontSemibold": "system:arial.ttf" } """)), "needs typography.uiFont");

        var r = Load(files, "j", ThemeTestFiles.Json("j", extra: """ "typography": { "uiFont": "system:no-such-font-tv20e1.ttf" } """));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        Assert.Null(r.Definition!.Typography!.UiFont);
        Assert.Contains(r.Definition.Warnings, w => w.Contains("not installed"));
    }

    // ── Inheritance and discovery ────────────────────────────────────────────

    [Fact]
    public void Inheritance_resolves_chains_and_reports_missing_bases_cycles_duplicates_and_depth()
    {
        using var files = new ThemeTestFiles();
        files.Theme("a-base", ThemeTestFiles.Json("brand", extra: """ "colors": { "accent": "#010203" }, "decoration": { "corners": "square" } """));
        files.Theme("b-child", ThemeTestFiles.Json("brand-dark", baseTheme: "brand", extra: """ "colors": { "panel": "#000000" } """));
        files.Theme("c-dup", ThemeTestFiles.Json("brand"));
        files.Theme("d-missing", ThemeTestFiles.Json("orphan", baseTheme: "nobody"));
        files.Theme("e-cycle1", ThemeTestFiles.Json("x1", baseTheme: "x2"));
        files.Theme("f-cycle2", ThemeTestFiles.Json("x2", baseTheme: "x1"));
        files.Theme("g-bad", """{ "schemaVersion": 1 }""");
        files.Theme("h-onbad", ThemeTestFiles.Json("on-bad", baseTheme: "orphan"));
        for (int i = 0; i < 10; i++)
            files.Theme($"z{i}", ThemeTestFiles.Json($"deep{i}", baseTheme: i == 0 ? "modern-dark" : $"deep{i - 1}"));

        StyledThemeCatalog c = StyledThemeCatalog.Discover(files.Root);
        StyledTheme child = c.Find("brand-dark")!.Theme!;
        Assert.Equal(0x010203FFu, child.Accent);                   // from brand
        Assert.Equal(0x000000FFu, child.Panel);                    // own
        Assert.Equal(StyledCornerStyle.Square, child.Decoration.Corners);
        Assert.Equal(StyledTheme.Light.Desktop, child.Desktop);     // from modern-light

        Assert.Contains("already defined in folder 'a-base'", c.Entries.Single(e => e.FolderName == "c-dup").Errors[0]);
        Assert.Equal("base theme 'nobody' not found in the themes directory (deploy the theme folder that defines it)", c.Find("orphan")!.Errors[0]);
        Assert.StartsWith("inheritance cycle", c.Find("x1")!.Errors[0]);
        Assert.StartsWith("inheritance cycle", c.Find("x2")!.Errors[0]);
        Assert.Equal("base theme 'orphan' is invalid", c.Find("on-bad")!.Errors[0]);
        Assert.False(c.Entries.Single(e => e.FolderName == "g-bad").IsValid);
        Assert.True(c.Find("deep7")!.IsValid);
        Assert.Contains("deeper than 8", c.Find("deep9")!.Errors[0]);

        // Deterministic: built-ins first, external entries by id; the same input gives the same catalog.
        Assert.Equal(new[] { "classic", "modern-light", "modern-dark" }, c.Entries.Take(3).Select(e => e.Id));
        Assert.Equal(c.Entries.Select(e => e.Id), StyledThemeCatalog.Discover(files.Root).Entries.Select(e => e.Id));
        Assert.Equal(c.Entries.Skip(1 + StyledTheme.BuiltInIds.Length).Select(e => e.Id).Order(StringComparer.Ordinal), c.Entries.Skip(1 + StyledTheme.BuiltInIds.Length).Select(e => e.Id));
    }

    [Fact]
    public void Discovery_reads_one_level_only_skips_dot_folders_and_resolves_the_directory_against_the_app_base()
    {
        using var files = new ThemeTestFiles();
        files.Theme("top", ThemeTestFiles.Json("top"));
        files.Theme(Path.Combine("top", "nested"), ThemeTestFiles.Json("nested"));
        files.Theme(".hidden", ThemeTestFiles.Json("hidden"));
        StyledThemeCatalog c = StyledThemeCatalog.Discover(files.Root);
        Assert.NotNull(c.Find("top"));
        Assert.Null(c.Find("nested"));
        Assert.Null(c.Find("hidden"));

        StyledThemeCatalog none = StyledThemeCatalog.Discover(Path.Combine(files.Root, "absent"));
        Assert.Equal(1 + StyledTheme.BuiltInIds.Length, none.Entries.Count);
        Assert.Contains("does not exist", none.Notes[0]);

        string appBase = Path.Combine(files.Root, "app");
        Assert.Equal(Path.Combine(appBase, "themes"), StyledThemeCatalog.ResolveDirectory(null, appBase));
        Assert.Equal(Path.Combine(appBase, "brand", "themes"), StyledThemeCatalog.ResolveDirectory("brand/themes", appBase));
        Assert.Equal(Path.GetFullPath(files.Root), StyledThemeCatalog.ResolveDirectory(files.Root, appBase));
        // Relative values resolve under the application base, never the process current directory (which differs here).
        Assert.NotEqual(Path.GetFullPath(Environment.CurrentDirectory), appBase);
        Assert.Equal(Path.Combine(appBase, "x"), StyledThemeCatalog.ResolveDirectory("x", appBase));
        Assert.StartsWith(Path.GetFullPath(AppContext.BaseDirectory), StyledThemeCatalog.ResolveDirectory("rel"), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Low_contrast_brand_colours_are_reported_as_warnings_not_errors()
    {
        using var files = new ThemeTestFiles();
        files.Theme("low", ThemeTestFiles.Json("low", extra: """ "colors": { "text": "#C0C0C0", "panel": "#FFFFFF" } """));
        StyledThemeEntry e = StyledThemeCatalog.Discover(files.Root).Find("low")!;
        Assert.True(e.IsValid);
        Assert.Contains(e.Warnings, w => w.StartsWith("low contrast: text on panel"));
        Assert.Empty(StyledThemeCatalog.ContrastWarnings(StyledTheme.Light));
        Assert.Empty(StyledThemeCatalog.ContrastWarnings(StyledTheme.Dark));
    }

    // ── Runtime manager ──────────────────────────────────────────────────────

    [Fact]
    public void Switching_light_dark_external_light_applies_one_immutable_theme_per_step()
    {
        using var files = new ThemeTestFiles();
        files.Theme("acme", ThemeTestFiles.Json("acme", name: "ACME", extra: """ "colors": { "accent": "#0E7C7B" } """));
        var target = new ThemeTestFiles.Target();
        var m = new StyledThemeManager(target, files.Root);
        Assert.Equal("classic", m.ActiveId);
        Assert.Equal(1, m.DiskScans);

        Assert.True(m.Apply("light").Success);
        Assert.True(m.Apply("modern-dark").Success);
        Assert.True(m.Apply("acme").Success);
        Assert.True(m.CanReload);
        Assert.True(m.Apply("modern-light").Success);
        Assert.False(m.CanReload);
        Assert.True(m.Apply("classic").Success);
        Assert.Equal(new StyledTheme?[] { StyledTheme.Light, StyledTheme.Dark, m.Catalog.Find("acme")!.Theme, StyledTheme.Light, null }, target.Applied);
        Assert.Equal(1, m.DiskScans);                         // switching never reads the disk

        StyledThemeResult missing = m.Apply("nope");
        Assert.False(missing.Success);
        Assert.Equal(5, target.Applied.Count);                // nothing applied
    }

    [Fact]
    public void Reload_is_explicit_and_a_failed_reload_keeps_the_last_good_theme()
    {
        using var files = new ThemeTestFiles();
        string dir = files.Theme("acme", ThemeTestFiles.Json("acme", extra: """ "colors": { "accent": "#111111" } """));
        var target = new ThemeTestFiles.Target();
        var m = new StyledThemeManager(target, files.Root);
        m.Apply("acme");
        StyledTheme first = m.ActiveTheme!;

        // Changing the file does nothing by itself: no watcher, no polling.
        System.IO.File.WriteAllText(Path.Combine(dir, "theme.json"), ThemeTestFiles.Json("acme", extra: """ "colors": { "accent": "#222222" } """));
        Thread.Sleep(50);
        Assert.Same(first, m.ActiveTheme);
        Assert.Equal(1, m.DiskScans);
        Assert.Single(target.Applied);

        // Explicit reload: validated, resolved, swapped.
        StyledThemeResult ok = m.ReloadActive();
        Assert.True(ok.Success, ok.Message);
        Assert.Equal(0x222222FFu, m.ActiveTheme!.Accent);
        StyledTheme second = m.ActiveTheme;

        // Unchanged file: an equal theme, the live instance is kept (no reprojection, no texture upload).
        Assert.Contains("unchanged", m.ReloadActive().Message);
        Assert.Same(second, m.ActiveTheme);

        // Broken file: the reload fails, the last good theme stays active and is not re-applied.
        System.IO.File.WriteAllText(Path.Combine(dir, "theme.json"), """{ "schemaVersion": 1, "id": "acme", "name": "A", "baseTheme": "modern-light", "colors": { "accent": "blue" } }""");
        int applied = target.Applied.Count;
        StyledThemeResult bad = m.ReloadActive();
        Assert.False(bad.Success);
        Assert.Contains("keeping the last good version", bad.Message);
        Assert.Same(second, m.ActiveTheme);
        Assert.Equal(applied, target.Applied.Count);

        // Removed folder: also last-known-good.
        Directory.Delete(dir, true);
        Assert.False(m.ReloadActive().Success);
        Assert.Same(second, m.ActiveTheme);
        Assert.Equal(5, m.DiskScans);                         // exactly one scan per explicit reload

        // Built-ins cannot be reloaded.
        m.Apply("modern-dark");
        Assert.False(m.ReloadActive().Success);
    }

    [Fact]
    public void A_theme_on_an_unsupported_backend_reports_a_clear_non_fatal_status()
    {
        var target = new ThemeTestFiles.Target { UnavailableReason = "this GPU backend has no shader pipeline (CPU compositing): classic cells are shown" };
        var m = new StyledThemeManager(target, themesDirectory: null);
        StyledThemeResult r = m.Apply("modern-dark");
        Assert.True(r.Success);
        Assert.Contains("Not shown: this GPU backend has no shader pipeline", r.Message);
        Assert.Equal(0, m.DiskScans);                         // no directory: no disk access at all
        Assert.False(m.Rescan().Success);
    }

    [Fact]
    public void Configured_external_style_ids_are_kept_raw_and_resolved_by_the_driver_not_the_parser()
    {
        var warnings = new StringWriter();
        Assert.Null(SDLGpuOptions.ParseStyle("acme-example", warnings));   // the parser alone does not know external themes
        var o = new SDLGpuOptions { StyleId = "acme-example" };
        Assert.True(o.StyleNamesExternalTheme);
        Assert.False(new SDLGpuOptions { StyleId = "classic" }.StyleNamesExternalTheme);
        Assert.False(new SDLGpuOptions { StyleId = "dark", Style = StyledTheme.Dark }.StyleNamesExternalTheme);
    }

    // ── No file watching anywhere in the theme engine ────────────────────────

    [Fact]
    public void The_theme_engine_and_tvdemo_theme_menu_contain_no_file_watching_polling_or_timers()
    {
        string root = RepositoryRoot();
        string sdl = Path.Combine(root, "src", "TSharpVision.Drivers.SDL");
        IEnumerable<string> sources = Directory.GetFiles(Path.Combine(sdl, "Gpu", "Styled", "Themes"), "*.cs")
            .Append(Path.Combine(sdl, "Gpu", "SDLGpuDriver.Themes.cs"))
            .Append(Path.Combine(root, "samples", "TSharpVision.Samples.TVDemo", "ThemeMenu.cs"))
            // TV20e-4: the public capability and TVDemo's adapter over it replace SdlDemoThemeController.cs.
            .Append(Path.Combine(root, "samples", "TSharpVision.Samples.TVDemo", "PresentationThemeController.cs"))
            .Append(Path.Combine(root, "src", "TSharpVision", "Drivers", "IPresentationThemeService.cs"));
        foreach (string file in sources)
        {
            string text = System.IO.File.ReadAllText(file);
            foreach (string forbidden in new[] { "FileSystemWatcher", "NotifyFilter", "System.Threading.Timer", "PeriodicTimer",
                         "new Timer(", "Task.Delay", "Thread.Sleep", "LastWriteTime", "Changed +=" })
                Assert.False(text.Contains(forbidden, StringComparison.Ordinal), $"{Path.GetFileName(file)} contains {forbidden}");
        }
    }

    // ── Shipped samples ──────────────────────────────────────────────────────

    [Fact]
    public void The_shipped_example_themes_are_valid()
    {
        string themes = Path.Combine(RepositoryRoot(), "themes");
        StyledThemeCatalog c = StyledThemeCatalog.Discover(themes);
        StyledThemeEntry acme = c.Find("acme-example")!;
        Assert.True(acme.IsValid, string.Join("; ", acme.Errors));
        Assert.NotNull(acme.Theme!.Logo);
        Assert.Equal("modern-light", acme.Theme.BaseId);
        StyledThemeEntry fixture = c.Find("square-bevel-fixture")!;
        Assert.True(fixture.IsValid, string.Join("; ", fixture.Errors));
        Assert.Equal(StyledButtonStyle.Bevel, fixture.Theme!.Decoration.Buttons);
        Assert.Empty(fixture.Warnings);
        Assert.DoesNotContain(acme.Warnings, w => w.StartsWith("low contrast"));
    }
}
