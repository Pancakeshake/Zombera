using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Lake/river/ocean rasterization helpers for <see cref="HydrologySolver"/>.</summary>
    public static partial class HydrologySolver
    {
        private static float[] _lakeBestDistScratch;
        private static int _lakeBestDistScratchSize;

        private readonly struct LakeMaskBuffers
        {
            public readonly bool[] Mask;
            public readonly float[] BestDistSq;
            public readonly int[] NearestLakeIndex;

            public LakeMaskBuffers(bool[] mask, float[] bestDistSq, int[] nearestLakeIndex)
            {
                Mask = mask;
                BestDistSq = bestDistSq;
                NearestLakeIndex = nearestLakeIndex;
            }
        }

        private readonly struct RiverStampParams
        {
            public readonly Vector2 CenterXZ;
            public readonly float RadiusSq;
            public readonly float Depth;
            public readonly bool[] ExclusionMask;

            /// <summary>Carve ceiling: ground above this holds no bed, so it is never classified as river.</summary>
            public readonly float MaxLandWorldY;

            /// <summary>
            ///     Depth of the channel below the ground it follows. 0 makes the surface equal the ground, which
            ///     is what the carve did before terrain-following existed (and only worked because the bathymetry
            ///     pass happens to hold the bed at <c>surface - clearance</c>).
            /// </summary>
            public readonly float DitchDepthMeters;

            public RiverStampParams(
                Vector2 centerXZ,
                float radiusSq,
                float depth,
                bool[] exclusionMask,
                float maxLandWorldY,
                float ditchDepthMeters)
            {
                CenterXZ = centerXZ;
                RadiusSq = radiusSq;
                Depth = depth;
                ExclusionMask = exclusionMask;
                MaxLandWorldY = maxLandWorldY;
                DitchDepthMeters = ditchDepthMeters;
            }
        }

        private static float[] RentLakeBestDistScratch(int count)
        {
            if (_lakeBestDistScratch == null || _lakeBestDistScratchSize != count)
            {
                _lakeBestDistScratch = new float[count];
                _lakeBestDistScratchSize = count;
            }

            for (var i = 0; i < count; i++)
                _lakeBestDistScratch[i] = float.PositiveInfinity;

            return _lakeBestDistScratch;
        }

        private static bool[] BuildLakeMask(
            LandformField field,
            LakeRecord[] lakes,
            HydrologyProfile profile,
            out int[] nearestLakeIndex)
        {
            var count = field.Width * field.Height;
            var mask = new bool[count];
            nearestLakeIndex = new int[count];
            for (var i = 0; i < count; i++)
                nearestLakeIndex[i] = -1;

            if (lakes == null || lakes.Length == 0)
                return mask;

            var bestDistSq = RentLakeBestDistScratch(count);
            var shore = Mathf.Max(0f, profile.ShoreBlendWidthMeters);
            var buffers = new LakeMaskBuffers(mask, bestDistSq, nearestLakeIndex);
            for (var l = 0; l < lakes.Length; l++)
            {
                var lake = lakes[l];
                if (lake == null) continue;
                StampLakeOntoMask(field, lake, l, shore, buffers);
            }

            return mask;
        }

        private static void StampLakeOntoMask(
            LandformField field,
            LakeRecord lake,
            int lakeIndex,
            float shore,
            in LakeMaskBuffers buffers)
        {
            _ = shore;
            var cells = lake.BasinCellCentersXZ;
            if (cells == null) return;
            for (var c = 0; c < cells.Length; c++)
            {
                var x = Mathf.FloorToInt((cells[c].x - field.OriginXZ.x) / field.CellSize);
                var z = Mathf.FloorToInt((cells[c].y - field.OriginXZ.y) / field.CellSize);
                if (x >= 0 && z >= 0 && x < field.Width && z < field.Height)
                    TryMarkLakeCell(field, lake, lakeIndex, 0f, buffers, x, z);
            }
        }

        private static void TryMarkLakeCell(
            LandformField field,
            LakeRecord lake,
            int lakeIndex,
            float radiusSq,
            in LakeMaskBuffers buffers,
            int x,
            int z)
        {
            var idx = field.Index(x, z);
            buffers.Mask[idx] = true;
            if (buffers.NearestLakeIndex[idx] >= 0) return;
            buffers.BestDistSq[idx] = 0f;
            buffers.NearestLakeIndex[idx] = lakeIndex;
        }

        private static void RasterizeOcean(
            LandformField field,
            HydrologyPlan plan,
            bool[] oceanMask,
            float seaLevel)
        {
            for (var i = 0; i < oceanMask.Length; i++)
            {
                if (!oceanMask[i]) continue;
                plan.WaterClass[i] = WorldWaterClass.Ocean;
                plan.SurfaceWorldY[i] = seaLevel;
                plan.DepthMeters[i] = Mathf.Max(0f, seaLevel - field.WorldHeights[i]);
            }
        }

        private static void RasterizeLakes(
            LandformField field,
            HydrologyPlan plan,
            LakeRecord[] lakes,
            bool[] lakeMask,
            int[] nearestLakeIndex)
        {
            var masked = 0;
            var classified = 0;
            for (var i = 0; i < lakeMask.Length; i++)
            {
                if (!lakeMask[i]) continue;
                masked++;
                if (plan.WaterClass[i] == WorldWaterClass.Ocean) continue;
                plan.WaterClass[i] = WorldWaterClass.Lake;
                classified++;

                var lakeIndex = nearestLakeIndex != null && i < nearestLakeIndex.Length
                    ? nearestLakeIndex[i]
                    : -1;
                if (lakeIndex < 0 || lakes == null || lakeIndex >= lakes.Length)
                    continue;

                var best = lakes[lakeIndex];
                if (best == null) continue;
                var surface = best.SurfaceWorldY;
                // A cell below the lake's authored bed depth is a LOWER POOL outside the rim that holds the
                // lake, not part of its level plane. Publishing the lake's level over it stands the water
                // up to 100 m above the dry ground beside it; its own bed is the only level it can hold.
                if (field.WorldHeights[i] < surface - Mathf.Max(0.5f, best.MaxDepthMeters))
                    surface = field.WorldHeights[i] + 1f;
                Debug.Assert(surface <= best.SurfaceWorldY + 0.01f, "A lake cell may only take a lower pool level.");
                plan.SurfaceWorldY[i] = surface;
                plan.DepthMeters[i] = Mathf.Max(plan.DepthMeters[i], best.MaxDepthMeters * 0.5f);
            }

            // THE FIRST OF TWO COUNTS, and it exists because a lake silently lost 85% of its cells. Measured on the
            // authored seed-1 lake: BasinCellCentersXZ held 548 cells and only 84 of them were Lake by the time the
            // carve read the plan, so ApplyInlandBathymetry skipped 464 of them - its opening test is
            // `waterClass != River && waterClass != Lake` - and the lake carved NOTHING while every existing gate
            // passed. This line and the one in HydrologyCarver.ApplyInlandBathymetry bracket the loss; whichever step
            // the count drops at is the culprit. A build whose two counts disagree is broken even when it reports ok.
            var authored = 0;
            for (var l = 0; l < (lakes?.Length ?? 0); l++)
                authored += lakes[l]?.BasinCellCentersXZ?.Length ?? 0;

            Debug.Log(
                $"[Hydrology] lake raster: authoredBasinCells={authored} maskedCells={masked} " +
                $"classifiedLake={classified}" +
                (authored > 0 && classified < authored
                    ? "  <-- FEWER CLASSIFIED THAN AUTHORED: lake cells are being lost here"
                    : string.Empty));
        }

        private static void RasterizeRivers(
            LandformField field,
            HydrologyPlan plan,
            RiverPolyline[] rivers,
            HydrologyProfile profile,
            bool[] exclusionMask)
        {
            if (rivers == null) return;
            var shoulder = Mathf.Max(0f, profile.CarveShoulderWidthMeters);
            // The SAME ceiling the trace and the carve use. Without it the stamped corridor is classified as
            // water on ground the carver refuses to dig, and the water plane floats over solid hillside.
            var maxLandWorldY = profile.SeaLevelWorldY + profile.MaxRiverLandElevationAboveSeaMeters;
            // 0 keeps the historical behaviour (surface == ground); a positive value sinks the free surface so
            // the ditch has a real depth below the terrain it follows.
            var ditchDepth = profile.FollowTerrain ? Mathf.Max(0f, profile.DitchDepthMeters) : 0f;

            for (var r = 0; r < rivers.Length; r++)
            {
                var river = rivers[r];
                if (river?.PointsXZ == null) continue;
                for (var p = 0; p < river.PointsXZ.Length; p++)
                {
                    var width = p < river.WidthMeters.Length ? river.WidthMeters[p] : profile.MinRiverWidthMeters;
                    var depth = p < river.DepthMeters.Length ? river.DepthMeters[p] : profile.MinRiverDepthMeters;
                    StampRiverDisc(
                        field,
                        plan,
                        river.PointsXZ[p],
                        width * 0.5f + shoulder,
                        depth,
                        exclusionMask,
                        maxLandWorldY,
                        ditchDepth);
                }
            }
        }

        private static void StampRiverDisc(
            LandformField field,
            HydrologyPlan plan,
            Vector2 centerXZ,
            float radius,
            float depth,
            bool[] exclusionMask,
            float maxLandWorldY,
            float ditchDepthMeters)
        {
            var stamp = new RiverStampParams(
                centerXZ, radius * radius, depth, exclusionMask, maxLandWorldY, ditchDepthMeters);
            var minX = Mathf.FloorToInt((centerXZ.x - radius - field.OriginXZ.x) / field.CellSize);
            var maxX = Mathf.CeilToInt((centerXZ.x + radius - field.OriginXZ.x) / field.CellSize);
            var minZ = Mathf.FloorToInt((centerXZ.y - radius - field.OriginXZ.y) / field.CellSize);
            var maxZ = Mathf.CeilToInt((centerXZ.y + radius - field.OriginXZ.y) / field.CellSize);

            for (var z = minZ; z <= maxZ; z++)
            {
                for (var x = minX; x <= maxX; x++)
                    TryStampRiverCell(field, plan, stamp, x, z);
            }
        }

        private static void TryStampRiverCell(
            LandformField field,
            HydrologyPlan plan,
            in RiverStampParams stamp,
            int x,
            int z)
        {
            if (x < 0 || z < 0 || x >= field.Width || z >= field.Height)
                return;

            var center = field.CellCenterXZ(x, z);
            var dx = center.x - stamp.CenterXZ.x;
            var dz = center.y - stamp.CenterXZ.y;
            if (dx * dx + dz * dz > stamp.RadiusSq)
                return;

            var i = field.Index(x, z);
            if (stamp.ExclusionMask != null && i < stamp.ExclusionMask.Length && stamp.ExclusionMask[i])
                return;
            if (plan.WaterClass[i] == WorldWaterClass.Ocean || plan.WaterClass[i] == WorldWaterClass.Lake)
                return;
            // Above the carve ceiling the carver never digs, so classifying the cell as water would leave a
            // flat water plane over undug hillside. The corridor simply narrows as the river climbs toward its
            // headwater limit, which is the correct shape anyway.
            if (field.WorldHeights[i] > stamp.MaxLandWorldY)
                return;

            plan.WaterClass[i] = WorldWaterClass.River;
            plan.DepthMeters[i] = Mathf.Max(plan.DepthMeters[i], stamp.Depth);
            // The free surface sits `ditchDepth` below the ground it follows, so the bathymetry pass
            // (`bed = surface - clearance`) excavates exactly the ditch depth and the water plane meets the
            // banks. Storing the GROUND height here instead left the two agreeing only by coincidence.
            plan.SurfaceWorldY[i] = field.WorldHeights[i] - stamp.DitchDepthMeters;
        }
    }
}
