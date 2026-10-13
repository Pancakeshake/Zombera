#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;

namespace Zombera.Editor
{
    /// <summary>
    ///     Builds the kitchen room-layout prefabs under
    ///     <c>Assets/02_Shared/Prefabs/Prop_Placement/Kitchen/</c>.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY THIS IS CODE AND NOT A HAND-DRAGGED SCENE. A layout prefab holds nested prefab instances, and
    ///     every child reference in the saved YAML names the source prefab's internal Transform fileID. A wrong
    ///     fileID does not fail loudly — Unity silently drops the child — so hand-authoring these is a defect
    ///     generator. Driving <see cref="PrefabUtility"/> makes each reference correct by construction, which is
    ///     the same reason <see cref="RoomLayoutPrefabBuilder"/> exists for bathrooms.
    ///     </para>
    ///     <para>
    ///     ANCHOR CONVENTION: the root sits at the CENTRE OF THE ROOM'S INTERIOR with y = 0 at floor level. The
    ///     placer anchors a stamp at the room's centroid and rotates the whole thing onto a wall, so a root
    ///     anywhere else swings the kitchen out of the room the first time it is rotated onto another door wall.
    ///     </para>
    ///     <para>
    ///     POSITIONS COME FROM MEASURED BOUNDS, NEVER FROM PIVOTS. Each module is asked where its geometry
    ///     actually is (see <see cref="KitchenModule"/>) and is then seated against the wall plane and the
    ///     previous module's edge. The measured extents are also what the worktop, the wall units and the hood
    ///     align to, so a module whose mesh is not exactly 0.92 m tall cannot leave a step in the worktop.
    ///     </para>
    ///     <para>
    ///     Runs as an <see cref="EditorJobQueue"/> job rather than inline: <c>SaveAsPrefabAsset</c> is not
    ///     something a tool call should be doing on Unity's main thread (AGENTS.md §9).
    ///     </para>
    /// </remarks>
    public static partial class KitchenLayoutPrefabBuilder
    {
        /// <summary>Where the hand-built module library lives.</summary>
        private const string PropLibrary = "Assets/02_Shared/Prefabs/Props Library/Kitchen";

        /// <summary>Where the built layouts are filed. The room type is read off this path when wiring.</summary>
        private const string OutRoot = "Assets/02_Shared/Prefabs/Prop_Placement/Kitchen";

private const string ReportPath = "artifacts/kitchen-layout-build.txt";

        /// <summary>Generator grid cell, matching <c>ModularSingleLevelHouseGeneratorTool.CellSize</c>.</summary>
        private const float CellSize = 3f;

        /// <summary>
        ///     Gap left between a module's back and the wall it stands against.
        /// </summary>
        /// <remarks>
        ///     MEASURED, not chosen. A cabinet module's back plane sits 0.05 m behind its own origin — every
        ///     member of the library reports <c>min.z = -0.05</c> — and the generator's walls are 0.10 m thick
        ///     with their inner face exactly on the cell boundary. Seating the modules' ORIGINS 0.05 m into the
        ///     room from that face is what leaves their backs flush against it rather than inside it.
        /// </remarks>
        private const float WallClearance = 0.05f;

        /// <summary>Worktop height, measured from the cabinet modules' own geometry.</summary>
        private const float CounterTop = 0.92f;

        /// <summary>Wall-unit origin height. Their own geometry hangs 0.63 m below it, to 1.59 m.</summary>
        private const float UpperHeight = 2.215f;

        /// <summary>How proud of the worktop a sink's rim is seated.</summary>
        private const float SinkRimLift = 0.02f;

        /// <summary>How far a hood's underside is left above its cooktop.</summary>
        private const float HoodUnderside = 0.70f;

        /// <summary>
        ///     Underside height of the generated ceiling, measured in the 4x6 residential building.
        /// </summary>
        /// <remarks>
        ///     Measured, not assumed from the cell: the ceiling slab's underside came out at y = 3.026 rather than
        ///     at the 3.0 cell height, because it is laid ON the wall top rather than flush with it. Checking
        ///     against the real number is what makes "does the tall unit fit" a fact.
        /// </remarks>
        private const float CeilingHeight = 3.026f;

        /// <summary>
        ///     How much two modules may share before it counts as an overlap, in metres.
        /// </summary>
        /// <remarks>
        ///     Non-zero because the modules' own geometry is not exact: a corner unit measures 0.781 where its
        ///     neighbours measure 0.780, and neighbouring meshes legitimately touch. This is the width of the band
        ///     that counts as touching rather than intersecting.
        /// </remarks>
        private const float OverlapTolerance = 0.02f;

