using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.Semantics;
using static TSharpVision.Drivers.SDL.Gpu.Styled.StyledSceneProjection;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20-R2d (R0-035): the well of a help topic fills the viewer's whole cells, because the text starts in the first
/// column. The geometry is checked device-free, the first column's pixels on the real GPU.
/// </summary>
[Collection("SDL initialization")]
public sealed class HelpWellR2dTests
{
    private static readonly StyledTheme Rounded = StyledTheme.Light;

    private static readonly StyledTheme Pixel = StyledTheme.Light with
    {
        Decoration = StyledTheme.Light.Decoration with { Corners = StyledCornerStyle.Square },
    };

    private static readonly StyledTheme Sunken = StyledTheme.Light with
    {
        Decoration = StyledTheme.Light.Decoration with { Corners = StyledCornerStyle.Square, Fields = StyledFieldStyle.Sunken },
    };

    private static StyledTheme Look(string name) => name switch
    {
        "rounded" => Rounded,
        "pixel" => Pixel,
        "sunken" => Sunken,
        _ => StyledTheme.FromId(name) ?? PackagedThemes.Get(name),
    };

    private static THelpViewer Shown(VisualClosureE6bScene scene)
    {
        THelpWindow window = scene.HelpWindow();
        scene.Show(window);
        return window.Viewer!;
    }

    private static StyledShapeInstance Well(VisualClosureE6bScene scene, StyledTheme theme, int cw, int ch, float density)
    {
        SemanticSnapshot s = scene.Capture();
        var input = new StyledProjectionInput { Text = new StyledTextAtlas(new FakeTextRasterizer()) };
        var owners = new int[s.Columns * s.Rows];
        CellTreatmentMask.BuildModel(s, new byte[owners.Length], owners);
        input.Owners = owners;
        var batch = new StyledInstanceBatch();
        Project(s, cw, ch, density, theme, input, batch);
        CellRect b = s.Nodes.ToArray().Single(n => n.Role == SemanticRole.HelpText).Bounds;
        // The topmost list surface over the middle of the topic (GEM's window and list share a colour).
        float x = (b.X + b.Right) * 0.5f * cw, y = (b.Y + b.Bottom) * 0.5f * ch;
        return batch.Underlay.ToArray().Last(i => i.FillRgba == theme.List && i.ShapeKind == StyledShapeKind.RoundedRect
            && i.X0 < x && i.X1 > x && i.Y0 < y && i.Y1 > y && i.Y1 - i.Y0 > 2 * ch);
    }

    [Theory]
    [InlineData("rounded", 10, 20, 1f)]
    [InlineData("rounded", 25, 50, 2.5f)]
    [InlineData("rounded", 16, 24, 1f)] // a cell that a theme's font owns
    [InlineData("pixel", 10, 20, 1f)]
    [InlineData("pixel", 16, 24, 1f)]
    [InlineData("pixel", 20, 40, 2f)]
    [InlineData("sunken", 10, 20, 1f)]
    [InlineData("sunken", 16, 24, 1f)]
    [InlineData("fixture-computer", 16, 16, 1f)]
    [AtariInlineData("atari-8", 16, 16, 1f)]
    [InlineData("fixture-lined", 16, 32, 1f)]
    [AtariInlineData("atari-st-gem", 16, 32, 1f)]
    [InlineData("fixture-bevel", 10, 20, 1f)]
    [InlineData("fixture-lights-dark", 10, 20, 1f)]
    public void The_well_is_the_viewers_cells_and_its_line_stays_on_the_edge(string look, int cw, int ch, float density)
    {
        StyledTheme theme = Look(look);
        using var scene = new VisualClosureE6bScene();
        THelpViewer viewer = Shown(scene);
        TPoint at = viewer.MakeGlobal(new TPoint(0, 0));
        StyledShapeInstance well = Well(scene, theme, cw, ch, density);
        Assert.Equal((at.x * (float)cw, at.y * (float)ch, (at.x + viewer.size.x) * (float)cw, (at.y + viewer.size.y) * (float)ch),
            (well.X0, well.Y0, well.X1, well.Y1));
        if (theme.Decoration.Fields == StyledFieldStyle.Sunken)
            Assert.Equal((0f, 0f), (well.Border, well.Radius)); // flat, as before
        else
        {
            Assert.InRange(well.Border, 0.5f, Math.Max(1f, theme.Metrics.BorderWidth * density));
            Assert.Equal(theme.ListBorder, well.StrokeRgba);
        }
    }

