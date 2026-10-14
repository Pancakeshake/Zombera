#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.BuildingSystem;

namespace Zombera.Editor
{
    /// <summary>
    ///     The MODULAR half of the living room: a lounge ASSEMBLED from the snap-socketed kit — an end, a run of
    ///     middle pieces, and a corner or two — instead of a loose seat placed and turned to face the screen.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     IT JOINS THE PIECES THE WAY THE PREFABS SAY TO, and that is the whole point of the sockets. Every joint
    ///     here is <c>Left</c> socket onto <c>Right</c> socket, or a return's own socket onto a corner's FRONT
    ///     socket, and both of those pairs sit on the floor plane and the back plane TOGETHER — so a run comes out
    ///     straight, level and flat to the wall without this file doing any of that arithmetic. Placing each
    ///     piece at "last pivot plus its own width along the wall" would instead accumulate the pack's own pivot
    ///     offsets, which run to 15 mm a piece and differ between any two of them.
    ///     </para>
    ///     <para>
    ///     BOTH THE SHAPE AND THE LENGTH COME FROM THE ROOM AND THE SEED. The room decides what is POSSIBLE and
    ///     the seed picks within it; a piece that will not fit ENDS ITS ARM rather than being forced, so a room
    ///     that can take a two-seat run gets one instead of a four-seat run through a wall. An arm that refuses
    ///     its very first piece abandons the shape whole, and the caller falls back to a loose spread.
    ///     </para>
    ///     <para>
    ///     NOTHING IS COMMITTED UNTIL THE WHOLE LOUNGE IS BUILT, so a shape that runs out of room leaves no
    ///     half-sofa behind for the fallback to trip over.
    ///     </para>
    /// </remarks>
    public static partial class RoomPropPlacer
    {
        /// <summary>Salt for the shape and length draw, kept off every other phase's.</summary>
        private const int ModularSalt = 6229;

        /// <summary>How many assembled shapes the seed chooses between.</summary>
        public const int ModularShapeCount = 4;

        /// <summary>
        ///     Why the last assembled shape was abandoned, or null when it was built. For diagnostics only —
        ///     nothing on the placement path reads it.
        /// </summary>
        public static string LastModularFailure { get; private set; }

        /// <summary>
        ///     Which shape was actually built, which is NOT always the one the seed drew — see
        ///     <c>AssembleModularLounge</c>. Valid whenever <see cref="LastModularFailure" /> is null.
        /// </summary>
        public static int LastModularShape { get; private set; }

        /// <summary>The free-standing shape, which is the one that needs no wall to back onto.</summary>
        private const int IslandShape = 3;

        /// <summary>
        ///     How many times a rejected lounge is re-drawn before the room gives up and takes a spread.
        /// </summary>
        /// <remarks>
        ///     SIX IS ABOUT COVERAGE RATHER THAN EFFORT. Each attempt re-rolls the shape AND its pieces AND its
        ///     length, so six draws reach every shape more often than not and can rescue one shape several times
        ///     over; an attempt costs a handful of fit tests and no allocation worth counting. It is bounded
        ///     because a room that cannot hold a lounge at all must still finish packing.
        /// </remarks>
        private const int ModularAttempts = 6;

        /// <summary>Most middle pieces in the main run, before the room is consulted.</summary>
        private const int MaxModularRunPieces = 4;

        /// <summary>Most pieces in a return arm.</summary>
        private const int MaxModularReturnPieces = 2;

        /// <summary>A lounge needs at least this many pieces to be one rather than a stray arm.</summary>
        private const int MinLoungePieces = 3;

        /// <summary>
        ///     How far the wall a modular lounge backs onto may be from the screen, in metres.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     ABOUT TWO ROOM TILES, and it is a rule about what a lounge IS rather than a clearance. A modular
        ///     run is a big, fixed, wall-hugging thing: put it against a wall the far side of an 11 m room and it
        ///     stops being furniture arranged around a screen and becomes a seat at the wrong end of a hall. Its
        ///     whole reason for being assembled rather than dropped is that it can be built to fit the wall
        ///     OPPOSITE the television — and at this range there is only ever one such wall.
        ///     </para>
        ///     <para>
        ///     BEYOND IT THE ROOM GETS A SPREAD INSTEAD, which is the right answer: a loose seat can be put at
        ///     the viewing distance in the middle of the floor, and a run cannot.
        ///     </para>
        /// </remarks>
        private const float ModularMaxReach = 3.6f;

