using System;
using System.Collections.Generic;
using GameProject3D.Domain.Networking;
using NUnit.Framework;

namespace GameProject3D.EditMode
{
    public sealed class NetworkingDomainTests
    {
        private const int Limit = RegionSimulationScheduler.MaxCatchUpTicksPerArrival;

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(Limit - 1)]
        [TestCase(Limit)]
        [TestCase(Limit + 1)]
        [TestCase(50 * Limit)]
        public void WakeReplaysBoundedTailOnce(int elapsed)
        {
            Assert.AreEqual(120, Limit);
            var region = new RegionSimulationScheduler(12);
            var ticks = new List<long>();
            var reports = new List<CatchUpTelemetry>();
            region.Woke += reports.Add;
            region.SetPopulation(0, 12 + elapsed, ticks.Add);
            Assert.IsTrue(region.Hibernated);
            Assert.AreEqual(12, region.HibernatedAtTick);
            Assert.IsEmpty(ticks);
            region.SetPopulation(1, 12 + (double)elapsed, ticks.Add);
            region.SetPopulation(2, 13 + elapsed, ticks.Add);
            Assert.IsFalse(region.Hibernated);
            Assert.AreEqual(2, region.ActivePlayers);
            Assert.AreEqual(1, reports.Count);
            Assert.AreEqual(elapsed / 30d, reports[0].ElapsedSeconds);
            Assert.AreEqual(Math.Min(Limit, elapsed), reports[0].TicksExecuted);
            Assert.AreEqual(elapsed > Limit, reports[0].WasClamped);
            Assert.AreEqual(elapsed, region.ElapsedIdleTicks);
            Assert.AreEqual(reports[0].TicksExecuted, ticks.Count);
            for (int index = 0; index < ticks.Count; index++)
                Assert.AreEqual(13 + elapsed - ticks.Count + index, ticks[index]);
        }

        [TestCase(-1d)]
        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        [TestCase(double.NegativeInfinity)]
        [TestCase(0.5)]
        [TestCase(double.MaxValue)]
        public void InvalidClockDoesNotWake(double tick)
        {
            var region = new RegionSimulationScheduler();
            Assert.Throws<ArgumentOutOfRangeException>(() => region.SetPopulation(1, tick, AssertTickUnexpected));
            Assert.IsTrue(region.Hibernated);
        }

        private static void AssertTickUnexpected(long tick) => Assert.Fail("Unexpected replay at " + tick);

        [Test]
        public void RegionsAndSleepCyclesAreIndependent()
        {
            var first = new RegionSimulationScheduler();
            var second = new RegionSimulationScheduler();
            var ticks = new List<long>();
            first.SetPopulation(1, 0, AssertTickUnexpected);
            first.SetPopulation(0, 20, AssertTickUnexpected);
            Assert.Throws<ArgumentOutOfRangeException>(() => first.SetPopulation(1, 19, ticks.Add));
            Assert.Throws<ArgumentOutOfRangeException>(() => first.SetPopulation(-1, 21, ticks.Add));
            Assert.Throws<ArgumentNullException>(() => first.SetPopulation(1, 22, null));
            first.SetPopulation(1, 22, ticks.Add);
            CollectionAssert.AreEqual(new long[] { 21, 22 }, ticks);
            Assert.AreEqual(2, first.ElapsedIdleTicks);
            Assert.IsTrue(second.Hibernated);
            Assert.AreEqual(0, second.ElapsedIdleTicks);
        }

        [Test]
        public void LargestClockDoesNotOverflow()
        {
            var ticks = new List<long>();
            new RegionSimulationScheduler().SetPopulation(1, long.MaxValue, ticks.Add);
            Assert.AreEqual(Limit, ticks.Count);
            Assert.AreEqual(long.MaxValue, ticks[Limit - 1]);
        }

        [TestCase(0, 1, "ERR_PROTOCOL_MISMATCH")]
        [TestCase(2, 1, "ERR_PROTOCOL_MISMATCH")]
        [TestCase(1, 0, null)]
        [TestCase(1, 1, null)]
        [TestCase(1, 1023, null)]
        [TestCase(1, 1024, null)]
        [TestCase(1, 1025, "ERR_PAYLOAD_TOO_LARGE")]
        [TestCase(1, 50 * ProtocolHandshake.MaxPayloadBytes, "ERR_PAYLOAD_TOO_LARGE")]
        public void HandshakeChecksActualByteCount(int version, int size, string error)
        {
            Assert.AreEqual(error, ProtocolHandshake.Validate(new ConnectRequest(version), new byte[size].Length));
        }

        [TestCase(0, 1, 0, "ERR_SEQUENCE")]
        [TestCase(2, 1, 0, "ERR_SEQUENCE")]
        [TestCase(1, -2, 0, "ERR_MOVEMENT")]
        [TestCase(1, 2, 0, "ERR_MOVEMENT")]
        [TestCase(1, 1, 2, "ERR_ACTION")]
        [TestCase(1, 1, -1, "ERR_ACTION")]
        public void InvalidInputIsAtomic(int sequence, int direction, int action, string error)
        {
            var session = new AuthoritativeSessionSimulator();
            Assert.AreEqual(error, session.Apply(new PlayerCommand(sequence, direction, action)));
            Assert.AreEqual(default(SessionSnapshot), session.Snapshot);
        }

        [Test]
        public void ReplayMatchesEverySnapshotAndRejectsDuplicates()
        {
            var first = new AuthoritativeSessionSimulator();
            var second = new AuthoritativeSessionSimulator();
            for (int sequence = 1; sequence <= 50 * Limit; sequence++)
            {
                var command = new PlayerCommand(sequence, sequence % 3 - 1, sequence % 2);
                Assert.IsNull(first.Apply(command));
                Assert.AreEqual("ERR_SEQUENCE", first.Apply(command));
                Assert.IsNull(second.Apply(command));
                Assert.AreEqual(first.Snapshot, second.Snapshot);
            }
            Assert.AreEqual(new SessionSnapshot(50 * Limit, 0, 25 * Limit), first.Snapshot);
        }
    }
}
