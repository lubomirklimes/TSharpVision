using System.Text;
using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;
using Xunit.Abstractions;
using static TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes.TitleBandMeasurement;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-2b-2 on the real GPU (opt-in <see cref="NativeGpuFactAttribute"/>; <c>TSHARPVISION_SDLGPU_BACKEND</c>):
/// the TVDemo layouts the owner reported. (1) The Theme dialog (TVDemo's 66×20 <c>ThemeDialog</c> shape, centred, active)
/// over a code editor window opened with TVDemo's <c>DemoBounds(72, 19)</c>. (2) The stock <see cref="TFileDialog"/>
/// with its <see cref="THistory"/> arrow beside the name input. Every cell of a ring around the dialog and the arrow's
/// cells are dumped with what core wrote, the owner, model and styled treatment, the snapshot's pre-shadow attribute
/// and the rendered colour. Set <c>TSV_STYLED_CAPTURE_DIR</c> to save
/// <c>{backend}-e2b2-{state}-{theme}-{density}x.png</c>, <c>…-crop.png</c> and <c>…-evidence.txt</c>.
/// </summary>
[Collection("SDL initialization")]
public sealed class FileDialogShadowE2b2NativeTests
{
    private readonly ITestOutputHelper _output;
    public FileDialogShadowE2b2NativeTests(ITestOutputHelper output) => _output = output;

    internal static IEnumerable<(string Name, StyledTheme? Theme)> Themes()
    {
        yield return ("classic", null);
        yield return ("fixture-bevel", PackagedThemes.Bevel);
        foreach (string id in PackagedThemes.LinedIds) yield return (id, PackagedThemes.Get(id));
        yield return ("modern-light", StyledTheme.FromId("modern-light")!);
    }

    /// <summary>TVDemo's desktop: a code window at DemoBounds(72, 19) and the 66×20 Theme dialog centred over it.</summary>
    internal static ChromeScene TvDemoThemeOverEditor(ushort cols, ushort rows, bool zoomEditor = false)
    {
        var scene = new ChromeScene(cols, rows);
        TDeskTop desk = scene.App.DeskTop!;
        TRect DemoBounds(int width, int height)
        {
            int w = Math.Min(width, Math.Max(24, desk.size.x - 2));
            int h = Math.Min(height, Math.Max(8, desk.size.y - 2));
            int x = Math.Max(0, (desk.size.x - w) / 2), y = Math.Max(0, (desk.size.y - h) / 2);
            return new TRect(x, y, x + w, y + h);
        }
        scene.Editor = new TEditWindow(DemoBounds(72, 19), null, 1);
        desk.Insert(scene.Editor);
        if (zoomEditor) scene.Editor.Zoom();
        scene.Editor.editor!.InsertText(string.Join("\n", Enumerable.Range(1, 40).Select(i =>
            $"    public sealed class ResourceDialog{i} : TDialog {{ /* line {i} of a long source file */ }}")));

        // ThemeDialog's exact view types and bounds (samples/TSharpVision.Samples.TVDemo/ThemeMenu.cs).
        var dialog = new TDialog(new TRect(0, 0, 66, 20), "Theme");
        var bar = new TScrollBar(new TRect(37, 2, 38, 12));
        dialog.Insert(bar);
        var list = new TListBox(new TRect(2, 2, 37, 12), 1, bar);
        var items = new TStringCollection();
        foreach (string s in new[] { "( ) Classic", "( ) Modern Light", "( ) Modern Dark", "(•) Bevel fixture", "( ) Atari ST GEM" })
            items.Insert(s);
        list.NewList(items);
        dialog.Insert(list);
        dialog.Insert(new TLabel(new TRect(1, 1, 20, 2), "~T~hemes", list));
        dialog.Insert(new TStaticText(new TRect(40, 1, 64, 2), "Details"));
        dialog.Insert(new TParamText(new TRect(40, 2, 64, 12), "fixture-bevel\nbuilt-in\n\nBevel fixture family.", 0));
        dialog.Insert(new TParamText(new TRect(2, 13, 64, 16), "Theme applied.", 0));
        dialog.Insert(new TButton(new TRect(2, 17, 14, 19), "~A~pply", 3001, ButtonConstants.bfDefault));
        dialog.Insert(new TButton(new TRect(15, 17, 34, 19), "~R~eload current", 3002, ButtonConstants.bfNormal));
        dialog.Insert(new TButton(new TRect(35, 17, 52, 19), "Re~s~can folder", 3003, ButtonConstants.bfNormal));
        dialog.Insert(new TButton(new TRect(53, 17, 64, 19), "~C~lose", Views.cmClose, ButtonConstants.bfNormal));
        list.FocusItem(3);
        list.Select();
        dialog.MoveTo(Math.Max(0, (desk.size.x - dialog.size.x) / 2), Math.Max(0, (desk.size.y - dialog.size.y) / 2));
        desk.Insert(dialog);
        scene.Themes = dialog;
        scene.ThemeList = list;
        scene.App.Redraw();
        return scene;
    }

