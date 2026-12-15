using System;
using System.Collections.Generic;

namespace GameProject3D.Domain
{
    public sealed class CombatActionStateMachine
    {
        // A full bar funds exactly one combo. Four idle seconds restore it,
        // allowing repeated practice without resetting the scene.
        public const int MaximumStamina = 100;
        private const double RegenerationPerSecond = MaximumStamina / 4.0;
        private readonly HashSet<string> confirmedTargets = new HashSet<string>();
        private double remaining;
        private bool queued;
        public CombatPhase Phase { get; private set; }
        public long AttackInstanceId { get; private set; }
        public int ComboStep { get; private set; }
        public double Stamina { get; private set; } = MaximumStamina;
        public double HitstopRemaining { get; private set; }
        public CombatActionDefinition Current => ComboStep == 0 ? null : CombatActionDefinition.Combo[ComboStep - 1];

        public event Action<CombatPhaseChangedEvent> PhaseChanged;
        public event Action<CombatHitConfirmedEvent> HitConfirmed;
        public event Action<CombatInterruptedEvent> Interrupted;

        public DomainActionResult Attack()
        {
            if (Phase == CombatPhase.Idle)
            {
                if (Stamina < CombatActionDefinition.Combo[0].StaminaCost)
                    return DomainActionResult.ERR_STAMINA_INSUFFICIENT;
                StartStep();
                return DomainActionResult.Success;
            }

            // Buffer only one follow-up. Repeated button presses must never
            // restart the active window or charge for the same step twice.
            if ((Phase != CombatPhase.Active && Phase != CombatPhase.Recovery) ||
                queued || ComboStep >= CombatActionDefinition.Combo.Length)
                return DomainActionResult.ERR_ACTION_LOCKED;
            if (Stamina < CombatActionDefinition.Combo[ComboStep].StaminaCost)
                return DomainActionResult.ERR_STAMINA_INSUFFICIENT;
            queued = true;
            return DomainActionResult.Success;
        }

        private void StartStep()
        {
            queued = false;
            confirmedTargets.Clear();
            AttackInstanceId++;
            ComboStep++;
            Stamina -= Current.StaminaCost;
            Enter(CombatPhase.Anticipation, Current.Anticipation);
        }

        private void Enter(CombatPhase phase, double duration)
        {
            Phase = phase;
            remaining = duration;
            PhaseChanged?.Invoke(new CombatPhaseChangedEvent(AttackInstanceId, Phase, ComboStep));
        }

        public DomainActionResult ConfirmHit(long attackInstanceId, string target)
        {
            if (Phase != CombatPhase.Active || attackInstanceId != AttackInstanceId)
                return DomainActionResult.ERR_ACTION_LOCKED;
            if (string.IsNullOrWhiteSpace(target))
                return DomainActionResult.ERR_INVALID_TARGET;
            if (!confirmedTargets.Add(target))
                return DomainActionResult.ERR_DUPLICATE_HIT_IGNORED;

            HitstopRemaining = Current.Hitstop;
            HitConfirmed?.Invoke(new CombatHitConfirmedEvent(AttackInstanceId, target, Current.Hitstop));
            return DomainActionResult.Success;
        }

        public DomainActionResult Interrupt()
        {
            if (Phase == CombatPhase.Idle || Phase == CombatPhase.Interrupted)
                return DomainActionResult.ERR_ACTION_LOCKED;
            queued = false;
            confirmedTargets.Clear();
            HitstopRemaining = 0;
            Enter(CombatPhase.Interrupted, 0);
            Interrupted?.Invoke(new CombatInterruptedEvent(AttackInstanceId));
            return DomainActionResult.Success;
        }

        public DomainActionResult Advance(double deltaSeconds)
        {
            if (!(deltaSeconds > 0) || double.IsInfinity(deltaSeconds))
                return DomainActionResult.ERR_INVALID_DELTA;

            // Preserve leftover time across transitions. A long frame must
            // still notify listeners of Active and consume any resulting pause.
            while (deltaSeconds > 0)
            {
                if (Phase == CombatPhase.Idle)
                {
                    Stamina = Math.Min(MaximumStamina, Stamina + deltaSeconds * RegenerationPerSecond);
                    break;
                }
                if (HitstopRemaining > 0)
                {
                    double paused = Math.Min(deltaSeconds, HitstopRemaining);
                    HitstopRemaining -= paused;
                    deltaSeconds -= paused;
                    continue;
                }
                if (remaining > deltaSeconds)
                {
                    remaining -= deltaSeconds;
                    break;
                }
                deltaSeconds -= remaining;
                if (Phase == CombatPhase.Anticipation)
                    Enter(CombatPhase.Active, Current.Active);
                else if (Phase == CombatPhase.Active)
                    Enter(CombatPhase.Recovery, Current.Recovery);
                else if (queued)
                    StartStep();
                else
                {
                    confirmedTargets.Clear();
                    ComboStep = 0;
                    Enter(CombatPhase.Idle, 0);
                }
            }
            return DomainActionResult.Success;
        }
    }
}
