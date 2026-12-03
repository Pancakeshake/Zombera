// CombatArenaSim.cs — Pure 30 Hz deterministic combat arena simulation loop, collisions, oracle checks, and hashing.
// Gate G2 parity: netstandard2.1, C# 9, zero UnityEngine refs, zero System.Text.Json.

using System.Collections.Generic;
using Zombera.Sim;
using Zombera.World.Population;

namespace Zombera.Combat.Melee.Actions
{
    /// <summary>Automated QA oracle report produced after running a CombatArenaSim scenario.</summary>
    public sealed class CombatOracleReport
    {
        public string ScenarioName;
        public ulong Seed;
        public int TicksSimulated;
        public float DurationSec;
        public int PhantomHits;
        public int VisualGhosts;
        public int ReactionLagViolations;
        public int OutOfBoundsCount;
        public int NaNCount;
        public int TotalExchanges;
        public int TotalHits;
        public int TotalBlocks;
        public int TotalParries;
        public int TotalDodges;
        public int TotalGrabs;
        public int TotalRescues;
        public int TotalBreakFrees;
        public int TotalBites;
        public int TotalWallBounces;
        public int TotalProjectileHits;
        public int TotalGrenadeBlasts;
        public string Winner;
        public float SurvivorSurvivalPct;
        public float SurvivorHpRemainingPct;
        public int SurvivorsAlive;
        public int SurvivorsTotal;
        public int EnemiesAlive;
        public int EnemiesTotal;
        public int FriendlyBladeHits;
        public int FriendlyProjectileHits;
        public int AllyOverlapTicks;
        public float MinAllySepM;
        public float FormationRmsDriftM;
        public int SecondRankPolearmHits;
        public int FlankHits;
        public int CouchedLanceHits;
        public int WindowMeleeHits;
        public int DriveByProjectileHits;
        public int CabinSelfClipHits;
        public float PeakMountedImpactSpeedMps;
        public int ProneHits;
        public int RooftopDownwardHits;
        public int GroundClipShots;
        public int ParapetClipShots;
        public float SteepestDownwardPitchDeg;
        public string DeterministicHash;
    }

    public sealed class KenshiMatrixCell
    {
        public int SkillLevel;
        public int ZombieCount;
        public int SeedsRun;
        public int Wins;
        public float WinPct;
        public float MedianDurationSec;
        public float AvgBlocksAndParries;
        public float AvgSurvivorHpPct;
        public int TotalPhantomHits;
    }

    public sealed class KenshiMatrixReport
    {
        public int SeedsPerCell;
        public List<KenshiMatrixCell> Cells = new List<KenshiMatrixCell>();
        public int TotalPhantomHits;
        public int TotalVisualGhosts;
        public int TotalNaNs;
    }

    /// <summary>
    /// Deterministic 30 Hz combat arena simulation driving baked swing traces, 3-capsule hit detection,
    /// directional blocks/parries, staggers/knockdowns, grabs, projectiles, grenades, and oracle checks.
    /// </summary>
    public sealed partial class CombatArenaSim
    {
        public const float FixedDt = 1f / 30f;
        public const float ArenaHalfExtent = 14.0f;
        public const float PhantomHitDistanceLimitM = 0.35f;

        private readonly SwingTraceSet _traces;
        private readonly DeterministicRng _rng;
        private readonly List<ArenaFighterState> _fighters = new List<ArenaFighterState>();
        private readonly List<ArenaWall> _walls = new List<ArenaWall>();
        private readonly List<ArenaProjectile> _projectiles = new List<ArenaProjectile>();
        private readonly List<CombatTraceEvent> _events = new List<CombatTraceEvent>();
        private readonly List<MountedCarrierState> _carriers = new List<MountedCarrierState>();
        private readonly List<ArenaPlatform> _platforms = new List<ArenaPlatform>();
        private SimHashBuilder _hash = SimHashBuilder.Create();
        private int _nextProjectileId = 1;

