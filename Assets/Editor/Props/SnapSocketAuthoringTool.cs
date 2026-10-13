#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.BuildingSystem;

namespace Zombera.Editor
{
    /// <summary>
    ///     Authors the three snap sockets on the kitchen cabinet variants, so a run of cupboards can be assembled
    ///     by SOCKET MATING instead of by measuring renderer bounds at placement time.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THREE SOCKETS, ALL ON THE FLOOR AND BACK DATUMS:
    ///     <list type="bullet">
    ///     <item><description><c>SnapSocket_Left</c> at (minX, floorY, backZ), forward −X — the run's low end.</description></item>
    ///     <item><description><c>SnapSocket_Right</c> at (maxX, floorY, backZ), forward +X — the run's high end.</description></item>
    ///     <item><description><c>SnapSocket_Back</c> at (centreX, floorY, backZ), forward OUT through the wall face.</description></item>
    ///     </list>
    ///     Left and Right share the floor and back datums, so mating two props lines their floors and their backs
    ///     up whatever their widths or heights. Back is what says which of the two long faces is the wall face,
    ///     which Left/Right cannot answer for a single piece.
    ///     </para>
    ///     <para>
    ///     THE SOCKETS ARE NOT AT <c>±halfWidth</c>, and that matters more here than it did for the fence and
    ///     wall-rail kits. Those importers pass in <c>±pitch/2</c> because their pieces have a centred pivot. A
    ///     kitchen cabinet does not: its origin sits ON the right-hand side face at floor level and the body
    ///     extends in −X, so copying the fence rule would put the right socket 210 mm outside the real face and
    ///     overlap every joint in the run by half a cabinet.
    ///     </para>
    ///     <para>
    ///     THE FACING IS DECLARED, THEN CHECKED. Which end is the back cannot be derived from the bounds — these
    ///     cabinets span -0.053..+0.547 along Z, which is nearly the whole depth on the +Z side and says nothing
    ///     about where the doors are. It is declared per prefab below and then CROSS-CHECKED against a part that
    ///     only exists on the front face (a door or drawer), so that a prefab whose declared facing is wrong
    ///     fails loudly here instead of being seated backwards in silence.
    ///     </para>
    /// </remarks>
    public static class SnapSocketAuthoringTool
    {
        /// <summary>
        ///     A prop to author, and which way its front faces.
        /// </summary>
        /// <remarks>
        ///     <c>FrontFacesNegativeZ</c> is the same datum as the room palette's <c>frontIsNegativeZ</c>, and it
        ///     should agree with it. Every cabinet measured so far faces −Z: the door slab is the min-Z end.
        /// </remarks>
        private readonly struct Target
        {
            public readonly string Path;
            public readonly bool FrontFacesNegativeZ;

            /// <summary>
            ///     True for a unit that turns a run through 90 degrees, which gets two extra sockets on its front
            ///     face so an L can be built turning either way.
            /// </summary>
            public readonly bool IsCorner;

            public Target(string path, bool frontFacesNegativeZ, bool isCorner = false)
            {
                Path = path;
                FrontFacesNegativeZ = frontFacesNegativeZ;
                IsCorner = isCorner;
            }
        }

