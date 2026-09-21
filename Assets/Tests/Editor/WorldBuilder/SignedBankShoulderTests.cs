#if UNITY_EDITOR
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    /// The signed, slope-limited dry bank shoulder - the contract that makes a carved channel blend into the
    /// terrain instead of standing a wall or a ramp edge against it.
    /// </summary>
    /// <remarks>
    ///     WHAT THESE PIN, and why each one exists:
    ///     <list type="bullet">
    ///     <item>ground ABOVE the bank crest inside the shoulder is cut DOWN onto the ramp, which
    ///     <c>Mathf.Max</c> could never do - that was the vertical rib running along every carved river;</item>
    ///     <item>the outer leg lands exactly on the untouched terrain at <c>BankRadius</c>, so the shoulder
    ///     introduces no step of its own and nothing beyond it moves;</item>
    ///     <item>the deformation is measured against the IMMUTABLE pre-carve ground, so carving twice cannot walk
    ///     a shoulder further down each time;</item>
    ///     <item>the slope-aware resolver widens the shoulder on ground that falls away, and reports - rather than
    ///     silently exceeding - the ceiling it cannot get under.</item>
    ///     </list>
    /// </remarks>
    public sealed class SignedBankShoulderTests
    {
        /// <summary>
        ///     Large enough that the carve's WHOLE shoulder - which the slope resolver can widen to the 96 m
        ///     ceiling, plus the corridor's 16 m half-width - leaves untouched ground inside the grid.
        /// </summary>
        private const int Size = 14;
        private const float Cell = 16f;
        private const float LandY = 30f;
        private const float SurfaceY = 20f;
        private const float CorridorZ = 120f;
        private const float HalfWidthMeters = 16f;

        /// <summary>Far enough to hold the carve's whole shoulder plus untouched ground beyond it.</summary>
        private const float FlankY = 30f;

        [Test]
        public void Carve_GroundAboveTheCrestInside_IsLoweredOntoTheShoulderRamp()
        {
            var profile = WorldBuilderTestFixtures.CreateInlandWaterHydrologyProfile(
                followTerrain: false, bankFreeboardMeters: 1f, carveShoulderWidthMeters: 36f);
            try
            {
                var field = WorldBuilderTestFixtures.CreateFlatLandforms(Size, Size, Cell, LandY);
                var plan = BuildCorridorPlan(profile, field, out var feature, out var options);

                // The ground BEFORE the carve, so the shoulder can be judged as a deformation of it.
                var before = (float[])field.WorldHeights.Clone();
                HydrologyCarver.Carve(
                    field, plan, profile, exclusionMask: null, oceanMask: null, options, before);

                var crest = SurfaceY + InlandWaterFootprintPlan.ResolveBankFreeboard(feature.Points[0], profile);
                var concealed = ResolveConcealedRadius(feature, profile);
                var bank = InlandWaterFootprintPlan.ResolveBankRadius(feature.Points[0], profile);

                var start = feature.Points[0].CenterXZ;
                var end = feature.Points[feature.Points.Count - 1].CenterXZ;
                var loweredInBand = 0;
                var untouchedBeyond = 0;

                for (var z = 0; z < field.Height; z++)
                {
                    for (var x = 0; x < field.Width; x++)
                    {
                        var centre = field.CellCenterXZ(x, z);
                        var distance = DistanceToSegment(centre, start, end);
                        var index = field.Index(x, z);

                        if (distance > bank + Cell)
                        {
                            // OUTSIDE THE SHOULDER THE TERRAIN IS BIT-IDENTICAL. This is the whole claim of a
                            // tapered outer leg, and it is what keeps the carve from flattening the countryside.
                            Assert.AreEqual(
                                before[index], field.WorldHeights[index], 0.0001f,
                                $"Cell ({x},{z}) {distance:F1}m out is beyond BankRadius {bank:F1} and moved.");
                            untouchedBeyond++;
                            continue;
                        }

                        if (distance <= concealed || distance > bank)
                            continue;

                        // INSIDE THE BAND the cross-section has an opinion, and on a flat 30 m field with a 21 m
                        // crest that opinion is LOWER - so any cell still at the pre-carve height is a cell the
                        // old one-way raise refused to cut.
                        if (field.WorldHeights[index] < LandY - 0.25f)
                            loweredInBand++;
                        Assert.LessOrEqual(
                            field.WorldHeights[index], LandY + 0.001f,
                            $"Cell ({x},{z}) in the bank band was RAISED above the ground it started on.");

                        // And it never cuts below the crest: the ramp is a blend between the crest and the
                        // terrain, so it is bounded by them.
                        Assert.GreaterOrEqual(
                            field.WorldHeights[index], crest - 0.25f,
                            $"Cell ({x},{z}) in the bank band was cut below the bank crest.");
                    }
                }

                Assert.Greater(loweredInBand, 0,
                    "The signed shoulder must lower ground standing above the crest. A one-way raise lowers none.");
                Assert.Greater(untouchedBeyond, 0, "The fixture must contain ground beyond the shoulder.");
            }
            finally
            {
                Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void Carve_OutsideLanding_IsExactlyThePreCarveGround()
        {
            var profile = WorldBuilderTestFixtures.CreateInlandWaterHydrologyProfile(
                followTerrain: false, bankFreeboardMeters: 1f, carveShoulderWidthMeters: 36f);
            try
            {
                // A field that is NOT flat, so "lands on the terrain" is a real claim rather than a tautology.
                var field = WorldBuilderTestFixtures.CreateFlatLandforms(Size, Size, Cell, LandY);
                AddRidge(field, ridgeHeight: LandY + 22f);

                var plan = BuildCorridorPlan(profile, field, out var feature, out var options);
                var before = (float[])field.WorldHeights.Clone();
                HydrologyCarver.Carve(
                    field, plan, profile, exclusionMask: null, oceanMask: null, options, before);

                var bank = InlandWaterFootprintPlan.ResolveBankRadius(feature.Points[0], profile);
                var start = feature.Points[0].CenterXZ;
                var end = feature.Points[feature.Points.Count - 1].CenterXZ;
                var moved = 0;
                for (var z = 0; z < field.Height; z++)
                {
                    for (var x = 0; x < field.Width; x++)
                    {
                        var distance = DistanceToSegment(field.CellCenterXZ(x, z), start, end);
                        if (distance <= bank + Cell * 2f)
                            continue;
                        var index = field.Index(x, z);
                        if (Mathf.Abs(field.WorldHeights[index] - before[index]) > 0.0001f)
                            moved++;
                    }
                }

                Assert.AreEqual(0, moved,
                    "Every cell beyond the shoulder plus its kernel margin must be bit-identical to the input.");
            }
            finally
            {
                Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void Carve_TwiceAgainstTheSameBaseline_ProducesTheSameField()
        {
            var profile = WorldBuilderTestFixtures.CreateInlandWaterHydrologyProfile(
                followTerrain: false, bankFreeboardMeters: 1f, carveShoulderWidthMeters: 36f);
            try
            {
                var field = WorldBuilderTestFixtures.CreateFlatLandforms(Size, Size, Cell, LandY);
                AddRidge(field, ridgeHeight: LandY + 18f);
                var before = (float[])field.WorldHeights.Clone();

                // ONE plan, carved twice. Rebuilding the footprint between the two would re-derive every
                // control's level from the ground the FIRST carve left - a different plan, not a repeat.
                var plan = BuildCorridorPlan(profile, field, out _, out var options);
                HydrologyCarver.Carve(
                    field, plan, profile, exclusionMask: null, oceanMask: null, options, before);
                var once = (float[])field.WorldHeights.Clone();

                var restored = (float[])before.Clone();
                System.Array.Copy(restored, field.WorldHeights, restored.Length);
                HydrologyCarver.Carve(
                    field, plan, profile, exclusionMask: null, oceanMask: null, options, restored);

                for (var i = 0; i < once.Length; i++)
                {
                    Assert.AreEqual(once[i], field.WorldHeights[i], 0.01f,
                        $"Cell {i} differs between two identical carves of the same baseline. The bank leg is " +
                        "not a deformation of an immutable datum, so it ratchets on every pass.");
                }
            }
            finally
            {
                Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void SlopeAwareShoulder_SteepFall_WidensAboveTheFloor()
        {
            var profile = WorldBuilderTestFixtures.CreateInlandWaterHydrologyProfile(
                bankFreeboardMeters: 1f, carveShoulderWidthMeters: 32f, maxBankShoulderMeters: 96f);
            try
            {
                var field = WorldBuilderTestFixtures.CreateFlatLandforms(Size, Size, Cell, LandY);
                // A flank that falls away hard on both sides of the corridor.
                AddCrossSlope(field, CorridorZ);

                var plan = BuildCorridorPlan(profile, field, out var feature, out _, out var footprint);
                var fit = footprint.ShoulderFit;

                Assert.Greater(fit.Controls, 0, "The shoulder pass must have run over the fixture's controls.");
                Assert.Greater(fit.Widened, 0,
                    "A control whose flank falls away needs a wider shoulder than the 32 m floor.");
                Assert.Greater(fit.WidestMeters, 32f, "The widest resolved shoulder must exceed the floor.");
                Assert.LessOrEqual(fit.WidestMeters, 96.01f, "No shoulder may exceed the tuning ceiling.");

                for (var i = 0; i < feature.Points.Count; i++)
                    Assert.GreaterOrEqual(feature.Points[i].BankShoulderMeters, 32f,
                        "Widening may never narrow a shoulder below the authored floor.");
            }
            finally
            {
                Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void SlopeAwareShoulder_FlatGround_StaysAtTheFloor()
        {
            var profile = WorldBuilderTestFixtures.CreateInlandWaterHydrologyProfile(
                bankFreeboardMeters: 1f, carveShoulderWidthMeters: 32f);
            try
            {
                // Flat ground and a water surface well below it: the shoulder only has to carry the bank crest
                // down to the ground beside it, which is 1 m of freeboard.
                var field = WorldBuilderTestFixtures.CreateFlatLandforms(Size, Size, Cell, LandY);
                var plan = BuildCorridorPlan(profile, field, out var feature, out _);

                for (var i = 0; i < feature.Points.Count; i++)
                {
                    Assert.LessOrEqual(
                        feature.Points[i].BankShoulderMeters, 33f,
                        "Flat ground must not widen the shoulder: widening is for the terrain it has to merge into.");
                }
            }
            finally
            {
                Object.DestroyImmediate(profile);
            }
        }

        private static HydrologyPlan BuildCorridorPlan(
            HydrologyProfile profile,
            LandformField field,
            out InlandWaterFootprintPlan.Feature feature,
            out InlandWaterFootprintOptions options,
            out InlandWaterFootprintPlan footprint)
        {
            var river = CreateCorridorRiver(91, new Vector2(24f, CorridorZ), new Vector2(152f, CorridorZ), 5);
            var plan = WorldBuilderTestFixtures.CreateWaterPlan(Size, Size, Cell, new[] { river });
            MarkCorridorCells(plan);
            options = new InlandWaterFootprintOptions(0f, 8f, 64f, 8f, 0.25f, 0.25f, 0.5f, 32f, 2);
            // The FOOTPRINT is what the shoulder pass writes to, so it must be built before it can be read.
            footprint = plan.EnsureFootprintPlan(profile, options, field);
            Assert.IsTrue(footprint.TryGetFeature(river.StableId, out feature));
            return plan;
        }

        private static HydrologyPlan BuildCorridorPlan(
            HydrologyProfile profile,
            LandformField field,
            out InlandWaterFootprintPlan.Feature feature,
            out InlandWaterFootprintOptions options) =>
            BuildCorridorPlan(profile, field, out feature, out options, out _);

        private static float ResolveConcealedRadius(
            InlandWaterFootprintPlan.Feature feature, HydrologyProfile profile)
        {
            var point = feature.Points[0];
            var shoreline = InlandWaterFootprintPlan.ResolveShorelineHalfWidth(point, profile);
            return shoreline + InlandWaterFootprintPlan.ResolveConcealedEdge(point, profile);
        }

        private static RiverPolyline CreateCorridorRiver(
            ulong stableId, Vector2 from, Vector2 to, int pointCount)
        {
            var points = new Vector2[pointCount];
            var widths = new float[pointCount];
            var depths = new float[pointCount];
            for (var i = 0; i < pointCount; i++)
            {
                points[i] = Vector2.Lerp(from, to, i / (float)(pointCount - 1));
                widths[i] = HalfWidthMeters * 2f;
                depths[i] = 2f;
            }

            var river = WorldBuilderTestFixtures.CreateRiver(stableId, points, widths, depths);
            river.HasOceanMouth = false;
            return river;
        }

        private static void MarkCorridorCells(HydrologyPlan plan)
        {
            var z = Mathf.FloorToInt(CorridorZ / plan.CellSizeMeters);
            for (var x = 0; x < plan.Width; x++)
                WorldBuilderTestFixtures.MarkWetCell(plan, x, z, SurfaceY);
        }

        /// <summary>A raised bar across the middle of the corridor, standing well above the bank crest.</summary>
        private static void AddRidge(LandformField field, float ridgeHeight)
        {
            for (var z = 0; z < field.Height; z++)
            {
                for (var x = 0; x < field.Width; x++)
                {
                    var centre = field.CellCenterXZ(x, z);
                    if (Mathf.Abs(centre.y - CorridorZ) > Cell * 1.5f)
                        continue;
                    field.WorldHeights[field.Index(x, z)] = ridgeHeight;
                }
            }
        }

        /// <summary>Ground that falls away from the corridor on both sides, so the shoulder has to reach out.</summary>
        private static void AddCrossSlope(LandformField field, float corridorZ)
        {
            for (var z = 0; z < field.Height; z++)
            {
                for (var x = 0; x < field.Width; x++)
                {
                    var centre = field.CellCenterXZ(x, z);
                    var drop = Mathf.Abs(centre.y - corridorZ) * 0.6f;
                    field.WorldHeights[field.Index(x, z)] = FlankY - drop;
                }
            }
        }

        private static float DistanceToSegment(Vector2 point, Vector2 start, Vector2 end)
        {
            var span = end - start;
            var lengthSq = span.sqrMagnitude;
            if (lengthSq <= 1e-6f)
                return Vector2.Distance(point, start);
            var t = Mathf.Clamp01(Vector2.Dot(point - start, span) / lengthSq);
            return Vector2.Distance(point, start + span * t);
        }
    }
}
#endif
