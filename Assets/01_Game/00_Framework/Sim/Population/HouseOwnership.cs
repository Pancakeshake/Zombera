// HouseOwnership.cs
// Scope: what happens to the NPC family of a house that becomes owned by the player or a faction. An owned
// house must hold no NPC household, whether ownership was known at generation time (PopulationGenerator
// skips it) or arrived later (this eviction, driven by the house layer's OwnerChanged event).
//
// RULE (one rule, deterministic): rehome first, then Fled. Every exposed-alive member (Alive or Sheltering)
// of a household in the owned house moves to the free residential house with the lowest index in the same city
// that neither is owned nor already holds a household. When no such house exists those members become Fled.
// Members in any other state (infected, collapsed, turned, dead) keep their state and simply leave the house
// record (HomeHouseId = none). A household with no exposed member actually homed here is dissolved instead of
// taking a free home. HouseholdCell is the members' physical density cell, not the destination house's cell,
// so a rehome keeps it. Nobody is deleted, so the state sum still equals the generated total.
//
// Unity-free on purpose: popsim2d and the EditMode tests link this file unchanged.

using System;
using System.Collections.Generic;

namespace Zombera.World.Population
{
    /// <summary>What one ownership change did to the records of the house. Counts are persons unless stated.</summary>
    public struct OwnershipEviction
    {
        /// <summary>Index into the city's house list.</summary>
        public int HouseId;

        public bool OwnedByPlayer;

        /// <summary>False when the house id was outside the list; nothing was touched.</summary>
        public bool Applied;

        /// <summary>Households that were homed in this house when it became owned.</summary>
        public int HouseholdsEvicted;

        /// <summary>Households that found a free residential house (zero when the living members fled).</summary>
        public int HouseholdsRehomed;

        /// <summary>Members whose HomeHouseId pointed at this house before the change.</summary>
        public int MembersEvicted;

        public int MembersRehomed;
        public int MembersFled;

        /// <summary>Infected / collapsed / turned / dead members that kept their state and moved out.</summary>
        public int MembersStateKept;

        /// <summary>Persons still homed in this house afterwards; must be zero for an owned house.</summary>
        public int MembersRemaining;

        /// <summary>
        ///     Records of ANY state (including street records of other households) moved out of this house's
        ///     footprint + <see cref="OwnedHouseExclusion.OwnedHouseExclusionMarginMeters" /> when it became owned.
        /// </summary>
        public OwnedHouseClampResult Exclusion;

        /// <summary>Total records before and after; both equal <see cref="PopulationStore.PersonCount" />.</summary>
        public int PersonsBefore;
        public int PersonsAfter;

        /// <summary>Every evicted member is accounted for as rehomed, fled or state-kept.</summary>
        public bool Conserved => MembersEvicted == MembersRehomed + MembersFled + MembersStateKept
                                 && PersonsBefore == PersonsAfter;
    }

    public static class HouseOwnership
    {
        /// <summary>HomeHouseId / HouseholdHouseId value for a person or household with no house.</summary>
        public const int NoHouse = -1;

        /// <summary>
        ///     Applies <paramref name="ownedByPlayer" /> to one house and evicts its NPC family when it becomes
        ///     owned. Un-owning never re-creates a family: the initial seed is the only source of households.
        /// </summary>
        public static OwnershipEviction Apply(PopulationStore store, IList<HouseRecord> houses, int houseId,
            bool ownedByPlayer)
        {
            var result = new OwnershipEviction
            {
                HouseId = houseId,
                OwnedByPlayer = ownedByPlayer,
                PersonsBefore = store != null ? store.PersonCount : 0,
                PersonsAfter = store != null ? store.PersonCount : 0
            };
            if (store == null || houses == null || houseId < 0 || houseId >= houses.Count) return result;

            var record = houses[houseId];
            if (record.OwnedByPlayer != ownedByPlayer)
            {
                record.OwnedByPlayer = ownedByPlayer;
                houses[houseId] = record;
            }

            result.Applied = true;
            if (!ownedByPlayer) return result;

            var occupied = OccupiedHouses(store, houses.Count);
            for (var household = 0; household < store.HouseholdCount; household++)
            {
                if (store.HouseholdHouseId[household] != houseId) continue;
                result.HouseholdsEvicted++;
                EvictHousehold(store, houses, houseId, household, occupied, ref result);
            }

            result.MembersRemaining = CountHomedAt(store, houseId);
            // No population record may stay inside the player/faction home: the live spawner refuses every
            // spawn there for the whole session, so a refused zombie could otherwise retry a position forever.
            result.Exclusion = OwnedHouseExclusion.Apply(store, houses, houseId);
            result.PersonsAfter = store.PersonCount;
            return result;
        }

