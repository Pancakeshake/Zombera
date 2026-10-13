#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.BuildingSystem;

namespace Zombera.Editor
{
    /// <summary>
    ///     The FITTED-RUN half of <see cref="RoomPropPlacementTool"/>: one continuous kitchen run, chained socket
    ///     to socket, plus an island when the room can be walked round it.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE SEATING IS THE SAME LOGIC THE WORKING TEST USES, deliberately and in the same order, because that
    ///     logic is measured and this one has already been wrong once. From <c>BuildEverythingRunTest.Chain</c>:
    ///     the first piece's LEFT socket is placed at the run's start point with the wall rotation, and every
    ///     later piece's RIGHT socket is MATED onto the previous piece's LEFT socket. An appliance is then given a
    ///     SECOND constraint — its Back socket is seated on the wall plane — because an appliance is deeper than a
    ///     cabinet and would otherwise stand through the plaster.
    ///     </para>
    ///     <para>
    ///     THE EARLIER VERSION OF THIS FILE MEASURED RENDER BOUNDS AND SLID PIECES ALONG THE RUN AXIS, and it put
    ///     a whole kitchen outside the room: measured, a kitchen whose interior is z 4.50..7.40 had every cabinet
    ///     at z 7.40..8.00, on the far side of the wall. The cause was mixing frames — a room-local plan coordinate
    ///     seated against a world-space wall plane, with two negations in between that cancelled into the wrong
    ///     answer. The test's logic has no such seam: the start point and the wall plane are both WORLD, and the
    ///     chain does the rest.
    ///     </para>
    /// </remarks>
    public static partial class RoomPropPlacementTool
    {
        /// <summary>Parts per thousand, for the millimetre figures this reports.</summary>
        private const float Mm = 1000f;

        /// <summary>How high a wall cupboard's underside hangs above the worktop, in metres.</summary>
        private const float Splashback = 0.600f;

        /// <summary>
        ///     The half-turn this pack's kitchen modules need on top of <see cref="RoomPropModule.FacingYaw"/>.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     MEASURED, NOT DERIVED, and it contradicts the palette. Every kitchen module in
        ///     <c>Kitchen_RoomPropPalette.asset</c> carries <c>frontIsNegativeZ = 0</c> — so
        ///     <see cref="RoomPropModule.FacingYaw"/> adds nothing and the run comes out at the wall's own yaw. On
        ///     this room's +Z wall (yaw 180, inward normal -Z) that put the BASE row's carcasses at z 6.60..7.20
        ///     with their DOORS towards -Z: correct-looking from the room, but the doors were on the side away from
        ///     the wall and the 0.20 m of run depth stood off it. With the half-turn the row seats at z 6.80..7.40,
        ///     back flush on the plaster, which is what the reference test produces and what the palette's
        ///     <c>frontIsNegativeZ</c> flag cannot produce on its own.
        ///     </para>
        ///     <para>
        ///     THE FLAG IS NOT THE FIX. Setting <c>frontIsNegativeZ = 1</c> for the 119 kitchen entries was tried
        ///     and is worse — it flips width-dependent bounds at the same time — and the asset is untracked in
        ///     git, so the rebuild that wrote it is not recoverable from version control. Keep the correction here,
        ///     at the one place that consumes it, and treat the palette's missing flag as a known measurement gap.
        ///     </para>
        /// </remarks>
        private const float FacingFlipDegrees = 180f;

