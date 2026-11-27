using System;
using System.Collections.Generic;

namespace Zombera.World.Population
{
    /// <summary>One actual person as seen by the greeting tick. HomeId/WorkId are the display house ids.</summary>
    public struct NpcGreetingPerson
    {
        public int PersonId;
        public string HomeId;
        public string WorkId;

        // Exact store venue identity: the current place's house-list index + 1, or 0 when the caller has
        // only the id string. When both sides carry it, the numeric key is authoritative.
        public int StoreHouseKey;

        public NpcAgendaPlace Place; // Home or Work; None is skipped
        public float PositionX;
        public float PositionY;
        public float PositionZ;
        public bool HasObservedPosition;
        public bool IsActive;  // false for sheltering/infected/dead/fled
        public bool IsPanicked; // supplied by the threat owner; this tick never decides panic
    }

    /// <summary>Tuning for one greeting tick. All costs are bounded by MaxPairsConsidered and MaxGreetingsPerTick.</summary>
    public sealed class NpcGreetingPolicy
    {
        /// <summary>Pairs at or below this XZ distance may greet; the test is inclusive.</summary>
        public float RadiusMeters = 4f;

        /// <summary>Maximum vertical separation for two people to count as on the same floor.</summary>
        public float FloorToleranceMeters = 1f;

        /// <summary>Minimum seconds between greetings for the same ordered pair. Equal to the interval is allowed.</summary>
        public double PairCooldownSeconds = 3600.0;

        /// <summary>Hard cap on greeting events emitted by one tick.</summary>
        public int MaxGreetingsPerTick = 4;

        /// <summary>Hard cap on pair checks per tick, including pairs rejected by place or distance.</summary>
        public int MaxPairsConsidered = 2048;

        /// <summary>Hard cap on remembered pair cooldowns; oldest pairs are evicted first.</summary>
        public int MaxTrackedPairs = 1024;
    }

    /// <summary>One emitted greeting. PersonA is always the lower PersonId.</summary>
    public struct NpcGreetingEvent
    {
        public double Time;
        public int PersonA;
        public int PersonB;
        public string HouseId;
        public NpcAgendaPlace Place;
        public float DistanceMeters;
    }

    /// <summary>Persistent pair cooldowns plus reusable ordering scratch. Reset on a new world/session.</summary>
    public sealed class NpcGreetingState
    {
        internal readonly Dictionary<long, double> LastGreetAt = new();
        internal readonly Queue<long> TrackedOrder = new();
        internal int[] Order = new int[64];
        internal readonly PersonIdComparer Comparer = new();

        public int TrackedPairs => LastGreetAt.Count;
        public int LastSamePlacePairs { get; private set; }
        public int LastInRangePairs { get; private set; }
        public int LastDifferentFloorPairs { get; private set; }
        public int LastCooldownSuppressed { get; private set; }
        public int LastLimitSuppressed { get; private set; }

        internal bool IsCoolingDown(long key, double now, double cooldown)
        {
            return LastGreetAt.TryGetValue(key, out var last) && now - last < cooldown;
        }

        internal void Record(long key, double now, int maxTracked)
        {
            if (LastGreetAt.ContainsKey(key))
            {
                LastGreetAt[key] = now;
                return;
            }

            LastGreetAt[key] = now;
            TrackedOrder.Enqueue(key);
            maxTracked = Math.Max(1, maxTracked);
            while (TrackedOrder.Count > maxTracked)
            {
                var oldest = TrackedOrder.Dequeue();
                LastGreetAt.Remove(oldest);
            }
        }

        internal void BeginTick()
        {
            LastSamePlacePairs = 0;
            LastInRangePairs = 0;
            LastDifferentFloorPairs = 0;
            LastCooldownSuppressed = 0;
            LastLimitSuppressed = 0;
        }

        internal void SamePlace()
        {
            LastSamePlacePairs++;
        }

        internal void InRange()
        {
            LastInRangePairs++;
        }

        internal void DifferentFloor()
        {
            LastDifferentFloorPairs++;
        }

        internal void CooldownSuppressed()
        {
            LastCooldownSuppressed++;
        }

        internal void LimitSuppressed()
        {
            LastLimitSuppressed++;
        }

        internal void TrimTo(int maxTracked)
        {
            maxTracked = Math.Max(1, maxTracked);
            while (TrackedOrder.Count > maxTracked)
            {
                var oldest = TrackedOrder.Dequeue();
                LastGreetAt.Remove(oldest);
            }
        }

        public void Reset()
        {
            LastGreetAt.Clear();
            TrackedOrder.Clear();
            BeginTick();
        }

        internal sealed class PersonIdComparer : IComparer<int>
        {
            public IReadOnlyList<NpcGreetingPerson> People;

            public int Compare(int x, int y)
            {
                var byId = People[x].PersonId.CompareTo(People[y].PersonId);
                return byId != 0 ? byId : x.CompareTo(y);
            }
        }
    }

