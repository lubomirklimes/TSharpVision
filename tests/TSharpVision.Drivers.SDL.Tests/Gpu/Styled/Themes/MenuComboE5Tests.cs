using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;
using static TSharpVision.Drivers.SDL.Gpu.Styled.StyledSceneProjection;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-5 device-free checks. (B) One hotkey emphasis policy for every themed text run: colour by default in all
/// built-ins, the state's token (bar, panel, accent, disabled), no underline; external themes can opt into an underline.
/// (C) Theme menu attachment: Floating keeps the TV20d gap; OverlappingBorder fills exactly the box's cells and shares the
/// bar's bottom line; submenus attach; drawn box = the box's cells = its hit cells; a click through the real SDL event
/// path on a box item runs its command once. (D) The combo box composite: every part described from its Draw, no classic
/// cell left, one box over field and arrow, the dropdown a popup panel; a custom-drawn combo falls back to classic.
/// </summary>
[Collection("SDL initialization")]
public sealed class MenuComboE5Tests
{
    private const int CellW = StyledClassicParityTests.CellW, CellH = StyledClassicParityTests.CellH;
    private const uint VgaGreen = 0x00AA00FF;

    private static IEnumerable<StyledTheme> BuiltIns() => PackagedThemes.All;

    private static StyledThemeLoadResult Load(ThemeTestFiles files, string folder, string json) =>
        StyledThemeLoader.Load(files.Theme(folder, json));

    private static StyledTheme External(ThemeTestFiles files, string id, string extra, string baseTheme = "modern-light")
    {
        StyledThemeLoadResult r = Load(files, id, ThemeTestFiles.Json(id, baseTheme, extra));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        return StyledThemeCatalog.Build([r, .. PackagedThemes.Data], files.Root, []).Find(id)!.Theme!;
    }

    private static int NodeOf(SemanticSnapshot s, TView v, SemanticRole role)
    {
        TPoint o = v.Origin();
        var b = new CellRect(o.x, o.y, v.size.x, v.size.y);
        for (int i = 0; i < s.Nodes.Length; i++)
            if (s.Nodes[i].Role == role && s.Nodes[i].Bounds == b) return i;
        return -1;
    }

    private static int ChildOf(SemanticSnapshot s, int parent, SemanticRole role)
    {
        for (int i = parent + 1; i < s.Nodes.Length; i++)
            if (s.Nodes[i].Parent == parent && s.Nodes[i].Role == role) return i;
        return -1;
    }

    private static PxRect Px(CellRect r, float d) => StyledSceneProjection.Px(r, (int)(CellW * d), (int)(CellH * d));

    private static bool Inside(PxRect outer, float x0, float y0, float x1, float y1) =>
        x0 >= outer.X0 - 0.01f && x1 <= outer.X1 + 0.01f && y0 >= outer.Y0 - 0.01f && y1 <= outer.Y1 + 0.01f;

    // ── (B) Hotkey emphasis ─────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Every_built_in_theme_uses_colour_hotkeys_with_readable_state_tokens()
    {
        foreach (StyledTheme t in BuiltIns())
        {
            Assert.Equal(StyledHotkeyEmphasis.Color, t.Decoration.HotkeyEmphasis);
            // Distinct from the plain text it emphasises, readable on every surface it is drawn on.
            Assert.NotEqual(t.Text, t.Hotkey);
            Assert.NotEqual(t.BarText, t.BarHotkey);
            Assert.NotEqual(t.OnAccent, t.HotkeyOnAccent);
            foreach ((string name, uint bg) in new[] { ("panel", t.Panel), ("menu", t.Menu), ("button", t.Button), ("buttonHover", t.ButtonHover) })
                Assert.True(ModernUiPolishTests.Contrast(t.Hotkey, bg) >= 4.5, $"{t.Id}: hotkey on {name} {ModernUiPolishTests.Contrast(t.Hotkey, bg):F2}");
            foreach ((string name, uint bg) in new[] { ("menuBar", t.MenuBar), ("statusBar", t.StatusBar), ("barOpen", t.BarOpen), ("barHover", t.BarHover) })
                Assert.True(ModernUiPolishTests.Contrast(t.BarHotkey, bg) >= 4.5, $"{t.Id}: barHotkey on {name} {ModernUiPolishTests.Contrast(t.BarHotkey, bg):F2}");
            // On the accent the hotkey stays as readable as the on-accent text itself (within 0.35:1; modern accents are
            // light enough that white is ~4.6:1, so a distinct tint cannot reach 4.5:1 there).
            double accent = ModernUiPolishTests.Contrast(t.HotkeyOnAccent, t.Accent), onAccent = ModernUiPolishTests.Contrast(t.OnAccent, t.Accent);
            Assert.True(accent >= 4.5 || (accent >= 4.3 && accent >= onAccent - 0.35),$"{t.Id}: hotkeyOnAccent {accent:F2} vs onAccent {onAccent:F2}");
        }
    }

