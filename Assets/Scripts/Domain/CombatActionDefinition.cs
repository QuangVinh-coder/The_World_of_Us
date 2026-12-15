namespace GameProject3D.Domain
{
    public enum CombatPhase { Idle, Anticipation, Active, Recovery, Interrupted }

    // Each step has a visible wind-up and enough recovery to accept a follow-up
    // click. The final step takes longer and consumes the last of a full bar.
    // Hitstop is shorter than the contact window so a hit never skips recovery.
    public sealed class CombatActionDefinition
    {
        public double Anticipation { get; }
        public double Active { get; }
        public double Recovery { get; }
        public double Hitstop { get; }
        public int StaminaCost { get; }

        private CombatActionDefinition(double anticipation, double active, double recovery,
            double hitstop, int staminaCost)
        {
            Anticipation = anticipation;
            Active = active;
            Recovery = recovery;
            Hitstop = hitstop;
            StaminaCost = staminaCost;
        }

        internal static readonly CombatActionDefinition[] Combo =
        {
            new CombatActionDefinition(0.16, 0.12, 0.32, 0.05, 30),
            new CombatActionDefinition(0.14, 0.12, 0.32, 0.05, 30),
            new CombatActionDefinition(0.24, 0.16, 0.42, 0.08, 40)
        };
    }

    // Immutable snapshots let effects finish even if the next attack has begun.
    public readonly struct CombatPhaseChangedEvent
    {
        public readonly long AttackInstanceId;
        public readonly CombatPhase Phase;
        public readonly int ComboStep;

        public CombatPhaseChangedEvent(long attackInstanceId, CombatPhase phase, int comboStep)
        {
            AttackInstanceId = attackInstanceId;
            Phase = phase;
            ComboStep = comboStep;
        }
    }

    public readonly struct CombatHitConfirmedEvent
    {
        public readonly long AttackInstanceId;
        public readonly string Target;
        public readonly double Hitstop;

        public CombatHitConfirmedEvent(long attackInstanceId, string target, double hitstop)
        {
            AttackInstanceId = attackInstanceId;
            Target = target;
            Hitstop = hitstop;
        }
    }

    public readonly struct CombatInterruptedEvent
    {
        public readonly long AttackInstanceId;
        public CombatInterruptedEvent(long attackInstanceId) => AttackInstanceId = attackInstanceId;
    }
}
