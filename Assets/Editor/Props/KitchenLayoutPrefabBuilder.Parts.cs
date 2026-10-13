#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;

namespace Zombera.Editor
{
    /// <summary>
    ///     The MODULE RUNS and the placement primitives of <see cref="KitchenLayoutPrefabBuilder"/>: what each
    ///     arm is made of, and the three ways a module is seated — chained along a run, seated against a wall at
    ///     a chosen height, or centred over another piece.
    /// </summary>
    /// <remarks>
    ///     Kept apart from the build/report half so the arrangement reads as a list. Every position is derived
    ///     from a module's MEASURED bounds, so re-measuring a changed mesh re-lays the kitchen without an edit
    ///     here and without a gap opening in the worktop.
    /// </remarks>
    public static partial class KitchenLayoutPrefabBuilder
    {
        /// <summary>How a module's height is chosen.</summary>
        private enum SeatHeight
        {
            /// <summary>Stands on the floor — the module's own lowest geometry goes to 0.</summary>
            Floor,

            /// <summary>Its TOP lands just proud of the worktop, which is how a sink's rim seats.</summary>
            CounterTop,

            /// <summary>Its top lands ON the worktop, used for a flat cooktop inset.</summary>
            Cooktop,

            /// <summary>Hung as a wall unit: its own origin is the datum, at <see cref="UpperHeight"/>.</summary>
            Upper,
        }

        /// <summary>
        ///     How a module's own frame is turned within its arm.
        /// </summary>
        /// <remarks>
        ///     NAMED, NOT A BOOLEAN. A run's arm supplies one quarter turn and a module may supply a half turn on
        ///     top of it; expressing the second as "flipped" hides which of the four orientations is actually
        ///     meant, and the placement arithmetic then has to guess. Spelled out, the yaw a module ends up with
        ///     is the sum and nothing is implicit.
        /// </remarks>
        private enum SeatTurn
        {
            /// <summary>As authored, facing the same way as its arm.</summary>
            Aligned,

            /// <summary>A half turn: the module faces back along its arm.</summary>
            Reversed,
        }

        /// <summary>One module in a run. The ORDER is the layout; the widths come from the meshes.</summary>
        private readonly struct RunModule
        {
            internal readonly string Prefab;
            internal readonly SeatTurn Turn;
            internal readonly SeatHeight Height;

            internal RunModule(string prefab, SeatTurn turn = SeatTurn.Aligned,
                SeatHeight height = SeatHeight.Floor)
            {
                Prefab = prefab;
                Turn = turn;
                Height = height;
            }
        }