    /// <summary>The emphasis colour a text part's hotkey must have in <paramref name="t"/> (no hover, nothing pressed).</summary>
    private static uint? ExpectedHotkey(SemanticSnapshot s, in SemanticNode node, in SemanticPart part, StyledTheme t)
    {
        bool enabled = (part.State & SemanticState.Enabled) != 0;
        bool current = (part.State & SemanticState.Current) != 0;
        switch (part.Role)
        {
            case SemanticRole.MenuItem when node.Role == SemanticRole.MenuBar:
                if (!enabled) return t.TextDisabled;
                return current && t.Decoration.BarHighlight == StyledBarHighlightStyle.Inverse ? t.HotkeyOnAccent : t.BarHotkey;
            case SemanticRole.MenuItem:
                return !enabled ? t.TextDisabled : current ? t.HotkeyOnAccent : t.Hotkey;
            case SemanticRole.StatusItem:
                return enabled ? t.BarHotkey : t.TextDisabled;
            case SemanticRole.ButtonFace:
            {
                if ((node.State & SemanticState.Enabled) == 0) return t.TextDisabled;
                bool isDefault = (part.State & SemanticState.Default) != 0;
                return isDefault && t.Decoration.DefaultButton == StyledDefaultButtonStyle.Accent ? t.HotkeyOnAccent : t.Hotkey;
            }
            case SemanticRole.CheckBox or SemanticRole.RadioButton or SemanticRole.MultiCheckBox:
                return enabled && (node.State & SemanticState.Enabled) != 0 ? t.Hotkey : t.TextDisabled;
        }
        return null;
    }

    private static void AssertHotkeys(SemanticSnapshot s, StyledTheme t, float d, string at, ref int checks)
    {
        (StyledInstanceBatch batch, _) = StyledThemeRenderingTests.Project(s, t, density: d);
        float thickness = Math.Max(1f, MathF.Round(d));
        StyledTextQuad[] quads = batch.Text.ToArray();
        StyledShapeInstance[] overlay = batch.Overlay.ToArray();
        void Check(PxRect area, int hotkeyLength, uint expected, string what, ref int n)
        {
            float w = hotkeyLength * FakeTextRasterizer.CharWidth;
            StyledTextQuad[] inside = quads.Where(q => Inside(area, q.ClipX0, q.ClipY0, q.ClipX1, q.ClipY1)).ToArray();
            if (inside.Length == 0) return;   // fully hidden under another view
            Assert.Contains(inside, q => q.Color == expected && Math.Abs(q.X1 - q.X0 - w) < 0.01f);
            bool underlined = overlay.Any(i => Inside(area, i.ClipX0, i.ClipY0, i.ClipX1, i.ClipY1)
                && Math.Abs(i.Y1 - i.Y0 - thickness) < 0.01f && Math.Abs(i.X1 - i.X0 - w) < 0.01f);
            Assert.False(underlined, $"{at} {t.Id}: {what} hotkey is underlined");
            n++;
        }
        foreach (SemanticNode node in s.Nodes)
        {
            if (node.Role == SemanticRole.Label && node.Content is { HotkeyOffset: >= 0 } c)
                Check(Px(node.Bounds, d), c.HotkeyLength, (node.State & SemanticState.Enabled) != 0 ? t.Hotkey : t.TextDisabled, "label", ref checks);
            foreach (SemanticPart part in s.PartsOf(node))
                if (part.HotkeyOffset >= 0 && ExpectedHotkey(s, node, part, t) is uint expected)
                    Check(Px(part.Bounds, d), part.HotkeyLength, expected, part.Role.ToString(), ref checks);
        }
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(2f)]
    public void Hotkeys_of_menus_status_buttons_labels_and_check_items_are_tinted_by_state_never_underlined(float d)
    {
        int checks = 0;
        using (var scene = new MenuComboScene().WithComboDialog())
        {
            SemanticSnapshot dialog = scene.Capture();
            scene.OpenFileMenu(cascade: true);
            SemanticSnapshot menu = scene.Capture();
            // Windows 3.1 / GEM: the open title is inverse (on-accent hotkey); the others a pill (bar hotkey).
            foreach (StyledTheme t in BuiltIns())
            {
                AssertHotkeys(dialog, t, d, "dialog", ref checks);
                AssertHotkeys(menu, t, d, "menu", ref checks);
            }
        }
        using (var modern = new ModernDialogScene().Populate())
        {
            SemanticSnapshot s = modern.Capture();   // check boxes, radio buttons, a disabled check item, three buttons
            foreach (StyledTheme t in BuiltIns()) AssertHotkeys(s, t, d, "preferences", ref checks);
        }
        Assert.True(checks > 6 * 30, $"only {checks} hotkey runs checked");
    }

