namespace Zombera.Tests.Power
{
    using System;
    using System.Collections.Generic;
    using NUnit.Framework;
    using Zombera.Power;
    using static PowerTestSupport;

    public sealed class PowerRulesMutationTests
    {
        [Test]
        public void RejectedIds_AreOrdinalAcrossKindsAndDuplicatesContributeOnce()
        {
            var sources = new[] { Source("z", 0, 0, 10, 1), Source("z", 0, 0, 10, 1), Source("A", 1, 0, 3, 1) };
            var grid = Build(sources, new[] { Pole("A", 1, 0) }, null);

            Assert.That(grid.RejectedIds, Is.EqualTo(new[] { "A", "z" }));
            Assert.That(grid.Networks[0].SourceIds, Is.EqualTo(new[] { "A", "z" }));
            Assert.That(grid.Networks[0].AvailableWatts, Is.EqualTo(13));
        }

        [TestCase(1, -1, 1, 1, true)]
        [TestCase(0, 1, 1, 1, true)]
        [TestCase(0, 0, 20, 1, true)]
        [TestCase(0, 0, 10, 3, false)]
        public void DuplicateSource_ResolvesByXThenZThenRatingThenRange(
            int x, int z, int rating, int range, bool running)
        {
            var winner = Source("s", 0, 0, 10, 2);
            var other = new PowerSourceInput("s", x, z, rating, range, running);
            var loads = new[] { Load("lamp", 2, 0, 10, 0) };
            foreach (var sources in new[] { new[] { other, winner }, new[] { winner, other } })
            {
                var grid = Build(sources, null, loads);
                Assert.That(grid.Networks[0].AvailableWatts, Is.EqualTo(10));
                Assert.That(grid.HasPower("lamp"), Is.True);
            }
        }

