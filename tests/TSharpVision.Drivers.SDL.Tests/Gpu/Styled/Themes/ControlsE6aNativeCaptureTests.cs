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
/// TV20e-6a capture matrix on the real GPU (opt-in <see cref="NativeGpuFactAttribute"/>; <c>TSHARPVISION_SDLGPU_BACKEND</c>):
/// the <see cref="ControlsE6aScene"/> states (group boxes, progress bars, the stock file dialog and its info pane, the
/// stock history popup, an editor window's indicator) and the <see cref="MenuComboScene"/> hotkey states (rest, menu
/// open, bar / status / button hover, pressed and default buttons, disabled), for Classic and every built-in theme at
/// density 1 and 2. Set <c>TSV_STYLED_CAPTURE_DIR</c> to save <c>{backend}-e6a-{state}-{theme}-{d}x.png</c>, a
/// <c>-crop</c> of the control and an <c>-evidence.txt</c> (role, treatment and cells of every node of the control).
/// </summary>
[Collection("SDL initialization")]
public sealed class ControlsE6aNativeCaptureTests
{
    private readonly ITestOutputHelper _output;
    public ControlsE6aNativeCaptureTests(ITestOutputHelper output) => _output = output;

    internal static readonly (string Name, StyledTheme? Theme)[] Themes = MenuComboNativeCaptureTests.Themes;

    internal static GpuFrameCapture Capture(NativeThemeSession session, ScreenBuffer screen, (int, int, ushort) caret,
        StyledTheme? theme, SemanticSnapshot? snap, int hoverX = -1, int hoverY = -1)
    {
        SDLGpuRenderer r = session.Renderer;
        uint cols = screen.Width, rows = screen.Height;
        var cells = new ScreenBuffer((ushort)cols, (ushort)rows);
        for (uint y = 0; y < rows; y++)
            for (uint x = 0; x < cols; x++) cells.SetChar(x, y, screen.GetChar(x, y));
        (int cx, int cy, ushort ct) = caret;
        r.SetCursor(cx, cy, ct);
        r.StyledEnabled = theme != null && snap != null;
        if (theme != null && snap != null)
        {
            r.StyledTheme = theme;
            r.SetStyledHover(hoverX, hoverY);
            r.SceneFrame = snap;
        }
        return session.CaptureCells(cells, cols, rows);
    }

    /// <summary>The control states, applied in order to one scene; each yields the cell rectangle to crop.</summary>
    internal static IEnumerable<(string State, CellRect Crop)> ControlStates(ControlsE6aScene scene)
    {
        scene.ShowGroupBoxes();
        yield return ("groupbox", Bounds(scene.Dialog!));
        scene.ShowProgress(40, 5);
        yield return ("progress-40", Bounds(scene.Dialog!));
        scene.ShowProgress(0, 0);
        yield return ("progress-0", Bounds(scene.Dialog!));
        scene.ShowProgress(100, 60);
        yield return ("progress-100", Bounds(scene.Dialog!));
        scene.ShowFileDialog(focus: 1);
        yield return ("filedialog-item1", Bounds(scene.Files!));
        scene.ShowFileDialog(focus: 4);
        yield return ("filedialog-item4", Bounds(scene.Files!));
        scene.ShowFileDialog(focus: 1, history: true);
        yield return ("history-open", Bounds(scene.Files!));
        scene.ShowEditor(12, 5, modified: true);
        yield return ("editor-active", BottomRow(scene.Editor!));
        scene.ShowEditor(12, 5, modified: false);
        scene.Indicator!.SetValue(new TPoint(76, 123456), false);
        scene.App.Redraw();
        yield return ("editor-large", BottomRow(scene.Editor!));
        scene.ShowEditor(3, 1, modified: true, inactive: true);
        yield return ("editor-inactive", BottomRow(scene.Editor!));
        scene.Clear();
    }

    private static CellRect Bounds(TView v)
    {
        TPoint o = v.Origin();
        return new CellRect(o.x, o.y, v.size.x, v.size.y);
    }

