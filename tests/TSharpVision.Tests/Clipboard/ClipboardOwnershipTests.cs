using Xunit;
using TSharpVision.Tests.Infrastructure;

namespace TSharpVision.Tests.Clipboard;

/// <summary>API-10: a service the application chooses is neither replaced nor removed by a driver.</summary>
[Collection("NonParallel")]
public sealed class ClipboardOwnershipTests : IDisposable
{
    private sealed class FakeService : IClipboardService
    {
        public bool IsAvailable => true;
        public string? GetText() => "synthetic";
        public bool TryGetText(out string text) { text = "synthetic"; return true; }
        public bool SetText(string text) => true;
    }

    private readonly ClipboardServiceScope _scope = new();

    public void Dispose() => _scope.Dispose();

    [Fact]
    public void A_driver_installs_over_the_default_and_takes_only_its_own_back()
    {
        IClipboardService initial = ClipboardService.Current;
        var driver = new FakeService();
        ClipboardService.InstallForDriver(driver);
        Assert.Same(driver, ClipboardService.Current);
        ClipboardService.RemoveForDriver(driver);
        Assert.Same(initial, ClipboardService.Current);
        Assert.IsType<NullClipboardService>(initial);
        ClipboardService.RemoveForDriver(driver); // twice
        ClipboardService.RemoveForDriver(null);
        Assert.Same(initial, ClipboardService.Current);
    }

    [Fact]
    public void An_application_service_outlives_any_number_of_drivers()
    {
        var chosen = new FakeService();
        ClipboardService.Current = chosen;
        for (int run = 0; run < 3; run++)
        {
            var driver = new FakeService();
            ClipboardService.InstallForDriver(driver);
            Assert.Same(chosen, ClipboardService.Current);
            ClipboardService.RemoveForDriver(driver);
            Assert.Same(chosen, ClipboardService.Current);
        }
        ClipboardService.Reset();
        var last = new FakeService();
        ClipboardService.InstallForDriver(last);
        Assert.Same(last, ClipboardService.Current);
        ClipboardService.RemoveForDriver(last);
    }

    [Fact]
    public void A_service_chosen_while_a_driver_runs_stays_when_it_ends()
    {
        var driver = new FakeService();
        ClipboardService.InstallForDriver(driver);
        var chosen = new FakeService();
        ClipboardService.Current = chosen;
        ClipboardService.RemoveForDriver(driver);
        Assert.Same(chosen, ClipboardService.Current);
    }

    [Fact]
    public void No_clipboard_at_all_can_be_chosen_and_null_means_the_default()
    {
        var none = new NullClipboardService();
        ClipboardService.Current = none;
        ClipboardService.InstallForDriver(new FakeService());
        Assert.Same(none, ClipboardService.Current);

        ClipboardService.Current = null!;
        var driver = new FakeService();
        ClipboardService.InstallForDriver(driver);
        Assert.Same(driver, ClipboardService.Current);
        ClipboardService.RemoveForDriver(driver);
    }

    [Fact]
    public void One_driver_after_another_replaces_the_service_of_the_first()
    {
        FakeService first = new(), second = new();
        ClipboardService.InstallForDriver(first);
        ClipboardService.InstallForDriver(second); // the first was never shut down
        Assert.Same(second, ClipboardService.Current);
        ClipboardService.RemoveForDriver(first); // late
        Assert.Same(second, ClipboardService.Current);
        ClipboardService.RemoveForDriver(second);
        Assert.IsType<NullClipboardService>(ClipboardService.Current);
    }

    [Fact]
    public void Saving_and_restoring_the_current_service_chooses_nothing()
    {
        IClipboardService saved = ClipboardService.Current;
        ClipboardService.Current = saved;
        var driver = new FakeService();
        ClipboardService.InstallForDriver(driver);
        saved = ClipboardService.Current;
        ClipboardService.Reset();
        ClipboardService.Current = saved;
        ClipboardService.InstallForDriver(new FakeService());
        Assert.NotSame(driver, ClipboardService.Current);
        ClipboardService.Reset();
    }
}