    internal readonly record struct RingCell(int X, int Y, string Glyph, byte Attr, int Owner, SemanticRole Role,
        CellTreatment Styled, bool InShadow, int PreShadowAttr, (double R, double G, double B) Mean);

    [NativeGpuFact]
    public void Theme_dialog_edge_margin_over_editor_text_shows_the_editor_background_not_a_grey_strip()
    {
        foreach ((ushort cols, ushort rows, bool zoom) in new (ushort, ushort, bool)[] { (80, 25, false), (96, 33, false), (96, 33, true) })
        {
            using ChromeScene scene = TvDemoThemeOverEditor(cols, rows, zoom).KeepEditorCells();
            foreach (float density in new[] { 1f, 2f })
            {
                using var session = NativeThemeSession.Open();
                SDLGpuRenderer r = session.Renderer;
                if (density != 1f) { r.RequestPixelDensity(density); ChromeNativeTests.Capture(session, scene, null); }
                foreach ((string name, StyledTheme? theme) in Themes())
                {
                    GpuFrameCapture cap = ChromeNativeTests.Capture(session, scene, theme);
                    List<RingCell> ring = Ring(cap, r, scene, scene.Themes);
                    string label = $"theme-over-editor{(zoom ? "-zoomed" : "")}-{cols}x{rows}-{name}-{density:0}x";
                    SaveRing(cap, r, label, scene, theme, ring);
                    _output.WriteLine($"{cap.Backend} {label}: ring {ring.Count} cells; " +
                        string.Join(", ", ring.GroupBy(c => (c.Role, c.Styled, c.Attr)).Select(g => $"{g.Key.Role}/{g.Key.Styled}/0x{g.Key.Attr:X2}×{g.Count()}")));
                    if (!zoom) continue;
                    // Zoomed editor: editor text all round the dialog. The pixels of the dialog's own left and bottom edge
                    // cells outside its panel show the editor's background (VGA blue, 0x1E), never a panel grey. Classic
                    // draws the dialog's frame cells whole (its own colours).
                    int cw = r.CellWidth, ch = r.CellHeight;
                    TPoint o = scene.Themes.Origin();
                    (int R, int G, int B) editorBlue = (0, 0, 170);   // Classic: VGA blue
                    var left = Pixel(cap, o.x * cw + 1, (o.y + 8) * ch + ch / 2);
                    var below = Pixel(cap, (o.x + 10) * cw + cw / 2, (o.y + scene.Themes.size.y) * ch - 2);
                    if (theme == null)
                    {
                        Assert.NotEqual(editorBlue, left);
                        continue;
                    }
                    // TV20e-6a-1: the editor's background is index 1 of the theme's cell palette (Keep cells are themed).
                    uint blue = theme.CellPalette[1];
                    (int R, int G, int B) themedBlue = ((int)(blue >> 16) & 0xFF, (int)(blue >> 8) & 0xFF, (int)blue & 0xFF);
                    if (theme.Decoration.Shadows != StyledShadowStyle.Soft)
                        Assert.True(left == themedBlue, $"{label}: left margin {left}, expected the editor background {themedBlue}");
                    else // a soft theme shadow inside the dialog's cells dims the editor blue a little
                        Assert.True(DimmedFrom(left, themedBlue), $"{label}: left margin {left} is not the editor background {themedBlue}");
                    // The bottom margin pixel: the editor blue, or (soft shadow themes) that blue dimmed by the theme's own shadow.
                    Assert.True(DimmedFrom(below, themedBlue), $"{label}: bottom margin {below} is not the editor background {themedBlue}");
                }
            }
        }
    }

