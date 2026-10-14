#if UNITY_EDITOR
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     Which KIND of bedroom a room is, and the bed that goes with it.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     A BUILDING HAS ONE MAIN BEDROOM AND THE REST ARE NOT MAIN BEDROOMS. Before this, every bedroom drew its
    ///     bed from all fifty bed prefabs at random, so a building's master bedroom was as likely to come out with
    ///     a cot or a bunk as with a double — measured across four seeds on three prefabs, a large bed appeared in
    ///     NO bedroom at all, while a cot turned up in the master. The archetype is what makes the largest bedroom
    ///     the master and the others children's rooms, which is the distinction a person reads instantly and the
    ///     random draw could not express at any seed.
    ///     </para>
    ///     <para>
    ///     THE MAIN BEDROOM IS THE LARGEST, not the first scanned. Scan order follows the hierarchy, which follows
    ///     how the building was modelled rather than which room is the master; picking by floor area gets the
    ///     right room on every shipped prefab and is stable for a given building, so the same seed always produces
    ///     the same building.
    ///     </para>
    ///     <para>
    ///     THE BED IS CHOSEN BY NAME PREFIX, because a role is all the placer knows. All fifty beds carry the
    ///     Sleeping role — a cot and a four-poster are the same role — so the only thing that separates them is
    ///     the prefab name, which is exactly what the renamed beds now spell out.
    ///     </para>
    /// </remarks>
    public static partial class RoomPropPlacementTool
    {
        /// <summary>What sort of bedroom a room is. Decides which bed it gets.</summary>
        public enum BedroomArchetype
        {
            /// <summary>The largest bedroom: a large double bed.</summary>
            Main,

            /// <summary>A child's room: a single bed.</summary>
            Kids,

            /// <summary>A nursery: a cot.</summary>
            Nursery,

            /// <summary>A shared room: bunk beds.</summary>
            Bunk,
        }

        /// <summary>Salt for the archetype draw, kept clear of every other seeded choice.</summary>
        private const int ArchetypeSalt = 5303;

        /// <summary>
        ///     Applies the bedroom rules to a room's request: which bed, which storage, and the named pieces.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     SILENT FOR ANY ROOM THAT IS NOT A BEDROOM, which is what keeps this from being a change to how rooms
        ///     in general are dressed. It used to ALSO require the palette to carry a budget and filler roles, and
        ///     that second condition was doing harm rather than guarding anything: the budget and the filler roles
        ///     were copied to the request HERE, so a palette whose room type was not a bedroom had its budget
        ///     silently discarded. Measured: a 2.9 x 9.0 m hallway came out with 4 props against its own declared
        ///     budget of 3. Both now travel with the request for every room — see `BuildRequest`.
        ///     </para>
        /// </remarks>
        private static void ApplyBedroomArchetype(
            Session session, RoomScan.RoomCandidate room, RoomPropPalette palette,
            ref RoomPlacementRequest request, int seed)
        {
            if (room.RoomName == null ||
                !room.RoomName.StartsWith("Bedroom", System.StringComparison.OrdinalIgnoreCase))
                return;

            // THE BEDSIDE PAIR IS OFFERED TO EVERY BEDROOM and needs no archetype test: the anchor is a large bed
            // by name, so a child's room given a single bed has no anchor and simply gets no pair. That is one
            // rule in one place instead of a second condition that could disagree with the first.
            request.BedsidePrefix = palette.bedsidePrefix;
            request.BedsideAnchorPrefix = palette.bedsideAnchorPrefix;

            var archetype = ArchetypeFor(session, room, seed);
            request.RolePrefixes.Add(new RoomPlacementRequest.RolePrefix(
                RoomPropRole.Sleeping, BedPrefixOf(archetype)));

            // A CHILD'S FURNITURE DOES NOT BELONG IN THE MASTER BEDROOM. The main bedroom draws its storage from
            // the same Storage role every other bedroom uses — the lowboys, tallboys and dressers — minus the
            // pieces that are a child's. Expressed as an exclusion rather than a list of what IS allowed, because
            // the folder gains props and a hard-coded allow-list would silently stop matching them.
            //
            // THE PREFIX COVERS EVERY KIDS KIND rather than naming one, so a chest added to the kids set next
            // month is excluded the moment it is named — the alternative is a rule that silently stops applying
            // to half the furniture it was written for.
            if (archetype == BedroomArchetype.Main)
            {
                request.RoleExcludes.Add(new RoomPlacementRequest.RolePrefix(
                    RoomPropRole.Storage, KidsPrefix));

                // A MAIN BEDROOM IS FURNISHED, NOT JUST BEDDED: a dresser, a tallboy and a wardrobe or armoire,
                // beside the large bed and its tables. PREFERRED rather than required, so a master bedroom with
                // no wall left for a dresser still comes out with a bed in it — a required role that cannot be
                // seated refuses the whole room, which is the wrong answer for the third cupboard.
                request.PreferredGroups.Add(new RoomPlacementRequest.PreferredGroup(
                    RoomPropRole.Storage, "Dresser"));
                request.PreferredGroups.Add(new RoomPlacementRequest.PreferredGroup(
                    RoomPropRole.Storage, "Tallboy"));

                // ONE GROUP, NOT TWO: "a wardrobe or an armoire" is a single piece of furniture required, and two
                // groups would either seat both or fail the room for want of the second.
                //
                // ACCESSORY, NOT STORAGE. The closet kinds — wardrobe, armoire, locker, linen, hutch, broom,
                // bookcase — carry the Accessory role, while the drawer kinds carry Storage. Asking for a Wardrobe
                // in the Storage role matches nothing at all and the group fails every time, silently: measured,
                // the wardrobe was missing from 10 of 16 main bedrooms with the budget full, because the filler
                // took the slot the group could never fill.
                request.PreferredGroups.Add(new RoomPlacementRequest.PreferredGroup(
                    RoomPropRole.Accessory, "Wardrobe", "Armoire"));
            }

            Debug.Log($"[PropPlacement] {room.Label} is a {archetype} bedroom — beds limited to " +
                      $"'{BedPrefixOf(archetype)}*', budget {request.PropBudget} prop(s).");
        }

        /// <summary>The name prefix marking the storage a child's room is furnished from.</summary>
        private const string KidsPrefix = "Kids_";

        /// <summary>
        ///     Which bedroom this is: the largest is the main one, and the rest draw a child's room, a nursery or
        ///     a bunk room.
        /// </summary>
        private static BedroomArchetype ArchetypeFor(Session session, RoomScan.RoomCandidate room, int seed)
        {
            var largest = LargestBedroom(session);

            // Reference identity rather than name: two bedrooms of the same size can share a name, and the main
            // bedroom must be exactly one room.
            if (ReferenceEquals(largest, room))
                return BedroomArchetype.Main;

            // A CHILD'S ROOM IS THE COMMON CASE, so the draw is weighted toward it rather than split evenly: a
            // building with two spare bedrooms should read as a family house, not as a creche.
            var draw = RoomPropPlacer.PickIndex(seed, ArchetypeSalt, 4);
            return draw switch
            {
                1 => BedroomArchetype.Nursery,
                2 => BedroomArchetype.Bunk,
                _ => BedroomArchetype.Kids,
            };
        }

        /// <summary>The bedroom with the most floor area, or null when the building has none.</summary>
        private static RoomScan.RoomCandidate LargestBedroom(Session session)
        {
            RoomScan.RoomCandidate best = null;
            var bestArea = 0f;

            if (session?.Rooms == null)
                return null;

            foreach (var candidate in session.Rooms)
            {
                if (candidate.RoomName == null ||
                    !candidate.RoomName.StartsWith("Bedroom", System.StringComparison.OrdinalIgnoreCase))
                    continue;

                var area = candidate.Interior.width * candidate.Interior.height;
                if (best != null && area <= bestArea)
                    continue;

                best = candidate;
                bestArea = area;
            }

            return best;
        }

        /// <summary>The prefab-name prefix the bed for an archetype must carry.</summary>
        private static string BedPrefixOf(BedroomArchetype archetype) => archetype switch
        {
            BedroomArchetype.Main => "Bed_Large",
            BedroomArchetype.Nursery => "Cot_",
            BedroomArchetype.Bunk => "Bed_Bunk",
            _ => "Bed_Single",
        };
    }
}
#endif
