// Offline tests for the P1/P3/P4 placement-pin rules: bit-exact float round trip, name lookup,
// unknown-name fall-through, capture-overwrite refusal, door-yaw mismatch and the regenerate gate.
// The linked source is pure C# (no UnityEngine), so this runs on dotnet test.

using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Interiors;

namespace Zombera.HouseTests
{
    [TestFixture]
    public sealed class HousePlacementPinTableTests
    {
        private static HousePlacementPin MakePin(string name, string proxyName, float doorYaw = 180f)
        {
            return new HousePlacementPin
            {
                Name = name,
                ProxyName = proxyName,
                DoorYawDegrees = doorYaw,
                Source = new HousePlacementPinFootprint
                {
                    WidthMeters = 15.108276f,
                    DepthMeters = 13.092045f,
                    CenterOffsetX = 5.947363f,
                    CenterOffsetZ = 4.095022f
                },
                Proxy = new HousePlacementPinFootprint
                {
                    WidthMeters = 15.108276f,
                    DepthMeters = 13.092045f,
                    CenterOffsetX = 5.947363f,
                    CenterOffsetZ = 4.095022f
                }
            };
        }

        private static HousePlacementPinTable Table(params string[] names)
        {
            var table = new HousePlacementPinTable { BaseSha = "test" };
            for (var i = 0; i < names.Length; i++)
                table.Add(MakePin(names[i], names[i] + "_ab12cd34_Proxy", 90f * (i % 4)));
            return table;
        }

        [Test]
        public void Floats_BitPatterns_RoundTripExactly()
        {
            var patterns = new[]
            {
                0, unchecked((int)0x80000000), unchecked((int)0x3F800000),
                unchecked((int)0xBF800000), unchecked((int)0x7F7FFFFF),
                unchecked((int)0x00800000), unchecked((int)0x7FC00000),
                unchecked((int)0x4B189680), unchecked((int)0x4171FB89)
            };

            for (var i = 0; i < patterns.Length; i++)
            {
                var value = BitConverter.Int32BitsToSingle(patterns[i]);
                var hex = HousePlacementPinFloats.ToHex(value);
                var back = HousePlacementPinFloats.FromHex(hex);
                Assert.That(BitConverter.SingleToInt32Bits(back), Is.EqualTo(patterns[i]),
                    "bit pattern 0x" + patterns[i].ToString("X8"));
            }
        }

        [Test]
        public void Floats_Mutation_OfOneHexDigit_ChangesTheValue()
        {
            const float value = 15.108276f;
            var hex = HousePlacementPinFloats.ToHex(value);
            var mutated = hex.Substring(0, hex.Length - 1) + (hex.EndsWith("0") ? "1" : "0");
            var back = HousePlacementPinFloats.FromHex(mutated);
            Assert.That(BitConverter.SingleToInt32Bits(back),
                Is.Not.EqualTo(BitConverter.SingleToInt32Bits(value)),
                "mutation must break the exact round trip");
        }

        [Test]
        public void Json_FormatParse_KeepsEveryFloatBitExact()
        {
            var original = Table("Residential_1_Bedroom_5x4_2");
            var pin = original.Entries[0];
            pin.Source.CenterOffsetZ = BitConverter.Int32BitsToSingle(unchecked((int)0x3DCCCCCD));

            var parsed = HousePlacementPinTable.Parse(original.ToJson());
            var back = parsed.Entries[0];
            Assert.That(HousePlacementPinFloats.ToHex(back.Source.CenterOffsetZ),
                Is.EqualTo(HousePlacementPinFloats.ToHex(pin.Source.CenterOffsetZ)));
            Assert.That(HousePlacementPinFloats.ToHex(back.Proxy.WidthMeters),
                Is.EqualTo(HousePlacementPinFloats.ToHex(pin.Proxy.WidthMeters)));
            Assert.That(back.DoorYawDegrees, Is.EqualTo(pin.DoorYawDegrees));
        }

        [Test]
        public void Lookup_SourceName_FindsEntry_AndProxyNameMapsToSource()
        {
            var table = Table("Residential_1_Bedroom_5x4_2");
            Assert.That(table.TryGet("Residential_1_Bedroom_5x4_2", out var bySource), Is.True);
            Assert.That(bySource.Name, Is.EqualTo("Residential_1_Bedroom_5x4_2"));

            Assert.That(table.TryGetForPrefab(
                "Residential_1_Bedroom_5x4_2_ab12cd34_Proxy", out var byProxy, out var isProxy), Is.True);
            Assert.That(isProxy, Is.True);
            Assert.That(byProxy.Name, Is.EqualTo("Residential_1_Bedroom_5x4_2"));
        }

