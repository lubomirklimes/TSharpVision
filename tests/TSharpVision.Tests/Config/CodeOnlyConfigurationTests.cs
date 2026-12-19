using TSharpVision.Config;
using TSharpVision.Drivers;
using TSharpVision.Tests.Infrastructure;
using TSharpVision.Tests.Localization;
using Xunit;

namespace TSharpVision.Tests.Config;

/// <summary>
/// TSharpVisionRuntime.UseConfiguration: no TSharpVision .cfg file is read, through Configure or Run, and a named
/// driver wins over every configuration input. The app-directory file is written under the test output folder (the
/// path the loader really uses) and removed afterwards; the working-directory files go to a temporary folder.
/// </summary>
[Collection("NonParallel")]
public sealed class CodeOnlyConfigurationTests : IDisposable
{
    // If the loader parsed this, the invalid fontFit would throw, and the other values would change the result.
    private const string HostileConfig =
        "[driver]\nname=NoSuchDriver\n[graphics]\nfontFit=Bogus\nfontSize=-3\n[localization]\nlanguage=cs\n[sdl]\nbackend=nosuch\n";

    private readonly ConfiguredLanguageScope _language = new();
    private readonly TempDirectory _tmp = new();
    private readonly string _appConfigPath = TSharpVisionConfigurationLoader.ResolveConfigPath()
        ?? throw new InvalidOperationException("The test host has no entry assembly.");
    private readonly string _savedDirectory = Environment.CurrentDirectory;
    private readonly IDriver? _savedDriver = TDisplay.driver;
    private readonly ScreenBuffer? _savedBuffer = TScreen.ScreenBuffer;
    private readonly string? _savedDriverVariable = Environment.GetEnvironmentVariable("TSHARPVISION_DRIVER");
    private readonly string? _savedDecoratorVariable = Environment.GetEnvironmentVariable("TSHARPVISION_DRIVER_DECORATOR");

    public CodeOnlyConfigurationTests()
    {
        Assert.False(File.Exists(_appConfigPath), $"{_appConfigPath} exists before the test; remove it.");
        TSharpVisionRuntime.ClearCodeConfiguration();
        ScreenDriverFactory.ClearDriverRegistration();
    }

    public void Dispose()
    {
        TSharpVisionRuntime.ClearCodeConfiguration();
        ScreenDriverFactory.ClearDriverRegistration();
        File.Delete(_appConfigPath);
        Environment.CurrentDirectory = _savedDirectory;
        Environment.SetEnvironmentVariable("TSHARPVISION_DRIVER", _savedDriverVariable);
        Environment.SetEnvironmentVariable("TSHARPVISION_DRIVER_DECORATOR", _savedDecoratorVariable);
        TDisplay.driver = _savedDriver;
        TScreen.ScreenBuffer = _savedBuffer!;
        _language.Dispose();
        _tmp.Dispose();
    }

    private void WriteAppConfig(string text) => File.WriteAllText(_appConfigPath, text);

    private void EnterHostileWorkingDirectory()
    {
        File.WriteAllText(Path.Combine(_tmp.Path, Path.GetFileName(_appConfigPath)), HostileConfig);
        File.WriteAllText(Path.Combine(_tmp.Path, ".tsvision.cfg"), HostileConfig);
        Environment.CurrentDirectory = _tmp.Path;
    }

    private static string CancelLabel => TSharpVisionIntl.Get("Btn_Cancel", "fallback");

    private sealed class QuitApp : TApplication
    {
        public override void Idle()
        {
            base.Idle();
            EndModal(Constants.Views.cmQuit);
        }
    }

    [Fact]
    public void UseConfigurationRejectsNull()
        => Assert.Throws<ArgumentNullException>(() => TSharpVisionRuntime.UseConfiguration(null!));

    [Fact]
    public void WithNoFilesTheCodeConfigurationIsAppliedAsGiven()
    {
        var code = new TSharpVisionConfiguration();
        TSharpVisionRuntime.UseConfiguration(code);

        TSharpVisionConfiguration applied = TSharpVisionRuntime.Configure("Code only");

        Assert.Same(code, applied);
        Assert.Same(code, ScreenDriverFactory.Configuration);
        Assert.Equal("Code only", ScreenDriverFactory.WindowTitle);
        Assert.Equal("~C~ancel", CancelLabel);
    }