        /// <summary>
        ///     Every cabinet in the kitchen folder — base and wall, straight and corner.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     SCANNED, NOT LISTED. There are 70 of them (seven style families, each with four base straights, a
        ///     base sink, a base corner, three wall straights and a wall corner), and a hand-written list of 70
        ///     paths is a list that goes stale the moment a style is added. Everything the authoring needs is
        ///     already in the name: <c>CabinetBase_</c> / <c>CabinetWall_</c> is the stance, and <c>Corner</c> is
        ///     what decides whether the piece turns a run and so needs the extra front and wall sockets.
        ///     </para>
        ///     <para>
        ///     The facing is NOT in the name and is not derivable from the bounds either — it is declared as −Z
        ///     for every piece and then CROSS-CHECKED against a part that only exists on the front face. A piece
        ///     whose geometry contradicts the declaration is refused rather than written.
        ///     </para>
        ///     <para>
        ///     Sorted by path so a run produces a stable report rather than one that reorders itself.
        ///     </para>
        /// </remarks>
        private static Target[] BuildTargets()
        {
            var targets = new List<Target>(80);

            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { KitchenFolder }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var name = System.IO.Path.GetFileNameWithoutExtension(path);

                if (!name.StartsWith(BasePrefix, System.StringComparison.Ordinal) &&
                    !name.StartsWith(WallPrefix, System.StringComparison.Ordinal))
                    continue;

                var isCorner = name.IndexOf("Corner", System.StringComparison.OrdinalIgnoreCase) >= 0;
                targets.Add(new Target(path, true, isCorner));
            }

            targets.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
            return targets.ToArray();
        }

        private const string KitchenFolder = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen";
        private const string BasePrefix = "CabinetBase_";
        private const string WallPrefix = "CabinetWall_";

        /// <summary>Parts that exist only on the front face, most specific first.</summary>
        private static readonly string[] FrontMarkers =
            { "Drawer", "Seat", "Cover", "Lid", "Handle", "Knob", "Door" };

        /// <summary>How close a part's edge must be to the cabinet's own extreme to count as touching it.</summary>
        private const float ExtremeTolerance = 0.005f;

        /// <summary>
        ///     How far each run-axis socket is pulled INSIDE its face. Two mated cabinets therefore
        ///     interpenetrate by <b>2 × this</b>, which is 10 mm as authored.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE DEPTH IS SET BY THE COUNTERTOP, NOT BY THE CARCASS. Every cabinet carries its OWN worktop
        ///     slab, so a run of four butts four tops together, and each slab has an edge profile. The joint
        ///     line stays visible until the overlap is deep enough to bury that edge under the neighbouring
        ///     slab's flat top. 1 mm does nothing; 10 mm clears it. That is a modelling property of these
        ///     prefabs — a run really wants ONE worktop cut to length, which is what a real kitchen gets.
        ///     </para>
        ///     <para>
        ///     IT IS ALSO WHY 1 mm LOOKED HARMLESS AND WAS NOT. A sweep of 0-5 mm of extra overlap measured no
        ///     change at all, which read as "overlap is not the lever". It was the wrong conclusion from a
        ///     correct measurement: the sweep simply never reached the depth where the edge disappears.
        ///     </para>
        ///     <para>
        ///     ONLY THE RUN AXIS MOVES. The floor and back datums stay exactly on the measured faces, so an
        ///     overlap can never push a cabinet into the wall or through the floor.
        ///     </para>
        ///     <para>
        ///     THE COST IS REAL. The run's pitch becomes the cabinet width MINUS the overlap (0.4207 - 0.010 =
        ///     0.4107 m), so an N-cabinet run is 10 mm shorter per joint than its true footprint, and the
        ///     carcass side panels interpenetrate. That is deliberate: the sockets carry the EFFECTIVE pitch, so
        ///     <c>TryGetRunPitch</c> and <c>FitCount</c> need no change and every caller inherits the
        ///     compensation without knowing about it. Keep the value in one place — it is a fudge against a
        ///     model detail, and it should be deleted the day a run gets a single continuous worktop.
        ///     </para>
        /// </remarks>
        private const float RunAxisSocketInset = 0.005f;

        /// <summary>
        ///     How far a corner unit's FRONT-face sockets are pulled inside that face. The SAME as the run inset,
        ///     because a turn joint is built exactly like a straight one — see
        ///     <see cref="WriteCornerFrontSockets" />.
        /// </summary>
        private const float TurnSocketInset = 0.005f;

        [MenuItem(MenuPaths.WorldProps + "Add Snap Sockets to Kitchen Cabinets", priority = -900)]
        private static void AddSnapSocketsToKitchenCabinets()
        {
            Debug.Log(Run());
        }

