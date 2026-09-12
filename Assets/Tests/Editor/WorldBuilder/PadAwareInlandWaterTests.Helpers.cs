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
        private static HydrologyProfile CreateProfile()
        {
            var profile = ScriptableObject.CreateInstance<HydrologyProfile>();
            var so = new SerializedObject(profile);
            so.FindProperty("seaLevelWorldY").floatValue = 0f;
            so.FindProperty("minRiverBedDepthBelowSea").floatValue = 2f;
            so.FindProperty("minLakeBedDepthBelowSea").floatValue = 4f;
            so.FindProperty("maxRiverLandElevationAboveSeaMeters").floatValue = 120f;
            so.FindProperty("shoreBlendWidthMeters").floatValue = 12f;
            so.FindProperty("carveShoulderWidthMeters").floatValue = 40f;
            so.FindProperty("riverCarveStrength").floatValue = 1f;
            so.FindProperty("meanderMaximumBankWidths").floatValue = 0f;
            so.FindProperty("maxRiverDepthMeters").floatValue = 8f;
            so.FindProperty("lakeMinimumDepthMeters").floatValue = 2f;
            so.FindProperty("inlandWaterEdgeBurialMeters").floatValue = 16f;
            so.FindProperty("inlandWaterBankFreeboardMeters").floatValue = 1f;
            so.ApplyModifiedPropertiesWithoutUndo();
            return profile;
        }
    }
}
#endif