    // A pixel equal to <paramref name="bg"/> or that colour darkened by a translucent shadow: no channel brighter, the
    // blue lead over red and green kept at least in half.
    private static bool DimmedFrom((int R, int G, int B) p, (int R, int G, int B) bg) =>
        p.R <= bg.R + 2 && p.G <= bg.G + 2 && p.B <= bg.B + 2 && p.B > bg.B / 2
        && p.B - p.R >= (bg.B - bg.R) / 2 && p.B - p.G >= (bg.B - bg.G) / 2;

    /// <summary>The stock file dialog (TVDemo's View File / Open uses it) centred on a 96×33 desktop, name input focused.</summary>
    internal static (ChromeScene Scene, TFileDialog Dialog, THistory History) FileDialogScene()
    {
        var scene = new ChromeScene(96, 33);
        var dialog = new TFileDialog("*.cs", "Open a file", "~N~ame", FileDialogOptions.fdOpenButton, 100);
        scene.App.DeskTop!.Insert(dialog);
        THistory? history = null;
        dialog.ForEachView(v => history ??= v as THistory);
        scene.Themes = dialog;
        scene.App.Redraw();
        return (scene, dialog, history!);
    }

    [NativeGpuFact]
    public void File_dialog_history_arrow_follows_the_theme_and_classic_stays_green()
    {
        (ChromeScene scene, TFileDialog dialog, THistory history) = FileDialogScene();
        using (scene)
            foreach (float density in new[] { 1f, 2f })
            {
                using var session = NativeThemeSession.Open();
                SDLGpuRenderer r = session.Renderer;
                if (density != 1f) { r.RequestPixelDensity(density); ChromeNativeTests.Capture(session, scene, null); }
                foreach ((string name, StyledTheme? theme) in Themes())
                {
                    GpuFrameCapture cap = ChromeNativeTests.Capture(session, scene, theme);
                    SemanticSnapshot snap = scene.Capture();
                    int cols = snap.Columns, rows = snap.Rows, cw = r.CellWidth, ch = r.CellHeight;
                    var owners = new int[cols * rows];
                    CellTreatmentMask.BuildModel(snap, new byte[cols * rows], owners);
                    var styledMask = new byte[cols * rows];
                    CellTreatmentMask.BuildStyled(snap, styledMask, textAvailable: true);
                    TPoint o = history.Origin();
                    var sb = new StringBuilder();
                    sb.AppendLine($"backend={cap.Backend} theme={(theme == null ? "classic" : theme.Id)} history={o.x},{o.y} {history.size.x}x{history.size.y} " +
                        $"link focused={(history.Link!.state & Views.sfFocused) != 0}");
                    for (int x = o.x - 2; x < o.x + history.size.x + 1; x++)
                    {
                        int i = o.y * cols + x, own = owners[i];
                        TScreenChar cell = scene.Screen.GetChar((uint)x, (uint)o.y);
                        var m = Mean(cap, x * cw * (int)density / (int)density, o.y * ch, cw, ch);
                        sb.AppendLine($"cell ({x},{o.y}) '{cell.GetText()}' attr=0x{(byte)cell.Attr:X2} owner={own}:{(own >= 0 ? snap.Nodes[own].Role : SemanticRole.Unknown)} " +
                            $"model={(own >= 0 ? snap.Nodes[own].Treatment : CellTreatment.Keep)} styled={(CellTreatment)styledMask[i]} mean=({m.R:0},{m.G:0},{m.B:0})");
                    }
                    string label = $"file-dialog-{name}-{density:0}x";
                    _output.WriteLine($"{cap.Backend} {label}\n{sb}");
                    // Classic: the green cells, exactly as before. Styled: not one VGA-green pixel inside the arrow's cells.
                    int green = 0;
                    for (int py = o.y * ch; py < (o.y + 1) * ch; py++)
                        for (int px = o.x * cw; px < (o.x + history.size.x) * cw; px++)
                            if (Pixel(cap, px, py) == (0, 170, 0)) green++;
                    if (theme == null) Assert.True(green > cw * ch, $"{label}: classic arrow lost its green ({green} px)");
                    else Assert.True(green == 0, $"{label}: {green} green pixels leak through the themed arrow");
                    string? dir = Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR");
                    if (string.IsNullOrEmpty(dir)) continue;
                    Directory.CreateDirectory(dir);
                    string stem = Path.Combine(dir, $"{cap.Backend}-e2b2-{label}");
                    SavePng(stem + ".png", cap.Width, cap.Height, cap.Rgba);
                    File.WriteAllText(stem + "-evidence.txt", sb.ToString());
                    int x0 = Math.Max(0, o.x - 30) * cw, y0 = Math.Max(0, o.y - 2) * ch;
                    int pw = Math.Min(36 * cw, cap.Width - x0), ph = Math.Min(5 * ch, cap.Height - y0);
                    int zoom = cap.Width > 2000 ? 2 : 3;
                    SavePng(stem + "-crop.png", pw * zoom, ph * zoom, ChromeNativeTests.Zoom(Crop(cap, x0, y0, pw, ph), pw, ph, zoom));
                }
            }
    }

