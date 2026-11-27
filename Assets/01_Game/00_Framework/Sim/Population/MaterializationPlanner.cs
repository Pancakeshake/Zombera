using System;
using System.Collections.Generic;

namespace Zombera.World.Population
{
    /// <summary>
    ///     The materialisation state machine behind both hosting paths. It turns a zone tier grid into a
    ///     bounded command list per step: SpawnCrowd/SpawnZombie/SpawnDormant entries, CancelCrowd for a request
    ///     that timed out, Despawn* for a live body that stopped qualifying, and AddProxy/RemoveProxy for T1.
    ///     A person is Data → Requested → Live → (Despawning) → Data and can never enter Requested/Live twice.
    ///     A refusal or cancellation returns it to Data with a 2 s back-off that doubles to 16 s.
    /// </summary>
    public sealed partial class MaterializationPlanner
    {
        public const float SpawnRequestTimeoutSeconds = 20f;
        public const float BaseBackoffSeconds = 2f;
        public const float MaxBackoffSeconds = 16f;
        private const int CommandCapacity = 768;

        private readonly PopulationStore _store;
        private readonly IPopulationBodyCatalog _bodies;
        private readonly int _seed;
        private byte[] _state;
        private byte[] _tier;
        private bool[] _zombie;
        private bool[] _dormantRequested;
        private float[] _requestedAt;
        private float[] _backoffUntil;
        private byte[] _failures;
        private int[] _bodyIndex;
        private readonly int[] _t1People;
        private readonly List<Candidate> _candidates = new();
        private readonly CandidateComparer _comparer = new();
        private readonly MaterializationCommand[] _commands = new MaterializationCommand[CommandCapacity];

        private int _commandCount;
        private int _spawnBudget;
        private int _proxyBudget;
        private int _dormantBudget;
        private int _t2Civilians;
        private int _t2Zombies;
        private int _t1Proxies;
        private int _requestedCivilians;
        private int _requestedZombies;

        private struct Candidate
        {
            public int Person;
            public float DistanceSquared;
            public byte Tier;
        }

        private sealed class CandidateComparer : IComparer<Candidate>
        {
            public int Compare(Candidate a, Candidate b)
            {
                return a.DistanceSquared.CompareTo(b.DistanceSquared);
            }
        }

        public MaterializationPlanner(PopulationStore store, IPopulationBodyCatalog bodies, int seed)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _bodies = bodies;
            _seed = seed;
            var count = Math.Max(1, store.PersonCount);
            _state = new byte[count];
            _tier = new byte[count];
            _zombie = new bool[count];
            _dormantRequested = new bool[count];
            _requestedAt = new float[count];
            _backoffUntil = new float[count];
            _failures = new byte[count];
            _bodyIndex = new int[count];
            _t1People = new int[Math.Min(count, MaterializationZones.T1Cap)];
            for (var i = 0; i < _bodyIndex.Length; i++) _bodyIndex[i] = -1;
        }

        /// <summary>The store this planner's person indices belong to. A load replaces the city's store.</summary>
        public PopulationStore Store => _store;

        /// <summary>True while this planner's arrays still line up with <paramref name="store" />.</summary>
        public bool IsBoundTo(PopulationStore store) => ReferenceEquals(_store, store);

        public int T2Civilians => _t2Civilians;
        public int T2Zombies => _t2Zombies;
        public int T1Proxies => _t1Proxies;
        public int RequestedCivilians => _requestedCivilians;
        public int RequestedZombies => _requestedZombies;
        public int MaterializedCount => _t2Civilians + _t2Zombies + _t1Proxies;
        public int CommandCount => _commandCount;

        public int PeakT2Civilians { get; private set; }
        public int PeakT2Zombies { get; private set; }
        public int PeakT1Proxies { get; private set; }
        public int MaxSpawnsT2PerStep { get; private set; }
        public int MaxPromotionsT1PerStep { get; private set; }
        public int DoubleMaterialisations { get; private set; }
        public int Refusals { get; private set; }
        public int Cancellations { get; private set; }
        public int Timeouts { get; private set; }
        public int BackoffRetries { get; private set; }
        public int DespawnWriteBacks { get; private set; }
        public int StuckRequests { get; private set; }

        public MaterializationCommand CommandAt(int index) => _commands[index];

