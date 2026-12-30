using TSharpVision.Constants;
using TSharpVision.Samples.TVDemo;
using TSharpVision.Tests.Dialogs;
using Xunit;

namespace TSharpVision.Tests.Samples;

[Collection("NonParallel")]
public sealed class CustomSurfacesDemoTests
{
    [Theory]
    [InlineData(80, 25)]
    [InlineData(40, 12)]
    public void The_demo_runs_over_the_program_and_Esc_closes_it(int width, int height)
    {
        using var scope = new DemoTestScope(width, height);
        ScriptedDemoApp app = scope.App;
        CustomSurfacesScreen? screen = null;
        void Send(ushort key) => app.Step(() => ComboInput.Send(ComboInput.Key(key)));
        app.Step(() =>
        {
            screen = app.Modal<CustomSurfacesScreen>();
            Assert.Equal(app.size, screen.size);
            Assert.Same(screen.Files, screen.current);
        });
        Send(Keys.kbDown);
        Send(Keys.kbIns);
        app.Step(() =>
        {
            Assert.Equal(4, screen!.Files.Current);
            Assert.DoesNotContain(3, screen.Files.Marked);
        });
        Send(Keys.kbTab);
        app.Step(() => Assert.Same(screen!.Document, screen.current));
        Send(Keys.kbDown);
        app.Step(() => Assert.Equal(4, screen!.Document.Caret.y));
        Send(Keys.kbTab);
        app.Step(() => Assert.Same(screen!.Prompt, screen.current));
        Send(Keys.kbTab);
        app.Step(() => Assert.Same(screen!.Files, screen.current));
        Send(Keys.kbEsc);
        app.RunCommand(ShowcaseCmd.CustomSurfaces);
        Assert.NotNull(screen);
    }
}
