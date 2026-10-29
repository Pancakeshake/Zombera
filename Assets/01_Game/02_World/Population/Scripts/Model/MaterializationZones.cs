using System;
using System.Collections.Generic;

namespace Zombera.World.Population
{
    /// <summary>
    ///     T0/T1/T2 materialisation rings around the player. Cells enter at 90 m (T2) or the 90-160 m
    ///     vision wedge (T1), and leave at 120 m, which is the crowd system's despawn distance. Only the
    ///     nearest records in an eligible cell are promoted, through a small token bucket.
    /// </summary>
    public sealed class MaterializationZones
    {
        public const float ZoneRadiusMeters = 90f;
        public const float ZoneExitRadiusMeters = 120f;
        public const float VisionRadiusMeters = 160f;
        public const float VisionHalfAngleDegrees = 45f;
        public const int T2CivilianCap = 40;
        public const int T2ZombieCap = 64;
        public const int T1Cap = 300;
        public const int T2SpawnsPerUpdate = 2;
        public const int T1PromotionsPerUpdate = 8;

        private const float CosHalfAngle = 0.70710678f;

        public readonly PopulationStore Store;
        public readonly DensityField Field;
        public readonly byte[] Tier;

        public int T2CivilianCount;
        public int T2ZombieCount;
        public int T1Count;
        public long T2SpawnsTotal;
        public long T1PromotionsTotal;
        public long DemotionsTotal;
        public int LastSpawnsT2;
        public int LastPromotionsT1;
        public int LastDemotionsT2;
        public int LastDemotionsT1;
        public int MaxT2Civilians;
        public int MaxT2Zombies;
        public int MaxT1;
        public int MaxSpawnsT2PerUpdate;
        public int MaxPromotionsT1PerUpdate;
        public long OutOfZoneViolations;
        public long Checks;
        public int UpdateCount;

        private readonly int[] _t2Civilians = new int[T2CivilianCap];
        private readonly int[] _t2Zombies = new int[T2ZombieCap];
        private readonly int[] _t1 = new int[T1Cap];
        private readonly byte[] _materializedTier;
        private readonly List<Candidate> _candidates = new();
        private readonly CandidateComparer _comparer = new();

        private float _t2Tokens;
        private float _t1Tokens;

        private struct Candidate
        {
            public int Person;
            public float DistanceSquared;
        }

        private sealed class CandidateComparer : IComparer<Candidate>
        {
            public int Compare(Candidate a, Candidate b)
            {
                return a.DistanceSquared.CompareTo(b.DistanceSquared);
            }
        }

        public MaterializationZones(PopulationStore store, DensityField field)
        {
            Store = store;
            Field = field;
            Tier = new byte[Math.Max(1, field.CellCount)];
            _materializedTier = new byte[store.PersonCount];
        }

        public int MaterializedCount => T1Count + T2CivilianCount + T2ZombieCount;

        public int TierAt(int cell)
        {
            if (cell < 0 || cell >= Tier.Length) return 0;
            return Tier[cell];
        }

        public void Update(double time, float playerX, float playerZ, float facingX, float facingZ)
        {
            if (UpdateCount > 0)
            {
                _t2Tokens = Math.Min(T2SpawnsPerUpdate, _t2Tokens + T2SpawnsPerUpdate);
                _t1Tokens = Math.Min(T1PromotionsPerUpdate, _t1Tokens + T1PromotionsPerUpdate);
            }
            else
            {
                _t2Tokens = T2SpawnsPerUpdate;
                _t1Tokens = T1PromotionsPerUpdate;
            }

            AssignTiers(playerX, playerZ, facingX, facingZ);
            BuildCandidates(playerX, playerZ);
            _candidates.Sort(_comparer);

            LastDemotionsT2 = 0;
            LastDemotionsT1 = 0;
            DemoteInvalid();
            LastSpawnsT2 = 0;
            LastPromotionsT1 = 0;
            PromoteT2();
            PromoteT1();

            UpdateCount++;
            RecordAndCheck();
        }