    [Fact]
    public void External_themes_inherit_colour_and_can_opt_into_underline_or_both()
    {
        using var files = new ThemeTestFiles();
        StyledTheme inherited = External(files, "plain", "");
        Assert.Equal(StyledHotkeyEmphasis.Color, inherited.Decoration.HotkeyEmphasis);
        Assert.Equal(StyledTheme.Light.Hotkey, inherited.Hotkey);
        StyledTheme retro = External(files, "retro-child", "", baseTheme: "windows-31");
        Assert.Equal(PackagedThemes.Windows31.HotkeyOnAccent, retro.HotkeyOnAccent);
        Assert.Equal(StyledMenuAttachment.OverlappingBorder, retro.Decoration.MenuAttachment);
        StyledTheme under = External(files, "under", """ "decoration": { "hotkeyEmphasis": "underline" } """);
        StyledTheme both = External(files, "both", """ "decoration": { "hotkeyEmphasis": "colorAndUnderline" }, "colors": { "hotkey": "#AA2200", "hotkeyOnAccent": "#FFEE00" } """);
        Assert.Equal(StyledHotkeyEmphasis.Underline, under.Decoration.HotkeyEmphasis);
        Assert.Equal(0xAA2200FFu, both.Hotkey);
        Assert.Equal(0xFFEE00FFu, both.HotkeyOnAccent);

        using var scene = new MenuComboScene().WithComboDialog();
        SemanticSnapshot s = scene.Capture();
        int label = Enumerable.Range(0, s.Nodes.Length).First(i => s.Nodes[i].Role == SemanticRole.Label && s.Nodes[i].Content?.Text == "Case:");
        PxRect area = Px(s.Nodes[label].Bounds, 1f);
        float w = FakeTextRasterizer.CharWidth;
        foreach ((StyledTheme t, bool tinted, bool line, uint lineColor) in new[]
                 { (under, false, true, under.Text), (both, true, true, both.Hotkey), (inherited, true, false, 0u) })
        {
            (StyledInstanceBatch b, _) = StyledThemeRenderingTests.Project(s, t);
            StyledTextQuad[] q = b.Text.ToArray().Where(x => Inside(area, x.ClipX0, x.ClipY0, x.ClipX1, x.ClipY1)).ToArray();
            Assert.Equal(tinted, q.Any(x => x.Color == t.Hotkey && Math.Abs(x.X1 - x.X0 - w) < 0.01f));
            StyledShapeInstance[] lines = b.Overlay.ToArray().Where(i => Inside(area, i.ClipX0, i.ClipY0, i.ClipX1, i.ClipY1)
                && Math.Abs(i.Y1 - i.Y0 - 1f) < 0.01f && Math.Abs(i.X1 - i.X0 - w) < 0.01f).ToArray();
            Assert.Equal(line, lines.Length > 0);
            if (line) Assert.All(lines, i => Assert.Equal(lineColor, i.FillRgba));
        }
    }

    [Theory]
    [InlineData(""" "decoration": { "hotkeyEmphasis": "bold" } """, "hotkeyEmphasis: expected one of color, underline, colorAndUnderline")]
    [InlineData(""" "decoration": { "hotkeyEmphasis": true } """, "hotkeyEmphasis: expected one of")]
    [InlineData(""" "decoration": { "menuAttachment": "offset" } """, "menuAttachment: expected one of floating, attached, overlappingBorder")]
    [InlineData(""" "decoration": { "menuAttachment": 2 } """, "menuAttachment: expected one of")]
    [InlineData(""" "decoration": { "menuPopupOffsetY": 3 } """, "unknown decoration")]
    [InlineData(""" "colors": { "hotkey": "blue" } """, "colors.hotkey: expected")]
    public void Unsupported_hotkey_and_attachment_values_are_rejected(string extra, string message)
    {
        using var files = new ThemeTestFiles();
        StyledThemeLoadResult r = Load(files, "bad", ThemeTestFiles.Json("bad", extra: extra));
        Assert.False(r.IsValid);
        Assert.Contains(r.Errors, e => e.Contains(message, StringComparison.Ordinal));
    }