    /// <summary>
    ///     One bounded, deterministic greeting tick over actual co-located people. Ordering is by PersonId, so
    ///     shuffled input produces the same events. A shared workplace is only a location key: the two people
    ///     must also be within <see cref="NpcGreetingPolicy.RadiusMeters" /> and have observed positions.
    /// </summary>
    public static class NpcGreetingTick
    {
        public static int Run(IReadOnlyList<NpcGreetingPerson> people, NpcGreetingState state,
            NpcGreetingPolicy policy, double now, List<NpcGreetingEvent> events)
        {
            if (people == null) throw new ArgumentNullException(nameof(people));
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (policy == null) throw new ArgumentNullException(nameof(policy));
            if (events == null) throw new ArgumentNullException(nameof(events));

            events.Clear();
            state.BeginTick();
            state.TrimTo(policy.MaxTrackedPairs);

            var count = OrderEligiblePeople(people, state);
            return CollectGreetings(people, state, policy, now, events, count);
        }

        private static int OrderEligiblePeople(IReadOnlyList<NpcGreetingPerson> people, NpcGreetingState state)
        {
            var count = 0;
            for (var i = 0; i < people.Count; i++)
            {
                var person = people[i];
                if (!person.IsActive || person.IsPanicked || !person.HasObservedPosition) continue;
                if (person.PersonId < 0) continue;
                if (person.Place != NpcAgendaPlace.Home && person.Place != NpcAgendaPlace.Work) continue;
                var houseId = person.Place == NpcAgendaPlace.Home ? person.HomeId : person.WorkId;
                if (string.IsNullOrEmpty(houseId)) continue;
                if (!IsFinite(person.PositionX) || !IsFinite(person.PositionZ)) continue;
                if (count == state.Order.Length)
                    Array.Resize(ref state.Order, Math.Max(64, state.Order.Length * 2));
                state.Order[count++] = i;
            }

            state.Comparer.People = people;
            Array.Sort(state.Order, 0, count, state.Comparer);
            state.Comparer.People = null;
            return count;
        }

        private static int CollectGreetings(IReadOnlyList<NpcGreetingPerson> people, NpcGreetingState state,
            NpcGreetingPolicy policy, double now, List<NpcGreetingEvent> events, int count)
        {
            var radius = policy.RadiusMeters;
            if (float.IsNaN(radius) || radius < 0f) radius = 0f;
            var radiusSquared = radius * radius;
            var cooldown = policy.PairCooldownSeconds;
            if (double.IsNaN(cooldown) || cooldown < 0.0) cooldown = 0.0;
            var floorTolerance = policy.FloorToleranceMeters;
            if (float.IsNaN(floorTolerance) || floorTolerance < 0f) floorTolerance = 0f;
            var maxPairs = Math.Max(0, policy.MaxPairsConsidered);
            var maxGreetings = Math.Max(0, policy.MaxGreetingsPerTick);
            var considered = 0;

            for (var i = 0; i < count; i++)
            {
                var a = people[state.Order[i]];
                var aHouse = a.Place == NpcAgendaPlace.Home ? a.HomeId : a.WorkId;
                for (var j = i + 1; j < count; j++)
                {
                    if (considered >= maxPairs)
                    {
                        state.LimitSuppressed();
                        return events.Count;
                    }

                    considered++;
                    var b = people[state.Order[j]];
                    if (!TryMatch(a, b, state, radiusSquared, floorTolerance,
                            out var distanceSquared)) continue;

                    var key = PairKey(a.PersonId, b.PersonId);
                    if (IsCoolingDown(state, key, now, cooldown)) continue;

                    if (events.Count >= maxGreetings)
                    {
                        state.LimitSuppressed();
                        return events.Count;
                    }

                    state.Record(key, now, policy.MaxTrackedPairs);
                    events.Add(new NpcGreetingEvent
                    {
                        Time = now,
                        PersonA = a.PersonId,
                        PersonB = b.PersonId,
                        HouseId = aHouse,
                        Place = a.Place,
                        DistanceMeters = (float)Math.Sqrt(distanceSquared)
                    });
                }
            }

            return events.Count;
        }

        private static bool TryMatch(in NpcGreetingPerson a, in NpcGreetingPerson b,
            NpcGreetingState state, float radiusSquared, float floorTolerance, out float distanceSquared)
        {
            distanceSquared = 0f;
            if (a.PersonId == b.PersonId || a.Place != b.Place) return false;
            if (!SameHouse(a, b)) return false;
            state.SamePlace();

            if (!NpcGreetingPresentation.SameFloor(a.PositionY, b.PositionY, floorTolerance))
            {
                state.DifferentFloor();
                return false;
            }

            var dx = a.PositionX - b.PositionX;
            var dz = a.PositionZ - b.PositionZ;
            distanceSquared = dx * dx + dz * dz;
            if (distanceSquared > radiusSquared) return false;
            state.InRange();
            return true;
        }

        private static bool SameHouse(in NpcGreetingPerson a, in NpcGreetingPerson b)
        {
            if (a.StoreHouseKey > 0 && b.StoreHouseKey > 0) return a.StoreHouseKey == b.StoreHouseKey;

            var aId = a.Place == NpcAgendaPlace.Home ? a.HomeId : a.WorkId;
            var bId = b.Place == NpcAgendaPlace.Home ? b.HomeId : b.WorkId;
            return string.Equals(aId, bId, StringComparison.Ordinal);
        }

        private static bool IsCoolingDown(NpcGreetingState state, long key, double now, double cooldown)
        {
            if (!state.IsCoolingDown(key, now, cooldown)) return false;
            state.CooldownSuppressed();
            return true;
        }

        private static long PairKey(int first, int second)
        {
            return ((long)(uint)first << 32) | (uint)second;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