        /// <summary>Menu entry for a human. Queues rather than running inline, for the reason above.</summary>
        [MenuItem("Tools/Build/Mod Kits/Prop Tables/Build Kitchen Layouts", priority = -494)]
        private static void BuildFromMenu()
        {
            if (EditorJobQueue.TryBeginImmediate("build kitchen layouts", Run, out var error))
                return;

            EditorUtility.DisplayDialog("Build Kitchen Layouts", "Refused: " + error, "OK");
        }

        /// <summary>Queues the build. Returns null when accepted, else the refusal reason.</summary>
        public static string Queue() =>
            EditorJobQueue.TryBegin("build kitchen layouts", Run, out var error) ? null : error;

        /// <summary>
        ///     Builds the layout, checks it, and saves it ONLY if the check passed.
        /// </summary>
        /// <remarks>
        ///     THE SAVE IS GATED DELIBERATELY. A layout prefab is a deliverable the generator and the placer both
        ///     consume, so writing one that does not fit its room puts a broken arrangement into the asset tree
        ///     where the next run will happily stamp it into every building — and where a later re-run of this
        ///     builder overwrites the evidence. Building and checking are therefore separable from committing:
        ///     a failed check leaves the previous prefab exactly as it was and says why in the report, and the
        ///     fix is a land in the geometry, not a cleanup in the asset tree.
        /// </remarks>
        private static EditorJobResult Run()
        {
            var report = new StringBuilder();
            var saved = new List<string>(Variants.Length);
            var refused = new List<string>(Variants.Length);

            foreach (var variant in Variants)
                BuildAndMaybeSave(variant, report, saved, refused);

            report.Insert(0, $"variants: {saved.Count} saved, {refused.Count} refused\n");
            foreach (var line in saved)
                report.Insert(0, "  SAVED   " + line + "\n");
            foreach (var line in refused)
                report.Insert(0, "  REFUSED " + line + "\n");

            WriteReport(report);

            if (saved.Count == 0)
            {
                Debug.LogWarning("[KitchenLayoutPrefabBuilder] nothing saved.\n" + string.Join("\n", refused));
                return EditorJobResult.Failure(
                    $"no layout passed its own check; NOTHING was saved. See {ReportPath}");
            }

            var text = report.ToString();
            Debug.Log("[KitchenLayoutPrefabBuilder]\n" + text);

            return refused.Count == 0
                ? EditorJobResult.Success(text)
                : EditorJobResult.Success(text + "\n(" + refused.Count + " variant(s) refused; kept off disk.)");
        }

        /// <summary>
        ///     Builds ONE variant, checks it, and saves it only if the check passed.
        /// </summary>
        /// <remarks>
        ///     THE SAVE IS GATED DELIBERATELY. A layout prefab is a deliverable the generator and the placer both
        ///     consume, so writing one that does not fit its room puts a broken arrangement into the asset tree
        ///     where the next run will happily stamp it into every building — and where a later re-run of this
        ///     builder overwrites the evidence. Building and checking are therefore separable from committing: a
        ///     failed check leaves the previous prefab exactly as it was and says why in the report, and the fix
        ///     is a land in the geometry, not a cleanup in the asset tree.
        /// </remarks>
        private static void BuildAndMaybeSave(
            in LayoutVariant variant, StringBuilder report, List<string> saved, List<string> refused)
        {
            report.AppendLine();
            report.AppendLine("================================================================");
            report.AppendLine($"variant {variant.Name}  ({variant.CellsX}x{variant.CellsZ} cells,"
                              + $" clear span {variant.MainHalfSpan * 2f:F2} x {variant.ShortHalfSpan * 2f:F2} m)");
            report.AppendLine("================================================================");

            var layout = BuildLayout(variant, report);
            if (layout == null)
            {
                refused.Add($"{variant.Name}: no modules could be placed");
                return;
            }

            var problems = new List<string>(4);
            MeasureAndCheck(layout, variant, report, problems);

            if (problems.Count > 0)
            {
                // Destroyed HERE rather than up front: the scene object is what gets saved, so discarding it
                // before the save is a null-argument failure that reads like a save bug rather than a sequencing
                // one. Measured — it cost a build to learn.
                Object.DestroyImmediate(layout);

                report.AppendLine();
                report.AppendLine($"NOT SAVED — {problems.Count} problem(s):");
                foreach (var problem in problems)
                    report.AppendLine("  - " + problem);

                refused.Add($"{variant.Name}: {problems[0]}");
                return;
            }

            var folder = $"{OutRoot}/{variant.CellsX}x{variant.CellsZ}";
            EnsureFolder(OutRoot);
            EnsureFolder(folder);

            // The metadata the placer reads goes on the root BEFORE the save, so the prefab on disk is the whole
            // deliverable rather than one a later tool has to remember to annotate.
            AnnotateLayout(layout, variant, report);

            var path = $"{folder}/{variant.Name}.prefab";
            report.AppendLine();
            report.AppendLine("check PASSED — saving " + path);

            var asset = PrefabUtility.SaveAsPrefabAsset(layout, path);
            Object.DestroyImmediate(layout);

            if (asset == null)
                refused.Add($"{variant.Name}: SaveAsPrefabAsset returned null");
            else
                saved.Add(path);
        }

