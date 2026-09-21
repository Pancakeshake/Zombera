#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>Shared EditMode fixtures for WorldBuilder coastal / biome tests.</summary>
    internal static class WorldBuilderTestFixtures
    {
        public static WorldBiomePalette CreatePalette()
        {
            var palette = ScriptableObject.CreateInstance<WorldBiomePalette>();
            palette.ApplyProgrammaticDefaults();
            return palette;
        }

        public static LandformProfile CreateLandformProfile(
            float edgeDepth,
            float beachWidth = 180f,
            float barrierPeak = 220f,
            float offshore = 110f,
            float shelf = 70f)
        {
            var profile = ScriptableObject.CreateInstance<LandformProfile>();
            var so = new SerializedObject(profile);
            so.FindProperty("edgeBarrierDepthMeters").floatValue = edgeDepth;
            so.FindProperty("edgeBarrierPeakMeters").floatValue = barrierPeak;
            so.FindProperty("edgeBarrierFalloffMeters").floatValue = 200f;
            so.FindProperty("oceanBeachWidthMeters").floatValue = beachWidth;
            so.FindProperty("oceanOffshoreWidthMeters").floatValue = offshore;
            so.FindProperty("oceanShoreShelfWidthMeters").floatValue = shelf;
            so.FindProperty("forceOceanOnAllEdges").boolValue = true;
            // interiorMountainPaintMinMask moved to TerrainPaintProfile (paint ownership). Its C# default is
            // already 0.55f, which is the value this fixture used to write, so the assignment is dropped
            // rather than retargeted. Writing a removed name here made FindProperty return null and NRE'd
            // every test that used this fixture.
            so.ApplyModifiedPropertiesWithoutUndo();
            return profile;
        }

        /// <summary>Mirrors LandformProfile.asset coastal / barrier values used in production.</summary>
        public static LandformProfile CreateAssetLikeLandformProfile() =>
            CreateLandformProfile(
                edgeDepth: 1100f,
                beachWidth: 90f,
                barrierPeak: 540f,
                offshore: 110f,
                shelf: 70f);

        public static LandformField CreateFlatLandforms(
            int width,
            int height,
            float cellSize,
            float heightMeters,
            Vector2? origin = null)
        {
            var field = new LandformField(width, height, cellSize, origin ?? Vector2.zero);
            for (var i = 0; i < field.WorldHeights.Length; i++)
                field.WorldHeights[i] = heightMeters;
            return field;
        }

        public static BiomeField CreateMinimalBiomeField(int width, int height)
        {
            var biome = new BiomeField(
                width,
                height,
                new[] { "Ocean", "Shore", "Plains" });
            for (var i = 0; i < width * height; i++)
            {
                biome.DominantBiomeIndex[i] = 2;
                biome.Weights[biome.WeightIndex(i, 0)] = 0f;
                biome.Weights[biome.WeightIndex(i, 1)] = 0.2f;
                biome.Weights[biome.WeightIndex(i, 2)] = 0.8f;
                biome.Moisture[i] = 0.4f;
                biome.Slope[i] = 5f;
            }

            return biome;
        }

        public static void FillHydrologyDefaults(HydrologyPlan hydrology)
        {
            for (var i = 0; i < hydrology.WaterClass.Length; i++)
            {
                hydrology.WaterClass[i] = WorldWaterClass.None;
                hydrology.DistanceToWaterMeters[i] = 9999f;
                hydrology.FlowAccumulation[i] = 1f;
            }
        }

        public static void FillMoistHydrology(HydrologyPlan hydrology, int centerX, int centerZ)
        {
            FillHydrologyDefaults(hydrology);
            for (var z = 0; z < hydrology.Height; z++)
            {
                for (var x = 0; x < hydrology.Width; x++)
                {
                    var dx = x - centerX;
                    var dz = z - centerZ;
                    var dist = Mathf.Sqrt(dx * dx + dz * dz);
                    var cell = hydrology.Index(x, z);
                    hydrology.DistanceToWaterMeters[cell] = dist * 12f;
                    hydrology.FlowAccumulation[cell] = dist < 2.5f ? 800f : 1f;
                }
            }
        }

        /// <summary>Hydrology profile matching the inland-water carve defaults the tests assert on.</summary>
        /// <remarks>
        ///     <paramref name="maxRiverDepthMeters" /> is accepted and IGNORED: bed depth became
        ///     <c>HydrologyProfile.MaxRiverDepthConstant</c>, so there is no longer a serialized value to set.
        ///     The parameter is kept so existing call sites keep compiling while their expectations are revisited
        ///     by whoever owns the de-knobbing refactor.
        /// </remarks>
        public static HydrologyProfile CreateInlandWaterHydrologyProfile(
            float seaLevel = 0f,
            float minRiverBedDepthBelowSea = 2f,
            float minLakeBedDepthBelowSea = 4f,
            float maxRiverLandElevationAboveSeaMeters = 56f,
            float carveShoulderWidthMeters = 36f,
            float maxRiverDepthMeters = 8f,
            float carveStrength = 0.65f,
            float bankFreeboardMeters = 1f,
            float edgeBurialMeters = 4f,
            float shoreBlendWidthMeters = 12f,
            bool followTerrain = true,
            float maxBankShoulderMeters = 0f)
        {
            _ = maxRiverDepthMeters;

            var profile = ScriptableObject.CreateInstance<HydrologyProfile>();
            var so = new SerializedObject(profile);
            SetFloat(so, "seaLevelWorldY", seaLevel);
            SetFloat(so, "minRiverBedDepthBelowSea", minRiverBedDepthBelowSea);
            SetFloat(so, "minLakeBedDepthBelowSea", minLakeBedDepthBelowSea);
            // The field is now maxWaterSurfaceElevationAboveSeaMeters. The OLD name survives only as the
            // read-only alias HydrologyProfile.MaxRiverLandElevationAboveSeaMeters, so it is the new SERIALIZED
            // name that has to be written here.
            SetFloat(so, "maxWaterSurfaceElevationAboveSeaMeters", maxRiverLandElevationAboveSeaMeters);

            // Carve geometry has ONE source of truth now: the carve tuning asset. There is no
            // carveShoulderWidthMeters field to write (it became a computed property), so bind a tuning asset
            // carrying the requested shoulder - which is exactly what production resolves through
            // HydrologyProfile.CarveShoulderWidthMeters. Strength and freeboard moved onto the same asset, so the
            // caller supplies them there rather than as profile fields that no longer exist.
            SetObjectReference(
                so,
                "riverCarveTuning",
                CreateCarveTuning(carveShoulderWidthMeters, carveStrength, bankFreeboardMeters, maxBankShoulderMeters));

            // Shore blend is fully derived now (ShoreBlendWidthMeters returns a constant). The parameter is accepted so
            // call sites keep compiling, and deliberately not written: there is no field to disagree with the derived
            // value.
            _ = shoreBlendWidthMeters;

            // edgeBurialMeters IS still a serialized field, and the inland-water cross-section reads it.
            SetFloat(so, "edgeBurialMeters", edgeBurialMeters);

            // THE MODE, MADE EXPLICIT. `followTerrain` decides whether a control's level is the ground it occupies
            // less the ditch depth, or the level somebody AUTHORED (a pre-marked plan surface, or a lake's fitted
            // waterline). It defaults to true because that is what the shipped asset does, so a test whose subject is
            // an authored or preserved level MUST pass false - otherwise the solve overwrites the very value under
            // test and the failure reads as a broken assertion rather than a profile in the wrong mode.
            SetBool(so, "followTerrain", followTerrain);

            // lakeMinimumDepthMeters and hydrologyAlgorithmVersion are constants now
            // (HydrologyAlgorithmVersionValue = 17). The refactor removed them as fields so a second serialized
            // value could not disagree with the asset the carve actually reads. Nothing is left to write.
            so.ApplyModifiedPropertiesWithoutUndo();
            return profile;
        }

        /// <summary>
        ///     Carve tuning assets, cached per shoulder width.
        /// </summary>
        /// <remarks>
        ///     Cached rather than created per call: these are ScriptableObjects, and one per call would leak an
        ///     undisposed asset for every water test in the suite (Unity reports those as leaked objects at
        ///     teardown). A handful of distinct widths means a handful of assets. HideAndDontSave keeps them out
        ///     of the asset database and the scene.
        /// </remarks>
        private static readonly Dictionary<float, RiverCarveTuningProfile> _carveTunings = new();

        /// <summary>Carve tuning asset carrying the requested bank shoulder, matching production resolution.</summary>
        private static RiverCarveTuningProfile CreateCarveTuning(
            float bankShoulderMeters,
            float carveStrength,
            float bankFreeboardMeters,
            float maxBankShoulderMeters = 0f)
        {
            // Keyed on every value it carries, not just the shoulder: two callers asking for the same shoulder but a
            // different strength are asking for different assets, and returning the first one's would silently give the
            // second caller the wrong cross-section.
            var key = (bankShoulderMeters * 1000f) + (carveStrength * 10f) + bankFreeboardMeters +
                      (maxBankShoulderMeters * 100000f);
            if (_carveTunings.TryGetValue(key, out var cached) && cached != null)
                return cached;

            var tuning = ScriptableObject.CreateInstance<RiverCarveTuningProfile>();
            tuning.hideFlags = HideFlags.HideAndDontSave;
            var tuningSo = new SerializedObject(tuning);
            SetFloat(tuningSo, "bankShoulderMeters", bankShoulderMeters);
            SetFloat(tuningSo, "carveStrength", carveStrength);
            SetFloat(tuningSo, "bankFreeboardMeters", bankFreeboardMeters);
            // ZERO MEANS NO SLOPE-AWARE WIDENING, and that is the right default for a fixture. The shoulder is
            // resolved against the terrain, so a fixture that does not ask for widening would otherwise get a
            // different trench width from every other fixture - and every assertion about a hardcoded distance
            // would be measuring a width it never chose.
            SetFloat(tuningSo, "maxBankShoulderMeters", maxBankShoulderMeters);
            tuningSo.ApplyModifiedPropertiesWithoutUndo();
            _carveTunings[key] = tuning;
            return tuning;
        }

        /// <summary>Writes a serialized float, naming the field when it is gone.</summary>
        /// <remarks>
        ///     FindProperty returns null for a renamed or removed field, and this fixture used to dereference it
        ///     straight away - so a profile rename turned every test that needed the fixture into an unexplained
        ///     NullReferenceException at a line number instead of naming the missing field.
        /// </remarks>
        private static void SetFloat(SerializedObject so, string fieldName, float value)
        {
            var property = so.FindProperty(fieldName);
            if (property == null)
                throw new System.InvalidOperationException(
                    "HydrologyProfile has no serialized field '" + fieldName + "'; the fixture is stale.");

            property.floatValue = value;
        }

        /// <summary>Writes a serialized bool, naming the field when it is gone. See <see cref="SetFloat" />.</summary>
        private static void SetBool(SerializedObject so, string fieldName, bool value)
        {
            var property = so.FindProperty(fieldName);
            if (property == null)
                throw new System.InvalidOperationException(
                    "HydrologyProfile has no serialized field '" + fieldName + "'; the fixture is stale.");

            property.boolValue = value;
        }

        /// <summary>Writes a serialized object reference, naming the field when it is gone.</summary>
        private static void SetObjectReference(SerializedObject so, string fieldName, UnityEngine.Object value)
        {
            var property = so.FindProperty(fieldName);
            if (property == null)
                throw new System.InvalidOperationException(
                    "HydrologyProfile has no serialized field '" + fieldName + "'; the fixture is stale.");

            property.objectReferenceValue = value;
        }

        public static HydrologyPlan CreateWaterPlan(
            int width,
            int height,
            float cellSize,
            RiverPolyline[] rivers = null,
            LakeRecord[] lakes = null)
        {
            var plan = new HydrologyPlan(width, height, cellSize, Vector2.zero, rivers, lakes);
            FillHydrologyDefaults(plan);
            return plan;
        }

        /// <summary>Marks a single cell as river water with a preserved free surface.</summary>
        public static void MarkWetCell(HydrologyPlan plan, int x, int z, float surfaceWorldY)
        {
            var index = plan.Index(x, z);
            plan.WaterClass[index] = WorldWaterClass.River;
            plan.SurfaceWorldY[index] = surfaceWorldY;
            plan.FlowAccumulation[index] = 100f;
        }

        public static RiverPolyline CreateRiver(
            ulong stableId,
            Vector2[] pointsXZ,
            float widthMeters,
            float depthMeters = 2f)
        {
            var widths = new float[pointsXZ.Length];
            var depths = new float[pointsXZ.Length];
            for (var i = 0; i < pointsXZ.Length; i++)
            {
                widths[i] = widthMeters;
                depths[i] = depthMeters;
            }

            return CreateRiver(stableId, pointsXZ, widths, depths);
        }

        public static RiverPolyline CreateRiver(
            ulong stableId,
            Vector2[] pointsXZ,
            float[] widthMeters,
            float[] depthMeters = null) =>
            new()
            {
                StableId = stableId,
                RiverSystemStableId = stableId,
                PointsXZ = pointsXZ,
                WidthMeters = widthMeters,
                DepthMeters = depthMeters ?? System.Array.Empty<float>(),
                FlowAccumulation = 100f
            };

        public static LandformField CreateRidgeLandforms(
            int width,
            int height,
            float cellSize,
            float baseHeight,
            float ridgeHeight)
        {
            var field = new LandformField(width, height, cellSize, Vector2.zero);
            for (var z = 0; z < height; z++)
            {
                for (var x = 0; x < width; x++)
                {
                    var ridge = (x + z) % 3 == 0;
                    field.WorldHeights[z * width + x] = ridge ? ridgeHeight : baseHeight;
                }
            }

            return field;
        }
    }
}
#endif
