using System;

namespace GameProject3D.Domain
{
    public enum DomainActionResult
    {
        Success,
        ERR_INVALID_DELTA,
        ERR_STAMINA_INSUFFICIENT,
        ERR_INVENTORY_CAPACITY_EXCEEDED,
        ERR_ACTION_LOCKED,
        ERR_DUPLICATE_HIT_IGNORED,
        ERR_DURABILITY_ALREADY_FULL,
        ERR_INVALID_QUANTITY,
        ERR_MATERIAL_REQUIRED,
        ERR_INVALID_TARGET
    }

    public sealed class ResidentInventoryState
    {
        // Percent durability matches the economy experiment. Twelve items let a
        // short walk reach capacity without forcing a return after every pickup.
        public const int MaximumDurability = 100;
        public const int DefaultCapacity = 12;
        public int Capacity { get; }
        public int Count { get; private set; }
        public int Durability { get; private set; } = MaximumDurability;

        public ResidentInventoryState(int capacity = DefaultCapacity)
        {
            if (capacity < 0)
                throw new ArgumentOutOfRangeException(nameof(capacity));
            Capacity = capacity;
        }

        internal DomainActionResult Add(int quantity)
        {
            if (quantity <= 0)
                return DomainActionResult.ERR_INVALID_QUANTITY;
            // Check remaining space first so an overflowing sum cannot bypass the limit.
            if (quantity > Capacity - Count)
                return DomainActionResult.ERR_INVENTORY_CAPACITY_EXCEEDED;

            Count += quantity;
            return DomainActionResult.Success;
        }

        public DomainActionResult Wear(int amount)
        {
            if (amount <= 0)
                return DomainActionResult.ERR_INVALID_QUANTITY;
            Durability = Math.Max(0, Durability - amount);
            return DomainActionResult.Success;
        }

        internal DomainActionResult Repair()
        {
            // One gathered unit pays for a full service. Validate first so a
            // second interaction at full durability cannot consume another item.
            if (Durability == MaximumDurability)
                return DomainActionResult.ERR_DURABILITY_ALREADY_FULL;
            if (Count == 0)
                return DomainActionResult.ERR_MATERIAL_REQUIRED;

            Count--;
            Durability = MaximumDurability;
            return DomainActionResult.Success;
        }
    }

    public sealed class GeneralizedActivityService
    {
        private readonly ResidentInventoryState inventory;
        private readonly CombatActionStateMachine combat;

        public GeneralizedActivityService(ResidentInventoryState inventory, CombatActionStateMachine combat)
        {
            this.inventory = inventory;
            this.combat = combat;
        }

        public DomainActionResult Gather(int quantity)
        {
            if (combat.Phase != CombatPhase.Idle)
                return DomainActionResult.ERR_ACTION_LOCKED;

            DomainActionResult result = inventory.Add(quantity);
            // One pickup should make a nearby repair immediately testable.
            if (result == DomainActionResult.Success)
                return inventory.Wear(1);
            return result;
        }

        public DomainActionResult Maintain()
        {
            return combat.Phase == CombatPhase.Idle
                ? inventory.Repair() : DomainActionResult.ERR_ACTION_LOCKED;
        }
    }
}