        /// <summary>
        ///     Where a run lives, expressed as the two things a person would say out loud: which way it runs and
        ///     which plane its backs stand on.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     ONE RULE FOR EVERY ARM. A module is seated so that its transform origin sits
        ///     <c>BackClearance + backReach(module)</c> in from the wall's face, where <c>backReach</c> is how far
        ///     that module's own geometry extends behind its origin. The result is that every module in every run
        ///     presents its BACK at the same plane, whatever its pivot convention — which is the property that
        ///     makes two runs meet in a corner instead of standing 0.2 m apart.
        ///     </para>
        ///     <para>
        ///     The two wall-plane numbers and the two anchor numbers are LAYOUT-LOCAL, and they are the room's own
        ///     dimensions rather than the cell grid's: measured from the room's centre, a 2x2-cell room's walls
        ///     are at +/-2.95 m, its +X wall's inner face is the +X wall plane, and so on. Solving them from a
        ///     room frame instead is what made an earlier version of this place the kitchen in the next room.
        ///     </para>
        /// </remarks>
        private readonly struct Arm
        {
            internal readonly Quaternion Rotation;

            /// <summary>The run plane's axis coordinate: X for a run along Z, Z for a run along X.</summary>
            internal readonly float FaceCoordinate;

            /// <summary>Axis the run runs along: Z for a run along Z, X for a run along X.</summary>
            internal readonly int RunAxis;

            /// <summary>+1 when the cursor advances as the run axis grows, -1 when it retreats.</summary>
            internal readonly int Advance;

            /// <summary>Layout-local coordinate of the first module's anchor edge on the run axis.</summary>
            internal readonly float AnchorEdge;

            /// <summary>
            ///     Layout-local coordinate that <c>cursor == 0</c> maps to.
            /// </summary>
            /// <remarks>
            ///     THE CURSOR IS A DISTANCE ALONG THE RUN AND A LAYOUT COORDINATE IS A POSITION, and the two only
            ///     coincide when a run advances the way its axis grows. A run advancing toward -X has
            ///     <c>layoutX = CursorOrigin - cursor</c>, so without this the arm's offset from its anchor was
            ///     applied in the wrong direction and every module landed one anchor-length away — measured at
            ///     0.78 m on this layout, which put the return arm's first cabinet 1.8 m past the room's wall.
            /// </remarks>
            internal readonly float CursorOrigin;

            /// <summary>
            ///     Layout-frame direction that <c>cursor</c> increases along, as a unit vector.
            /// </summary>
            /// <remarks>
            ///     THE CURSOR IS NOT AN AXIS. It is a distance along the run, and a run advancing toward -X has a
            ///     cursor that grows while the layout's X shrinks — so increasing the cursor moves the module in
            ///     -X. This vector is derived ONCE here from the arm's own rotation rather than re-derived at each
            ///     use site, because getting it wrong by a sign is invisible until a run lands metres out of the
            ///     room and the failure looks like an arithmetic bug in the correction rather than a convention.
            /// </remarks>
            internal readonly Vector3 CursorDirection;

            /// <summary>
            ///     Layout-frame direction from a module's back toward the wall it stands against.
            /// </summary>
            /// <remarks>
            ///     Derived from the run's rotation, never from the face's sign: the two arms stand against walls on
            ///     different axes, and a correction that moves along the wrong one grows the error instead of
            ///     shrinking it.
            /// </remarks>
            internal readonly Vector3 WallDirection;

            internal Arm(Quaternion rotation, int runAxis, int advance, float faceCoordinate, float anchorEdge,
                float cursorOrigin)
            {
                Rotation = rotation;
                RunAxis = runAxis;
                Advance = advance;
                FaceCoordinate = faceCoordinate;
                AnchorEdge = anchorEdge;
                CursorOrigin = cursorOrigin;

                var runAxisVector = runAxis == 2 ? Vector3.forward : Vector3.right;
                var cursor = rotation * runAxisVector * advance;
                var wall = rotation * Vector3.back;

                CursorDirection = cursor;
                WallDirection = wall;
            }

            /// <summary>
            ///     +1 or -1: which way the run's frame faces the wall, on the axis this run is measured off.
            /// </summary>
            /// <remarks>
            ///     In the run frame a module's back is its local -Z, so this is the direction from the module to the
            ///     wall it stands against — and therefore also the direction a correction has to move a module that
            ///     is short of it.
            /// </remarks>
            internal float WallSign
            {
                get
                {
                    var wall = Rotation * Vector3.back;
                    return Mathf.Sign(RunAxis == 2 ? wall.x : wall.z);
                }
            }

            /// <summary>
            ///     A first guess at the transform position for a module whose leading edge should land at
            ///     <paramref name="cursor"/>, with its back on the wall.
            /// </summary>
            /// <remarks>
            ///     <para>
            ///     A GUESS, DELIBERATELY. <see cref="PlaceChain"/> measures what actually resulted and corrects it,
            ///     so this only has to be close enough to be measured — it does not have to encode every module's
            ///     pivot, mesh scale and internal rotation correctly. Five attempts to derive it exactly all
            ///     produced an off-by-one-module overlap, because the library is not uniform: modules carry their
            ///     geometry at <c>x 0..0.42</c> or <c>-0.42..0</c>, the corner units are meshes scaled 100x with an
            ///     internal quarter turn, and a prefab's own root transform is not always identity.
            ///     </para>
            ///     <para>
            ///     What it DOES get right is the structure: which end leads, and which local axis faces the wall,
            ///     both of which follow from the arm's rotation rather than from a module's own conventions.
            ///     </para>
            /// </remarks>
            internal Vector3 Guess(float cursor, float y, float extentMinX, float extentMaxX,
                float extentMinZ, float extentMaxZ, bool reversed)
            {
                // Distance travelled from the run's anchor, and the layout coordinate that puts the module there.
                // The sign follows the run's growth: a run advancing toward -X walks back along the axis.
                var travelled = (cursor - AnchorEdge) * Advance;
                var alongRun = CursorOrigin + travelled;

                // Which way the run's frame faces the wall, on the axis this run is measured off.
                var wall = Rotation * Vector3.back;
                var wallSign = Mathf.Sign(RunAxis == 2 ? wall.x : wall.z);

                var leadOffset = reversed ? extentMaxX : -extentMinX;
                var localBack = reversed ? extentMaxZ : extentMinZ;
                var offWall = FaceCoordinate + wallSign * WallClearance - wallSign * localBack;

                return RunAxis == 2
                    ? new Vector3(offWall, y, alongRun + leadOffset)
                    : new Vector3(alongRun + leadOffset, y, offWall);
            }
        }