        private void AssignTiers(float playerX, float playerZ, float facingX, float facingZ)
        {
            var inner = ZoneRadiusMeters * ZoneRadiusMeters;
            var outer = ZoneExitRadiusMeters * ZoneExitRadiusMeters;
            var vision = VisionRadiusMeters * VisionRadiusMeters;
            var facingLength = (float)Math.Sqrt(facingX * facingX + facingZ * facingZ);
            var hasFacing = facingLength > 0.0001f;
            if (hasFacing)
            {
                facingX /= facingLength;
                facingZ /= facingLength;
            }

            for (var cell = 0; cell < Field.CellCount; cell++)
            {
                var dx = Field.CellCenterX(cell) - playerX;
                var dz = Field.CellCenterZ(cell) - playerZ;
                var distanceSquared = dx * dx + dz * dz;

                var visible = false;
                if (hasFacing && distanceSquared <= vision)
                {
                    var length = (float)Math.Sqrt(distanceSquared);
                    if (length <= 0.001f) visible = true;
                    else visible = (dx * facingX + dz * facingZ) / length >= CosHalfAngle;
                }

                var previous = Tier[cell];
                int tier;
                if (distanceSquared <= inner) tier = 2;
                else if (previous == 2 && distanceSquared <= outer) tier = 2;
                else if (visible) tier = 1;
                else tier = 0;

                Tier[cell] = (byte)tier;
            }
        }

        private void BuildCandidates(float playerX, float playerZ)
        {
            _candidates.Clear();
            for (var cell = 0; cell < Tier.Length; cell++)
            {
                if (Tier[cell] == 0) continue;
                var people = Store.PeopleByCell[cell];
                for (var i = 0; i < people.Length; i++)
                {
                    var person = people[i];
                    var state = Store.State[person];
                    if (state == (int)PersonState.Dead || state == (int)PersonState.Fled) continue;
                    var dx = Store.X[person] - playerX;
                    var dz = Store.Z[person] - playerZ;
                    _candidates.Add(new Candidate { Person = person, DistanceSquared = dx * dx + dz * dz });
                }
            }
        }

        private void DemoteInvalid()
        {
            for (var i = T2CivilianCount - 1; i >= 0; i--)
            {
                if (IsValidT2Civilian(_t2Civilians[i])) continue;
                RemoveCivilianAt(i);
            }

            for (var i = T2ZombieCount - 1; i >= 0; i--)
            {
                if (IsValidT2Zombie(_t2Zombies[i])) continue;
                RemoveZombieAt(i);
            }

            for (var i = T1Count - 1; i >= 0; i--)
            {
                if (IsValidT1(_t1[i])) continue;
                RemoveProxyAt(i);
            }
        }

        private bool IsValidT2Civilian(int person)
        {
            return _materializedTier[person] == 2
                   && Tier[Store.CellId[person]] == 2
                   && PopulationStates.IsCivilian(Store.State[person]);
        }

        private bool IsValidT2Zombie(int person)
        {
            return _materializedTier[person] == 2
                   && Tier[Store.CellId[person]] == 2
                   && Store.State[person] == (int)PersonState.Turned;
        }

        private bool IsValidT1(int person)
        {
            return _materializedTier[person] == 1
                   && Tier[Store.CellId[person]] == 1
                   && Store.State[person] != (int)PersonState.Dead
                   && Store.State[person] != (int)PersonState.Fled;
        }

        private void PromoteT2()
        {
            if (_t2Tokens < 1f) return;
            for (var i = 0; i < _candidates.Count && _t2Tokens >= 1f; i++)
            {
                var person = _candidates[i].Person;
                if (_materializedTier[person] != 0) continue;
                if (Tier[Store.CellId[person]] != 2) continue;
                var state = Store.State[person];
                if (PopulationStates.IsCivilian(state))
                {
                    if (T2CivilianCount >= T2CivilianCap) continue;
                    _t2Civilians[T2CivilianCount++] = person;
                }
                else if (state == (int)PersonState.Turned)
                {
                    if (T2ZombieCount >= T2ZombieCap) continue;
                    _t2Zombies[T2ZombieCount++] = person;
                }
                else
                {
                    continue;
                }

                _materializedTier[person] = 2;
                _t2Tokens -= 1f;
                LastSpawnsT2++;
                T2SpawnsTotal++;
            }
        }

        private void PromoteT1()
        {
            if (_t1Tokens < 1f) return;
            for (var i = 0; i < _candidates.Count && _t1Tokens >= 1f; i++)
            {
                var person = _candidates[i].Person;
                if (_materializedTier[person] != 0) continue;
                if (Tier[Store.CellId[person]] != 1) continue;
                if (T1Count >= T1Cap) break;
                _t1[T1Count++] = person;
                _materializedTier[person] = 1;
                _t1Tokens -= 1f;
                LastPromotionsT1++;
                T1PromotionsTotal++;
            }
        }