        /// <summary>
        ///     Authors all three sockets on every target and returns a report. Public so a script can drive it
        ///     headlessly, which is how it is verified.
        /// </summary>
        public static string Run()
        {
            var report = new StringBuilder(16384);
            var targets = BuildTargets();
            var updated = 0;
            var refused = 0;

            foreach (var target in targets)
                if (AuthorOne(target, report))
                    updated++;
                else
                    refused++;

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            report.Insert(0, $"[SnapSocketAuthoringTool] {updated} of {targets.Length} prefabs updated, " +
                             $"{refused} refused.\n");
            return report.ToString();
        }

        /// <summary>Describes every prefab this tool authors, so a run can be checked from disk afterwards.</summary>
        public static string DescribeAll()
        {
            var paths = new List<string>(32);
            foreach (var target in BuildTargets()) paths.Add(target.Path);
            return Describe(paths);
        }

        /// <summary>
        ///     Loads one prefab, authors the sockets from its measured geometry, saves it, and confirms the prefab
        ///     VARIANT link survived the round trip.
        /// </summary>
        private static bool AuthorOne(Target target, StringBuilder report)
        {
            var path = target.Path;
            report.Append("=== ").AppendLine(path);

            var contents = PrefabUtility.LoadPrefabContents(path);
            if (contents == null)
            {
                report.AppendLine("  !! could not load");
                return false;
            }

            try
            {
                var root = contents.transform;

                if (!TryMeasureRootLocalBounds(root, out var bounds))
                {
                    report.AppendLine("  !! no renderers, cannot measure");
                    return false;
                }

                var measured = MeasureFrontFacing(contents);
                var agrees = measured == null || measured.Value == target.FrontFacesNegativeZ;
                report.AppendLine($"  declared front={(target.FrontFacesNegativeZ ? "-Z" : "+Z")}  " +
                                  $"measured={(measured == null ? "undeterminable" : measured.Value ? "-Z" : "+Z")}  " +
                                  $"{(agrees ? "AGREE" : "*** DISAGREE ***")}");

                if (!agrees)
                {
                    report.AppendLine("  !! refusing to author: the declared facing contradicts the geometry");
                    return false;
                }

                if (target.IsCorner && !VerifyCornerNotch(contents, target, report)) return false;

                var floorY = bounds.min.y;
                // The back plane is the end the doors are NOT on.
                var backZ = target.FrontFacesNegativeZ ? bounds.max.z : bounds.min.z;
                var backForward = target.FrontFacesNegativeZ ? Vector3.forward : Vector3.back;

                // Run-axis sockets sit INSIDE their faces by half the overlap each, so a mated joint
                // interpenetrates by the full overlap. Y and Z are untouched: the floor and back datums stay
                // exactly on the measured faces.
                WriteSocket(root, PropSnapSockets.SocketLeft,
                    new Vector3(bounds.min.x + RunAxisSocketInset, floorY, backZ),
                    Quaternion.Euler(0f, -90f, 0f), report);
                WriteSocket(root, PropSnapSockets.SocketRight,
                    new Vector3(bounds.max.x - RunAxisSocketInset, floorY, backZ),
                    Quaternion.Euler(0f, 90f, 0f), report);
                WriteSocket(root, PropSnapSockets.SocketBack,
                    new Vector3((bounds.min.x + bounds.max.x) * 0.5f, floorY, backZ),
                    Quaternion.LookRotation(backForward, Vector3.up), report);

                if (target.IsCorner) WriteCornerFrontSockets(root, bounds, floorY, backZ, report);

                report.AppendLine($"  run-axis overlap = {RunAxisSocketInset * 2000f:F2} mm " +
                                  $"(each socket {RunAxisSocketInset * 1000f:F2} mm inside its face)");

                var saved = PrefabUtility.SaveAsPrefabAsset(contents, path, out var success);
                if (!success || saved == null)
                {
                    report.AppendLine("  !! save failed");
                    return false;
                }

                report.AppendLine($"  saved. type={PrefabUtility.GetPrefabAssetType(saved)}");

                if (PropSnapSockets.TryGetRunPitch(saved.transform, out var pitch))
                    report.AppendLine($"  pitch (socket span, root-local) = {pitch:F4} m");
                else
                    report.AppendLine("  !! pitch unreadable after save");

                return true;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        /// <summary>
        ///     The two FRONT-face sockets of a corner unit, one at each end of the face.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE TURN INSET IS THE SAME 5 mm AS THE RUN INSET, and the reason is worth stating because the
        ///     opposite was assumed first. A turn joint is put together exactly like a straight one: each side
        ///     pulls its socket 5 mm inside its own face and the two together give 10 mm. The mating partner
        ///     DOES contribute here — a cabinet's body extends 5 mm past its own Left socket — so doubling the
        ///     corner's inset to 10 mm produced a measured 15 mm overlap instead of 10 mm. The number in the
        ///     L-turn report is what caught it.
        ///     </para>
        ///     <para>
        ///     WHY THE X IS THE UNIT'S OWN EDGE, NOT ITS MIDDLE. The perpendicular run's back plane has to end
        ///     up flush with the same wall this corner is standing against. That plane is the corner's wall-side
        ///     edge, so the socket has to sit exactly on it — putting it mid-face would seat the whole
        ///     perpendicular run off the wall by half the corner unit's width.
        ///     </para>
        ///     <para>
        ///     Both ends get one because which end is the wall side depends on which way the L turns.
        ///     </para>
        /// </remarks>
        private static void WriteCornerFrontSockets(Transform root, Bounds bounds, float floorY, float backZ,
            StringBuilder report)
        {
            // The front face is the end the doors are on, which is where the back plane is not.
            var frontZ = Mathf.Abs(backZ - bounds.max.z) < 1e-5f ? bounds.min.z : bounds.max.z;
            var inward = Mathf.Sign(backZ - frontZ);
            var turnZ = frontZ + inward * TurnSocketInset;

            WriteSocket(root, PropSnapSockets.SocketFrontLeft,
                new Vector3(bounds.min.x, floorY, turnZ), Quaternion.LookRotation(Vector3.back, Vector3.up),
                report);
            WriteSocket(root, PropSnapSockets.SocketFrontRight,
                new Vector3(bounds.max.x, floorY, turnZ), Quaternion.LookRotation(Vector3.back, Vector3.up),
                report);

            // The two WALL faces. On the face itself, with no inset: these are datums for seating the piece
            // against the room, not mating planes for an overlap, so they must sit exactly on the face.
            var midZ = (bounds.min.z + bounds.max.z) * 0.5f;
            WriteSocket(root, PropSnapSockets.SocketWallLeft,
                new Vector3(bounds.min.x, floorY, midZ), Quaternion.LookRotation(Vector3.left, Vector3.up),
                report);
            WriteSocket(root, PropSnapSockets.SocketWallRight,
                new Vector3(bounds.max.x, floorY, midZ), Quaternion.LookRotation(Vector3.right, Vector3.up),
                report);

            report.AppendLine($"  corner turn inset = {TurnSocketInset * 1000f:F2} mm " +
                              $"({TurnSocketInset * 2f * 1000f:F2} mm overlap, twice the run inset because the " +
                              "mating partner contributes none along this axis)");
            report.AppendLine("  corner wall sockets: on the face, no inset — two of them, because a corner " +
                              "touches two walls and one socket leaves it free to slide");
        }

        /// <summary>
        ///     Adds or repositions one socket, always as a DIRECT child of the prefab root: the project's
        ///     placers resolve sockets with <c>prefab.transform.Find</c>, which does not search the child that
        ///     holds the model.
        /// </summary>
        private static void WriteSocket(Transform root, string name, Vector3 localPosition,
            Quaternion localRotation, StringBuilder report)
        {
            var existing = root.Find(name);
            var socket = existing != null ? existing : new GameObject(name).transform;
            if (existing == null) socket.SetParent(root, false);

            socket.localPosition = localPosition;
            socket.localRotation = localRotation;
            socket.localScale = Vector3.one;

            report.AppendLine($"  {name} {(existing == null ? "added" : "set")} at " +
                              $"({localPosition.x:F4}, {localPosition.y:F4}, {localPosition.z:F4}) " +
                              $"fwd={socket.forward}");
        }

        /// <summary>
        ///     Which local Z the front is on, from a part that only exists on the front face.
        /// </summary>
        /// <remarks>
        ///     Measured from WHICH EXTREME OF THE CABINET THE PART TOUCHES, not from its centre: a drawer's
        ///     bounds are the drawer box, which spans from the front face back into the carcass, so its centre
        ///     lands mid-cabinet and reads the wrong way. A part that touches one extreme and not the other is
        ///     what settles it; one touching both (a carcass) or neither (an inset box) is skipped.
        ///     Returns null when nothing is informative, which is reported rather than guessed.
        /// </remarks>
        private static bool? MeasureFrontFacing(GameObject prefab)
        {
            var root = prefab.transform;
            if (!TryMeasureRootLocalBounds(root, out var cabinetBounds)) return null;

            foreach (var token in FrontMarkers)
                foreach (var renderer in prefab.GetComponentsInChildren<Renderer>(true))
                {
                    if (renderer.name.IndexOf(token, System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (!TryMeasureRootLocalBounds(renderer, root, out var partBounds)) continue;

                    var touchesFrontExtreme =
                        Mathf.Abs(partBounds.min.z - cabinetBounds.min.z) <= ExtremeTolerance;
                    var touchesBackExtreme =
                        Mathf.Abs(partBounds.max.z - cabinetBounds.max.z) <= ExtremeTolerance;

                    if (touchesFrontExtreme == touchesBackExtreme) continue;
                    return touchesFrontExtreme;
                }

            return null;
        }

        /// <summary>
        ///     Bounds in ROOT-LOCAL space. <c>Renderer.bounds</c> is a world-space AABB and the cabinet models
        ///     carry a 100× import scale, so the corners are walked through each renderer's own matrix into the
        ///     root's space — reading world bounds directly would report the scale, not the cabinet.
        /// </summary>
        private static bool TryMeasureRootLocalBounds(Transform root, out Bounds bounds)
        {
            bounds = default;

            var renderers = root.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return false;

            var toRoot = root.worldToLocalMatrix;
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

            foreach (var renderer in renderers)
            {
                var local = renderer.localBounds;
                var toRootFromRenderer = toRoot * renderer.transform.localToWorldMatrix;

                for (var corner = 0; corner < 8; corner++)
                {
                    var point = new Vector3(
                        (corner & 1) == 0 ? local.min.x : local.max.x,
                        (corner & 2) == 0 ? local.min.y : local.max.y,
                        (corner & 4) == 0 ? local.min.z : local.max.z);

                    var inRoot = toRootFromRenderer.MultiplyPoint3x4(point);
                    min = Vector3.Min(min, inRoot);
                    max = Vector3.Max(max, inRoot);
                }
            }

            bounds.SetMinMax(min, max);
            return true;
        }

        private static bool TryMeasureRootLocalBounds(Renderer renderer, Transform root, out Bounds bounds)
        {
            bounds = default;

            var local = renderer.localBounds;
            var matrix = root.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

            for (var corner = 0; corner < 8; corner++)
            {
                var point = new Vector3(
                    (corner & 1) == 0 ? local.min.x : local.max.x,
                    (corner & 2) == 0 ? local.min.y : local.max.y,
                    (corner & 4) == 0 ? local.min.z : local.max.z);

                var inRoot = matrix.MultiplyPoint3x4(point);
                min = Vector3.Min(min, inRoot);
                max = Vector3.Max(max, inRoot);
            }

            bounds.SetMinMax(min, max);
            return true;
        }

        /// <summary>
        ///     Confirms a corner unit's declared facing against its plan notch, and reports which X face is the
        ///     wall face. Returns false when the geometry contradicts the declaration.
        /// </summary>
        private static bool VerifyCornerNotch(GameObject prefab, Target target, StringBuilder report)
        {
            if (!TryFindNotch(prefab, out var notchX, out var notchZ))
            {
                report.AppendLine("  !! corner: no single empty plan corner — cannot verify the wall sides");
                return false;
            }

            var wallX = notchX < 0 ? "X+" : "X-";
            var wallZ = notchZ < 0 ? "Z+" : "Z-";
            var wallSocket = notchX < 0 ? PropSnapSockets.SocketWallRight : PropSnapSockets.SocketWallLeft;

            report.AppendLine($"  corner notch at (X{(notchX < 0 ? "-" : "+")}, Z{(notchZ < 0 ? "-" : "+")}) " +
                              $"-> room-facing corner, so the WALL faces are {wallX} and {wallZ}, and the " +
                              $"X-side wall socket is {wallSocket}");

            // Front at -Z means the room-facing corner must be at Z-min, so the notch must be there too.
            var expectedNotchZ = target.FrontFacesNegativeZ ? -1 : 1;
            if (notchZ == expectedNotchZ) return true;

            report.AppendLine("  !! refusing to author: the notch is on the BACK side, so the declared front is " +
                              "the wrong way round");
            return false;
        }

        /// <summary>
        ///     Which plan corner of a corner unit is EMPTY. Returns the sign of that corner's X and Z (−1 for the
        ///     low end, +1 for the high end), or false when no corner is empty.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE NOTCH IS WHAT A CORNER UNIT CANNOT FAKE, and it is why a corner can now be verified like a
        ///     straight cabinet is. The bounds are a square, so they say nothing; and the mesh has no door,
        ///     drawer or handle part to measure a front from, so the facing had to be declared and trusted.
        ///     </para>
        ///     <para>
        ///     The plan is a square with one corner cut away, and that cut is at the corner where the two
        ///     ROOM-FACING faces meet — so the two faces opposite it, one per axis, are the WALL faces. Measured
        ///     on <c>CabinetBase_ACorner01</c>: the notch is at (X-min, Z-min), and with the back plane on +Z
        ///     that puts the room-facing corner at (−X, −Z), so the wall faces are +X and +Z. Those are exactly
        ///     the faces <c>SnapSocket_Back</c> and <c>SnapSocket_WallRight</c> sit on, which is the check.
        ///     </para>
        ///     <para>
        ///     Sampled at the four plan corners of the bounds rather than rasterised: four point-in-mesh tests
        ///     answer the only question being asked, and a full grid would be a lot of work to read one bit per
        ///     corner.
        ///     </para>
        /// </remarks>
        private static bool TryFindNotch(GameObject prefab, out int signX, out int signZ)
        {
            signX = 0;
            signZ = 0;

            var root = prefab.transform;
            var triangles = new List<Vector3>(4096);
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

            var toRoot = root.worldToLocalMatrix;
            foreach (var filter in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = filter.sharedMesh;
                if (mesh == null) continue;

                var matrix = toRoot * filter.transform.localToWorldMatrix;
                var vertices = mesh.vertices;
                var indices = mesh.triangles;

                for (var i = 0; i + 2 < indices.Length; i += 3)
                    for (var k = 0; k < 3; k++)
                    {
                        var v = matrix.MultiplyPoint3x4(vertices[indices[i + k]]);
                        triangles.Add(v);
                        min = Vector3.Min(min, v);
                        max = Vector3.Max(max, v);
                    }
            }

            if (triangles.Count == 0) return false;

            // 12% in from each corner: inside the notch, clear of its edges.
            var insetX = (max.x - min.x) * 0.12f;
            var insetZ = (max.z - min.z) * 0.12f;

            var found = 0;
            foreach (var sx in new[] { -1, 1 })
            foreach (var sz in new[] { -1, 1 })
            {
                var x = sx < 0 ? min.x + insetX : max.x - insetX;
                var z = sz < 0 ? min.z + insetZ : max.z - insetZ;
                if (ContainsInPlan(triangles, x, z)) continue;

                signX = sx;
                signZ = sz;
                found++;
            }

            return found == 1;
        }

        private static bool ContainsInPlan(List<Vector3> triangles, float x, float z)
        {
            for (var i = 0; i < triangles.Count; i += 3)
            {
                var a = triangles[i];
                var b = triangles[i + 1];
                var c = triangles[i + 2];

                var d1 = (x - b.x) * (a.z - b.z) - (a.x - b.x) * (z - b.z);
                var d2 = (x - c.x) * (b.z - c.z) - (b.x - c.x) * (z - c.z);
                var d3 = (x - a.x) * (c.z - a.z) - (c.x - a.x) * (z - a.z);

                if (d1 < 0f || d2 < 0f || d3 < 0f)
                {
                    if (d1 > 0f || d2 > 0f || d3 > 0f) continue;
                }

                return true;
            }

            return false;
        }

        /// <summary>Folds the authored sockets and measured bounds of a prefab into a readable report.</summary>
        public static string Describe(IEnumerable<string> prefabPaths)
        {
            var report = new StringBuilder(2048);

            foreach (var path in prefabPaths)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                report.Append("=== ").AppendLine(path);
                if (prefab == null)
                {
                    report.AppendLine("  !! not found");
                    continue;
                }

                if (!TryMeasureRootLocalBounds(prefab.transform, out var bounds))
                {
                    report.AppendLine("  !! no renderers");
                    continue;
                }

                report.AppendLine($"  size={bounds.size:F4} min={bounds.min:F4} max={bounds.max:F4}");
                report.AppendLine($"  type={PrefabUtility.GetPrefabAssetType(prefab)}");
                report.AppendLine($"  pitch={ReportPitch(prefab.transform)}");
                report.AppendLine($"  front={(MeasureFrontFacing(prefab) == true ? "-Z" : "?")}");

                // ALL SIX ARE REPORTED, not just the straight three. Listing only Left/Right/Back made the
                // verification unable to confirm the corner sockets existed — a count of "corners with wall
                // sockets" came back 0 on a set that had just been authored, which reads as a failure and was
                // really a report that could not see them.
                foreach (var name in new[]
                         {
                             PropSnapSockets.SocketLeft, PropSnapSockets.SocketRight,
                             PropSnapSockets.SocketBack, PropSnapSockets.SocketFrontLeft,
                             PropSnapSockets.SocketFrontRight, PropSnapSockets.SocketWallLeft,
                             PropSnapSockets.SocketWallRight,
                         })
                {
                    var socket = prefab.transform.Find(name);
                    if (socket == null)
                    {
                        // The three every cabinet has; the corner four are expected only on corners.
                        var optional = name != PropSnapSockets.SocketLeft &&
                                       name != PropSnapSockets.SocketRight &&
                                       name != PropSnapSockets.SocketBack;
                        report.AppendLine(optional ? $"  {name}: (not a corner)" : $"  {name}: MISSING");
                        continue;
                    }

                    report.AppendLine($"  {name}: local={socket.localPosition:F4} fwd={socket.forward:F3} " +
                                      $"directChild={socket.parent == prefab.transform}");
                }
            }

            return report.ToString();
        }

        private static string ReportPitch(Transform root) =>
            PropSnapSockets.TryGetRunPitch(root, out var pitch) ? $"{pitch:F4} m" : "UNREADABLE";
    }
}
#endif
