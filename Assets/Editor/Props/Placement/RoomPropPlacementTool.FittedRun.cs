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

        /// <summary>
        ///     How high a wall cupboard's underside hangs above the worktop, in metres.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     0.9467 IS READ OFF THE USER'S OWN HAND-PLACED KITCHEN, not derived. On the 4x3 test prefab they
        ///     moved the wall run to y 2.0635 with the worktop at 1.1168, and that arrangement is the design
        ///     intent — so the constant is the measurement rather than a rule of thumb that would disagree with
        ///     the scene the work is judged in.
        ///     </para>
        ///     <para>
        ///     It is well above the 1.40-1.50 m floor-to-underside a domestic kitchen uses (this gives 1.86 m),
        ///     which is correct here rather than wrong: these buildings have tall storeys and the wall run is
        ///     meant to sit high with a clear splashback below it. Earlier values were guessed twice — 0.600,
        ///     which put the cupboards so low they met the storey above, then 0.500, which was worse — and both
        ///     were still guesses. This one is not.
        ///     </para>
        /// </remarks>
        private const float Splashback = 0.9467f;

        /// <summary>
        ///     How far an extractor canopy's underside hangs above the hob's top, in metres.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     0.5500 IS ALSO READ OFF THE USER'S KITCHEN. They moved the exhaust down to y 1.7965 with the hob
        ///     top at 1.2465. Note this sits BELOW the wall cupboards (2.0635): the hood's duct passes up behind
        ///     the cupboard line, which is how a chimney hood is actually installed, so the canopy is free to
        ///     hang lower than the units flanking it. Treating the cupboard underside as the hood's ceiling was
        ///     wrong and is what put it up at the wall-unit height in the first place.
        ///     </para>
        ///     <para>
        ///     It is deliberately NOT <see cref="Splashback"/>: that value positions a wall CUPBOARD relative to
        ///     the worktop, and a hood is a different fitting measured from a different datum — the hob, not the
        ///     worktop.
        ///     </para>
        /// </remarks>
        private const float HoodClearance = 0.5500f;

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
        ///     <para>
        ///     AND IT IS NOT A GAP IN THE BEDROOM, WHICH IS WHY THIS LOOKS INCONSISTENT AND IS NOT. The same flag
        ///     WAS flipped on all 150 bedroom entries and fixed that room type outright: its beds came out with
        ///     their headboards to the wall and its wardrobes with their doors facing the room, both verified by
        ///     eye. The difference is the placement path, not the pack. A bedroom prop is stood by
        ///     <c>BuildPlacement</c>, where the flag moves the prop and its bounds together and the two agree. A
        ///     fitted run is CHAINED SOCKET TO SOCKET, and the chain reads run-axis bounds that the flag mirrors
        ///     out from under it — so the same one-bit change is correct in one path and wrong in the other. Do
        ///     not "unify" them without first reworking the chain.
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

            // ── THE GATE ─────────────────────────────────────────────────────────────────────────────────────
            // A SHAPED KITCHEN IS A DIFFERENT TOOL WEARING THE SAME NAME, so it is a branch and not a parameter.
            // With `RandomiseLayout` off — which is the default on every palette asset — the whole shaped path is
            // unreachable and this method is byte-for-byte the one-wall run every existing room already gets.
            // That is the point of the flag: turning it on converts kitchens from a single wall to two or three,
            // and a change of that size must not arrive underneath a tool that was already accepted.
            if (request.RandomiseLayout)
                return PlaceShapedKitchen(session, room, palette, request, modules, seed);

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

            // THE RUN AXIS AS A WORLD DIRECTION, so the hob can be seated by projection rather than by reading
            // `.x` — see `Along`. `root.rotation * right` is `right` for an unrotated building, which is the case
            // every measured kitchen here has been in.
            var runAxis = root.rotation * (wallRun.RunsAlongX ? Vector3.right : Vector3.forward);

            var cursor = runStart;
            var previous = (GameObject)null;

            // THE HOB'S SLOT IN THE RUN, which is the only thing about the hob known while the base run is being
            // chained. The hob itself is dropped in later, once every shift has been applied, because a reference
            // taken before the shifts goes stale: measured, a hob placed from a pre-shift reference ended up 5.1 m
            // from the cabinet it was supposed to sit on.
            var hobBaseIndex = -1;

            // DECLARED HERE, ASSIGNED AFTER THE BASE RUN IS SEATED, so the hood can be hung over it.
            GameObject hob = null;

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

                // THE HOB'S SLOT IS REMEMBERED, not the cabinet. A reference taken here goes stale the moment the
                // run is shifted, and every cabinet in a family shares one name — so it cannot be re-found by name
                // either. Measured: a hob placed from a pre-shift reference ended up 5.1 m from the cabinet it was
                // supposed to sit on. The cabinet that CARRIES a hob socket is the one a hob belongs on.
                if (PropSnapSockets.FindSocket(instance.transform, "SnapSocket_Hob") != null)
                    hobBaseIndex = i;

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

            // ── 1b. WHICH SEAM THE HOB TAKES, decided BEFORE the wall cupboards are hung ─────────────────────
            //
            // THE HOOD IS ANCHORED ON THE HOB'S SLOT, so that slot has to be known before the wall arm is laid.
            // Placing the hob first and the hood afterwards is what the order of these calls used to imply, and
            // it meant the hood could only ever be anchored on a slot derived from a socket — measured, a hood at
            // x 9.40 with its hob at x 4.71, one at each end of a 5.86 m run. The seam is a property of the BASE
            // run's geometry, which is finished by this point, so it is chosen here and both the hob and the hood
            // are placed from the same index.
            hobBaseIndex = PickHobSeam(built, runAxis);
            seams.Add(hobBaseIndex >= 0
                ? $"  hob seam chosen at base[{hobBaseIndex}] and base[{hobBaseIndex + 1}]"
                : "  !! no two adjacent cabinets can carry the hob");

            // ── 2. WALL CUPBOARDS ABOVE, on the same stack planner the test uses ─────────────────────────────
            //
            // THEY INHERIT THE RUN'S OWN ROTATION rather than computing one. Both layers were deriving their yaw
            // from the wall independently, which is two chances to disagree about a convention — and they did:
            // measured, a top row that was correctly aligned over the base run and turned end-for-end, so the
            // uppers presented their backs. A cupboard above a cabinet faces the same way as the cabinet, by
            // definition, so the base run's rotation is the answer and there is nothing to derive.
            //
            // THE HOOD'S JOINT IS MEASURED FROM THE BASE RUN THAT ACTUALLY EXISTS, in world coordinates, and not
            // from a slot index. That distinction is the whole gap bug. `hobBaseIndex` is a SLOT, and the stack
            // places the hood in that slot correctly — but the run is then seated, slid and levelled, and the
            // slot's world position moves with it while the hood is afterwards slid AGAIN to reach the hob. The
            // two corrections do not compose: measured, the hood was pushed 1749 mm back along the wall to reach
            // its hob, vacating the slot above index 3 and leaving 554 mm of bare plaster exactly the hood's own
            // width. Taking the joint from the final base geometry instead gives the stack a target that is
            // already correct, so nothing has to be moved afterwards and no hole is opened.
            var counterY = WorktopOf(built);
            var undersideY = counterY + Splashback;
            var runRotation = built.Count > 0 ? built[0].transform.rotation : root.rotation;

            // WHICH MODULE EACH UPPER CAME FROM. A GameObject's name is the prefab's plus " Variant", so the
            // prefab cannot be recovered from the instance.
            var upperPrefabs = new List<string>(16);

            // THE WALL ARM IS CUPBOARDS ONLY. The hood is not a member of it, so nothing about where the hood
            // goes has to be known here — which is what lets the cupboard row be straight and gapless.
            var uppers = PlaceFittedUppers(container.transform, palette, modules, plan.WallId, plan.WallCoord,
                plan.Pieces, plan.Family, room, root, runRotation, wallPoint, counterY, undersideY, wallRun, seams,
                upperPrefabs);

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
            //
            // It is placed on the SEAM chosen in step 1b, which the hood above it was anchored on.
            hob = PlaceHobOnCabinet(container.transform, palette, modules, built, hobBaseIndex, runAxis, seed,
                seams);

            // ── 3b-ii. THE HOOD, HUNG OVER THE HOB AS A SEPARATE FITTING ───────────────────────────────────
            // It is NOT part of the cupboard run — that is now a straight, gapless row — so it is placed here, on
            // its own, after every shift has been applied and after the hob exists to be hung above.
            if (hob != null && hobBaseIndex >= 0 && hobBaseIndex + 1 < built.Count && uppers.Count > 0)
                HangHoodOverHob(container.transform, palette, modules, built, hobBaseIndex, hob, runAxis,
                    inwardNormal, runRotation, seed, seams, uppers, upperPrefabs);

            // ── 3c. THE BASIN INTO THE SINK CABINET, the same way ───────────────────────────────────────────
            var basin = PlaceBasinInSink(container.transform, palette, modules, built, seed, seams);

            // ── 3d. THE UPPER ROW AS BUILT, measured after EVERY shift has been applied ────────────────────
            // The stack's own numbers are computed before the run is seated, slid and levelled, and comparing
            // those against a later reading of the scene is what made this take three attempts: the two live in
            // different frames. This is the row in world coordinates, at the end, with any uncovered stretch of
            // run reported as a gap rather than inferred.
            var upperSpans = new List<(float Lo, float Hi, string Name)>(uppers.Count);
            for (var i = 0; i < uppers.Count; i++)
            {
                if (uppers[i] == null)
                    continue;

                var box = BoundsOf(uppers[i]);
                upperSpans.Add((box.min.x, box.max.x, uppers[i].name));
            }

            upperSpans.Sort((a, b) => a.Lo.CompareTo(b.Lo));
            var cursorX = upperSpans.Count > 0 ? upperSpans[0].Lo : 0f;
            var widestHole = 0f;
            foreach (var span in upperSpans)
            {
                if (span.Lo > cursorX + 1e-4f)
                {
                    var hole = span.Lo - cursorX;
                    seams.Add($"  !! UPPER GAP {cursorX:F3}..{span.Lo:F3} = {hole * Mm:F0} mm before '{span.Name}'");
                    if (hole > widestHole)
                        widestHole = hole;
                }

                cursorX = Mathf.Max(cursorX, span.Hi);
            }

            seams.Add(widestHole > 1e-4f
                ? $"  upper row: {upperSpans.Count} pieces, x {upperSpans[0].Lo:F3}..{cursorX:F3}, " +
                  $"WIDEST GAP {widestHole * Mm:F0} mm"
                : $"  upper row: {upperSpans.Count} pieces, x {upperSpans[0].Lo:F3}..{cursorX:F3}, no gaps");

            // ── 4. THE FREESTANDING PIECES: an island, and storage on another wall ───────────────────────────
            var freestanding = PlaceFittedFreestanding(container.transform, palette, modules, plan.Freestanding,
                plan.StorageWallId, request, room, root);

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
        /// <param name="hob">
        ///     The hob, which is dropped in AFTER the base run is seated — so it is null while the wall arm is
        ///     being laid, and the hood is placed by the caller once it exists. Passed only so the hood's canopy
        ///     can be hung the right distance above the burners.
        /// </param>
        private static List<GameObject> PlaceFittedUppers(
            Transform container, RoomPropPalette palette, List<RoomPropModule> modules,
            int wallId, float wallCoord, IReadOnlyList<RoomPropPlacer.KitchenRunPiece> runPieces, string family,
            RoomScan.RoomCandidate room, Transform root,
            Quaternion runRotation, Vector3 wallPoint, float counterY, float undersideY,
            WallRun wallRun, List<string> seams, List<string> prefabOut)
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
                if (family != null && pieceFamily != null && pieceFamily != family)
                    continue;

                uppers.Add(m);
            }

            // A family-less piece can still hang (the hood), so this only runs when nothing at all was found.
            if (uppers.Count == 0 && family != null)
                for (var i = 0; i < modules.Count; i++)
                {
                    var m = modules[i];
                    if (m.IsValid && !m.StandsOnFloor && !m.Freestanding && FamilyOf(m.Prefab) == family)
                        uppers.Add(m);
                }

            // Nothing in that family hangs at all: better a mixed wall than a bare one.
            if (uppers.Count == 0)
                for (var i = 0; i < modules.Count; i++)
                    if (modules[i].IsValid && !modules[i].StandsOnFloor && !modules[i].Freestanding)
                        uppers.Add(modules[i]);

            // ── A STRAIGHT RUN OF CUPBOARDS ────────────────────────────────────────────────────────────────
            //
            // NO SLOT IS RESERVED FOR THE HOOD. An earlier version put the hood into the arrangement as a
            // participating unit, which forced the stack to seat it between two cupboards and left a hole exactly
            // its width wherever it did not fit — measured at 554 mm, and then "fixed" by sliding the hood along
            // the wall, which merely moved the hole. The wall run is a row of CUPBOARDS and nothing else: it is
            // laid continuously across the full span, so it has no holes by construction. The hood is then hung
            // over the hob as a separate fitting, which is what it is.
            //
            // A HOOD IS STILL NOT A REPEATING UNIT, which is the other half of this: left in the rotation it hung
            // SIX exhausts along one wall — measured — because nothing said it may appear only once. It is out of
            // the rotation entirely now, and placed exactly once.
            var cupboards = new List<RoomPropModule>(16);

            foreach (var m in uppers)
            {
                if (ApplianceKindOf(m.Prefab) == "hood")
                    continue;

                cupboards.Add(m);
            }

            if (cupboards.Count == 0 || runPieces.Count == 0)
                return hung;

            var arrangement = new List<RoomPropModule>(runPieces.Count);
            var slotCursor = 0;
            for (var i = 0; i < runPieces.Count; i++)
                arrangement.Add(cupboards[slotCursor++ % cupboards.Count]);

            var widths = new List<float>(arrangement.Count);
            var spans = new List<RoomPropPlacer.BaseSpan>(arrangement.Count);
            for (var i = 0; i < runPieces.Count; i++)
            {
                var box = runPieces[i];
                var module = modules[box.ModuleIndex];
                widths.Add(arrangement[i].AxisFootprint);
                spans.Add(new RoomPropPlacer.BaseSpan(box.Cursor, box.Cursor + module.AxisFootprint));
            }

            // THE STACK READS ITS BASE SPANS LOW TO HIGH, so an arm that grows the OTHER way has to be handed its
            // spans in that order. An L's second arm fills from the far end back toward the corner, which makes its
            // cursors descend; feeding them as they were laid would have the stack lay the upper row out from the
            // arm's END and run it backwards across the doorway. For a single wall the order is already ascending,
            // so this sort is a no-op there and the straight run is untouched.
            SortSpansAscending(spans, widths, arrangement);

            // NOTHING IS ALIGNED, so the stack simply runs the cupboards out from the base run's start — which is
            // what makes the row gapless. The hood does not participate and therefore cannot leave a hole in it.
            var map = RoomPropPlacer.AlignWallToBase(arrangement.Count);

            var stack = RoomPropPlacer.StackWallRun(spans, widths, map, 0f);
            seams.Add($"  upper run: {arrangement.Count} cupboards, no reserved slot, " +
                      $"x {stack.WallFrom:F3}..{stack.WallTo:F3}, widest gap {stack.WidestGap * Mm:F0} mm");

            foreach (var piece in stack.Pieces)
            {
                var module = arrangement[piece.Index % arrangement.Count];
                var instance = InstantiateProp(container, palette, module);
                if (instance == null)
                    continue;

                var along = room.ToWorld(root, PointOnWall(wallId, piece.Left, wallCoord));

                // THE RUN'S OWN ROTATION, inherited — see the call site for why this is not re-derived.
                var upperRotation = runRotation;

                // ── THE SOCKET IS NOT THE EDGE, AND THE STACK SPEAKS IN EDGES ─────────────────────────────
                // `piece.Left` is where the piece's GEOMETRY starts; it is not where its Left socket sits. On
                // every kitchen wall unit the socket is 5 mm inside the geometry (`SnapSocket_Left` measured at
                // +0.0050 from the piece's min edge, `SnapSocket_Right` at -0.0050 from its max edge), so driving
                // the socket onto the stack's left edge shifts the geometry 5 mm the wrong way.
                //
                // ONE PIECE'S 5 mm IS SMALL; TWELVE ARE NOT. The error compounds down the run, and by the far end
                // it is a visible hole: measured, the upper row tiled at 0.4207 pitch where its geometry is only
                // 0.4207 wide less 10 mm of inset, opening a 554 mm stretch of bare plaster at x 5.760..6.314 that
                // no amount of juggling the stack could explain — the stack itself reported "widest gap 0 mm" the
                // whole time, because the stack was right and the way its answer was APPLIED was wrong.
                //
                // So the socket is offset by its own measured distance from the piece's leading edge, which puts
                // the GEOMETRY edge exactly on `piece.Left` whatever the prefab's socket convention happens to be.
                if (!PropSnapSockets.TryPlaceSocketAt(instance.transform, PropSnapSockets.SocketLeft,
                        along, upperRotation))
                {
                    seams.Add($"  !! upper '{module.Prefab}' has no Left socket");
                    Object.DestroyImmediate(instance);
                    continue;
                }

                // The run axis comes from the piece's OWN rotation, which is `runRotation` and therefore already
                // the run's. Deriving it from a wall run passed in would be a second source for the same fact.
                var axis = upperRotation * Vector3.right;
                var socket = PropSnapSockets.FindSocket(instance.transform, PropSnapSockets.SocketLeft);
                if (socket != null)
                {
                    var origin = instance.transform.position;
                    var socketAlong = Vector3.Dot(socket.position - origin, axis);
                    var edgeAlong = Vector3.Dot(BoundsOf(instance).min - origin, axis);
                    var inset = socketAlong - edgeAlong;

                    // SIGN, BECAUSE THE SOCKET SITS INSIDE THE PIECE. Placing the socket at `along` puts the
                    // leading edge `inset` BEFORE it, so the piece has to move FORWARD by that much to bring the
                    // edge onto `along`. Getting this backwards shifts the whole row the wrong way — measured, all
                    // twelve pieces came out exactly 5 mm low, `geom 0.7217..1.1424` against `stack 0.7317..1.1524`,
                    // which is a uniform offset and therefore looked harmless while still being wrong.
                    if (Mathf.Abs(inset) > 1e-5f)
                        instance.transform.position += axis * inset;
                }

                // A CUPBOARD CARRIES ITS LEFT SOCKET AT ITS UNDERSIDE, so one call sets the mounting height for
                // every wall unit — including a hood, whose Left socket is its canopy bottom.
                PropSnapSockets.TrySetSocketHeight(instance.transform, PropSnapSockets.SocketLeft, undersideY);
                hung.Add(instance);
                prefabOut?.Add(module.Prefab);
            }

            return hung;
        }

        /// <summary>The island and any storage the planner put on another wall.</summary>
        private static List<GameObject> PlaceFittedFreestanding(
            Transform container, RoomPropPalette palette, List<RoomPropModule> modules,
            IReadOnlyList<int> freestanding, int storageWallId, in RoomPlacementRequest request,
            RoomScan.RoomCandidate room, Transform root)
        {
            var made = new List<GameObject>(2);

            foreach (var index in freestanding)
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
                else if (storageWallId >= 0)
                {
                    var storage = RoomPropPlacer.BuildWallRuns(request.Interior)[storageWallId];
                    var along = storage.RunStart + module.AxisFootprint * 0.5f +
                                RoomPropPlacer.DefaultEndInset;
                    world = room.ToWorld(root, PointOnWall(storageWallId, along, storage.WallCoord));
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
            List<RoomPropModule> modules, List<GameObject> built, int seed, List<string> seams)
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

            // DRAWN FROM THE SEED, BOUNDED BY THE CABINET IT DROPS INTO. Seven basins from 0.63 to 0.94 wide all
            // register on the SAME four corner sockets, so their socket span is identical by construction and the
            // only thing that differs is how far the rim overhangs. That makes the cabinet the bound, not the
            // cutout: measured, a 0.94 m basin drawn for a 0.84 m sink cabinet stood 0.20 m outside the room,
            // hanging through the plaster beside the run's first cabinet. Bounding by the socket span instead
            // filtered to one candidate and made the basin a constant.
            var basinIndex = RoomPropPlacer.PickBasinVariant(modules, seed, BoundsOf(sinkCabinet).size.x);
            var basinModule = basinIndex >= 0 ? (RoomPropModule?)modules[basinIndex] : null;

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
        ///     The run slot whose RIGHT-hand joint is the best place to stand the hob, or -1 for none.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A HOB IS WIDER THAN A CABINET IN THIS PACK, which is normal for a real kitchen and is exactly why
        ///     it must straddle a joint. The earlier version found one cabinet carrying a <c>SnapSocket_Hob</c> and
        ///     drove the hob's socket onto that cabinet's own socket — a single point. Measured on this kitchen:
        ///     the hob landed at x 4.41..5.00 while the cabinet underneath was 4.50..4.92, so 0.09 m of it hung
        ///     past the cabinet's edge with nothing below it.
        ///     </para>
        ///     <para>
        ///     THE SEAM IS THE FIX, not a nudge. Two cabinets meet at a point midway between their facing edges,
        ///     and a hob centred there rests on both by construction — no assumption about which socket a prefab
        ///     happens to carry, and no dependence on the hob being the same width as a cabinet.
        ///     </para>
        ///     <para>
        ///     THE MIDDLE OF THE RUN IS THE WORK ZONE. Joints in the run's central third are tried first, nearest
        ///     to the middle outward, and only if none of them can carry the hob does it fall back to the widest
        ///     joint anywhere. Choosing purely by width put the hob at the far LEFT end of this run at x 4.62
        ///     while the sink sat at 9.5 — a layout no kitchen designer would draw, with the two wet/dry work
        ///     stations 4.9 m apart and the middle of the bench empty.
        ///     </para>
        ///     <para>
        ///     It is a SEPARATE STEP FROM PLACING THE HOB because the hood must be anchored on the same joint,
        ///     and the hood is part of the wall run, which is laid before the hob exists. One decision, taken
        ///     once, read by both.
        ///     </para>
        /// </remarks>
        private static int PickHobSeam(List<GameObject> built, Vector3 axis)
        {
            if (built == null || built.Count < 2)
                return -1;

            // EVERY JOINT THAT COULD CARRY A HOB, as (left slot, joint coordinate, bearing width, centrality).
            // ONLY TWO PIECES AT THE SAME WORKTOP HEIGHT form a continuous surface; an oven or a fridge beside a
            // cabinet leaves the hob bridging a step, so those joints are skipped entirely.
            //
            // EVERY POSITION HERE IS A PROJECTION ONTO THE RUN AXIS, not a world X. The parametrised version reads
            // identically when the axis is X — `Along(p, right)` is `p.x` and `AlongSpan(box, right)` is
            // `box.min.x .. box.max.x` — which is what lets the straight run keep its measured behaviour while an
            // L's second arm, whose run is along Z, is placed by the same rule instead of a second one.
            var joints = new List<(int Slot, float X, float Bearing, float Centrality)>(built.Count - 1);
            var runMin = Mathf.Min(Along(built[0].transform.position, axis),
                Along(built[built.Count - 1].transform.position, axis));
            var runMax = Mathf.Max(Along(built[0].transform.position, axis),
                Along(built[built.Count - 1].transform.position, axis));
            var runMid = (runMin + runMax) * 0.5f;
            var middleThird = (runMax - runMin) / 6f;

            for (var i = 0; i + 1 < built.Count; i++)
            {
                if (built[i] == null || built[i + 1] == null)
                    continue;

                var leftBox = BoundsOf(built[i]);
                var rightBox = BoundsOf(built[i + 1]);

                if (Mathf.Abs(leftBox.max.y - rightBox.max.y) > 0.01f)
                    continue;

                var left = AlongSpan(leftBox, axis);
                var right = AlongSpan(rightBox, axis);
                var jointX = (left.Hi + right.Lo) * 0.5f;
                joints.Add((i, jointX, (left.Hi - left.Lo) + (right.Hi - right.Lo),
                    -Mathf.Abs(jointX - runMid)));
            }

            if (joints.Count == 0)
                return -1;

            // IN THE MIDDLE THIRD, NEAREST THE MIDDLE, and only then by bearing width.
            var best = -1;
            var bestScore = float.NegativeInfinity;
            foreach (var joint in joints)
            {
                if (Mathf.Abs(joint.Centrality) > middleThird)
                    continue;

                var score = joint.Centrality * 10f + joint.Bearing;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = joint.Slot;
                }
            }

            if (best >= 0)
                return best;

            // NOTHING CENTRAL: the widest joint anywhere beats no hob at all.
            foreach (var joint in joints)
                if (joint.Bearing > bestScore)
                {
                    bestScore = joint.Bearing;
                    best = joint.Slot;
                }

            return best;
        }

        /// <summary>
        ///     Drops the hob onto the joint <see cref="PickHobSeam"/> chose, centred on it.
        /// </summary>
        /// <param name="axis">The arm's run axis in world space, so the seam is measured along the run.</param>
        /// <param name="seed">Decides which hob variant is drawn, so the kitchen varies between placements.</param>
        private static GameObject PlaceHobOnCabinet(Transform container, RoomPropPalette palette,
            List<RoomPropModule> modules, List<GameObject> built, int hobSlot, Vector3 axis, int seed,
            List<string> seams)
        {
            if (hobSlot < 0 || built == null || hobSlot + 1 >= built.Count)
            {
                seams.Add("  !! a hob needs two adjacent cabinets and no suitable joint was found");
                return null;
            }

            var found = (RoomPropModule?)null;

            // DRAWN FROM THE SEED, BOUNDED BY THE JOINT IT HAS TO STRADDLE. A hob is wider than a cabinet and rests
            // on TWO of them, so one much past two cabinet widths overhangs into nothing; the cap is the two
            // cabinets' own bearing rather than a constant, so a run of narrow units gets a narrow hob. Before this
            // the first `GasStove` in the palette was taken every time and every kitchen in the game had the same
            // 0.59 m hob.
            var bearing = (BoundsOf(built[hobSlot]).size.x + BoundsOf(built[hobSlot + 1]).size.x) * 0.92f;
            var hobIndex = RoomPropPlacer.PickHobVariant(modules, seed, bearing);
            if (hobIndex >= 0)
                found = modules[hobIndex];

            if (found == null)
            {
                seams.Add("  !! the palette offers no GasStove module, so no hob was placed");
                return null;
            }

            var hob = found.Value;
            var leftCabinet = built[hobSlot];
            var rightCabinet = built[hobSlot + 1];
            var leftBox = BoundsOf(leftCabinet);
            var rightBox = BoundsOf(rightCabinet);

            var left = AlongSpan(leftBox, axis);
            var right = AlongSpan(rightBox, axis);
            var seamX = (left.Hi + right.Lo) * 0.5f;

            // THE SEAM POINT IS BUILT FROM THE AXIS AND ITS PERPENDICULAR, so a run along Z puts the hob on the
            // right face of the room. `Across(axis) * Along(leftBox.center, Across(axis))` is `leftBox.center.z`
            // when the axis is X, which is what this line used to say outright.
            var acrossAxis = Across(axis);
            var seamPoint = axis * seamX + acrossAxis * Along(leftBox.center, acrossAxis) +
                            Vector3.up * leftBox.max.y;

            var instance = InstantiateProp(container, palette, hob);
            if (instance == null)
            {
                seams.Add($"  !! could not resolve hob '{hob.Prefab}'");
                return null;
            }

            // CENTRED ON THE SEAM, at the worktop height both cabinets share. The socket is the hob's own
            // registration point, so putting THE SOCKET on the seam puts the hob's centre there — which is the
            // whole point, and is why this no longer reads a socket off a cabinet.
            if (!PropSnapSockets.TryPlaceSocketAt(instance.transform, "SnapSocket_Hob", seamPoint,
                    leftCabinet.transform.rotation))
            {
                // NO REGISTRATION SOCKET: centre it by its own bounds rather than losing the hob entirely.
                var own = BoundsOf(instance);
                instance.transform.position = seamPoint - new Vector3(0f, own.extents.y, 0f);
                instance.transform.rotation = leftCabinet.transform.rotation;
                seams.Add("  !  the hob has no SnapSocket_Hob; centred on the seam by its bounds instead");
            }

            // MEASURED BEARING, because "centred on the seam" is a claim about geometry and this is the check on it.
            var box = BoundsOf(instance);
            var hobSpan = AlongSpan(box, axis);
            var onLeft = Mathf.Max(0f, Mathf.Min(hobSpan.Hi, left.Hi) - Mathf.Max(hobSpan.Lo, left.Lo));
            var onRight = Mathf.Max(0f, Mathf.Min(hobSpan.Hi, right.Hi) - Mathf.Max(hobSpan.Lo, right.Lo));
            var supported = onLeft + onRight;
            var hobWidth = hobSpan.Hi - hobSpan.Lo;

            seams.Add($"  hob on the seam of base[{hobSlot}] and base[{hobSlot + 1}] at " +
                      $"{(axis == Vector3.right ? "x" : "z")} {seamX:F3}: " +
                      $"spans {hobSpan.Lo:F3}..{hobSpan.Hi:F3} ({hobWidth * Mm:F0} mm), " +
                      $"bearing {onLeft * Mm:F0} mm left + {onRight * Mm:F0} mm right = {supported * Mm:F0} mm");

            if (supported < hobWidth * 0.9f)
                seams.Add($"  !! the hob overhangs: {(hobWidth - supported) * Mm:F0} mm of it is unsupported");

            return instance;
        }

        /// <summary>
        ///     The appliance kind a kitchen prefab name declares, or null. Mirrors the planner's own test.
        /// </summary>
        /// <remarks>
        ///     Read AFTER the family prefix, because <c>CabinetBase_A_Sink</c> is a cabinet by prefix and a sink by
        ///     piece — testing only the whole name would see "cabinet" and stop.
        ///     <para>
        ///     THEN THE WHOLE NAME, so an appliance may carry its kind in the FIRST word. The two must stay in
        ///     step: this one decides what the builder reports and the planner's decides what it plans, and a
        ///     disagreement between them is a piece placed as one thing and described as another.
        ///     </para>
        /// </remarks>
        private static string ApplianceKindOf(string prefab)
        {
            if (string.IsNullOrEmpty(prefab))
                return null;

            var underscore = prefab.IndexOf('_');
            var piece = underscore >= 0 && underscore + 1 < prefab.Length
                ? prefab.Substring(underscore + 1)
                : prefab;

            return RoomPropPlacer.ApplianceKindIn(piece) ?? RoomPropPlacer.ApplianceKindIn(prefab);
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

        /// <summary>
        ///     Puts a run's base spans, their widths and their upper-cupboard assignment into ascending run order.
        /// </summary>
        /// <remarks>
        ///     A SORTED INSERTION RATHER THAN A COMPARER, because three parallel lists have to move together and a
        ///     `List.Sort` on one of them cannot carry the other two. The three are permuted by the same
        ///     index sequence, which is the only way the stack's `spans[i]` and `widths[i]` stay the same piece.
        /// </remarks>
        private static void SortSpansAscending(List<RoomPropPlacer.BaseSpan> spans, List<float> widths,
            List<RoomPropModule> arrangement)
        {
            for (var i = 1; i < spans.Count; i++)
            {
                var span = spans[i];
                var width = widths[i];
                var module = arrangement[i];
                var j = i - 1;

                while (j >= 0 && spans[j].From > span.From)
                {
                    spans[j + 1] = spans[j];
                    widths[j + 1] = widths[j];
                    arrangement[j + 1] = arrangement[j];
                    j--;
                }

                spans[j + 1] = span;
                widths[j + 1] = width;
                arrangement[j + 1] = module;
            }
        }

        /// <summary>
        ///     Hangs the extractor canopy over a hob, by its geometry rather than by any socket.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     PLACED BY ITS GEOMETRY, NOT BY ITS SOCKET, and that is the whole reason this works where three
        ///     earlier attempts did not. Measured on the prefab: the hood's canopy centre sits 0.2722 m along the
        ///     run FROM ITS OWN <c>SnapSocket_Left</c>, so driving the socket to a target puts the canopy 272 mm
        ///     past it. The socket is a registration point for mating pieces together, and a hood mates with
        ///     nothing; its position over the burners is a fact about its canopy. So the canopy's centre is what is
        ///     put on the seam, in world coordinates, and the pivot follows from that.
        ///     </para>
        ///     <para>
        ///     EXTRACTED FROM THE STRAIGHT PATH when the shaped builder needed the identical behaviour. Two copies
        ///     of this would be two chances to disagree about which way a hood faces, and the failure that produces
        ///     — a canopy over the wrong cabinet — is invisible in every joint measurement.
        ///     </para>
        /// </remarks>
        /// <param name="hobSlot">Index in <paramref name="built"/> of the left one of the two cabinets.</param>
        /// <param name="hob">The hob the canopy is measured from; its top sets the clearance.</param>
        /// <param name="axis">The arm's run axis in world space.</param>
        /// <param name="inwardNormal">The wall's inward normal, so the duct lands on the cupboards' back plane.</param>
        private static void HangHoodOverHob(
            Transform container, RoomPropPalette palette, List<RoomPropModule> modules, List<GameObject> built,
            int hobSlot, GameObject hob, Vector3 axis, Vector3 inwardNormal, Quaternion runRotation, int seed,
            List<string> seams, List<GameObject> uppers, List<string> prefabOut)
        {
            // DRAWN FROM THE SEED, BOUNDED BY THE TWO CABINETS IT HANGS OVER. The pack offers seven canopies from
            // 0.54 to 0.79 wide and the first in the palette was taken every time; the cap is the bearing of the
            // two cabinets under the hob, because a canopy much wider than they are runs into the cupboards either
            // side of it.
            var hoodBearing = (BoundsOf(built[hobSlot]).size.x + BoundsOf(built[hobSlot + 1]).size.x) * 0.92f;
            var index = RoomPropPlacer.PickHoodVariant(modules, seed, hoodBearing);
            var hoodModule = index >= 0 ? (RoomPropModule?)modules[index] : null;

            if (hoodModule == null)
            {
                seams.Add("  !! the palette offers no extractor hood, so none was hung");
                return;
            }

            var hood = InstantiateProp(container, palette, hoodModule.Value);
            if (hood == null)
                return;

            var left = AlongSpan(BoundsOf(built[hobSlot]), axis);
            var right = AlongSpan(BoundsOf(built[hobSlot + 1]), axis);
            var seam = (left.Hi + right.Lo) * 0.5f;
            var hobBox = BoundsOf(hob);

            hood.transform.rotation = runRotation;

            // HOW FAR THE CANOPY IS OFF THE WALL: taken from the cupboards, which are already seated, so the
            // hood's duct sits on the same plane they are backed against.
            var outward = -inwardNormal;
            var cupboardBack = BackFaceAlong(BoundsOf(built[0]), outward);
            var hoodBack = BackFaceAlong(BoundsOf(hood), outward);
            hood.transform.position += outward * (cupboardBack - hoodBack);

            // ACROSS: the canopy's centre onto the seam.
            var centre = BoundsOf(hood).center;
            hood.transform.position += axis * (seam - Along(centre, axis));

            // UP: HoodClearance above the BURNERS, not hung on the cupboard line where it would sit more than a
            // metre above the pans and extract nothing.
            var hoodBox = BoundsOf(hood);
            hood.transform.position += new Vector3(0f, hobBox.max.y + HoodClearance - hoodBox.min.y, 0f);

            uppers.Add(hood);
            prefabOut?.Add(hoodModule.Value.Prefab);

            hoodBox = BoundsOf(hood);
            var hoodSpan = AlongSpan(hoodBox, axis);
            var hoodCentre = (hoodSpan.Lo + hoodSpan.Hi) * 0.5f;

            seams.Add($"  hood hung over the hob: centre {(Mathf.Abs(axis.x) > 0.5f ? "x" : "z")} " +
                      $"{hoodCentre:F3} against seam {seam:F3} — off by {(hoodCentre - seam) * Mm:F0} mm");
            seams.Add($"  hood height: canopy bottom y {hoodBox.min.y:F3}, hob top y {hobBox.max.y:F3}, " +
                      $"gap {(hoodBox.min.y - hobBox.max.y) * Mm:F0} mm (target {HoodClearance * Mm:F0} mm)");
            seams.Add($"  hood depth: back face {BackFaceAlong(BoundsOf(hood), outward):F3}, " +
                      $"cupboard backs {cupboardBack:F3}");
        }

        /// <summary>
        ///     The height of the WORKTOP: the surface the most pieces in the run share.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     NOT THE TALLEST PIECE. The tallest thing in a fitted kitchen is the fridge — 1.9235 against a
        ///     1.1168 cabinet — so hanging the wall units off the run's maximum put them at y 2.87 against a
        ///     worktop at 1.12, a 1.75 m splashback where the design calls for 0.95 m. Measured, that is exactly
        ///     what happened the first time the placer was pointed at a real run: it took the fridge for the
        ///     worktop. An earlier <c>TopOf</c> helper that returned the run's maximum was the cause and has been
        ///     deleted, because leaving a "highest point" helper beside this one is an invitation to reach for it.
        ///     </para>
        ///     <para>
        ///     The worktop is the surface the MOST pieces share, so it is found by density: each top is scored by
        ///     how many others lie within <paramref name="tolerance" /> of it, and the densest cluster wins. That
        ///     is robust to a run of two or three cabinets as well as twelve, and it needs no assumption that
        ///     cabinets are the majority by count — only that a worktop is more common than a fridge.
        ///     </para>
        /// </remarks>
        private static float WorktopOf(List<GameObject> pieces, float tolerance = 0.02f)
        {
            var tops = new List<float>(pieces.Count);
            foreach (var piece in pieces)
            {
                if (piece == null)
                    continue;

                foreach (var renderer in piece.GetComponentsInChildren<Renderer>(true))
                    tops.Add(renderer.bounds.max.y);
            }

            if (tops.Count == 0)
                return 0f;

            var best = tops[0];
            var bestCount = 0;
            foreach (var candidate in tops)
            {
                var count = 0;
                foreach (var other in tops)
                    if (Mathf.Abs(other - candidate) <= tolerance)
                        count++;

                if (count > bestCount)
                {
                    bestCount = count;
                    best = candidate;
                }
            }

            return best;
        }

        /// <summary>
        ///     The world-space bounds of one prop, from its renderers.
        /// </summary>
        /// <remarks>
        ///     FROM THE RENDERERS, NOT THE COLLIDERS OR THE PIVOT. These cabinets carry their pivot on the back
        ///     plane rather than at their centre, so a pivot-derived box is offset by half a carcass — and an
        ///     empty prop (a module with no renderer at all) must give an empty box rather than a unit cube at
        ///     the origin, or it would read as a support.
        /// </remarks>
        private static Bounds BoundsOf(GameObject piece)
        {
            var box = new Bounds();
            if (piece == null)
                return box;

            var any = false;
            foreach (var renderer in piece.GetComponentsInChildren<Renderer>(true))
            {
                if (!any) { box = renderer.bounds; any = true; }
                else box.Encapsulate(renderer.bounds);
            }

            return box;
        }

        /// <summary>Room-local point on a wall, from the run-axis coordinate and the off-wall one.</summary>
        /// <remarks>
        ///     A WALL RUNS ALONG ONE AXIS AND SITS AT A COORDINATE ON THE OTHER, and which is which is exactly what
        ///     the wall ids encode — walls -Z and +Z run along X, walls +X and -X run along Z.
        /// </remarks>
        private static Vector3 PointOnWall(int wallId, float along, float off)
        {
            var runsAlongX = wallId == 0 || wallId == 2;
            return runsAlongX ? new Vector3(along, 0f, off) : new Vector3(off, 0f, along);
        }

        /// <summary>World distance along a run axis, for a point on a wall that may run along X or along Z.</summary>
        /// <remarks>
        ///     THE STRAIGHT RUN NEVER NEEDED THIS because every fitted kitchen so far stood on a Z wall, whose run
        ///     is world X — so `position.x` and `box.max.x` were the run coordinate and there was no seam to get
        ///     wrong. An L turns onto the perpendicular wall, and there the run is Z; the same expressions would
        ///     silently measure across the run instead of along it and place a hob on the wrong face of the room.
        ///     Projecting onto the axis removes the question rather than answering it twice.
        /// </remarks>
        private static float Along(Vector3 point, Vector3 axis) => Vector3.Dot(point, axis);

        /// <summary>The horizontal axis perpendicular to a run axis.</summary>
        private static Vector3 Across(Vector3 axis) => Mathf.Abs(axis.x) > 0.5f ? Vector3.forward : Vector3.right;

        /// <summary>A world box's low and high extents measured ALONG a run axis.</summary>
        private static (float Lo, float Hi) AlongSpan(Bounds box, Vector3 axis)
        {
            var centre = Vector3.Dot(box.center, axis);
            var half = Mathf.Abs(box.extents.x * axis.x) + Mathf.Abs(box.extents.y * axis.y) +
                       Mathf.Abs(box.extents.z * axis.z);
            return (centre - half, centre + half);
        }

        /// <summary>
        ///     The wall-side extreme of a world box, along an outward normal — the face that should touch plaster.
        /// </summary>
        private static float BackFaceAlong(Bounds box, Vector3 outward) =>
            Vector3.Dot(box.center, outward) +
            Mathf.Abs(box.extents.x * outward.x) + Mathf.Abs(box.extents.y * outward.y) +
            Mathf.Abs(box.extents.z * outward.z);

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