        /// <summary>
        ///     Plans and builds a fitted kitchen run for one room, with an island when the footprint allows one.
        /// </summary>
        private static PlacementResult PlaceFittedRun(
            Session session, RoomScan.RoomCandidate room, RoomPropPalette palette,
            RoomPlacementRequest request, List<RoomPropModule> modules, int seed)
        {
            var result = new PlacementResult();

            var islandIndex = -1;
            for (var i = 0; i < modules.Count; i++)
            {
                if (modules[i].Role == RoomPropRole.Island)
                {
                    islandIndex = i;
                    break;
                }
            }

            var plan = RoomPropPlacer.TryPlanFittedKitchen(request, modules, palette.jointOverlap,
                palette.runDepth, islandIndex);

            Debug.Log($"[PropPlacement] {room.Label}: {plan.Note}");
            if (plan.IslandReason != null)
                Debug.Log($"[PropPlacement] {room.Label}: no island — {plan.IslandReason}");

            if (!plan.Ok)
            {
                result.Reason = $"no fitted run: {plan.Note}";
                Debug.LogWarning($"[PropPlacement] {room.Label} left EMPTY: {result.Reason}.");
                return result;
            }

            var container = ReplaceContainer(session, room);
            var built = new List<GameObject>(plan.Pieces.Count + plan.Freestanding.Count + 2);
            var seams = new List<string>(plan.Pieces.Count + 2);
            var worstSeam = 0f;

            // ── 1. THE BASE RUN, chained exactly as the test chains it ───────────────────────────────────────
            var wallRun = RoomPropPlacer.BuildWallRuns(request.Interior)[plan.WallId];
            var root = session.Root.transform;
            var wallPoint = room.ToWorld(root, PointOnWall(plan.WallId, 0f, plan.WallCoord));
            var runStart = room.ToWorld(root, PointOnWall(plan.WallId, plan.RunFrom, plan.WallCoord));

            // THE WALL'S INWARD DIRECTION, from the run rather than from the yaw. The wall yaw points a prop
            // whose front is local +Z into the room; the inward normal is the same statement without the module's
            // own front convention folded in, and the two must not be confused — one is geometry, the other is a
            // per-prefab correction.
            var inwardNormal = new Vector3(wallRun.InwardNormal.x, 0f, wallRun.InwardNormal.y);

            var cursor = runStart;
            var previous = (GameObject)null;
            var hobCabinet = (GameObject)null;
            var hobBaseIndex = -1;

            for (var i = 0; i < plan.Pieces.Count; i++)
            {
                var piece = plan.Pieces[i];
                var module = modules[piece.ModuleIndex];
                var instance = InstantiateProp(container.transform, palette, module);

                if (instance == null)
                {
                    seams.Add($"  !! could not resolve '{module.Prefab}'");
                    continue;
                }

                // THE MODULE'S OWN FRONT CONVENTION DECIDES THE YAW. The wall yaw points a prop whose front is
                // local +Z into the room; a module authored the other way round needs 180 more. Every kitchen
                // module in this pack measures frontIsNegativeZ = 0, and with that the base run comes out at yaw
                // 180 against a +Z wall — which is the WRONG way round, so the extra half-turn below is not
                // optional. The wall units inherit this rotation rather than deriving their own, so the two rows
                // cannot disagree.
                var pieceRotation = root.rotation * Quaternion.Euler(0f, module.FacingYaw(plan.WallYaw), 0f)
                                    * Quaternion.Euler(0f, FacingFlipDegrees, 0f);

                if (previous == null)
                {
                    // THE FIRST PIECE IS PLACED ALONG THE RUN, THEN SEATED ON THE WALL — in that order, because
                    // each call moves the whole piece and the second must be free to correct the first.
                    //
                    // The chain preserves the BACK PLANE: every Left/Right socket pair lies on it, which is the
                    // documented property that makes a straight run come out straight AND flush. So seating the
                    // first piece's back on the wall face fixes the depth for all of them. Placing only the Left
                    // socket fixes the run axis and leaves the depth wherever the prefab's pivot happened to be —
                    // measured, a whole kitchen with its FRONTS against the wall and its carcasses standing out
                    // through the plaster, every joint perfect.
                    if (!PropSnapSockets.TryPlaceSocketAt(instance.transform, PropSnapSockets.SocketLeft, cursor,
                            pieceRotation))
                        seams.Add("  !! first piece has no Left socket");

                    if (!PropSnapSockets.TrySeatSocketOnPlane(instance.transform, PropSnapSockets.SocketBack,
                            wallPoint, inwardNormal, instance.transform.rotation))
                        seams.Add("  !! first piece has no Back socket to seat on the wall");
                }
                else
                {
                    // EVERY LATER PIECE: Right socket onto the previous piece's LEFT socket. This is the mate the
                    // test uses, and it is why a run comes out continuous rather than spaced by a sum of widths.
                    var target = PropSnapSockets.FindSocket(previous.transform, PropSnapSockets.SocketLeft);
                    if (target == null || !PropSnapSockets.TryMateTo(instance.transform, PropSnapSockets.SocketRight,
                            target))
                        seams.Add($"  could not mate {instance.name}");
                }

                // AN APPLIANCE GETS THE SECOND CONSTRAINT. Deeper than a cabinet, so without this its back stands
                // through the plaster — the same fix the L-shaped kitchen needed. The normal is the PIECE'S OWN
                // FORWARD, which is outward by definition, so this stays correct whatever the front convention is.
                if (IsAppliance(module))
                    PropSnapSockets.TrySeatSocketOnPlane(instance.transform, PropSnapSockets.SocketBack,
                        wallPoint, instance.transform.forward, instance.transform.rotation);

                // THE HOB REMEMBERS ITS CABINET BY POSITION IN THE RUN, not by object. A reference taken here goes
                // stale the moment the run is shifted, and every cabinet in a family shares one name — so it
                // cannot be re-found by name either. Measured: a hob placed from a pre-shift reference ended up
                // 5.1 m from the cabinet it was supposed to sit on.
                if (PropSnapSockets.FindSocket(instance.transform, "SnapSocket_Hob") != null)
                {
                    hobCabinet = instance;
                    hobBaseIndex = i;
                }

                // The seam is MEASURED, not assumed: the gap between the two sockets that were just joined.
                if (previous != null)
                {
                    var from = PropSnapSockets.FindSocket(previous.transform, PropSnapSockets.SocketLeft);
                    var to = PropSnapSockets.FindSocket(instance.transform, PropSnapSockets.SocketRight);
                    if (from != null && to != null)
                        worstSeam = Mathf.Max(worstSeam, Vector3.Distance(from.position, to.position));
                }

                built.Add(instance);
                previous = instance;
            }

            // ── 2. WALL CUPBOARDS ABOVE, on the same stack planner the test uses ─────────────────────────────
            //
            // THEY INHERIT THE RUN'S OWN ROTATION rather than computing one. Both layers were deriving their yaw
            // from the wall independently, which is two chances to disagree about a convention — and they did:
            // measured, a top row that was correctly aligned over the base run and turned end-for-end, so the
            // uppers presented their backs. A cupboard above a cabinet faces the same way as the cabinet, by
            // definition, so the base run's rotation is the answer and there is nothing to derive.
            var counterY = TopOf(built);
            var undersideY = counterY + Splashback;
            var runRotation = built.Count > 0 ? built[0].transform.rotation : root.rotation;

            var uppers = PlaceFittedUppers(container.transform, palette, modules, plan, room, root,
                runRotation, wallPoint, counterY, undersideY, hobBaseIndex, seams);

            // ── 3. THE RUN IS SEATED AGAINST ITS WALL ───────────────────────────────────────────────────────
            // BASE AND WALL UNITS ARE SEATED SEPARATELY, because they stand at DIFFERENT DEPTHS and one box
            // covering both hides that: measured, the base run's back was at 6.80 and the wall run's at 7.18
            // against a wall face at 7.40, so a combined-box correction could only ever satisfy one of them. The
            // base run defines the kitchen — wall cupboards are then hung off its worktop — so it is seated first
            // and the uppers follow it to the wall.
            var runShift = SeatRunAgainstWall(built, wallPoint, inwardNormal);
            if (Mathf.Abs(runShift) > 1e-4f)
                seams.Add($"  base run moved {runShift * Mm:F1} mm to sit against the wall");

            var upperShift = SeatRunAgainstWall(uppers, wallPoint, inwardNormal);
            if (Mathf.Abs(upperShift) > 1e-4f)
                seams.Add($"  wall run moved {upperShift * Mm:F1} mm to sit against the wall");

            // ── 3a. THE UPPERS FOLLOW THE BASE RUN ───────────────────────────────────────────────────────────
            // The two layers are placed INDEPENDENTLY — the base is chained from the wall's run start and the
            // uppers from the stack planner — so they arrive with whatever relative offset their two origins
            // happen to produce. Measured: base span 4.50..10.36 against wall span 9.79..14.83, a 5.29 m offset.
            //
            // THE CORRECTION IS THE MEASURED OFFSET BETWEEN THE LAYERS, not the distance the base run moved.
            // Handing the uppers the base's displacement is what made this worse: the base was clamped 4.97 m
            // while the uppers were already within 0.32 m of it, so adding 4.97 to them opened a 5.29 m gap out of
            // a 0.32 m one. Measure the thing you want to be zero.
            var axis = root.rotation * (wallRun.RunsAlongX ? Vector3.right : Vector3.forward);
            var baseSpan = Span(built, axis);
            var upperSpan = Span(uppers, axis);
            var layerOffset = upperSpan.x - baseSpan.x;

            if (uppers.Count > 0 && Mathf.Abs(layerOffset) > 1e-3f)
            {
                foreach (var piece in uppers)
                    piece.transform.position -= axis * layerOffset;

                seams.Add($"  wall run moved {layerOffset * Mm:F1} mm to line up over the base run");
            }

            // Then the base run is brought inside the room, and the uppers follow it by the SAME displacement so
            // the two stay aligned.
            var outerShift = SeatRunAlongWall(built, room.Interior, root, wallRun);
            if (Mathf.Abs(outerShift) > 1e-4f)
            {
                seams.Add($"  run moved {outerShift * Mm:F1} mm along the wall to stay on it");

                foreach (var piece in uppers)
                    piece.transform.position += axis * outerShift;
            }

            // ── 3b. THE HOB ONTO ITS CABINET, by its own registration socket ────────────────────────────────
            // LAST, AFTER EVERY SHIFT, and resolved by POSITION IN THE RUN rather than by a captured reference:
            // the shift moves the run, so a hob hung off a socket read before it lands wherever the cabinet used
            // to be. Measured: 5.1 m from the cabinet under it.
            var hobCabinetFinal = hobBaseIndex >= 0 && hobBaseIndex < built.Count ? built[hobBaseIndex] : null;
            var hob = PlaceHobOnCabinet(container.transform, palette, modules, hobCabinetFinal, seams);

            // ── 3c. THE BASIN INTO THE SINK CABINET, the same way ───────────────────────────────────────────
            var basin = PlaceBasinInSink(container.transform, palette, modules, built, seams);

            // ── 4. THE FREESTANDING PIECES: an island, and storage on another wall ───────────────────────────
            var freestanding = PlaceFittedFreestanding(container.transform, palette, modules, plan, request, room,
                root);

            var placed = built.Count + uppers.Count + freestanding.Count + (hob != null ? 1 : 0) +
                         (basin != null ? 1 : 0);
            result.Placements = new List<RoomPropPlacement>(0);
            result.Placed = placed;
            result.Ok = placed > 0;
            result.Reason = result.Ok
                ? $"fitted kitchen: {built.Count} base + {uppers.Count} wall + " +
                  $"{(hob != null ? 1 : 0)} hob + {(basin != null ? 1 : 0)} basin + " +
                  $"{freestanding.Count} free-standing = {placed} prop(s), " +
                  $"style {plan.Family ?? "mixed"}, worst joint {worstSeam * Mm:F3} mm"
                : "the plan produced nothing";

            Debug.Log($"[PropPlacement] {result.Reason} (seed={seed}, wall={plan.WallId}, " +
                      $"run {plan.RunFrom:F3}..{plan.RunTo:F3}, start gap {plan.StartGap:F3} m)");

            WriteSeamReport(room, plan, wallRun, wallPoint, counterY, undersideY, built, uppers, freestanding,
                hob, basin, seams, worstSeam);
            return result;
        }

