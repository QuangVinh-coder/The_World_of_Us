using System;
using System.Collections.Generic;
using System.Linq;
using GameProject3D.Domain;
using GameProject3D.Localization;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace GameProject3D.EditMode
{
    public sealed class DomainTests
    {
        private CombatActionStateMachine combat;
        private ResidentInventoryState inventory;
        private GeneralizedActivityService activities;

        [SetUp]
        public void CreateResident()
        {
            combat = new CombatActionStateMachine();
            inventory = new ResidentInventoryState();
            activities = new GeneralizedActivityService(inventory, combat);
        }

        [TestCase(0d)]
        [TestCase(-1d)]
        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        [TestCase(double.NegativeInfinity)]
        public void InvalidTimeCannotAdvanceCombat(double deltaSeconds)
        {
            combat.Attack();
            Assert.AreEqual(DomainActionResult.ERR_INVALID_DELTA, combat.Advance(deltaSeconds));
            Assert.AreEqual(CombatPhase.Anticipation, combat.Phase);
        }

        [Test]
        public void ThreeStepsRespectWindowsHitstopAndStamina()
        {
            var hits = new List<CombatHitConfirmedEvent>();
            combat.HitConfirmed += hits.Add;
            Assert.AreEqual(DomainActionResult.Success, combat.Attack());
            for (int step = 1; step <= 3; step++)
            {
                Assert.AreEqual(step, combat.ComboStep);
                Assert.AreEqual(CombatPhase.Anticipation, combat.Phase);
                Assert.AreEqual(DomainActionResult.ERR_ACTION_LOCKED, combat.Attack());
                long instance = combat.AttackInstanceId;
                Assert.AreEqual(step, instance);
                Assert.AreEqual(DomainActionResult.ERR_ACTION_LOCKED, combat.ConfirmHit(instance, "first"));
                combat.Advance(combat.Current.Anticipation);
                Assert.AreEqual(CombatPhase.Active, combat.Phase);
                Assert.AreEqual(DomainActionResult.ERR_ACTION_LOCKED, combat.ConfirmHit(instance - 1, "first"));
                Assert.AreEqual(DomainActionResult.Success, combat.ConfirmHit(instance, "first"));
                Assert.AreEqual(DomainActionResult.ERR_DUPLICATE_HIT_IGNORED, combat.ConfirmHit(instance, "first"));
                Assert.AreEqual(DomainActionResult.Success, combat.ConfirmHit(instance, "second"));
                Assert.AreEqual(2 * step, hits.Count);
                Assert.AreEqual(instance, hits.Last().AttackInstanceId);
                combat.Advance(combat.Current.Hitstop);
                Assert.AreEqual(CombatPhase.Active, combat.Phase);
                Assert.AreEqual(0, combat.HitstopRemaining);
                combat.Advance(combat.Current.Active);
                Assert.AreEqual(CombatPhase.Recovery, combat.Phase);
                if (step < 3)
                    Assert.AreEqual(DomainActionResult.Success, combat.Attack());
                Assert.AreEqual(DomainActionResult.ERR_ACTION_LOCKED, combat.Attack());
                combat.Advance(combat.Current.Recovery);
            }
            Assert.AreEqual(CombatPhase.Idle, combat.Phase);
            Assert.AreEqual(DomainActionResult.ERR_STAMINA_INSUFFICIENT, combat.Attack());
            combat.Advance(double.MaxValue);
            Assert.AreEqual(CombatActionStateMachine.MaximumStamina, combat.Stamina);
        }

        [Test]
        public void InterruptClearsPauseAndBufferedAttack()
        {
            long interrupted = 0;
            combat.Interrupted += message => interrupted = message.AttackInstanceId;
            combat.Attack();
            combat.Advance(combat.Current.Anticipation);
            combat.ConfirmHit(combat.AttackInstanceId, "target");
            combat.Attack();
            Assert.AreEqual(DomainActionResult.Success, combat.Interrupt());
            Assert.AreEqual(combat.AttackInstanceId, interrupted);
            Assert.AreEqual(CombatPhase.Interrupted, combat.Phase);
            Assert.AreEqual(0, combat.HitstopRemaining);
            combat.Advance(1);
            Assert.AreEqual(CombatPhase.Idle, combat.Phase);
            Assert.AreEqual(interrupted, combat.AttackInstanceId);
        }

        [Test]
        public void LongFrameStillReportsEveryPhase()
        {
            var phases = new List<CombatPhase>();
            combat.PhaseChanged += change => phases.Add(change.Phase);
            combat.Attack();
            combat.Advance(double.MaxValue);
            CollectionAssert.AreEqual(new[] { CombatPhase.Anticipation, CombatPhase.Active,
                CombatPhase.Recovery, CombatPhase.Idle }, phases);
        }

        [TestCase(0, DomainActionResult.ERR_INVALID_QUANTITY)]
        [TestCase(-1, DomainActionResult.ERR_INVALID_QUANTITY)]
        [TestCase(1, DomainActionResult.Success)]
        [TestCase(ResidentInventoryState.DefaultCapacity - 1, DomainActionResult.Success)]
        [TestCase(ResidentInventoryState.DefaultCapacity, DomainActionResult.Success)]
        [TestCase(ResidentInventoryState.DefaultCapacity + 1, DomainActionResult.ERR_INVENTORY_CAPACITY_EXCEEDED)]
        public void GatherIsAtomic(int quantity, DomainActionResult expected)
        {
            Assert.AreEqual(expected, activities.Gather(quantity));
            Assert.AreEqual(expected == DomainActionResult.Success ? quantity : 0, inventory.Count);
            Assert.AreEqual(DomainActionResult.ERR_INVENTORY_CAPACITY_EXCEEDED, activities.Gather(int.MaxValue));
        }

        [Test]
        public void RepairConsumesOneUnitOnlyWhenNeeded()
        {
            Assert.AreEqual(DomainActionResult.ERR_DURABILITY_ALREADY_FULL, activities.Maintain());
            Assert.AreEqual(DomainActionResult.ERR_INVALID_QUANTITY, inventory.Wear(0));
            inventory.Wear(ResidentInventoryState.MaximumDurability - 1);
            Assert.AreEqual(1, inventory.Durability);
            inventory.Wear(2);
            Assert.AreEqual(0, inventory.Durability);
            Assert.AreEqual(DomainActionResult.ERR_MATERIAL_REQUIRED, activities.Maintain());
            activities.Gather(2);
            Assert.AreEqual(DomainActionResult.Success, activities.Maintain());
            Assert.AreEqual(ResidentInventoryState.MaximumDurability, inventory.Durability);
            Assert.AreEqual(1, inventory.Count);
            combat.Attack();
            Assert.AreEqual(DomainActionResult.ERR_ACTION_LOCKED, activities.Gather(1));
            Assert.AreEqual(DomainActionResult.ERR_ACTION_LOCKED, activities.Maintain());
            Assert.AreEqual(1, inventory.Count);
        }

        [Test]
        public void CatalogsCoverErrorsPhasesAndVietnameseDiacritics()
        {
            var catalog = new LocalizationCatalogService();
            Assert.AreEqual("vi", catalog.Language);
            string[] keys = catalog.Keys.ToArray();
            // Check Vietnamese-specific precomposed letters rather than
            // accepting an ASCII transliteration as a complete translation.
            string combined = string.Join("", keys.Select(catalog.Get));
            StringAssert.IsMatch("[\\u1ea0-\\u1ef9]", combined);
            Assert.IsFalse(combined.Contains('\u25a1'));
            catalog.Toggle();
            CollectionAssert.AreEquivalent(keys, catalog.Keys);
            CollectionAssert.IsSubsetOf(Enum.GetNames(typeof(CombatPhase)), keys);
            CollectionAssert.IsSubsetOf(Enum.GetNames(typeof(DomainActionResult)).Except(new[] { "Success" }), keys);
            LogAssert.Expect(LogType.Warning, "[Localization][WARN] Missing localization key language=en key=UNKNOWN");
            Assert.AreEqual("[MISSING:UNKNOWN]", catalog.Get("UNKNOWN"));
        }
    }
}