        private const string EndLeftPrefix = "Left_End";
        private const string EndRightPrefix = "Right_End";
        private const string RunPrefix = "RunPiece";
        private const string CornerLeftPrefix = "Left_Corner";
        private const string CornerRightPrefix = "Right_Corner";
        private const string OttomanPrefix = "Ottoman";

        /// <summary>The shapes, by name, so a report can say which one a room got.</summary>
        public static string ModularShapeName(int shape)
        {
            switch (shape)
            {
                case 0: return "modular run";
                case 1: return "modular run with a chaise";
                case 2: return "modular open U";
                case 3: return "modular island";
                default: return "none";
            }
        }

        /// <summary>The pieces one assembled lounge ended up made of.</summary>
        private sealed class Lounge
        {
            public readonly List<RoomPropModule> Modules = new(6);
            public readonly List<RoomPropPlacement> Placements = new(6);
            public readonly List<string> Used = new(6);

            public int Count => Placements.Count;
        }

        /// <summary>
        ///     The lounge being built, and the lists a candidate piece has to be tested against.
        /// </summary>
        /// <remarks>
        ///     A CLASS RATHER THAN A STRUCT, because every arm of the build MUTATES it — a struct passed by value
        ///     would have each attach write to its own copy and the finished sofa would be one piece long.
        /// </remarks>
        private sealed class LoungeBuild
        {
            private readonly RoomPlacementRequest _request;
            private readonly IReadOnlyList<RoomPropModule> _catalog;
            private readonly List<RoomPropPlacement> _into;

            public readonly Lounge Lounge = new();

            public LoungeBuild(in RoomPlacementRequest request, IReadOnlyList<RoomPropModule> catalog,
                List<RoomPropPlacement> into)
            {
                _request = request;
                _catalog = catalog;
                _into = into;
            }

            public int Last => Lounge.Count - 1;

            public bool Has(int index) => index >= 0 && index < Lounge.Count;

            /// <summary>Where the build got to, and why it stopped. Reported when a shape is abandoned.</summary>
            public string Stage = "nothing tried";

            /// <summary>
            ///     The colour and range this lounge is being built from, taken from its head piece.
            /// </summary>
            /// <remarks>
            ///     SET ONCE, FROM THE FIRST PIECE, AND NEVER RE-DERIVED. Every later piece is matched against it,
            ///     so a lounge cannot drift into a second colour halfway along — which is exactly what a per-piece
            ///     choice does when the "least used" preference walks into another set.
            /// </remarks>
            public PropFamily Family;

            /// <summary>A piece of the named kind, from this lounge's family.</summary>
            public RoomPropModule Pick(IReadOnlyList<RoomPropModule> catalog, string prefix, int seeds, int salt) =>
                PickKind(catalog, prefix, seeds, salt, Lounge.Used, Family);

            /// <summary>Places a piece at a pose, keeping it only if it lands inside the room and clear.</summary>
            public bool TryPlace(in RoomPropModule module, Vector3 pivot, float yaw)
            {
                var placement = new RoomPropPlacement(
                    module.Prefab, pivot, Mathf.Repeat(yaw, 360f), _request.LoungeRole,
                    IndexOfModule(_catalog, module.Prefab), module.Guid);

                // THE REASON IS KEPT, not just the refusal. An assembled shape is abandoned whole, so without it
                // a room that draws one of the four modular shapes and places nothing says only "no shape", and
                // there is then no way to tell a measurement bug from a genuinely tight room.
                var box = FootprintOf(placement, module);
                const float slack = 0.001f;

                if (box.xMin < _request.Interior.xMin - slack || box.xMax > _request.Interior.xMax + slack ||
                    box.yMin < _request.Interior.yMin - slack || box.yMax > _request.Interior.yMax + slack)
                {
                    Stage = $"'{module.Prefab}' at ({pivot.x:F2},{pivot.z:F2}) yaw {yaw:F0} reaches " +
                            $"x[{box.xMin:F2},{box.xMax:F2}] z[{box.yMin:F2},{box.yMax:F2}] in a room " +
                            $"x[{_request.Interior.xMin:F2},{_request.Interior.xMax:F2}] " +
                            $"z[{_request.Interior.yMin:F2},{_request.Interior.yMax:F2}]";
                    return false;
                }

                // Tested against the room AND against the sofa so far: two returns off one run must not be
                // allowed to reach into each other.
                var scratch = new List<RoomPropPlacement>(_into.Count + Lounge.Count);
                scratch.AddRange(_into);
                scratch.AddRange(Lounge.Placements);

                if (!LoungeSeatFits(_request, _catalog, scratch, placement, module))
                {
                    Stage = $"'{module.Prefab}' at ({pivot.x:F2},{pivot.z:F2}) yaw {yaw:F0} clashes with " +
                            "something already in the room";
                    return false;
                }

                Lounge.Modules.Add(module);
                Lounge.Placements.Add(placement);
                Lounge.Used.Add(module.Prefab);
                return true;
            }

