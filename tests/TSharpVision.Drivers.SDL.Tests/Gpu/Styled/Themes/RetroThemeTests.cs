using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-2, device-free: the Bevel fixture family and the lined themes (the TV20-R3d fixture; Atari ST GEM while it is there), the new generic decorations and title
/// typography (parsing, validation, defaults, inheritance), the one-row title band, theme independence of the semantic
/// side, contrast, and the shelf packing of mixed-height text runs.
/// </summary>
[Collection("SDL initialization")]
public sealed class RetroThemeTests
{
    private const int CellW = StyledClassicParityTests.CellW, CellH = StyledClassicParityTests.CellH;

    private static readonly StyledTheme[] Retro = [PackagedThemes.Bevel, .. PackagedThemes.LinedThemes];

    private static (StyledInstanceBatch Batch, StyledProjectionInput Input, FakeTextRasterizer Text) Project(SemanticSnapshot s,
        StyledTheme theme, float density = 1f, int hoverX = -1, int hoverY = -1)
    {
        var raster = new FakeTextRasterizer();
        var input = new StyledProjectionInput { Text = new StyledTextAtlas(raster), HoverX = hoverX, HoverY = hoverY };
        var owners = new int[s.Columns * s.Rows];
        CellTreatmentMask.BuildModel(s, new byte[owners.Length], owners);
        input.Owners = owners;
        var batch = new StyledInstanceBatch();
        StyledSceneProjection.Project(s, (int)(CellW * density), (int)(CellH * density), density, theme, input, batch);
        return (batch, input, raster);
    }

    private static StyledThemeLoadResult Load(ThemeTestFiles files, string folder, string json) =>
        StyledThemeLoader.Load(files.Theme(folder, json));

    // ── Catalog and ids ─────────────────────────────────────────────────────

    [Fact]
    public void Built_ins_are_only_modern_and_the_retro_families_are_reloadable_data_themes()
    {
        // TV20e-7: the driver keeps Classic and the two Modern themes; Bevel fixture and the others are external data folders.
        StyledThemeCatalog c = StyledThemeCatalog.BuiltInOnly();
        Assert.Equal(["classic", "modern-light", "modern-dark"], c.Entries.Select(e => e.Id));
        Assert.Equal(["Classic", "Modern Light", "Modern Dark"], c.Entries.Select(e => e.Name));
        Assert.All(c.Entries, e => Assert.Equal(StyledThemeSource.BuiltIn, e.Source));
        Assert.Null(c.Find("fixture-bevel"));
        Assert.Null(c.Find("atari-st-gem"));
        Assert.False(StyledTheme.IsReservedId("fixture-bevel"));
        Assert.False(StyledTheme.IsReservedId("atari-st-gem"));
        Assert.All(Retro, t => Assert.False(string.IsNullOrEmpty(t.Description)));
        Assert.All(Retro, t => Assert.Equal((StyledThemeSource.External, "modern-light"), (t.Source, t.BaseId)));
        Assert.Equal("", StyledTheme.Light.Description);

        // Without their folders they are simply not available (no disk read without a themes directory) ...
        var none = new StyledThemeManager(new ThemeTestFiles.Target(), null);
        Assert.False(none.Apply("fixture-bevel").Success);
        Assert.Equal(0, none.DiskScans);
        // ... and from the shipped data they apply under the same ids (case-insensitive) and are reloadable.
        var manager = new StyledThemeManager(new ThemeTestFiles.Target(), PackagedThemes.Directory);
        Assert.True(manager.Apply("fixture-bevel").Success);
        Assert.True(manager.CanReload);
        Assert.Equal(PackagedThemes.Bevel, manager.ActiveTheme);
        Assert.True(manager.Apply(" FIXTURE-LIGHTS ").Success);
        Assert.Equal("fixture-lights", manager.ActiveId);
        Assert.True(manager.CanReload);
    }