        [Test]
        public void Lookup_UnknownName_FallsThrough()
        {
            var table = Table("Residential_1_Bedroom_5x4_2");
            Assert.That(table.TryGetForPrefab("Commercial_Shop_4x4", out _, out _), Is.False);
            Assert.That(HousePlacementPinTable.IsModularHouseName("Commercial_Shop_4x4"), Is.True);
            Assert.That(HousePlacementPinTable.IsModularHouseName("Rock_01"), Is.False);
        }

        [Test]
        public void PlacedName_StripsUnityCloneSuffix_AndAProxyStillResolvesToTheProxy()
        {
            Assert.That(HousePlacementPinTable.NormalizePlacedName("Residential_1_Bedroom_5x4_2(Clone)"),
                Is.EqualTo("Residential_1_Bedroom_5x4_2"));
            Assert.That(HousePlacementPinTable.NormalizePlacedName("Residential_1_Bedroom_5x4_2(Clone)(Clone)"),
                Is.EqualTo("Residential_1_Bedroom_5x4_2"));
            Assert.That(HousePlacementPinTable.NormalizePlacedName(" Residental_Spaced(Clone) "),
                Is.EqualTo("Residental_Spaced"));
            Assert.That(HousePlacementPinTable.NormalizePlacedName(null), Is.EqualTo(string.Empty));

            var table = Table("Residential_1_Bedroom_5x4_2");
            Assert.That(table.TryGetForPrefab(
                HousePlacementPinTable.NormalizePlacedName(
                    "Residential_1_Bedroom_5x4_2_ab12cd34_Proxy(Clone)"),
                out var pin, out var isProxy), Is.True);
            Assert.That(isProxy, Is.True);
            Assert.That(pin.Name, Is.EqualTo("Residential_1_Bedroom_5x4_2"));
        }

        [Test]
        public void Capture_RefusesAnExistingTable_UnlessForced()
        {
            Assert.That(HousePlacementPinPolicy.ShouldRefuseCapture(true, false), Is.True);
            Assert.That(HousePlacementPinPolicy.ShouldRefuseCapture(true, true), Is.False);
            Assert.That(HousePlacementPinPolicy.ShouldRefuseCapture(false, false), Is.False);
        }

        [Test]
        public void DoorYaw_Check_FlagsAMovedDoor_AndACceptsAPinnedOne()
        {
            Assert.That(HousePlacementPinPolicy.DoorYawMismatchReason(true, 180f, 180f), Is.Null);
            var moved = HousePlacementPinPolicy.DoorYawMismatchReason(true, 90f, 180f);
            Assert.That(moved, Is.EqualTo("door-yaw-changed anchor=90 pinned=180"));
            var missing = HousePlacementPinPolicy.DoorYawMismatchReason(false, 0f, 180f);
            Assert.That(missing, Is.EqualTo("door-yaw-changed anchor=missing pinned=180"));
        }

        [Test]
        public void Name_Check_FlagsARenamedPrefab()
        {
            Assert.That(HousePlacementPinPolicy.NameMismatchReason("A", "A"), Is.Null);
            Assert.That(HousePlacementPinPolicy.NameMismatchReason("A", "B"),
                Is.EqualTo("name-changed expected=A actual=B"));
        }

        [Test]
        public void Regenerate_MissingPin_Refuses()
        {
            var table = Table("A", "B");
            var expected = new List<string> { "A", "B", "C" };
            Assert.That(HousePlacementPinTable.TryValidateForRegenerate(table, expected, out var error),
                Is.False);
            Assert.That(error, Does.Contain("lacks 1 of 3"));
            Assert.That(error, Does.Contain("C"));
        }

        [Test]
        public void Regenerate_MissingTable_Refuses()
        {
            Assert.That(HousePlacementPinTable.TryValidateForRegenerate(
                null, new List<string> { "A" }, out var error), Is.False);
            Assert.That(error, Is.EqualTo("pin table missing"));
        }

        [Test]
        public void Regenerate_CompleteTable_Passes()
        {
            var table = Table("A", "B");
            Assert.That(HousePlacementPinTable.TryValidateForRegenerate(
                table, new List<string> { "A", "B" }, out var error), Is.True);
            Assert.That(error, Is.Null);
        }
    }

    [TestFixture]
    public sealed class HousePlacementPinBoundsTests
    {
        private const float Width = 15.108276f;
        private const float Depth = 13.092045f;
        private const float CenterX = 5.947363f;
        private const float CenterZ = 4.095022f;

