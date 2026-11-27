// Layout geometry, constraints and role preferences for one room.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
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

        /// <summary>Floor rectangles for path checks when the room has multiple joined parts.</summary>
        public IReadOnlyList<Rect> FloorParts;

        internal IReadOnlyList<(string Kind, Rect Bounds, float Yaw)> IndustrialFixtureAreas;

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

}
#endif