    [Fact]
    public void Attachment_values_parse_and_the_schema_lists_every_new_key()
    {
        using var files = new ThemeTestFiles();
        foreach ((string json, StyledMenuAttachment expected) in new[]
                 { ("floating", StyledMenuAttachment.Floating), ("attached", StyledMenuAttachment.Attached), ("overlappingBorder", StyledMenuAttachment.OverlappingBorder) })
            Assert.Equal(expected, External(files, "a-" + json.ToLowerInvariant(), $$""" "decoration": { "menuAttachment": "{{json}}" } """, "windows-31").Decoration.MenuAttachment);
        Assert.Equal(StyledMenuAttachment.Floating, StyledTheme.Light.Decoration.MenuAttachment);
        Assert.Equal(StyledMenuAttachment.Floating, StyledTheme.Dark.Decoration.MenuAttachment);
        Assert.Equal(StyledMenuAttachment.Floating, PackagedThemes.MacOSLight.Decoration.MenuAttachment);
        Assert.Equal(StyledMenuAttachment.Floating, PackagedThemes.MacOSDark.Decoration.MenuAttachment);
        Assert.Equal(StyledMenuAttachment.OverlappingBorder, PackagedThemes.AtariStGem.Decoration.MenuAttachment);
        string schema = File.ReadAllText(Path.Combine(StyledThemeEngineTests.RepositoryRoot(), "themes", "theme.schema.json"));
        foreach (string key in new[] { "\"hotkeyEmphasis\"", "\"colorAndUnderline\"", "\"menuAttachment\"", "\"overlappingBorder\"",
                     "\"floating\"", "\"attached\"", "\"hotkey\"", "\"hotkeyOnAccent\"" })
            Assert.Contains(key, schema);
    }

    // ── (C) Menu attachment ─────────────────────────────────────────────────────────────────────────────────────────

    private static StyledShapeInstance MenuPanelOf(StyledInstanceBatch b, StyledTheme t, CellRect box, float d)
    {
        PxRect cells = Px(box, d);
        foreach (StyledShapeInstance i in b.Underlay)
            if (i.Kind == (float)StyledShapeKind.RoundedRect && i.FillRgba == t.Menu && i.StrokeRgba == t.MenuBorder && i.Border > 0
                && Math.Abs(i.ClipX0 - cells.X0) < 0.01f && i.ClipY0 >= cells.Y0 - 0.01f && i.X0 < cells.X0 + 0.5f * CellW * d)
                return i;
        throw new Xunit.Sdk.XunitException($"{t.Id}: no menu panel for {box}");
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(2f)]
    public void Retro_boxes_fill_their_cells_and_share_the_bar_line_while_floating_themes_keep_the_gap(float d)
    {
        using var scene = new MenuComboScene().WithComboDialog().OpenFileMenu(cascade: true);
        SemanticSnapshot s = scene.Capture();
        int box = NodeOf(s, scene.Box!, SemanticRole.Menu), sub = NodeOf(s, scene.Sub!, SemanticRole.Menu);
        Assert.True(box >= 0 && sub >= 0);
        CellRect bb = s.Nodes[box].Bounds, sb = s.Nodes[sub].Bounds;
        Assert.Equal(scene.Bar.origin.y + scene.Bar.size.y, bb.Y);   // the box's top row is right below the bar
        int cw = (int)(CellW * d), ch = (int)(CellH * d);
        foreach (StyledTheme t in BuiltIns())
        {
            (StyledInstanceBatch b, StyledProjectionInput input) = StyledThemeRenderingTests.Project(s, t, density: d);
            StyledShapeInstance p = MenuPanelOf(b, t, bb, d), q = MenuPanelOf(b, t, sb, d);
            string at = $"{t.Id} @{d}x";
            if (t.Decoration.MenuAttachment == StyledMenuAttachment.Floating)
            {
                Assert.Equal(bb.Y * ch + ch * 0.3f, p.Y0, 2);
                Assert.Equal(bb.X * cw + cw * 0.35f, p.X0, 2);
                continue;
            }
            float bw = t.Metrics.BorderWidth * d;
            // OverlappingBorder: the panel is the box's cells, its top border one stroke above them (the bar's line).
            Assert.Equal(bb.Y * ch - bw, p.Y0, 2);
            Assert.Equal((bb.X * cw, bb.Right * cw, bb.Bottom * ch), (p.X0, p.X1, p.Y1));
            // Drawn region = the box's cells: the clip starts at the box's top edge, so the stroke above is never drawn,
            // and the panel covers its whole clip (no strip of the cells is left to what lies below).
            Assert.Equal((float)(bb.Y * ch), p.ClipY0);
            Assert.True(p.X0 <= p.ClipX0 && p.X1 >= p.ClipX1 && p.Y0 <= p.ClipY0 && p.Y1 >= p.ClipY1, at);
            Assert.True(p.ClipX1 <= bb.Right * cw && p.ClipY1 <= bb.Bottom * ch, $"{at}: panel clip leaves the box");
            // Hit region = the same cells: every visible cell of the box is owned by the box node.
            foreach (CellRect r in s.VisibleOf(s.Nodes[box]))
                for (int y = r.Y; y < r.Bottom; y++)
                    for (int x = r.X; x < r.Right; x++)
                        Assert.Equal(box, input.Owners[y * s.Columns + x]);
            // The submenu is not under the bar: attached to its own cells, its own top border kept.
            Assert.Equal((sb.X * cw, sb.Y * ch, sb.Right * cw, sb.Bottom * ch), (q.X0, q.Y0, q.X1, q.Y1));
        }
    }