    /// <summary>
    /// TV20e-2 kept the modern built-ins on every TV20e-1 default. TV20e-2a deliberately moves them to the full-row,
    /// ink-centred title band (TV20d weights) and four-sided list frames; every other new decoration keeps its TV20e-1
    /// default, and the record defaults are still the TV20e-1 presentation.
    /// </summary>
    [Fact]
    public void Tv20e1_themes_keep_every_new_decoration_and_typography_default()
    {
        foreach (StyledTheme t in new[] { StyledTheme.Light, StyledTheme.Dark })
        {
            Assert.Same(StyledDecoration.Modern, t.Decoration);
            Assert.Equal(new StyledDecoration { TitleBar = StyledTitleBarStyle.FullRow, ListFrame = StyledListFrameStyle.Inset }, t.Decoration);
            Assert.True(t.Typography.HasTitleStyle);
            Assert.False(t.Typography.HasTitleFace);
            Assert.Equal(StyledTitleWeight.ActiveSemibold, t.Typography.TitleWeight);
            Assert.Equal(StyledTitleCentering.Ink, t.Typography.TitleCentering);
            Assert.Null(t.Typography.TitleSizeScale);
            Assert.Equal(StyledTextRendering.Smooth, t.Typography.Rendering);
            Assert.False(t.Typography.CellFont);
            Assert.Null(t.Metrics.ShadowOffset);
            Assert.Equal(t.Desktop, t.DesktopPattern);
        }
        var d = new StyledDecoration();
        Assert.Equal(StyledTitleBarStyle.Panel, d.TitleBar);
        Assert.Equal(StyledTitleFill.Solid, d.TitleFill);
        Assert.Equal(StyledWindowFrameStyle.Hairline, d.WindowFrame);
        Assert.Equal(StyledFieldStyle.Flat, d.Fields);
        Assert.Equal(StyledScrollBarStyle.Rounded, d.ScrollBars);
        Assert.Equal(StyledFocusStyle.Ring, d.Focus);
        Assert.Equal(StyledDesktopPattern.None, d.DesktopPattern);
        Assert.Equal(StyledWindowButtonPlacement.Center, d.WindowButtonPlacement);
        Assert.Equal(StyledListFrameStyle.Outset, d.ListFrame);
        Assert.False(new StyledTypography().HasTitleStyle);

        // The shipped TV20e-1 samples inherit the TV20e-2a modern title and list frame from modern-light (documented
        // implicit change); their explicit keys are untouched.
        StyledThemeCatalog c = StyledThemeCatalog.Discover(PackagedThemes.Directory);
        StyledTheme acme = c.Find("fixture-brand")!.Theme!, fixture = c.Find("square-bevel-fixture")!.Theme!;
        Assert.Equal(StyledDecoration.Modern with { }, acme.Decoration);
        Assert.True(acme.Typography.HasTitleStyle);
        Assert.False(acme.Typography.HasTitleFace);
        Assert.Equal(0.92f, acme.Typography.SizeScale);
        Assert.Equal(StyledTitleBarStyle.FullRow, fixture.Decoration.TitleBar);
        Assert.Equal(StyledListFrameStyle.Inset, fixture.Decoration.ListFrame);
        Assert.Equal(StyledTitleAlignment.Left, fixture.Decoration.TitleAlignment);
        Assert.Equal(StyledCornerStyle.Square, fixture.Decoration.Corners);
        Assert.Equal(StyledFocusStyle.Ring, fixture.Decoration.Focus);
    }

    // ── Parsing, validation, inheritance ────────────────────────────────────

