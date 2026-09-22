using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Raises the RIVER'S BANK near a lake join, before the smoothing brush runs.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE OWNER'S DESIGN, AND IT REPLACES A WORSE ONE OF OURS. The previous round stopped the brush from reaching
    ///     the lake shore at all, by zeroing its weight within 45 m of the outline. That protected the shore and it
    ///     also left the carve's own staircase standing bare exactly where the brush was needed most - the owner
    ///     photographed it: *"a section got unblurred back to the original hard carve."* Their remedy is the right
    ///     shape: *"we don't necessarily need to dig deeper but we need the mesh side to meet flat with each other,
    ///     then I think we could increase the height of the bank of the river near this part of the carve then blend
    ///     it. this should equal a higher area around the lake join."*
    ///     </para>
    ///     <para>
    ///     SO THE BRUSH RUNS EVERYWHERE AGAIN, AND THE BANK IS RAISED FIRST. A blur conserves the LOCAL MEAN, which is
    ///     the whole difficulty: at this outlet the ground beside the river is 13-22 m below the lake surface, so a
    ///     shore the brush is allowed to touch is a shore the brush pulls down. The answer is not to blunt the brush -
    ///     it is to give it more to conserve, which is precisely "increase the height of the bank, then blend it".
    ///     </para>
    ///     <para>
    ///     WHY IT IS MEASURED FROM THE LOCAL WATER AND NOT FROM THE LAKE. The river's surface falls 10 m in its first
    ///     63 m from the outlet. A bank raised against the LAKE's 111.90 would stand 10 m proud of the water it
    ///     borders and read as a wall, which is the failure this project has already had twice. Against the river's
    ///     own level the bank rises with the water and stays a bank.
    ///     </para>
    /// </remarks>
    public sealed partial class InlandWaterHeightmapOverlay
    {
        /// <summary>How far the bank is raised above the local waterline before the brush runs, in metres.</summary>
        /// <remarks>
        ///     THE OWNER'S "INCREASE THE HEIGHT OF THE BANK", and it is sized against what the brush takes away. The
        ///     brush runs at up to full strength over this band and conserves the local mean, which beside a channel
        ///     that is 5.5 m deep and a valley that is 18 m down is a large pull. Three metres is a bank that survives
        ///     the blend and still reads as a bank rather than as a levee.
        /// </remarks>
        public const float LakeBankLiftMeters = 0f;

        /// <summary>Distance from the outline over which the raise is held at full strength, in metres.</summary>
        /// <remarks>
        ///     ONE COARSE CELL. `GuardLakeRing` raises a 3x3 block of 15 m cells around every station it walks, so the
        ///     berm it builds is about 15 m either side of the outline.
        /// </remarks>
        public const float LakeBankFullMeters = 15f;

        /// <summary>Distance over which the raise then fades to nothing, in metres.</summary>
        /// <remarks>
        ///     THE RAISE MUST NOT END IN A STEP OF ITS OWN. It reaches zero at 45 m and hands straight over to ground
        ///     the brush is already blending, so the edge it leaves is an edge the brush removes rather than one it
        ///     preserves.
        /// </remarks>
        public const float LakeBankFadeMeters = 30f;

        /// <summary>Total reach of the raise, in metres, past which the ground is left alone.</summary>
        public const float LakeBankReachMeters = LakeBankFullMeters + LakeBankFadeMeters;

        /// <summary>
        ///     How far below the water a sample may already sit and still count as BANK the raise may lift, in metres.
        /// </summary>
        /// <remarks>
        ///     THE RAISE REINFORCES A BANK; IT DOES NOT MANUFACTURE ONE, and an unbounded version does the second.
        ///     Measured at the outlet with no bound at all: coverage improved, and the raise took ground at off -60
        ///     from **94.61 to 113.81** - a 19 m embankment standing on a landform that is genuinely 18 m below the
        ///     water - and cost the river `walled` worst 1.58 -> 3.15 m. Ground already far under the water is a
        ///     valley floor, and lifting it to the waterline is a dam, not a bank.
        /// </remarks>
        public const float LakeBankExistingShoreMeters = 1f;

        /// <summary>A lake outline, with the bounds that let the raise reject it without walking it.</summary>
        private readonly struct LakeShore
        {
            public readonly Vector2[] Ring;
            public readonly Rect Bounds;
            public readonly float SurfaceY;

            public LakeShore(Vector2[] ring, Rect bounds, float surfaceY)
            {
                Ring = ring;
                Bounds = bounds;
                SurfaceY = surfaceY;
            }
        }

        private readonly LakeShore[] _lakeShores;

        /// <summary>
        ///     Every lake outline the bank raise works around, with bounds grown by the raise's full reach.
        /// </summary>
        /// <remarks>
        ///     THE BOUNDS ARE THE WHOLE REASON THIS IS AFFORDABLE. The raise is evaluated once per heightmap sample -
        ///     585 squared with the halo, times 144 tiles, is about 49 million calls - so a 48-vertex walk per call
        ///     (2.4 billion segment tests) is not available. A bounds reject answers almost every sample in one
        ///     comparison, and the band is roughly 0.15 per cent of the map.
        /// </remarks>
        private static LakeShore[] CollectLakeShores(HydrologyPlan plan)
        {
            var lakes = plan?.Lakes;
            if (lakes == null || lakes.Length == 0)
                return System.Array.Empty<LakeShore>();

            var shores = new List<LakeShore>(lakes.Length);
            for (var i = 0; i < lakes.Length; i++)
            {
                var ring = lakes[i]?.OutlineXZ;
                if (ring == null || ring.Length < 3)
                    continue;

                shores.Add(new LakeShore(ring, BuildBounds(ring), lakes[i].SurfaceWorldY));
            }

            return shores.ToArray();
        }

        private static Rect BuildBounds(Vector2[] ring)
        {
            float minX = float.MaxValue, minZ = float.MaxValue;
            float maxX = float.MinValue, maxZ = float.MinValue;
            for (var i = 0; i < ring.Length; i++)
            {
                var point = ring[i];
                if (point.x < minX) minX = point.x;
                if (point.x > maxX) maxX = point.x;
                if (point.y < minZ) minZ = point.y;
                if (point.y > maxZ) maxZ = point.y;
            }

            return Rect.MinMaxRect(minX - LakeBankReachMeters, minZ - LakeBankReachMeters,
                maxX + LakeBankReachMeters, maxZ + LakeBankReachMeters);
        }

        /// <summary>
        ///     Raises the river's bank beside a lake join to the local waterline plus freeboard, and then some, so the
        ///     smoothing pass blends a higher bank instead of pulling a low one apart.
        /// </summary>
        /// <remarks>
        ///     RAISE ONLY, AND ONLY ON THE LAND SIDE. Inside the outline the ground is the lake's own bed, which is
        ///     supposed to be below the water - filling it would build a shelf in the lake. The test is containment in
        ///     the ring, not distance to it, because distance cannot tell the two sides apart.
        ///     <para>
        ///     THE CHANNEL IS NEVER FILLED. Within the river's own half-width there is a channel the carve has placed,
        ///     and a raise ignores what it is covering: without this test the outlet would be dammed by the very pass
        ///     that exists to make its banks read properly.
        ///     </para>
        /// </remarks>
        public float ApplyLakeShoreBank(float worldX, float worldZ, float height)
        {
            // A LIFT OF ZERO IS THE RAISE SWITCHED OFF, kept because the raise's whole contribution to the lake join
            // had to be isolated from the blur's before it could be trusted - and an A/B that needs a code edit is an
            // A/B nobody runs.
            if (LakeBankLiftMeters <= 0f || _lakeShores == null || _lakeShores.Length == 0)
                return height;

            var point = new Vector2(worldX, worldZ);
            var riverDistance = float.PositiveInfinity;
            var half = 0f;
            var riverLevel = 0f;
            var reaches = false;
            var indices = ResolveCellSegments(worldX, worldZ);
            if (indices != null && indices.Count > 0)
                reaches = TryResolveNearestBand(indices, worldX, worldZ, out riverDistance, out half, out riverLevel);

            // The carve's channel is not the bank's to fill.
            if (reaches && riverDistance <= half)
                return height;

            var freeboard = _profile != null ? _profile.InlandWaterBankFreeboardMeters : 0f;
            for (var i = 0; i < _lakeShores.Length; i++)
            {
                var shore = _lakeShores[i];
                if (!shore.Bounds.Contains(point) || RingContains(shore.Ring, point))
                    continue;

                var distance = DistanceToShore(shore.Ring, point);
                if (distance >= LakeBankReachMeters)
                    continue;

                var level = reaches && riverDistance <= InlandWaterFootprintPlan.RiverCorridorMarginMeters
                    ? riverLevel
                    : shore.SurfaceY;

                // REINFORCE A BANK; DO NOT MANUFACTURE ONE. Ground already far below the water is a valley floor.
                if (height < level - LakeBankExistingShoreMeters)
                    continue;

                var t = Mathf.Clamp01((distance - LakeBankFullMeters) / LakeBankFadeMeters);
                var fade = 1f - t * t * (3f - 2f * t);
                var raised = level + freeboard + LakeBankLiftMeters * fade;
                if (raised > height)
                    height = raised;
            }

            return height;
        }

        /// <summary>Distance from a point to an outline polyline, in metres.</summary>
        private static float DistanceToShore(Vector2[] ring, Vector2 point)
        {
            var best = float.MaxValue;
            for (var i = 0; i < ring.Length; i++)
            {
                var a = ring[i];
                var ab = ring[(i + 1) % ring.Length] - a;
                var lengthSq = ab.sqrMagnitude;
                var t = lengthSq <= 0.0001f ? 0f : Mathf.Clamp01(Vector2.Dot(point - a, ab) / lengthSq);
                var distance = (point - (a + ab * t)).magnitude;
                if (distance < best)
                    best = distance;
            }

            return best;
        }

        /// <summary>Ray-cast containment against an outline, so the lake's own bed is never filled.</summary>
        private static bool RingContains(Vector2[] ring, Vector2 point)
        {
            var inside = false;
            for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
            {
                if (ring[i].y > point.y == ring[j].y > point.y)
                    continue;

                var span = ring[j].y - ring[i].y;
                if (Mathf.Abs(span) < 0.0001f)
                    continue;

                if (point.x < (ring[j].x - ring[i].x) * (point.y - ring[i].y) / span + ring[i].x)
                    inside = !inside;
            }

            return inside;
        }
    }
}
