using TSharpVision.Config;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Config;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using Xunit;

namespace TSharpVision.Drivers.SDL.Tests;

/// <summary>
/// The [sdl] options as the drivers obtain them (<see cref="ScreenDriverFactory.RegisterConfigSection{T}"/>), given as an
/// object, as raw text or in a file, and their environment variables. No SDL call.
/// </summary>
[Collection("SDL initialization")]
public sealed class SdlDriverConfigurationTests : IDisposable
{
    private static readonly string[] s_variables =
    [
        SDLGpuOptions.StyleVariable, SDLGpuOptions.ThemesDirectoryVariable, "TSHARPVISION_SDLGPU_BACKEND",
        "TSHARPVISION_SDLGPU_PRESENT_MODE", "TSHARPVISION_SDLGPU_ALLOWED_FRAMES", "TSHARPVISION_SDLGPU_DIAGNOSTICS",
        SdlBaseFontOptions.FontVariable, SdlBaseFontOptions.ScaleVariable, SdlBaseFontOptions.GraphicsVariable,
    ];

    private readonly TSharpVisionConfiguration? _previous = ScreenDriverFactory.Configuration;
    private readonly Dictionary<string, string?> _environment = s_variables.ToDictionary(v => v, Environment.GetEnvironmentVariable);

    public SdlDriverConfigurationTests()
    {
        foreach (string variable in s_variables) Environment.SetEnvironmentVariable(variable, null);
    }

    public void Dispose()
    {
        foreach ((string variable, string? value) in _environment) Environment.SetEnvironmentVariable(variable, value);
        ScreenDriverFactory.Configuration = _previous;
    }

    private static (SDLGpuOptions Gpu, SdlBaseFontOptions Font) Read(TSharpVisionConfiguration? configuration)
    {
        ScreenDriverFactory.Configuration = configuration;
        var sdl = ScreenDriverFactory.RegisterConfigSection<SdlDriverConfiguration>();
        return (SDLGpuOptions.FromEnvironment(sdl), SdlBaseFontOptions.From(configuration?.Graphics, sdl, TextWriter.Null));
    }

    private static void AssertAll((SDLGpuOptions Gpu, SdlBaseFontOptions Font) read)
    {
        Assert.Same(StyledTheme.Dark, read.Gpu.Style);
        Assert.Equal("Brand", read.Gpu.ThemesDirectory);
        Assert.Equal("vulkan", read.Gpu.Backend);
        Assert.Equal(SDL3.SDL.GPUPresentMode.VSync, read.Gpu.PresentMode);
        Assert.Equal(2u, read.Gpu.AllowedFramesInFlight);
        Assert.True(read.Gpu.DiagnosticsVerbose);
        Assert.Equal("Fonts/vga.tvf", read.Font.FontName);
        Assert.Equal((2, 3), read.Font.Scale);
        Assert.Equal(StyledGraphicGlyphs.FontPreferred, read.Font.Graphics);
    }

    private static SdlDriverConfiguration Typed() => new()
    {
        Style = "modern-dark", ThemesDirectory = "Brand", Backend = "vulkan", PresentMode = "vsync", AllowedFrames = "2",
        Diagnostics = "verbose", FontScale = "2x3", GraphicGlyphs = "fontPreferred",
    };

    private const string File = """
        [graphics]
        fontName=Fonts/vga.tvf
        [SDL]
        STYLE=Modern-Dark
        themesdirectory=Brand
        Backend=Vulkan
        presentMode=VSync
        allowedFrames=2
        diagnostics=Verbose
        fontScale=2X3
        graphicglyphs=FONTPREFERRED
        """;

    [Fact]
    public void A_typed_object_given_in_code_reaches_the_drivers()
    {
        var sdl = Typed();
        var configuration = new TSharpVisionConfiguration
        {
            Graphics = new GraphicsDriverConfiguration { FontName = "Fonts/vga.tvf" },
            DriverSections = [sdl],
        };
        AssertAll(Read(configuration));
        Assert.Same(sdl, ScreenDriverFactory.GetConfigSection<SdlDriverConfiguration>());
    }

    [Fact]
    public void A_file_gives_the_same_options_in_any_case()
    {
        string path = Path.GetTempFileName();
        try
        {
            System.IO.File.WriteAllText(path, File);
            AssertAll(Read(TSharpVisionConfigurationLoader.LoadFromPath(path)));
        }
        finally { System.IO.File.Delete(path); }
    }

