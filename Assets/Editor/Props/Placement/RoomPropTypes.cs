#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     What a prop contributes to a room. A room is "dressed" when every role its palette marks
    ///     REQUIRED has one instance placed; accessories are decoration and only fill leftover run.
    /// </summary>
    /// <remarks>
    ///     Deliberately room-agnostic. The original bathroom packer enumerated its own four bathroom
    ///     roles, which is exactly what stopped it dressing a bedroom — a role is a statement about
    ///     how a prop is USED, and a wardrobe, a fridge and a bookcase are all storage.
    /// </remarks>
    public enum RoomPropRole
    {
        // ── Bathroom ──────────────────────────────────────────────────────────────────────────────
        /// <summary>Bath, shower tray or shower column — the fixture the room is named for.</summary>
        Bathing = 0,

        /// <summary>Toilet.</summary>
        Sanitary = 1,

        /// <summary>Vanity, basin or sink.</summary>
        Washing = 2,

        // ── Bedroom ───────────────────────────────────────────────────────────────────────────────
        /// <summary>Bed or cot — the fixture a bedroom is named for.</summary>
        Sleeping = 3,

        /// <summary>Wardrobe, chest of drawers, nightstand.</summary>
        Storage = 4,

        // ── Kitchen / dining / utility ────────────────────────────────────────────────────────────
        /// <summary>Counter run, island or sink unit — the working surface of a kitchen.</summary>
        Counter = 5,

        /// <summary>Cooker, oven, fridge, washing machine — a tall or bulky appliance.</summary>
        Appliance = 6,

        /// <summary>Table, desk or other surface a person sits or works at.</summary>
        Table = 7,

        // ── Living room / office ──────────────────────────────────────────────────────────────────
        /// <summary>Sofa, armchair, bench.</summary>
        Seating = 8,

        /// <summary>Bookcase, cabinet, shelving.</summary>
        Casegood = 9,

        /// <summary>Television, lamp, rug — decoration that makes a room read as inhabited.</summary>
        Decor = 10,

        // ── Universal ─────────────────────────────────────────────────────────────────────────────
        /// <summary>Wall clutter: rails, hooks, pictures, dispensers. Optional, and never floor-standing.</summary>
        Accessory = 11,

        /// <summary>
        ///     A kitchen island or breakfast bar — a work surface that stands CLEAR OF THE WALL, unlike
        ///     <see cref="Counter"/>, which is a run fitted against one.
        /// </summary>
        /// <remarks>
        ///     APPENDED, NEVER INSERTED, and that is not cosmetic: a palette stores its entry roles as
        ///     INTEGERS (<c>role: 8</c>), so inserting a member would silently re-point every stored role in
        ///     all seven shipped palettes — the same failure the CSV parsing avoids by name. The role NAMES in
        ///     <c>requiredRoles</c> are parsed by name and are unaffected either way.
        /// </remarks>
        Island = 12,
    }

    /// <summary>
    ///     What a ROLE alone implies about where a prop stands, before any per-entry authoring.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE RULE, in the user's terms: furniture stands on the floor with its back against a wall, and
    ///     three things do not. A LOUNGE (<see cref="RoomPropRole.Seating"/>) is arranged in the room rather
    ///     than backed onto a wall, and an <see cref="RoomPropRole.Island"/> is a work surface you walk around.
    ///     The third exception is not a role at all — the ANCHOR of an active seat group, which is a dining
    ///     table and is handled by the placer because it depends on the request, not on the prop.
    ///     </para>
    ///     <para>
    ///     THIS IS A DEFAULT, NOT A LAW. It is written onto each entry when that entry is first measured, and
    ///     the entry can then be changed by hand and keeps the change across a re-measure — which is what a
    ///     kitchen's counter stools need: they are <see cref="RoomPropRole.Seating"/> by name and belong at
    ///     the counter, not in the middle of the floor. A rule with no per-prop escape hatch would have to be
    ///     broken by renaming prefabs.
    ///     </para>
    /// </remarks>
    public static class RoomPropRoles
    {
        /// <summary>True when this role stands clear of the walls unless an entry says otherwise.</summary>
        public static bool IsFreestandingByDefault(RoomPropRole role) =>
            role == RoomPropRole.Seating || role == RoomPropRole.Island;
    }

    /// <summary>
    ///     One prop the placer can place, with the measured geometry that lets it be seated on a wall
    ///     correctly.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     MEASURED, because the furniture pack's pivots cannot be trusted. Two measured defects are why:
    ///     the shower systems hang BELOW their pivot (<c>min.y</c> -0.29 to -0.62), so a floor-level
    ///     placement sinks the column through the slab; and six of the seven <c>TissueHanger</c> variants
    ///     carry geometry about 19-47 METRES from their origin, so one placed where it looks right lands
    ///     outside the building. Those hangers are simply not in the catalog.
    ///     </para>
    ///     <para>
    ///     The geometry convention is the one the prop pack already uses: a prop FACES the room along its
    ///     own +Z, so <see cref="Run"/> is its extent along X and <see cref="Protrusion"/> its extent
    ///     along Z. See <see cref="RoomPropMeasure"/> for how each field is derived from a prefab.
    ///     </para>
    /// </remarks>
    public readonly struct RoomPropModule
    {
        /// <summary>Prefab file name without extension. The palette resolves it against its folders.</summary>
        public readonly string Prefab;

        /// <summary>Asset GUID of the prefab, so a re-resolve cannot silently pick up a different file.</summary>
        public readonly string Guid;

        public readonly RoomPropRole Role;

        /// <summary>Measured extent ALONG the wall, in metres.</summary>
        public readonly float Run;

        /// <summary>Measured extent AWAY from the wall — the floor area the module occupies.</summary>
        public readonly float Protrusion;

        /// <summary>
        ///     Measured extent of the prop BEHIND its pivot. For a wall-backed item the pivot is placed
        ///     this far off the wall face, so the prop's back edge lands on it.
        /// </summary>
        public readonly float BehindPivot;

        /// <summary>
        ///     Measured extent BELOW the pivot, subtracted so the prop's lowest point sits on the floor.
        ///     Non-zero for the shower columns and for a basin whose rim dips under its origin.
        /// </summary>
        public readonly float BelowPivot;

        /// <summary>
        ///     True when the prop's back must touch the wall. False for a freestanding tub or tray, which
        ///     is held <c>FreestandingGap</c> off the wall instead.
        /// </summary>
        public readonly bool WallBacked;

        /// <summary>
        ///     True when this prop STANDS CLEAR OF THE WALL — arranged in the room rather than backed onto a
        ///     wall run, and reserving no wall space at all.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THIS IS A THIRD SEATING MODE, NOT A STRONGER <see cref="WallBacked"/>. The two answer different
        ///     questions and neither implies the other:
        ///     <list type="bullet">
        ///     <item><description><c>WallBacked</c> — does the back TOUCH the wall? True puts the trailing edge
        ///     at <c>WallBackGap</c> (0.020), false holds it at <c>FreestandingGap</c> (0.050). Either way the
        ///     prop stays ON a wall run.</description></item>
        ///     <item><description><c>Freestanding</c> — is the prop on a wall run AT ALL? False puts it on a run
        ///     as above. True takes it off every run, centres its geometry in the room, and leaves the wall
        ///     space it would have used to the props that do back onto walls.</description></item>
        ///     </list>
        ///     </para>
        ///     <para>
        ///     REFINING <c>WallBacked</c> INSTEAD WOULD HAVE BEEN THE WRONG FIX, and visibly so: a bath tub is
        ///     authored <c>wallBacked = false</c> because it stands 50 mm off the plaster and is still against
        ///     the wall, which is how every bathroom in the project is arranged. Redefining that flag as
        ///     "centred in the room" would have moved the tubs to the middle of the bathrooms it was measured
        ///     on.
        ///     </para>
        /// </remarks>
        public readonly bool Freestanding;

        /// <summary>
        ///     Height of this prop's MOUNTING PLANE ABOVE THE FLOOR, for wall clutter; 0 for anything that
        ///     stands on the floor.
        /// </summary>
        /// <remarks>
        ///     MEASURED FROM THE FLOOR THE OTHER PROPS STAND ON — not from the room volume's own plane, and
        ///     not the prefab's local Y, which are three different numbers. In the 5x5 the volume's plane is
        ///     0.100 while the floor mesh tops out at 0.200, so one rail value reads as 1.23 from the plane
        ///     and 1.33 from the floor.
        ///     <para>
        ///     A WALL PROP IS A LOGICAL HEIGHT UP A WALL; the fixtures below it are things that logically sit
        ///     on the ground. Both therefore take their position from the same datum — the floor — rather
        ///     than from each other, and the value is a design decision: a towel rail around 1.5 m, a
        ///     toilet-roll holder around 0.7 m.
        ///     </para>
        /// </remarks>
        public readonly float MountHeight;

        /// <summary>
        ///     True when this prop's FRONT is its local -Z rather than its local +Z.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A FRONT IS A MEASUREMENT, NOT A CONVENTION, AND IT DIFFERS PER PREFAB. It is also the one field here
        ///     that arithmetic cannot settle, so it must be confirmed against the scene.
        ///     </para>
        ///     <para>
        ///     THE FLAG DOES TWO THINGS AT ONCE, WHICH IS WHY REASONING ABOUT IT GOES WRONG. It turns the prop
        ///     through 180 degrees — <see cref="FacingYaw" /> adds the half-turn — AND it swaps which depth extreme
        ///     <see cref="WallSideDepth" /> names as the wall side. So the depth term changes sign with it:
        ///     <c>distance from wall = offWall + local_z</c> at flag 0 and <c>offWall - local_z</c> at flag 1.
        ///     </para>
        ///     <para>
        ///     THE CONSEQUENCE, and the fact that cost three rounds here: FOR A PROP WHOSE GEOMETRY LIES WHOLLY ON
        ///     ONE SIDE OF ITS PIVOT, BOTH FLAGS SEAT IT CORRECTLY, at the same span from the wall, differing ONLY
        ///     in which end of the object is against the plaster. Every wall rail is like this — the towel racks
        ///     span local z [-0.099 .. 0.000] and their <c>MaxDepth</c> is 0. Treating one flag as "safe" and the
        ///     other as "buries the prop" is a sign error, not a fact; on such a prop the flag is PURELY A ROTATION
        ///     and only the eye can say which way round it goes. The two towel racks and the tissue holders in this
        ///     pack are proof: same folder, same kind of object, and the racks need 1 where the holders need 0.
        ///     </para>
        ///     <para>
        ///     FOR AN ASYMMETRIC PROP THE TWO ARE GENUINELY DIFFERENT, and the wrong one does bury geometry. A
        ///     toilet spans <c>[-0.515 .. 0.001]</c>, so the two flags put its bowl or its tank against the wall and
        ///     the seating distance differs by half a metre. Its front is the BOWL, at -Z, which is why this is 1 —
        ///     established by measuring the depth profile, not by reading <c>BehindPivot</c>, which the measurer
        ///     DERIVES from <c>MinDepth</c> and which therefore can never disagree with it.
        ///     </para>
        ///     <para>
        ///     A SYMMETRIC-LOOKING PART CANNOT SETTLE IT EITHER, AND READING ONE ANYWAY COST TWO ROUNDS. The flag was
        ///     first set from a toilet's SEAT ring, whose pivot-relative offset is its HINGE end and therefore the
        ///     opposite end from the bowl; every toilet was then placed with its bowl in the wall and the tank in the
        ///     room, and the placement was reported as correct twice. The bounds cannot answer it either — a vanity
        ///     spans -0.251..+0.231. Measure the TALL end, or the BUSY end: a fixture's back is its tall, plain side
        ///     and its front is the low, detailed one.
        ///     </para>
        /// </remarks>
        public readonly bool FrontIsNegativeZ;

        /// <summary>
        ///     The wall-side extreme's coordinate ALONG THE INWARD NORMAL — the trailing edge the seating rule
        ///     puts at the clearance, signed so that <c>offWall = clearance - WallSideDepth</c> holds.
        /// </summary>
        /// <remarks>
        ///     A FLIP REVERSES THIS TOO, which is easy to get half right: with the front at local -Z the prop
        ///     is turned 180 degrees, so its local +Z end is the one nearest the wall AND that end now points
        ///     along the OUTWARD normal. The extreme is therefore <c>MaxDepth</c> while its coordinate along
        ///     the inward normal is <c>-MaxDepth</c>. Returning <c>+MaxDepth</c> here seated the vanity 4 cm
        ///     through the wall — measured, its box reached z 7.54 on a wall face at 7.500.
        /// </remarks>
        public float WallSideDepth => FrontIsNegativeZ ? -MaxDepth : MinDepth;

        /// <summary>The yaw this module needs in order to face into a room whose wall runs at <paramref name="wallYaw"/>.</summary>
        public float FacingYaw(float wallYaw) => FrontIsNegativeZ ? wallYaw + 180f : wallYaw;

        /// <summary>
        ///     The run-axis extreme that sits on a slab's LOW edge.
        /// </summary>
        /// <remarks>
        ///     A prop turned 180 degrees has its local X mirrored onto the run axis, so the extreme that lands
        ///     on the low edge is the mirrored one. The slab's WIDTH is unchanged — which is why
        ///     <see cref="FootprintOn"/> needs no equivalent and only the pivot offset does.
        /// </remarks>
        public float SeatedRunMin => FrontIsNegativeZ ? -MaxAlongRun : MinAlongRun;

        /// <summary>
        ///     Measured extent of the prop BEHIND its pivot along the WALL — the run-axis twin of
        ///     <see cref="BehindPivot"/>. Negative when geometry reaches back past the pivot.
        /// </summary>
        /// <remarks>
        ///     Needed because a module's pivot is not the centre of its footprint on either axis. Measured:
        ///     <c>BathTub06</c> spans -0.51..+0.69 on both its depth and its run, so a run that reserves
        ///     only its 1.20 m width leaves its long side 0.04 m through the neighbouring wall. The measured
        ///     extents are what let the placer reserve the geometry it actually has.
        /// </remarks>
        public readonly float MinAlongRun;

        /// <summary>Measured extent of the prop AHEAD of its pivot along the wall.</summary>
        public readonly float MaxAlongRun;

        /// <summary>
        ///     Measured extent of the prop BEHIND its pivot in DEPTH — <c>min.z</c>, which is negative or
        ///     zero because a wall-backed prop's geometry starts at its pivot and runs into the room.
        /// </summary>
        /// <remarks>
        ///     Kept as the signed <c>min.z</c> rather than as a distance, because the sign carries the
        ///     difference between a wall-backed prop (geometry begins at the pivot) and a centred one
        ///     (geometry extends behind it). <see cref="BehindPivot"/> is the positive distance form.
        /// </remarks>
        public readonly float MinDepth;

        /// <summary>Total run-axis footprint, used to reserve space between two modules.</summary>
        public float AxisFootprint => MaxAlongRun - MinAlongRun;

        /// <summary>
        ///     Measured extent of the prop AHEAD of its pivot in DEPTH — <c>max.z</c>.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     NEEDED BECAUSE A PROP'S PIVOT IS OFTEN NOT ITS BACK EDGE, and assuming it was put furniture
        ///     INSIDE walls. Measured: <c>Toilet02</c> spans -0.324..+0.320 about its own pivot, so seating
        ///     "the back edge" on the wall on the assumption that the pivot WAS the back edge buried over
        ///     0.3 m of it. Measured in a generated bathroom: 13 cm of toilet inside the wall.
        ///     </para>
        ///     <para>
        ///     With both extents the placement rule becomes unambiguous for every prop: the geometry
        ///     occupies <c>pivot + MinDepth</c> to <c>pivot + MaxDepth</c> along the depth axis, so a
        ///     wall-backed prop is seated by putting <c>MinDepth</c> at the clearance from the wall and a
        ///     freestanding one by centring that span.
        ///     </para>
        /// </remarks>
        public readonly float MaxDepth;

        /// <summary>
        ///     Extents on the run's DEPTH axis, permuted for the walls that rotate the prop.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     EVERY PROP'S DEPTH IS ITS LOCAL Z, and a wall run following Z maps local Z onto world X. A
        ///     prop faces the room along its own +Z, so local Z is front-to-back by construction — measured
        ///     across all twelve bathroom props, local Z is the narrow axis on every one, at 0.10–0.78
        ///     against local X's 0.29–1.50.
        ///     </para>
        ///     <para>
        ///     SO THE PERMUTATION IS THE IDENTITY: depth is local Z whichever way the wall runs. That is
        ///     only true because the WALL YAWS are now correct — a prop on a ±X wall really is rotated 90
        ///     degrees onto it, so local Z really does land on world X. While <see cref="WallRun.Yaw"/> had
        ///     the ±X walls backwards, the depth axis appeared to come from local X, and "fixing" the
        ///     permutation to match made the yaw error permanent. Both had to be right at once, which is why
        ///     this looked like it kept flipping: it did, and each flip was measured against the other bug.
        ///     </para>
        /// </remarks>
        public float DepthMin(bool runsAlongX) => runsAlongX ? MinDepth : MinDepth;

        /// <summary>Depth maximum, permuted for the walls that rotate the prop.</summary>
        public float DepthMax(bool runsAlongX) => runsAlongX ? MaxDepth : MaxDepth;

        /// <summary>Distance from the pivot back to the prop's TRAILING edge, on the depth axis.</summary>
        public float BehindPivotOn(bool runsAlongX) => Mathf.Max(0f, -DepthMin(runsAlongX));

        /// <summary>Distance from the pivot forward to the prop's LEADING edge, on the depth axis.</summary>
        public float AheadPivotOn(bool runsAlongX) => Mathf.Max(0f, DepthMax(runsAlongX));

        /// <summary>Depth of the prop on the run's depth axis.</summary>
        public float ProtrusionOn(bool runsAlongX) =>
            DepthMax(runsAlongX) - DepthMin(runsAlongX);

        /// <summary>Extents on the run's ALONG-WALL axis. The permutation is the identity — see below.</summary>
        /// <remarks>
        ///     <para>
        ///     THE PERMUTATION IS THE IDENTITY, exactly as it is for <see cref="DepthMin"/>, because the YAW
        ///     is what rotates the prop onto the wall. Local X is the run and local Z is the depth whichever
        ///     way the wall runs: standing the prop against a ±X wall turns its local X onto world Z. A
        ///     permuted accessor here is not therefore neutral — it silently makes the RUN read the DEPTH.
        ///     </para>
        ///     <para>
        ///     MEASURED, WHICH IS WHY IT IS SPELLED OUT. With <c>runsAlongX ? MinAlongRun : MinDepth</c> the
        ///     slab reserved for a module on a ±X wall was its depth — 0.103 m for <c>TowelHanger03</c> —
        ///     while the same module's geometry was 0.843 m wide, so consecutive slabs overlapped AND the run
        ///     cursor advanced by the wrong span. It also contradicted <see cref="DepthMin"/> directly above,
        ///     which had already been corrected to the identity; the two accessors then disagreed about which
        ///     axis they described, and <see cref="FootprintOn"/> inherited the disagreement.
        ///     </para>
        /// </remarks>
        public float RunMin(bool runsAlongX) => MinAlongRun;

        /// <summary>Run-axis maximum. The permutation is the identity — see <see cref="RunMin"/>.</summary>
        public float RunMax(bool runsAlongX) => MaxAlongRun;

        /// <summary>Wall footprint on the run axis — the width of the slab this module reserves.</summary>
        public float FootprintOn(bool runsAlongX) => RunMax(runsAlongX) - RunMin(runsAlongX);

        public RoomPropModule(
            string prefab, RoomPropRole role, float run, float protrusion,
            float behindPivot, float belowPivot, bool wallBacked, float mountHeight = 0f, string guid = null,
            float minAlongRun = float.NaN, float maxAlongRun = float.NaN, float minDepth = float.NaN,
            float maxDepth = float.NaN, bool frontIsNegativeZ = false, bool freestanding = false)
        {
            Prefab = prefab;
            Role = role;
            Run = run;
            Protrusion = protrusion;
            BehindPivot = behindPivot;
            BelowPivot = belowPivot;
            WallBacked = wallBacked;
            Freestanding = freestanding;
            MountHeight = mountHeight;
            Guid = guid;
            FrontIsNegativeZ = frontIsNegativeZ;

            // A hand-authored module predates the run-axis extents. Falling back to a pivot-centred
            // footprint is what every earlier placement assumed, so such a module behaves exactly as it did
            // before rather than collapsing to zero width.
            MinAlongRun = float.IsNaN(minAlongRun) ? -run * 0.5f : minAlongRun;
            MaxAlongRun = float.IsNaN(maxAlongRun) ? run * 0.5f : maxAlongRun;

            // The signed depth extents, likewise defaulted from the older distance-plus-total pair: a module
            // declaring BehindPivot of 0.31 with a 0.62 depth begins its geometry 0.31 behind the pivot and
            // ends 0.31 ahead of it — the ONLY arrangement the earlier fields could express, and therefore
            // the correct reading of them.
            MinDepth = float.IsNaN(minDepth) ? -behindPivot : minDepth;
            MaxDepth = float.IsNaN(maxDepth) ? protrusion - behindPivot : maxDepth;
        }

        /// <summary>True when this module is usable — a module with no prefab is a "not found".</summary>
        public bool IsValid => !string.IsNullOrEmpty(Prefab);

        /// <summary>
        ///     True when this module may stand in a FLOOR RUN. False for a unit that is made to hang on a wall.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A FITTED RUN IS FLOOR-STANDING, AND THE PACK MIXES BOTH KINDS UNDER ONE ROLE. Measured on the
        ///     kitchen palette: 41 of its 119 entries are wall cupboards, and their only marker is
        ///     <see cref="BelowPivot"/> — 0.6296 against a floor unit's ~0.0000, because a wall cupboard's pivot
        ///     is its hanging rail and the mesh hangs BELOW it. A planner that took the Counter role at face value
        ///     laid wall cupboards on the floor, interleaved with the base units.
        ///     </para>
        ///     <para>
        ///     THE THRESHOLD IS A CLEAN SPLIT ON THIS DATA, not a tuned number: the histogram is 77 entries below
        ///     0.1, one at 0.27 (a hood), and 41 at 0.63. Half a metre of daylight either side of 0.3.
        ///     </para>
        /// </remarks>
        public bool StandsOnFloor => BelowPivot <= 0.3f;

        /// <summary>True when this module is the CORNER unit of a run — a wide L-shaped piece, not a straight.</summary>
        /// <remarks>
        ///     A corner cabinet is 0.7805 of run against a straight's 0.4207 and its carcass is shaped to turn a
        ///     corner, so dropping one into the middle of a straight run leaves a 0.36 m hole beside it. It is
        ///     placed by <see cref="PlannedCorner"/>, which knows which corner it belongs in.
        /// </remarks>
        public bool IsCornerUnit =>
            !string.IsNullOrEmpty(Prefab) && Prefab.IndexOf("Corner", System.StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>Wall clutter, which is mounted by height and must never be drawn across a window.</summary>
        public bool IsWallMounted => Role == RoomPropRole.Accessory;
    }

    /// <summary>One prop the placer decided to place, in ROOM-LOCAL space.</summary>
    public readonly struct RoomPropPlacement
    {
        public readonly string Prefab;
        public readonly string Guid;
        public readonly Vector3 Pivot;
        public readonly float Yaw;
        public readonly RoomPropRole Role;

        /// <summary>Index of the module in the palette, so the caller can read back the source entry.</summary>
        public readonly int ModuleIndex;

        /// <summary>
        ///     Which LOUNGE this piece belongs to, or 0 for a piece in no lounge.
        /// </summary>
        /// <remarks>
        ///     A LOUNGE IS MANY PROPS AND ONE PIECE OF FURNITURE. The cushion rule dresses every seat it finds,
        ///     and without this the only thing distinguishing one sofa's cushions from the next sofa's was the
        ///     sofa's own position — so a modular run came out with a different cushion on every seat. Every seat
        ///     in one lounge carries the same group, so the cushion rule can pick ONE variant for the lounge
        ///     rather than one per seat.
        /// </remarks>
        public readonly int Group;

        public RoomPropPlacement(
            string prefab, Vector3 pivot, float yaw, RoomPropRole role, int moduleIndex, string guid = null,
            int group = 0)
        {
            Prefab = prefab;
            Pivot = pivot;
            Yaw = yaw;
            Role = role;
            ModuleIndex = moduleIndex;
            Guid = guid;
            Group = group;
        }

        /// <summary>The same placement, stamped into a lounge group.</summary>
        public RoomPropPlacement InGroup(int group) =>
            new(Prefab, Pivot, Yaw, Role, ModuleIndex, Guid, group);
    }

    /// <summary>A doorway the placer has to keep clear, in room-local space.</summary>
    public readonly struct RoomDoorway
    {
        public readonly Vector2 Position;

        public RoomDoorway(Vector2 position)
        {
            Position = position;
        }
    }

    /// <summary>
    ///     A window on a room wall. Floor-standing props may pass under one; wall clutter must not,
    ///     which is why this is tracked separately from a doorway.
    /// </summary>
    public readonly struct RoomWindow
    {
        public readonly Vector2 Position;

        public RoomWindow(Vector2 position)
        {
            Position = position;
        }
    }

    /// <summary>
    ///     One wall of the room, as a run the placer can fill.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     A PROP FACES THE ROOM ALONG ITS OWN +Z, so a run's yaw is whatever rotation points local +Z at
    ///     that wall's inward normal. Under Unity's yaw convention — positive Y turns +Z toward +X — that
    ///     is 0 for the -Z wall, 180 for +Z, 270 for +X and 90 for -X.
    ///     </para>
    ///     <para>
    ///     THE TWO ±X YAWS ARE THE LESS OBVIOUS ONES and were inverted here for a long time, which faced
    ///     every prop on those walls away from the room and pushed its front through the wall.
    ///     </para>
    /// </remarks>
    public readonly struct WallRun
    {
        /// <summary>Index used only for a stable tie-break between equal-length walls.</summary>
        public readonly int Id;

        /// <summary>Rotation that makes a module placed here face INTO the room.</summary>
        public readonly float Yaw;

        /// <summary>Room-local coordinate of the wall face along the axis the wall sits on.</summary>
        public readonly float WallCoord;

        /// <summary>Room-local coordinate of the wall face along the axis the wall runs along.</summary>
        public readonly float RunStart;

        public readonly float RunEnd;

        /// <summary>Unit inward normal, pointing from the wall into the room.</summary>
        public readonly Vector2 InwardNormal;

        public WallRun(int id, float yaw, float wallCoord, float runStart, float runEnd, Vector2 inwardNormal)
        {
            Id = id;
            Yaw = yaw;
            WallCoord = wallCoord;
            RunStart = runStart;
            RunEnd = runEnd;
            InwardNormal = inwardNormal;
        }

        public float Length => RunEnd - RunStart;

        /// <summary>True when this run is one of the two walls that run along the X axis.</summary>
        public bool RunsAlongX => Id == 0 || Id == 2;

        /// <summary>The along-wall component of a room-local point, on this run's axis.</summary>
        public float AlongAxis(Vector2 point) => RunsAlongX ? point.x : point.y;

        /// <summary>The off-wall component of a room-local point, on this run's normal axis.</summary>
        public float OffAxis(Vector2 point) => RunsAlongX ? point.y : point.x;
    }

    /// <summary>
    ///     Everything the placer needs to know about one room, in room-local space with <c>y = 0</c> at
    ///     floor level and the origin at the room rectangle's <c>(xMin, zMin)</c> corner.
    /// </summary>
    public sealed class RoomPlacementRequest
    {
        /// <summary>
        ///     Interior rectangle the props must stay inside, in ROOM-LOCAL XZ with the origin at the
        ///     rectangle's own <c>(xMin, zMin)</c> corner — so it reads <c>(0, 0, width, depth)</c>.
        /// </summary>
        /// <remarks>
        ///     ROOM-LOCAL, NOT BUILDING-LOCAL, and the distinction is load-bearing. The placer reports
        ///     pivots in this same frame, so a rect carrying the room's absolute position produces props
        ///     offset by the room's position a SECOND time. Measured: a 3x6 m bathroom at building-local
        ///     x 7.50..10.50 had its tub placed at world x 17.35 instead of 8.35. Callers holding a
        ///     building-local rect must normalise it first — see
        ///     <see cref="RoomPropPlacementTool"/> for the conversion.
        /// </remarks>
        public Rect Interior;

        /// <summary>World Y of the room's floor. Carried through so callers do not re-derive it.</summary>
        public float FloorY;

        /// <summary>Doorways to keep clear. May be empty.</summary>
        public List<RoomDoorway> Doorways = new(4);

        /// <summary>Windows that wall clutter must avoid. May be empty.</summary>
        public List<RoomWindow> Windows = new(4);

        /// <summary>Half-width of the zone around a doorway that must stay clear.</summary>
        public float DoorBand = 0.7f;

        /// <summary>
        ///     How deep a strip in front of a doorway is kept clear of props, in metres.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE UNIVERSAL DOOR GUARD, and it is deliberately small. <see cref="DoorBand" /> is the wide
        ///     keep-clear zone on the doorway's OWN wall, which is what stops a run of furniture marching past an
        ///     opening; this is the strip immediately IN the opening, and it applies to every wall the opening
        ///     touches. Two walls meet at the corner a door is usually beside, so a piece standing against the
        ///     perpendicular wall crossed the opening while being nowhere near the wall the door is in — measured on
        ///     the 4x3's bedroom, twelve of eighty-four props stood in a doorway's band across twelve seeds.
        ///     </para>
        ///     <para>
        ///     QUARTER OF A METRE, because a door frame is about 40 mm and a person needs the threshold. Anything
        ///     wider starts removing wall the room legitimately has, which is the other half of what was asked for:
        ///     block the doorway, do not impede the rest of the room.
        ///     </para>
        /// </remarks>
        public float DoorFrontClearance = 0.25f;

        /// <summary>Half-width of the zone around a window that wall clutter must stay out of.</summary>
        public float WindowBand = 0.7f;

        /// <summary>Clear space between two adjacent props along a run.</summary>
        public float ModuleGap = 0.10f;

        /// <summary>Space kept between a prop and a room corner.</summary>
        public float EndInset = 0.05f;

        /// <summary>Gap between a freestanding prop and the wall behind it.</summary>
        public float FreestandingGap = 0.05f;

        /// <summary>Clearance between a wall-backed prop's back and the wall face.</summary>
        public float WallBackGap = 0.02f;

        /// <summary>
        ///     Roles placed at the MIDDLE of their wall run instead of against the end of it, comma separated by
        ///     role name. Empty for none, which is every room that has not asked.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A ROOM IS READ FROM ITS FOCAL WALL, AND A CORNER IS NOT A FOCAL POINT. The packer anchors a wall's
        ///     fixtures at the end FARTHEST FROM THE DOORWAY, which is right for a bath and a toilet — they want
        ///     the run's ends — and wrong for the one piece the rest of the room is arranged around. Measured on
        ///     a 5.8 x 5.8 m lounge: the table was anchored at the end of its wall, its television went with it
        ///     into the corner, and the lounge then arranged around a screen 0 m from a side wall had nowhere to
        ///     go — half of it was placed outside the room on four of five room sizes.
        ///     </para>
        ///     <para>
        ///     ONLY THE FIRST PLANNED MODULE IS MOVED. A centred role leads its wall and the rest of the run
        ///     grows from it, so a table with a sideboard beside it still reads as one arrangement rather than
        ///     two props dropped independently.
        ///     </para>
        /// </remarks>
        public string CentredRoles = string.Empty;

        /// <summary>
        ///     Least distance a centred role keeps from EITHER end of its run, in metres.
        /// </summary>
        /// <remarks>
        ///     THE SPACE BESIDE A TELEVISION IS THE POINT, not symmetry for its own sake. A screen wants an equal
        ///     run either side of it to seat a lounge against, so a clearance that merely stops it touching the
        ///     corner is not enough — 1 m is about where a chair still fits beside the screen without blocking
        ///     it. It is a floor: a long wall still centres the piece, because the clamp only bites when the
        ///     middle is closer to an end than this.
        /// </remarks>
        public float CornerClearance = 1f;

        /// <summary>Most accessories to place once the required roles are seated.</summary>
        public int MaxAccessories = 2;

        /// <summary>
        ///     The most props this room may hold in total, or 0 for no limit.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A CEILING ON THE WHOLE ROOM, counted after every phase, not a per-role quota. It is what turns a
        ///     bedroom from three token props into a furnished room without letting a large one be packed to the
        ///     walls: measured on the shipped prefabs, every bedroom received exactly three pieces — one bed, one
        ///     chest and one wardrobe — because the required set places one module per role and the optional set
        ///     is capped by <see cref="MaxAccessories" />.
        ///     </para>
        ///     <para>
        ///     ZERO MEANS UNLIMITED, which keeps every palette that does not set one behaving exactly as it did
        ///     before this existed.
        ///     </para>
        /// </remarks>
        public int PropBudget;

        /// <summary>
        ///     Roles the fill phase may place REPEATEDLY to spend <see cref="PropBudget" />.
        /// </summary>
        /// <remarks>
        ///     Separate from the optional roles because the two behave differently: an optional role is placed at
        ///     most once per free stretch and is capped by <see cref="MaxAccessories" />, while a filler is placed
        ///     as many times as the wall and the budget allow. Empty means this room type has no fill phase, which
        ///     is every room type that has not asked for one.
        /// </remarks>
        public readonly List<RoomPropRole> FillRoles = new();

        /// <summary>
        ///     Per-role restrictions on WHICH module may be used, as name prefixes.
        /// </summary>
        /// <remarks>
        ///     This is what makes one bedroom the main bedroom and another the kids' room: both want a bed, and the
        ///     difference is entirely which bed. The filter is applied to the catalog ONCE before any phase runs,
        ///     so the required set, the optional set, the fill and every module picker all see the same restricted
        ///     set rather than each having to remember to check.
        /// </remarks>
        public readonly List<RolePrefix> RolePrefixes = new();

        /// <summary>The name prefix the given role is restricted to, or null when it is unrestricted.</summary>
        public string PrefixFor(RoomPropRole role)
        {
            for (var i = 0; i < RolePrefixes.Count; i++)
                if (RolePrefixes[i].Role == role)
                    return RolePrefixes[i].Prefix;

            return null;
        }

        /// <summary>
        ///     Per-role name prefixes that must NOT be used.
        /// </summary>
        /// <remarks>
        ///     THE INVERSE OF <see cref="RolePrefixes" />, and it exists because an inclusion cannot express this:
        ///     a main bedroom wants the same Storage role the other bedrooms want — forty-odd chests, lowboys and
        ///     tallboys — MINUS the handful a child's room is furnished from. Listing the forty that remain would
        ///     have to be rewritten every time the folder gains a prop.
        /// </remarks>
        public readonly List<RolePrefix> RoleExcludes = new();

        /// <summary>True when a module is barred from its role by name.</summary>
        public bool IsExcluded(RoomPropRole role, string prefab)
        {
            if (prefab == null)
                return false;

            for (var i = 0; i < RoleExcludes.Count; i++)
                if (RoleExcludes[i].Role == role &&
                    prefab.StartsWith(RoleExcludes[i].Prefix, System.StringComparison.Ordinal))
                    return true;

            return false;
        }

        /// <summary>
        ///     A piece to stand on BOTH SIDES of an anchor — a bedside table either side of a double bed — or null
        ///     for none.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     NOT A ROLE AND NOT A FILLER. A role says what a piece is for and lets the placer put it anywhere; a
        ///     filler goes wherever there is room. This one has to be in a particular PLACE — touching the left
        ///     edge of the bed and touching the right — and if either side has no room then the right answer is to
        ///     place one, or none, rather than to seat it somewhere else in the room.
        ///     </para>
        ///     <para>
        ///     Matched by name prefix because that is how every other piece of discrimination in this pack works:
        ///     the palette stores no bed-versus-table field, and the names were rebuilt to carry exactly this.
        ///     </para>
        /// </remarks>
        public string BedsidePrefix;

        /// <summary>The prefab-name prefix of the piece the bedside pair flanks — a large bed.</summary>
        public string BedsideAnchorPrefix;

        /// <summary>The role the bedside pieces belong to, so the catalog can be searched for them.</summary>
        public RoomPropRole BedsideRole = RoomPropRole.Storage;

        /// <summary>True when this room wants something stood either side of its anchor.</summary>
        public bool HasBedside => !string.IsNullOrEmpty(BedsidePrefix) &&
                                  !string.IsNullOrEmpty(BedsideAnchorPrefix);

        /// <summary>
        ///     Pieces the room should contain one of each, placed BEFORE the general fill but DECLINED freely.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE MIDDLE GROUND BETWEEN A REQUIRED ROLE AND A FILLER. A required role that cannot be seated
        ///     refuses the whole room, which is right for a bath and wrong for a bedroom's third cupboard: a
        ///     small master bedroom with no wall left for a dresser should come out with a bed and two wardrobes,
        ///     not empty. A filler is placed freely and so cannot GUARANTEE anything — which is the other half of
        ///     what is wanted, since "a dresser, a tallboy and a wardrobe" is a list, not a hope.
        ///     </para>
        ///     <para>
        ///     EACH GROUP IS A SET OF ACCEPTABLE NAMES, so "a wardrobe or an armoire" is one group rather than
        ///     two that could both be seated or neither.
        ///     </para>
        /// </remarks>
        public readonly List<PreferredGroup> PreferredGroups = new();

        /// <summary>One piece the room wants, and the names that satisfy it.</summary>
        public readonly struct PreferredGroup
        {
            /// <summary>A role that matches any module, for a group defined by name alone.</summary>
            public static readonly RoomPropRole AnyRole = (RoomPropRole)(-1);

            public readonly RoomPropRole Role;
            public readonly string[] Prefixes;

            /// <summary>How many of this piece the room wants — one, unless the room says otherwise.</summary>
            public readonly int MinCount;
            public readonly int MaxCount;

            public PreferredGroup(RoomPropRole role, params string[] prefixes)
                : this(role, 1, 1, prefixes)
            {
            }

            public PreferredGroup(RoomPropRole role, int minCount, int maxCount, params string[] prefixes)
            {
                Role = role;
                MinCount = minCount;
                MaxCount = maxCount;
                Prefixes = prefixes;
            }

            /// <summary>True when a module satisfies this group.</summary>
            public bool Matches(in RoomPropModule module) =>
                module.IsValid && (Role == AnyRole || module.Role == Role) && Accepts(module.Prefab);

            /// <summary>True when a prefab name satisfies this group.</summary>
            public bool Accepts(string prefab)
            {
                if (prefab == null || Prefixes == null)
                    return false;

                for (var i = 0; i < Prefixes.Length; i++)
                    if (prefab.StartsWith(Prefixes[i], System.StringComparison.Ordinal))
                        return true;

                return false;
            }
        }

        /// <summary>A role restricted to modules whose prefab name starts with a prefix.</summary>
        public readonly struct RolePrefix
        {
            public readonly RoomPropRole Role;
            public readonly string Prefix;

            public RolePrefix(RoomPropRole role, string prefix)
            {
                Role = role;
                Prefix = prefix;
            }
        }

        /// <summary>
        ///     Pieces that stand BESIDE another placed piece rather than wherever there is room — a toilet-roll
        ///     holder next to a toilet.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     NOT A ROLE AND NOT A PREFERRED GROUP. A preferred group guarantees a piece is in the ROOM; this
        ///     guarantees it is in a PLACE — within <see cref="Attachment.Reach"/> of a named anchor along the
        ///     anchor's own wall. "A tissue holder somewhere in the bathroom" is not what was asked for.
        ///     </para>
        ///     <para>
        ///     IT HAS TO RUN IN THE PLACER, not at instantiation. The instantiation-time child path
        ///     (<see cref="RoomPropChild"/>) sits a prop ON its parent and inherits the parent's pose; a piece
        ///     beside an anchor claims its own stretch of wall, so the placer must reserve that stretch or the
        ///     fill will put a cupboard through it.
        ///     </para>
        /// </remarks>
        public readonly List<Attachment> Attachments = new();

        /// <summary>One piece to stand beside another, within reach of it along the same wall.</summary>
        public readonly struct Attachment
        {
            /// <summary>The role of the piece that attaches.</summary>
            public readonly RoomPropRole Role;

            /// <summary>The prefab-name prefixes that satisfy it.</summary>
            public readonly string[] Prefixes;

            /// <summary>The role of the piece it stands beside.</summary>
            public readonly RoomPropRole AnchorRole;

            /// <summary>How far it stands off the anchor, in metres.</summary>
            public readonly float Gap;

            /// <summary>How far along the wall it may look for room, in metres.</summary>
            public readonly float Reach;

            public Attachment(RoomPropRole role, string[] prefixes, RoomPropRole anchorRole, float gap, float reach)
            {
                Role = role;
                Prefixes = prefixes;
                AnchorRole = anchorRole;
                Gap = gap;
                Reach = reach;
            }

            /// <summary>True when a module is one of the pieces this rule attaches.</summary>
            public bool Matches(in RoomPropModule module)
            {
                if (!module.IsValid || module.Role != Role || Prefixes == null)
                    return false;

                for (var i = 0; i < Prefixes.Length; i++)
                    if (module.Prefab.StartsWith(Prefixes[i], System.StringComparison.Ordinal))
                        return true;

                return false;
            }
        }

        /// <summary>A short label used in log lines — a room name plus floor.</summary>
        public string Label = "room";

        /// <summary>
        ///     Walls the placer must leave entirely free, as a mask over <see cref="WallRun.Id"/>.
        /// </summary>
        /// <remarks>
        ///     Used for DOOR AVOIDANCE. A doorway already removes the stretch of wall it sits in, but that
        ///     alone still allows a bath to be packed hard against the door's edge — measured as the first
        ///     thing a person meets on walking in. Blocking the doorway's whole wall instead keeps the
        ///     entrance clear, at the cost of one wall of storage, so it is opt-out rather than mandatory.
        /// </remarks>
        public int BlockedWalls;

        /// <summary>
        ///     Per wall id, the stretch of its run that is really WALL, as (from, to) in room-local along-wall
        ///     coordinates. Null means every side is solid, which is the case for a rectangular room.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A SIDE OF THE RECTANGLE IS NOT ALWAYS A WALL. The placer's model is one rectangle with four
        ///     solid sides, but a room whose cells are not a rectangle is dressed as its LARGEST rectangle —
        ///     and along the seam with the arm that was left out, the rectangle's edge is OPEN FLOOR. Measured
        ///     on a three-tile L: the chosen 1x2 arm's +X side runs the full 6 m, but only the half beyond the
        ///     other arm is wall; the first 3 m is the opening into it. Emitting the whole side as wall seats
        ///     furniture across that opening, which is the reported "placing against a wall that is not there".
        ///     </para>
        ///     <para>
        ///     DERIVED FROM THE ROOM'S OWN RECTANGLES, NOT FROM GEOMETRY. Every rectangle of one room is a
        ///     <see cref="Zombera.Data.RoomVolume"/> on the SAME GameObject, so the room's true extent is
        ///     arithmetic on rectangles the prefab already carries. An earlier attempt inferred coverage by
        ///     measuring renderer bounds instead, and it was wrong often enough to refuse three of six rooms;
        ///     this cannot be, because a seam between two rectangles of one room is interior to that room by
        ///     construction and no wall is ever built along it.
        ///     </para>
        ///     <para>
        ///     A ZERO-LENGTH SPAN IS A SIDE THAT DOES NOT EXIST, and it needs no new machinery downstream:
        ///     <c>PickWall</c> already rejects a run shorter than a metre, so an absent side simply stops being
        ///     a candidate, and every free-interval calculation already works from <c>RunStart</c>/<c>RunEnd</c>.
        ///     </para>
        /// </remarks>
        public Vector2[] WallSolid;

        /// <summary>
        ///     Seed for the choices the placer is free to make — which wall carries the fixtures, and which
        ///     of several fitting pieces is used.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     WITHOUT THIS EVERY ROOM OF A GIVEN SIZE COMES OUT IDENTICAL, which is the fastest way to make
        ///     a procedural building read as generated rather than designed. Measured: two 3x6 m bathrooms
        ///     in one building were dressed with byte-identical fixture sets in identical places.
        ///     </para>
        ///     <para>
        ///     The choices randomised are deliberately only the ones that are GENUINELY free — walls whose
        ///     usable run is comparable, and pieces of a role whose sizes are comparable. A seed therefore
        ///     changes how a room looks without ever changing whether it can be dressed, so a room that
        ///     packs with one seed packs with all of them.
        ///     </para>
        /// </remarks>
        public int Seed;

        /// <summary>
        ///     Whether the kitchen may turn a corner — an L or a U instead of a single straight run.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     OFF BY DEFAULT, AND THAT IS THE POINT. A straight run uses one wall; an L uses two and a U uses
        ///     three, so turning this on changes how much of the room a kitchen occupies. That is a layout
        ///     decision, not a detail, and it must not arrive underneath a tool that was already in use — see
        ///     <c>RoomPropPlacer.KitchenShapes</c>.
        ///     </para>
        ///     <para>
        ///     IT ONLY EVER WIDENS. With this off the placer produces exactly what it produced before it existed;
        ///     with it on the corner shapes become candidates and the seed picks among them, falling back to the
        ///     straight run in any room that cannot carry a corner.
        ///     </para>
        /// </remarks>
        public bool RandomiseLayout;

        /// <summary>
        ///     The role to FILL AROUND a placed module — chairs around a dining table. The group is active only
        ///     when this DIFFERS from <see cref="SeatAnchorRole"/>, so a palette that asks for no group leaves
        ///     both at the enum's default and nothing happens.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A GROUP, NOT A RUN. Every other role is one module seated against a wall; this one is a set whose
        ///     count comes from the size of the piece at its centre, spread over that piece's two long sides and
        ///     facing it. It has to be filled HERE rather than added at instantiation, because the placer keeps
        ///     every module's footprint in its clash budget — a chair placed afterwards would be free to land
        ///     through the placer's own furniture, which is how the basin behaved before it was seated properly.
        ///     </para>
        ///     <para>
        ///     A chair with no room behind it is DROPPED rather than forced through a wall, and a chair in a
        ///     doorway is dropped for the same reason. So a small room gets fewer chairs, which is what the room
        ///     can actually hold.
        ///     </para>
        /// </remarks>
        public RoomPropRole SeatRole;

        /// <summary>The role whose placed module the seats are arranged around, e.g. the table.</summary>
        public RoomPropRole SeatAnchorRole;

        /// <summary>
        ///     True when a seat group is actually asked for: a seat role AND a different role to arrange it
        ///     around.
        /// </summary>
        /// <remarks>
        ///     THE TWO BEING EQUAL IS HOW "NO GROUP" IS SPELLED, which is why it is tested rather than a
        ///     sentinel member being added to the enum — appending a <c>None</c> would shift every role stored
        ///     as an integer in every palette.
        /// </remarks>
        public bool HasSeatGroup => SeatRole != SeatAnchorRole;

        /// <summary>
        ///     The role a LOUNGE is made of — the seating arranged as a spread facing the focus piece.
        /// </summary>
        /// <remarks>
        ///     A SECOND KIND OF GROUP, AND DELIBERATELY NOT THE SEAT GROUP. The seat group arranges seats around
        ///     the piece they belong to, in a ring, because a dining chair belongs at the table it eats at. A
        ///     lounge is arranged the other way round: the seats are the subject, the screen is what they point
        ///     at, and they stand well clear of it rather than tucked against it. Folding the two together would
        ///     mean one arrangement with two mutually exclusive rules inside it.
        /// </remarks>
        public RoomPropRole LoungeRole;

        /// <summary>The role a lounge faces, e.g. the table the television stands on.</summary>
        public RoomPropRole LoungeFocusRole;

        /// <summary>
        ///     True when a lounge is asked for, spelled the same way as <see cref="HasSeatGroup" />: the two roles
        ///     must DIFFER, so a room that wants no lounge leaves both at the enum's default.
        /// </summary>
        public bool HasLoungeGroup => LoungeRole != LoungeFocusRole;
    }

    /// <summary>One floor-facing child a placed prop wants: a basin on a vanity, a TV on a stand.</summary>
    public readonly struct RoomPropChild
    {
        /// <summary>Name of the module whose placement this child follows.</summary>
        public readonly string ParentPrefab;

        /// <summary>Child prefab file name.</summary>
        public readonly string Prefab;

        /// <summary>Authored height above the parent's floor point.</summary>
        public readonly float Height;

        public RoomPropChild(string parentPrefab, string prefab, float height)
        {
            ParentPrefab = parentPrefab;
            Prefab = prefab;
            Height = height;
        }
    }
}
#endif