    [Fact]
    public void Attached_keeps_the_box_top_border_below_the_bar_and_menu_geometry_is_unchanged()
    {
        using var files = new ThemeTestFiles();
        StyledTheme attached = External(files, "attached-31", """ "decoration": { "menuAttachment": "attached" } """, "windows-31");
        using var scene = new MenuComboScene().WithComboDialog().OpenFileMenu();
        SemanticSnapshot s = scene.Capture();
        int box = NodeOf(s, scene.Box!, SemanticRole.Menu);
        CellRect bb = s.Nodes[box].Bounds;
        (StyledInstanceBatch b, _) = StyledThemeRenderingTests.Project(s, attached);
        StyledShapeInstance p = MenuPanelOf(b, attached, bb, 1f);
        Assert.Equal((bb.X * CellW, bb.Y * CellH, bb.Right * CellW, bb.Bottom * CellH), (p.X0, p.Y0, p.X1, p.Y1));
        // The box is where TMenuView puts a sub-view, whatever the theme: presentation never moves it.
        TRect title = scene.Bar.GetItemRect(scene.Bar.Menu!.Items!);
        Assert.Equal(new CellRect(title.a.x, 1, scene.Box!.size.x, scene.Box.size.y), bb);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(2f)]
    public void A_click_on_an_attached_menu_item_through_the_SDL_event_path_runs_its_command_once(float d)
    {
        foreach (StyledTheme theme in new[] { PackagedThemes.Windows31, PackagedThemes.AtariStGem, StyledTheme.Light })
        {
            using var rig = new ChromeInteractionTests.GadgetRig(theme, d);
            rig.Republish();
            var bar = (OpenMenuBar)rig.Scene.App.MenuBar!;
            TMenuItem view = bar.Menu!.Items!.Next!.Next!;   // ~V~iew > ~Z~oom (cmZoom)
            TRect r = bar.GetItemRect(view);
            float titleX = (r.a.x + 1.5f) * rig.Cw, titleY = 0.5f * rig.Ch;
            float itemX = (r.a.x + 3.5f) * rig.Cw;
            // The box's frame row (row 1): its top pixel row is the former gap under the bar.
            float topY = 1 * rig.Ch + 0.5f, zoomY = 2.5f * rig.Ch;
            float awayX = 93.5f * rig.Cw, awayY = 30.5f * rig.Ch;
            rig.Gesture((titleX, titleY, 'd'), (titleX, titleY, 'u'),
                (itemX, topY, 'd'), (itemX, zoomY, 'm'), (itemX, zoomY, 'u'),
                // Safety net: a click on the empty desktop closes a menu left open (and does nothing otherwise).
                (awayX, awayY, 'd'), (awayX, awayY, 'u'));
            Assert.True((1, 0) == (rig.Win.Zooms, rig.Win.Closes), $"{theme.Id} @{d}x: zooms {rig.Win.Zooms}, closes {rig.Win.Closes}");
        }
    }