        /// <summary>
        ///     Hangs the wall cupboards on the SAME stack planner the test uses, over the base run just built.
        /// </summary>
        /// <remarks>
        ///     THE HOOD IS ANCHORED ON ITS HOB, and that is the whole point of <c>StackWallRun</c>: chaining the
        ///     wall arm independently drifts by the sum of the width differences ahead of the appliance — measured
        ///     at 185.8 mm on the L-shaped kitchen, because a hood is 0.7929 of run against a cabinet's 0.4207.
        /// </remarks>
        /// <param name="hobBaseIndex">
        ///     THE POSITION IN THE RUN of the cabinet carrying the hob, or -1 when the run has none. It is an
        ///     INDEX and not the cabinet itself. An earlier version passed the cabinet and recovered its slot by
        ///     comparing <c>modules[…].Prefab</c> against the instance's <c>name</c> — but an instantiated prefab is
        ///     named "CabinetBase_A03 Variant" while the palette holds "CabinetBase_A03", so the comparison matched
        ///     nothing, the index stayed -1, and the hood silently anchored to slot 0. Measured on this kitchen: the
        ///     hob at x 4.71 with its hood 4.69 m away at x 9.40, one at each end of a 5.86 m run. The index is
        ///     already known where the base run is built, so it is carried across rather than re-derived.
        /// </param>
        private static List<GameObject> PlaceFittedUppers(
            Transform container, RoomPropPalette palette, List<RoomPropModule> modules,
            in RoomPropPlacer.KitchenRunPlan plan, RoomScan.RoomCandidate room, Transform root,
            Quaternion runRotation, Vector3 wallPoint, float counterY, float undersideY, int hobBaseIndex,
            List<string> seams)
        {
            var hung = new List<GameObject>(8);

            // A WALL CUPBOARD, NOT A BASIN, NOT A CORNER UNIT, AND THE SAME DOOR STYLE AS THE BASE RUN.
            //
            // The pack mixes all of these under "does not stand on the floor": a wall unit hangs at 0.63, a
            // drop-in basin sits at 0.80 in a cutout, and a corner cabinet is a 0.78 m L-shaped carcass. And the
            // families are otherwise IDENTICAL — every one is 0.4207 of run and 0.6001 deep — so hanging a
            // different family on the wall is not a geometry error and no clearance check can see it. Measured:
            // a run of family A with uppers cycling A, B, C, D, which is four door styles in one kitchen.
            var uppers = new List<RoomPropModule>(16);
            for (var i = 0; i < modules.Count; i++)
            {
                var m = modules[i];
                if (!m.IsValid || m.StandsOnFloor || m.Freestanding || m.IsCornerUnit)
                    continue;

                // A PIECE WITH NO FAMILY IS NOT A STYLE CHOICE. A hood is "KitchenExhaust03" — there is no
                // exhaust per door finish, so it has no letter to match and excluding it for that reason took the
                // hood out of every kitchen. Only a piece that HAS a family can clash with the run's.
                var pieceFamily = FamilyOf(m.Prefab);
                if (plan.Family != null && pieceFamily != null && pieceFamily != plan.Family)
                    continue;

                uppers.Add(m);
            }

            // A family-less piece can still hang (the hood), so this only runs when nothing at all was found.
            if (uppers.Count == 0 && plan.Family != null)
                for (var i = 0; i < modules.Count; i++)
                {
                    var m = modules[i];
                    if (m.IsValid && !m.StandsOnFloor && !m.Freestanding && FamilyOf(m.Prefab) == plan.Family)
                        uppers.Add(m);
                }

            // Nothing in that family hangs at all: better a mixed wall than a bare one.
            if (uppers.Count == 0)
                for (var i = 0; i < modules.Count; i++)
                    if (modules[i].IsValid && !modules[i].StandsOnFloor && !modules[i].Freestanding)
                        uppers.Add(modules[i]);

            // ── CUPBOARDS ARE CUPBOARDS; THE HOOD IS PLACED ONCE ────────────────────────────────────────────
            //
            // A HOOD IS A FITTING, NOT A REPEATING UNIT. It was in the rotation with the cupboards, so a 12-unit
            // wall cycled through it and hung SIX exhaust hoods along one run — measured — because nothing said it
            // may appear only once. It is therefore taken out of the rotation and placed deliberately over the
            // cabinet the hob sits on.
            var cupboards = new List<RoomPropModule>(16);
            var hood = (RoomPropModule?)null;

            foreach (var m in uppers)
            {
                if (ApplianceKindOf(m.Prefab) == "hood")
                {
                    if (hood == null)
                        hood = m;

                    continue;
                }

                cupboards.Add(m);
            }

            if (cupboards.Count == 0 || plan.Pieces.Count == 0)
                return hung;

            // The widest cupboard is not the hood — that is now a separate list — so any cupboard anchors the
            // rotation. The choice is by width so the arrangement is deterministic.
            var arrangement = new List<RoomPropModule>(plan.Pieces.Count);
            var slotCursor = 0;
            for (var i = 0; i < plan.Pieces.Count; i++)
            {
                // The hood sits over the hob's cabinet; every other slot takes a cupboard in turn.
                if (i == hobBaseIndex && hood != null)
                {
                    arrangement.Add(hood.Value);
                    continue;
                }

                arrangement.Add(cupboards[slotCursor++ % cupboards.Count]);
            }

            var widths = new List<float>(arrangement.Count);
            var spans = new List<RoomPropPlacer.BaseSpan>(arrangement.Count);
            for (var i = 0; i < plan.Pieces.Count; i++)
            {
                var box = plan.Pieces[i];
                var module = modules[box.ModuleIndex];
                widths.Add(arrangement[i].AxisFootprint);
                spans.Add(new RoomPropPlacer.BaseSpan(box.Cursor, box.Cursor + module.AxisFootprint));
            }

            // THE HOOD IS CENTRED ON THE HOB'S CABINET, via the same stack planner the test uses — which is what
            // stops the 185.8 mm drift a pair of independently chained arms produces.
            var map = hobBaseIndex >= 0
                ? RoomPropPlacer.AlignWallToBase(arrangement.Count, (hobBaseIndex, hobBaseIndex))
                : RoomPropPlacer.AlignWallToBase(arrangement.Count, (0, 0));

            var stack = RoomPropPlacer.StackWallRun(spans, widths, map, 0f);

            foreach (var piece in stack.Pieces)
            {
                var module = arrangement[piece.Index % arrangement.Count];
                var instance = InstantiateProp(container, palette, module);
                if (instance == null)
                    continue;

                var along = room.ToWorld(root, PointOnWall(plan.WallId, piece.Left, plan.WallCoord));

                // THE RUN'S OWN ROTATION, inherited — see the call site for why this is not re-derived.
                var upperRotation = runRotation;

                if (!PropSnapSockets.TryPlaceSocketAt(instance.transform, PropSnapSockets.SocketLeft, along,
                        upperRotation))
                {
                    seams.Add($"  !! upper '{module.Prefab}' has no Left socket");
                    Object.DestroyImmediate(instance);
                    continue;
                }

                // A CUPBOARD CARRIES ITS LEFT SOCKET AT ITS UNDERSIDE, so one call sets the mounting height for
                // every wall unit — including a hood, whose Left socket is its canopy bottom.
                PropSnapSockets.TrySetSocketHeight(instance.transform, PropSnapSockets.SocketLeft, undersideY);
                hung.Add(instance);
            }

            return hung;
        }