        /// <summary>
        ///     How far a module's back plane stands off the wall's inner face, in metres.
        /// </summary>
        /// <remarks>
        ///     MEASURED, not chosen. Every member of the library reports <c>min.z = -0.05</c> — the geometry starts
        ///     0.05 m behind its own origin — and the generator's walls are 0.10 m thick with their inner face
        ///     exactly on the cell boundary. Setting each module's origin this far in from that face is what
        ///     leaves every back flush against the wall rather than inside it.
        /// </remarks>
        private const float BackClearance = 0.05f;

        /// <summary>Half a 2x2-cell room's CLEAR span, in metres.</summary>
        /// <remarks>
        ///     Two cells less one wall face at each end, halved. This single number is both how far the room's
        ///     walls sit from the anchor and how much room the anchors have to work within — the two are the same
        ///     distance, which is why deriving them separately is how they drift apart. Measured against the 4x6
        ///     residential: the kitchen's clear span is 5.858 m, so half of it is 2.929; the cell-derived 2.950 is
        ///     used because the placer's fit test is grid-based and the two must agree.
        /// </remarks>
        private const float RoomHalfSpan = CellSize - WallClearance;

        /// <summary>Half-turn used to mirror a module within its run.</summary>
        private static readonly Quaternion Flip = Quaternion.Euler(0f, 180f, 0f);

        /// <summary>
        ///     One kitchen arrangement, sized for one room footprint.
        /// </summary>
        /// <remarks>
        ///     THE GENERATOR DOES NOT PRODUCE ONE KITCHEN SHAPE. Measured on the same 4x6 template at two seeds: a
        ///     2x2-cell (6x6 m) room, and a 1x2-cell (3x6 m) one. A layout is matched to a room by its exact cell
        ///     footprint, so a 2x2 arrangement is DECLINED for a 1x2 room rather than squeezed into it — which is
        ///     the right behaviour and also means one variant dresses nothing. Hence a variant per footprint.
        /// </remarks>
        private readonly struct LayoutVariant
        {
            internal readonly string Name;
            internal readonly int CellsX;
            internal readonly int CellsZ;

            /// <summary>Clear half-span of the room's LONG axis, which the main run is measured along.</summary>
            internal readonly float MainHalfSpan;

            /// <summary>Clear half-span of the room's SHORT axis, which the main run stands across.</summary>
            internal readonly float ShortHalfSpan;

            internal readonly DoorWall AuthoredDoorWall;
            internal readonly string VariantLabel;
            internal readonly RunModule[] MainModules;
            internal readonly RunModule[] UpperModules;
            internal readonly RunModule[] ReturnModules;

            internal LayoutVariant(string name, int cellsX, int cellsZ, float mainHalfSpan, float shortHalfSpan,
                DoorWall authoredDoorWall, string variantLabel, RunModule[] mainModules,
                RunModule[] upperModules, RunModule[] returnModules)
            {
                Name = name;
                CellsX = cellsX;
                CellsZ = cellsZ;
                MainHalfSpan = mainHalfSpan;
                ShortHalfSpan = shortHalfSpan;
                AuthoredDoorWall = authoredDoorWall;
                VariantLabel = variantLabel;
                MainModules = mainModules;
                UpperModules = upperModules;
                ReturnModules = returnModules;
            }

            internal bool HasReturn => ReturnModules != null && ReturnModules.Length > 0;
        }

