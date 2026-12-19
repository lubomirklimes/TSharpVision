using System.Runtime.InteropServices;
using TSharpVision.Drivers.SDL;
using Xunit;

namespace TSharpVision.Drivers.SDL.Tests;

/// <summary>TV20-R7a: what the user reads when a native library of the SDL drivers does not load.</summary>
public sealed class SdlNativeLibraryFailureTests
{
    // The text of .NET on Ubuntu 22.04, shortened.
    private const string Glibc = "Unable to load shared library 'SDL3' or one of its dependencies. In order to help diagnose loading problems, consider using a tool like strace.\n"
        + "/app/SDL3.so: cannot open shared object file: No such file or directory\n"
        + "/lib/x86_64-linux-gnu/libc.so.6: version `GLIBC_2.38' not found (required by /app/libSDL3.so)\n"
        + "/app/libSDL3: cannot open shared object file: No such file or directory\n";

    [Fact]
    public void On_Linux_the_reason_is_the_one_line_that_matters()
    {
        string text = SdlNativeLibraryFailure.Describe(new DllNotFoundException(Glibc), OSPlatform.Linux, "linux-x64");
        Assert.Contains("glibc 2.38 or newer", text);
        Assert.Contains("TSHARPVISION_DRIVER", text);
        Assert.EndsWith("Loader: /lib/x86_64-linux-gnu/libc.so.6: version `GLIBC_2.38' not found (required by /app/libSDL3.so)", text);
        Assert.DoesNotContain("No such file", text);
    }

    [Fact]
    public void On_Linux_a_missing_dependency_is_the_reason()
    {
        string text = SdlNativeLibraryFailure.Describe(new DllNotFoundException(
            "Unable to load shared library 'SDL3_ttf' or one of its dependencies.\n"
            + "/app/SDL3_ttf.so: cannot open shared object file: No such file or directory\n"
            + "libstdc++.so.6: cannot open shared object file: No such file or directory\n"
            + "/app/libSDL3_ttf: cannot open shared object file: No such file or directory\n"), OSPlatform.Linux, "linux-x64");
        Assert.EndsWith("Loader: libstdc++.so.6: cannot open shared object file: No such file or directory", text);
    }

    [Fact]
    public void On_macOS_the_line_with_another_error_is_the_reason()
    {
        const string missing = "dlopen(/app/SDL3.dylib, 0x0001): tried: '/app/SDL3.dylib' (no such file), '/usr/lib/SDL3.dylib' (no such file, not in dyld cache)";
        const string wrong = "dlopen(/app/libSDL3.dylib, 0x0001): tried: '/app/libSDL3.dylib' (mach-o file, but is an incompatible architecture (have 'x86_64', need 'arm64')), '/usr/lib/libSDL3.dylib' (no such file)";
        string text = SdlNativeLibraryFailure.Describe(new DllNotFoundException(
            $"Unable to load shared library 'SDL3' or one of its dependencies.\n{missing}\n{wrong}\n"), OSPlatform.OSX, "osx-arm64");
        Assert.EndsWith("Loader: " + wrong, text);
        Assert.Contains("terminal on Linux and macOS", text);
        text = SdlNativeLibraryFailure.Describe(new DllNotFoundException(
            $"Unable to load shared library 'SDL3' or one of its dependencies.\n{missing}\n"), OSPlatform.OSX, "osx-arm64");
        Assert.EndsWith("Loader: Unable to load shared library 'SDL3' or one of its dependencies.", text);
    }

    [Fact]
    public void On_Windows_it_names_the_Visual_C_runtime()
    {
        string text = SdlNativeLibraryFailure.Describe(
            new DllNotFoundException("Unable to load DLL 'SDL3' or one of its dependencies: The specified module could not be found. (0x8007007E)"),
            OSPlatform.Windows, "win-x64");
        Assert.Contains("Visual C++ Redistributable", text);
        Assert.Contains("win-x64", text);
        Assert.EndsWith("(0x8007007E)", text);
    }

    [Fact]
    public void Other_errors_keep_their_message()
        => Assert.Equal("no window", SdlNativeLibraryFailure.Describe(new InvalidOperationException("no window")));
}