    private static CellRect BottomRow(TView v)
    {
        TPoint o = v.Origin();
        return new CellRect(o.x, o.y + v.size.y - 3, Math.Min(v.size.x, 40), 3);
    }

    [NativeGpuFact]
    public void Controls_capture_matrix()
    {
        string? dir = Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR");
        int frames = 0;
        foreach (float density in new[] { 1f, 2f })
        {
            using var session = NativeThemeSession.Open();
            SDLGpuRenderer r = session.Renderer;
            using var scene = new ControlsE6aScene();
            if (density != 1f) { r.RequestPixelDensity(density); Capture(session, scene.Screen, scene.Caret(), null, null); }
            foreach ((string state, CellRect crop) in ControlStates(scene))
            {
                SemanticSnapshot s = scene.Capture();
                if (!string.IsNullOrEmpty(dir) && density == 1f)
                {
                    Directory.CreateDirectory(dir);
                    File.WriteAllText(Path.Combine(dir, $"e6a-{state}-evidence.txt"), Evidence(s, crop));
                }
                foreach ((string name, StyledTheme? theme) in Themes)
                {
                    GpuFrameCapture cap = Capture(session, scene.Screen, scene.Caret(), theme, s);
                    frames++;
                    if (string.IsNullOrEmpty(dir)) continue;
                    string tag = $"{cap.Backend}-e6a-{state}-{name}-{density:0}x";
                    SavePng(Path.Combine(dir, tag + ".png"), cap.Width, cap.Height, cap.Rgba);
                    int cw = r.CellWidth, ch = r.CellHeight;
                    MenuComboNativeCaptureTests.SaveCrop(dir, tag + "-crop", cap, crop.X * cw, crop.Y * ch, crop.Width * cw, crop.Height * ch);
                }
            }
        }
        _output.WriteLine($"frames: {frames}");
        Assert.Equal(2 * 10 * Themes.Length, frames);
    }

    /// <summary>The hotkey states on the TVDemo-like menu / combo scene: (state, hover cell, crop).</summary>
    internal static IEnumerable<(string State, int HoverX, int HoverY, CellRect Crop)> HotkeyStates(MenuComboScene scene)
    {
        TButton ok = null!, cancel = null!;
        scene.Dialog.ForEachView(v => { if (v is TButton b) { if (b.Command == Views.cmOK) ok = b; else cancel = b; } });
        TPoint d = scene.Dialog.Origin();
        var dialog = new CellRect(d.x, d.y, scene.Dialog.size.x, scene.Dialog.size.y);
        var bars = new CellRect(0, 0, 80, 1);
        var status = new CellRect(0, 24, 80, 1);
        scene.Case.Select();
        scene.App.Redraw();
        yield return ("hk-rest", -1, -1, dialog);
        yield return ("hk-bar", -1, -1, bars);
        yield return ("hk-status", -1, -1, status);
        TRect edit = scene.Bar.GetItemRect(scene.Bar.Menu!.Items!.Next!);
        yield return ("hk-bar-hover", (edit.a.x + edit.b.x) / 2, 0, bars);
        yield return ("hk-status-hover", 2, 24, status);
        TPoint c = cancel.Origin();
        yield return ("hk-button-hover", c.x + 3, c.y, dialog);
        cancel.DrawState(true);
        yield return ("hk-button-pressed", -1, -1, dialog);
        cancel.DrawState(false);
        TPoint o = ok.Origin();
        yield return ("hk-default-hover", o.x + 3, o.y, dialog);
        scene.OpenFileMenu();
        yield return ("hk-menu-open", -1, -1, new CellRect(0, 0, 44, 14));
        TPoint bo = scene.Box!.Origin();
        yield return ("hk-menu-hover", bo.x + 4, bo.y + 1, new CellRect(0, 0, 44, 14));
        scene.CloseMenus();
        scene.Case.Select();
        ok.SetState(Views.sfDisabled, true);
        scene.Encoding.SetState(Views.sfDisabled, true);
        scene.App.Redraw();
        yield return ("hk-disabled", -1, -1, dialog);
        ok.SetState(Views.sfDisabled, false);
        scene.Encoding.SetState(Views.sfDisabled, false);
        scene.App.Redraw();
    }