            /// <summary>
            ///     Mates a new piece's joint onto a named joint of a piece ALREADY in the lounge.
            /// </summary>
            /// <remarks>
            ///     THE HOST IS NAMED BY INDEX, not looked up by prefab. A lounge can hold the same middle piece
            ///     twice — <c>PickKind</c> prefers a fresh one but falls back to a repeat — and a lookup by name
            ///     would then weld the second return onto whichever copy it found last.
            /// </remarks>
            public bool TryAttach(in RoomPropModule mover, Joint moverJoint, int hostIndex, Joint hostJoint)
            {
                if (!Has(hostIndex))
                    return false;

                if (!TryJointPose(Lounge.Modules[hostIndex], Lounge.Placements[hostIndex], hostJoint,
                        out var targetPosition, out var targetRotation))
                    return false;

                if (!TryJointLocal(moverJoint, mover, out var offset, out var localRotation))
                    return false;

                PropSnapSockets.TryMate(offset, localRotation, targetPosition, targetRotation,
                    out var pivot, out var rotation);

                return TryPlace(mover, pivot, rotation.eulerAngles.y);
            }
        }

        /// <summary>
        ///     Assembles one of the modular shapes around the room's focus piece, and returns how many pieces were
        ///     placed. Zero means nothing was, and the caller must fall back.
        /// </summary>
        private static int AssembleModularLounge(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            List<RoomPropPlacement> into,
            in RoomPropPlacement focus,
            in RoomPropModule focusModule,
            int shape)
        {
            if (!HasModularKit(catalog))
                return 0;

            var forward = FacingDirection(focus.Yaw, focusModule.FrontIsNegativeZ);
            var box = FootprintOf(focus, focusModule);
            string refusal = null;

            // A DRAW IS A PREFERENCE, NOT A VERDICT, SO A REJECTED ONE IS RE-ROLLED — AND THE LAST ROLL IS ALWAYS
            // THE FREE-STANDING SHAPE. The seed picks the shape the room would LIKE; if that attempt will not
            // fit, another is drawn. Re-rolling alone only HOPES to land on the shape that needs no wall, which
            // is the one answer to "the wall opposite the screen is too far", so the final attempt is reserved
            // for it rather than left to chance.
            for (var attempt = 0; attempt < ModularAttempts; attempt++)
            {
                // EACH RETRY IS A FRESH DRAW, NOT THE NEXT SHAPE IN A CYCLE. What sinks an attempt is the
                // PIECES and the LENGTH it happened to pick as much as the shape, so a re-roll can rescue the
                // same shape: a run that could not fit four middle pieces on one draw fits two on the next.
                var seeds = Mix(request.Seed, ModularSalt + attempt * 977);
                var candidate = PickCandidate(shape, attempt, seeds);

                var build = new LoungeBuild(request, catalog, into);

                var ok = candidate == IslandShape
                    ? AssembleIsland(request, catalog, box, forward, seeds, build)
                    : AssembleOnWall(request, catalog, box, forward, seeds, candidate, build);

                if (ok && build.Lounge.Count >= MinLoungePieces)
                {
                    LastModularFailure = null;
                    LastModularShape = candidate;
                    into.AddRange(build.Lounge.Placements);
                    return build.Lounge.Count;
                }

                // THE FIRST REFUSAL IS THE ONE WORTH KEEPING, because it is the attempt the seed actually led
                // with. A report naming the last of six says nothing about why the room did not get its lounge.
                refusal ??= $"{ModularShapeName(candidate)} after {build.Lounge.Count} piece(s) — " +
                            $"{build.Stage}\n        chain: {ChainOf(build.Lounge)}";
            }

            LastModularFailure = $"all {ModularAttempts} attempt(s) refused; the first was {refusal}";
            return 0;
        }