    [Fact]
    public void TheDefaultTitleIsTheEntryAssemblyName()
    {
        TSharpVisionRuntime.UseConfiguration(new TSharpVisionConfiguration());
        TSharpVisionRuntime.Configure();
        Assert.Equal(System.Reflection.Assembly.GetEntryAssembly()!.GetName().Name, ScreenDriverFactory.WindowTitle);
    }

    [Fact]
    public void AMalformedAppConfigIsReadByDefaultAndNeverInCodeOnlyMode()
    {
        WriteAppConfig(HostileConfig);

        // Legacy behavior unchanged: the file beside the executable is read, and its invalid fontFit is an error.
        var error = Assert.Throws<InvalidOperationException>(() => TSharpVisionRuntime.Configure("legacy"));
        Assert.Contains("fontFit", error.Message);

        var code = new TSharpVisionConfiguration();
        TSharpVisionRuntime.UseConfiguration(code);
        Assert.Same(code, TSharpVisionRuntime.Configure("code"));
        Assert.Null(ScreenDriverFactory.Configuration!.Driver.Name);
        Assert.Equal("~C~ancel", CancelLabel);
    }

    [Fact]
    public void AValidConflictingAppConfigDoesNotOverrideTheCodeConfiguration()
    {
        WriteAppConfig("[localization]\nlanguage=de\n[driver]\nname=console\n[graphics]\nfontSize=30\n");

        TSharpVisionRuntime.Configure("legacy");
        Assert.Equal("~A~bbrechen", CancelLabel);                  // legacy: the file wins
        TSharpVisionLocalization.ResetToBuiltInDefault();

        TSharpVisionRuntime.UseConfiguration(new TSharpVisionConfiguration
        {
            Localization = new LocalizationConfiguration { Language = "cs" },
        });
        TSharpVisionConfiguration applied = TSharpVisionRuntime.Configure("code");

        Assert.Equal("~Z~rušit", CancelLabel);                      // code: only the code value counts
        Assert.Null(applied.Driver.Name);
        Assert.Null(applied.Graphics.FontSize);
    }

    [Fact]
    public void ConfigFilesInTheWorkingDirectoryAreNeverRead()
    {
        EnterHostileWorkingDirectory();

        // Legacy mode does not search the working directory either (only ~/.tsvision.cfg and the executable's folder).
        TSharpVisionConfiguration legacy = TSharpVisionRuntime.Configure("legacy");
        Assert.NotEqual("NoSuchDriver", legacy.Driver.Name);

        TSharpVisionRuntime.UseConfiguration(new TSharpVisionConfiguration());
        TSharpVisionConfiguration code = TSharpVisionRuntime.Configure("code");
        Assert.Null(code.Driver.Name);
        Assert.Null(code.GetRawSection("sdl"));
    }

    [Fact]
    public void RunUsesTheCodeConfigurationAndTheNamedDriverDespiteHostileFilesAndVariables()
    {
        WriteAppConfig(HostileConfig);
        EnterHostileWorkingDirectory();
        Environment.SetEnvironmentVariable("TSHARPVISION_DRIVER", "NoSuchDriver");
        Environment.SetEnvironmentVariable("TSHARPVISION_DRIVER_DECORATOR", "No.Such.Decorator, NoSuchAssembly");
        TDisplay.driver = null;

        var code = new TSharpVisionConfiguration
        {
            Driver = new DriverConfiguration { Name = "AlsoNotADriver" },   // only used by discovery
        };
        TSharpVisionRuntime.UseConfiguration(code);
        int calls = 0;
        NullDriver? started = null;
        TSharpVisionRuntime.UseDriver(() => { calls++; return started = new NullDriver(80, 25); });
        int discoveries = ScreenDriverFactory.DiscoveryRuns;

        Assert.Equal(0, TSharpVisionRuntime.Run(() => new QuitApp(), "Run"));

        Assert.Same(code, ScreenDriverFactory.Configuration);
        Assert.Equal("Run", ScreenDriverFactory.WindowTitle);
        Assert.Equal(1, calls);
        Assert.NotNull(started);
        Assert.Null(TDisplay.driver); // released with the application that it was started for
        Assert.Equal(discoveries, ScreenDriverFactory.DiscoveryRuns);
        Assert.Equal("~C~ancel", CancelLabel);
    }