    [Fact]
    public void Raw_sections_given_in_code_ignore_the_case_whatever_their_dictionaries_do()
    {
        AssertAll(Read(new TSharpVisionConfiguration
        {
            Graphics = new GraphicsDriverConfiguration { FontName = "Fonts/vga.tvf" },
            RawSections = new Dictionary<string, IReadOnlyDictionary<string, string>>
            {
                ["Sdl"] = new Dictionary<string, string>
                {
                    ["Style"] = "modern-dark", ["THEMESDIRECTORY"] = "Brand", ["BackEnd"] = "vulkan", ["presentmode"] = "vsync",
                    ["allowedframes"] = "2", ["Diagnostics"] = "verbose", ["FontScale"] = "2x3", ["GraphicGlyphs"] = "fontPreferred",
                },
            },
        }));
    }

    [Fact]
    public void An_environment_variable_comes_before_the_typed_value()
    {
        Environment.SetEnvironmentVariable(SDLGpuOptions.StyleVariable, "modern-light");
        Environment.SetEnvironmentVariable(SDLGpuOptions.ThemesDirectoryVariable, "Other");
        Environment.SetEnvironmentVariable("TSHARPVISION_SDLGPU_BACKEND", "direct3d12");
        Environment.SetEnvironmentVariable(SdlBaseFontOptions.FontVariable, "other.ttf");
        Environment.SetEnvironmentVariable(SdlBaseFontOptions.ScaleVariable, "4");
        Environment.SetEnvironmentVariable(SdlBaseFontOptions.GraphicsVariable, "fontOnly");

        var (gpu, font) = Read(new TSharpVisionConfiguration { DriverSections = [Typed()] });

        Assert.Same(StyledTheme.Light, gpu.Style);
        Assert.Equal("Other", gpu.ThemesDirectory);
        Assert.Equal("direct3d12", gpu.Backend);
        Assert.Equal(2u, gpu.AllowedFramesInFlight);   // no variable: the typed value
        Assert.Equal(("other.ttf", (4, 4), StyledGraphicGlyphs.FontOnly), (font.FontName, font.Scale!.Value, font.Graphics));
    }

    [Fact]
    public void Nothing_set_gives_the_defaults()
    {
        foreach (TSharpVisionConfiguration? configuration in new[]
        {
            null, new TSharpVisionConfiguration(), new TSharpVisionConfiguration { DriverSections = [new SdlDriverConfiguration()] },
        })
        {
            var (gpu, font) = Read(configuration);
            Assert.Null(gpu.Style);
            Assert.False(gpu.StyleNamesExternalTheme);
            Assert.Null(gpu.ThemesDirectory);
            Assert.Null(gpu.Backend);
            Assert.Null(gpu.AllowedFramesInFlight);
            Assert.False(gpu.DiagnosticsEnabled);
            Assert.Equal(SDL3.SDL.GPUPresentMode.Immediate, gpu.PresentMode);
            Assert.Equal(new SdlBaseFontOptions(null), font);
        }
    }

    [Fact]
    public void A_typed_object_replaces_the_raw_section_as_a_whole()
    {
        var (gpu, font) = Read(new TSharpVisionConfiguration
        {
            DriverSections = [new SdlDriverConfiguration { Style = "modern-dark" }],
            RawSections = new Dictionary<string, IReadOnlyDictionary<string, string>>
            {
                ["sdl"] = new Dictionary<string, string> { ["style"] = "modern-light", ["fontScale"] = "3" },
            },
        });
        Assert.Same(StyledTheme.Dark, gpu.Style);
        Assert.Null(font.Scale);
    }

    [Fact]
    public void One_option_of_a_loaded_file_can_be_changed_in_code()
    {
        string path = Path.GetTempFileName();
        try
        {
            System.IO.File.WriteAllText(path, File);
            TSharpVisionConfiguration loaded = TSharpVisionConfigurationLoader.LoadFromPath(path);
            var sdl = new SdlDriverConfiguration();
            if (loaded.GetRawSection(sdl.SectionName) is { } values) sdl.Bind(values);
            sdl.Style = "acme";

            var (gpu, font) = Read(new TSharpVisionConfiguration { Graphics = loaded.Graphics, DriverSections = [sdl] });

            Assert.True(gpu.StyleNamesExternalTheme);
            Assert.Equal("Brand", gpu.ThemesDirectory);
            Assert.Equal((2, 3), font.Scale);
        }
        finally { System.IO.File.Delete(path); }
    }
}