        /// <summary>Clear span of one cell: 3 m less a wall face at each end.</summary>
        private const float ClearCell = CellSize - WallClearance * 2f;

        /// <summary>Half a clear cell.</summary>
        private const float HalfClearCell = ClearCell * 0.5f;

        /// <summary>
        ///     Clear half-span of a room <paramref name="cells"/> along, measured wall face to centre.
        /// </summary>
        /// <remarks>
        ///     A wall face costs <see cref="WallClearance"/>, not half a wall: the generator's walls are 0.10 m
        ///     thick with their inner face exactly on the cell boundary, and every module leaves 0.05 m behind it.
        /// </remarks>
        private static float HalfSpanOf(int cells) => cells * CellSize * 0.5f - WallClearance;

        /// <summary>
        ///     The arrangements this builder emits, one per footprint the generator produces.
        /// </summary>
        /// <remarks>
        ///     THE 2x2 IS AN L AND THE 1x2 IS A SINGLE RUN, and the difference is the room's SHORT axis. An L needs
        ///     a return arm 0.60 m deep with room to walk past it; a 2.90 m clear span leaves 1.70 m after the
        ///     main run, which is a galley rather than a kitchen. A single run against the far wall leaves the
        ///     whole 2.30 m, which is what a 3 m wide kitchen can actually take.
        /// </remarks>
        private static readonly LayoutVariant[] Variants =
        {
            new("KitchenLayout_L", 2, 2, HalfSpanOf(2), HalfSpanOf(2), DoorWall.MinX,
                "L, wall run and return",
                new[]
                {
                    new RunModule("CabinetACorner01"),
                    new RunModule("CabinetA04"),
                    new RunModule("CabinetA01"),
                    new RunModule("CabinetA04", SeatTurn.Reversed),
                    new RunModule("CabinetA01", SeatTurn.Reversed),
                    new RunModule("GasStove07", height: SeatHeight.Cooktop),
                    new RunModule("CabinetA04"),
                    new RunModule("CabinetA_Sink"),
                },
                new[]
                {
                    new RunModule("CabinetACorner02", height: SeatHeight.Upper),
                    new RunModule("CabinetA05", height: SeatHeight.Upper),
                    new RunModule("CabinetA06", height: SeatHeight.Upper),
                    new RunModule("CabinetA07", SeatTurn.Reversed, SeatHeight.Upper),
                },
                new[]
                {
                    new RunModule("CabinetACorner01"),
                    new RunModule("CabinetA04"),
                    new RunModule("CabinetA01", SeatTurn.Reversed),
                    new RunModule("CabinetA04", SeatTurn.Reversed),
                    new RunModule("CabinetA04"),
                    new RunModule("GasStove07", height: SeatHeight.Cooktop),
                }),

            new("KitchenLayout_Run", 1, 2, HalfSpanOf(2), HalfSpanOf(1), DoorWall.MinX,
                "single run, 3x6 m",
                new[]
                {
                    new RunModule("CabinetA_Sink"),
                    new RunModule("CabinetA04"),
                    new RunModule("CabinetA01", SeatTurn.Reversed),
                    new RunModule("GasStove07", height: SeatHeight.Cooktop),
                    new RunModule("CabinetA04"),
                    new RunModule("CabinetA04", SeatTurn.Reversed),
                    new RunModule("Refrigerator03"),
                },
                // NO WALL UNITS IN A 3x6 KITCHEN. Measured: the long wall's windows occupy Y 1.10..2.10, so the
                // band a wall unit needs is glazing for most of the run. The worktop passes under the sill, which
                // is 0.90 m above the floor and so clears a 0.92 m counter by nothing at all — worth a look before
                // this variant is trusted.
                null,
                null),
        };

