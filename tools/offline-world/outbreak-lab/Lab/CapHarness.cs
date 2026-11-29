// CapHarness.cs - O5 gates: drives the shared ZombieCap / ZombieMaterializationLedger core the way
// ZombieManager (ambient waves), RegionZombieMaterializer (region top-ups) and ZombiePopulationMaterializer
// (turned people) call it, through player moves, tile loads and unloads, and horde arrivals. Each Legacy
// flag replays one pre-O5 route, so CatchesFaults is the negative control for every gate.
using System;
using System.Collections.Generic;
using System.Linq;
using Zombera.World.Population;

namespace Zombera.OutbreakLab
{
    internal static class CapHarness
    {
        [Flags]
        internal enum Legacy { None = 0, RegionBypass = 1, BudgetAboveCap = 2, NoPopulationGuard = 4 }

        internal sealed class Result
        {
            public int seed, cap, ticks, maxActive, capViolations, doubleSpawns, liveReRequests;
            public int ambientSpawns, regionSpawns, populationSpawns, refusals;
        }

        private const int Ticks = 4000;
        private const int Persons = 3000;
        private const int Regions = 16;
        private const int RegionRuntimeCap = 64;   // RegionZombieMaterializer.maxRuntimeZombiesPerRegion
        private const int SpawnsPerEvaluation = 4;  // ZombieManager 4/frame, region maxSpawnsThisTick
        private static readonly object Body = new();

        public static Result Run(int seed, Legacy legacy, int cap)
        {
            var previousCap = ZombieCap.HardCap;
            try
            {
                ZombieCap.Configure(cap);
                return new Scene(seed, legacy, cap).Run();
            }
            finally
            {
                ZombieCap.Configure(previousCap);
            }
        }

        public static bool CapHeld(IEnumerable<Result> runs) =>
            runs.All(r => r.capViolations == 0 && r.maxActive == r.cap
                && r.ambientSpawns > 0 && r.regionSpawns > 0 && r.populationSpawns > 0);

        public static bool NoDoubles(IEnumerable<Result> runs) =>
            runs.All(r => r.doubleSpawns == 0 && r.liveReRequests > 0 && r.refusals > 0);

        /// <summary>Negative control: each pre-O5 route alone must trip the gate it breaks.</summary>
        public static bool CatchesFaults(int seed, int cap) =>
            Run(seed, Legacy.RegionBypass, cap).capViolations > 0
            && Run(seed, Legacy.BudgetAboveCap, cap).capViolations > 0
            && Run(seed, Legacy.NoPopulationGuard, cap).doubleSpawns > 0;

        // Same assertions as Assets/Tests/EditMode/Population/ZombieMaterializationLedgerTests.cs.
        public static bool ContractCheck()
        {
            var previousCap = ZombieCap.HardCap;
            ZombieCap.Configure(260);
            try
            {
                return LedgerContractHolds();
            }
            finally
            {
                ZombieCap.Configure(previousCap);
            }
        }

        private static bool LedgerContractHolds()
        {
            var ledger = new ZombieMaterializationLedger<object>();
            var other = new object();
            return ZombieCap.ClampBudget(400) == 260 && ZombieCap.ClampBudget(-5) == 0
                && ZombieCap.Grant(258, 10, 400) == 2 && ZombieCap.Grant(300, 1, 260) == 0
                && ZombieCap.Grant(10, -3, 260) == 0
                && ledger.CanMaterialize(7, 259) && !ledger.CanMaterialize(7, 260) && !ledger.CanMaterialize(-1, 0)
                && ledger.MarkLive(7, Body) && !ledger.MarkLive(7, other) && !ledger.CanMaterialize(7, 0)
                && ledger.Count == 1
                && !ledger.Release(7, other) && ledger.Release(7, Body) && ledger.CanMaterialize(7, 0)
                && !ledger.Release(7) && GrantSpawnsClampCheck();
        }