        /// <summary>
        ///     Builds the layout in an empty scene and returns its root, or null when nothing could be placed.
        /// </summary>
        /// <remarks>
        ///     THE ROOT STANDS AT THE ROOM'S CENTRE and every child is positioned in that frame, so the layout's
        ///     own coordinates ARE the offsets from the anchor the placer rotates about. Nothing here needs a room
        ///     frame: the room's walls are the variant's half-spans out on both axes by definition.
        /// </remarks>
        private static GameObject BuildLayout(in LayoutVariant variant, StringBuilder report)
        {
            var root = new GameObject(variant.Name);
            var placedModules = new Dictionary<string, GameObject>(16);

            report.AppendLine("=== main arm (backs onto local +X, advances toward local +Z) ===");
            var mainArm = MainArm(variant);
            var placed = PlaceChain(root.transform, mainArm, variant.MainModules, out var mainLength,
                placedModules, report);

            var uppers = variant.UpperModules == null
                ? 0
                : PlaceChain(root.transform, mainArm, variant.UpperModules, out _, placedModules, report);

            if (placedModules.TryGetValue("GasStove07", out var mainStove))
                PlaceOver(root.transform, mainStove, "KitchenExhaust05", HoodUnderside, report);

            var returnLength = 0f;
            if (variant.HasReturn)
            {
                // The return starts at the main run's corner unit's OUTER edge and runs back toward the room's
                // other side, so the two arms share one corner rather than leaving a gap or overlapping. Read off
                // the placed instance, so swapping the corner unit for another size moves the return with it.
                //
                // THE OUTER EDGE IS ON THE RETURN'S OWN AXIS, which is X — not the Z the two arms happen to share.
                // The return's cursor is a distance along X, so handing it a Z coordinate starts the run at the
                // corner's Z extent and the whole arm lands in the wrong place.
                var cornerOuterEdge = -variant.ShortHalfSpan + ClearCell;
                if (placedModules.TryGetValue("CabinetACorner01", out var corner))
                    cornerOuterEdge = LayoutBounds(root.transform, corner).xMax;

                report.AppendLine();
                report.AppendLine("=== return arm (backs onto local -Z, advances toward local -X) ===");
                placed += PlaceChain(root.transform, ReturnArm(variant, cornerOuterEdge), variant.ReturnModules,
                    out returnLength, placedModules, report);

                if (placedModules.TryGetValue("GasStove07", out var returnStove) && returnStove != mainStove)
                    PlaceOver(root.transform, returnStove, "KitchenExhaust05", HoodUnderside, report);
            }

            report.AppendLine();
            report.AppendLine($"main run  = {mainLength:F2} m over {variant.MainModules.Length} module(s)");
            report.AppendLine($"wall units = {uppers} unit(s)");
            if (variant.HasReturn)
                report.AppendLine($"return run = {returnLength:F2} m over {variant.ReturnModules.Length} module(s)");
            report.AppendLine($"modules placed = {placed + uppers}");

            if (placed == 0)
            {
                Object.DestroyImmediate(root);
                report.AppendLine("no modules could be placed");
                return null;
            }

            var bounds = CombinedBounds(root);
            report.AppendLine();
            var layoutBounds = LayoutBounds(root.transform, report);
            report.AppendLine($"layout bounds in the LAYOUT's frame:"
                              + $"  X {layoutBounds.xMin:F3}..{layoutBounds.xMax:F3}"
                              + $"   Z {layoutBounds.yMin:F3}..{layoutBounds.yMax:F3}"
                              + $"   Y {bounds.min.y:F3}..{bounds.max.y:F3}");
            report.AppendLine($"footprint = {layoutBounds.width:F2} x {layoutBounds.height:F2} m"
                              + $"   cells = {layoutBounds.width / CellSize:F2} x"
                              + $" {layoutBounds.height / CellSize:F2}");

            return root;
        }