        /// <summary>
        ///     Which shape the n-th attempt builds: the drawn one first, the FREE-STANDING one last, and a fresh
        ///     random draw in between.
        /// </summary>
        /// <remarks>
        ///     THE FREE-STANDING SHAPE IS LAST BECAUSE IT IS THE FLOOR, NOT A FAVOURITE. It needs no wall, so it
        ///     stands at the viewing distance in the middle of the floor and fits wherever a sofa fits at all —
        ///     which makes it the right thing to fall back to and the wrong thing to draw first, since a room
        ///     with a usable wall should use it. Giving it the last slot makes "the wall is too far" land on it
        ///     EVERY time rather than whenever the dice happen to.
        /// </remarks>
        private static int PickCandidate(int shape, int attempt, int seeds)
        {
            if (attempt == 0)
                return shape;

            return attempt == ModularAttempts - 1 ? IslandShape : PickIndex(seeds, 7, ModularShapeCount);
        }

        /// <summary>The pieces built so far, in the order they went down, for a failure report.</summary>
        /// <remarks>
        ///     THE CHAIN IS THE EVIDENCE. A refusal names one piece and where it landed; the chain says what it
        ///     was being joined TO, which is the half that distinguishes a wrong joint from a joint that is right
        ///     and simply has no room. Reading only the refused piece cost a whole iteration here.
        /// </remarks>
        private static string ChainOf(Lounge lounge)
        {
            var text = new System.Text.StringBuilder(256);

            for (var i = 0; i < lounge.Count; i++)
            {
                var name = lounge.Modules[i].Prefab;
                var cut = name.IndexOf('_');
                var placement = lounge.Placements[i];

                if (i > 0)
                    text.Append(" -> ");

                text.Append(cut > 0 ? name.Substring(0, cut) : name)
                    .Append('@')
                    .Append(placement.Pivot.x.ToString("F2"))
                    .Append(',')
                    .Append(placement.Pivot.z.ToString("F2"))
                    .Append('/')
                    .Append(placement.Yaw.ToString("F0"));
            }

            return text.ToString();
        }

        /// <summary>True when the catalog holds the socketed kit — without an end and a middle there is no run.</summary>
        private static bool HasModularKit(IReadOnlyList<RoomPropModule> catalog)
        {
            var hasEnd = false;
            var hasRun = false;

            for (var i = 0; i < catalog.Count; i++)
            {
                var name = catalog[i].Prefab;
                if (catalog[i].Role != RoomPropRole.Seating || string.IsNullOrEmpty(name))
                    continue;

                if (name.StartsWith(EndLeftPrefix, System.StringComparison.Ordinal))
                    hasEnd = true;
                else if (name.StartsWith(RunPrefix, System.StringComparison.Ordinal))
                    hasRun = true;
            }

            return hasEnd && hasRun;
        }

        /// <summary>Every name prefix that marks a piece of the modular kit.</summary>
        private static readonly string[] KitPrefixes =
        {
            EndLeftPrefix, EndRightPrefix, RunPrefix, CornerLeftPrefix, CornerRightPrefix, OttomanPrefix,
        };