        private static void Compute(
            float m00, float m02, float m03, float m20, float m22, float m23,
            out float minX, out float minZ, out float maxX, out float maxZ)
        {
            Assert.That(HousePlacementPinBoundsXZ.TryCompute(
                Width, Depth, CenterX, CenterZ,
                m00, m02, m03, m20, m22, m23,
                out minX, out minZ, out maxX, out maxZ), Is.True);
        }

        [Test]
        public void Identity_ReturnsThePinnedRect()
        {
            Compute(1f, 0f, 0f, 0f, 1f, 0f, out var minX, out var minZ, out var maxX, out var maxZ);
            Assert.That(minX, Is.EqualTo(CenterX - Width * 0.5f).Within(1e-6f));
            Assert.That(maxX, Is.EqualTo(CenterX + Width * 0.5f).Within(1e-6f));
            Assert.That(minZ, Is.EqualTo(CenterZ - Depth * 0.5f).Within(1e-6f));
            Assert.That(maxZ, Is.EqualTo(CenterZ + Depth * 0.5f).Within(1e-6f));
        }

        [Test]
        public void QuarterTurn_AndScale_TransformTheFourCorners()
        {
            const float posX = 37.25f;
            const float posZ = -19.75f;
            const float scale = 1.15f;
            Compute(0f, scale, posX, -scale, 0f, posZ,
                out var minX, out var minZ, out var maxX, out var maxZ);
            var localMinX = CenterX - Width * 0.5f;
            var localMaxX = CenterX + Width * 0.5f;
            var localMinZ = CenterZ - Depth * 0.5f;
            var localMaxZ = CenterZ + Depth * 0.5f;
            Assert.That(minX, Is.EqualTo(posX + scale * localMinZ).Within(1e-5f));
            Assert.That(maxX, Is.EqualTo(posX + scale * localMaxZ).Within(1e-5f));
            Assert.That(minZ, Is.EqualTo(posZ - scale * localMaxX).Within(1e-5f));
            Assert.That(maxZ, Is.EqualTo(posZ - scale * localMinX).Within(1e-5f));
        }

        [Test]
        public void FlippingTheShearSign_ChangesTheEnvelope()
        {
            Compute(1f, 0.25f, 0f, -0.25f, 1f, 0f,
                out var minXA, out _, out var maxXA, out _);
            Compute(1f, -0.25f, 0f, 0.25f, 1f, 0f,
                out var minXB, out _, out var maxXB, out _);
            Assert.That(minXA, Is.Not.EqualTo(minXB));
            Assert.That(maxXA, Is.Not.EqualTo(maxXB));
        }

        [Test]
        public void NonPositiveFootprint_IsRejected()
        {
            Assert.That(HousePlacementPinBoundsXZ.TryCompute(
                0f, Depth, CenterX, CenterZ, 1f, 0f, 0f, 0f, 1f, 0f,
                out _, out _, out _, out _), Is.False);
        }
    }

    // R1: the batch stop rule is pure, so both paths are proven without UnityEditor or a prefab.
    [TestFixture]
    public sealed class HouseRegenerateStopPolicyTests
    {
        [Test]
        public void RealRun_StopsOnFailureAndOnUnmatched()
        {
            Assert.That(HouseRegenerationPolicy.ShouldStopBatch(false, true), Is.False);
            Assert.That(HouseRegenerationPolicy.ShouldStopBatch(false, false), Is.True);
        }

        [Test]
        public void DryRun_VisitsEveryHouseEvenWhenOneWouldFail()
        {
            Assert.That(HouseRegenerationPolicy.ShouldStopBatch(true, true), Is.False);
            Assert.That(HouseRegenerationPolicy.ShouldStopBatch(true, false), Is.False);
        }
    }

    // B6r: an unchanged source prefab must not be rewritten; the middle case is the must-detect control.
    [TestFixture]
    public sealed class HousePlanBakerSourceWritePolicyTests
    {
        [Test]
        public void IdentityPresent_PlanUnchanged_DoesNotWrite()
        {
            Assert.That(HouseRegenerationPolicy.NeedsSourceWrite(false, false), Is.False,
                "an unchanged source prefab must stay byte-identical");
        }

        [Test]
        public void PlanReferenceDiffers_Writes_MustDetectControl()
        {
            Assert.That(HouseRegenerationPolicy.NeedsSourceWrite(false, true), Is.True,
                "a changed _plan reference must still save the source prefab");
        }

        [Test]
        public void IdentityAdded_Writes()
        {
            Assert.That(HouseRegenerationPolicy.NeedsSourceWrite(true, false), Is.True,
                "a newly added HouseIdentity must be saved");
        }
    }
}