        [TestCase(1, -1, 1, 1, true)]
        [TestCase(0, 1, 1, 1, true)]
        [TestCase(0, 0, 4, 1, true)]
        [TestCase(0, 0, 3, 3, false)]
        public void DuplicateLoad_ResolvesByXThenZThenWattsThenRank(
            int x, int z, int watts, int rank, bool switchedOn)
        {
            var sources = new[] { Source("s", 0, 0, 3, 0.5f) };
            var winner = Load("lamp", 0, 0, 3, 2);
            var other = new PowerLoadInput("lamp", x, z, watts, rank, switchedOn);
            foreach (var loads in new[] { new[] { other, winner }, new[] { winner, other } })
            {
                var grid = Build(sources, null, loads);
                Assert.That(grid.Networks[0].UsedWatts, Is.EqualTo(3));
                Assert.That(grid.HasPower("lamp"), Is.True);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void OtherwiseIdenticalDuplicates_PreferStoppedAndSwitchedOff(bool activeFirst)
        {
            var on = Source("s", 0, 0, 10, 2);
            var off = StoppedSource("s", 0, 0, 10, 2);
            var lamp = Load("lamp", 0, 0, 3, 0);
            var dark = OffLoad("lamp", 0, 0, 3, 0);
            var sources = activeFirst ? new[] { on, off } : new[] { off, on };
            var loads = activeFirst ? new[] { lamp, dark } : new[] { dark, lamp };
            var grid = Build(sources, null, loads);

            Assert.That(grid.Networks[0].AvailableWatts, Is.Zero);
            Assert.That(grid.Loads[0].State, Is.EqualTo(PowerLoadState.SwitchedOff));
        }

        [Test]
        public void RepeatedIdenticalStoppedSources_ProduceOneNetworkMember()
        {
            var rows = new PowerSourceInput[64];
            for (int i = 0; i < rows.Length; i++)
                rows[i] = StoppedSource("s", 0, 0, 10, 2);

            var grid = Build(rows, null, null);
            Assert.That(grid.Networks[0].SourceIds, Is.EqualTo(new[] { "s" }));
            Assert.That(grid.RejectedIds, Is.EqualTo(new[] { "s" }));
        }

        [Test]
        public void DeclaredLoadWatts_PreserveSignedZero()
        {
            var grid = Build(null, null, new[] { Load("meter", 0, 0, -0.0f, 0) });
            Assert.That(BitConverter.DoubleToInt64Bits(grid.Loads[0].Watts), Is.EqualTo(long.MinValue));
        }

        [Test]
        public void InfiniteRelayRange_StillRequiresAValidPolePosition()
        {
            var grid = PowerNetworkBuilder.Build(new[] { Source("s", 0, 0, 1, 1) },
                new[] { Pole("bad", float.PositiveInfinity, 0) }, null, new PowerTuning(double.PositiveInfinity, 1));
            Assert.That(grid.DeadPoleIds, Is.EqualTo(new[] { "bad" }));
        }

        [Test]
        public void ZeroHopBudget_PreventsAPoleFromJoiningTwoSources()
        {
            var sources = new[] { Source("a", 0, 0, 1, 1), Source("b", 4, 0, 1, 1) };
            var grid = PowerNetworkBuilder.Build(sources, new[] { Pole("bridge", 2, 0) }, null, new PowerTuning(2, 0));
            Assert.That(grid.Networks.Count, Is.EqualTo(2));
            Assert.That(grid.DeadPoleIds, Is.EqualTo(new[] { "bridge" }));
        }

        [TestCase("a")]
        [TestCase("z")]
        public void OverBudgetMiddlePole_CannotBridgeTwoLiveEnds(string middleId)
        {
            var sources = new[] { Source("left", 0, 0, 1, 1), Source("right", 8, 0, 1, 1) };
            var poles = new[] { Pole("m1", 2, 0), Pole(middleId, 4, 0), Pole("m2", 6, 0) };
            var grid = PowerNetworkBuilder.Build(sources, poles, null, new PowerTuning(2, 1));
            Assert.That(grid.Networks.Count, Is.EqualTo(2));
            Assert.That(grid.DeadPoleIds, Is.EqualTo(new[] { middleId }));
        }

        [TestCase(9, "z")]
        [TestCase(10, "b")]
        public void LaterPoleWithSmallerId_WinsOnlyWhenAtLeastAsClose(int loadX, string networkId)
        {
            var sources = new[] { Source("z", 0, 0, 10, 12), Source("b", 32, 0, 10, 12) };
            var grid = Build(sources, new[] { Pole("a", 20, 0) }, new[] { Load("lamp", loadX, 0, 1, 0) });
            Assert.That(grid.Loads[0].NetworkId, Is.EqualTo(networkId));
        }

        [Test]
        public void UnreachableSwitchedOffLoad_RemainsUnlinked()
        {
            var grid = Build(null, null, new[] { OffLoad("lamp", 0, 0, 1, 0) });
            Assert.That(grid.Loads[0].State, Is.EqualTo(PowerLoadState.Unlinked));
        }

        [Test]
        public void SheddingStopsAtLastLoad_WhenDemandRoundsUp()
        {
            // At 2^53, adding three watts rounds up to four in the double-precision total.
            var loads = new[] { Load("first", 0, 0, 9007199254740992f, 0), Load("last", 0, 0, 3, 1) };
            var grid = Build(new[] { Source("s", 0, 0, 0.5f, 1) }, null, loads);
            Assert.That(grid.Networks[0].ShedLoadIds, Is.EqualTo(new[] { "first", "last" }));
            Assert.That(grid.Loads[1].State, Is.EqualTo(PowerLoadState.Shed));
        }

        // The offline mutation project grants its test assembly direct access to these internal rules.
#if NET10_0_OR_GREATER
        [Test]
        public void ZeroHop_IsLiveAtZeroBudget()
        {
            Assert.That(PowerLinkRules.IsLive(0, new PowerTuning(2, 0)), Is.True);
        }

        [Test]
        public void Attachment_IgnoresUnassignedSourcesAndOverBudgetPoles()
        {
            var lamp = new PowerNode("lamp", 0, 0) { SwitchedOn = true };
            var sources = new List<PowerNode> { new PowerNode("s", 0, 0) { RangeMeters = 2 } };
            var poles = new List<PowerNode> { new PowerNode("p", 0, 0) { NetworkIndex = 0 } };
            var drafts = new List<PowerNetworkDraft> { new PowerNetworkDraft("network") };
            PowerLoadRules.AttachAll(new List<PowerNode> { lamp }, sources, poles, new[] { 2 }, new PowerTuning(2, 1), drafts);

            Assert.That(lamp.NetworkIndex, Is.EqualTo(-1));
            Assert.That(drafts[0].LoadIds, Is.Empty);
        }
#endif
    }
}