        /// <summary>The island and any storage the planner put on another wall.</summary>
        private static List<GameObject> PlaceFittedFreestanding(
            Transform container, RoomPropPalette palette, List<RoomPropModule> modules,
            in RoomPropPlacer.KitchenRunPlan plan, in RoomPlacementRequest request, RoomScan.RoomCandidate room,
            Transform root)
        {
            var made = new List<GameObject>(2);

            foreach (var index in plan.Freestanding)
            {
                if (index < 0 || index >= modules.Count)
                    continue;

                var module = modules[index];
                var instance = InstantiateProp(container, palette, module);
                if (instance == null)
                    continue;

                Vector3 world;
                float yaw;

                if (module.Role == RoomPropRole.Island)
                {
                    world = room.ToWorld(root, new Vector3(request.Interior.center.x, module.BelowPivot,
                        request.Interior.center.y));
                    yaw = module.FacingYaw(0f);
                }
                else if (plan.StorageWallId >= 0)
                {
                    var storage = RoomPropPlacer.BuildWallRuns(request.Interior)[plan.StorageWallId];
                    var along = storage.RunStart + module.AxisFootprint * 0.5f +
                                RoomPropPlacer.DefaultEndInset;
                    world = room.ToWorld(root, PointOnWall(plan.StorageWallId, along, storage.WallCoord));
                    yaw = module.FacingYaw(storage.Yaw);
                }
                else
                {
                    Object.DestroyImmediate(instance);
                    continue;
                }

                instance.transform.SetPositionAndRotation(world,
                    root.rotation * Quaternion.Euler(0f, yaw, 0f));
                made.Add(instance);
            }

            return made;
        }

