using System.Diagnostics;

namespace TSharpVision.Samples.SDLHostedUI;

/// <summary>
/// A stand-in for something that must run in steps of equal length, such as a machine being simulated: 1000 ticks a second,
/// each changing a state that depends on every tick before it. It knows nothing of the window or the interface.
/// </summary>
internal sealed class Simulation
{
    public const int TicksPerSecond = 1000;

    /// <summary>The most ticks made up for at once; a longer stall (a debugger, a moved window) is dropped, not raced after.</summary>
    public const int MaxCatchUp = 100;

    private long _last;      // Stopwatch time up to which ticks were made
    private bool _running;

    public long Ticks { get; private set; }
    public long Dropped { get; private set; }
    public uint State { get; private set; } = 0xACE1_1234;

    /// <summary>The clock starts now: time that passed while the simulation was paused is not made up for.</summary>
    public void Resume()
    {
        _last = Stopwatch.GetTimestamp();
        _running = true;
    }

    public void Pause()
    {
        if (_running) Advance(); // up to the moment of the pause
        _running = false;
    }

    public void Advance()
    {
        if (!_running) return;
        long due = (Stopwatch.GetTimestamp() - _last) * TicksPerSecond / Stopwatch.Frequency;
        if (due <= 0) return;
        _last += due * Stopwatch.Frequency / TicksPerSecond;
        if (due > MaxCatchUp)
        {
            Dropped += due - MaxCatchUp;
            due = MaxCatchUp;
        }
        for (; due > 0; due--) Tick();
    }

    private void Tick()
    {
        uint s = State;
        for (int i = 0; i < 64; i++) s = s * 1664525 + 1013904223;
        State = s;
        Ticks++;
    }
}