        /// <summary>Requests older than the seam timeout + one step; must stay 0 for every_request_terminates.</summary>
        public int CountRequestedBeyond(double time)
        {
            var count = 0;
            for (var i = 0; i < _store.PersonCount; i++)
            {
                if (_state[i] != (int)MaterializationState.Requested) continue;
                if (time - _requestedAt[i] > SpawnRequestTimeoutSeconds + 1.0) count++;
            }

            return count;
        }

        public int BodyIndexFor(int person)
        {
            if (person < 0 || person >= _bodyIndex.Length) return -1;
            if (_bodyIndex[person] >= 0) return _bodyIndex[person];
            var count = _bodies != null ? _bodies.Count : 0;
            if (count <= 0) return -1;
            var variant = _store.BodyId.Length > person ? _store.BodyId[person] : 0;
            var index = ResolveBodyIndex(variant, person, count, _seed);
            _bodyIndex[person] = index;
            return index;
        }

        /// <summary>
        ///     The one body-variant rule, shared by the planner (which spawns) and the read API (which reports
        ///     the same string without spawning). Positive variants are 1-based; 0 falls back to a seeded hash.
        /// </summary>
        public static int ResolveBodyIndex(int bodyVariant, int person, int bodyCount, int seed)
        {
            if (bodyCount <= 0) return -1;
            return bodyVariant > 0 ? (bodyVariant - 1) % bodyCount : Hash(person, seed) % bodyCount;
        }

        public string BodyIdFor(int person)
        {
            var index = BodyIndexFor(person);
            return index >= 0 && _bodies != null ? _bodies.BodyIdAt(index) : null;
        }

        /// <summary>Plans one zone step. <paramref name="cellTier" /> is the zone grid (0/1/2) for this city.</summary>
        public void Plan(double time, byte[] cellTier, float focusX, float focusZ, bool allowZombies,
            bool allowDormant)
        {
            EnsureCapacity();
            _commandCount = 0;
            _spawnBudget = MaterializationZones.T2SpawnsPerUpdate;
            _proxyBudget = MaterializationZones.T1PromotionsPerUpdate;
            _dormantBudget = 1;
            PromoteRequests(time);
            Validate(time, cellTier);
            BuildCandidates(time, cellTier, focusX, focusZ);
            PromoteT2(time, allowZombies);
            PromoteT1(time);
            PromoteDormant(time, allowDormant);
            RecordPeaks();
        }

        private void PromoteRequests(double time)
        {
            for (var i = 0; i < _store.PersonCount; i++)
            {
                if (_state[i] != (int)MaterializationState.Requested) continue;
                if (time - _requestedAt[i] > SpawnRequestTimeoutSeconds + 1.0)
                {
                    StuckRequests++;
                    Timeouts++;
                    Fail(i, time, true);
                    continue;
                }

                if (time <= _requestedAt[i]) continue;
                _state[i] = (int)MaterializationState.Live;
                if (_zombie[i]) _requestedZombies--;
                else _requestedCivilians--;
            }
        }

        private void Validate(double time, byte[] cellTier)
        {
            for (var i = 0; i < _store.PersonCount; i++)
            {
                var state = _state[i];
                if (state == (int)MaterializationState.Data) continue;
                var record = _store.State[i];
                if (record == (int)PersonState.Dead || record == (int)PersonState.Fled)
                {
                    if (_tier[i] == 2)
                    {
                        if (_state[i] == (int)MaterializationState.Requested && !_zombie[i])
                            Emit(i, MaterializationCommandKind.CancelCrowd);
                        else
                            EmitIfT2(i, _zombie[i] ? MaterializationCommandKind.DespawnZombie
                                : MaterializationCommandKind.DespawnCrowd, false);
                    }

                    Release(i);
                    _dormantRequested[i] = false;
                    continue;
                }

                var tier = TierAt(cellTier, _store.CellId[i]);
                if (state == (int)MaterializationState.Requested)
                {
                    if (!CanMaterialise(i, tier)) Fail(i, time, true);
                    continue;
                }

                if (state == (int)MaterializationState.Despawning) continue;
                if (CanMaterialise(i, tier)) continue;
                if (_tier[i] == 1)
                {
                    Emit(i, MaterializationCommandKind.RemoveProxy);
                    Release(i);
                    continue;
                }

                EmitIfT2(i, _zombie[i] ? MaterializationCommandKind.DespawnZombie
                    : MaterializationCommandKind.DespawnCrowd, false);
                _state[i] = (int)MaterializationState.Despawning;
            }
        }