        public static bool BudgetTiersCheck() =>
            MaterializationBudget.ForHardware(16, 65536, 16384) == 500
            && MaterializationBudget.ForHardware(8, 16384, 8192) == 380
            && MaterializationBudget.ForHardware(6, 16384, 6144) == 260
            && MaterializationBudget.ForHardware(4, 8192, 2048) == 150
            && MaterializationBudget.ForHardware(32, 131072, 2048) == 150
            && MaterializationBudget.ForHardware(6, 65536, 24576) == 260
            && MaterializationBudget.ForHardware(0, 16384, 8192) == 260
            && MaterializationBudget.ForHardware(8, -1, 8192) == 260
            && MaterializationBudget.ForHardware(8, 16384, 0) == 260
            && MaterializationBudget.Resolve(380, 0) == 380
            && MaterializationBudget.Resolve(380, -5) == 380
            && MaterializationBudget.Resolve(380, 10) == 50
            && MaterializationBudget.Resolve(380, 900) == 500
            && MaterializationBudget.Resolve(150, 420) == 420
            && ConfiguredCapHolds();

        private static bool ConfiguredCapHolds()
        {
            var previousCap = ZombieCap.HardCap;
            try
            {
                ZombieCap.Configure(10);
                if (ZombieCap.HardCap != 50) return false;
                ZombieCap.Configure(9000);
                if (ZombieCap.HardCap != 500) return false;
                ZombieCap.Configure(380);
                var ledger = new ZombieMaterializationLedger<object>();
                return ledger.CanMaterialize(7, 379) && !ledger.CanMaterialize(7, 380)
                    && ZombieCap.ClampBudget(1000) == 380;
            }
            finally
            {
                ZombieCap.Configure(previousCap);
            }
        }

        // O6b: same assertions as MaterializationBudgetTests.AmbientRampFollowsTheCap.
        public static bool RampFollowsCapCheck()
        {
            var previousCap = ZombieCap.HardCap;
            try
            {
                foreach (var tier in Program.Tiers)
                {
                    ZombieCap.Configure(tier);
                    if (ZombieCap.ClampBudget(ZombieCap.RampCeiling(160, 500)) != tier) return false;
                }

                ZombieCap.Configure(500);
                return ZombieCap.RampCeiling(160, 300) == 300 && ZombieCap.RampCeiling(400, 300) == 400;
            }
            finally
            {
                ZombieCap.Configure(previousCap);
            }
        }

        // ZombieManager.GrantSpawns = Grant(ActiveZombieCount, wanted, ClampBudget(serialized budget)).
        private static bool GrantSpawnsClampCheck()
        {
            var budget = ZombieCap.ClampBudget(1000);
            return ZombieCap.Grant(0, 1000, budget) == 260 && ZombieCap.Grant(0, 5, budget) == 5
                && ZombieCap.Grant(0, -1, budget) == 0;
        }

        private sealed class Scene
        {
            private readonly Legacy _legacy;
            private readonly Random _rng;
            private readonly Result _result;
            private readonly int[] _configuredBudgets;
            private readonly ZombieMaterializationLedger<object> _ledger = new();
            private readonly int[] _regionBodies = new int[Regions];
            private readonly int[] _regionTarget = new int[Regions];
            private readonly List<int> _popBodies;                      // one entry per live population body
            private readonly Dictionary<int, int> _bodiesPerId = new(Persons); // ground truth, independent of the ledger
            private int _ambient, _regionTotal, _budget;

            public Scene(int seed, Legacy legacy, int cap)
            {
                _legacy = legacy;
                _rng = new Random(seed);
                _result = new Result { seed = seed, cap = cap, ticks = Ticks };
                _configuredBudgets = new[] { cap / 2 - 10, cap, cap + 140 }; // Preserve the 120/260/400 baseline.
                // Without the guard, even repeated requests can consume a slot. Reserve all possible requests.
                var maxBodies = Is(Legacy.NoPopulationGuard) ? ((Ticks + 6) / 7) * 30 + ((Ticks + 96) / 97) * 80 : cap;
                _popBodies = new List<int>(maxBodies);
                for (var id = 0; id < Math.Min(maxBodies, Persons); id++) _ledger.MarkLive(id, Body);
                _ledger.Clear();
            }

            private int Active => _ambient + _regionTotal + _popBodies.Count;

            private bool Is(Legacy flag) => (_legacy & flag) != 0;

            // ZombieManager.ResolveCurrentZombieBudget: pre-O5 a serialized budget above 260 raised the cap with it.
            private int ManagerBudget() => Is(Legacy.BudgetAboveCap) ? Math.Max(_budget, ZombieCap.HardCap) : ZombieCap.ClampBudget(_budget);

            public Result Run()
            {
                for (var tick = 0; tick < Ticks; tick++)
                {
                    Events(tick);
                    TopUpRegions();
                    AmbientWave();
                    Observe();
                    Kill();
                }
                return _result;
            }