        private int _phantomHits;
        private int _visualGhosts;
        private int _reactionLagViolations;
        private int _outOfBoundsCount;
        private int _nanCount;
        private int _friendlyBladeHits;
        private int _allyOverlapTicks;
        private float _minAllySepM = float.MaxValue;
        private double _formationDriftSqSum;
        private int _formationDriftSamples;
        private int _secondRankPolearmHits;
        private int _flankHits;
        private int _couchedLanceHits;
        private int _windowMeleeHits;
        private int _driveByProjectileHits;
        private int _cabinSelfClipHits;
        private float _peakMountedImpactSpeedMps;
        private int _proneHits;
        private int _rooftopDownwardHits;
        private int _groundClipShots;
        private int _parapetClipShots;
        private float _steepestDownwardPitchDeg;
        private bool _hasFormationFighters;
        private bool _hasDynamicFormations;
        private bool _hasMountedFighters;
        private bool _hasElevationFighters;
        private int _auditClipIndex;
        private int _auditClipTicks;
        private bool _isClipAudit;

        public string ScenarioName { get; private set; }
        public ulong Seed { get; private set; }
        public long Tick { get; private set; }
        public float TimeSec { get; private set; }
        public bool IsFinished { get; private set; }
        public IReadOnlyList<ArenaFighterState> Fighters => _fighters;
        public IReadOnlyList<ArenaWall> Walls => _walls;
        public IReadOnlyList<ArenaProjectile> Projectiles => _projectiles;
        public IReadOnlyList<CombatTraceEvent> Events => _events;
        public IReadOnlyList<MountedCarrierState> Carriers => _carriers;
        public IReadOnlyList<ArenaPlatform> Platforms => _platforms;

        public CombatArenaSim(string scenarioName, ulong seed, SwingTraceSet traces = null)
        {
            ScenarioName = string.IsNullOrEmpty(scenarioName) ? "1v1_katana_vs_zombie" : scenarioName;
            Seed = seed;
            _traces = traces ?? SwingTraceSet.CreateDefaultFallback();
            _rng = new DeterministicRng(seed == 0UL ? 1337UL : seed);
            BuildScenario(ScenarioName);
        }

        public void Step()
        {
            if (IsFinished) return;

            Tick++;
            TimeSec = Tick * FixedDt;
            var eventsBefore = _events.Count;

            if (_isClipAudit)
            {
                StepClipAudit();
                RecordOracleAndHash(eventsBefore);
                return;
            }

            TickVitalsAndPhases();
            TickGrabs();
            if (_hasMountedFighters) StepMountedCarriers();
            TickBrains();
            IntegrateMovementAndCollisions();
            if (_hasDynamicFormations) StepDynamicFormationAnchors();
            EvaluateActiveSwingTraces();
            if (_hasMountedFighters) EvaluateMountedCombat();
            if (_hasElevationFighters) EvaluateElevationCombat();
            StepProjectiles();
            RecordOracleAndHash(eventsBefore);
            UpdateCompletionStatus();
        }

        public CombatOracleReport RunToCompletion(int maxTicks = 2700)
        {
            for (var i = 0; i < maxTicks && !IsFinished; i++)
            {
                Step();
            }
            return BuildReport();
        }

        public CombatOracleReport BuildReport()
        {
            var report = new CombatOracleReport
            {
                ScenarioName = ScenarioName,
                Seed = Seed,
                TicksSimulated = (int)Tick,
                DurationSec = TimeSec,
                PhantomHits = _phantomHits,
                VisualGhosts = _visualGhosts,
                ReactionLagViolations = _reactionLagViolations,
                OutOfBoundsCount = _outOfBoundsCount,
                NaNCount = _nanCount,
                FriendlyBladeHits = _friendlyBladeHits,
                FriendlyProjectileHits = FriendlyProjectileHits,
                AllyOverlapTicks = _allyOverlapTicks,
                MinAllySepM = _minAllySepM < 999f ? _minAllySepM : 0f,
                FormationRmsDriftM = _formationDriftSamples > 0
                    ? SimMath.Sqrt((float)(_formationDriftSqSum / _formationDriftSamples))
                    : 0f,
                SecondRankPolearmHits = _secondRankPolearmHits,
                FlankHits = _flankHits,
                CouchedLanceHits = _couchedLanceHits,
                WindowMeleeHits = _windowMeleeHits,
                DriveByProjectileHits = _driveByProjectileHits,
                CabinSelfClipHits = _cabinSelfClipHits,
                PeakMountedImpactSpeedMps = _peakMountedImpactSpeedMps,
                ProneHits = _proneHits,
                RooftopDownwardHits = _rooftopDownwardHits,
                GroundClipShots = _groundClipShots,
                ParapetClipShots = _parapetClipShots,
                SteepestDownwardPitchDeg = _steepestDownwardPitchDeg,
                DeterministicHash = _hash.Hex
            };

            TallyEvents(report);
            TallyFighters(report);
            return report;
        }

