using TSharpVision.Constants;
using TSharpVision.Samples.TVDemo;
using Xunit;

namespace TSharpVision.Tests.Samples;

/// <summary>
/// TV20-R2d: the text of the demo's plain windows follows them when the screen gets another grid, as it does when a theme
/// whose font owns the cell grid is applied at run time (a 12x27 cell becomes 16x24: 120x37 cells become 90x41).
/// </summary>
[Collection("NonParallel")]
public sealed class TVDemoGridChangeR2dTests
{
    [Theory]
    [InlineData(120, 37, 90, 41)]
    [InlineData(120, 37, 100, 37)]
    [InlineData(80, 25, 120, 37)]
    public void Window_text_stays_inside_the_frame_and_whole(int columns, int rows, int newColumns, int newRows)
    {
        using var demo = new DemoTestScope(columns, rows);
        ScriptedDemoApp app = demo.App;
        app.RunCommand(ShowcaseCmd.NewWindow);
        TWindow[] windows = [.. ScriptedDemoApp.Descendants(app.DeskTop!).OfType<TWindow>()];
        Assert.Equal(2, windows.Length);
        Assert.All(windows, AssertWhole);

        Resize(app, newColumns, newRows);
        Assert.Equal((newColumns, newRows), (app.size.x, app.size.y));
        Assert.All(windows, AssertWhole);

        Resize(app, columns, rows);
        Assert.All(windows, AssertWhole);
    }

    private static void Resize(ScriptedDemoApp app, int columns, int rows)
    {
        TScreen.ScreenWidth = (ushort)columns;
        TScreen.ScreenHeight = (ushort)rows;
        TScreen.ScreenBuffer = new ScreenBuffer((ushort)columns, (ushort)rows);
        TEvent resized = ScriptedDemoApp.CommandEvent(Views.cmScreenResized);
        app.HandleEvent(ref resized);
    }

    private static void AssertWhole(TWindow window)
    {
        TStaticText view = Assert.Single(ScriptedDemoApp.Descendants(window).OfType<TStaticText>());
        TRect text = view.GetBounds(), frame = window.GetExtent();
        Assert.True(text.a.x > 0 && text.a.y > 0 && text.b.x < frame.b.x && text.b.y < frame.b.y,
            $"{window.GetTitle(80)}: text {text.a.x},{text.a.y}-{text.b.x},{text.b.y} in a frame of {frame.b.x}x{frame.b.y}");
        view.GetText(out string whole);
        string shown = Shown(window);
        Assert.Equal(whole.Split((char[])[' ', '\n'], StringSplitOptions.RemoveEmptyEntries),
            shown.Split((char[])[' ', '\n'], StringSplitOptions.RemoveEmptyEntries));
    }

    // The rows of the text as they are on the screen, drawn by the window that is in front.
    private static string Shown(TWindow window)
    {
        window.Select();
        TView view = Assert.Single(ScriptedDemoApp.Descendants(window).OfType<TStaticText>());
        TPoint origin = view.MakeGlobal(new TPoint(0, 0));
        ScreenBuffer screen = TScreen.ScreenBuffer!;
        return string.Join('\n', Enumerable.Range(0, view.size.y).Select(y => string.Concat(
            Enumerable.Range(0, view.size.x).Select(x => screen.GetChar((uint)(origin.x + x), (uint)(origin.y + y)).Character))));
    }
}
