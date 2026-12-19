using TSharpVision.Drivers.Terminal;
using Xunit;

namespace TSharpVision.Tests.Drivers;

public sealed class TerminalClipboardServiceTests
{
    private sealed class FakeRunner : ITerminalClipboardCommandRunner
    {
        public readonly HashSet<string> Commands = new();
        public string? ClipboardText;
        public string? LastReadFileName;
        public string[]? LastReadArgs;
        public string? LastWriteFileName;
        public string[]? LastWriteArgs;
        public string? LastWrittenText;
        public bool WriteResult = true;

        public bool CommandExists(string fileName) => Commands.Contains(fileName);

        public string? ReadText(string fileName, string[] args)
        {
            LastReadFileName = fileName;
            LastReadArgs = args;
            return ClipboardText;
        }

        public bool WriteText(string fileName, string[] args, string text)
        {
            LastWriteFileName = fileName;
            LastWriteArgs = args;
            LastWrittenText = text;
            ClipboardText = text;
            return WriteResult;
        }
    }

    [Fact]
    public void IsAvailable_LinuxWithWlClipboard_ReturnsTrue()
    {
        var fake = new FakeRunner();
        fake.Commands.Add("wl-paste");
        fake.Commands.Add("wl-copy");
        var svc = new TerminalClipboardService(fake, TerminalClipboardPlatform.Linux);
        Assert.True(svc.IsAvailable);
    }

    [Fact]
    public void IsAvailable_UnsupportedPlatform_ReturnsFalse()
    {
        var fake = new FakeRunner();
        fake.Commands.Add("wl-paste");
        fake.Commands.Add("wl-copy");
        var svc = new TerminalClipboardService(fake, TerminalClipboardPlatform.Unsupported);
        Assert.False(svc.IsAvailable);
    }

    [Fact]
    public void GetText_LinuxPrefersWlClipboard()
    {
        var fake = new FakeRunner { ClipboardText = "hello" };
        fake.Commands.Add("wl-paste");
        fake.Commands.Add("wl-copy");
        fake.Commands.Add("xclip");
        var svc = new TerminalClipboardService(fake, TerminalClipboardPlatform.Linux);
        Assert.Equal("hello", svc.GetText());
        Assert.Equal("wl-paste", fake.LastReadFileName);
        Assert.Empty(Assert.IsType<string[]>(fake.LastReadArgs));
    }

    [Fact]
    public void GetText_LinuxFallsBackToXclip()
    {
        var fake = new FakeRunner { ClipboardText = "xclip text" };
        fake.Commands.Add("xclip");
        var svc = new TerminalClipboardService(fake, TerminalClipboardPlatform.Linux);
        Assert.Equal("xclip text", svc.GetText());
        Assert.Equal("xclip", fake.LastReadFileName);
        Assert.Equal(new[] { "-selection", "clipboard", "-out" }, fake.LastReadArgs);
    }

    [Fact]
    public void GetText_NormalisesCarriageReturns()
    {
        var fake = new FakeRunner { ClipboardText = "a\r\nb\rc" };
        fake.Commands.Add("pbpaste");
        fake.Commands.Add("pbcopy");
        var svc = new TerminalClipboardService(fake, TerminalClipboardPlatform.MacOS);
        Assert.Equal("a\nb\nc", svc.GetText());
    }

    [Fact]
    public void TryGetText_EmptyClipboard_ReturnsFalse()
    {
        var fake = new FakeRunner { ClipboardText = string.Empty };
        fake.Commands.Add("wl-paste");
        fake.Commands.Add("wl-copy");
        var svc = new TerminalClipboardService(fake, TerminalClipboardPlatform.Linux);
        bool ok = svc.TryGetText(out string text);
        Assert.False(ok);
        Assert.Equal(string.Empty, text);
    }

    [Fact]
    public void SetText_LinuxUsesWlCopy()
    {
        var fake = new FakeRunner();
        fake.Commands.Add("wl-paste");
        fake.Commands.Add("wl-copy");
        var svc = new TerminalClipboardService(fake, TerminalClipboardPlatform.Linux);
        Assert.True(svc.SetText("copy me"));
        Assert.Equal("wl-copy", fake.LastWriteFileName);
        Assert.Empty(Assert.IsType<string[]>(fake.LastWriteArgs));
        Assert.Equal("copy me", fake.LastWrittenText);
    }

    [Fact]
    public void SetText_Null_TreatedAsEmpty()
    {
        var fake = new FakeRunner();
        fake.Commands.Add("pbpaste");
        fake.Commands.Add("pbcopy");
        var svc = new TerminalClipboardService(fake, TerminalClipboardPlatform.MacOS);
        Assert.True(svc.SetText(null!));
        Assert.Equal(string.Empty, fake.LastWrittenText);
    }

    // xclip and wl-copy leave a process that serves the clipboard and may keep the pipes of the program that started it.
    [Fact]
    public void WriteText_DoesNotWaitForAProcessThatIsLeftBehind()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        bool written = OperatingSystem.IsWindows()
            ? TerminalClipboardCommandRunner.Instance.WriteText("cmd.exe", ["/d", "/c", "start", "/b", "ping", "-n", "15", "127.0.0.1"], "x")
            : TerminalClipboardCommandRunner.Instance.WriteText("/bin/sh", ["-c", "cat > /dev/null; sleep 14 &"], "x");
        clock.Stop();
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(9), $"waited {clock.Elapsed}");   // the process lives for 14 s
        Assert.True(written);
    }

    [Fact]
    public void WriteText_GivesTheProgramTheTextWithoutAByteOrderMark()
    {
        string name = Path.Combine(Path.GetTempPath(), $"tsv-clip-{Guid.NewGuid():N}"), file = "";
        int tries = 0;
        try
        {
            const string text = "abc \u017Elu\u0165";
            // The runner gives a program 1.5 seconds, which a busy machine can use up only to start it. That one outcome says nothing
            // about the text, so it is tried again until the deadline; a refusal before the limit is a failure at once.
            long begin = System.Diagnostics.Stopwatch.GetTimestamp();
            while (true)
            {
                file = $"{name}-{++tries}.txt";   // a program that was ended may still hold the one before
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                bool written = OperatingSystem.IsWindows()
                    ? TerminalClipboardCommandRunner.Instance.WriteText("cmd.exe", ["/d", "/c", "findstr x* > " + file.Replace(" ", "^ ")], text)
                    : TerminalClipboardCommandRunner.Instance.WriteText("/bin/sh", ["-c", "cat > \"$0\"", file], text);
                if (written) break;
                TimeSpan took = System.Diagnostics.Stopwatch.GetElapsedTime(start);
                Assert.True(took >= TimeSpan.FromSeconds(1.4), $"The program refused the text after {took}.");
                Assert.True(System.Diagnostics.Stopwatch.GetElapsedTime(begin) < TimeSpan.FromSeconds(30), "The program never ended within its limit.");
            }
            byte[] expected = System.Text.Encoding.UTF8.GetBytes(text);
            Assert.Equal(expected, File.ReadAllBytes(file).Take(expected.Length));   // findstr ends the line
        }
        finally
        {
            for (; tries > 0; tries--)
                try { File.Delete($"{name}-{tries}.txt"); }
                catch (IOException) { }
        }
    }

    [Fact]
    public void SetText_NoBackend_ReturnsFalse()
    {
        var fake = new FakeRunner();
        var svc = new TerminalClipboardService(fake, TerminalClipboardPlatform.Linux);
        Assert.False(svc.SetText("x"));
    }
}