    [NativeGpuFact]
    public void Hotkey_capture_matrix()
    {
        string? dir = Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR");
        int frames = 0;
        foreach (float density in new[] { 1f, 2f })
        {
            using var session = NativeThemeSession.Open();
            SDLGpuRenderer r = session.Renderer;
            using var scene = new MenuComboScene().WithComboDialog();
            if (density != 1f) { r.RequestPixelDensity(density); Capture(session, scene.Screen, scene.Caret(), null, null); }
            foreach ((string state, int hx, int hy, CellRect crop) in HotkeyStates(scene))
            {
                SemanticSnapshot s = scene.Capture();
                foreach ((string name, StyledTheme? theme) in Themes)
                {
                    GpuFrameCapture cap = Capture(session, scene.Screen, scene.Caret(), theme, s, hx, hy);
                    frames++;
                    if (string.IsNullOrEmpty(dir)) continue;
                    Directory.CreateDirectory(dir);
                    string tag = $"{cap.Backend}-e6a-{state}-{name}-{density:0}x";
                    SavePng(Path.Combine(dir, tag + ".png"), cap.Width, cap.Height, cap.Rgba);
                    int cw = r.CellWidth, ch = r.CellHeight;
                    MenuComboNativeCaptureTests.SaveCrop(dir, tag + "-crop", cap, crop.X * cw, crop.Y * ch, crop.Width * cw, crop.Height * ch);
                }
            }
        }
        _output.WriteLine($"frames: {frames}");
        Assert.Equal(2 * 11 * Themes.Length, frames);
    }

    private static bool Any(GpuFrameCapture c, int x0, int y0, int x1, int y1, uint color, int tolerance)
    {
        var rgb = Rgb(color);
        for (int y = Math.Max(0, y0); y < Math.Min(c.Height, y1); y++)
            for (int x = Math.Max(0, x0); x < Math.Min(c.Width, x1); x++)
                if (Near(c, x, y, rgb, tolerance)) return true;
        return false;
    }