    [Fact]
    public void Every_new_decoration_value_parses_and_round_trips_through_resolution()
    {
        using var files = new ThemeTestFiles();
        const string deco = """
            "decoration": { "titleBar": "fullRow", "titleFill": "lines", "windowFrame": "sizing", "windowButtons": "bevel",
              "closeIcon": "bar", "zoomIcon": "nested", "buttons": "outline", "defaultButton": "border", "fields": "sunken",
              "checkBoxes": "plain", "checkMark": "fill", "scrollBars": "boxed", "arrows": "triangle", "focus": "dotted",
              "barHighlight": "inverse", "desktopPattern": "checker", "windowButtonPlacement": "edge", "listFrame": "inset" },
            "metrics": { "shadowOffset": 3 },
            "colors": { "desktopPattern": "#123456" },
            "typography": { "uiFont": "cell", "rendering": "crisp", "titleSizeScale": 0.85, "titleWeight": "semibold",
              "titleCentering": "ink", "titleOffset": -1.5 }
            """;
        StyledThemeLoadResult r = Load(files, "all", ThemeTestFiles.Json("all", extra: deco));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        StyledTheme t = StyledThemeCatalog.Build([r], files.Root, []).Find("all")!.Theme!;
        StyledDecoration d = t.Decoration;
        Assert.Equal(StyledTitleBarStyle.FullRow, d.TitleBar);
        Assert.Equal(StyledTitleFill.Lines, d.TitleFill);
        Assert.Equal(StyledWindowFrameStyle.Sizing, d.WindowFrame);
        Assert.Equal(StyledWindowButtonStyle.Bevel, d.WindowButtons);
        Assert.Equal(StyledCloseIcon.Bar, d.CloseIcon);
        Assert.Equal(StyledZoomIcon.Nested, d.ZoomIcon);
        Assert.Equal(StyledButtonStyle.Outline, d.Buttons);
        Assert.Equal(StyledDefaultButtonStyle.Border, d.DefaultButton);
        Assert.Equal(StyledFieldStyle.Sunken, d.Fields);
        Assert.Equal(StyledCheckBoxStyle.Plain, d.CheckBoxes);
        Assert.Equal(StyledCheckMarkStyle.Fill, d.CheckMark);
        Assert.Equal(StyledScrollBarStyle.Boxed, d.ScrollBars);
        Assert.Equal(StyledArrowStyle.Triangle, d.Arrows);
        Assert.Equal(StyledFocusStyle.Dotted, d.Focus);
        Assert.Equal(StyledBarHighlightStyle.Inverse, d.BarHighlight);
        Assert.Equal(StyledDesktopPattern.Checker, d.DesktopPattern);
        Assert.Equal(StyledWindowButtonPlacement.Edge, d.WindowButtonPlacement);
        Assert.Equal(StyledListFrameStyle.Inset, d.ListFrame);
        Assert.Equal(3f, t.Metrics.ShadowOffset);
        Assert.Equal(0x123456FFu, t.DesktopPattern);
        StyledTypography y = t.Typography;
        Assert.True(y.CellFont);
        Assert.Null(y.RegularPath);
        Assert.Equal(StyledTextRendering.Crisp, y.Rendering);
        Assert.Equal(0.85f, y.TitleSizeScale);
        Assert.Equal(StyledTitleWeight.Semibold, y.TitleWeight);
        Assert.Equal(StyledTitleCentering.Ink, y.TitleCentering);
        Assert.Equal(-1.5f, y.TitleOffset);
        Assert.True(y.HasTitleStyle);
        // Every new token and key is in the editor schema.
        string schema = File.ReadAllText(PackagedThemes.SchemaPath);
        foreach (string key in new[] { "\"desktopPattern\"", "\"shadowOffset\"", "\"titleBar\"", "\"titleFill\"", "\"windowFrame\"",
                     "\"closeIcon\"", "\"zoomIcon\"", "\"defaultButton\"", "\"fields\"", "\"checkBoxes\"", "\"scrollBars\"", "\"arrows\"",
                     "\"focus\"", "\"barHighlight\"", "\"rendering\"", "\"titleSizeScale\"", "\"titleWeight\"", "\"titleCentering\"",
                     "\"titleOffset\"", "\"outline\"", "\"fill\"", "\"windowButtonPlacement\"", "\"listFrame\"", "\"activeSemibold\"",
                     "\"outset\"", "\"inset\"", "\"edge\"" })
            Assert.Contains(key, schema);
    }