        private void RemoveCivilianAt(int index)
        {
            var removed = _t2Civilians[index];
            var last = --T2CivilianCount;
            if (index != last) _t2Civilians[index] = _t2Civilians[last];
            _materializedTier[removed] = 0;
            LastDemotionsT2++;
            DemotionsTotal++;
        }

        private void RemoveZombieAt(int index)
        {
            var removed = _t2Zombies[index];
            var last = --T2ZombieCount;
            if (index != last) _t2Zombies[index] = _t2Zombies[last];
            _materializedTier[removed] = 0;
            LastDemotionsT2++;
            DemotionsTotal++;
        }

        private void RemoveProxyAt(int index)
        {
            var removed = _t1[index];
            var last = --T1Count;
            if (index != last) _t1[index] = _t1[last];
            _materializedTier[removed] = 0;
            LastDemotionsT1++;
            DemotionsTotal++;
        }

        private void RecordAndCheck()
        {
            if (T2CivilianCount > MaxT2Civilians) MaxT2Civilians = T2CivilianCount;
            if (T2ZombieCount > MaxT2Zombies) MaxT2Zombies = T2ZombieCount;
            if (T1Count > MaxT1) MaxT1 = T1Count;
            if (LastSpawnsT2 > MaxSpawnsT2PerUpdate) MaxSpawnsT2PerUpdate = LastSpawnsT2;
            if (LastPromotionsT1 > MaxPromotionsT1PerUpdate) MaxPromotionsT1PerUpdate = LastPromotionsT1;

            Checks += T2CivilianCount + T2ZombieCount + T1Count;
            for (var i = 0; i < T2CivilianCount; i++)
                if (Tier[Store.CellId[_t2Civilians[i]]] != 2) OutOfZoneViolations++;
            for (var i = 0; i < T2ZombieCount; i++)
                if (Tier[Store.CellId[_t2Zombies[i]]] != 2) OutOfZoneViolations++;
            for (var i = 0; i < T1Count; i++)
                if (Tier[Store.CellId[_t1[i]]] != 1) OutOfZoneViolations++;
        }

        public ZoneSnapshot Capture(double time, float playerX, float playerZ, float facingX, float facingZ)
        {
            var snapshot = new ZoneSnapshot
            {
                Time = time,
                PlayerX = playerX,
                PlayerZ = playerZ,
                FacingX = facingX,
                FacingZ = facingZ,
                Field = Field,
                Tiers = (byte[])Tier.Clone(),
                Civilians = Copy(_t2Civilians, T2CivilianCount),
                Zombies = Copy(_t2Zombies, T2ZombieCount),
                Proxies = Copy(_t1, T1Count),
                X = new float[T2CivilianCount + T2ZombieCount + T1Count],
                Z = new float[T2CivilianCount + T2ZombieCount + T1Count],
                States = new int[T2CivilianCount + T2ZombieCount + T1Count]
            };

            var cursor = 0;
            cursor = CopyPositions(snapshot, _t2Civilians, T2CivilianCount, cursor);
            cursor = CopyPositions(snapshot, _t2Zombies, T2ZombieCount, cursor);
            CopyPositions(snapshot, _t1, T1Count, cursor);
            return snapshot;
        }

        private int CopyPositions(ZoneSnapshot snapshot, int[] people, int count, int cursor)
        {
            for (var i = 0; i < count; i++)
            {
                var person = people[i];
                snapshot.X[cursor] = Store.X[person];
                snapshot.Z[cursor] = Store.Z[person];
                snapshot.States[cursor] = Store.State[person];
                cursor++;
            }

            return cursor;
        }

        private static int[] Copy(int[] source, int count)
        {
            var result = new int[count];
            Array.Copy(source, result, count);
            return result;
        }
    }

    public sealed class ZoneSnapshot
    {
        public double Time;
        public float PlayerX;
        public float PlayerZ;
        public float FacingX;
        public float FacingZ;
        public DensityField Field;
        public byte[] Tiers;
        public int[] Civilians;
        public int[] Zombies;
        public int[] Proxies;
        public float[] X;
        public float[] Z;
        public int[] States;
    }
}