        /// <summary>
        ///     The main run: along the layout's +X wall, advancing toward +Z, opening toward -X.
        /// </summary>
        /// <remarks>
        ///     A -90 degree yaw turns the run frame's outward direction onto the layout's -X, which is the
        ///     direction the counter faces into the room. The half-spans come from the VARIANT, because a 1x2 room
        ///     is 5.90 m along this wall and a 2x2 one is 5.90 m too — but only in the axis each is long on.
        /// </remarks>
        private static Arm MainArm(in LayoutVariant variant) => new(
            rotation: Quaternion.Euler(0f, -90f, 0f),
            runAxis: 2,
            advance: 1,
            faceCoordinate: variant.ShortHalfSpan,
            anchorEdge: -variant.MainHalfSpan,
            cursorOrigin: -variant.MainHalfSpan);

        /// <summary>
        ///     The return: along the layout's -Z wall, advancing toward -X, opening toward +Z.
        /// </summary>
        /// <param name="cornerEdge">
        ///     Layout-local X where the main run's corner unit ends — which is also where the return's anchor edge
        ///     sits, since its cursor runs along the layout's X axis.
        /// </param>
        /// <remarks>
        ///     A +90 degree yaw turns the run frame's outward direction onto the layout's +Z. This arm's cursor
        ///     STARTS at the corner and counts toward -X, so its <c>cursorOrigin</c> is the corner and a growing
        ///     cursor walks back down the axis — the direction of travel is not the direction of the cursor.
        /// </remarks>
        private static Arm ReturnArm(in LayoutVariant variant, float cornerEdge) => new(
            rotation: Quaternion.Euler(0f, 90f, 0f),
            runAxis: 0,
            advance: -1,
            faceCoordinate: -variant.ShortHalfSpan,
            anchorEdge: cornerEdge,
            cursorOrigin: cornerEdge);