        /// <summary>
        ///     True when a prefab is a piece OF a lounge rather than a seat in its own right.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A MODULAR PIECE IS NOT A LOOSE SEAT, and treating one as a seat is what made a spread read as a
        ///     lounge socketed together wrongly. The kit exists to be ASSEMBLED — end to end, socket to socket,
        ///     one colour and one range — so a lone <c>RunPiece</c> or <c>Left_Corner</c> set down as one of a
        ///     spread's chairs is not a smaller sofa, it is a fragment of one: it carries half a joint on each
        ///     side and an arm on one, and nothing beside it to explain either.
        ///     </para>
        ///     <para>
        ///     THE OTTOMANS ARE INCLUDED even though they have no run sockets, because "they sit against" a run
        ///     — a footstool pulled up to a sofa. Alone in the middle of a floor they read the same way: as part
        ///     of an arrangement that is not there.
        ///     </para>
        /// </remarks>
        private static bool IsModularPiece(string name)
        {
            if (string.IsNullOrEmpty(name))
                return false;

            for (var i = 0; i < KitPrefixes.Length; i++)
                if (name.StartsWith(KitPrefixes[i], System.StringComparison.Ordinal))
                    return true;

            return false;
        }

        /// <summary>The catalog with the modular kit taken out, for a phase that must build from loose seats.</summary>
        private static List<RoomPropModule> LooseSeats(IReadOnlyList<RoomPropModule> catalog)
        {
            var loose = new List<RoomPropModule>(catalog.Count);

            for (var i = 0; i < catalog.Count; i++)
                if (!IsModularPiece(catalog[i].Prefab))
                    loose.Add(catalog[i]);

            return loose;
        }

        /// <summary>Builds a wall-backed shape: a straight run, or one or two corners with returns on it.</summary>
        private static bool AssembleOnWall(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            in Rect focusBox,
            Vector3 forward,
            int seeds,
            int shape,
            LoungeBuild build)
        {
            if (!TryFindBackWall(request, forward, out var wall))
            {
                build.Stage = "no wall faces the screen";
                return false;
            }

            // TOO FAR TO BE A WALL RUN, SO IT STANDS FREE INSTEAD OF BEING ABANDONED. See ModularMaxReach: a
            // modular run belongs within about two tiles of the screen. Past that it is now placed free-standing
            // AT the cap rather than refused. Measured before this change: in the commonest room (5.8 x 5.8) the
            // wall facing the screen is 5.5 m away, so every wall-backed shape refused, and this one line was 9
            // of the 13 refusals in a 40-pack sweep — the rooms that most wanted a lounge got a spread instead.
            var reach = WallDistance(request.Interior, wall, focusBox.center);
            if (reach > ModularMaxReach)
            {
                var standing = Mathf.Min(
                    ViewingDistance(request.Interior, focusBox.center, forward), ModularMaxReach);

                return AssembleFreeStanding(request, catalog, focusBox, forward, seeds, build, standing);
            }

            // THE HEAD IS CHOSEN WITHOUT A FAMILY, because it is what SETS one: the colour and range of the first
            // piece become the lounge's, and every piece after it is matched against them.
            var head = PickKind(catalog, EndLeftPrefix, seeds, 11, build.Lounge.Used, default);
            if (!head.IsValid)
            {
                build.Stage = "no left-hand end in the palette";
                return false;
            }

            build.Family = FamilyOf(head.Prefab);

            build.Stage = "no wall has room for a run";
            if (!TryPlanRun(request, catalog, wall, head, focusBox.center, seeds,
                    out var runPieces, out var along))
                return false;

            var returnPieces = 1 + PickIndex(seeds, 202, MaxModularReturnPieces);

            build.Stage = "seating the head on the wall";
            if (!AnchorOnWall(wall, head, along, out var pivot, out var yaw) || !build.TryPlace(head, pivot, yaw))
                return false;

            // THE HEAD-END CORNER GOES ON BEFORE THE RUN, so it sits on the head's own free socket and the run
            // then grows away from it — which is what makes a U two branches off one run rather than a chain
            // that would have to be built from the far end backwards.
            var headCorner = -1;
            if (shape == 2)
            {
                build.Stage = "the head-end corner";
                headCorner = Attach(catalog, build, CornerRightPrefix, Joint.Right, 0, Joint.Left, 31);
            }

            build.Stage = "the run";
            var tail = RunArm(catalog, build, 0, runPieces, seeds, 50);
            if (shape == 0)
            {
                build.Stage = "the closing end";
                return CloseWithEnd(catalog, build, tail, seeds, 71);
            }

            build.Stage = "the far corner";
            var corner = Attach(catalog, build, CornerLeftPrefix, Joint.Left, tail, Joint.Right, 41);
            if (corner < 0)
                return false;

            build.Stage = "the chaise return";
            if (!GrowReturn(catalog, build, corner, Joint.FrontRight, Joint.Left, returnPieces, seeds, 90))
                return false;

            build.Stage = "the second return";
            if (shape == 2 && !GrowReturn(catalog, build, headCorner, Joint.FrontLeft, Joint.Right,
                    returnPieces, seeds, 120))
                return false;

            build.Stage = "the ottoman";
            TryAddOttoman(catalog, build, tail, seeds);
            build.Stage = "built";
            return true;
        }