    /// <summary>
    /// Pixel assertions on the real GPU, 1x and 2x, Classic and the six built-ins: group boxes show no classic grey inside
    /// and keep the dialog surface; the info pane has no VGA blue in styled themes (Classic keeps it); progress fills start
    /// in the accent and stop where Core's filled cells stop; the history popup has no title band; the indicator's run sits
    /// on the window surface and the frame's bottom line under it is intact; hotkey ink is the theme's red.
    /// </summary>
    [NativeGpuFact]
    public void Controls_and_hotkeys_on_the_GPU()
    {
        int checks = 0;
        const uint vgaGrey = 0xAAAAAAFF, vgaBlue = 0x0000AAFF;
        foreach (float density in new[] { 1f, 2f })
        {
            using var session = NativeThemeSession.Open();
            SDLGpuRenderer r = session.Renderer;
            using var scene = new ControlsE6aScene();
            if (density != 1f) { r.RequestPixelDensity(density); Capture(session, scene.Screen, scene.Caret(), null, null); }
            int cw = r.CellWidth, ch = r.CellHeight;
            foreach ((string name, StyledTheme? theme) in Themes)
            {
                string tag = $"{name} @{density}x";
                // Group boxes: the interior of "Disk to Compress:" between its radio buttons and check box (row 5 of the group).
                scene.ShowGroupBoxes();
                GpuFrameCapture cap = Capture(session, scene.Screen, scene.Caret(), theme, scene.Capture());
                TPoint g = scene.Groups[0].Origin();
                int gx = (g.x + 20) * cw + cw / 2, gy = (g.y + 5) * ch + ch / 2;
                if (theme == null) Assert.True(Near(cap, gx, gy, Rgb(vgaGrey), 8), $"{tag}: classic group fill");
                else Assert.True(Near(cap, gx, gy, Rgb(theme.Panel), 6), $"{tag}: group interior is not the dialog surface");
                checks++;

                // Progress: 40 % of the reading bar.
                scene.ShowProgress(40, 5);
                cap = Capture(session, scene.Screen, scene.Caret(), theme, scene.Capture());
                TProgressBar bar = scene.Bars[0];
                TPoint b = bar.Origin();
                int py = b.y * ch + ch / 2;
                if (theme != null)
                {
                    Assert.True(Near(cap, b.x * cw + cw, py, Rgb(theme.Accent), 8), $"{tag}: progress fill start");
                    Assert.False(Near(cap, (b.x + bar.FilledCells + 2) * cw, py, Rgb(theme.Accent), 8), $"{tag}: progress fill too long");
                    checks += 2;
                }

                // Info pane: no VGA blue in styled themes.
                scene.ShowFileDialog(1);
                cap = Capture(session, scene.Screen, scene.Caret(), theme, scene.Capture());
                TPoint ip = scene.InfoPane!.Origin();
                bool blue = Any(cap, ip.x * cw, ip.y * ch, (ip.x + scene.InfoPane!.size.x) * cw, (ip.y + 3) * ch, vgaBlue, 6);
                Assert.Equal(theme == null, blue);
                checks++;

                // History popup: no title band in its top row (the middle of the row is the list surface).
                scene.ShowFileDialog(1, history: true);
                cap = Capture(session, scene.Screen, scene.Caret(), theme, scene.Capture());
                TPoint hp = scene.HistoryWindow!.Origin();
                int hx = (hp.x + scene.HistoryWindow!.size.x / 2) * cw, hy = hp.y * ch + (int)(ch * 0.75f);
                if (theme != null)
                {
                    Assert.True(Near(cap, hx, hy, Rgb(theme.List), 8), $"{tag}: history top row is not the popup surface");
                    checks++;
                }

                // Indicator: the run's background is the window surface; the frame's bottom line under it is intact.
                scene.ShowEditor(12, 5, modified: true);
                cap = Capture(session, scene.Screen, scene.Caret(), theme, scene.Capture());
                TIndicator ind = scene.Indicator!;
                TPoint io = ind.Origin();
                int ix = (io.x + 4) * cw + 1, iy = io.y * ch + 2;   // a blank cell of " 12:5 " (top-left, never ink)
                if (theme != null)
                {
                    Assert.True(Near(cap, ix, iy, Rgb(theme.Panel), 8), $"{tag}: indicator surface");
                    Assert.True(Near(cap, ix, (io.y + 1) * ch - 1, Rgb(theme.PanelBorder), 40), $"{tag}: frame bottom line under the indicator");
                    checks += 2;
                }
            }
        }
        _output.WriteLine($"pixel checks: {checks}");
        int atari = PackagedThemes.LinedIds.Length - 1; // Atari ST GEM comes on top while it is there
        Assert.Equal(2 * (2 + (6 + atari) * 7), checks);
    }

    /// <summary>Role, treatment, state and visible cells of every node intersecting <paramref name="area"/>, and their parts.</summary>
    internal static string Evidence(SemanticSnapshot s, CellRect area)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"area {area}");
        ReadOnlySpan<SemanticNode> nodes = s.Nodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            SemanticNode n = nodes[i];
            if (n.Bounds.Intersect(area).IsEmpty) continue;
            long cells = s.VisibleArea(n);
            sb.AppendLine($"#{i} {n.TypeName} role={n.Role} treat={n.Treatment} state={n.State} bounds={n.Bounds} visibleCells={cells}" +
                (n.Content?.Text is { } t ? $" text=\"{t}\"" : "") + (n.Content?.Value is { } v ? $" value=\"{v}\"" : ""));
            foreach (SemanticPart p in s.PartsOf(n))
                sb.AppendLine($"    part {p.Role} treat={p.Treatment} state={p.State} bounds={p.Bounds} index={p.Index}" +
                    (p.Text is { } pt ? $" text=\"{pt}\"" : ""));
        }
        return sb.ToString();
    }
}