        /// <summary>Chains a run's modules along its wall, seating each against the previous one's edge.</summary>
        /// <returns>
        ///     How many modules were placed. <paramref name="length"/> is the run's measured total, and
        ///     <paramref name="lastNamed"/> holds the last placed INSTANCE per prefab name — which is what a
        ///     caller needs, because a name alone is ambiguous once two arms carry the same range.
        /// </returns>
        /// <remarks>
        ///     <para>
        ///     EACH MODULE IS MEASURED WHERE IT LANDS, AND ONLY THEN SEATED. The module is instantiated at a
        ///     reference pose, its geometry is read back as an offset from that pose, and the pose is then solved
        ///     so that offset lands where the design wants it: the leading edge on <c>cursor</c>, the back on the
        ///     wall's inner face.
        ///     </para>
        ///     <para>
        ///     THE MAP FROM POSE TO POSITION IS A PURE TRANSLATION, so this is exact in one step and there is
        ///     nothing to iterate. Three attempts to converge on the pose iteratively all diverged here, because
        ///     each pass re-derived the error in whatever frame the previous pass had left the module in — the
        ///     loop chased its own coordinate convention instead of the target.
        ///     </para>
        ///     <para>
        ///     AND IT MAKES EVERY MODULE'S PIVOT IRRELEVANT. Some of this library puts its geometry at
        ///     <c>x 0..0.42</c>, some at <c>-0.42..0</c>; the corner units are 100x-scaled meshes with an internal
        ///     quarter turn. Measuring each module as placed means none of that has to be known in advance, and a
        ///     module whose mesh changes is re-seated correctly on the next build with no change here.
        ///     </para>
        /// </remarks>
        private static int PlaceChain(
            Transform parent, in Arm arm, RunModule[] modules, out float length,
            Dictionary<string, GameObject> lastNamed, StringBuilder report)
        {
            var cursor = arm.AnchorEdge;
            var placed = 0;
            var seeded = false;

            report.AppendLine($"  arm rotation: forward={arm.Rotation * Vector3.forward} "
                              + $"right={arm.Rotation * Vector3.right} "
                              + $"runAxis={arm.RunAxis} advance={arm.Advance} "
                              + $"face={arm.FaceCoordinate:F3} anchorEdge={arm.AnchorEdge:F3}");

            foreach (var module in modules)
            {
                var prefab = LoadModule(module.Prefab, report);
                if (prefab == null)
                    continue;

                if (!KitchenModule.TryMeasure(prefab, out var extents, out var minY, out var maxY))
                {
                    report.AppendLine("  SKIPPED '" + module.Prefab + "': no renderable geometry to measure.");
                    continue;
                }

                // Seat the module's own extreme Y, so a mesh authored around its pivot rather than above it
                // cannot sink through the floor or float above the worktop.
                var y = module.Height switch
                {
                    SeatHeight.Cooktop => CounterTop - maxY,
                    SeatHeight.CounterTop => CounterTop + SinkRimLift - maxY,
                    SeatHeight.Upper => UpperHeight,
                    _ => -minY,
                };

                var reversed = module.Turn == SeatTurn.Reversed;
                var rotation = arm.Rotation * (reversed ? Flip : Quaternion.identity);

                // A REFERENCE POSE, chosen to be inside the room rather than at the origin: a module measured
                // 3 m away from where it belongs is measured through whatever else is already standing there.
                var reference = arm.Guess(cursor, y, extents.xMin, extents.xMax, extents.yMin, extents.yMax,
                    reversed);

                var instance = Instantiate(prefab, parent, reference, rotation, report);
                if (instance == null)
                    continue;

                var span = LayoutBounds(parent, instance);

                // Geometry's offset from its own transform: the same for every instance of this module at this
                // rotation, and the only thing needed to place it anywhere.
                var minX = span.xMin - reference.x;
                var maxX = span.xMax - reference.x;
                var minZ = span.yMin - reference.z;
                var maxZ = span.yMax - reference.z;

                // Off the wall: the geometry's back — its edge toward the wall — on the wall's inner face.
                var wantedBack = arm.FaceCoordinate - WallClearance;
                var back = arm.RunAxis == 2 ? minX : minZ;
                var offWall = reference + arm.WallDirection * (back - wantedBack);

                // Along the run: the geometry's leading edge on the cursor. Which edge leads is the run's
                // business, so the two are taken as a pair and ordered by the direction the cursor grows.
                var edgeA = arm.RunAxis == 2 ? minZ : minX;
                var edgeB = arm.RunAxis == 2 ? maxZ : maxX;
                var nearEdge = Mathf.Abs(arm.CursorDirection.z) > 0.5f
                    ? (arm.CursorDirection.z > 0f ? Mathf.Min(edgeA, edgeB) : Mathf.Max(edgeA, edgeB))
                    : (arm.CursorDirection.x > 0f ? Mathf.Min(edgeA, edgeB) : Mathf.Max(edgeA, edgeB));

                var runDelta = cursor - (nearEdge + Vector3.Dot(reference, arm.CursorDirection));
                var solved = offWall + arm.CursorDirection * runDelta;

                instance.transform.localPosition = solved;

                var finalSpan = LayoutBounds(parent, instance);
                var runExtent = Mathf.Abs(
                    (arm.RunAxis == 2 ? finalSpan.yMax - finalSpan.yMin : finalSpan.xMax - finalSpan.xMin));

                var next = cursor + arm.Advance * runExtent;
                lastNamed[module.Prefab] = instance;

                report.AppendLine($"  + '{module.Prefab}'{(reversed ? " (reversed)" : string.Empty)}"
                                  + $"  cursor={cursor:F3} next={next:F3}"
                                  + $"  rot={instance.transform.localEulerAngles.y:F0}"
                                  + $"  solved={solved.ToString("F3")}"
                                  + $"  edges=({nearEdge:F3})  runDelta={runDelta:F3}"
                                  + $"  runExtent={runExtent:F3}"
                                  + $"  span X {finalSpan.xMin:F3}..{finalSpan.xMax:F3}"
                                  + $" Z {finalSpan.yMin:F3}..{finalSpan.yMax:F3}");

                cursor = next;
                placed++;
                seeded = true;
            }

            length = seeded ? Mathf.Abs(cursor - arm.AnchorEdge) : 0f;
            return placed;
        }