        /// <summary>
        ///     Writes the placer's metadata onto the layout's root: which room it dresses, how big a room it covers,
        ///     and which wall it was drawn against.
        /// </summary>
        /// <remarks>
        ///     WITHOUT THIS THE BUILDER'S OUTPUT IS INERT. <c>RoomLayoutSetup</c> finds layouts by asking for a
        ///     <see cref="RoomLayoutSet"/>, and the placer reads <c>cellsX</c>/<c>cellsZ</c> to decide what fits —
        ///     so a prefab saved without one is a folder of furniture no room will ever be offered.
        /// </remarks>
        private static void AnnotateLayout(GameObject layout, in LayoutVariant variant, StringBuilder report)
        {
            var set = layout.AddComponent<RoomLayoutSet>();

            set.cellsX = variant.CellsX;
            set.cellsZ = variant.CellsZ;

            // Authored against the room's -X wall, and SEATED OPPOSITE it. A counter run belongs on the far side of
            // the room from the door: against the door wall it would either block the opening or be cut short by
            // the doorway clearance, which on a 6 m kitchen removes most of the only wall long enough to hold it.
            set.authoredDoorWall = variant.AuthoredDoorWall;
            set.seatOppositeDoorWall = true;

            set.variantLabel = variant.VariantLabel;
            set.doorClearanceRadius = 1f;

            // The counter is 0.60 deep against a 3 m cell, so it leaves more wall margin than a bathroom does.
            set.footprintMargin = 0.4f;

            report.AppendLine($"  root annotated: {set.cellsX}x{set.cellsZ} cells,"
                              + $" authoredDoorWall={set.authoredDoorWall},"
                              + $" seatOppositeDoorWall={set.seatOppositeDoorWall},"
                              + $" variant='{set.variantLabel}'");
        }

        /// <summary>
        ///     Measures the built arrangement and returns every way in which it is wrong.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A LIST RATHER THAN A BOOLEAN, because the useful answer to "may I save this" is not "no" but
        ///     "no, and the return run reaches 0.4 m past the doorway". Each check reports the number that failed
        ///     it, so the fix is a land in the geometry rather than another rebuild to find out.
        ///     </para>
        ///     <para>
        ///     WHAT IS CHECKED IS WHAT CAN ACTUALLY BE WRONG, and the total bounding box is deliberately NOT one
        ///     of them. A counter run is SUPPOSED to stand out from its wall — that is what a counter is — so
        ///     "the layout is wider than the room's clear span" is true of every correct kitchen. The failures
        ///     that matter are that two modules occupy the same space, that a module is not against its wall,
        ///     that something blocks a doorway, or that something is not where the floor and ceiling allow.
        ///     </para>
        /// </remarks>
        private static void MeasureAndCheck(GameObject layout, in LayoutVariant variant, StringBuilder report, List<string> problems)
        {
            var root = layout.transform;
            var bounds = CombinedBounds(layout);

            report.AppendLine();
            report.AppendLine("--- fit checks ---");
            report.AppendLine($"  worktop top = {CounterTop:F3}   layout top = {bounds.max.y:F3}"
                              + $"   ceiling clearance = {CeilingHeight - bounds.max.y:F3}");

            if (bounds.max.y > CeilingHeight)
                problems.Add($"the layout reaches y={bounds.max.y:F3}, past the {CeilingHeight:F3} m ceiling.");

            if (bounds.min.y < -0.02f)
                problems.Add($"geometry sinks to y={bounds.min.y:F3}; nothing may sit below the floor.");

            CheckBacksAreOnTheWall(root, variant, report, problems);
            CheckNoOverlaps(root, report, problems);
            CheckEgressIsClear(root, variant, report, problems);
        }

