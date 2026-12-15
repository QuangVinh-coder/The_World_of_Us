namespace GameProject3D.Domain.Networking
{
    // One simulator per authenticated peer. The server consumes at most one command
    // per peer per tick. Integer steps keep replay independent of platform rounding.
    public sealed class AuthoritativeSessionSimulator
    {
        // A shared 33.3 ms step gives both transports the same workload and time budget.
        public const int TargetTickRateHz = 30;
        public SessionSnapshot Snapshot { get; private set; }

        public string Apply(PlayerCommand command)
        {
            if (command.Sequence <= 0 || command.Sequence != Snapshot.Sequence + 1)
                return "ERR_SEQUENCE";
            // A single input step is left, stationary or right. The optional action
            // is a single pulse. Reject the whole command before changing any state.
            if (command.Direction < -1 || command.Direction > 1)
                return "ERR_MOVEMENT";
            if (command.Action != 0 && command.Action != 1)
                return "ERR_ACTION";

            Snapshot = new SessionSnapshot(command.Sequence,
                Snapshot.Position + command.Direction, Snapshot.Actions + command.Action);
            return null;
        }
    }
}