            private void Events(int tick)
            {
                if (tick % 50 == 0) PlayerMoves(tick / 50);
                if (tick % 7 == 0) TileLoads(_rng.Next(10, 31));
                if (tick % 97 == 0) HordeArrives(_rng.Next(40, 81));
            }

            // A move changes the manager budget config, re-rings the regions and unloads the tiles left behind.
            private void PlayerMoves(int step)
            {
                _budget = _configuredBudgets[step % _configuredBudgets.Length];
                for (var r = 0; r < Regions; r++)
                {
                    var inRing = _rng.NextDouble() < 0.5;
                    _regionTarget[r] = inRing ? Math.Min(RegionRuntimeCap, _rng.Next(8, 65)) : 0;
                    if (inRing) continue;
                    _regionTotal -= _regionBodies[r];
                    _regionBodies[r] = 0;
                }
                UnloadTiles(0.3);
            }

            private void UnloadTiles(double fraction)
            {
                for (var i = _popBodies.Count - 1; i >= 0; i--)
                {
                    if (_rng.NextDouble() < fraction) ReleaseAt(i);
                }
                _ambient -= (int)(_ambient * fraction);
            }

            private void TileLoads(int count)
            {
                for (var i = 0; i < count; i++) TryMaterialize(_rng.Next(Persons));
            }

            // A horde arrives: a quarter of its people already have a body (a dormant body that rose, a re-entry).
            private void HordeArrives(int count)
            {
                for (var i = 0; i < count; i++)
                {
                    var reRequest = _popBodies.Count > 0 && _rng.NextDouble() < 0.25;
                    TryMaterialize(reRequest ? _popBodies[_rng.Next(_popBodies.Count)] : _rng.Next(Persons));
                }
            }

            // ZombiePopulationMaterializer.TrySpawnTurned / TrySpawnDormant.
            private void TryMaterialize(int personId)
            {
                _bodiesPerId.TryGetValue(personId, out var bodies);
                if (bodies > 0) _result.liveReRequests++;
                if (!Is(Legacy.NoPopulationGuard) && !_ledger.CanMaterialize(personId, Active))
                {
                    _result.refusals++;
                    return;
                }
                if (bodies > 0) _result.doubleSpawns++;
                _bodiesPerId[personId] = bodies + 1;
                _ledger.MarkLive(personId, Body);
                _popBodies.Add(personId);
                _result.populationSpawns++;
            }

            // RegionZombieMaterializer.SpawnForRegion: per-region wanted, then GrantGlobal (pre-O5: no global ask).
            private void TopUpRegions()
            {
                for (var r = 0; r < Regions; r++)
                {
                    var wanted = Math.Min(SpawnsPerEvaluation, Math.Max(0, _regionTarget[r] - _regionBodies[r]));
                    var granted = Is(Legacy.RegionBypass) ? wanted : ZombieCap.Grant(Active, wanted, ManagerBudget());
                    _regionBodies[r] += granted;
                    _regionTotal += granted;
                    _result.regionSpawns += granted;
                }
            }

            // ZombieManager ambient waves: deficit against ActiveZombieCount, which counts every route's bodies.
            private void AmbientWave()
            {
                var spawned = Math.Min(SpawnsPerEvaluation, Math.Max(0, ManagerBudget() - Active));
                _ambient += spawned;
                _result.ambientSpawns += spawned;
            }

            private void Observe()
            {
                var active = Active;
                if (active > ZombieCap.HardCap) _result.capViolations++;
                _result.maxActive = Math.Max(_result.maxActive, active);
            }

            private void Kill()
            {
                if (_popBodies.Count > 0 && _rng.NextDouble() < 0.5) ReleaseAt(_rng.Next(_popBodies.Count));
                if (_ambient > 0 && _rng.NextDouble() < 0.3) _ambient--;
                var r = _rng.Next(Regions);
                if (_regionBodies[r] == 0 || _rng.NextDouble() >= 0.3) return;
                _regionBodies[r]--;
                _regionTotal--;
            }

            private void ReleaseAt(int index)
            {
                var id = _popBodies[index];
                _popBodies[index] = _popBodies[^1];
                _popBodies.RemoveAt(_popBodies.Count - 1);
                if (--_bodiesPerId[id] > 0) return;
                _bodiesPerId.Remove(id);
                _ledger.Release(id);
            }
        }
    }
}