    // ── (D) Combo box ───────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Combo_parts_are_described_from_their_draw_and_no_combo_cell_stays_classic()
    {
        using var scene = new MenuComboScene().WithComboDialog();
        SemanticSnapshot s = scene.Capture();
        int caseNode = NodeOf(s, scene.Case, SemanticRole.ComboBox), enc = NodeOf(s, scene.Encoding, SemanticRole.ComboBox);
        Assert.True(caseNode >= 0 && enc >= 0, "combo nodes");
        SemanticNode c = s.Nodes[caseNode], e = s.Nodes[enc];
        Assert.Equal(CellTreatment.Keep, c.Treatment);
        Assert.Equal(0u, (uint)(c.State & SemanticState.Editable));
        Assert.NotEqual(0u, (uint)(e.State & SemanticState.Editable));
        Assert.Equal(("Keep", 3, 0), (c.Content!.Text, c.Content.ItemCount, c.Content.CurrentItem));
        Assert.Equal("UTF-8", e.Content!.Text);

        int field = ChildOf(s, caseNode, SemanticRole.ComboBoxField), arrow = ChildOf(s, caseNode, SemanticRole.DropDownButton);
        int input = ChildOf(s, enc, SemanticRole.InputLine), encArrow = ChildOf(s, enc, SemanticRole.DropDownButton);
        Assert.True(field > 0 && arrow > 0 && input > 0 && encArrow > 0);
        Assert.Equal(CellTreatment.GlyphOnly, s.Nodes[field].Treatment);
        Assert.Equal(CellTreatment.Replace, s.Nodes[arrow].Treatment);
        Assert.Equal(CellTreatment.GlyphOnly, s.Nodes[input].Treatment);
        // Case has the focus: its Draw paints the field in the selected colour (= a selection over the shown text) and
        // highlights the arrow.
        SemanticContent fc = s.Nodes[field].Content!;
        Assert.Equal(("Keep", 1, 5), (fc.Value, fc.SelectionStart, fc.SelectionEnd));
        SemanticPart ap = s.PartsOf(s.Nodes[arrow])[0];
        Assert.Equal(SemanticState.Enabled | SemanticState.Highlighted, ap.State);
        Assert.Equal(scene.Case.Id(s), s.Nodes[arrow].Content!.Link);
        Assert.Equal(SemanticState.Enabled, s.PartsOf(s.Nodes[encArrow])[0].State);

        // No cell of either combo box is classic, with or without the text path.
        foreach (bool text in new[] { true, false })
        {
            var mask = new byte[s.Columns * s.Rows];
            CellTreatmentMask.BuildStyled(s, mask, textAvailable: text);
            foreach (TComboBox combo in new[] { scene.Case, scene.Encoding })
            {
                TPoint o = combo.Origin();
                for (int x = o.x; x < o.x + combo.size.x; x++)
                    Assert.NotEqual(CellTreatmentMask.Keep, mask[o.y * s.Columns + x]);
            }
        }

        // Focus on Encoding: Case loses its highlight and selection; the editable one has a caret.
        scene.Encoding.Select();
        scene.App.Redraw();
        s = scene.Capture();
        caseNode = NodeOf(s, scene.Case, SemanticRole.ComboBox);
        field = ChildOf(s, caseNode, SemanticRole.ComboBoxField);
        Assert.Equal((0, 0), (s.Nodes[field].Content!.SelectionStart, s.Nodes[field].Content!.SelectionEnd));
        Assert.Equal(SemanticState.Enabled, s.PartsOf(s.Nodes[ChildOf(s, caseNode, SemanticRole.DropDownButton)])[0].State);
        enc = NodeOf(s, scene.Encoding, SemanticRole.ComboBox);
        Assert.True(s.Nodes[ChildOf(s, enc, SemanticRole.InputLine)].Content!.CaretColumn >= 0);

        // Disabled: the editable combo's own disabled Draw (no arrows, caret or selection); the arrow is disabled.
        scene.Case.Select();
        scene.Encoding.SetState(Views.sfDisabled, true);
        scene.App.Redraw();
        s = scene.Capture();
        enc = NodeOf(s, scene.Encoding, SemanticRole.ComboBox);
        SemanticNode dis = s.Nodes[ChildOf(s, enc, SemanticRole.InputLine)];
        Assert.Equal(SemanticRole.InputField, Assert.Single(s.PartsOf(dis).ToArray()).Role);
        Assert.Equal((-1, 0, 0), (dis.Content!.CaretColumn, dis.Content.SelectionStart, dis.Content.SelectionEnd));
        Assert.Equal(SemanticState.None, s.PartsOf(s.Nodes[ChildOf(s, enc, SemanticRole.DropDownButton)])[0].State);
        scene.Encoding.SetState(Views.sfDisabled, false);

        // Open: the combo is Expanded, its arrow Pressed; the dropdown is a Popup window with a list.
        scene.OpenDropDown(scene.Case);
        s = scene.Capture();
        caseNode = NodeOf(s, scene.Case, SemanticRole.ComboBox);
        Assert.NotEqual(0u, (uint)(s.Nodes[caseNode].State & SemanticState.Expanded));
        Assert.NotEqual(0u, (uint)(s.PartsOf(s.Nodes[ChildOf(s, caseNode, SemanticRole.DropDownButton)])[0].State & SemanticState.Pressed));
        int pop = NodeOf(s, scene.DropDown!, SemanticRole.Window);
        Assert.True(pop >= 0);
        Assert.NotEqual(0u, (uint)(s.Nodes[pop].State & SemanticState.Popup));
        Assert.True(ChildOf(s, pop, SemanticRole.ListBox) > 0);
        scene.CloseDropDown(scene.Case);
    }

