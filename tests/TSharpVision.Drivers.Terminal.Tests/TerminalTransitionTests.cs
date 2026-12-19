using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Xunit;

namespace TSharpVision.Drivers.Terminal.Tests;

/// <summary>Tests that send signals to the test process or replace its console output: one after another, and with no other test.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessWideTests { public const string Name = "Process wide"; }

/// <summary>
/// Lets the thread pool start a thread at once for each item that is queued during the test, such as the handlers of
/// SIGHUP and SIGCONT. The test host, the running test and, on Windows, each pipe of a process that an earlier test left
/// behind block one pool thread. The pool starts one thread per processor without delay, so on a small computer all of
/// them can be blocked. It then adds a thread only after a wait, which takes many seconds on a busy computer.
/// </summary>
public abstract class ProcessWideTest : IDisposable
{
    private readonly int _workers, _ports;

    protected ProcessWideTest()
    {
        ThreadPool.GetMinThreads(out _workers, out _ports);
        int blockedAtMost = ThreadPool.ThreadCount + (int)ThreadPool.PendingWorkItemCount;
        Assert.True(ThreadPool.SetMinThreads(Math.Max(_workers, blockedAtMost + 4), _ports)); // 4: handlers and their tasks
    }

    public void Dispose() => ThreadPool.SetMinThreads(_workers, _ports);
}

