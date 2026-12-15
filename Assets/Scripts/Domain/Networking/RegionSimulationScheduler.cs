using System;

namespace GameProject3D.Domain.Networking
{
    public readonly struct CatchUpTelemetry
    {
        public readonly double ElapsedSeconds;
        public readonly int TicksExecuted;
        public readonly bool WasClamped;

        public CatchUpTelemetry(long elapsedTicks)
        {
            ElapsedSeconds = elapsedTicks / (double)AuthoritativeSessionSimulator.TargetTickRateHz;
            TicksExecuted = (int)Math.Min(elapsedTicks, RegionSimulationScheduler.MaxCatchUpTicksPerArrival);
            WasClamped = elapsedTicks > TicksExecuted;
        }
    }

    // One instance per region. Only population changes call this scheduler.
    // No timer, background polling or per-frame callback runs while the region sleeps.
    public sealed class RegionSimulationScheduler
    {
        // Four seconds at 30 Hz bounds replay work. A wake below 5 ms is a profiling
        // target, not a guarantee. Absolute timers still advance by the full elapsed time.
        public const int MaxCatchUpTicksPerArrival = 120;
        private long lastTransitionTick;
        public long HibernatedAtTick { get; private set; }
        public int ActivePlayers { get; private set; }
        public bool Hibernated => ActivePlayers == 0;
        public long ElapsedIdleTicks { get; private set; }
        public event Action<CatchUpTelemetry> Woke;

        public RegionSimulationScheduler(long initialTick = 0)
        {
            if (initialTick < 0)
                throw new ArgumentOutOfRangeException(nameof(initialTick));
            lastTransitionTick = HibernatedAtTick = initialTick;
        }

        // Floating point input is accepted only for exact integer ticks. Reject NaN and
        // values beyond consecutive double integers before converting to the server clock.
        public void SetPopulation(int players, double tick, Action<long> replay)
        {
            if (!(tick >= 0 && tick < (1L << 53)) || tick != Math.Truncate(tick))
                throw new ArgumentOutOfRangeException(nameof(tick));
            SetPopulation(players, (long)tick, replay);
        }

        public void SetPopulation(int players, long tick, Action<long> replay)
        {
            if (players < 0)
                throw new ArgumentOutOfRangeException(nameof(players));
            if (tick < lastTransitionTick)
                throw new ArgumentOutOfRangeException(nameof(tick));
            bool arriving = Hibernated && players > 0;
            if (arriving && replay == null)
                throw new ArgumentNullException(nameof(replay));

            if (!Hibernated && players == 0)
                HibernatedAtTick = tick;
            ActivePlayers = players;
            lastTransitionTick = tick;
            if (!arriving)
                return;

            long elapsedTicks = tick - HibernatedAtTick;
            ElapsedIdleTicks += elapsedTicks;
            var telemetry = new CatchUpTelemetry(elapsedTicks);
            // Replay the most recent interval only. Older ticks are accounted for by the
            // elapsed counter so a second arrival cannot replay the same interval again.
            for (int remaining = telemetry.TicksExecuted; remaining > 0; remaining--)
                replay(tick - remaining + 1);
            Woke?.Invoke(telemetry);
        }
    }
}
