using TSharpVision.CodeEditor;
using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.HexView;
using TSharpVision.Semantics;
using TSharpVision.TableView;
using TSharpVision.Terminal;
using static TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes.ExtensionViewsR3cScene;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20-R3c on the real GPU (opt-in <see cref="NativeGpuFactAttribute"/>): the four extension views in a classic frame and in
/// three kinds of theme. Set <c>TSV_STYLED_CAPTURE_DIR</c> to save <c>{backend}-r3c-{view}-{theme}-{density}x.png</c>.
/// </summary>
[Collection("SDL initialization")]
public sealed class ExtensionViewsR3cNativeTests
{
    private static readonly string[] ThemeIds = ["modern-light", "modern-dark", "fixture-bevel", PackagedThemes.ComputerId, PackagedThemes.LinedId,
            .. AtariAssets.Among("atari-8", "atari-st-gem")];

    [NativeGpuFact]
    public void Extension_views_at_1x() => Views_at(1f);

    [NativeGpuFact]
    public void Extension_views_at_2x() => Views_at(2f);

    private static void Views_at(float density)
    {
        using var session = NativeThemeSession.Open();
        SDLGpuRenderer r = session.Renderer;
        if (density != 1f) r.RequestPixelDensity(density);
        using var scene = new VisualClosureE6bScene();
        foreach ((string name, SemanticRole role, Func<TView> open) in new (string, SemanticRole, Func<TView>)[]
        {
            ("table", SemanticRole.Table, () => ExtensionViewsR3cScene.Table(new MixedRows(), out _)),
            ("hex", SemanticRole.HexDump, () => VisualClosureE6bScene.HexWindow(out _)),
            ("code", SemanticRole.CodeText, () => { TCodeWindow w = Code(out TCodeEditor e); e.SetSelect(150, 190, false); return w; }),
            ("terminal", SemanticRole.Terminal, () => ExtensionViewsR3cScene.Terminal(out _)),
        })
        {
            scene.Show(open());
            scene.Settle();
            SemanticSnapshot snapshot = scene.Capture();
            GpuFrameCapture classic = Take(null, "classic");
            foreach (string id in ThemeIds)
            {
                StyledTheme theme = Theme(id);
                GpuFrameCapture frame = Take(theme, id);
                Assert.True(frame.Styled, r.StyledUnavailableReason ?? "not styled");
                var cpu = new Frame(scene, theme);
                SemanticNode node = cpu.Node(role);
                int cw = r.CellWidth, ch = r.CellHeight, papers = 0;
                foreach (CellRect v in snapshot.VisibleOf(node))
                    for (int y = v.Y; y < v.Bottom; y++)
                        for (int x = v.X; x < v.Right; x++)
                        {
                            // A blank cell shows exactly its paper in the middle (the caret and the lines are elsewhere).
                            if (scene.Screen.GetChar((uint)x, (uint)y).Character != ' ' || cpu.Treatment(x, y) == CellTreatmentMask.Replace) continue;
                            if (scene.Caret() is var (cx, cy, _) && (cx, cy) == (x, y)) continue;
                            if (role == SemanticRole.HexDump) continue; // its lines stand in blank cells: checked below
                            Assert.True(cpu.At(x, y).Paper == Pixel(frame, x * cw + cw * 3 / 4, y * ch + ch / 2), $"{name} {id} {density}x: paper of {x},{y}");
                            papers++;
                        }
                if (role == SemanticRole.HexDump)
                {
                    SemanticPart[] columns = snapshot.PartsOf(node).ToArray();
                    int mid = columns[0].Bounds.Y * ch + 2; // above the glyphs
                    Assert.Equal(theme.Panel, Pixel(frame, columns[0].Bounds.X * cw + cw, mid));
                    Assert.Equal(theme.List, Pixel(frame, columns[1].Bounds.X * cw + cw, mid));
                    Assert.Equal(theme.List, Pixel(frame, columns[2].Bounds.X * cw + cw, mid));
                }
                else Assert.True(papers > 50);
                if (role == SemanticRole.Table)
                {
                    SemanticPart[] lines = [.. snapshot.PartsOf(node).ToArray().Where(p => p.Role == SemanticRole.TableLine)];
                    Assert.True(lines.Length > 3);
                    foreach (SemanticPart line in lines)
                    {
                        bool vertical = (line.State & SemanticState.Vertical) != 0;
                        // On an ordinary row (the fourth), or on the row of the line under the titles.
                        int length = vertical ? cw : ch, at = vertical ? line.Bounds.X * cw : line.Bounds.Y * ch;
                        int across = vertical ? (node.Bounds.Y + 5) * ch + 2 : node.Bounds.X * cw + cw;
                        int inked = Enumerable.Range(at, length).Count(i =>
                            (vertical ? Pixel(frame, i, across) : Pixel(frame, across, i)) == (vertical ? theme.Separator : theme.ListBorder));
                        Assert.True(inked == Math.Max(1, (int)density), $"{id} {density}x: line at {line.Bounds} has {inked} pixels");
                    }
                }
                if (role == SemanticRole.Terminal) Assert.NotEqual(classic.Rgba, frame.Rgba); // the frame around it
            }
            // Classic after the themes is the very same picture.
            Assert.Equal(classic.Rgba, Take(null, "classic").Rgba);

            GpuFrameCapture Take(StyledTheme? theme, string id)
            {
                GpuFrameCapture frame = ControlsE6aNativeCaptureTests.Capture(session, scene.Screen, scene.Caret(), theme, theme == null ? null : snapshot);
                if (Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR") is { Length: > 0 } directory)
                {
                    Directory.CreateDirectory(directory);
                    SavePng(Path.Combine(directory, $"{frame.Backend}-r3c-{name}-{id}-{density:0}x.png"), frame.Width, frame.Height, frame.Rgba);
                }
                return frame;
            }
        }
    }

    [NativeGpuFact]
    public void Multi_state_marks_are_drawn_over_their_boxes()
    {
        using var session = NativeThemeSession.Open();
        using var scene = new VisualClosureE6bScene();
        var states = new TMultiCheckBoxes(new TRect(2, 2, 27, 5), new TSItem("a", new TSItem("b", new TSItem("c", null))),
            3, TMultiCheckBoxes.cfTwoBits, " ~x") { value = 0b10_01_00 };
        var dialog = new TDialog(new TRect(0, 0, 40, 10), "states");
        dialog.Insert(new TButton(new TRect(2, 7, 14, 9), "OK", Views.cmOK, 0));
        dialog.Insert(states);
        dialog.current?.SetState(Views.sfFocused, false);
        scene.Show(dialog);
        SemanticSnapshot snapshot = scene.Capture();
        SemanticPart[] items = snapshot.PartsOf(snapshot.Nodes.ToArray().Single(n => n.TypeName == nameof(TMultiCheckBoxes))).ToArray();
        foreach (string id in ThemeIds)
        {
            StyledTheme theme = Theme(id);
            GpuFrameCapture frame = ControlsE6aNativeCaptureTests.Capture(session, scene.Screen, scene.Caret(), theme, snapshot);
            if (Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR") is { Length: > 0 } directory)
                SavePng(Path.Combine(Directory.CreateDirectory(directory).FullName, $"{frame.Backend}-r3c-states-{id}-1x.png"), frame.Width, frame.Height, frame.Rgba);
            int cw = session.Renderer.CellWidth, ch = session.Renderer.CellHeight;
            var inks = new HashSet<uint>[3];
            for (int i = 0; i < 3; i++)
            {
                inks[i] = [];
                int cx = items[i].Bounds.X * cw + cw * 5 / 2, cy = items[i].Bounds.Y * ch + ch / 2;
                for (int y = cy - 4; y <= cy + 4; y++)
                    for (int x = cx - 4; x <= cx + 4; x++) inks[i].Add(Pixel(frame, x, y));
            }
            Assert.Single(inks[0]);             // an empty box
            Assert.True(inks[1].Count > 1, id); // a mark on its box
            Assert.True(inks[2].Count > 1, id);
        }
    }

    private static uint Pixel(GpuFrameCapture frame, int x, int y)
    {
        int at = (y * frame.Width + x) * 4;
        return (uint)(frame.Rgba[at] << 24 | frame.Rgba[at + 1] << 16 | frame.Rgba[at + 2] << 8 | frame.Rgba[at + 3]);
    }
}