    /// <summary>The two cells left of, two right of and two rows below <paramref name="v"/>, its whole height.</summary>
    internal static List<RingCell> Ring(GpuFrameCapture cap, SDLGpuRenderer r, ChromeScene scene, TView v)
    {
        SemanticSnapshot snap = scene.Capture();
        int cols = snap.Columns, rows = snap.Rows, cw = r.CellWidth, ch = r.CellHeight;
        var model = new byte[cols * rows];
        var owners = new int[cols * rows];
        CellTreatmentMask.BuildModel(snap, model, owners);
        var styledMask = new byte[cols * rows];
        CellTreatmentMask.BuildStyled(snap, styledMask, textAvailable: true);
        var pre = new Dictionary<(int, int), byte>();
        foreach (SemanticShadowCell s in snap.ShadowUnder) pre[(s.X, s.Y)] = s.Attr;
        TPoint o = v.Origin();
        var list = new List<RingCell>();
        for (int y = o.y; y < o.y + v.size.y + 2; y++)
            for (int x = o.x - 2; x < o.x + v.size.x + 2; x++)
            {
                if ((uint)x >= cols || (uint)y >= rows) continue;
                bool inside = x >= o.x && x < o.x + v.size.x && y < o.y + v.size.y;
                if (inside) continue;
                int i = y * cols + x, own = owners[i];
                TScreenChar cell = scene.Screen.GetChar((uint)x, (uint)y);
                bool inShadow = false;
                foreach (ref readonly SemanticNode node in snap.Nodes)
                    foreach (CellRect s in snap.ShadowOf(node)) if (s.Contains(x, y)) inShadow = true;
                list.Add(new RingCell(x, y, cell.GetText(), (byte)cell.Attr, own,
                    own >= 0 ? snap.Nodes[own].Role : SemanticRole.Unknown, (CellTreatment)styledMask[i], inShadow,
                    pre.TryGetValue((x, y), out byte a) ? a : -1, Mean(cap, x * cw, y * ch, cw, ch)));
            }
        return list;
    }

    /// <summary>
    /// Device-free: for probe pixels in the dialog's own edge cells but outside its panel (left margin, bottom margin) and
    /// one inside an editor cell, the underlay instances covering the pixel in painter order, with the node whose painter
    /// clip each one uses. The last opaque one is what the pixel shows (dialog-owned Replace cells draw no cell).
    /// </summary>
    internal static string Provenance(ChromeScene scene, SDLGpuRenderer r, StyledTheme theme)
    {
        SemanticSnapshot snap = scene.Capture();
        int cw = r.CellWidth, ch = r.CellHeight;
        var batch = new StyledInstanceBatch();
        StyledSceneProjection.Project(snap, cw, ch, 1f, theme, batch);
        TPoint o = scene.Themes.Origin();
        var probes = new (string, float, float)[]
        {
            ("dialog left margin", o.x * cw + 1.5f, (o.y + 8) * ch + ch / 2f),
            ("dialog bottom margin", (o.x + 10) * cw + cw / 2f, (o.y + scene.Themes.size.y) * ch - 2.5f),
            ("dialog right margin", (o.x + scene.Themes.size.x) * cw - 1.5f, (o.y + 8) * ch + ch / 2f),
        };
        var sb = new StringBuilder();
        foreach ((string what, float px, float py) in probes)
        {
            sb.AppendLine($"probe {what} px=({px:0.0},{py:0.0}) cell=({(int)(px / cw)},{(int)(py / ch)})");
            foreach (ref readonly StyledShapeInstance inst in batch.Underlay)
            {
                if (px < inst.ClipX0 || px >= inst.ClipX1 || py < inst.ClipY0 || py >= inst.ClipY1) continue;
                if (px < inst.X0 - inst.Soft || px >= inst.X1 + inst.Soft || py < inst.Y0 - inst.Soft || py >= inst.Y1 + inst.Soft) continue;
                var clip = new CellRect((int)(inst.ClipX0 / cw), (int)(inst.ClipY0 / ch),
                    (int)MathF.Ceiling(inst.ClipX1 / cw) - (int)(inst.ClipX0 / cw), (int)MathF.Ceiling(inst.ClipY1 / ch) - (int)(inst.ClipY0 / ch));
                string node = "?";
                for (int n = 0; n < snap.Nodes.Length; n++)
                    if (snap.Nodes[n].Bounds == clip) { node = $"{n}:{snap.Nodes[n].Role}"; }
                sb.AppendLine($"  underlay kind={inst.ShapeKind} shape=({inst.X0:0},{inst.Y0:0})-({inst.X1:0},{inst.Y1:0}) border={inst.Border:0.#} " +
                    $"fill=#{inst.FillRgba:X8} stroke=#{inst.StrokeRgba:X8} clipCells={clip.X},{clip.Y} {clip.Width}x{clip.Height} node≈{node}");
            }
        }
        return sb.ToString();
    }

