#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    ///     Signed / zero-centred shoreline displacement. The legacy FBM path could only cut inland
    ///     (mean ≈ +600 m of erosion), so the first two tests below fail on the old algebra by design.
    ///     The inland-bias tests at the bottom cover the authored positive mean that restores the coast
    ///     equilibrium the legacy erosion supplied.
    /// </summary>
    public sealed class WorldMapCoastDisplacementTests
    {
        private const float MapSpanMeters = 12000f;
        private const float RingWidthMeters = 1000f;
        private const float StraightDistanceMeters = 330f;
        private const int SampleStatCount = 2000;

        /// <summary>Allowed residual of the zero-mean octave field over <see cref="SampleStatCount"/> samples.</summary>
        private const float OctaveMeanToleranceMeters = 160f;

        /// <summary>Far enough from the ring that the min-wet-margin floor never binds.</summary>
        private const float UnclampedStraightMeters = 4000f;

        /// <summary>
        ///     Bias defaults to 0 (the shipped value) and the per-edge spread defaults to OFF (1 == 1), so
        ///     the octave/zero-mean tests below exercise the pure signed field; bias and per-edge character
        ///     are exercised explicitly.
        /// </summary>
        private static OceanCoastDisplacement CreateDisplacement(
            float ringWidthMeters = RingWidthMeters,
            float displacementRingFraction = 0.85f,
            float minWetMarginRingFraction = 0.25f,
            float domainWarpRingFraction = 0.5f,
            float legacyNoiseScaleMeters = 3500f,
            float inlandBiasRingFraction = 0f,
            float perEdgeAmplitudeMin = 1f,
            float perEdgeAmplitudeMax = 1f,
            int seed = 0) =>
            new(
                ringWidthMeters,
                displacementRingFraction,
                minWetMarginRingFraction,
                domainWarpRingFraction,
                legacyAmplitudeMeters: 1200f,
                legacyScaleMeters: MapSpanMeters,
                legacyNoiseScaleMeters: legacyNoiseScaleMeters,
                inlandBiasRingFraction: inlandBiasRingFraction,
                perEdgeAmplitudeMin: perEdgeAmplitudeMin,
                perEdgeAmplitudeMax: perEdgeAmplitudeMax,
                seed: seed);

        private static float Warp(
            DeterministicNoise2D noise,
            in OceanCoastDisplacement displacement,
            float alongMeters,
            float straightMeters,
            WorldMapEdgeSide side)
        {
            var origin = -MapSpanMeters * 0.5f;
            var worldX = origin + straightMeters;
            var worldZ = origin + alongMeters;
            return WorldMapBoundaryUtility.WarpOceanEdgeDistance(
                straightMeters, worldX, worldZ, side, noise, in displacement);
        }

        [Test]
        public void SignedDisplacement_MovesDistanceBothWays()
        {
            var noise = new DeterministicNoise2D(4242);
            var displacement = CreateDisplacement();
            var inland = 0;
            var seaward = 0;

            for (var i = 0; i < 117; i++)
            {
                var warped = Warp(noise, in displacement, 200f + i * 100f, StraightDistanceMeters, WorldMapEdgeSide.West);
                if (warped > StraightDistanceMeters + 0.5f)
                    inland++;
                else if (warped < StraightDistanceMeters - 0.5f)
                    seaward++;
            }

            Assert.Greater(inland, 0, "no sample cut inland");
            Assert.Greater(seaward, 0, "no sample pushed seaward — displacement is one-way");
        }

        [Test]
        public void Displacement_IsZeroMean()
        {
            var noise = new DeterministicNoise2D(4242);
            var displacement = CreateDisplacement();
            var sideOffset = WorldMapBoundaryUtility.ResolveSideOffsetMeters(
                WorldMapEdgeSide.West, in displacement);
            var sum = 0f;

            for (var i = 0; i < SampleStatCount; i++)
            {
                var straight = 400f + i * 7f;
                var warped = Warp(noise, in displacement, 300f + i * 13f, straight, WorldMapEdgeSide.West);
                sum += straight - warped - sideOffset;
            }

            var mean = sum / SampleStatCount;
            Assert.Less(Mathf.Abs(mean), OctaveMeanToleranceMeters, "displacement is mean-shifted, not zero-centred");
        }

        [Test]
        public void GeometricEdge_StaysWet()
        {
            var noise = new DeterministicNoise2D(4242);
            var displacement = CreateDisplacement();
            var minWetMargin = RingWidthMeters * 0.25f;
            Assert.Greater(minWetMargin, 0f);

            for (var i = 0; i < 64; i++)
            {
                var warped = Warp(noise, in displacement, i * 190f, 0f, WorldMapEdgeSide.West);
                Assert.GreaterOrEqual(warped, minWetMargin - 0.001f);
            }

            Assert.AreEqual(
                minWetMargin,
                Warp(noise, in displacement, 0f, 0f, WorldMapEdgeSide.West),
                0.001f);
        }

        [Test]
        public void Displacement_IsDeterministic()
        {
            var displacement = CreateDisplacement();
            var first = Warp(new DeterministicNoise2D(4242), in displacement, 2711f, 700f, WorldMapEdgeSide.East);
            var second = Warp(new DeterministicNoise2D(4242), in displacement, 2711f, 700f, WorldMapEdgeSide.East);
            var third = Warp(new DeterministicNoise2D(4242), in displacement, 2711f, 700f, WorldMapEdgeSide.East);

            Assert.AreEqual(first, second, 0f);
            Assert.AreEqual(first, third, 0f);
        }

        [Test]
        public void PerSide_CoastsDecorrelation()
        {
            var noise = new DeterministicNoise2D(4242);
            var displacement = CreateDisplacement();
            var west = Warp(noise, in displacement, 3200f, 700f, WorldMapEdgeSide.West);
            var north = Warp(noise, in displacement, 3200f, 700f, WorldMapEdgeSide.North);

            Assert.AreNotEqual(west, north);
        }

        [Test]
        public void Displacement_ScalesWithRingWidth()
        {
            var narrow = CreateDisplacement(ringWidthMeters: 1000f);
            var wide = CreateDisplacement(ringWidthMeters: 2000f);
            var narrowPeak = WorldMapBoundaryUtility.ResolvePeakDisplacementMeters(in narrow);
            var widePeak = WorldMapBoundaryUtility.ResolvePeakDisplacementMeters(in wide);

            Assert.Greater(narrowPeak, 0f);
            Assert.AreEqual(narrowPeak * 2f, widePeak, 0.001f);

            // Distinct noise instances: the domain-warp lookback scales with the ring width, so the
            // same instance would sample a different noise coordinate and defeat the comparison.
            for (var i = 0; i < 32; i++)
            {
                var along = 250f + i * 310f;
                const float probeStraight = 4000f;
                // Each ring width gets its own noise instance: the domain-warp lookback scales with the
                // ring, so one shared instance would sample a different noise coordinate and defeat the
                // comparison.
                var narrowWarp = Warp(
                    new DeterministicNoise2D(700 + i), in narrow, along, probeStraight, WorldMapEdgeSide.West);
                var wideWarp = Warp(
                    new DeterministicNoise2D(700 + i), in wide, along, probeStraight, WorldMapEdgeSide.West);
                // Only the side offset is warp-invariant, so it must double exactly.
                Assert.AreEqual(
                    WorldMapBoundaryUtility.ResolveSideOffsetMeters(WorldMapEdgeSide.West, in narrow) * 2f,
                    WorldMapBoundaryUtility.ResolveSideOffsetMeters(WorldMapEdgeSide.West, in wide),
                    0.001f);
                Assert.LessOrEqual(
                    Mathf.Abs(probeStraight - narrowWarp),
                    narrowPeak + 0.01f,
                    "narrow displacement exceeded its peak");
                Assert.LessOrEqual(
                    Mathf.Abs(probeStraight - wideWarp),
                    widePeak + 0.01f,
                    "wide displacement exceeded its peak");
            }
        }

        [Test]
        public void LegacyFallback_ReproducesOneWayResult()
        {
            var noise = new DeterministicNoise2D(4242);
            var displacement = CreateDisplacement(displacementRingFraction: 0f);
            const float straight = 400f;
            const float scale = 3500f;
            const float amplitude = 1200f;

            for (var i = 0; i < 48; i++)
            {
                var x = i * 137f;
                var z = i * 91f;
                var macro = noise.Fbm(x / scale, z / scale, 4);
                var detail = noise.Fbm(
                    x / (scale * 0.42f) + 19.1f,
                    z / (scale * 0.42f) - 7.3f,
                    3);
                var expected = Mathf.Max(0f, straight - (macro * 0.62f + detail * 0.38f) * amplitude);
                var actual = WorldMapBoundaryUtility.WarpOceanEdgeDistance(
                    straight,
                    x,
                    z,
                    WorldMapEdgeSide.West,
                    noise,
                    in displacement);

                Assert.AreEqual(expected, actual, 1e-4f);
                Assert.LessOrEqual(actual, straight + 0.001f);
            }

            Assert.AreEqual(
                0f,
                WorldMapBoundaryUtility.WarpOceanEdgeDistance(
                    0f, 0f, 0f, WorldMapEdgeSide.West, noise, in displacement),
                0.001f);
        }

        [Test]
        public void InlandBias_ShiftsMeanByBiasMeters_AndOctavesStayZeroMean()
        {
            var noise = new DeterministicNoise2D(4242);
            var unbiased = CreateDisplacement(inlandBiasRingFraction: 0f);
            var biased = CreateDisplacement(inlandBiasRingFraction: 0.25f);
            var biasMeters = RingWidthMeters * 0.25f;
            var unbiasedSum = 0f;
            var biasedSum = 0f;

            for (var i = 0; i < SampleStatCount; i++)
            {
                var along = 300f + i * 13f;
                unbiasedSum += Displacement(
                    noise, in unbiased, along, WorldMapEdgeSide.West);
                biasedSum += Displacement(
                    noise, in biased, along, WorldMapEdgeSide.West);
            }

            var biasedMean = biasedSum / SampleStatCount;
            var unbiasedMean = unbiasedSum / SampleStatCount;

            // The bias is the only difference between the two bundles on this sample set, so the mean
            // shift it produces is exact — this pins "+0.25 * ringWidth" without sampling noise.
            Assert.AreEqual(biasMeters, biasedMean - unbiasedMean, 0.01f, "inland bias not preserved");
            // The octave residual is unchanged by the bias, i.e. the signed field is still zero-mean.
            Assert.Less(
                Mathf.Abs(unbiasedMean),
                OctaveMeanToleranceMeters,
                "octave field is mean-shifted");
            Assert.AreEqual(
                biasMeters,
                biasedMean,
                OctaveMeanToleranceMeters,
                "biased mean is not the authored bias plus a zero-mean octave field");
        }

        [Test]
        public void InlandBias_KeepsDisplacementSigned()
        {
            var noise = new DeterministicNoise2D(4242);
            var displacement = CreateDisplacement(inlandBiasRingFraction: 0.25f);
            var biasMeters = RingWidthMeters * 0.25f;
            var belowBias = 0;
            var aboveBias = 0;

            for (var i = 0; i < 512; i++)
            {
                var delta = Displacement(
                    noise, in displacement, 200f + i * 100f, WorldMapEdgeSide.West);
                // Signed part of the displacement: positive = extra inland, negative = seaward.
                var signed = delta - biasMeters;
                if (signed < -0.5f)
                    belowBias++;
                else if (signed > 0.5f)
                    aboveBias++;
            }

            Assert.Greater(
                belowBias,
                0,
                "no sample displaced seaward of the bias — the coast was flattened to one-way inland");
            Assert.Greater(aboveBias, 0, "no sample cut inland of the bias — bays were lost");
        }

        [Test]
        public void ZeroInlandBias_ReproducesPreviousZeroMeanBehaviour()
        {
            var noise = new DeterministicNoise2D(4242);
            var displacement = CreateDisplacement(inlandBiasRingFraction: 0f);

            Assert.AreEqual(
                0f,
                WorldMapBoundaryUtility.ResolveInlandBiasMeters(in displacement),
                1e-4f);
            // Pre-bias peak: ringWidth * displacementFraction * (octaveWeights + sideOffsetPeak). The octave
            // weights sum to 1 by construction, and the per-edge spread is off (min == max == 1) here.
            Assert.AreEqual(
                RingWidthMeters * 0.85f * 1.08f,
                WorldMapBoundaryUtility.ResolvePeakDisplacementMeters(in displacement),
                0.01f,
                "zero bias changed the signed peak, so previous behaviour was not reproduced");

            var sum = 0f;
            for (var i = 0; i < SampleStatCount; i++)
            {
                sum += Displacement(noise, in displacement, 300f + i * 13f, WorldMapEdgeSide.West);
            }

            Assert.Less(
                Mathf.Abs(sum / SampleStatCount),
                OctaveMeanToleranceMeters,
                "zero bias is not zero-mean");
        }

        [Test]
        public void LandformProfile_ResolvesAuthoredInlandBiasAndPerEdgeBounds()
        {
            var profile = ScriptableObject.CreateInstance<LandformProfile>();
            try
            {
                // The authored lever is retained but not driving behaviour: the shipped default is 0, and
                // land area / ocean share are observations rather than targets.
                Assert.AreEqual(0f, profile.OceanCoastInlandBiasRingFraction, 1e-4f);

                var displacement = OceanCoastDisplacement.Resolve(
                    profile, RingWidthMeters, MapSpanMeters);
                Assert.AreEqual(0f, displacement.InlandBiasRingFraction, 1e-4f);
                Assert.AreEqual(
                    0f,
                    WorldMapBoundaryUtility.ResolveInlandBiasMeters(in displacement),
                    1e-4f);
                Assert.AreEqual(0.55f, displacement.PerEdgeAmplitudeMin, 1e-4f);
                Assert.AreEqual(1.45f, displacement.PerEdgeAmplitudeMax, 1e-4f);
                Assert.AreEqual(0.5f, displacement.DomainWarpRingFraction, 1e-4f);
            }
            finally
            {
                Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void PerEdgeAmplitude_GivesTheFourCoastsDifferentCharacter()
        {
            var displacement = CreateDisplacement(
                perEdgeAmplitudeMin: 0.55f, perEdgeAmplitudeMax: 1.45f, seed: 12345);
            var west = WorldMapBoundaryUtility.ResolvePerEdgeAmplitude(WorldMapEdgeSide.West, in displacement);
            var east = WorldMapBoundaryUtility.ResolvePerEdgeAmplitude(WorldMapEdgeSide.East, in displacement);
            var south = WorldMapBoundaryUtility.ResolvePerEdgeAmplitude(WorldMapEdgeSide.South, in displacement);
            var north = WorldMapBoundaryUtility.ResolvePerEdgeAmplitude(WorldMapEdgeSide.North, in displacement);

            foreach (var amplitude in new[] { west, east, south, north })
            {
                Assert.GreaterOrEqual(amplitude, 0.55f - 1e-4f, "edge amplitude below the authored minimum");
                Assert.LessOrEqual(amplitude, 1.45f + 1e-4f, "edge amplitude above the authored maximum");
            }

            var distinct = new HashSet<float> { west, east, south, north };
            Assert.GreaterOrEqual(
                distinct.Count,
                3,
                "the four ocean edges do not read as different coasts — per-edge character is not applied");
        }

        [Test]
        public void PerEdgeAmplitude_IsReproducedByTheSeed_AndVariesBetweenSeeds()
        {
            const float low = 0.55f;
            const float high = 1.45f;
            var first = CreateDisplacement(perEdgeAmplitudeMin: low, perEdgeAmplitudeMax: high, seed: 4242);
            var again = CreateDisplacement(perEdgeAmplitudeMin: low, perEdgeAmplitudeMax: high, seed: 4242);
            var other = CreateDisplacement(perEdgeAmplitudeMin: low, perEdgeAmplitudeMax: high, seed: 777);

            var sameSeedMatches = true;
            var differsSomewhere = false;
            foreach (var side in new[]
                     {
                         WorldMapEdgeSide.West, WorldMapEdgeSide.East,
                         WorldMapEdgeSide.South, WorldMapEdgeSide.North
                     })
            {
                var a = WorldMapBoundaryUtility.ResolvePerEdgeAmplitude(side, in first);
                var b = WorldMapBoundaryUtility.ResolvePerEdgeAmplitude(side, in again);
                var c = WorldMapBoundaryUtility.ResolvePerEdgeAmplitude(side, in other);
                sameSeedMatches &= Mathf.Abs(a - b) < 1e-5f;
                differsSomewhere |= Mathf.Abs(a - c) > 1e-3f;
            }

            Assert.IsTrue(sameSeedMatches, "the same seed did not reproduce the same per-edge character");
            Assert.IsTrue(differsSomewhere, "a different seed produced identical per-edge character");
        }

        [Test]
        public void PerEdgeAmplitude_EqualBoundsDisableTheSpread()
        {
            var displacement = CreateDisplacement(
                perEdgeAmplitudeMin: 1f, perEdgeAmplitudeMax: 1f, seed: 12345);

            foreach (var side in new[]
                     {
                         WorldMapEdgeSide.West, WorldMapEdgeSide.East,
                         WorldMapEdgeSide.South, WorldMapEdgeSide.North
                     })
            {
                Assert.AreEqual(
                    1f,
                    WorldMapBoundaryUtility.ResolvePerEdgeAmplitude(side, in displacement),
                    1e-5f,
                    "equal per-edge bounds must switch the spread off");
            }
        }

        /// <summary>Total displacement (meters) applied to the straight edge distance, side offset removed.</summary>
        private static float Displacement(
            DeterministicNoise2D noise,
            in OceanCoastDisplacement displacement,
            float alongMeters,
            WorldMapEdgeSide side)
        {
            var warped = Warp(noise, in displacement, alongMeters, UnclampedStraightMeters, side);
            return UnclampedStraightMeters - warped -
                   WorldMapBoundaryUtility.ResolveSideOffsetMeters(side, in displacement);
        }
    }
}
#endif
