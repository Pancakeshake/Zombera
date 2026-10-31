using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.LogicTests.InventoryCraft
{
    /// <summary>
    ///     <c>CapacityUsage</c> is the one place that asks a capacity the right question for its own
    ///     axis: weight for a weight bag, volume for a volume bag, both for a composite, and the plain
    ///     interface for anything else. The boundary is inclusive at the limit.
    /// </summary>
    [TestFixture]
    public sealed class CapacityUsageTests
    {
        private static ItemDef Def(float weightKg, float volumeL, params string[] tags)
        {
            return Support.CoreDef("thing", weightKg: weightKg, volumeL: volumeL, tags: tags);
        }

        [Test]
        public void SetUsed_OnAWeightBag_RecordsOnlyTheWeight()
        {
            var weight = new WeightCapacity(() => 50f);

            CapacityUsage.SetUsed(weight, 12.5f, 99f);

            Assert.That(weight.UsedWeightKg, Is.EqualTo(12.5f));
            Assert.That(weight.UsedVolumeL, Is.EqualTo(0f), "a weight bag has no volume axis");
        }

        [Test]
        public void SetUsed_OnAVolumeBag_RecordsOnlyTheVolume()
        {
            var volume = new VolumeCapacity(100f, null);

            CapacityUsage.SetUsed(volume, 12.5f, 40f);

            Assert.That(volume.UsedVolumeL, Is.EqualTo(40f));
            Assert.That(volume.UsedWeightKg, Is.EqualTo(0f), "a volume bag has no weight axis");
        }

        [Test]
        public void SetUsed_OnAComposite_RecordsBothAxesAndPushesThemToBothChildren()
        {
            var weight = new WeightCapacity(() => 50f);
            var volume = new VolumeCapacity(100f, null);
            var composite = new CompositeCapacity(weight, volume);

            CapacityUsage.SetUsed(composite, 12.5f, 40f);

            Assert.That(composite.UsedWeightKg, Is.EqualTo(12.5f));
            Assert.That(composite.UsedVolumeL, Is.EqualTo(40f));
            Assert.That(weight.UsedWeightKg, Is.EqualTo(12.5f), "the weight child learns the new weight");
            Assert.That(volume.UsedVolumeL, Is.EqualTo(40f), "the volume child learns the new volume");
        }

        [Test]
        public void SetUsed_OnAnUnknownCapacity_IsHarmless()
        {
            var custom = new TrackingCapacity { Verdict = true };

            Assert.DoesNotThrow(() => CapacityUsage.SetUsed(custom, 1f, 2f));
        }

        [Test]
        public void Accepts_OnAWeightBag_IgnoresTheVolumeAxis()
        {
            var weight = new WeightCapacity(() => 50f);
            // 2 kg but 1000 L: only the weight axis is consulted, so this still fits.
            Assert.That(CapacityUsage.Accepts(weight, Def(2f, 1000f), 5, out var reason), Is.True);
            Assert.That(reason, Is.Null);
        }

        [Test]
        public void Accepts_OnAWeightBag_AllowsTheExactLimitAndRejectsOneMore()
        {
            var weight = new WeightCapacity(() => 10f);
            var def = Def(2f, 0f);

            Assert.That(CapacityUsage.Accepts(weight, def, 5, out _), Is.True, "5 x 2 kg is exactly 10 kg");
            Assert.That(CapacityUsage.Accepts(weight, def, 6, out var reason), Is.False);
            Assert.That(reason, Is.Not.Null, "a rejection explains itself");
        }

        [Test]
        public void Accepts_OnAWeightBag_UsesTheAlreadyUsedWeight()
        {
            var weight = new WeightCapacity(() => 10f);
            var def = Def(3f, 0f);
            CapacityUsage.SetUsed(weight, 4f, 0f);

            Assert.That(CapacityUsage.Accepts(weight, def, 2, out _), Is.True, "4 kg used + 6 kg = the 10 kg limit");
            Assert.That(CapacityUsage.Accepts(weight, def, 3, out _), Is.False);
        }

        [Test]
        public void Accepts_OnAVolumeBag_IgnoresTheWeightAxisAndHonoursTheUnitVolume()
        {
            var volume = new VolumeCapacity(10f, null);
            var def = Def(100f, 2f);

            Assert.That(CapacityUsage.Accepts(volume, def, 5, out _), Is.True, "5 x 2 L is exactly 10 L");
            Assert.That(CapacityUsage.Accepts(volume, def, 6, out _), Is.False);
        }

        [Test]
        public void Accepts_OnAVolumeBag_RejectsAnItemOutsideTheFilterTags()
        {
            var bulkOnly = new VolumeCapacity(1000f, new[] { "bulk" });

            Assert.That(CapacityUsage.Accepts(bulkOnly, Def(1f, 1f, "bulk"), 1, out _), Is.True);
            Assert.That(CapacityUsage.Accepts(bulkOnly, Def(1f, 1f), 1, out _), Is.False);
        }

        [Test]
        public void Accepts_OnAComposite_RequiresBothAxes()
        {
            var composite = new CompositeCapacity(
                new WeightCapacity(() => 100f),
                new VolumeCapacity(10f, null));
            var def = Def(2f, 6f);

            Assert.That(CapacityUsage.Accepts(composite, def, 1, out _), Is.True);
            Assert.That(CapacityUsage.Accepts(composite, def, 2, out _), Is.False,
                "two units need 12 L, past the 10 L limit, even though the weight is fine");
        }

        [Test]
        public void Accepts_OnAnUnknownCapacity_DelegatesWithNoPriorQuantity()
        {
            var custom = new TrackingCapacity { Verdict = false, RejectReason = "nope" };

            Assert.That(CapacityUsage.Accepts(custom, Def(1f, 1f), 3, out var reason), Is.False);
            Assert.That(custom.LastCurrentQuantity, Is.EqualTo(0),
                "a plain capacity has no running total to offer, so it is asked about zero prior units");
            Assert.That(custom.LastQuantity, Is.EqualTo(3));
            Assert.That(reason, Is.EqualTo("nope"));
        }

        [Test]
        public void MaxWeightKg_ReadsTheWeightAxisOrInfinity()
        {
            Assert.That(CapacityUsage.MaxWeightKg(new WeightCapacity(() => 7f)), Is.EqualTo(7f));
            Assert.That(CapacityUsage.MaxWeightKg(new VolumeCapacity(100f, null)), Is.EqualTo(float.PositiveInfinity));

            var composite = new CompositeCapacity(new WeightCapacity(() => 7f), new VolumeCapacity(100f, null));
            Assert.That(CapacityUsage.MaxWeightKg(composite), Is.EqualTo(7f));

            var twoWeights = new CompositeCapacity(new WeightCapacity(() => 7f), new WeightCapacity(() => 4f));
            Assert.That(CapacityUsage.MaxWeightKg(twoWeights), Is.EqualTo(4f),
                "a composite is bounded by its tightest axis");

            Assert.That(CapacityUsage.MaxWeightKg(new TrackingCapacity()), Is.EqualTo(float.PositiveInfinity));
        }

        [Test]
        public void MaxVolumeL_ReadsTheVolumeAxisOrInfinity()
        {
            Assert.That(CapacityUsage.MaxVolumeL(new VolumeCapacity(70f, null)), Is.EqualTo(70f));
            Assert.That(CapacityUsage.MaxVolumeL(new WeightCapacity(() => 7f)), Is.EqualTo(float.PositiveInfinity));

            var composite = new CompositeCapacity(new WeightCapacity(() => 7f), new VolumeCapacity(70f, null));
            Assert.That(CapacityUsage.MaxVolumeL(composite), Is.EqualTo(70f));

            var twoVolumes = new CompositeCapacity(new VolumeCapacity(70f, null), new VolumeCapacity(40f, null));
            Assert.That(CapacityUsage.MaxVolumeL(twoVolumes), Is.EqualTo(40f));

            Assert.That(CapacityUsage.MaxVolumeL(new TrackingCapacity()), Is.EqualTo(float.PositiveInfinity));
        }

        /// <summary>A capacity with no dedicated axis, to exercise the plain-interface fallbacks.</summary>
        private sealed class TrackingCapacity : IStoreCapacity
        {
            public bool Verdict = true;
            public string RejectReason;
            public int LastQuantity = -1;
            public int LastCurrentQuantity = -1;

            public float UsedWeightKg { get { return 0f; } }
            public float UsedVolumeL { get { return 0f; } }

            public bool CanAccept(ItemDef def, int quantity, int currentQuantity, out string reason)
            {
                LastQuantity = quantity;
                LastCurrentQuantity = currentQuantity;
                reason = Verdict ? null : RejectReason;
                return Verdict;
            }
        }
    }
}