        /// <summary>How much wall a piece of the run may use, on the axis that wall runs along.</summary>
        private static void WallExtent(in Rect interior, in WallRun run, out float min, out float max)
        {
            var alongX = RunsAlongX(run);
            min = alongX ? interior.xMin : interior.yMin;
            max = alongX ? interior.xMax : interior.yMax;
        }

        /// <summary>
        ///     Decides how many middle pieces the wall can hold and where the head goes, so that the WHOLE run
        ///     lands inside the room before a single piece of it is placed.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A RUN THAT WILL NOT FIT IS MADE SHORTER, NOT ABANDONED. Drawing the length from the room is the
        ///     point of the exercise, so a wall with 2.4 m of space gets a two-seat run rather than a four-seat
        ///     one standing in the garden.
        ///     </para>
        ///     <para>
        ///     THE ANCHOR IS CLAMPED, AND THAT IS THE FIX FOR A MEASURED DEFECT. Centring the run on the screen
        ///     is right until the table is not centred on its wall — and the packer anchors a run at the end
        ///     FARTHEST FROM THE DOORWAY, so a table against the −Z wall routinely sits at x ≈ 0. Centring a
        ///     2 m run there put the head at x −1.99 and the whole sofa outside a room whose floor starts at
        ///     x 0, which is what the first sweep reported on four of five room sizes.
        ///     </para>
        /// </remarks>
        private static bool TryPlanRun(
            in RoomPlacementRequest request, IReadOnlyList<RoomPropModule> catalog, in WallRun wall,
            in RoomPropModule head, Vector2 focusCentre, int seeds, out int runPieces, out float along)
        {
            runPieces = 1 + PickIndex(seeds, 101, MaxModularRunPieces);
            along = 0f;

            WallExtent(request.Interior, wall, out var min, out var max);
            var available = max - min;
            var typical = TypicalRun(catalog);

            while (runPieces > 0 && head.AxisFootprint + runPieces * typical + 0.82f > available)
                runPieces--;

            var length = head.AxisFootprint + runPieces * typical + 0.82f;
            if (length > available)
                return false;

            var sign = RunSign(wall, head);
            var half = head.AxisFootprint * 0.5f;
            var lo = sign > 0f ? min + half : min + length - half;
            var hi = sign > 0f ? max - length + half : max - half;
            if (lo > hi)
                return false;

            along = Mathf.Clamp(AlongOf(wall, focusCentre) - sign * length * 0.5f, lo, hi);
            return true;
        }

        /// <summary>The free-standing shape at the viewing distance — the island a seed draws directly.</summary>
        private static bool AssembleIsland(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            in Rect focusBox,
            Vector3 forward,
            int seeds,
            LoungeBuild build)
        {
            var distance = ViewingDistance(request.Interior, focusBox.center, forward);
            return AssembleFreeStanding(request, catalog, focusBox, forward, seeds, build, distance);
        }