        /// <summary>Instantiates one palette module into the container, or null when it cannot be resolved.</summary>
        private static GameObject InstantiateProp(Transform container, RoomPropPalette palette,
            in RoomPropModule module)
        {
            var prefab = ResolveProp(palette, module.Prefab, module.Guid, null);
            if (prefab == null)
            {
                Debug.LogWarning($"[PropPlacement] Missing prop prefab '{module.Prefab}'.");
                return null;
            }

            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, container);
            instance.name = module.Prefab;
            return instance;
        }

        /// <summary>True for the pieces that need the extra Back constraint — an appliance is deeper than a cabinet.</summary>
        /// <remarks>
        ///     The same two families the test names: a refrigerator or an oven. They are the pieces whose depth
        ///     exceeds the run's, so without the second constraint they stand through the plaster.
        /// </remarks>
        private static bool IsAppliance(in RoomPropModule module)
        {
            var n = module.Prefab ?? string.Empty;
            return n.StartsWith("Refrigerator") || n.StartsWith("KitchenOven");
        }

        /// <summary>The four cutout corners a sink cabinet and its basin share.</summary>
        private static readonly string[] SinkCornerSockets =
        {
            "SnapSocket_SinkFrontLeft", "SnapSocket_SinkFrontRight",
            "SnapSocket_SinkBackLeft", "SnapSocket_SinkBackRight",
        };

        /// <summary>
        ///     Drops the basin into the sink cabinet's cutout, on the four corner sockets that define it.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A SINK IS TWO PIECES. The cabinet is the run member — chained, seated, joint-perfect — and the basin
        ///     is a DROP-IN that lands in the hole cut through its worktop. Four corner sockets register them
        ///     (<c>SnapSocket_SinkFrontLeft</c> and its three companions), one set on the cabinet at the cutout's
        ///     corners and a matching set on the basin, so seating is one call and the fit is then MEASURED
        ///     against the other three.
        ///     </para>
        ///     <para>
        ///     WITHOUT THIS THE KITCHEN HAS A SINK CABINET AND NO BASIN, which reads as a hole in the worktop.
        ///     Measured: a run with CabinetBase_A_Sink placed and no Sink module anywhere in the room.
        ///     </para>
        /// </remarks>
        private static GameObject PlaceBasinInSink(Transform container, RoomPropPalette palette,
            List<RoomPropModule> modules, List<GameObject> built, List<string> seams)
        {
            // The sink cabinet is the base unit carrying the cutout's corner sockets.
            GameObject sinkCabinet = null;
            foreach (var piece in built)
                if (PropSnapSockets.FindSocket(piece.transform, SinkCornerSockets[0]) != null)
                {
                    sinkCabinet = piece;
                    break;
                }

            if (sinkCabinet == null)
            {
                seams.Add("  no base unit carries the sink cutout sockets, so no basin was placed");
                return null;
            }

            RoomPropModule? basinModule = null;
            for (var i = 0; i < modules.Count; i++)
            {
                var m = modules[i];
                if (!m.IsValid || m.Role != RoomPropRole.Washing)
                    continue;

                basinModule = m;
                break;
            }

            if (basinModule == null)
            {
                seams.Add("  the palette offers no Washing module, so no basin was placed");
                return null;
            }

            var basin = InstantiateProp(container, palette, basinModule.Value);
            if (basin == null)
                return null;

            var hole = PropSnapSockets.FindSocket(sinkCabinet.transform, SinkCornerSockets[0]);
            if (!PropSnapSockets.TryPlaceSocketAt(basin.transform, SinkCornerSockets[0], hole.position,
                    sinkCabinet.transform.rotation))
            {
                seams.Add($"  basin '{basinModule.Value.Prefab}' has no {SinkCornerSockets[0]}");
                Object.DestroyImmediate(basin);
                return null;
            }

            // MEASURED against the other three corners, not trusted from the one that was seated: a square
            // registered by a single corner can still be rotated into the hole.
            var worst = 0f;
            foreach (var corner in SinkCornerSockets)
            {
                var a = PropSnapSockets.FindSocket(basin.transform, corner);
                var b = PropSnapSockets.FindSocket(sinkCabinet.transform, corner);
                if (a == null || b == null)
                {
                    seams.Add($"  basin fit unmeasurable: '{corner}' missing on one side");
                    return basin;
                }

                worst = Mathf.Max(worst, Vector3.Distance(a.position, b.position));
            }

            seams.Add($"  basin registered on 4 corner sockets, worst corner error {worst * Mm:F3} mm");
            return basin;
        }