        /// <summary>
        ///     Reports any module whose back is not against its wall.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A BAND, NOT AN EXACT FACE. Modules do not share one backing distance — the library's cabinets reach
        ///     0.05 m behind their origin, corner units 0.23 m and the hood 0.09 m, and each is seated so its own
        ///     geometry meets the wall. Comparing every module against one number therefore reported a correct
        ///     layout as sixteen failures, twice.
        ///     </para>
        ///     <para>
        ///     The band catches what matters: a back further than one wall-clearance from the face is a run
        ///     standing out in the room, and a back beyond the face is a run pushed into the wall. Both are a
        ///     number here rather than a clipping bug in a build.
        ///     </para>
        /// </remarks>
        private static void CheckBacksAreOnTheWall(Transform root, in LayoutVariant variant,
            StringBuilder report, List<string> problems)
        {
            // The wall's inner faces, in the layout's frame. The main run always backs onto the +X wall, and the
            // return — when there is one — onto -Z. THE TWO ARE DIFFERENT DISTANCES IN A RECTANGULAR ROOM: a 1x2
            // kitchen is 5.90 m along its long axis and 2.90 m across its short one, so using the long half-span
            // for the +X wall reported every module of the single run as 1.45 m off its wall.
            var plusX = variant.ShortHalfSpan;
            var minusX = -variant.ShortHalfSpan;
            var minusZ = -variant.MainHalfSpan;

            var offWall = 0;
            var checkedCount = 0;

            for (var i = 0; i < root.childCount; i++)
            {
                var child = root.GetChild(i);

                // A MOUNTED OVERLAY IS NOT STANDING ON ANYTHING OF ITS OWN. A range hood is hung over its hob and
                // inherits that host's position, so the wall rule is not a property it is meant to have.
                if (IsWallMountedOverlay(child.name))
                    continue;

                var rect = LayoutBounds(root, child.gameObject);
                if (rect.width <= 0f)
                    continue;

                checkedCount++;

                var gap = Mathf.Min(
                    Mathf.Abs(rect.xMin - plusX),
                    Mathf.Abs(rect.xMax - minusX),
                    Mathf.Abs(rect.yMin - minusZ));

                if (gap <= WallClearance + OverlapTolerance)
                    continue;

                offWall++;
                problems.Add($"'{child.name}' stands {gap:F3} m off its wall"
                             + $" (x {rect.xMin:F3}..{rect.xMax:F3}, z {rect.yMin:F3}..{rect.yMax:F3};"
                             + $" wall faces at x={plusX:F3}, x={minusX:F3}, z={minusZ:F3}).");
                report.AppendLine($"  OFF-WALL '{child.name}'  gap={gap:F3} m"
                                  + $"  x {rect.xMin:F3}..{rect.xMax:F3}  z {rect.yMin:F3}..{rect.yMax:F3}");
            }

            report.AppendLine($"  wall faces at x={plusX:F3}, x={minusX:F3}, z={minusZ:F3}"
                              + $"   modules checked = {checkedCount}   off-wall = {offWall}");
        }

        /// <summary>
        ///     True for the pieces that are hung on another module rather than standing on the floor.
        /// </summary>
        /// <remarks>
        ///     Kept as one named list rather than scattered through the checks: if a second mounted family is added
        ///     to the layout, this is the single place that has to learn about it.
        /// </remarks>
        private static bool IsWallMountedOverlay(string name) =>
            name.StartsWith("KitchenExhaust", System.StringComparison.Ordinal);

        /// <summary>
        ///     Reports anything standing in the room's doorway.
        /// </summary>
        /// <remarks>
        ///     The doorway is where a person comes in, so furniture in it is not a clipping bug but a room that
        ///     cannot be entered. Its span is measured from the 4x6 residential: the kitchen's door is the middle
        ///     third of its -X wall, spanning z = 1.5..4.5 in room coordinates, which is -1.45..1.55 from the
        ///     room's centre.
        /// </remarks>
        private static void CheckEgressIsClear(Transform root, in LayoutVariant variant, StringBuilder report, List<string> problems)
        {
            var doorMinZ = -variant.MainHalfSpan + CellSize * 0.5f;
            var doorMaxZ = doorMinZ + CellSize;

            var blocked = 0;
            for (var i = 0; i < root.childCount; i++)
            {
                var child = root.GetChild(i);
                var rect = LayoutBounds(root, child.gameObject);

                // The doorway is in the -X wall, so only pieces reaching that wall can obstruct it.
                if (rect.xMin > -variant.ShortHalfSpan + CellSize)
                    continue;
                if (rect.yMax < doorMinZ || rect.yMin > doorMaxZ)
                    continue;

                blocked++;
                problems.Add($"'{child.name}' stands in the doorway"
                             + $" (z {rect.yMin:F3}..{rect.yMax:F3} against the door's"
                             + $" {doorMinZ:F3}..{doorMaxZ:F3}).");
                report.AppendLine($"  IN DOORWAY '{child.name}'  z {rect.yMin:F3}..{rect.yMax:F3}");
            }

            report.AppendLine($"  doorway z {doorMinZ:F3}..{doorMaxZ:F3}   obstructions = {blocked}");
        }