        private bool CanMaterialise(int person, int tier)
        {
            if (_tier[person] == 1) return tier == 1;
            if (_tier[person] != 2 || tier != 2) return false;
            return _zombie[person]
                ? _store.State[person] == (int)PersonState.Turned
                : PopulationStates.IsCivilian(_store.State[person]);
        }

        private void BuildCandidates(double time, byte[] cellTier, float focusX, float focusZ)
        {
            _candidates.Clear();
            for (var i = 0; i < _store.PersonCount; i++)
            {
                if (_state[i] != (int)MaterializationState.Data) continue;
                if (time < _backoffUntil[i]) continue;
                var record = _store.State[i];
                if (record == (int)PersonState.Dead || record == (int)PersonState.Fled) continue;
                var tier = TierAt(cellTier, _store.CellId[i]);
                if (!CandidateState(record, tier)) continue;
                var dx = _store.X[i] - focusX;
                var dz = _store.Z[i] - focusZ;
                _candidates.Add(new Candidate
                {
                    Person = i,
                    DistanceSquared = dx * dx + dz * dz,
                    Tier = (byte)tier
                });
            }

            _candidates.Sort(_comparer);
        }

        private static bool CandidateState(int record, int tier)
        {
            if (tier == 2)
                return PopulationStates.IsCivilian(record) || record == (int)PersonState.Turned
                       || record == (int)PersonState.Collapsed;
            return tier == 1 && (PopulationStates.IsCivilian(record) || record == (int)PersonState.Turned);
        }

        private void PromoteT2(double time, bool allowZombies)
        {
            for (var i = 0; i < _candidates.Count && _spawnBudget > 0; i++)
            {
                var candidate = _candidates[i];
                if (candidate.Tier != 2) continue;

                var person = candidate.Person;
                var record = _store.State[person];
                if (PopulationStates.IsCivilian(record))
                {
                    if (_t2Civilians >= MaterializationZones.T2CivilianCap) continue;
                    Request(person, _spawnBudget > 0, false, MaterializationCommandKind.SpawnCrowd, time);
                }
                else if (allowZombies && record == (int)PersonState.Turned)
                {
                    // A collapsed record already has (or is about to have) a dormant corpse in the world.
                    // Spawning the rise on top of it would materialise the same person twice.
                    if (_dormantRequested[person]) continue;
                    if (_t2Zombies >= MaterializationZones.T2ZombieCap) continue;
                    Request(person, true, true, MaterializationCommandKind.SpawnZombie, time);
                }
                else
                {
                    continue;
                }
            }
        }

        private void PromoteT1(double time)
        {
            for (var i = 0; i < _candidates.Count && _proxyBudget > 0; i++)
            {
                var person = _candidates[i].Person;
                if (_candidates[i].Tier != 1) continue;
                if (_t1Proxies >= MaterializationZones.T1Cap) break;
                if (_state[person] != (int)MaterializationState.Data) continue;
                _state[person] = (int)MaterializationState.Live;
                _tier[person] = 1;
                _t1People[_t1Proxies++] = person;
                Emit(person, MaterializationCommandKind.AddProxy);
                _proxyBudget--;
                NoteRetry(person);
            }
        }

        private void PromoteDormant(double time, bool allowDormant)
        {
            if (!allowDormant) return;
            for (var i = 0; i < _candidates.Count && _dormantBudget > 0; i++)
            {
                var person = _candidates[i].Person;
                if (_store.State[person] != (int)PersonState.Collapsed) continue;
                if (_dormantRequested[person] || time < _backoffUntil[person]) continue;
                _dormantRequested[person] = true;
                Emit(person, MaterializationCommandKind.SpawnDormant);
                _dormantBudget--;
            }
        }

        private void Request(int person, bool consumesBudget, bool zombie, MaterializationCommandKind kind,
            double time)
        {
            if (_state[person] != (int)MaterializationState.Data)
            {
                DoubleMaterialisations++;
                return;
            }

            _state[person] = (int)MaterializationState.Requested;
            _tier[person] = 2;
            _zombie[person] = zombie;
            _requestedAt[person] = (float)time;
            if (zombie)
            {
                _t2Zombies++;
                _requestedZombies++;
            }
            else
            {
                _t2Civilians++;
                _requestedCivilians++;
            }

            Emit(person, kind);
            if (consumesBudget) _spawnBudget--;
            NoteRetry(person);
        }