        /// <summary>
        ///     Slides the run along its wall until it lies within the room's extent on that wall. APPLIES the move.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A SEPARATE AXIS FROM SEATING. Seating corrects the depth, along the wall normal; this corrects the
        ///     run's position ALONG the wall, which the chain sets from the wall's own RunStart rather than from
        ///     the room. The two are perpendicular and neither can fix the other, which is why a run can be
        ///     perfectly flush and still half outside the room.
        ///     </para>
        ///     <para>
        ///     IT MOVES WHAT IT IS GIVEN and returns the distance, so the caller must not apply it again — an
        ///     earlier version did, and put the kitchen at x 14.49 against a room starting at 4.50. Returns 0 when
        ///     no move was needed, which is also the value to test for "did anything happen".
        ///     </para>
        /// </remarks>
        private static float SeatRunAlongWall(List<GameObject> pieces, Rect interior, Transform root,
            in WallRun wallRun)
        {
            if (pieces.Count == 0)
                return 0f;

            var bounds = new Bounds();
            var first = true;
            foreach (var piece in pieces)
                foreach (var renderer in piece.GetComponentsInChildren<Renderer>(true))
                {
                    if (first) { bounds = renderer.bounds; first = false; }
                    else bounds.Encapsulate(renderer.bounds);
                }

            if (first)
                return 0f;

            // The wall's own run direction, in world, and the room's extent along it.
            var axis = root.rotation * (wallRun.RunsAlongX ? Vector3.right : Vector3.forward);

            var roomMin = root.TransformPoint(new Vector3(interior.xMin, 0f, interior.yMin));
            var roomMax = root.TransformPoint(new Vector3(interior.xMax, 0f, interior.yMax));
            var lo = Mathf.Min(Vector3.Dot(roomMin, axis), Vector3.Dot(roomMax, axis));
            var hi = Mathf.Max(Vector3.Dot(roomMin, axis), Vector3.Dot(roomMax, axis));

            var half =
                Mathf.Abs(bounds.extents.x * axis.x) +
                Mathf.Abs(bounds.extents.y * axis.y) +
                Mathf.Abs(bounds.extents.z * axis.z);
            var low = Vector3.Dot(bounds.center, axis) - half;
            var high = Vector3.Dot(bounds.center, axis) + half;

            var shift = 0f;
            if (low < lo)
                shift = lo - low;
            else if (high > hi)
                shift = hi - high;

            if (Mathf.Abs(shift) < 1e-4f)
                return 0f;

            foreach (var piece in pieces)
                piece.transform.position += axis * shift;

            return shift;
        }

        /// <summary>Prints the world span of each layer, so a misalignment names its own size.</summary>
        private static void LogSpans(List<string> seams, List<GameObject> built, List<GameObject> uppers,
            Transform root, in WallRun wallRun, float outerShift)
        {
            var axis = root.rotation * (wallRun.RunsAlongX ? Vector3.right : Vector3.forward);

            var baseSpan = Span(built, axis);
            var upperSpan = Span(uppers, axis);

            seams.Add($"  LAYER SPANS base {baseSpan.x:F2}..{baseSpan.y:F2}  " +
                      $"wall {upperSpan.x:F2}..{upperSpan.y:F2}  " +
                      $"baseToWall {upperSpan.x - baseSpan.x:F2}  (shift applied {outerShift:F2})");
        }

        /// <summary>The low and high extremes of a set of pieces along an axis.</summary>
        private static Vector2 Span(List<GameObject> pieces, Vector3 axis)
        {
            var low = float.MaxValue;
            var high = float.MinValue;

            foreach (var piece in pieces)
                foreach (var renderer in piece.GetComponentsInChildren<Renderer>(true))
                {
                    var half = Mathf.Abs(renderer.bounds.extents.x * axis.x) +
                               Mathf.Abs(renderer.bounds.extents.y * axis.y) +
                               Mathf.Abs(renderer.bounds.extents.z * axis.z);
                    var centre = Vector3.Dot(renderer.bounds.center, axis);
                    low = Mathf.Min(low, centre - half);
                    high = Mathf.Max(high, centre + half);
                }

            return low > high ? Vector2.zero : new Vector2(low, high);
        }