        private void TickVitalsAndPhases()
        {
            for (var i = 0; i < _fighters.Count; i++)
            {
                var f = _fighters[i];
                MeleeActionRules.TickVitals(f, FixedDt);
                MeleeActionRules.AdvancePhase(f, FixedDt, TimeSec, Tick, _events);
            }
        }

        private void TickGrabs()
        {
            for (var i = 0; i < _fighters.Count; i++)
            {
                var f = _fighters[i];
                if (f.IsAlive && f.Phase == MeleePhase.Grabbing)
                {
                    var victim = FindFighterById(f.GrabPartnerId);
                    MeleeActionRules.TickGrabPair(f, victim, FixedDt, TimeSec, Tick, _events);
                }
            }
        }

        private void TickBrains()
        {
            for (var i = 0; i < _fighters.Count; i++)
            {
                if (_hasMountedFighters && _fighters[i].MountKind != MountKind.None) continue;
                if (_hasElevationFighters && _fighters[i].IsElevationManaged) continue;
                MeleeDuelBrain.TickFighterAI(
                    _fighters[i], _fighters, _walls, _traces,
                    TimeSec, Tick, _rng, _events, _projectiles, ref _nextProjectileId);
            }
        }

        private void IntegrateMovementAndCollisions()
        {
            for (var i = 0; i < _fighters.Count; i++)
            {
                var f = _fighters[i];
                if (!f.IsAlive) continue;
                if (_hasMountedFighters && f.MountKind != MountKind.None) continue;
                if (_hasElevationFighters && f.IsElevationManaged) continue;

                if (f.Phase == MeleePhase.Grabbed || f.Phase == MeleePhase.Grabbing)
                {
                    f.Vel = SimVec3.Zero;
                    continue;
                }

                f.Pos = new SimVec3(f.Pos.x + f.Vel.x * FixedDt, 0f, f.Pos.z + f.Vel.z * FixedDt);
                if (f.IsIncapacitated) f.Vel = f.Vel * 0.80f;
                ClampToArenaAndWalls(f);
            }

            ResolveSoftSeparation();
            if (_hasMountedFighters) PushDismountedOutOfCarrierHulls();
            if (_hasElevationFighters) SyncElevationTerrainHeights();
        }

        private void ResolveSoftSeparation()
        {
            var passes = _hasFormationFighters ? 6 : 4;
            for (var p = 0; p < passes; p++)
            {
                ResolveSoftSeparationPass();
            }
        }

        private void ResolveSoftSeparationPass()
        {
            for (var i = 0; i < _fighters.Count; i++)
            {
                var a = _fighters[i];
                if (!a.IsAlive || (_hasMountedFighters && a.MountKind != MountKind.None) ||
                    (_hasElevationFighters && a.IsElevationManaged)) continue;
                for (var j = i + 1; j < _fighters.Count; j++)
                {
                    var b = _fighters[j];
                    if (!b.IsAlive || a.GrabPartnerId == b.Id || (_hasMountedFighters && b.MountKind != MountKind.None) ||
                        (_hasElevationFighters && b.IsElevationManaged)) continue;

                    // Enforce crisp floor/standing separation; widen slightly in walled chokes so front ranks stay legible.
                    var inChoke = _walls.Count > 0;
                    var allyMin = inChoke ? 1.06f : 0.96f;
                    var oppMin = inChoke ? 0.94f : 0.82f;
                    var minDist = (a.IsDown || b.IsDown)
                        ? (inChoke ? 1.12f : 1.05f)
                        : (a.Faction == b.Faction ? allyMin : oppMin);
                    var delta = b.Pos.XZ - a.Pos.XZ;
                    var distSq = delta.SqrMagnitude;
                    if (distSq >= minDist * minDist) continue;

                    var dist = SimMath.Sqrt(distSq);
                    var dir = dist > 1e-4f ? delta / dist : new SimVec2(1f, 0f);
                    var push = (minDist - dist) * 0.50f;
                    a.Pos = new SimVec3(a.Pos.x - dir.x * push, 0f, a.Pos.z - dir.y * push);
                    b.Pos = new SimVec3(b.Pos.x + dir.x * push, 0f, b.Pos.z + dir.y * push);
                    ClampToArenaAndWalls(a);
                    ClampToArenaAndWalls(b);
                }
            }
        }

