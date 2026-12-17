using System;

namespace TuringSignalRelay;

public sealed class TickClock
{
    private const double EdgeTolerance = 1e-9;
    private double pending;
    public int Tick { get; private set; }
    public int DurationTicks { get; private set; }
    public bool Paused { get; set; }
    public bool Completed => Tick == DurationTicks;
    public double SecondsPerTick { get; private set; }

    public TickClock(MatchConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        config.Validate();
        DurationTicks = config.durationTicks;
        SecondsPerTick = 1d / config.ticksPerSecond;
    }

    public void Advance(double seconds, Action<int> onTick)
    {
        if (!double.IsFinite(seconds) || seconds < 0d)
            throw new ArgumentOutOfRangeException(nameof(seconds));
        if (Completed || Paused)
            return;

        pending += seconds;
        // Do not collapse a slow frame to a tick count: callbacks observe each tick and can enter again.
        while (!Completed)
        {
            if (pending + EdgeTolerance < SecondsPerTick)
                break;
            pending -= SecondsPerTick;
            pending = Math.Max(0d, pending);
            Step(onTick);
        }
    }

    public void Step(Action<int> onTick)
    {
        if (!Completed)
        {
            int next = Tick + 1;
            Tick = next;
            onTick?.Invoke(next);
        }
    }
}