        /// <summary>
        ///     Moves the whole run so its BACK sits exactly on its wall, and returns the distance moved.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     ONE CORRECTION OVER THE RUN, NOT ONE PER PIECE, so the joints the chain has just solved are
        ///     preserved — a per-piece nudge would put back exactly the gaps the socket mate exists to remove.
        ///     </para>
        ///     <para>
        ///     IT BENDS TO THE WALL, NOT TO "INSIDE THE ROOM". Two earlier versions each fixed half of this and
        ///     broke the other half. Clamping until the run was merely INSIDE left it 0.20 m clear of the wall;
        ///     pushing it until the back touched drove it through the plaster, because the extreme it measured was
        ///     the wrong one. Both were asking "is it in the room", when the question is "is its back ON the wall".
        ///     </para>
        ///     <para>
        ///     THE EXTREME IS MEASURED FROM THE RENDER BOX, projected onto the outward normal, so it does not
        ///     care which local axis is the depth: the wall-side face is whichever extreme reaches furthest toward
        ///     the wall.
        ///     </para>
        /// </remarks>
        private static float SeatRunAgainstWall(List<GameObject> pieces, Vector3 wallPoint, Vector3 inwardNormal)
        {
            if (pieces.Count == 0)
                return 0f;

            var bounds = new Bounds();
            var first = true;
            foreach (var piece in pieces)
                foreach (var renderer in piece.GetComponentsInChildren<Renderer>(true))
                {
                    if (first) { bounds = renderer.bounds; first = false; }
                    else bounds.Encapsulate(renderer.bounds);
                }

            if (first)
                return 0f;

            // WORK IN WORLD COORDINATES, NOT THROUGH THE NORMAL. Projecting onto a signed direction and then
            // subtracting a projected half-extent produced a shift that moved the run 1.5 m the wrong way —
            // measured, backs at 8.20 against a wall at 7.40. The sign of a dot product is not a thing to reason
            // about twice; the box's own world extents are unambiguous.
            var outward = -inwardNormal;
            var back = bounds.center + Vector3.Scale(bounds.extents, outward);

            // How far the WALL-SIDE face is from the wall, signed along the outward direction.
            var gap = Vector3.Dot(wallPoint - back, outward);
            if (Mathf.Abs(gap) < 1e-4f)
                return 0f;

            foreach (var piece in pieces)
                piece.transform.position += outward * gap;

            return gap;
        }