        /// <summary>
        ///     A module's geometry in the LAYOUT's frame, which is the frame the anchor convention is stated in.
        /// </summary>
        /// <remarks>
        ///     Built from the centre and the size rather than by transforming both corners: the arms are rotated
        ///     in 90 degree steps, so transforming a min and a max corner can swap them and produce a rect whose
        ///     <c>xMin</c> is greater than its <c>xMax</c>.
        /// </remarks>
        private static Rect LayoutBounds(Transform layoutRoot, GameObject instance)
        {
            var world = CombinedBounds(instance);
            var centre = layoutRoot.InverseTransformPoint(world.center);
            var size = layoutRoot.InverseTransformVector(world.size);
            size = new Vector3(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z));

            return Rect.MinMaxRect(
                centre.x - size.x * 0.5f, centre.z - size.z * 0.5f,
                centre.x + size.x * 0.5f, centre.z + size.z * 0.5f);
        }

        /// <summary>
        ///     The whole arrangement in the LAYOUT's frame, composed from each child's already-converted bounds.
        /// </summary>
        /// <param name="report">
        ///     When supplied, every child's own layout-frame rect is written out. A run that measures wrong
        ///     otherwise reports only its TOTAL, which says something is misplaced but not which module.
        /// </param>
        /// <remarks>
        ///     NOT <c>LayoutBounds(root, root)</c>. That asks for the root's own bounds and then maps them out of
        ///     the layout frame a second time, which measured a centred kitchen as 9.81 m wide — the world
        ///     position of the anchor counted as layout extent. Each child is converted once, there and only
        ///     there.
        /// </remarks>
        private static Rect LayoutBounds(Transform layoutRoot, StringBuilder report = null)
        {
            var rect = new Rect();
            var started = false;

            for (var i = 0; i < layoutRoot.childCount; i++)
            {
                var child = layoutRoot.GetChild(i);
                var world = CombinedBounds(child.gameObject);
                if (world.size == Vector3.zero)
                    continue;

                var centre = layoutRoot.InverseTransformPoint(world.center);
                var size = layoutRoot.InverseTransformVector(world.size);
                size = new Vector3(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z));

                var childRect = Rect.MinMaxRect(
                    centre.x - size.x * 0.5f, centre.z - size.z * 0.5f,
                    centre.x + size.x * 0.5f, centre.z + size.z * 0.5f);

                report?.AppendLine($"    '{child.name}'  worldCentre={world.center.ToString("F3")}"
                                   + $"  worldSize={world.size.ToString("F3")}"
                                   + $"  -> local X {childRect.xMin:F3}..{childRect.xMax:F3}"
                                   + $"  Z {childRect.yMin:F3}..{childRect.yMax:F3}");

                if (!started)
                {
                    rect = childRect;
                    started = true;
                }
                else
                {
                    rect = Rect.MinMaxRect(
                        Mathf.Min(rect.xMin, childRect.xMin), Mathf.Min(rect.yMin, childRect.yMin),
                        Mathf.Max(rect.xMax, childRect.xMax), Mathf.Max(rect.yMax, childRect.yMax));
                }
            }