        /// <summary>
        ///     The free-standing shape: the same run, stood clear of every wall
        ///     <paramref name="distance" /> in front of the screen.
        /// </summary>
        /// <remarks>
        ///     IT IS OFFERED ONLY WHERE IT FITS, and the fit is the ordinary one — every piece is tested against
        ///     the floor like anything else — so a room too shallow for an island places none and the caller falls
        ///     back. The distance is the same measurement the loose spread uses, so an island and a loose sofa end
        ///     up the same distance from the screen.
        ///     THE DISTANCE IS A PARAMETER because this is also the answer to "the wall is out of reach": a run
        ///     that cannot stand against a wall stands at the reach cap instead, and the two callers differ only
        ///     in how far out that is.
        /// </remarks>
        private static bool AssembleFreeStanding(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            in Rect focusBox,
            Vector3 forward,
            int seeds,
            LoungeBuild build,
            float distance)
        {
            var head = PickKind(catalog, EndLeftPrefix, seeds, 13, build.Lounge.Used, default);
            if (!head.IsValid)
            {
                build.Stage = "no left-hand end in the palette";
                return false;
            }

            build.Family = FamilyOf(head.Prefab);

            var runPieces = 1 + PickIndex(seeds, 303, MaxModularRunPieces);
            var centre = new Vector3(focusBox.center.x, 0f, focusBox.center.y) + forward * distance;
            var yaw = InwardYaw(new Vector2(forward.x, forward.z));

            // THE WHOLE RUN IS CENTRED ON THE SCREEN AND KEPT INSIDE THE ROOM, not just the head. Centring the
            // head alone let the rest of the run grow off one side of it, so a five-piece island in a 5.8 m room
            // put its own closing end through a wall — measured, which is why the free-standing fallback refused
            // in exactly the rooms it exists to rescue.
            // THE RUN GROWS TOWARD THE HEAD'S RIGHT SOCKET, so the head is set back from the run's centre by
            // whatever that socket's reach actually is — the same measurement RunSign uses, for the same reason.
            var right = Quaternion.Euler(0f, yaw, 0f) * Vector3.right;
            var typical = TypicalRun(catalog);
            var span = Mathf.Abs(right.x) > 0.5f ? request.Interior.width : request.Interior.height;

            while (runPieces > 0 && head.AxisFootprint + runPieces * typical + 0.82f > span)
                runPieces--;

            var length = head.AxisFootprint + runPieces * typical + 0.82f;
            var growth = RunGrowth(head, yaw);
            var along = centre - growth * ((length - head.AxisFootprint) * 0.5f);
            along = ClampSpanInside(along, right, length * 0.5f, request.Interior);

            build.Stage = "seating the island clear of the walls";
            if (!AnchorFree(head, along, yaw, out var pivot) || !build.TryPlace(head, pivot, yaw))
                return false;

            build.Stage = "the run";
            var tail = RunArm(catalog, build, 0, runPieces, seeds, 50);

            build.Stage = "the closing end";
            if (!CloseWithEnd(catalog, build, tail, seeds, 71))
                return false;

            build.Stage = "the ottoman";
            TryAddOttoman(catalog, build, tail, seeds);
            build.Stage = "built";
            return true;
        }

        /// <summary>
        ///     Extends the run one piece at a time from a host, stopping at the first piece that will not fit.
        /// </summary>
        /// <returns>The index of the last piece laid, which is the host for whatever comes next.</returns>
        private static int RunArm(
            IReadOnlyList<RoomPropModule> catalog, LoungeBuild build, int host, int count, int seeds, int salt)
        {
            for (var i = 0; i < count; i++)
            {
                var next = Attach(catalog, build, RunPrefix, Joint.Left, host, Joint.Right, salt + i);
                if (next < 0)
                    return host;

                host = next;
            }

            return host;
        }

        /// <summary>Closes a run with a right-hand end, which is the piece with the arm on its far side.</summary>
        private static bool CloseWithEnd(
            IReadOnlyList<RoomPropModule> catalog, LoungeBuild build, int host, int seeds, int salt) =>
            Attach(catalog, build, EndRightPrefix, Joint.Left, host, Joint.Right, salt) >= 0;