    [Fact]
    public void Scrolling_and_following_links_keep_the_well_and_the_text_cells()
    {
        using var scene = new VisualClosureE6bScene();
        THelpViewer viewer = Shown(scene);
        viewer.owner!.ChangeBounds(new TRect(10, 3, 60, 13)); // shorter than the topic
        scene.App.Redraw();
        StyledShapeInstance before = Well(scene, Pixel, 10, 20, 1f);
        viewer.ScrollTo(0, 3);
        scene.App.Redraw();
        Assert.Equal(3, viewer.delta.y);
        StyledShapeInstance after = Well(scene, Pixel, 10, 20, 1f);
        Assert.Equal((before.X0, before.Y0, before.X1, before.Y1), (after.X0, after.Y0, after.X1, after.Y1));
        scene.Key(Keys.kbEnter);
        after = Well(scene, Pixel, 10, 20, 1f);
        Assert.Equal((before.X0, before.Y0, before.X1, before.Y1), (after.X0, after.Y0, after.X1, after.Y1));
    }

    [NativeGpuTheory]
    [InlineData("rounded", false)]
    [InlineData("rounded", true)]
    [InlineData("pixel", false)]
    [InlineData("pixel", true)]
    [InlineData("sunken", false)]
    [InlineData("fixture-computer", false)]
    [AtariInlineData("atari-8", false)]
    [InlineData("fixture-lined", false)]
    [AtariInlineData("atari-st-gem", false)]
    public void The_first_column_is_drawn_on_the_list_surface(string look, bool fontOwned)
    {
        StyledTheme theme = Look(look);
        using var native = NativeThemeSession.Open();
        if (fontOwned) native.Renderer.RequestGrid(SdlBitmapGrid.Create(8, 12, 10, 2, 2));
        using var scene = new VisualClosureE6bScene();
        THelpViewer viewer = Shown(scene);
        GpuFrameCapture frame = ControlsE6aNativeCaptureTests.Capture(native, scene.Screen, (-1, -1, 0), theme, scene.Capture());
        if (frame.Height != native.Renderer.CellHeight * scene.Screen.Height)
            frame = ControlsE6aNativeCaptureTests.Capture(native, scene.Screen, (-1, -1, 0), theme, scene.Capture());
        int cw = (int)(frame.Width / scene.Screen.Width), ch = (int)(frame.Height / scene.Screen.Height);
        if (fontOwned) Assert.Equal((16, 24), (cw, ch));

        int blank = 0;
        for (int row = 1; row < viewer.size.y - 1; row++)
        {
            TPoint cell = viewer.MakeGlobal(new TPoint(0, row));
            if (scene.Screen.GetChar((uint)cell.x, (uint)cell.y).Character != ' ') continue;
            blank++;
            // Pixel 0 is the well's own line; the last quarter may hold the plate of a selected link beside the cell.
            for (int y = 0; y < ch; y++)
                for (int x = 1; x < cw * 3 / 4; x++)
                {
                    int at = ((cell.y * ch + y) * frame.Width + cell.x * cw + x) * 4;
                    uint rgba = (uint)(frame.Rgba[at] << 24 | frame.Rgba[at + 1] << 16 | frame.Rgba[at + 2] << 8 | 0xFF);
                    Assert.True(rgba == theme.List, $"{look} row {row}, pixel {x},{y}: {rgba:X8}, not {theme.List:X8}");
                }
        }
        Assert.True(blank > 0, "no blank first column to look at");
    }
}
