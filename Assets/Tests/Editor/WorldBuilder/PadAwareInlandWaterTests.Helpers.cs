#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    /// Shared fixtures for the pad-aware inland-water tests. Split into a companion partial so
    /// <c>PadAwareInlandWaterTests.cs</c> stays inside the project's 500-line limit; being partial,
    /// this is still one NUnit fixture.
    /// </summary>
    public sealed partial class PadAwareInlandWaterTests
    {
        /// <summary>
        /// One straight river across a flat 24x24 field, with a chosen stable id and width. Width drives
        /// whether the resolved bed is sub-cell, which is what the gate-scoping tests vary.
        /// </summary>
        private static HydrologyPlan BuildRiverPlan(ulong stableId, float widthMeters)
        {
            var plan = new HydrologyPlan(24, 24, Cell, Vector2.zero);
            WorldBuilderTestFixtures.FillHydrologyDefaults(plan);

            var points = new[]
            {
                new Vector2(Cell * 3f, Cell * 12f),
                new Vector2(Cell * 12f, Cell * 12f),
                new Vector2(Cell * 21f, Cell * 12f)
            };
            plan.ReplaceWaterFeatures(
                new[]
                {
                    new RiverPolyline
                    {
                        StableId = stableId,
                        RiverSystemStableId = stableId,
                        PointsXZ = points,
                        WidthMeters = new[] { widthMeters, widthMeters, widthMeters },
                        DepthMeters = new[] { 4f, 4f, 4f },
                        FlowAccumulation = 100f
                    }
                },
                null);
            return plan;
        }

        /// <summary>
        /// Marks a band of cells along a Z row as river water at a chosen surface height, so a
        /// feature can resolve a surface above the surrounding terrain.
        /// </summary>
        private static void MarkRiverBand(
            HydrologyPlan plan,
            LandformField field,
            float rowZ,
            float halfDepth,
            float surfaceY)
        {
            for (var z = 0; z < plan.Height; z++)
            {
                for (var x = 0; x < plan.Width; x++)
                {
                    if (Mathf.Abs(field.CellCenterXZ(x, z).y - rowZ) > halfDepth)
                        continue;
                    var index = plan.Index(x, z);
                    plan.WaterClass[index] = WorldWaterClass.River;
                    plan.SurfaceWorldY[index] = surfaceY;
                }
            }
        }

        /// <summary>
        /// Full carve strength keeps cross-section targets exact, so assertions are not fighting the
        /// RiverCarveStrength taper. Shore blend and shoulder are set wide relative to the 32 m
        /// half-width so each band is individually addressable. Meander is disabled: <c>ApplyMeander</c>
        /// is skipped when <c>MeanderMaximumBankWidths &lt;= 0</c>, which keeps the spine straight so
        /// tests can address band distances along a fixed axis instead of the true spline normal.
        /// </summary>
        private static HydrologyProfile CreateProfile(bool followTerrain = true)
        {
            // Built through the canonical fixture so the constants this test does not care about (the algorithm version,
            // the lake minimum depth, the carve tuning asset) are whatever production uses. The old inline version wrote
            // fields by name, three of which have since become constants or computed properties, so it died with a bare
            // NullReferenceException rather than saying which field had gone.
            var profile = WorldBuilderTestFixtures.CreateInlandWaterHydrologyProfile(
                seaLevel: 0f,
                minRiverBedDepthBelowSea: 2f,
                minLakeBedDepthBelowSea: 4f,
                maxRiverLandElevationAboveSeaMeters: 120f,
                carveShoulderWidthMeters: 40f,
                maxRiverDepthMeters: 8f,
                // Full carve strength keeps cross-section targets exact, so the assertions are not fighting the strength
                // taper. These two now live on the carve tuning asset, which is why they are fixture parameters.
                carveStrength: 1f,
                bankFreeboardMeters: 1f,
                edgeBurialMeters: 16f,
                shoreBlendWidthMeters: 12f,
                followTerrain: followTerrain);

            var so = new SerializedObject(profile);
            // Meander is skipped when its bank-width threshold is non-positive, which keeps the spine straight so tests
            // can address band distances along a fixed axis.
            SetIfPresent(so, "meanderMaximumBankWidths", 0f);
            so.ApplyModifiedPropertiesWithoutUndo();
            return profile;
        }

        /// <summary>
        ///     Writes a serialized float when the field still exists.
        /// </summary>
        /// <remarks>
        ///     Tolerant on purpose: this helper exists so a field that has been renamed or turned into a constant does not
        ///     abort the whole fixture. The values it carries are test shaping rather than the thing under test, so a
        ///     missing one changes how strict a test is rather than whether it means anything.
        /// </remarks>
        private static void SetIfPresent(SerializedObject so, string fieldName, float value)
        {
            var property = so.FindProperty(fieldName);
            if (property != null)
                property.floatValue = value;
        }
    }
}
#endif
