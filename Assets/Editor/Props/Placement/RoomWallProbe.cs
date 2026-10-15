#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     Finds where a room's WALLS actually are, by measuring the wall geometry around the volume's bounds.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY THIS EXISTS. A <c>RoomVolume</c>'s rectangle is a floor PLAN, and its edges are not the wall
    ///     faces — the same way its plane was not the floor. Measured in the 5x5 residential's bathroom: the
    ///     +X bound is 43.500 but the innermost wall mesh stands at 43.401, and the +Z bound is 13.500 with
    ///     its wall at 13.401, while the -X and -Z bounds are flush to within a millimetre. So two of the four
    ///     walls are 0.1 m inside their bounds and two are not.
    ///     </para>
    ///     <para>
    ///     SEATING A PROP <c>WallBackGap</c> OFF THE BOUND THEREFORE BURIES IT. On the 5x5 that put the
    ///     bathtub and the towel rail 0.079 m into the plaster and the toilet's far end 0.049 m into it, while
    ///     the vanity on the flush -Z wall came out correct — which is exactly the pattern the user reported
    ///     and had no way to explain from the props alone.
    ///     </para>
    ///     <para>
    ///     MEASURED FROM RENDERER BOUNDS, NOT RAYCASTS. The wall's collider is not guaranteed to be active on
    ///     a staged prefab (the kit gates some of them), and a raycast from inside the room also hits any
    ///     prop already standing against that wall. Mesh bounds answer the question the same way for a
    ///     building that was generated in this session and one that was dragged in from disk.
    ///     </para>
    ///     <para>
    ///     WALL-LIKE MEANS TALL, THIN ACROSS THE AXIS IT FACES, AND STANDING ON THIS WALL PLANE. That test is
    ///     what keeps the foundation slab out: it spans the whole building, so it is not thin across any
    ///     wall's axis, and without the test its building-wide edge was read as a 3.000 m inset on all four
    ///     walls. Props this tool placed are excluded by their folder, so a tall wardrobe against a wall
    ///     cannot pass itself off as the plaster.
    ///     </para>
    ///     <para>
    ///     THREE SAMPLES ALONG THE WALL, AND THE MEDIAN. One reading decides too much: a doorway's architrave
    ///     protrudes, a towel rail is thin and tall, and a piece may simply be missing where the kit left a
    ///     gap. A wall needs two of its three samples to agree before any inset is applied at all, so a
    ///     mostly-open wall falls back to the bound rather than to half a doorway.
    ///     </para>
    /// </remarks>
    public static class RoomWallProbe
    {
        /// <summary>Wall ids, in the order <c>RoomPropPlacer.BuildWallRuns</c> uses: -Z, +X, +Z, -X.</summary>
        public const int WallCount = 4;

        /// <summary>
        ///     The largest inset that is still read as a wall face. Past this the geometry is describing
        ///     something else — a wardrobe standing off the wall, or a different wall entirely.
        /// </summary>
        public const float MaxInset = 0.3f;

        /// <summary>A measurement that would leave less room than this is discarded whole.</summary>
        private const float MinSpan = 1f;

        /// <summary>How far a sample is kept clear of a corner, where two walls' geometry meets.</summary>
        private const float CornerMargin = 0.6f;

        /// <summary>Samples taken along each wall.</summary>
        private const int SamplesPerWall = 3;

        /// <summary>How many samples must find a wall before its inset is applied.</summary>
        private const int MinSamples = 2;

        /// <summary>A wall stands at least this tall. A skirting board or a floor does not.</summary>
        private const float MinTallness = 1f;

        /// <summary>How thick a piece may be across the axis it faces and still be that wall.</summary>
        private const float MaxThickness = 0.5f;

        /// <summary>How far OUTSIDE the bound a wall face may sit and still be the wall being measured.</summary>
        private const float OutsideSlack = 0.05f;

        /// <summary>Slack on whether a piece covers a sample position along the wall.</summary>
        private const float RunSlack = 0.05f;

        /// <summary>
        ///     Renderers of the building under test, gathered once per call. Editor-only and single-threaded,
        ///     like the hit buffer in <see cref="RoomFloorProbe"/>.
        /// </summary>
        private static readonly List<Renderer> s_Renderers = new(2048);

        /// <summary>
        ///     The room's FINISHED interior — the authored rectangle pulled in to wherever the walls are.
        /// </summary>
        /// <param name="root">The staged building root, mapping the room's bounds to world.</param>
        /// <param name="authored">Interior as the volume declares it, in the building's local XZ.</param>
        /// <param name="floorY">Building-local Y of the floor, used only to place the samples.</param>
        /// <param name="insets">
        ///     Filled with the distance each wall's face sits inside its bound, indexed by wall id. May be
        ///     null. Zero means that wall was not measured and its bound was used as-is.
        /// </param>
        /// <param name="wallsMeasured">How many walls were measured. 0 means the authored rect was kept.</param>
        /// <remarks>
        ///     The returned rectangle is what the placer must treat as the room: its edges ARE the wall faces,
        ///     so the existing clearance arithmetic seats props against plaster rather than against a bound
        ///     that may be a decimetre outside it.
        ///     <para>
        ///     Measures ONE room and gathers the hierarchy for it. A caller dressing many rooms in one
        ///     building should hold a <see cref="Batch"/> and call <see cref="Batch.ResolveInterior"/>
        ///     instead; this overload stays for the panel and the tests, which measure one room at a time.
        ///     </para>
        /// </remarks>
        public static Rect ResolveInterior(
            Transform root, in Rect authored, float floorY, float[] insets, out int wallsMeasured)
        {
            CollectRenderers(root, s_Renderers);
            return Probe(root, authored, floorY, insets, out wallsMeasured, s_Renderers);
        }

        /// <summary>
        ///     One building's renderers, gathered ONCE and reused for every room in it.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     WHY THIS EXISTS. <see cref="ResolveInterior"/> walks the whole hierarchy and then reads every
        ///     renderer twelve times — four walls times three samples — so calling it per room costs one
        ///     <c>GetComponentsInChildren</c> and <c>12 x renderers</c> visits PER ROOM. That is affordable
        ///     for the placement panel, which measures one staged building once, and it is not affordable for
        ///     the building generator, which measures a whole town's worth of rooms in one pass.
        ///     </para>
        ///     <para>
        ///     COLLECTING EARLY IS ALSO MORE CORRECT, not just cheaper. The gather happens before any room is
        ///     dressed, so no prop the palette places can be in the list to begin with — and props placed by
        ///     an earlier path are excluded anyway by <see cref="IsPlacedProp"/>. Measuring per room would
        ///     instead read a list that has been growing underneath it.
        ///     </para>
        /// </remarks>
        public sealed class Batch
        {
            private readonly Transform _root;
            private readonly List<Renderer> _renderers;

            internal Batch(Transform root, List<Renderer> renderers)
            {
                _root = root;
                _renderers = renderers;
            }

            /// <summary>The room's finished interior, measured against the batch's renderers.</summary>
            public Rect ResolveInterior(in Rect authored, float floorY, float[] insets, out int wallsMeasured) =>
                Probe(_root, authored, floorY, insets, out wallsMeasured, _renderers);
        }

        /// <summary>
        ///     Gathers a building's renderers once, for measuring every room in it.
        /// </summary>
        /// <param name="root">The building root. Null yields a batch that measures nothing.</param>
        public static Batch Begin(Transform root)
        {
            var renderers = new List<Renderer>(2048);
            CollectRenderers(root, renderers);
            return new Batch(root, renderers);
        }

        /// <summary>The measuring itself, against a renderer list the caller already owns.</summary>
        private static Rect Probe(
            Transform root, in Rect authored, float floorY, float[] insets, out int wallsMeasured,
            List<Renderer> renderers)
        {
            wallsMeasured = 0;
            Clear(insets);

            if (root == null)
                return authored;

            var found = new float[WallCount];
            for (var id = 0; id < WallCount; id++)
            {
                var inset = MeasureWall(root, authored, floorY, id, renderers);
                if (inset < 0f)
                    continue;

                found[id] = inset;
                wallsMeasured++;
            }

            if (wallsMeasured == 0)
                return authored;

            Copy(found, insets);
            return Inset(authored, found);
        }

        /// <summary>
        ///     The rectangle pulled in by the measured insets, or the authored rectangle unchanged when doing
        ///     so would leave no room to place into.
        /// </summary>
        private static Rect Inset(in Rect authored, float[] insets)
        {
            var xMin = authored.xMin + insets[3];
            var xMax = authored.xMax - insets[1];
            var zMin = authored.yMin + insets[0];
            var zMax = authored.yMax - insets[2];

            if (xMax - xMin < MinSpan || zMax - zMin < MinSpan)
            {
                // A measurement this far out is a measurement of something else, and the placer cannot work in
                // a rectangle it does not have — so the room keeps its authored bounds rather than losing them.
                Debug.LogWarning(
                    $"[RoomWallProbe] Measured wall insets would leave a {xMax - xMin:F2} x {zMax - zMin:F2} m " +
                    "room; keeping the volume's bounds. Check the wall geometry around this room.");
                return authored;
            }

            return Rect.MinMaxRect(xMin, zMin, xMax, zMax);
        }

        /// <summary>
        ///     How far inside its bound one wall's innermost face sits, or -1 when that wall was not measured.
        /// </summary>
        private static float MeasureWall(Transform root, in Rect interior, float floorY, int wallId,
            List<Renderer> renderers)
        {
            WallGeometry(interior, wallId, out var inward, out var runStart, out var runEnd);

            var margin = Mathf.Min(CornerMargin, (runEnd - runStart) * 0.25f);
            var samples = new float[SamplesPerWall];
            var count = 0;

            for (var i = 0; i < SamplesPerWall; i++)
            {
                var along = Mathf.Lerp(runStart + margin, runEnd - margin, (i + 1f) / (SamplesPerWall + 1f));
                var local = SamplePoint(interior, wallId, along);

                // The sample sits ON the wall plane, so it is the origin of this reading's frame and the
                // "does this piece cover the sample" test is simply whether the piece spans zero along the run.
                var plane = root.TransformPoint(new Vector3(local.x, floorY, local.z));
                var worldInward = root.TransformDirection(new Vector3(inward.x, 0f, inward.y)).normalized;
                var worldRun = new Vector3(-worldInward.z, 0f, worldInward.x);

                if (TryFindFace(plane, worldInward, worldRun, renderers, out var face))
                    samples[count++] = face;
            }

            if (count < MinSamples)
                return -1f;

            System.Array.Sort(samples, 0, count);
            return Mathf.Clamp(samples[count / 2], 0f, MaxInset);
        }

        /// <summary>The innermost wall-like face at one sample position, as a distance inside the bound.</summary>
        /// <remarks>
        ///     THE SIGN OF <c>inward</c> IS THE WHOLE READING, and getting it backwards measures nothing at
        ///     all. <c>inward</c> points from the wall into the room, so a point deeper in the room has a
        ///     LARGER value: the box's face toward the room is <c>center + across</c>, and its far side is
        ///     <c>center - across</c>. Subtracting gave the far side, which for a real wall sits outside the
        ///     bound — measured, that rejected all four walls of the 5x5 bathroom and silently fell back to
        ///     the bounds, i.e. the exact bug this class exists to fix, with no symptom except the insets.
        /// </remarks>
        private static bool TryFindFace(
            Vector3 plane, Vector3 inward, Vector3 run, List<Renderer> renderers, out float face)
        {
            // Starts at "no face", so the loop only ever has to improve on it.
            face = float.MaxValue;
            var any = false;

            for (var i = 0; i < renderers.Count; i++)
            {
                var bounds = renderers[i].bounds;
                if (bounds.size.y < MinTallness)
                    continue;

                var extents = bounds.extents;
                var across = Mathf.Abs(inward.x) * extents.x +
                             Mathf.Abs(inward.y) * extents.y +
                             Mathf.Abs(inward.z) * extents.z;
                if (across > MaxThickness)
                    continue;

                var centre = Vector3.Dot(bounds.center - plane, inward);
                var near = centre + across;
                if (near > MaxInset || near < -OutsideSlack)
                    continue;

                // It has to stand ON this wall line rather than float free inside the room: a box entirely
                // within the room — a wardrobe a hand's width off the wall — has its far side inside the bound.
                if (centre - across > OutsideSlack)
                    continue;

                var along = Mathf.Abs(Vector3.Dot(bounds.center - plane, run));
                var half = Mathf.Abs(run.x) * extents.x +
                           Mathf.Abs(run.y) * extents.y +
                           Mathf.Abs(run.z) * extents.z;
                if (along > half + RunSlack)
                    continue;

                if (any && near >= face)
                    continue;

                face = near;
                any = true;
            }

            return any;
        }

        /// <summary>
        ///     The inward normal and the run span of one wall, in the room's own XZ, using the wall ids
        ///     <c>RoomPropPlacer.BuildWallRuns</c> establishes.
        /// </summary>
        private static void WallGeometry(
            in Rect interior, int wallId, out Vector2 inward, out float runStart, out float runEnd)
        {
            switch (wallId)
            {
                case 1: // +X wall: runs along Z, inward is -X.
                    inward = new Vector2(-1f, 0f);
                    runStart = interior.yMin;
                    runEnd = interior.yMax;
                    return;
                case 2: // +Z wall: runs along X, inward is -Z.
                    inward = new Vector2(0f, -1f);
                    runStart = interior.xMin;
                    runEnd = interior.xMax;
                    return;
                case 3: // -X wall: runs along Z, inward is +X.
                    inward = new Vector2(1f, 0f);
                    runStart = interior.yMin;
                    runEnd = interior.yMax;
                    return;
                default: // -Z wall: runs along X, inward is +Z.
                    inward = new Vector2(0f, 1f);
                    runStart = interior.xMin;
                    runEnd = interior.xMax;
                    return;
            }
        }

        /// <summary>A point on one wall's plane, at a given distance along that wall.</summary>
        private static Vector3 SamplePoint(in Rect interior, int wallId, float along)
        {
            return wallId switch
            {
                1 => new Vector3(interior.xMax, 0f, along),
                2 => new Vector3(along, 0f, interior.yMax),
                3 => new Vector3(interior.xMin, 0f, along),
                _ => new Vector3(along, 0f, interior.yMin),
            };
        }

        private static void CollectRenderers(Transform root, List<Renderer> into)
        {
            into.Clear();

            if (root == null)
                return;

            var all = root.GetComponentsInChildren<Renderer>(true);
            for (var i = 0; i < all.Length; i++)
            {
                var r = all[i];
                if (r == null || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer)
                    continue;

                if (IsPlacedProp(r.transform))
                    continue;

                into.Add(r);
            }
        }

        /// <summary>
        ///     True when a transform belongs to props this tool placed. A tall wardrobe stands thin against a
        ///     wall and would otherwise measure as its plaster face.
        /// </summary>
        private static bool IsPlacedProp(Transform t)
        {
            var depth = 0;
            while (t != null && depth < 12)
            {
                if (string.Equals(t.name, RoomObjectHierarchy.RootName, System.StringComparison.Ordinal))
                    return true;

                t = t.parent;
                depth++;
            }

            return false;
        }

        private static void Clear(float[] insets)
        {
            if (insets == null)
                return;

            for (var i = 0; i < insets.Length && i < WallCount; i++)
                insets[i] = 0f;
        }

        private static void Copy(float[] from, float[] to)
        {
            if (to == null)
                return;

            for (var i = 0; i < to.Length && i < WallCount; i++)
                to[i] = from[i];
        }
    }
}
#endif

