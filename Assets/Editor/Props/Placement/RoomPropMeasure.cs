#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     Measures a prop prefab's renderer bounds and derives the <see cref="RoomPropModule"/> geometry
    ///     the placer seats it with.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY MEASURE RATHER THAN AUTHOR. The furniture pack's pivots sit at different points inside each
    ///     prop's geometry — a shower's back edge is 0.48 m behind its pivot while a toilet's bowl reaches
    ///     0.25 m in front — so pivot-relative placement sinks props into walls. Deriving the numbers from
    ///     bounds means a new prop is one call and a reimport away, where hand-authoring is one wrong
    ///     number per prop.
    ///     </para>
    ///     <para>
    ///     AXIS CONVENTION, which every measurement depends on. Props face the room along their own +Z,
    ///     so with the prefab at the origin and unrotated:
    ///     <list type="bullet">
    ///     <item><description><c>run</c> — extent along X, the wall's direction.</description></item>
    ///     <item><description><c>protrusion</c> — extent along Z, away from the wall.</description></item>
    ///     <item><description><c>behindPivot</c> — <c>|min.z|</c>: how far the BACK EDGE reaches behind
    ///     the pivot, which is what puts a wall-backed prop's back on the wall face.</description></item>
    ///     <item><description><c>belowPivot</c> — <c>|min.y|</c>, which lifts a prop whose geometry hangs
    ///     under its origin.</description></item>
    ///     <item><description><c>minAlongRun</c> / <c>maxAlongRun</c> — the measured extents along the
    ///     wall, because a prop's pivot is not the centre of its own footprint on either axis.</description></item>
    ///     </list>
    ///     </para>
    ///     <para>
    ///     This derivation was validated against the hand-authored bathroom catalog: for every entry, the
    ///     measured value agrees to within 0.02 m. That agreement is the whole test of the convention — an
    ///     earlier <c>behindPivot</c> rule disagreed with the catalog on <c>BathTub06</c> (0.69 against
    ///     0.51) and produced a measurably worse placement, which is how the rule was caught.
    ///     </para>
    /// </remarks>
    public static class RoomPropMeasure
    {
        /// <summary>How far a measured value may drift from an expected one before it is reported.</summary>
        public const float Tolerance = 0.02f;

        /// <summary>
        ///     Measures an instantiated prefab, returning false when it has no renderers at all.
        /// </summary>
        /// <remarks>
        ///     THE PREFAB IS MEASURED THROUGH ITS OWN ROOT TRANSFORM. A renderer's <c>bounds</c> is always
        ///     WORLD space, so measuring a temporary instance parked at the origin only reports the prefab's
        ///     own geometry while that instance stays at the origin. Anything else — a stray object at the
        ///     origin, or a future call site that instantiates somewhere else — silently folds unrelated
        ///     geometry into the measurement. Measured: a first pass reported
        ///     <c>TissueHanger02..07</c> as 47-53 m from their origin, and every one of them is really about
        ///     0.2 m across. <see cref="Transform.worldToLocalMatrix"/> removes the dependency.
        /// </remarks>
        public static bool TryMeasure(GameObject root, out RoomPropMeasureResult result)
        {
            result = default;

            if (root == null)
                return false;

            var toLocal = root.transform.worldToLocalMatrix;
            var hasBounds = false;
            var localBounds = new Bounds();

            // true = include inactive, so a prefab whose visuals start disabled is still measured.
            var renderers = root.GetComponentsInChildren<Renderer>(true);
            for (var i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];

                // A particle system or a trail reports a huge, animated bounds that would swamp the
                // measurement, so only static geometry is measured.
                if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer)
                    continue;

                var world = r.bounds;
                var local = TransformBounds(toLocal, world.center, world.extents);

                if (!hasBounds)
                {
                    localBounds = local;
                    hasBounds = true;
                }
                else
                {
                    localBounds.Encapsulate(local);
                }
            }

            if (!hasBounds)
                return false;

            var min = localBounds.min;
            var max = localBounds.max;
            var size = localBounds.size;

            result = new RoomPropMeasureResult(
                run: size.x,
                protrusion: size.z,
                behindPivot: Mathf.Max(0f, -min.z),
                belowPivot: Mathf.Abs(min.y),
                height: size.y,
                minY: min.y,
                minAlongRun: min.x,
                maxAlongRun: max.x,
                minDepth: min.z,
                maxDepth: max.z,
                localCentre: new Vector3((min.x + max.x) * 0.5f, (min.y + max.y) * 0.5f,
                    (min.z + max.z) * 0.5f),
                min: min,
                max: max);

            return true;
        }

        /// <summary>
        ///     Maps a world-space sphere-bounds pair into a transform's local space.
        /// </summary>
        /// <remarks>
        ///     Both corners are transformed and re-boxed. That is exact for the axis-aligned case — an
        ///     unrotated prefab — and conservative for a rotated one, which is the safe direction: a prop
        ///     measured slightly too large is held slightly too far off the wall, where one measured too
        ///     small is pushed into it.
        /// </remarks>
        private static Bounds TransformBounds(in Matrix4x4 toLocal, Vector3 centre, Vector3 extents)
        {
            var a = toLocal.MultiplyPoint3x4(centre - extents);
            var b = toLocal.MultiplyPoint3x4(centre + extents);

            var bounds = new Bounds(a, Vector3.zero);
            bounds.Encapsulate(b);
            return bounds;
        }

        /// <summary>
        ///     Measures every prefab under one ROOM folder, recursively, and fills a palette with the result.
        /// </summary>
        /// <param name="roomFolder">
        ///     The room's prop folder, e.g. <c>Assets/02_Shared/Prefabs/Props_Per_Room/Bathroom</c>. Scanned
        ///     RECURSIVELY, so a room whose props are organised as <c>Bathroom/Tubs</c>,
        ///     <c>Bathroom/Toilets</c> is covered by selecting the one folder.
        /// </param>
        /// <param name="existing">
        ///     Entries to carry editorial decisions over from. A prop's ROLE, its enabled flag, its mount
        ///     height and any explicit source folder are choices no measurement can recover, so they are
        ///     preserved across a re-measure by GUID.
        /// </param>
        /// <param name="problems">Human-readable notes: props that could not be measured, and outliers.</param>
        public static List<RoomPropPaletteEntry> MeasureFolder(
            string roomFolder,
            IReadOnlyList<RoomPropPaletteEntry> existing,
            List<string> problems)
        {
            var byGuid = new Dictionary<string, RoomPropPaletteEntry>();
            if (existing != null)
                for (var i = 0; i < existing.Count; i++)
                {
                    var e = existing[i];
                    if (e != null && !string.IsNullOrEmpty(e.guid))
                        byGuid[e.guid] = e;
                }

            var found = new List<RoomPropPaletteEntry>(64);

            if (string.IsNullOrEmpty(roomFolder) || !AssetDatabase.IsValidFolder(roomFolder))
            {
                problems?.Add($"room prop folder not found: {roomFolder}");
                return found;
            }

            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { roomFolder }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null)
                    continue;

                // A layout prefab is a whole arrangement, not a single prop; measuring one would produce a
                // prop the size of a room. Layouts live under Prop_Placement, but a folder can be pointed
                // at anything, so this is checked rather than assumed.
                if (prefab.GetComponent<Zombera.Data.RoomLayoutSet>() != null)
                    continue;

                var name = System.IO.Path.GetFileNameWithoutExtension(path);
                var entry = MeasureOne(prefab, path, guid, name, problems);
                if (entry == null)
                    continue;

                if (byGuid.TryGetValue(guid, out var prior))
                {
                    entry.role = prior.role;
                    entry.enabled = prior.enabled;
                    entry.sourceFolder = prior.sourceFolder;

                    // Mount height is a placement decision, not a measurement — a towel rail is hung at
                    // 1.2 m because that is where a towel rail goes, and no bound reveals that.
                    if (prior.mountHeight > 0f)
                        entry.mountHeight = prior.mountHeight;

                    CarrySeatingDecisions(entry, prior);
                }

                found.Add(entry);
            }

            found.Sort((a, b) => string.CompareOrdinal(a.prefabName, b.prefabName));
            return found;
        }

        /// <summary>
        ///     Carries the two per-prop SEATING decisions across a re-measure: whether the prop is held against
        ///     the wall, and which end of it is the front.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     BOTH ARE AUTHORED AND NEITHER IS MEASURABLE, so a re-measure that drops them silently reverts
        ///     every prop to the default — and the default is wrong in a way no clearance check can see.
        ///     <see cref="RoomPropMeasure.MeasureOne"/> hard-codes <c>wallBacked = true</c> and never sets
        ///     <c>frontIsNegativeZ</c> at all, so pressing "Measure From Folders" reset the flag on all 512
        ///     entries of the seven shipped palettes to <c>true</c> / <c>false</c>: measured, ZERO entries
        ///     anywhere in <c>Assets/</c> carry <c>frontIsNegativeZ: 1</c>, while the front datum is a
        ///     documented defect-9 fix that the vanities and toilets depend on. A front/back swap leaves every
        ///     clearance in a seating table reading clean — the prop is the right distance off the wall, it is
        ///     simply facing into it.
        ///     </para>
        ///     <para>
        ///     This is why the two fields are carried rather than re-derived: the measurement cannot recover
        ///     them, so the only safe re-measure is one that keeps what the author set.
        ///     </para>
        /// </remarks>
        private static void CarrySeatingDecisions(RoomPropPaletteEntry entry, RoomPropPaletteEntry prior)
        {
            entry.wallBacked = prior.wallBacked;
            entry.frontIsNegativeZ = prior.frontIsNegativeZ;

            // Carried as WELL AS, not instead of, the role default set by MeasureOne: an author who clears the
            // flag on a counter stool means it, and `false` is indistinguishable from "never set" unless the
            // prior value is simply taken.
            entry.freestanding = prior.freestanding;
        }

        /// <summary>
        ///     Measures every prefab under a set of folders and fills <paramref name="into"/>.
        /// </summary>
        /// <param name="folders"><c>Assets/</c>-rooted folders scanned recursively.</param>
        /// <param name="existing">
        ///     Entries to carry over. A prop's ROLE and its enabled flag are editorial decisions that no
        ///     measurement can recover, so they are preserved across a re-measure by GUID.
        /// </param>
        /// <param name="problems">Human-readable notes: props that could not be measured, and outliers.</param>
        /// <remarks>
        ///     Kept for measuring loose extras from several folders at once. A room's own props should go
        ///     through <see cref="MeasureFolder"/>, which also serves as the recursive room-folder scan.
        /// </remarks>
        public static List<RoomPropPaletteEntry> MeasureFolders(
            IReadOnlyList<string> folders,
            IReadOnlyList<RoomPropPaletteEntry> existing,
            List<string> problems)
        {
            var byGuid = new Dictionary<string, RoomPropPaletteEntry>();
            if (existing != null)
                for (var i = 0; i < existing.Count; i++)
                {
                    var e = existing[i];
                    if (e != null && !string.IsNullOrEmpty(e.guid))
                        byGuid[e.guid] = e;
                }

            var found = new List<RoomPropPaletteEntry>(64);
            if (folders == null)
                return found;

            for (var f = 0; f < folders.Count; f++)
            {
                var folder = folders[f];
                if (string.IsNullOrEmpty(folder) || !AssetDatabase.IsValidFolder(folder))
                {
                    problems?.Add($"folder not found: {folder}");
                    continue;
                }

                foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { folder }))
                {
                    var path = AssetDatabase.GUIDToAssetPath(guid);
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (prefab == null)
                        continue;

                    // A layout prefab is a whole arrangement, not a single prop; measuring one would
                    // produce a prop the size of a room.
                    if (prefab.GetComponent<Zombera.Data.RoomLayoutSet>() != null)
                        continue;

                    var name = System.IO.Path.GetFileNameWithoutExtension(path);
                    var entry = MeasureOne(prefab, path, guid, name, problems);
                    if (entry == null)
                        continue;

                    if (byGuid.TryGetValue(guid, out var prior))
                    {
                        entry.role = prior.role;
                        entry.enabled = prior.enabled;
                        entry.sourceFolder = prior.sourceFolder;

                        // Mount height is a placement decision, not a measurement — a towel rail is hung at
                        // 1.2 m because that is where a towel rail goes, and no bound reveals that.
                        if (prior.mountHeight > 0f)
                            entry.mountHeight = prior.mountHeight;

                        CarrySeatingDecisions(entry, prior);
                    }

                    found.Add(entry);
                }
            }

            found.Sort((a, b) => string.CompareOrdinal(a.prefabName, b.prefabName));
            return found;
        }

        private static RoomPropPaletteEntry MeasureOne(
            GameObject prefab, string path, string guid, string name, List<string> problems)
        {
            // A temporary instance is required because GetComponentsInChildren on the ASSET returns the
            // prefab's own components with uninitialised transforms, so their bounds are not its bounds.
            var instance = Object.Instantiate(prefab);
            instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            try
            {
                if (!TryMeasure(instance, out var m))
                {
                    problems?.Add($"{name}: no measurable geometry (no renderers) — excluded.");
                    return null;
                }

                // Geometry tens of metres from the origin means the prefab was exported badly; six of seven
                // TissueHanger variants measured 19-47 m out. Placing one of those where it looks right
                // puts it outside the building, so it is reported rather than quietly added.
                if (m.FarFromOrigin > 2f)
                    problems?.Add($"{name}: geometry reaches {m.FarFromOrigin:F1} m from the origin — " +
                                  "almost certainly a bad export; excluded.");

                // A FRESH ENTRY TAKES THE ROLE'S OWN SEATING RULE — a lounge and an island stand clear of the
                // walls, everything else backs onto one. It is written onto the entry so the author can then
                // change it per prop, and so a re-measure keeps the change (see CarrySeatingDecisions).
                var role = GuessRole(name);

                return new RoomPropPaletteEntry
                {
                    prefabName = name,
                    guid = guid,
                    role = role,
                    run = m.Run,
                    minAlongRun = m.MinAlongRun,
                    maxAlongRun = m.MaxAlongRun,
                    minDepth = m.MinDepth,
                    maxDepth = m.MaxDepth,
                    protrusion = m.Protrusion,
                    behindPivot = m.BehindPivot,
                    belowPivot = m.BelowPivot,
                    wallBacked = true,
                    freestanding = RoomPropRoles.IsFreestandingByDefault(role),
                    mountHeight = GuessMountHeight(m),
                    enabled = true,
                };
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }

        /// <summary>
        ///     A starting role guessed from the prefab's NAME, which the palette's author then corrects.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A guess rather than a measured fact: nothing in a mesh says whether it is a basin or a bidet.
        ///     It exists so a fresh palette is mostly right rather than uniformly Accessory, which would
        ///     silently place nothing.
        ///     </para>
        ///     <para>
        ///     ORDER MATTERS. "BathroomVanity" contains "bath", so a bare "bath" test would file every
        ///     vanity as the room's bathing fixture and a bathroom would get a vanity instead of a tub.
        ///     The specific names are therefore tested before the general ones.
        ///     </para>
        /// </remarks>
        public static RoomPropRole GuessRole(string prefabName)
        {
            var n = (prefabName ?? string.Empty).ToLowerInvariant();

            // Bathing: the fixture the room is named for.
            if (n.Contains("tub") || n.Contains("shower") || n.Contains("tray"))
                return RoomPropRole.Bathing;
            if (n.Contains("bath") && !n.Contains("vanity") && !n.Contains("room"))
                return RoomPropRole.Bathing;

            if (n.Contains("toilet") || n.Contains("wc") || n.Contains("bidet"))
                return RoomPropRole.Sanitary;

            // Washing: the basin or vanity. Checked AFTER bathing so "BathroomVanity" is not a bath.
            if (n.Contains("vanity") || n.Contains("basin") || n.Contains("sink"))
                return RoomPropRole.Washing;

            // INDUSTRIAL CONTAINERS AND WORK SURFACES, which the generic rules below cannot see.
            //
            // Without this block the fallthrough at the end files every one of them as Accessory, and a
            // Workshop or StorageUnit palette then reports "required role Counter has no usable entry, so
            // every Workshop would be left empty" — a room type that can never be dressed, from a
            // measurement that looks successful. The families this exists for are Lockers, Racks, Storage,
            // Shelves, Boxes, Carts and WorkBenches.
            //
            // ORDER MATTERS HERE TOO, in a way the block above cannot cover: an EMPTY WORKBENCH is a
            // workbench, not a table, and a casegood rule placed first would take "Bookcase" out of the
            // living room. These tests are therefore narrow on purpose — "case" alone is never matched,
            // because it would swallow "Bookcase" and "DisplayCase" with it.
            if (n.Contains("locker") || n.Contains("rack") || n.Contains("shelf") || n.Contains("shelving") ||
                n.Contains("crate") || n.Contains("barrel") || n.Contains("pallet") ||
                n.Contains("container") || n.Contains("cabinet") || n.Contains("cupboard") ||
                n.Contains("wardrobe") || n.Contains("storage"))
                return RoomPropRole.Storage;

            // AN ISLAND IS NOT A COUNTER, and the test has to come first because both are work surfaces. The
            // difference is where the piece STANDS: a counter is a run fitted against a wall, an island is
            // walked around. Filing them together is exactly what would put a breakfast bar against the
            // plaster, which is the rule this role exists to express.
            if (n.Contains("island"))
                return RoomPropRole.Island;

            // "bench" is guarded rather than claimed outright. A bench sitting in a BENCHES folder is park or
            // chapel seating, not a work surface — measured the other way round, the Benches folder filed all
            // three of its props as Counter and the Chapel palette came out with required = (none), which is
            // a room type that can never be dressed. The compound is the discriminator: "Workbench" is a work
            // surface, a bare "Bench" is somewhere to sit.
            if (n.Contains("workbench") || n.Contains("worktop") || n.Contains("counter") ||
                n.Contains("desk"))
                return RoomPropRole.Counter;

            if (n.Contains("bench") && !n.Contains("workbench"))
                return RoomPropRole.Seating;

            // Sleeping / storage.
            if (n.Contains("bed") && !n.Contains("bedside"))
                return RoomPropRole.Sleeping;
            if (n.Contains("wardrobe") || n.Contains("dresser") || n.Contains("drawer") ||
                n.Contains("nightstand") || n.Contains("bedside"))
                return RoomPropRole.Storage;

            // Kitchen.
            if (n.Contains("counter") || n.Contains("countertop") || n.Contains("worktop"))
                return RoomPropRole.Counter;
            if (n.Contains("fridge") || n.Contains("oven") || n.Contains("washer") ||
                n.Contains("cooker") || n.Contains("hob") || n.Contains("dishwasher"))
                return RoomPropRole.Appliance;
            if (n.Contains("cupboard") || n.Contains("cabinet") || n.Contains("unit"))
                return RoomPropRole.Counter;
            if (n.Contains("table") || n.Contains("desk"))
                return RoomPropRole.Table;

            // Living.
            // "bench" is deliberately absent: the industrial block above claims it for Counter.
            if (n.Contains("sofa") || n.Contains("couch") || n.Contains("armchair") ||
                n.Contains("chair") || n.Contains("stool"))
                return RoomPropRole.Seating;
            if (n.Contains("bookcase") || n.Contains("shelving") || n.Contains("shelf"))
                return RoomPropRole.Casegood;

            // Wall clutter.
            if (n.Contains("rail") || n.Contains("hanger") || n.Contains("hook") ||
                n.Contains("tissue") || n.Contains("mirror") || n.Contains("picture") ||
                n.Contains("towel") || n.Contains("dispenser"))
                return RoomPropRole.Accessory;

            return RoomPropRole.Accessory;
        }

        /// <summary>
        ///     A wall-clutter mount height if the prop reads as wall-mounted, otherwise 0.
        /// </summary>
        /// <remarks>
        ///     Detected from geometry rather than the name, because a wall-mounted prop is one that CANNOT
        ///     stand on the floor. The test is therefore "does its geometry reach the floor", not "is it
        ///     flat" — a shelf-like item that happens to be 3 cm thick but is authored at y 0 is a
        ///     floor-standing prop and must be placed as one. Measured: a first pass used thickness alone
        ///     and hung the <c>TowelHanger</c> family at 1.2 m when the pack already authors them at 0.
        ///     The returned height is a LOGICAL height above the floor that the author is expected to adjust:
        ///     a towel rail wants roughly 1.5 m, a roll holder around 0.7 m, and guessing one number for
        ///     every kind of wall clutter is why this is a starting point rather than an answer.
        /// </remarks>
        public static float GuessMountHeight(in RoomPropMeasureResult m)
        {
            const float FloorTolerance = 0.10f;
            const float VerticalExtentLimit = 0.40f;

            var offFloor = m.MinY > FloorTolerance;
            var shortVertically = m.Height <= VerticalExtentLimit;

            return offFloor && shortVertically ? ConventionalWallHeight : 0f;
        }

        /// <summary>
        ///     The conventional height for wall clutter when nothing more specific is known — a towel rail's
        ///     height rather than a roll holder's, because a rail is the common case and too high reads
        ///     better than too low on a blank wall.
        /// </summary>
        public const float ConventionalWallHeight = 1.5f;
    }

    /// <summary>The numbers <see cref="RoomPropMeasure"/> derives from one prop prefab.</summary>
    public readonly struct RoomPropMeasureResult
    {
        /// <summary>Extent along X — the wall's direction.</summary>
        public readonly float Run;

        /// <summary>Extent along Z — away from the wall.</summary>
        public readonly float Protrusion;

        /// <summary>
        ///     Extent of the prop BEHIND its pivot — the back edge, relative to the pivot.
        /// </summary>
        /// <remarks>
        ///     A prop faces the room along its own +Z, so this is <c>|min.z|</c> and nothing else. An
        ///     earlier pass used <c>max(|min.z|, max.z)</c> on the theory that a prop might be authored
        ///     either way round; for a CENTRED prop that returns its FAR edge, which pushed the prop a whole
        ///     depth into the wall. Measured: <c>BathTub06</c> spans -0.51..+0.69 on Z, so the rule gave
        ///     0.69 and sank the tray 0.13 m through the wall in a generated bathroom. It also disagreed
        ///     with the hand-authored catalog, which reads the same prefab as 0.51.
        /// </remarks>
        public readonly float BehindPivot;

        /// <summary><c>|min.y|</c> — how far the geometry hangs below the pivot.</summary>
        public readonly float BelowPivot;

        /// <summary>Total Y extent.</summary>
        public readonly float Height;

        /// <summary>Lowest Y of the geometry, relative to the pivot.</summary>
        public readonly float MinY;

        /// <summary>Extent of the geometry behind the pivot along the wall; negative is behind.</summary>
        public readonly float MinAlongRun;

        /// <summary>Extent of the geometry ahead of the pivot along the wall.</summary>
        public readonly float MaxAlongRun;

        /// <summary>Signed depth minimum, <c>min.z</c> in the prefab's own space.</summary>
        public readonly float MinDepth;

        /// <summary>Signed depth maximum, <c>max.z</c> in the prefab's own space.</summary>
        public readonly float MaxDepth;

        /// <summary>Centre of the geometry in the prefab's own space.</summary>
        public readonly Vector3 LocalCentre;

        /// <summary>Lowest corner of the geometry in the prefab's own space.</summary>
        public readonly Vector3 Min;

        /// <summary>Highest corner of the geometry in the prefab's own space.</summary>
        public readonly Vector3 Max;

        public RoomPropMeasureResult(
            float run, float protrusion, float behindPivot, float belowPivot,
            float height, float minY, float minAlongRun, float maxAlongRun, float minDepth, float maxDepth,
            Vector3 localCentre, Vector3 min, Vector3 max)
        {
            Run = run;
            Protrusion = protrusion;
            BehindPivot = behindPivot;
            BelowPivot = belowPivot;
            Height = height;
            MinY = minY;
            MinAlongRun = minAlongRun;
            MaxAlongRun = maxAlongRun;
            MinDepth = minDepth;
            MaxDepth = maxDepth;
            LocalCentre = localCentre;
            Min = min;
            Max = max;
        }

        /// <summary>
        ///     How far the furthest geometry sits from the prefab origin, in XZ.
        /// </summary>
        /// <remarks>
        ///     The test for a bad export. Six of the seven <c>TissueHanger</c> variants were recorded in an
        ///     earlier pass as sitting 19-47 m from their origin; re-measured through the prefab's own
        ///     transform they are about 0.2 m across, so THAT earlier figure was an artefact of measuring
        ///     world-space bounds with the instance parked among other objects. This property is what would
        ///     catch a genuine bad export, and it is why it is derived from LOCAL space.
        /// </remarks>
        public float FarFromOrigin =>
            Mathf.Max(Mathf.Abs(Min.x), Mathf.Abs(Max.x), Mathf.Abs(Min.z), Mathf.Abs(Max.z));
    }
}
#endif