/// <summary>
/// A real SIGTERM while the driver takes or gives back a real pseudo-terminal. A registration made first is asked last and
/// cancels the signal, so the test process goes on and can look at the terminal.
/// </summary>
[Collection(ProcessWideTests.Name)]
public sealed class TerminalTransitionTests : ProcessWideTest
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    [PosixFact]
    public void A_signal_right_after_raw_mode_begins_still_gives_the_terminal_back()
    {
        using var terminal = new PseudoTerminal();
        byte[] before = terminal.Settings();
        byte[]? during = null;
        // The first output follows raw mode at once. The pause lets the signal be handled there if nothing holds it back.
        string output = Run(terminal, (text, signal) =>
        {
            if (during != null || !text.Contains("\x1b[?1049h")) return;
            during = terminal.Settings();
            signal();
            Thread.Sleep(200);
        }, (driver, handled) =>
        {
            driver.Initialize();
            Assert.True(handled.Wait(Limit), "the signal did not arrive");
            Assert.Equal(before, terminal.Settings());
            driver.Shutdown();
        });
        Assert.NotEqual(before, during);
        Assert.EndsWith(AnsiTerminalDriver.RestoreSequence, output);
    }

    [PosixFact]
    public void Shutdown_during_the_release_for_a_signal_still_gives_the_terminal_back()
    {
        using var terminal = new PseudoTerminal();
        byte[] before = terminal.Settings();
        using var releasing = new ManualResetEventSlim();
        string output = Run(terminal, (text, _) =>
        {
            if (Thread.CurrentThread.Name != "Terminal release" || !text.Contains("\x1b[?1049l")) return;
            releasing.Set();
            Thread.Sleep(200); // a terminal that reads slowly
        }, (driver, handled) =>
        {
            driver.Initialize();
            Assert.NotEqual(before, terminal.Settings());
            Send();
            Assert.True(releasing.Wait(Limit), "the release did not begin");
            driver.Shutdown();
            Assert.True(handled.Wait(Limit), "the signal did not arrive");
        });
        Assert.Equal(before, terminal.Settings());
        Assert.EndsWith(AnsiTerminalDriver.RestoreSequence, output);
    }

    [PosixFact]
    public void Shutdown_gives_the_settings_back_while_a_release_is_stuck()
    {
        using var terminal = new PseudoTerminal();
        byte[] before = terminal.Settings();
        using var releasing = new ManualResetEventSlim();
        using var read = new ManualResetEventSlim();
        Run(terminal, (text, _) =>
        {
            if (Thread.CurrentThread.Name != "Terminal release" || !text.Contains("\x1b[?1049l")) return;
            releasing.Set();
            read.Wait(Limit); // a terminal that nobody reads
        }, (driver, handled) =>
        {
            driver.Initialize();
            Send();
            Assert.True(releasing.Wait(Limit), "the release did not begin");
            driver.Shutdown();
            byte[] after = terminal.Settings();
            read.Set();
            Assert.Equal(before, after);
            Assert.True(handled.Wait(Limit), "the signal did not arrive");
        });
    }

    [PosixFact]
    public void A_signal_gives_the_settings_back_even_if_nobody_reads_the_terminal()
    {
        using var terminal = new PseudoTerminal();
        byte[] before = terminal.Settings();
        using var read = new ManualResetEventSlim();
        Run(terminal, (text, _) =>
        {
            if (Thread.CurrentThread.Name == "Terminal release" && text.Contains("\x1b[?1049l")) read.Wait(Limit);
        }, (driver, handled) =>
        {
            driver.Initialize();
            Send();
            bool arrived = handled.Wait(Limit);
            byte[] after = terminal.Settings();
            read.Set();
            Assert.True(arrived, "the signal did not arrive");
            Assert.Equal(before, after);
        });
    }

    [PosixFact]
    public void A_signal_gives_the_settings_back_even_if_the_driver_hangs_while_it_takes_the_terminal()
    {
        using var terminal = new PseudoTerminal();
        byte[] before = terminal.Settings();
        byte[]? after = null;
        bool hung = false;
        Run(terminal, (text, signal) =>
        {
            if (hung || !text.Contains("\x1b[?1049h")) return;
            hung = true;
            Assert.NotEqual(before, terminal.Settings());
            signal();
            for (int i = 0; i < 300 && !before.AsSpan().SequenceEqual(after = terminal.Settings()); i++) Thread.Sleep(10); // nobody reads
        }, (driver, handled) =>
        {
            driver.Initialize();
            Assert.True(handled.Wait(Limit), "the signal did not arrive");
            driver.Shutdown();
        });
        Assert.Equal(before, after);
    }

    [PosixFact]
    public void A_signal_waits_until_Resume_has_finished() => A_signal_waits(resume: true);

    [PosixFact]
    public void A_signal_waits_until_Suspend_has_finished() => A_signal_waits(resume: false);

    private static void A_signal_waits(bool resume)
    {
        using var terminal = new PseudoTerminal();
        byte[] before = terminal.Settings();
        bool armed = false, waited = false;
        using var asked = new ManualResetEventSlim(); // the driver asks for the foreground only when it may release
        Run(terminal, (_, signal) =>
        {
            if (!armed) return;
            armed = false;
            signal();
            waited = !asked.Wait(200);
        }, (driver, handled) =>
        {
            driver.Initialize();
            if (resume) driver.Suspend();
            armed = true;
            if (resume) driver.Resume(); else driver.Suspend();
            Assert.True(waited, "the signal was handled in the middle of the change");
            Assert.True(handled.Wait(Limit), "the signal did not arrive");
            Assert.Equal(before, terminal.Settings());
        }, asked.Set);
    }

    [PosixFact]
    public void After_a_stop_the_driver_takes_the_terminal_again_and_asks_for_a_redraw()
    {
        using var terminal = new PseudoTerminal();
        byte[] shell = terminal.SavedSettings();
        ScreenBuffer? screen = TScreen.ScreenBuffer;
        try
        {
            string output = Run(terminal, (_, _) => { }, (driver, _) =>
            {
                driver.Initialize();
                byte[] raw = terminal.Settings();
                terminal.Restore(shell); // what the shell does while the job is stopped
                Assert.NotEqual(raw, terminal.Settings());
                Send("-CONT");
                Assert.True(SpinWait.SpinUntil(() => { driver.PumpMessages(); return terminal.Settings().AsSpan().SequenceEqual(raw); }, Limit), "raw mode did not come back");
            });
            Assert.Equal(2, output.Split("\x1b[?1049h").Length - 1);
            Assert.NotSame(screen, TScreen.ScreenBuffer);
        }
        finally
        {
            TScreen.ScreenBuffer = screen;
            TEvent left;
            do { left = default; TEventQueue.GetNextEvent(ref left); } while (left.What != Constants.Events.evNothing);
        }
    }

    [PosixFact]
    public void A_termination_signal_while_the_driver_takes_the_terminal_after_a_stop_still_gives_it_back()
    {
        using var terminal = new PseudoTerminal();
        byte[] before = terminal.Settings();
        Thread main = Thread.CurrentThread;
        SemaphoreSlim? ended = null;
        bool armed = false;
        KeepingTheScreen(() => Run(terminal, (_, _) => { }, (driver, handled) =>
        {
            driver.Initialize();
            ended = handled;
            armed = true;
            Send("-CONT");
            Assert.True(SpinWait.SpinUntil(() => { if (armed) driver.PumpMessages(); return !armed; }, Limit), "the driver did not go on");
            Assert.True(handled.Wait(Limit), "the signal did not arrive");
            Assert.Equal(before, terminal.Settings());
        }, () =>
        {
            if (!armed || Thread.CurrentThread != main) return;
            armed = false;
            Send();
            if (ended!.Wait(50)) ended.Release(); // handled here only if nothing holds it back
        }));
    }

    /// <summary>
    /// The driver stands still between its decision and raw mode for longer than a signal waits, as on a machine without free
    /// processor time. The driver goes on only when the signal has been handled, so the order does not depend on time.
    /// </summary>
    [PosixFact]
    public void Raw_mode_does_not_follow_a_signal_that_gave_up_waiting()
    {
        using var terminal = new PseudoTerminal();
        byte[] before = terminal.Settings();
        Thread main = Thread.CurrentThread;
        SemaphoreSlim? ended = null;
        bool armed = false;
        byte[]? given = null;
        KeepingTheScreen(() =>
        {
            string output = Run(terminal, (_, _) => { }, (driver, handled) =>
            {
                driver.Initialize();
                byte[] raw = terminal.Settings();
                Assert.NotEqual(before, raw);
                ended = handled;
                armed = true;
                Send("-CONT");
                Assert.True(SpinWait.SpinUntil(() => { if (armed) driver.PumpMessages(); return !armed; }, Limit), "the driver did not go on");
                Assert.Equal(before, given);
                Assert.Equal(before, terminal.Settings());
                // The process still runs, so an application has cancelled the signal: the driver takes the terminal again.
                Assert.True(SpinWait.SpinUntil(() => { driver.PumpMessages(); return terminal.Settings().AsSpan().SequenceEqual(raw); }, Limit), "raw mode did not come back");
            }, () =>
            {
                if (!armed || Thread.CurrentThread != main) return;
                Send();
                Assert.True(ended!.Wait(Limit), "the signal did not arrive");
                given = terminal.Settings();
                armed = false;
            });
            Assert.Equal(before, terminal.Settings());
            Assert.EndsWith(AnsiTerminalDriver.RestoreSequence, output);
        });
    }

    /// <summary>The driver hangs in its output after raw mode, and the application cancels the signal: it must stay usable.</summary>
    [PosixFact]
    public void After_a_cancelled_signal_that_gave_up_waiting_the_driver_takes_the_terminal_again()
    {
        using var terminal = new PseudoTerminal();
        byte[] before = terminal.Settings();
        SemaphoreSlim? ended = null;
        bool armed = false;
        KeepingTheScreen(() =>
        {
            string output = Run(terminal, (text, signal) =>
            {
                if (!armed || !text.Contains("\x1b[?1049h")) return;
                armed = false;
                signal();
                Assert.True(ended!.Wait(Limit), "the signal did not arrive");
            }, (driver, handled) =>
            {
                driver.Initialize();
                byte[] raw = terminal.Settings();
                driver.Suspend();
                ended = handled;
                armed = true;
                driver.Resume();
                Assert.False(armed);
                Assert.Equal(before, terminal.Settings());
                Assert.True(SpinWait.SpinUntil(() => { driver.PumpMessages(); return terminal.Settings().AsSpan().SequenceEqual(raw); }, Limit), "raw mode did not come back");
            });
            Assert.Equal(before, terminal.Settings());
            Assert.EndsWith(AnsiTerminalDriver.RestoreSequence, output);
        });
    }

    /// <summary>
    /// The release for SIGTERM is stuck when SIGHUP comes. The process may end as soon as the handlers of either have
    /// returned, so SIGHUP must not return before the settings of the shell are back.
    /// </summary>
    [PosixFact]
    public void A_second_signal_waits_for_the_release_that_the_first_has_begun()
    {
        using var terminal = new PseudoTerminal();
        byte[] before = terminal.Settings();
        byte[]? atTheEnd = null;
        using var releasing = new ManualResetEventSlim();
        using var read = new ManualResetEventSlim();
        using var second = new ManualResetEventSlim();
        using PosixSignalRegistration last = PosixSignalRegistration.Create(PosixSignal.SIGHUP, c => { c.Cancel = true; atTheEnd = terminal.Settings(); second.Set(); });
        Run(terminal, (text, _) =>
        {
            if (Thread.CurrentThread.Name != "Terminal release" || !text.Contains("\x1b[?1049l")) return;
            releasing.Set();
            read.Wait(Limit); // a terminal that nobody reads
        }, (driver, handled) =>
        {
            driver.Initialize();
            Assert.NotEqual(before, terminal.Settings());
            Send();
            Assert.True(releasing.Wait(Limit), "the release did not begin");
            Send("-HUP");
            bool arrived = second.Wait(Limit);
            read.Set();
            Assert.True(arrived, "the second signal did not arrive");
            Assert.True(handled.Wait(Limit), "the first signal did not arrive");
        });
        Assert.Equal(before, atTheEnd);
    }

    [PosixFact]
    public void The_terminal_stays_released_while_the_application_works_at_the_signal() => The_terminal_stays_released(Undecided.Released);

    [PosixFact]
    public void The_terminal_stays_released_while_the_application_works_at_a_signal_that_gave_up_waiting() => The_terminal_stays_released(Undecided.GaveUp);

    [PosixFact]
    public void The_terminal_stays_released_while_the_application_works_at_a_signal_from_the_background() => The_terminal_stays_released(Undecided.InBackground);

    [PosixFact]
    public void Resume_by_the_host_waits_until_the_application_has_decided_about_a_signal() => The_terminal_stays_released(Undecided.HostResumes);

    [PosixFact]
    public void A_new_start_waits_until_the_application_has_decided_about_a_signal() => The_terminal_stays_released(Undecided.HostStartsAgain);

    private enum Undecided { Released, GaveUp, InBackground, HostResumes, HostStartsAgain }

    /// <summary>
    /// The application works in its own handler, asked after that of the driver, for longer than the driver used to wait. Until
    /// it has decided the process may end at any moment. It then cancels the signal, and the driver takes the terminal again.
    /// </summary>
    private static void The_terminal_stays_released(Undecided how)
    {
        using var terminal = new PseudoTerminal();
        byte[] before = terminal.Settings();
        byte[] shell = terminal.SavedSettings();
        using var working = new ManualResetEventSlim();
        using var decide = new ManualResetEventSlim();
        using var continued = new ManualResetEventSlim();
        using PosixSignalRegistration last = LastAskedOnContinue(_ => continued.Set());
        bool foreground = true, armed = false, givenBack = false, drawn = false;
        KeepingTheScreen(() => Run(terminal, (text, signal) =>
        {
            if (givenBack && text.Contains("\x1b[2J")) drawn = true;
            if (!armed || !text.Contains("\x1b[?1049h")) return;
            armed = false;
            signal();
            Assert.True(working.Wait(Limit), "the signal did not arrive"); // the driver hangs in its output until the signal gave up
        }, (driver, handled) =>
        {
            using PosixSignalRegistration application = PosixSignalRegistration.Create(PosixSignal.SIGTERM, _ => { working.Set(); decide.Wait(Limit * 2); });
            driver.Initialize();
            byte[] raw = terminal.Settings();
            Assert.NotEqual(before, raw);
            switch (how)
            {
                case Undecided.Released: Send(); break;
                case Undecided.HostResumes: driver.Suspend(); Send(); break;
                case Undecided.HostStartsAgain: Send(); break;
                case Undecided.GaveUp: driver.Suspend(); armed = true; driver.Resume(); break;
                case Undecided.InBackground: foreground = false; terminal.Restore(shell); Send(); break;
            }
            Assert.True(working.Wait(Limit), "the signal did not arrive");
            if (how == Undecided.InBackground)
            {
                Send("-CONT");
                Assert.True(continued.Wait(Limit));
                foreground = true;
            }
            if (how == Undecided.HostResumes) driver.Resume();
            if (how == Undecided.HostStartsAgain) { driver.Shutdown(); driver.Initialize(); }
            givenBack = true;
            byte[] undecided = PumpFor(1500);
            foreground = false; // Ctrl+Z works again while the shell has the terminal
            decide.Set();
            bool decided = handled.Wait(Limit);
            byte[] background = PumpFor(300);
            givenBack = false;
            Assert.Equal(before, undecided);
            Assert.True(decided, "the application did not decide");
            Assert.Equal(before, background);
            Assert.False(drawn, "the driver drew on the screen of the shell");
            foreground = true;
            Assert.True(SpinWait.SpinUntil(() => { driver.PumpMessages(); return terminal.Settings().AsSpan().SequenceEqual(raw); }, Limit), "raw mode did not come back");

            byte[] PumpFor(int milliseconds)
            {
                for (long end = Environment.TickCount64 + milliseconds; Environment.TickCount64 < end; Thread.Sleep(10))
                {
                    driver.PumpMessages();
                    driver.ClearScreen(80, 25);
                    if (!terminal.Settings().AsSpan().SequenceEqual(before)) break;
                }
                return terminal.Settings();
            }
        }, isForeground: () => foreground));
        Assert.Equal(before, terminal.Settings());
    }

    /// <summary>A program started with setsid has no foreground, but it may change the terminal.</summary>
    [PosixFact]
    public void A_terminal_that_does_not_control_the_process_is_without_job_control()
    {
        using var terminal = new PseudoTerminal();
        Assert.False(TerminalNative.IsForeground(terminal.Descriptor));
        Assert.True(TerminalNative.IsWithoutJobControl(terminal.Descriptor));
        Assert.False(TerminalNative.IsWithoutJobControl(-1)); // another error says nothing about the terminal
    }

    [PosixFact]
    public void After_a_stop_the_driver_waits_until_it_is_in_the_foreground()
    {
        using var terminal = new PseudoTerminal();
        byte[] shell = terminal.SavedSettings();
        bool foreground = true;
        using var continued = new SemaphoreSlim(0);
        using PosixSignalRegistration last = LastAskedOnContinue(_ => continued.Release());
        KeepingTheScreen(() => Run(terminal, (_, _) => { }, (driver, _) =>
        {
            driver.Initialize();
            byte[] raw = terminal.Settings();
            terminal.Restore(shell);
            byte[] cooked = terminal.Settings();
            foreground = false;
            Send("-CONT");
            Assert.True(continued.Wait(Limit));
            driver.PumpMessages();
            Assert.Equal(cooked, terminal.Settings());
            foreground = true;
            driver.PumpMessages();
            Assert.Equal(raw, terminal.Settings());
        }, isForeground: () => foreground));
    }

    /// <summary>The action of the runtime after SIGCONT sets the terminal, which stops a background process (R5a-19).</summary>
    [PosixFact]
    public void The_driver_cancels_the_action_of_the_runtime_after_a_stop()
    {
        using var terminal = new PseudoTerminal();
        bool? cancelled = null;
        using var continued = new ManualResetEventSlim();
        using PosixSignalRegistration last = LastAskedOnContinue(c => { cancelled = c.Cancel; continued.Set(); });
        KeepingTheScreen(() => Run(terminal, (_, _) => { }, (driver, _) =>
        {
            driver.Initialize();
            Send("-CONT");
            Assert.True(continued.Wait(Limit));
            Assert.True(cancelled);
        }));
    }

    private static PosixSignalRegistration LastAskedOnContinue(Action<PosixSignalContext> handler) =>
        OperatingSystem.IsWindows() ? throw new PlatformNotSupportedException() : PosixSignalRegistration.Create(PosixSignal.SIGCONT, handler);

    private static void KeepingTheScreen(Action test)
    {
        ScreenBuffer? screen = TScreen.ScreenBuffer;
        try { test(); }
        finally
        {
            TScreen.ScreenBuffer = screen;
            TEvent left;
            do { left = default; TEventQueue.GetNextEvent(ref left); } while (left.What != Constants.Events.evNothing);
        }
    }

    private static string Run(PseudoTerminal terminal, Action<string, Action> written, Action<AnsiTerminalDriver, SemaphoreSlim> test,
        Action? foregroundAsked = null, Func<bool>? isForeground = null)
    {
        using var handled = new SemaphoreSlim(0);
        using PosixSignalRegistration guard = PosixSignalRegistration.Create(PosixSignal.SIGTERM, c => { c.Cancel = true; handled.Release(); });
        ushort width = TScreen.ScreenWidth, height = TScreen.ScreenHeight;
        TextWriter console = System.Console.Out;
        var output = new Recorder(text => written(text, Send));
        var driver = new AnsiTerminalDriver(terminal.Descriptor, _ => { foregroundAsked?.Invoke(); return isForeground?.Invoke() ?? true; });
        System.Console.SetOut(output);
        try { test(driver, handled); }
        finally
        {
            driver.Shutdown();
            System.Console.SetOut(console);
            TScreen.ScreenWidth = width;
            TScreen.ScreenHeight = height;
        }
        return output.Text;
    }

    private static void Send() => Send("-TERM");

    private static void Send(string signal)
    {
        using Process kill = Process.Start("/bin/kill", [signal, $"{Environment.ProcessId}"]);
        Assert.True(kill.WaitForExit(Limit) && kill.ExitCode == 0);
    }

    private sealed class Recorder(Action<string> written) : TextWriter
    {
        private readonly StringBuilder _text = new();
        public override Encoding Encoding => Encoding.UTF8;
        public string Text { get { lock (_text) return _text.ToString(); } }
        public override void Write(char value) => Write(value.ToString());
        public override void Write(string? value)
        {
            lock (_text) _text.Append(value);
            written(value ?? string.Empty);
        }
    }

    private sealed class PseudoTerminal : IDisposable
    {
        private readonly int _master;
        public int Descriptor { get; }

        public PseudoTerminal()
        {
            const int ReadWrite = 2;
            int noControllingTerminal = OperatingSystem.IsMacOS() ? 0x20000 : 0x100;
            _master = OpenMaster(ReadWrite | noControllingTerminal);
            Assert.True(_master >= 0 && Grant(_master) == 0 && Unlock(_master) == 0);
            Descriptor = Open(Marshal.PtrToStringUTF8(Name(_master))!, ReadWrite | noControllingTerminal);
            Assert.True(Descriptor >= 0);
        }

        public byte[] Settings()
        {
            IntPtr buffer = Marshal.AllocHGlobal(128);
            try
            {
                Marshal.Copy(new byte[128], 0, buffer, 128);
                Assert.Equal(0, TerminalNative.GetAttributes(Descriptor, buffer));
                var settings = new byte[128];
                Marshal.Copy(buffer, settings, 0, 128);
                // PENDIN in c_lflag is state, not a setting: the macOS kernel sets it whenever canonical mode comes back.
                if (OperatingSystem.IsMacOS()) settings[27] &= 0xDF;
                return settings;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        public byte[] SavedSettings()
        {
            IntPtr buffer = Marshal.AllocHGlobal(128);
            try
            {
                Assert.Equal(0, TerminalNative.GetAttributes(Descriptor, buffer));
                var settings = new byte[128];
                Marshal.Copy(buffer, settings, 0, 128);
                return settings;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        public void Restore(byte[] settings)
        {
            IntPtr buffer = Marshal.AllocHGlobal(128);
            try { Marshal.Copy(settings, 0, buffer, 128); Assert.Equal(0, TerminalNative.SetAttributesNow(Descriptor, buffer)); }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        public void Dispose() { Close(Descriptor); Close(_master); }

        [DllImport("libc", EntryPoint = "posix_openpt")] private static extern int OpenMaster(int flags);
        [DllImport("libc", EntryPoint = "grantpt")] private static extern int Grant(int descriptor);
        [DllImport("libc", EntryPoint = "unlockpt")] private static extern int Unlock(int descriptor);
        [DllImport("libc", EntryPoint = "ptsname")] private static extern IntPtr Name(int descriptor);
        [DllImport("libc", EntryPoint = "open")] private static extern int Open(string path, int flags);
        [DllImport("libc", EntryPoint = "close")] private static extern int Close(int descriptor);
    }
}