    private static (int R, int G, int B) Pixel(GpuFrameCapture c, int x, int y)
    {
        int i = (y * c.Width + x) * 4;
        return (c.Rgba[i], c.Rgba[i + 1], c.Rgba[i + 2]);
    }

    internal static (double R, double G, double B) Mean(GpuFrameCapture c, int x0, int y0, int w, int h)
    {
        double r = 0, g = 0, b = 0;
        int n = 0;
        for (int y = y0; y < Math.Min(c.Height, y0 + h); y++)
            for (int x = x0; x < Math.Min(c.Width, x0 + w); x++)
            {
                int i = (y * c.Width + x) * 4;
                r += c.Rgba[i]; g += c.Rgba[i + 1]; b += c.Rgba[i + 2]; n++;
            }
        return n == 0 ? (0, 0, 0) : (r / n, g / n, b / n);
    }

    private static void SaveRing(GpuFrameCapture c, SDLGpuRenderer r, string label, ChromeScene scene, StyledTheme? theme, List<RingCell> ring)
    {
        string? dir = Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        string stem = Path.Combine(dir, $"{c.Backend}-e2b2-{label}");
        SavePng(stem + ".png", c.Width, c.Height, c.Rgba);
        var sb = new StringBuilder();
        sb.AppendLine($"backend={c.Backend} theme={(theme == null ? "classic" : theme.Id)} capture={c.Width}x{c.Height} cell={r.CellWidth}x{r.CellHeight} " +
            $"themeShadows={(theme == null ? "-" : theme.Decoration.Shadows.ToString())} dialog={scene.Themes.Origin().x},{scene.Themes.Origin().y} {scene.Themes.size.x}x{scene.Themes.size.y} " +
            $"editor={scene.Editor.Origin().x},{scene.Editor.Origin().y} {scene.Editor.size.x}x{scene.Editor.size.y}");
        foreach (RingCell k in ring)
            sb.AppendLine($"cell ({k.X},{k.Y}) '{k.Glyph}' coreAttr=0x{k.Attr:X2} owner={k.Owner}:{k.Role} styled={k.Styled} shadow={(k.InShadow ? 1 : 0)} " +
                $"pre={(k.PreShadowAttr < 0 ? "-" : $"0x{k.PreShadowAttr:X2}")} mean=({k.Mean.R:0},{k.Mean.G:0},{k.Mean.B:0})");
        if (theme != null) sb.Append(Provenance(scene, r, theme));
        File.WriteAllText(stem + "-evidence.txt", sb.ToString());
        // The dialog's lower-left corner and bottom edge: 12 columns from 4 left of it, 5 rows ending 2 below it.
        int cw = r.CellWidth, ch = r.CellHeight;
        TPoint o = scene.Themes.Origin();
        int x = Math.Max(0, o.x - 4), y = Math.Max(0, o.y + scene.Themes.size.y - 3);
        int w = Math.Min(16, (int)scene.Screen.Width - x), h = Math.Min(5, (int)scene.Screen.Height - y);
        int pw = Math.Min(w * cw, c.Width - x * cw), ph = Math.Min(h * ch, c.Height - y * ch);
        if (pw <= 0 || ph <= 0) return;
        byte[] px = Crop(c, x * cw, y * ch, pw, ph);
        int zoom = c.Width > 2000 ? 2 : 3;
        SavePng(stem + "-crop.png", pw * zoom, ph * zoom, ChromeNativeTests.Zoom(px, pw, ph, zoom));
    }
}