        private void ClampToArenaAndWalls(ArenaFighterState f)
        {
            const float pad = 0.34f;
            var x = SimMath.Clamp(f.Pos.x, -ArenaHalfExtent + pad, ArenaHalfExtent - pad);
            var z = SimMath.Clamp(f.Pos.z, -ArenaHalfExtent + pad, ArenaHalfExtent - pad);

            for (var i = 0; i < _walls.Count; i++)
            {
                PushOutOfWall(ref x, ref z, _walls[i], pad);
            }

            f.Pos = new SimVec3(x, 0f, z);
        }

        private static void PushOutOfWall(ref float x, ref float z, in ArenaWall w, float pad)
        {
            var minX = w.MinX - pad;
            var maxX = w.MaxX + pad;
            var minZ = w.MinZ - pad;
            var maxZ = w.MaxZ + pad;
            if (x <= minX || x >= maxX || z <= minZ || z >= maxZ) return;

            var dxL = x - minX;
            var dxR = maxX - x;
            var dzB = z - minZ;
            var dzT = maxZ - z;
            var minPen = SimMath.Min(SimMath.Min(dxL, dxR), SimMath.Min(dzB, dzT));
            if (minPen == dzB) z = minZ;
            else if (minPen == dzT) z = maxZ;
            else if (minPen == dxL) x = minX;
            else x = maxX;
        }

        private void RecordOracleAndHash(int eventsBefore)
        {
            for (var i = eventsBefore; i < _events.Count; i++)
            {
                var ev = _events[i];
                if ((ev.Kind == CombatEventKind.TraceHit || ev.Kind == CombatEventKind.TraceGraze) &&
                    ev.BladeToCapsuleDistM > PhantomHitDistanceLimitM)
                {
                    _phantomHits++;
                }

                _hash.AddInt((int)ev.Kind);
                _hash.AddInt(ev.AttackerId);
                _hash.AddInt(ev.DefenderId);
                _hash.AddQuantized(ev.Damage, 10f);
            }

            for (var i = 0; i < _fighters.Count; i++)
            {
                var f = _fighters[i];
                if (!IsFiniteFighter(f)) _nanCount++;
                if (f.IsAlive && (SimMath.Abs(f.Pos.x) > ArenaHalfExtent + 0.25f || SimMath.Abs(f.Pos.z) > ArenaHalfExtent + 0.25f))
                {
                    _outOfBoundsCount++;
                }
                if (f.LastHitReceivedTick >= 0 && Tick - f.LastHitReceivedTick == 2 && f.LastReactionEnteredTick < f.LastHitReceivedTick)
                {
                    _reactionLagViolations++;
                }

                _hash.AddInt(f.Id);
                _hash.AddInt((int)f.Phase);
                _hash.AddQuantized(f.Pos.x, 50f);
                _hash.AddQuantized(f.Pos.z, 50f);
                _hash.AddQuantized(f.Hp, 10f);
            }

            RecordFormationAndOverlapOracles();
        }

        private static bool IsFiniteFighter(ArenaFighterState f)
        {
            return SimMath.IsFinite(f.Pos.x) && SimMath.IsFinite(f.Pos.y) && SimMath.IsFinite(f.Pos.z) &&
                   SimMath.IsFinite(f.Vel.x) && SimMath.IsFinite(f.Vel.z) && SimMath.IsFinite(f.YawDeg) &&
                   SimMath.IsFinite(f.Hp) && SimMath.IsFinite(f.Stamina) && SimMath.IsFinite(f.ClipNormTime);
        }

        private ArenaFighterState FindFighterById(int id)
        {
            for (var i = 0; i < _fighters.Count; i++)
            {
                if (_fighters[i].Id == id) return _fighters[i];
            }
            return null;
        }
    }
}