        /// <summary>
        ///     Reports any two modules whose footprints intersect.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE FAILURE A TOTAL EXTENT CANNOT SEE. A run whose modules overlap passes every bounds check while
        ///     shipping cabinets sunk into each other. Compared on the XZ footprint only, because a wall unit
        ///     above a base unit is intended and the two share a footprint by design.
        ///     </para>
        ///     <para>
        ///     CORNER UNITS ARE EXEMPT, and that is a statement about what they ARE rather than a way to quieten
        ///     the check: a corner unit is the piece that JOINS two runs, so its footprint is supposed to extend
        ///     into the other run's lane. Two cabinets inside one straight run overlapping is a defect; a corner
        ///     unit meeting the run it turns into is the arrangement working.
        ///     </para>
        /// </remarks>
        private static void CheckNoOverlaps(Transform root, StringBuilder report, List<string> problems)
        {
            var rects = new List<(string Name, Rect Rect, float MinY, float MaxY, bool IsCorner)>(
                root.childCount);

            for (var i = 0; i < root.childCount; i++)
            {
                var child = root.GetChild(i);
                var world = CombinedBounds(child.gameObject);
                if (world.size == Vector3.zero)
                    continue;

                var isCorner = child.name.IndexOf("Corner", System.StringComparison.OrdinalIgnoreCase) >= 0;
                rects.Add((child.name, LayoutBounds(root, child.gameObject), world.min.y, world.max.y, isCorner));
            }

            // Position in the hierarchy as well as the name: the library reuses names, so two entries can read
            // 'CabinetA01' and only their index tells them apart.
            report.AppendLine($"  overlap candidates = {rects.Count}"
                              + $" (corner units exempt: they join two runs by design)");

            var overlaps = 0;
            for (var i = 0; i < rects.Count; i++)
            for (var j = i + 1; j < rects.Count; j++)
            {
                var a = rects[i];
                var b = rects[j];

                if (a.IsCorner || b.IsCorner)
                    continue;

                // Only pieces occupying the same HEIGHT band can clip each other. A wall unit over a worktop
                // shares its footprint on purpose, and reporting that would bury the real overlaps.
                if (a.MinY >= b.MaxY - OverlapTolerance || b.MinY >= a.MaxY - OverlapTolerance)
                    continue;

                var overlap = Rect.MinMaxRect(
                    Mathf.Max(a.Rect.xMin, b.Rect.xMin), Mathf.Max(a.Rect.yMin, b.Rect.yMin),
                    Mathf.Min(a.Rect.xMax, b.Rect.xMax), Mathf.Min(a.Rect.yMax, b.Rect.yMax));

                if (overlap.width <= OverlapTolerance || overlap.height <= OverlapTolerance)
                    continue;

                overlaps++;
                report.AppendLine($"  OVERLAP '{a.Name}' (x {a.Rect.xMin:F3}..{a.Rect.xMax:F3}"
                                  + $" z {a.Rect.yMin:F3}..{a.Rect.yMax:F3} y {a.MinY:F3}..{a.MaxY:F3})"
                                  + $" with '{b.Name}' (x {b.Rect.xMin:F3}..{b.Rect.xMax:F3}"
                                  + $" z {b.Rect.yMin:F3}..{b.Rect.yMax:F3} y {b.MinY:F3}..{b.MaxY:F3})"
                                  + $"  by {overlap.width:F3} x {overlap.height:F3} m");
                problems.Add($"'{a.Name}' and '{b.Name}' overlap by "
                             + $"{overlap.width:F3} x {overlap.height:F3} m.");
            }

            report.AppendLine($"  module overlaps = {overlaps}"
                              + $"  (corner units exempt: they join two runs by design)");
        }

        private static void WriteReport(StringBuilder report)
        {
            var path = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), ReportPath);
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
            System.IO.File.WriteAllText(path, report.ToString());
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
                return;

            var parent = System.IO.Path.GetDirectoryName(path)?.Replace('\\', '/');
            var leaf = System.IO.Path.GetFileName(path);
            if (!string.IsNullOrEmpty(parent) && !string.IsNullOrEmpty(leaf))
                AssetDatabase.CreateFolder(parent, leaf);
        }
    }
}
#endif