    [Fact]
    public void A_clipped_selection_only_field_marks_its_overflow_cell_as_its_draw_does()
    {
        using var scene = new MenuComboScene().WithComboDialog();
        var narrow = new TComboBox(new TRect(40, 2, 48, 3), new[] { "A very long item" }) { SelectedIndex = 0 };
        scene.Dialog.Insert(narrow);
        scene.App.Redraw();
        SemanticSnapshot s = scene.Capture();
        int combo = NodeOf(s, narrow, SemanticRole.ComboBox);
        SemanticNode field = s.Nodes[ChildOf(s, combo, SemanticRole.ComboBoxField)];
        SemanticPart more = s.PartsOf(field).ToArray().Single(p => p.Role == SemanticRole.ScrollForward);
        Assert.Equal(field.Bounds.Right - 1, more.Bounds.X);
        Assert.Equal('>', scene.Screen.GetChar((uint)more.Bounds.X, (uint)more.Bounds.Y).Character);
    }

    private sealed class CustomCombo(TRect r) : TComboBox(r, new[] { "x", "y" })
    {
        public override void Draw() => base.Draw();
    }

    [Fact]
    public void A_combo_that_draws_itself_falls_back_to_classic_cells_and_is_never_half_replaced()
    {
        using var scene = new MenuComboScene().WithComboDialog();
        var custom = new CustomCombo(new TRect(36, 2, 50, 3));
        scene.Dialog.Insert(custom);
        scene.App.Redraw();
        SemanticSnapshot s = scene.Capture();
        TPoint o = custom.Origin();
        var mask = new byte[s.Columns * s.Rows];
        CellTreatmentMask.BuildStyled(s, mask, textAvailable: true);
        for (int x = o.x; x < o.x + custom.size.x; x++) Assert.Equal(CellTreatmentMask.Keep, mask[o.y * s.Columns + x]);
        foreach (SemanticNode n in s.Nodes)
            if (n.Bounds.Y == o.y && n.Bounds.X >= o.x && n.Bounds.Right <= o.x + custom.size.x)
            {
                Assert.Equal(SemanticRole.Unknown, n.Role);
                Assert.NotEqual(0u, (uint)(n.State & SemanticState.Fallback));
            }
    }