        /// <summary>Moves one household out of the owned house, or marks its exposed members Fled.</summary>
        private static void EvictHousehold(PopulationStore store, IList<HouseRecord> houses, int houseId,
            int household, bool[] occupied, ref OwnershipEviction result)
        {
            store.Barricaded[household] = false;
            // Empty/terminal households have nobody to move: dissolving them keeps a free home for a living family.
            var destination = HasExposedMemberAt(store, household, houseId)
                ? FindFreeResidentialHouse(houses, occupied, houseId)
                : NoHouse;
            var start = store.MemberStart[household];
            var count = store.MemberCount[household];
            for (var m = 0; m < count; m++)
            {
                var person = start + m;
                if (store.HomeHouseId[person] != houseId) continue;
                result.MembersEvicted++;
                if (PopulationStates.IsExposed(store.State[person]))
                {
                    if (destination >= 0)
                    {
                        // A rehomed family is no longer sealed behind the barricade: leave Sheltering with the house.
                        if (store.State[person] == (int)PersonState.Sheltering)
                            store.State[person] = (int)PersonState.Alive;
                        store.HomeHouseId[person] = destination;
                        result.MembersRehomed++;
                    }
                    else
                    {
                        store.State[person] = (int)PersonState.Fled;
                        store.HomeHouseId[person] = NoHouse;
                        result.MembersFled++;
                    }
                }
                else
                {
                    store.HomeHouseId[person] = NoHouse;
                    result.MembersStateKept++;
                }
            }

            if (destination >= 0)
            {
                store.HouseholdHouseId[household] = destination;
                occupied[destination] = true;
                result.HouseholdsRehomed++;
            }
            else
            {
                store.HouseholdHouseId[household] = NoHouse;
                store.HouseholdCell[household] = NoHouse;
            }

            store.RefreshHouseholdState(household);
        }

        /// <summary>True when an exposed member is actually homed in this house, so a rehome has somebody to move.</summary>
        private static bool HasExposedMemberAt(PopulationStore store, int household, int houseId)
        {
            var start = store.MemberStart[household];
            var count = store.MemberCount[household];
            for (var m = 0; m < count; m++)
            {
                var person = start + m;
                if (store.HomeHouseId[person] == houseId && PopulationStates.IsExposed(store.State[person]))
                    return true;
            }

            return false;
        }

        /// <summary>Lowest-index residential house that is unowned and holds no household.</summary>
        private static int FindFreeResidentialHouse(IList<HouseRecord> houses, bool[] occupied, int excluded)
        {
            for (var i = 0; i < houses.Count; i++)
            {
                if (i == excluded || occupied[i]) continue;
                var house = houses[i];
                if (house.Residential && !house.OwnedByPlayer) return i;
            }

            return NoHouse;
        }

        private static bool[] OccupiedHouses(PopulationStore store, int houseCount)
        {
            var occupied = new bool[Math.Max(0, houseCount)];
            for (var household = 0; household < store.HouseholdCount; household++)
            {
                var house = store.HouseholdHouseId[household];
                if (house >= 0 && house < occupied.Length) occupied[house] = true;
            }

            return occupied;
        }

        private static int CountHomedAt(PopulationStore store, int houseId)
        {
            var count = 0;
            for (var person = 0; person < store.PersonCount; person++)
                if (store.HomeHouseId[person] == houseId) count++;
            return count;
        }
    }
}