            return rect;
        }

        /// <summary>
        ///     Places one module centred over another, on both horizontal axes, at a given height above the host's
        ///     own top.
        /// </summary>
        /// <remarks>
        ///     For the things that SIT ON a run rather than being part of it — a sink in its cabinet, a hood over
        ///     its range. The host is handed over as the placed INSTANCE rather than looked up by name: the
        ///     library's names are not unique within one layout (both arms carry a range, both carry a corner
        ///     unit), so a name lookup would hang a hood over the other arm's stove and report success.
        /// </remarks>
        private static bool PlaceOver(
            Transform parent, GameObject host, string overlayName, float gapAboveHostTop, StringBuilder report)
        {
            if (host == null)
            {
                report.AppendLine($"  no host instance for '{overlayName}', so it was not placed.");
                return false;
            }

            // ALREADY HUNG. Re-running this for a second host is a no-op rather than a second hood: two arms can
            // both carry a range, and a hood hung twice lands in the same place and reads as a duplicate.
            for (var i = 0; i < parent.childCount; i++)
            {
                var child = parent.GetChild(i);
                if (child.name.StartsWith(overlayName, System.StringComparison.Ordinal) &&
                    (child.position - host.transform.position).sqrMagnitude < 4f)
                {
                    report.AppendLine($"  '{overlayName}' already hangs over '{host.name}'; not placed twice.");
                    return false;
                }
            }

            var hostBounds = CombinedBounds(host);
            if (hostBounds.size == Vector3.zero)
            {
                report.AppendLine($"  '{host.name}' has no measurable geometry, so '{overlayName}' was not placed.");
                return false;
            }

            var prefab = LoadModule(overlayName, report);
            if (prefab == null)
                return false;

            if (!KitchenModule.TryMeasure(prefab, out _, out var minY, out _))
                return false;

            // WORLD position, converted once: the host and the overlay can be rotated differently, so a local
            // offset would be measured in one frame and applied in another.
            var world = new Vector3(
                hostBounds.center.x,
                hostBounds.max.y + gapAboveHostTop - minY,
                hostBounds.center.z);

            var instance = Instantiate(prefab, parent, parent.InverseTransformPoint(world),
                Quaternion.identity, report);
            if (instance == null)
                return false;

            var placed = CombinedBounds(instance);
            report.AppendLine($"  + '{overlayName}' over '{host.name}'"
                              + $"  underside={placed.min.y:F3}  hostTop={hostBounds.max.y:F3}");
            return true;
        }

        private static GameObject LoadModule(string name, StringBuilder report)
        {
            var path = $"{PropLibrary}/{name}.prefab";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
                report.AppendLine("  MISSING module prefab: " + path);

            return prefab;
        }

        private static GameObject Instantiate(
            GameObject prefab, Transform parent, Vector3 local, Quaternion rotation, StringBuilder report)
        {
            var instance = PrefabUtility.InstantiatePrefab(prefab, parent) as GameObject;
            if (instance == null)
            {
                report.AppendLine("  FAILED to instantiate '" + prefab.name + "'.");
                return null;
            }

            instance.transform.SetLocalPositionAndRotation(local, rotation);
            return instance;
        }

        private static Transform FindChild(Transform parent, string name)
        {
            for (var i = 0; i < parent.childCount; i++)
            {
                var child = parent.GetChild(i);
                if (child.name == name || child.name.StartsWith(name + " ", System.StringComparison.Ordinal))
                    return child;
            }

            return null;
        }

        /// <summary>
        ///     The combined WORLD bounds of a hierarchy's renderers. Empty when it has none, which callers treat
        ///     as "not measurable" rather than as a point at the origin.
        /// </summary>
        private static Bounds CombinedBounds(GameObject go)
        {
            var renderers = go.GetComponentsInChildren<Renderer>(true);

            var bounds = new Bounds();
            var started = false;

            foreach (var r in renderers)
            {
                var b = r.bounds;
                if (b.size == Vector3.zero)
                    continue;

                if (!started)
                {
                    bounds = b;
                    started = true;
                }
                else
                {
                    bounds.Encapsulate(b);
                }
            }

            return bounds;
        }
    }
}
#endif