    private static PxRect ComboBox(TComboBox combo, StyledTheme t, float d)
    {
        TPoint o = combo.Origin();
        PxRect cells = Px(new CellRect(o.x, o.y, combo.size.x, 1), d);
        var box = new PxRect(cells.X0 + CellW * d * 0.2f, cells.Y0 + 1.5f * d, cells.X1 - CellW * d * 0.2f, cells.Y1 - 1.5f * d);
        return t.Decoration.Fields == StyledFieldStyle.Sunken ? Snap(box) : box;
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(2f)]
    public void Each_combo_draws_one_field_box_over_field_and_arrow_in_the_theme_with_no_classic_green(float d)
    {
        using var scene = new MenuComboScene().WithComboDialog();
        foreach (bool disabled in new[] { false, true })
        {
            scene.Encoding.SetState(Views.sfDisabled, disabled);
            scene.App.Redraw();
            SemanticSnapshot s = scene.Capture();
            foreach (StyledTheme t in BuiltIns())
            {
                (StyledInstanceBatch b, StyledProjectionInput input) = StyledThemeRenderingTests.Project(s, t, density: d);
                string at = $"{t.Id} @{d}x disabled={disabled}";
                Assert.DoesNotContain(b.Instances.ToArray(), i => i.FillRgba == VgaGreen);
                foreach (TComboBox combo in new[] { scene.Case, scene.Encoding })
                {
                    bool off = combo == scene.Encoding && disabled;
                    PxRect box = ComboBox(combo, t, d);
                    TPoint o = combo.Origin();
                    float split = (o.x + combo.size.x - 3) * CellW * d;
                    // The same box shape, clipped once to the field's cells and once to the arrow's: one control.
                    StyledShapeInstance[] pieces = b.Underlay.ToArray().Where(i => Math.Abs(i.X0 - box.X0) < 0.01f && Math.Abs(i.X1 - box.X1) < 0.01f
                        && Math.Abs(i.Y0 - box.Y0) < 0.01f && Math.Abs(i.Y1 - box.Y1) < 0.01f && i.FillRgba == (off ? t.Panel : t.Field)).ToArray();
                    Assert.Contains(pieces, i => i.ClipX1 <= split + 0.01f);
                    Assert.Contains(pieces, i => i.ClipX0 >= split - 0.01f);
                    // Field glyphs in the theme's field (or selection, or disabled) colour, never the cell's.
                    uint glyph = input.GlyphColors[o.y * s.Columns + o.x + 1];
                    Assert.True(glyph == (off ? t.TextDisabled : t.FieldText) || glyph == t.SelectionText, $"{at}: glyph {glyph:X8}");
                    // The arrow in the button text colour, or disabled.
                    var arrowCell = new PxRect(split, box.Y0, box.X1, box.Y1);
                    uint arrowColor = off ? t.TextDisabled : t.ButtonText;
                    Assert.Contains(b.Overlay.ToArray(), i => Inside(arrowCell, i.X0, i.Y0, i.X1, i.Y1)
                        && (i.FillRgba == arrowColor || i.StrokeRgba == arrowColor));
                }
            }
        }
        scene.Encoding.SetState(Views.sfDisabled, false);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(2f)]
    public void The_open_dropdown_is_a_popup_panel_without_a_title_band(float d)
    {
        using var scene = new MenuComboScene().WithComboDialog();
        scene.OpenDropDown(scene.Encoding);
        SemanticSnapshot s = scene.Capture();
        int pop = NodeOf(s, scene.DropDown!, SemanticRole.Window);
        int frame = ChildOf(s, pop, SemanticRole.Frame);
        CellRect pb = s.Nodes[pop].Bounds;
        PxRect titleRow = Px(new CellRect(pb.X, pb.Y, pb.Width, 1), d);
        int cw = (int)(CellW * d), ch = (int)(CellH * d);
        foreach (StyledTheme t in BuiltIns())
        {
            (StyledInstanceBatch b, _) = StyledThemeRenderingTests.Project(s, t, density: d);
            StyledShapeInstance[] all = b.Instances.ToArray();
            // One popup panel in the list surface with the list border, menu radius, its own cells.
            StyledShapeInstance panel = Assert.Single(all, i => i.FillRgba == t.List && i.StrokeRgba == t.ListBorder
                && i.Border > 0 && i.ClipX0 >= pb.X * cw - 0.01f && i.ClipY0 >= pb.Y * ch - 0.01f && i.ClipX1 <= pb.Right * cw + 0.01f);
            if (t.Decoration.MenuAttachment == StyledMenuAttachment.Floating)
                Assert.Equal(pb.Bottom * ch - panel.Y1, panel.Y0 - pb.Y * ch, 2);   // symmetric margins
            else
                Assert.Equal((pb.X * cw, pb.Y * ch, pb.Bottom * ch), (panel.X0, panel.Y0, panel.Y1));
            // No title band: nothing in the title colour of an active window in its top row.
            if (t.TitleActive != t.List)
                Assert.DoesNotContain(all, i => i.FillRgba == t.TitleActive && Inside(titleRow, i.ClipX0, i.ClipY0, i.ClipX1, i.ClipY1));
            // The list has no frame of its own on the popup (no list-border stroke inside the popup but the panel's).
            Assert.Single(all, i => i.StrokeRgba == t.ListBorder && i.Border > 0 && Inside(Px(pb, d), i.ClipX0, i.ClipY0, i.ClipX1, i.ClipY1));
            _ = frame;
        }
    }
}