        /// <summary>
        ///     Places the hob on its cabinet's registration socket, exactly as the test does.
        /// </summary>
        /// <remarks>
        ///     A HOB IS NOT A CHAINED PIECE. It is a cooktop that drops ONTO a base unit, and it carries no run
        ///     sockets — so a planner that puts one in the chain cannot mate it anywhere. Measured: "could not mate
        ///     GasStove01", and the same for two more appliances.
        /// </remarks>
        private static GameObject PlaceHobOnCabinet(Transform container, RoomPropPalette palette,
            List<RoomPropModule> modules, GameObject hobCabinet, List<string> seams)
        {
            if (hobCabinet == null)
            {
                seams.Add("  !! no cabinet carries a SnapSocket_Hob, so no hob was placed");
                return null;
            }

            var target = PropSnapSockets.FindSocket(hobCabinet.transform, "SnapSocket_Hob");
            if (target == null)
            {
                seams.Add($"  !! '{hobCabinet.name}' was chosen for the hob but has no SnapSocket_Hob");
                return null;
            }

            var hob = (RoomPropModule?)null;
            for (var i = 0; i < modules.Count; i++)
            {
                var module = modules[i];
                if (!module.IsValid || module.Prefab.IndexOf("GasStove", System.StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                hob = module;
                break;
            }

            if (hob == null)
            {
                seams.Add("  !! the palette offers no GasStove module, so no hob was placed");
                return null;
            }

            var instance = InstantiateProp(container, palette, hob.Value);
            if (instance == null)
            {
                seams.Add($"  !! could not resolve hob '{hob.Value.Prefab}'");
                return null;
            }

            // ROTATION COMES FROM THE CABINET, not from the wall: the cabinet below is already turned to the run,
            // and using the wall's yaw is how a hob ends up lying across the bench instead of along it.
            if (PropSnapSockets.TryPlaceSocketAt(instance.transform, "SnapSocket_Hob", target.position,
                    hobCabinet.transform.rotation))
                return instance;

            seams.Add($"  !! hob '{hob.Value.Prefab}' has no SnapSocket_Hob");
            Object.DestroyImmediate(instance);
            return null;
        }

        /// <summary>
        ///     The appliance kind a kitchen prefab name declares, or null. Mirrors the planner's own test.
        /// </summary>
        /// <remarks>
        ///     Read AFTER the family prefix, because <c>CabinetBase_A_Sink</c> is a cabinet by prefix and a sink by
        ///     piece — testing the whole name would see "cabinet" and stop.
        /// </remarks>
        private static string ApplianceKindOf(string prefab)
        {
            if (string.IsNullOrEmpty(prefab))
                return null;

            var underscore = prefab.IndexOf('_');
            var piece = underscore >= 0 && underscore + 1 < prefab.Length
                ? prefab.Substring(underscore + 1)
                : prefab;
            var n = piece.ToLowerInvariant();

            if (n.Contains("microwave")) return "microwave";
            if (n.Contains("exhaust") || n.Contains("hood")) return "hood";
            if (n.Contains("oven")) return "oven";
            if (n.Contains("stove")) return "hob";
            if (n.Contains("fridge") || n.Contains("refrigerator")) return "fridge";
            if (n.Contains("sink")) return "sink";
            return null;
        }

        /// <summary>
        /// <summary>
        ///     The door-style family a kitchen prefab belongs to, or null when its name carries none.
        /// </summary>
        /// <remarks>
        ///     The letter in <c>CabinetWall_A05</c> is the finish, not a size — every family measures 0.4207 of run
        ///     and 0.6001 of depth, so the letter is the only thing that distinguishes them. Read from the name
        ///     because that is where the pack puts it; the palette stores no family field.
        /// </remarks>
        private static string FamilyOf(string prefab)
        {
            if (string.IsNullOrEmpty(prefab))
                return null;

            var underscore = prefab.IndexOf('_');
            if (underscore < 0 || underscore + 1 >= prefab.Length)
                return null;

            var letter = prefab[underscore + 1];
            return char.IsLetter(letter) ? char.ToUpperInvariant(letter).ToString() : null;
        }

        /// <summary>Both lists as one, so a correction can be applied across base and wall units together.</summary>
        private static List<GameObject> AllOf(List<GameObject> first, List<GameObject> second)
        {
            var all = new List<GameObject>(first.Count + second.Count);
            all.AddRange(first);
            all.AddRange(second);
            return all;
        }

        /// <summary>Highest point of the pieces given, or 0.</summary>
        private static float TopOf(List<GameObject> pieces)
        {
            var top = 0f;
            foreach (var piece in pieces)
                foreach (var renderer in piece.GetComponentsInChildren<Renderer>(true))
                    top = Mathf.Max(top, renderer.bounds.max.y);

            return top;
        }

        /// <summary>
        ///     Room-local point on a wall, from the run-axis coordinate and the off-wall one.
        /// </summary>
        /// <remarks>
        ///     A WALL RUNS ALONG ONE AXIS AND SITS AT A COORDINATE ON THE OTHER, and which is which is exactly what
        ///     the wall ids encode — walls -Z and +Z run along X, walls +X and -X run along Z.
        /// </remarks>
        private static Vector3 PointOnWall(int wallId, float along, float off)
        {
            var runsAlongX = wallId == 0 || wallId == 2;
            return runsAlongX ? new Vector3(along, 0f, off) : new Vector3(off, 0f, along);
        }

        /// <summary>
        ///     Writes what was built and where, so a wrong wall or a wrong side is visible without a render.
        /// </summary>
        private static void WriteSeamReport(RoomScan.RoomCandidate room, in RoomPropPlacer.KitchenRunPlan plan,
            in WallRun wallRun, Vector3 wallPoint, float counterY, float undersideY, List<GameObject> baseUnits,
            List<GameObject> uppers, List<GameObject> freestanding, GameObject hob, GameObject basin,
            List<string> seams, float worstSeam)
        {
            var sb = new System.Text.StringBuilder(4096);
            sb.AppendLine($"== FITTED KITCHEN — {room.Label} ==");
            sb.AppendLine($"   wall {plan.WallId} (runs along {(wallRun.RunsAlongX ? "X" : "Z")}), " +
                          $"yaw {plan.WallYaw:F1}, wallCoord {plan.WallCoord:F3}");
            sb.AppendLine($"   wall point (world) {wallPoint}");
            sb.AppendLine($"   run {plan.RunFrom:F3}..{plan.RunTo:F3} ({(plan.RunTo - plan.RunFrom):F3} m), " +
                          $"start gap {plan.StartGap:F3} m");
            sb.AppendLine($"   style family {plan.Family ?? "(none)"} — base and wall units share it");
            sb.AppendLine($"   counter top y {counterY:F4}   wall undersides y {undersideY:F4}");
            sb.AppendLine($"   worst joint = {worstSeam * Mm:F4} mm over " +
                          $"{baseUnits.Count + uppers.Count} chained piece(s)");
            sb.AppendLine();

            Append(sb, "BASE", baseUnits, room);
            Append(sb, "WALL", uppers, room);

            // THE HOB IS ITS OWN GROUP because it is placed by its own rule — dropped onto a cabinet's
            // SnapSocket_Hob rather than chained into the run. It was left out of this report entirely once, which
            // made a correctly placed hob read as a missing one.
            if (hob != null)
                Append(sb, "HOB (on its cabinet)", new List<GameObject> { hob }, room);

            if (basin != null)
                Append(sb, "BASIN (in the sink cutout)", new List<GameObject> { basin }, room);

            Append(sb, "FREE", freestanding, room);

            if (seams.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("── NOTES ──");
                foreach (var s in seams)
                    sb.AppendLine(s);
            }

            System.IO.Directory.CreateDirectory("artifacts");
            System.IO.File.WriteAllText("artifacts/kitchen-fitted-run.txt", sb.ToString());
        }

        private static void Append(System.Text.StringBuilder sb, string label, List<GameObject> pieces,
            RoomScan.RoomCandidate room)
        {
            sb.AppendLine($"── {label} ({pieces.Count}) ──");
            foreach (var piece in pieces)
            {
                var box = new Bounds();
                var first = true;
                foreach (var r in piece.GetComponentsInChildren<Renderer>(true))
                {
                    if (first) { box = r.bounds; first = false; }
                    else box.Encapsulate(r.bounds);
                }

                if (first)
                {
                    sb.AppendLine($"   {piece.name,-32} (no renderers)");
                    continue;
                }

                sb.AppendLine($"   {piece.name,-32} " +
                              $"x {box.min.x,7:F2}..{box.max.x,7:F2}  " +
                              $"z {box.min.z,7:F2}..{box.max.z,7:F2}  " +
                              $"y {box.min.y,6:F2}..{box.max.y,6:F2}");
            }

            sb.AppendLine();
        }
    }
}
#endif