    [Theory]
    [InlineData(""" "decoration": { "titleBar": "half" } """, "titleBar: expected one of panel, fullRow")]
    [InlineData(""" "decoration": { "titleFill": "dots" } """, "titleFill: expected one of")]
    [InlineData(""" "decoration": { "windowFrame": 2 } """, "windowFrame: expected one of")]
    [InlineData(""" "decoration": { "zoomIcon": "circle" } """, "zoomIcon: expected one of")]
    [InlineData(""" "decoration": { "buttons": "glass" } """, "buttons: expected one of flat, bevel, outline")]
    [InlineData(""" "decoration": { "focus": "glow" } """, "focus: expected one of")]
    [InlineData(""" "decoration": { "desktopPattern": "image" } """, "desktopPattern: expected one of")]
    [InlineData(""" "decoration": { "titleHatching": "lines" } """, "unknown decoration")]
    [InlineData(""" "metrics": { "shadowOffset": 17 } """, "shadowOffset: expected a number from 0 to 16")]
    [InlineData(""" "metrics": { "shadowOffset": -1 } """, "shadowOffset: expected a number from 0 to 16")]
    [InlineData(""" "typography": { "titleSizeScale": 0.5 } """, "titleSizeScale: expected a number from 0.6 to 1")]
    [InlineData(""" "typography": { "titleSizeScale": 1.2 } """, "titleSizeScale: expected a number from 0.6 to 1")]
    [InlineData(""" "typography": { "titleOffset": 5 } """, "titleOffset: expected a number from -4 to 4")]
    [InlineData(""" "typography": { "titleOffset": "up" } """, "titleOffset: expected a number")]
    [InlineData(""" "typography": { "titleWeight": "bold" } """, "titleWeight: expected one of regular, semibold, activeSemibold")]
    [InlineData(""" "decoration": { "listFrame": "box" } """, "listFrame: expected one of outset, inset")]
    [InlineData(""" "decoration": { "listFrame": 1 } """, "listFrame: expected one of")]
    [InlineData(""" "decoration": { "windowButtonPlacement": "top" } """, "windowButtonPlacement: expected one of center, edge")]
    [InlineData(""" "typography": { "titleCentering": "baseline" } """, "titleCentering: expected one of line, ink")]
    [InlineData(""" "typography": { "rendering": "aliased" } """, "rendering: expected one of smooth, crisp")]
    [InlineData(""" "typography": { "uiFont": "cell", "uiFontSemibold": "system:arial.ttf" } """, "cannot be combined with uiFont")]
    [InlineData(""" "typography": { "titleFont": "system:arial.ttf" } """, "typography.titleFont: unknown key")]
    public void Invalid_new_values_are_rejected_with_a_clear_message(string extra, string message)
    {
        using var files = new ThemeTestFiles();
        StyledThemeLoadResult r = Load(files, "bad", ThemeTestFiles.Json("bad", extra: extra));
        Assert.False(r.IsValid);
        Assert.Contains(r.Errors, e => e.Contains(message, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("fixture-lined")]
    [AtariInlineData("atari-st-gem")]
    public void External_themes_inherit_the_retro_families_and_override_branding_and_title_metrics_by_data_only(string lined)
    {
        using var files = new ThemeTestFiles();
        StyledThemeLoadResult w = Load(files, "w", ThemeTestFiles.Json("brand-w", "fixture-bevel",
            """ "colors": { "titleActive": "#006A6A" }, "typography": { "titleSizeScale": 0.9 } """));
        StyledThemeLoadResult g = Load(files, "g", ThemeTestFiles.Json("brand-g", lined,
            """ "colors": { "accent": "#202020" }, "decoration": { "desktopPattern": "none" } """));
        // A second level over the first: inherits the retro family through an external theme.
        StyledThemeLoadResult w2 = Load(files, "w2", ThemeTestFiles.Json("brand-w2", "brand-w", """ "typography": { "titleOffset": 1 } """));
        StyledThemeCatalog c = StyledThemeCatalog.Build([w, g, w2, .. PackagedThemes.Data], files.Root, []);

        StyledTheme bw = c.Find("brand-w")!.Theme!;
        Assert.Equal("fixture-bevel", bw.BaseId);
        Assert.Equal(0x006A6AFFu, bw.TitleActive);
        Assert.Equal(PackagedThemes.Bevel.Panel, bw.Panel);
        Assert.Equal(PackagedThemes.Bevel.Decoration, bw.Decoration);
        Assert.Equal(PackagedThemes.Bevel.Metrics, bw.Metrics);
        // Typography merges per key: the title size changes, the font, rendering and title placement are inherited.
        Assert.Equal(0.9f, bw.Typography.TitleSizeScale);
        Assert.Equal(PackagedThemes.Bevel.Typography.RegularPath, bw.Typography.RegularPath);
        Assert.Equal(StyledTextRendering.Crisp, bw.Typography.Rendering);
        Assert.Equal(StyledTitleWeight.Semibold, bw.Typography.TitleWeight);
        Assert.Equal(StyledTitleCentering.Ink, bw.Typography.TitleCentering);
        Assert.Equal("", bw.Description);

        StyledTheme bw2 = c.Find("brand-w2")!.Theme!;
        Assert.Equal(0.9f, bw2.Typography.TitleSizeScale);
        Assert.Equal(1f, bw2.Typography.TitleOffset);
        Assert.Equal(0x006A6AFFu, bw2.TitleActive);

        StyledTheme bg = c.Find("brand-g")!.Theme!;
        Assert.Equal(StyledDesktopPattern.None, bg.Decoration.DesktopPattern);
        Assert.Equal(StyledTitleFill.Lines, bg.Decoration.TitleFill);
        Assert.Equal(PackagedThemes.Get(lined).Typography.RegularPath, bg.Typography.RegularPath); // the parent's file
        Assert.Equal(3f, bg.Metrics.ShadowOffset);

        // Setting uiFont on a cell-font family switches it to that font (the cell font flag is replaced, not merged).
        StyledThemeLoadResult cell = Load(files, "cell", ThemeTestFiles.Json("brand-cell", lined,
            """ "typography": { "uiFont": "cell" } """));
        StyledTheme bc = StyledThemeCatalog.Build([cell, .. PackagedThemes.Data], files.Root, []).Find("brand-cell")!.Theme!;
        Assert.True(bc.Typography.CellFont);
        Assert.Null(bc.Typography.RegularPath);
        StyledThemeLoadResult g2 = Load(files, "g2", ThemeTestFiles.Json("brand-g2", "brand-cell",
            """ "typography": { "uiFont": "system:no-such-font-tv20e2.ttf" } """));
        StyledTheme bg2 = StyledThemeCatalog.Build([g2, cell, .. PackagedThemes.Data], files.Root, []).Find("brand-g2")!.Theme!;
        Assert.False(bg2.Typography.CellFont);
        Assert.Null(bg2.Typography.RegularPath);           // missing system font: the system UI font (warning)
        Assert.Equal(StyledTitleCentering.Ink, bg2.Typography.TitleCentering);
    }

    [Fact]
    public void The_bevel_branding_sample_is_valid_warning_free_and_inherits_the_family()
    {
        StyledThemeCatalog c = StyledThemeCatalog.Discover(PackagedThemes.Directory);
        StyledThemeEntry e = c.Find("fixture-bevel-child")!;
        Assert.True(e.IsValid, string.Join("; ", e.Errors));
        Assert.Empty(e.Warnings);
        Assert.Equal("fixture-bevel", e.Theme!.BaseId);
        Assert.Equal(PackagedThemes.Bevel.Decoration, e.Theme.Decoration);
        Assert.Equal(0.9f, e.Theme.Typography.TitleSizeScale);
    }

    // ── Projection: one-row title band, gadgets, theme independence ────────

    [Theory]
    [InlineData(1f)]
    [InlineData(2f)]
    public void Title_band_caption_and_buttons_stay_inside_the_one_title_row(float density)
    {
        using var scene = new ModernDialogScene().Populate();
        SemanticSnapshot s = scene.Capture();
        int cw = (int)(CellW * density), ch = (int)(CellH * density);
        foreach (StyledTheme theme in Retro)
        {
            var (b, _, _) = Project(s, theme, density);
            StyledShapeInstance[] all = b.Instances.ToArray();
            for (int n = 0; n < s.Nodes.Length; n++)
            {
                ref readonly SemanticNode node = ref s.Nodes[n];
                if (node.Role != SemanticRole.Frame) continue;
                bool active = (node.State & SemanticState.Active) != 0;
                float rowTop = node.Bounds.Y * ch, rowBottom = rowTop + ch;
                uint surface = active ? theme.TitleActive : theme.TitleInactive;
                // The painted band: the title-surface rectangles (or striped pattern) whose top is in the title row.
                StyledShapeInstance[] band = all.Where(x => (x.FillRgba == surface || x.StrokeRgba == theme.TitleSeparator && x.ShapeKind == StyledShapeKind.Pattern)
                    && x.Y0 >= rowTop && x.Y0 < rowBottom && x.X1 - x.X0 > 4 * cw && x.ClipY1 <= rowBottom + 0.5f).ToArray();
                Assert.NotEmpty(band);
                foreach (StyledShapeInstance x in band)
                {
                    Assert.True(x.Y1 <= rowBottom, $"{theme.Id}: band leaves the title row ({x.Y1} > {rowBottom})");
                    // Full-row band: at least 3/4 of the row (the selected list row covers the row less 1 px each side).
                    Assert.True(x.Y1 - x.Y0 >= 0.75f * ch, $"{theme.Id}: band only {x.Y1 - x.Y0} of {ch} px");
                }
                // Window buttons: every overlay drawn in a button part is clipped to that part's visible cells.
                // TV20e-2b: a frame-placed box is clipped to the frame's title-row cells around its part (GadgetReach),
                // where the styled pointer router makes exactly its drawn pixels act.
                foreach (SemanticPart part in s.PartsOf(node))
                {
                    if (part.Role is not (SemanticRole.CloseButton or SemanticRole.ZoomButton)) continue;
                    CellRect area = theme.Decoration.WindowButtonPlacement == StyledWindowButtonPlacement.Frame
                        ? StyledChromeGeometry.GadgetReach(part.Bounds) : part.Bounds;
                    var px = new StyledSceneProjection.PxRect(area.X * cw, area.Y * ch, area.Right * cw, area.Bottom * ch);
                    StyledShapeInstance[] mine = b.Overlay.ToArray().Where(x => x.X0 >= px.X0 - 1 && x.X1 <= px.X1 + 1 && x.Y0 >= rowTop && x.Y1 <= rowBottom).ToArray();
                    Assert.NotEmpty(mine);
                    Assert.All(mine, x => Assert.True(x.ClipX0 >= px.X0 && x.ClipX1 <= px.X1 && x.ClipY0 >= px.Y0 && x.ClipY1 <= px.Y1));
                }
            }
            // Caption quads of every title row stay inside that row (when the run fits a row: the fake's run is 20 px).
            foreach (StyledTextQuad q in ch >= 20 ? b.Text : default)
            {
                int row = (int)(q.ClipY0 / ch);
                Assert.True(q.Y0 >= row * ch - 0.01f || q.Y1 <= q.ClipY0, $"{theme.Id}: text above its row");
            }
        }
    }

    [Fact]
    public void A_long_caption_is_ellipsized_between_the_window_buttons_in_both_families()
    {
        using var scene = new ModernDialogScene().Populate();
        var w = new TWindow(new TRect(60, 18, 84, 26), "A very long localised window title that cannot fit at all", 3);
        scene.App.DeskTop!.Insert(w);
        scene.App.Redraw();
        SemanticSnapshot s = scene.Capture();
        int idx = Enumerable.Range(0, s.Nodes.Length).First(i => s.Nodes[i].Role == SemanticRole.Frame
            && s.Nodes[i].Content?.Text?.StartsWith("A very long") == true);
        SemanticNode frame = s.Nodes[idx];
        float rowTop = frame.Bounds.Y * CellH;
        foreach (StyledTheme theme in Retro)
        {
            var (b, _, raster) = Project(s, theme);
            Assert.Contains(raster.Runs, r => r.Weight == StyledFontWeight.Title && r.Text.StartsWith("A very long"));
            StyledTextQuad[] caption = b.Text.ToArray().Where(q => q.ClipY0 >= rowTop && q.ClipY1 <= rowTop + CellH
                && q.ClipX0 >= frame.Bounds.X * CellW && q.ClipX1 <= frame.Bounds.Right * CellW).ToArray();
            Assert.NotEmpty(caption);
            foreach (SemanticPart part in s.PartsOf(frame))
            {
                if (part.Role is not (SemanticRole.CloseButton or SemanticRole.ZoomButton)) continue;
                float bx0 = part.Bounds.X * CellW, bx1 = part.Bounds.Right * CellW;
                Assert.All(caption, q => Assert.True(q.X1 <= bx0 || q.X0 >= bx1, $"{theme.Id}: caption overlaps a window button"));
            }
        }
    }

    [Fact]
    public void Retro_families_change_only_presentation_never_the_mask_text_runs_caret_or_secrets()
    {
        using var scene = new ModernDialogScene().Populate();
        SemanticSnapshot s = scene.Capture();
        var (modern, mi, mr) = Project(s, StyledTheme.Light);
        var mask = new byte[s.Columns * s.Rows];
        CellTreatmentMask.BuildStyled(s, mask, textAvailable: true);
        foreach (StyledTheme theme in Retro)
        {
            var (b, i, r) = Project(s, theme);
            var m = new byte[mask.Length];
            CellTreatmentMask.BuildStyled(s, m, textAvailable: true);
            Assert.Equal(mask, m);
            Assert.Equal(mi.CaretRegions, i.CaretRegions);
            // Same strings rasterised (titles in the title face): the theme never adds, drops or alters model text.
            Assert.Equal(mr.Requests.Order(), r.Requests.Order());
            Assert.DoesNotContain(r.Requests, t => t.Contains(ModernDialogScene.Secret));
            float gw = s.Columns * CellW, gh = s.Rows * CellH;
            Assert.All(b.Instances.ToArray(), x => Assert.True(x.ClipX0 >= 0 && x.ClipY0 >= 0 && x.ClipX1 <= gw && x.ClipY1 <= gh));
            Assert.NotEqual(ThemeProjectionDigest.Of(modern, mi), ThemeProjectionDigest.Of(b, i));
        }
        // Bevel fixture: no soft shadows, no rounded shapes beyond radio circles, bevel edges, dotted focus in the pattern kind.
        var (w, _, _) = Project(s, PackagedThemes.Bevel);
        StyledShapeInstance[] wi = w.Instances.ToArray();
        Assert.DoesNotContain(wi, x => x.ShapeKind == StyledShapeKind.Shadow);
        Assert.Contains(wi, x => x.FillRgba == PackagedThemes.Bevel.BevelLight);
        // The focused field shows its accent inner line; a focused button and check item get the dotted rectangle.
        Assert.Contains(w.Underlay.ToArray(), x => x.StrokeRgba == PackagedThemes.Bevel.Accent && x.FillA == 0);
        scene.Dialog.SetCurrent(scene.Ok, TView.selectMode.normalSelect);
        var (wf, _, _) = Project(scene.Capture(), PackagedThemes.Bevel);
        Assert.Equal(4, wf.Overlay.ToArray().Count(x => x.ShapeKind == StyledShapeKind.Pattern && x.StrokeRgba == PackagedThemes.Bevel.FocusRing));
        scene.Dialog.SetCurrent(scene.Options, TView.selectMode.normalSelect);
        var (wc, _, _) = Project(scene.Capture(), PackagedThemes.Bevel);
        Assert.Equal(4, wc.Overlay.ToArray().Count(x => x.ShapeKind == StyledShapeKind.Pattern && x.StrokeRgba == PackagedThemes.Bevel.FocusRing));
        scene.Dialog.SetCurrent(scene.Name, TView.selectMode.normalSelect);
        Assert.Contains(wi, x => x.FillRgba == PackagedThemes.Bevel.TitleActive);
        // Lined: striped title, dithered desktop, hard shadows, no soft shadows.
        foreach (StyledTheme lined in PackagedThemes.LinedThemes)
        {
            var (g, _, _) = Project(s, lined);
            StyledShapeInstance[] gi = g.Instances.ToArray();
            Assert.Contains(gi, x => x.ShapeKind == StyledShapeKind.Pattern && x.Radius == (float)StyledPattern.Lines);
            Assert.Contains(gi, x => x.ShapeKind == StyledShapeKind.Pattern && x.Radius == (float)StyledPattern.Checker
                && x.StrokeRgba == lined.DesktopPattern);
            Assert.DoesNotContain(gi, x => x.ShapeKind == StyledShapeKind.Shadow);
        }
    }

    [Fact]
    public void Retro_projection_allocates_nothing_once_warm()
    {
        using var scene = new ModernDialogScene().Populate();
        SemanticSnapshot s = scene.Capture();
        foreach (StyledTheme theme in Retro)
        {
            var input = new StyledProjectionInput { Text = new StyledTextAtlas(new FakeTextRasterizer()) };
            var owners = new int[s.Columns * s.Rows];
            CellTreatmentMask.BuildModel(s, new byte[owners.Length], owners);
            input.Owners = owners;
            var batch = new StyledInstanceBatch();
            for (int i = 0; i < 3; i++) StyledSceneProjection.Project(s, CellW, CellH, 1f, theme, input, batch);
            Assert.Equal(0, AllocationMeter.Measure(() =>
            {
                for (int i = 0; i < 20; i++) StyledSceneProjection.Project(s, CellW, CellH, 1f, theme, input, batch);
            }));
        }
    }

    [Fact]
    public void Hover_pressed_and_default_states_are_distinct_in_both_families()
    {
        using var scene = new ModernDialogScene().Populate();
        SemanticSnapshot rest = scene.Capture();
        TPoint cancel = scene.Cancel.MakeGlobal(new TPoint(4, 0));
        scene.Ok.DrawState(true);
        SemanticSnapshot pressed = scene.Capture();
        foreach (StyledTheme theme in Retro)
        {
            var (r0, i0, _) = Project(rest, theme);
            var (r1, i1, _) = Project(rest, theme, hoverX: cancel.x, hoverY: cancel.y);
            var (r2, i2, _) = Project(pressed, theme);
            ulong a = ThemeProjectionDigest.Of(r0, i0), b = ThemeProjectionDigest.Of(r1, i1), c = ThemeProjectionDigest.Of(r2, i2);
            Assert.NotEqual(a, b);
            Assert.NotEqual(a, c);
            // The default button's extra outline in panelBorder.
            Assert.Contains(r0.Instances.ToArray(), x => x.StrokeRgba == theme.PanelBorder && x.FillA == 0);
        }
    }

    // ── Contrast ────────────────────────────────────────────────────────────

    [Fact]
    public void Retro_tokens_meet_text_contrast_and_keep_focus_disabled_and_inactive_titles_discernible()
    {
        foreach (StyledTheme t in Retro)
        {
            Assert.Empty(StyledThemeCatalog.ContrastWarnings(t));
            Assert.True(StyledThemeCatalog.Contrast(t.TitleTextInactive, t.TitleInactive) >= 4.5, $"{t.Id}: inactive title");
            Assert.True(StyledThemeCatalog.Contrast(t.SelectionText, t.Selection) >= 4.5, $"{t.Id}: selection");
            Assert.True(StyledThemeCatalog.Contrast(t.ListSelectedText, t.ListSelected) >= 4.5, $"{t.Id}: unfocused selection");
            Assert.True(StyledThemeCatalog.Contrast(t.FocusRing, t.Button) >= 3, $"{t.Id}: focus on buttons");
            Assert.True(StyledThemeCatalog.Contrast(t.FocusRing, t.Panel) >= 3, $"{t.Id}: focus on the panel");
            // Disabled text is deliberately weaker than body text but still visible.
            double disabled = StyledThemeCatalog.Contrast(t.TextDisabled, t.Panel);
            Assert.InRange(disabled, 1.5, StyledThemeCatalog.Contrast(t.Text, t.Panel) - 1);
        }
        // Active vs inactive titles differ by surface (Bevel fixture) or by the striped fill (lined, same colours).
        Assert.NotEqual(PackagedThemes.Bevel.TitleActive, PackagedThemes.Bevel.TitleInactive);
        Assert.All(PackagedThemes.LinedThemes, t => Assert.Equal(StyledTitleFill.Lines, t.Decoration.TitleFill));
    }

    // ── Source rules ────────────────────────────────────────────────────────

    [Fact]
    public void The_renderer_has_no_branch_on_a_theme_id()
    {
        string root = Path.Combine(StyledThemeEngineTests.RepositoryRoot(), "src", "TSharpVision.Drivers.SDL");
        foreach (string file in new[] { "Gpu/Styled/StyledSceneProjection.cs", "Gpu/Styled/CellTreatmentMask.cs", "Gpu/Styled/StyledText.cs",
                     "Gpu/SDLGpuRenderer.Styled.cs", "Gpu/TerminalGpuPipeline.Styled.cs", "Rendering/Fonts/SdlUiTextRasterizer.cs" })
        {
            string src = File.ReadAllText(Path.Combine(root, file));
            foreach (string id in new[] { "fixture-", "windows-31", "macos-", "atari-", "atari-st-gem", "Windows31", "AtariStGem", ".Id ==", "Id.Equals" })
                Assert.DoesNotContain(id, src);
        }
    }

    // ── Text atlas: mixed run heights ───────────────────────────────────────

    private sealed class VariableHeightRasterizer : IStyledTextRasterizer
    {
        public int TextLineHeight => 20;
        public int TextBaseline => 15;
        public StyledTextRaster? RasterizeText(string text, StyledFontWeight weight, int maxWidth, int hotkeyOffset, int hotkeyLength)
        {
            int h = text.Length % 2 == 0 ? 20 : 12, w = 50;
            var rgba = new byte[w * h * 4];
            Array.Fill(rgba, (byte)255);
            return new StyledTextRaster(rgba, w, h, Math.Min(15, h - 1), [], -1, -1, false);
        }
    }

    [Fact]
    public void Atlas_shelves_are_as_tall_as_their_tallest_run_so_mixed_heights_never_overlap()
    {
        var atlas = new StyledTextAtlas(new VariableHeightRasterizer(), width: 128, height: 256);
        var slots = new List<StyledTextSlot>();
        for (int i = 0; i < 12; i++)
        {
            Assert.True(atlas.TryGet(new string('x', i % 2 == 0 ? 2 : 3) + i, StyledFontWeight.Regular, 0, -1, 0, out StyledTextSlot s));
            slots.Add(s);
        }
        for (int a = 0; a < slots.Count; a++)
            for (int b = a + 1; b < slots.Count; b++)
            {
                StyledTextSlot p = slots[a], q = slots[b];
                bool overlap = p.U0 < q.U1 && q.U0 < p.U1 && p.V0 < q.V1 && q.V0 < p.V1;
                Assert.False(overlap, $"runs {a} and {b} overlap in the atlas");
            }
    }
}