        /// <summary>
        ///     Builds one return arm outward from a corner's front socket, closed with an end.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE RETURN JOINS BY THE <b>OPPOSITE</b> HAND TO THE FRONT SOCKET IT MEETS — a corner's
        ///     <c>FrontRight</c> takes the return's <b>Left</b> socket, and its <c>FrontLeft</c> takes the
        ///     return's Right. This was implemented the same-handed way first, because a corner's front socket
        ///     and the return's matching socket face each other cleanly and the mate CLOSES to 0.001 mm — but a
        ///     closed joint is not a correct one, and the piece lands in the wrong place.
        ///     </para>
        ///     <para>
        ///     MEASURED, BOTH WAYS, IN A SCENE BUILT FOR IT. <c>Left_End -> RunPiece -> Left_Corner</c> puts the
        ///     corner at x [1.459, 2.278] with its front face at z 20.652, so a return belongs INBOARD of the
        ///     corner's east face and SOUTH of its front face. The same-handed mate put it at
        ///     x [2.274, 3.090] — outside the sofa's own end, hanging off it — and the 180-degree alternative
        ///     put it at x [1.460, 2.276], z [20.646, 21.297]: correctly inboard, but stacked ON TOP of the
        ///     corner. Only the opposite hand gives x [1.462, 2.278] with z south of 20.652.
        ///     </para>
        ///     <para>
        ///     WHICH SOCKET THE FIRST PIECE JOINS BY DECIDES THE HAND OF EVERY PIECE AFTER IT. A piece joined at
        ///     its <c>Left</c> socket grows toward its own <c>+X</c>, so the arm continues <c>Left onto
        ///     Right</c> and is capped by the RIGHT-hand end; joined at its <c>Right</c> it grows the other way,
        ///     continues <c>Right onto Left</c>, and is capped by the LEFT-hand end.
        ///     </para>
        /// </remarks>
        private static bool GrowReturn(
            IReadOnlyList<RoomPropModule> catalog, LoungeBuild build, int corner, Joint cornerJoint,
            Joint outward, int count, int seeds, int salt)
        {
            if (!build.Has(corner))
                return false;

            var free = outward == Joint.Right ? Joint.Left : Joint.Right;
            var endPrefix = outward == Joint.Right ? EndLeftPrefix : EndRightPrefix;

            var host = Attach(catalog, build, RunPrefix, outward, corner, cornerJoint, salt);
            if (host < 0)
                return count == 0;

            for (var i = 1; i < count; i++)
            {
                var next = Attach(catalog, build, RunPrefix, outward, host, free, salt + i);
                if (next < 0)
                    break;

                host = next;
            }

            // THE CAP IS A NICETY, SO ITS REFUSAL DOES NOT ABANDON THE ARM. This range's only left-hand end is a
            // 1.47 m chaise module, and a 1.47 m cap on a 0.82 m arm reaches through the wall in any room with
            // less than 2.3 m of depth in front of the sofa — measured: an eight-piece lounge discarded whole
            // because its last cosmetic piece would not fit. An uncapped chaise is a chaise.
            Attach(catalog, build, endPrefix, outward, host, free, salt + 20);
            return true;
        }

        /// <summary>Picks a piece of the named kind and mates it onto a host's joint. -1 when it did not go on.</summary>
        private static int Attach(
            IReadOnlyList<RoomPropModule> catalog, LoungeBuild build, string prefix, Joint moverJoint,
            int hostIndex, Joint hostJoint, int salt)
        {
            var mover = build.Pick(catalog, prefix, Mix(salt, ModularSalt), salt);

            return mover.IsValid && build.TryAttach(mover, moverJoint, hostIndex, hostJoint)
                ? build.Last
                : -1;
        }

        /// <summary>
        ///     Puts one ottoman in front of the run, which is what the kit's five backless pieces are for.
        /// </summary>
        /// <remarks>
        ///     IT IS OPTIONAL BY CONSTRUCTION, and it is added LAST, so its refusal can never shorten the sofa. An
        ///     ottoman is pulled up in front of a run rather than joined into it, which is also why the authoring
        ///     tool deliberately gave the ottomans no run sockets at all.
        /// </remarks>
        private static void TryAddOttoman(
            IReadOnlyList<RoomPropModule> catalog, LoungeBuild build, int hostIndex, int seeds)
        {
            if (!build.Has(hostIndex))
                return;

            var ottoman = build.Pick(catalog, OttomanPrefix, seeds, 61);
            if (!ottoman.IsValid)
                return;

            var host = build.Lounge.Modules[hostIndex];
            var placement = build.Lounge.Placements[hostIndex];
            var box = FootprintOf(placement, host);
            var front = FacingDirection(placement.Yaw, host.FrontIsNegativeZ);
            var centre = new Vector3(box.center.x, 0f, box.center.y) +
                         front * (host.Protrusion * 0.5f + ottoman.Protrusion * 0.5f + 0.30f);

            if (AnchorFree(ottoman, centre, placement.Yaw, out var pivot))
                build.TryPlace(ottoman, pivot, placement.Yaw);
        }
    }
}
#endif