        private void NoteRetry(int person)
        {
            if (_failures[person] > 0) BackoffRetries++;
        }

        private void Fail(int person, double time, bool emitCancel)
        {
            var tier = _tier[person];
            var zombie = _zombie[person];
            if (tier == 2 && !zombie && emitCancel && _state[person] != (int)MaterializationState.Data)
                Emit(person, MaterializationCommandKind.CancelCrowd);
            Release(person);
            if (tier == 0) return;
            _failures[person] = (byte)Math.Min(4, _failures[person] + 1);
            _backoffUntil[person] = (float)time + BackoffSeconds(_failures[person]);
        }

        private void Release(int person)
        {
            var tier = _tier[person];
            if (tier == 1)
            {
                RemoveT1(person);
            }
            else if (tier == 2)
            {
                if (_zombie[person])
                {
                    if (_t2Zombies > 0) _t2Zombies--;
                    if (_state[person] == (int)MaterializationState.Requested && _requestedZombies > 0)
                        _requestedZombies--;
                }
                else
                {
                    if (_t2Civilians > 0) _t2Civilians--;
                    if (_state[person] == (int)MaterializationState.Requested && _requestedCivilians > 0)
                        _requestedCivilians--;
                }
            }

            _state[person] = (int)MaterializationState.Data;
            _tier[person] = 0;
            _zombie[person] = false;
            _requestedAt[person] = 0f;
        }

        private void RemoveT1(int person)
        {
            for (var i = 0; i < _t1Proxies; i++)
            {
                if (_t1People[i] != person) continue;
                _t1Proxies--;
                _t1People[i] = _t1People[_t1Proxies];
                return;
            }

            if (_t1Proxies > 0) _t1Proxies--;
        }

        private void EmitIfT2(int person, MaterializationCommandKind kind, bool zombieOnly)
        {
            if (_tier[person] != 2) return;
            if (!zombieOnly || _zombie[person]) Emit(person, kind);
        }

        private void Emit(int person, MaterializationCommandKind kind)
        {
            if (_commandCount >= _commands.Length) return;
            _commands[_commandCount++] = new MaterializationCommand(person, BodyIndexFor(person), kind);
        }

        private void RecordPeaks()
        {
            if (_t2Civilians > PeakT2Civilians) PeakT2Civilians = _t2Civilians;
            if (_t2Zombies > PeakT2Zombies) PeakT2Zombies = _t2Zombies;
            if (_t1Proxies > PeakT1Proxies) PeakT1Proxies = _t1Proxies;
            var spawned = MaterializationZones.T2SpawnsPerUpdate - _spawnBudget;
            if (spawned > MaxSpawnsT2PerStep) MaxSpawnsT2PerStep = spawned;
            var promoted = MaterializationZones.T1PromotionsPerUpdate - _proxyBudget;
            if (promoted > MaxPromotionsT1PerStep) MaxPromotionsT1PerStep = promoted;
        }

        private static int TierAt(byte[] tiers, int cell)
        {
            if (tiers == null || cell < 0 || cell >= tiers.Length) return 0;
            return tiers[cell];
        }

        private float BackoffSeconds(int failures)
        {
            var seconds = BaseBackoffSeconds;
            for (var i = 1; i < failures; i++)
            {
                seconds *= 2f;
                if (seconds >= MaxBackoffSeconds) return MaxBackoffSeconds;
            }

            return seconds;
        }

        private static int Hash(int person, int seed)
        {
            var value = (uint)seed ^ (uint)(person + 1) * 2654435761u;
            value ^= value >> 16;
            return (int)(value & 0x7FFFFFFF);
        }

        private bool IsValid(int person) => person >= 0 && person < _store.PersonCount && person < _state.Length;

        private void EnsureCapacity()
        {
            if (_store.PersonCount <= _state.Length) return;
            var previous = _state.Length;
            var next = Math.Max(_store.PersonCount, _state.Length * 2);
            Array.Resize(ref _state, next);
            Array.Resize(ref _tier, next);
            Array.Resize(ref _zombie, next);
            Array.Resize(ref _dormantRequested, next);
            Array.Resize(ref _requestedAt, next);
            Array.Resize(ref _backoffUntil, next);
            Array.Resize(ref _failures, next);
            Array.Resize(ref _bodyIndex, next);
            for (var i = previous; i < next; i++) _bodyIndex[i] = -1;
        }
    }
}