    [Fact]
    public void RepeatedCallsApplyTheLatestConfigurationEachTime()
    {
        var first = new TSharpVisionConfiguration { Localization = new LocalizationConfiguration { Language = "de" } };
        var second = new TSharpVisionConfiguration { Localization = new LocalizationConfiguration { Language = "cs" } };

        TSharpVisionRuntime.UseConfiguration(first);
        Assert.Same(first, TSharpVisionRuntime.Configure());
        Assert.Same(first, TSharpVisionRuntime.Configure());
        TSharpVisionLocalization.ResetToBuiltInDefault();

        TSharpVisionRuntime.UseConfiguration(second);
        Assert.Same(second, TSharpVisionRuntime.Configure());
        Assert.Equal("~Z~rušit", CancelLabel);
    }

    [Fact]
    public void DriverSectionsComeFromTheCodeConfiguration()
    {
        var sdl = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["backend"] = "vulkan" };
        TSharpVisionRuntime.UseConfiguration(new TSharpVisionConfiguration
        {
            RawSections = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["sdl"] = sdl,
            },
        });
        TSharpVisionRuntime.Configure();
        Assert.Equal("vulkan", ScreenDriverFactory.Configuration!.GetRawSection("SDL")!["BACKEND"]);
    }

    private sealed class Section : IConfigurationSection
    {
        public string SectionName => "mine";
        public string? Value { get; set; }
        public void Bind(IReadOnlyDictionary<string, string> rawValues) => Value = rawValues.GetValueOrDefault("value");
    }

    [Fact]
    public void ADriverObtainsItsOwnSectionTypedOrBoundFromTheRawOne()
    {
        var raw = new Dictionary<string, IReadOnlyDictionary<string, string>>
        {
            ["Mine"] = new Dictionary<string, string> { ["VALUE"] = "raw" },
        };
        ScreenDriverFactory.Configuration = new TSharpVisionConfiguration { RawSections = raw };
        Section bound = ScreenDriverFactory.RegisterConfigSection<Section>();
        Assert.Equal("raw", bound.Value);
        Assert.Same(bound, ScreenDriverFactory.RegisterConfigSection<Section>());

        Section first = new() { Value = "first" }, last = new() { Value = "last" };
        ScreenDriverFactory.Configuration = new TSharpVisionConfiguration { RawSections = raw, DriverSections = [first, last] };
        Assert.Same(last, ScreenDriverFactory.RegisterConfigSection<Section>());
        Assert.Same(last, ScreenDriverFactory.GetConfigSection<Section>());
    }

    [Fact]
    public void RawSectionNamesThatDifferOnlyInCaseAreOneSection()
    {
        var configuration = new TSharpVisionConfiguration
        {
            RawSections = new Dictionary<string, IReadOnlyDictionary<string, string>>
            {
                ["sdl"] = new Dictionary<string, string> { ["style"] = "a", ["backend"] = "b" },
                ["SDL"] = new Dictionary<string, string> { ["Style"] = "c" },
            },
        };
        Assert.Single(configuration.RawSections);
        Assert.Equal(("c", "b"), (configuration.GetRawSection("Sdl")!["STYLE"], configuration.GetRawSection("Sdl")!["Backend"]));
    }

    [Fact]
    public void NullSectionsAreRejected()
    {
        Assert.Throws<ArgumentNullException>(() => new TSharpVisionConfiguration { RawSections = null! });
        Assert.Throws<ArgumentNullException>(() => new TSharpVisionConfiguration { DriverSections = null! });
        Assert.Throws<ArgumentNullException>(() => new TSharpVisionConfiguration { DriverSections = [null!] });
    }
}
