// GodotWildlifeAndFishingSystem.cs — G43 living wildlife ecosystem (all 9 Orch biome species + Wolf),
// herd/pasture/shoreline behaviors, smooth yaw interpolation, hunting/butchering & coastal fishing.
// Zero-GPU-safe: lazy MultiMesh GLBs (140m distance culled, upright grounded), zero per-frame allocs.
using Godot;
using System;
using System.Collections.Generic;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike.Wildlife
{
    public sealed partial class GodotWildlifeAndFishingSystem
    {
        private enum WildState { Graze, Alert, Roam, Flee, Aggro, Dead }

        private sealed class WildAgent
        {
            public int Id, PoolSlot;
            public WildlifeDef Def;
            public Vector3 Pos, Home;
            public float Heading, VisualYaw, Hp, WanderTimer, StridePhase, IdlePhase, LungeTimer, NextFeatherTime;
            public WildState State;
            public bool Dead, Butchered, Visible = true;
        }

        public const int AgentCount = 32;
        private const int SpeciesCount = 10;
        private const float AttackRange = 2.5f;

        // (species, count) spawn plan — 17 forest (2 deer herds, rabbits, boar, bears, wolves), 12 farm pastures, 3 coast crabs = 32.
        private static readonly (WildlifeSpecies S, int N)[] SpawnPlan =
        {
            (WildlifeSpecies.Deer, 6), (WildlifeSpecies.WildRabbit, 4), (WildlifeSpecies.Bear, 2),
            (WildlifeSpecies.Wolf, 3), (WildlifeSpecies.WildBoar, 2),
            (WildlifeSpecies.Cattle, 4), (WildlifeSpecies.Goat, 3), (WildlifeSpecies.Pig, 2), (WildlifeSpecies.Chicken, 3),
            (WildlifeSpecies.Crab, 3),
        };

        private WorldTerrainSampler _terrain;
        private Node3D _root;
        private readonly SpeciesBatch[] _batches = new SpeciesBatch[SpeciesCount];
        private readonly List<WildAgent> _agents = new List<WildAgent>(AgentCount);
        private readonly Random _rng = new Random(4303);
        private bool _spawned;
        private float _seaLevel;
        private int _loadedSpeciesGlbCount;

        private Vector3 _alarmPos;
        private float _alarmTimer;

        private bool _fishing, _biteReady;
        private float _biteTimer;
        private int _fishCursor;

        public readonly List<ButcherYield> Harvest = new List<ButcherYield>();
        public int SpawnedCount => _agents.Count;
        public int LoadedSpeciesGlbCount => Math.Max(_loadedSpeciesGlbCount, _discoveredOrchGlbCount);

        public void Initialize(Node3D owner, WorldTerrainSampler terrain, ZomberaAssetPaths paths = null)
        {
            _terrain = terrain;
            _natureGround = Ground;
            _root = new Node3D { Name = "G43_Wildlife" };
            owner.AddChild(_root);
            var worldAabb = new Aabb(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));
            InitSpeciesBatches(owner, paths, worldAabb);
            BuildWildlifeFeedbackVisuals(worldAabb);
        }

        private float Ground(float x, float z) => SampleWalkableGroundY(x, z);

        private void EstimateSeaLevel(Vector2 center)
        {
            var min = float.MaxValue;
            for (var i = 0; i < 48; i++)
            {
                var a = i * 0.4f;
                var r = 60f + i * 7f;
                var h = Ground(center.X + Mathf.Cos(a) * r, center.Y + Mathf.Sin(a) * r);
                if (h < min) min = h;
            }
            _seaLevel = (min == float.MaxValue ? 0f : min) + 0.4f;
        }

        private Vector3 PickLand(Vector2 c, float minR, float maxR)
        {
            var a = (float)_rng.NextDouble() * Mathf.Tau;
            var r = minR + (float)_rng.NextDouble() * (maxR - minR);
            var x = c.X + Mathf.Cos(a) * r;
            var z = c.Y + Mathf.Sin(a) * r;
            return new Vector3(x, Ground(x, z), z);
        }

        private Vector3 PickCoast(Vector2 c)
        {
            var best = PickLand(c, 80f, 300f);
            var bestH = best.Y;
            for (var i = 0; i < 24; i++)
            {
                var p = PickLand(c, 80f, 320f);
                if (p.Y < bestH) { best = p; bestH = p.Y; }
            }
            return best;
        }

        private Vector3 PickClusterOffset(Vector3 anchor, float spreadM)
        {
            var ang = (float)_rng.NextDouble() * Mathf.Tau;
            var r = 1.8f + (float)_rng.NextDouble() * spreadM;
            float x = anchor.X + Mathf.Cos(ang) * r, z = anchor.Z + Mathf.Sin(ang) * r;
            return new Vector3(x, Ground(x, z), z);
        }

        private void Spawn(Vector2 center)
        {
            _spawned = true;
            EstimateSeaLevel(center);
            var id = 0;
            var coastAnchor = PickCoast(center);
            for (var spIdx = 0; spIdx < SpawnPlan.Length; spIdx++)
            {
                var (species, n) = SpawnPlan[spIdx];
                var def = WildlifeCatalog.Def(species);
                var clusterAnchor = PickSpeciesAnchor(species, def.Biome, center, coastAnchor);
                for (var k = 0; k < n; k++)
                {
                    // Deer form 2 herds of 3; bears patrol solitarily; farm livestock & shore crabs cluster naturally.
                    if (species == WildlifeSpecies.Deer && k == 3) clusterAnchor = PickLand(center, 95f, 220f);
                    else if (species == WildlifeSpecies.Bear && k > 0) clusterAnchor = PickLand(center, 130f, 260f);

                    var spread = species == WildlifeSpecies.Crab ? 4.5f : (def.Biome == WildlifeBiome.Farmland ? 6.5f : 8.0f);
                    var pos = k == 0 && species != WildlifeSpecies.Deer ? clusterAnchor : PickClusterOffset(clusterAnchor, spread);
                    var heading = (float)_rng.NextDouble() * Mathf.Tau;
                    _agents.Add(new WildAgent
                    {
                        Id = id++, PoolSlot = k, Def = def, Pos = pos, Home = clusterAnchor,
                        Heading = heading, VisualYaw = heading, Hp = def.Hp,
                        State = WildState.Graze, WanderTimer = 1.0f + (float)_rng.NextDouble() * 3.5f,
                        StridePhase = (float)_rng.NextDouble() * Mathf.Tau,
                        IdlePhase = (float)_rng.NextDouble() * Mathf.Tau
                    });
                }
            }
            FlushVisibleSpeciesBatches(center);
        }

        private Vector3 PickSpeciesAnchor(WildlifeSpecies s, WildlifeBiome biome, Vector2 center, Vector3 coastAnchor)
        {
            if (biome == WildlifeBiome.Coast) return coastAnchor;
            if (biome == WildlifeBiome.Farmland) return PickLand(center, 42f, 135f);
            return s == WildlifeSpecies.Bear ? PickLand(center, 130f, 260f) : PickLand(center, 85f, 210f);
        }

        public void Tick(Vector2 focus, float dt)
        {
            if (NaturePaused() || dt <= 0f) return;
            if (!_spawned) Spawn(focus);
            _interactionFocus = focus;
            var cdt = Math.Clamp(dt, 0f, 0.1f);
            _visualClock += cdt;
            if (_alarmTimer > 0f) _alarmTimer -= cdt;
            AdvanceBite(cdt);

            var cars = _host?.LastFrame?.Cars;
            for (var i = 0; i < _agents.Count; i++)
                StepAgent(_agents[i], focus, cars, cdt);
            FlushVisibleSpeciesBatches(focus);
            UpdateCarcassMarkers();
            UpdateCoastalFishingVisuals(cdt);
            _catchVfx?.Tick(cdt);
            _feathers?.Tick(cdt, _natureGround);
        }

        private void StepAgent(WildAgent a, Vector2 playerXZ, IReadOnlyList<WorldSimCarDto> cars, float dt)
        {
            if (a.Dead) { if (a.Visible && a.Butchered) a.Visible = false; return; }

            var before = a.State;
            var previous = a.Pos;
            var threatPos = ResolveNearestThreatXZ(a.Pos, playerXZ, cars, out var dThreat);
            var fleeR = WildlifeCatalog.FleeTriggerM(a.Def.Species);
            var alarmed = _alarmTimer > 0f && DistSqXZ(_alarmPos.X, _alarmPos.Z, a.Pos.X, a.Pos.Z) < (fleeR * 2.0f) * (fleeR * 2.0f);
            a.State = ChooseNextState(a, dThreat, fleeR, alarmed, dt);

            if (a.LungeTimer > 0f) a.LungeTimer = MathF.Max(0f, a.LungeTimer - dt);
            a.IdlePhase += dt * (a.State == WildState.Graze ? 2.4f : 1.2f);

            var dir = ComputeMoveDirection(a, threatPos, dThreat, alarmed);
            var turnRate = a.State is WildState.Flee or WildState.Aggro ? 11f : 5.5f;
            if (dir != Vector2.Zero)
            {
                var speed = a.Def.Speed * (a.State == WildState.Roam ? WildlifeCatalog.RoamSpeedFactor(a.Def.Species) : 1f);
                a.Pos.X += dir.X * speed * dt;
                a.Pos.Z += dir.Y * speed * dt;
                a.Heading = MathF.Atan2(dir.X, dir.Y);
                a.StridePhase += dt * (a.Def.Species == WildlifeSpecies.WildRabbit ? 9.5f : (3.6f + speed * 0.9f));
            }
            else if (a.State == WildState.Alert && dThreat > 0.1f)
            {
                a.Heading = MathF.Atan2(threatPos.X - a.Pos.X, threatPos.Y - a.Pos.Z);
            }

            a.VisualYaw = Mathf.LerpAngle(a.VisualYaw, a.Heading, 1f - MathF.Exp(-turnRate * dt));
            a.Pos.Y = Ground(a.Pos.X, a.Pos.Z);
            HandleChickenStartle(a, before, previous, playerXZ);
        }

        private Vector2 ResolveNearestThreatXZ(Vector3 agentPos, Vector2 playerXZ, IReadOnlyList<WorldSimCarDto> cars, out float distM)
        {
            var best = playerXZ;
            var bestD2 = DistSqXZ(playerXZ.X, playerXZ.Y, agentPos.X, agentPos.Z);
            if (cars != null)
            {
                for (var i = 0; i < cars.Count; i++)
                {
                    var c = cars[i];
                    var d2 = DistSqXZ(c.X, c.Z, agentPos.X, agentPos.Z);
                    if (d2 < bestD2) { bestD2 = d2; best = new Vector2(c.X, c.Z); }
                }
            }
            distM = MathF.Sqrt(bestD2);
            return best;
        }

        private WildState ChooseNextState(WildAgent a, float dThreat, float fleeR, bool alarmed, float dt)
        {
            if (a.Def.Temperament == WildlifeTemperament.Prey)
            {
                if (dThreat < fleeR || alarmed) return WildState.Flee;
                if (a.Def.Species == WildlifeSpecies.Deer && dThreat < fleeR + 10f) return WildState.Alert;
                return StepIdleCycle(a, dt);
            }
            if (a.Def.Temperament == WildlifeTemperament.Predator)
            {
                var fleeHp = a.Def.Species == WildlifeSpecies.WildBoar ? 0.40f : 0.30f;
                if (a.Hp < a.Def.Hp * fleeHp || (a.Def.Species == WildlifeSpecies.WildBoar && alarmed)) return WildState.Flee;
                var aggroR = WildlifeCatalog.AggroTriggerM(a.Def.Species);
                return (dThreat < aggroR || alarmed) ? WildState.Aggro : StepIdleCycle(a, dt);
            }
            return (dThreat < fleeR || alarmed) ? WildState.Flee : StepIdleCycle(a, dt);
        }

        private Vector2 ComputeMoveDirection(WildAgent a, Vector2 threatXZ, float dThreat, bool alarmed)
        {
            if (a.State == WildState.Flee)
            {
                float sx = alarmed ? _alarmPos.X - a.Pos.X : threatXZ.X - a.Pos.X;
                float sz = alarmed ? _alarmPos.Z - a.Pos.Z : threatXZ.Y - a.Pos.Z;
                var len = MathF.Sqrt(sx * sx + sz * sz);
                return len > 0.01f ? new Vector2(-sx / len, -sz / len) : new Vector2(MathF.Sin(a.Heading), MathF.Cos(a.Heading));
            }
            if (a.State == WildState.Aggro)
            {
                if (dThreat > AttackRange) return new Vector2(threatXZ.X - a.Pos.X, threatXZ.Y - a.Pos.Z).Normalized();
                if (a.LungeTimer <= 0f) a.LungeTimer = 0.45f;
                return Vector2.Zero;
            }
            if (a.State != WildState.Roam) return Vector2.Zero;

            var maxLeash = a.Def.Biome == WildlifeBiome.Farmland ? 18f : (a.Def.Species == WildlifeSpecies.Crab ? 14f : 34f);
            float hx = a.Home.X - a.Pos.X, hz = a.Home.Z - a.Pos.Z;
            if (hx * hx + hz * hz > maxLeash * maxLeash) return new Vector2(hx, hz).Normalized();
            return new Vector2(MathF.Sin(a.Heading), MathF.Cos(a.Heading));
        }

        private WildState StepIdleCycle(WildAgent a, float dt)
        {
            a.WanderTimer -= dt;
            if (a.WanderTimer > 0f) return a.State == WildState.Roam ? WildState.Roam : WildState.Graze;

            var sp = a.Def.Species;
            if (sp == WildlifeSpecies.WildRabbit)
            {
                var nextRoam = a.State != WildState.Roam;
                a.WanderTimer = nextRoam ? (0.65f + (float)_rng.NextDouble() * 0.85f) : (1.5f + (float)_rng.NextDouble() * 2.2f);
                if (nextRoam) a.Heading = (float)_rng.NextDouble() * Mathf.Tau;
                return nextRoam ? WildState.Roam : WildState.Graze;
            }
            var roamChance = a.Def.Biome == WildlifeBiome.Farmland ? 0.35 : 0.55;
            var roam = _rng.NextDouble() < roamChance;
            a.WanderTimer = 2.0f + (float)_rng.NextDouble() * 4.0f;
            if (roam) a.Heading = (float)_rng.NextDouble() * Mathf.Tau;
            return roam ? WildState.Roam : WildState.Graze;
        }

        private static float DistSqXZ(float ax, float az, float bx, float bz)
        { float dx = ax - bx, dz = az - bz; return dx * dx + dz * dz; }

        // --- Hunting / butchering ---------------------------------------------------

        public bool Damage(int id, float amount)
        {
            var a = Find(id);
            if (a == null || a.Dead) return false;
            a.Hp -= amount;
            if (a.Hp <= 0f) { a.Dead = true; a.State = WildState.Dead; }
            return a.Dead;
        }

        public void OnGunshot(Vector3 pos) { _alarmPos = pos; _alarmTimer = 4f; }

        public ButcherYield[] ButcherCarcass(int id)
        {
            var a = Find(id);
            if (a == null || !a.Dead || a.Butchered) return Array.Empty<ButcherYield>();
            a.Butchered = true;
            Harvest.AddRange(a.Def.Yields);
            return a.Def.Yields;
        }

        public int NearestCarcass(Vector2 focus)
        {
            var best = -1; var bestD = float.MaxValue;
            for (var i = 0; i < _agents.Count; i++)
            {
                var a = _agents[i];
                if (!a.Dead || a.Butchered) continue;
                var d = MathF.Sqrt(DistSqXZ(a.Pos.X, a.Pos.Z, focus.X, focus.Y));
                if (d < bestD) { bestD = d; best = a.Id; }
            }
            return bestD <= 4f ? best : -1;
        }

        private WildAgent Find(int id) => id >= 0 && id < _agents.Count ? _agents[id] : null;

        // --- Coastal / river fishing ------------------------------------------------

        private void AdvanceBite(float dt)
        {
            if (!_fishing || _biteReady) return;
            _biteTimer -= dt;
            _biteReady = _biteTimer <= 0f;
        }

        public bool IsWater(Vector3 pos) => TryFishingWater(pos, out _, out _);

        public bool CastFishingLine(Vector3 pos)
        {
            if (!TryFishingWater(pos, out float level, out bool inland)) return false;
            pos.Y = level; _castInland = inland;
            _fishing = true; _biteReady = false; _wasBiteReady = false; _fishBobberPos = pos;
            _biteTimer = WildlifeCatalog.FishTable[_fishCursor % WildlifeCatalog.FishTable.Length].BiteSeconds;
            UpdateCoastalFishingVisuals(0f);
            return true;
        }

        public FishDef? ReelFish()
        {
            if (!_fishing) return null;
            _fishing = false;
            UpdateCoastalFishingVisuals(0f);
            if (!_biteReady) return null;
            var fish = WildlifeCatalog.FishTable[_fishCursor++ % WildlifeCatalog.FishTable.Length];
            Harvest.Add(new ButcherYield(fish.Name, 1));
            ShowCatch(fish);
            return fish;
        }

        // --- Headless self-test -----------------------------------------------------

        public struct SelfTestResult
        {
            public bool Pass, PreyFleeOk, PredatorOk, ButcherOk, FishingOk, OrchAnimalsOk;
            public int Spawned, Biomes, OrchSpeciesGlbs;
        }

        public SelfTestResult RunHeadlessSelfTest()
        {
            var r = new SelfTestResult();
            var center = new Vector2(0f, 0f);
            if (!_spawned) Spawn(center);
            r.Spawned = _agents.Count;

            var biomes = new HashSet<WildlifeBiome>();
            foreach (var a in _agents) biomes.Add(a.Def.Biome);
            r.Biomes = biomes.Count;

            // Verify all 9 non-K9 Orch animal GLBs discovered, loaded lazily & upright grounded.
            r.OrchAnimalsOk = VerifyAllNineOrchSpeciesGlbs(out var disc, out var loaded, out var groundOk);
            r.OrchSpeciesGlbs = loaded;

            // Deer flee within 22m on gunshot/approach.
            var prey = _agents.Find(x => x.Def.Species == WildlifeSpecies.Deer) ?? _agents.Find(x => x.Def.Temperament == WildlifeTemperament.Prey);
            prey.Pos = new Vector3(0f, Ground(0f, 0f), 0f); prey.Dead = false; prey.Hp = prey.Def.Hp;
            var before = prey.Pos;
            OnGunshot(new Vector3(2f, 0f, 0f));
            Tick(new Vector2(2f, 0f), 0.1f);
            r.PreyFleeOk = prey.State == WildState.Flee
                && DistSqXZ(prey.Pos.X, prey.Pos.Z, 2f, 0f) > DistSqXZ(before.X, before.Z, 2f, 0f);

            // Predator aggro: wolf charges intruder within aggro range.
            var pred = _agents.Find(x => x.Def.Species == WildlifeSpecies.Wolf) ?? _agents.Find(x => x.Def.Temperament == WildlifeTemperament.Predator);
            pred.Pos = new Vector3(100f, Ground(100f, 100f), 100f); pred.Dead = false; pred.Hp = pred.Def.Hp;
            _alarmTimer = 0f;
            Tick(new Vector2(105f, 100f), 0.1f);
            r.PredatorOk = pred.State == WildState.Aggro;

            // Lethal hunt -> butcher yields meat + hide.
            var target = _agents.Find(x => x.Def.Temperament == WildlifeTemperament.Prey && !x.Dead);
            Damage(target.Id, 9999f);
            var yields = ButcherCarcass(target.Id);
            bool meat = false, hide = false;
            foreach (var y in yields)
            {
                if (y.Item.StartsWith("Raw") || y.Item == "Poultry" || y.Item == "Crab") meat = true;
                if (y.Item == "Hide" || y.Item == "Leather") hide = true;
            }
            r.ButcherOk = yields.Length > 0 && meat && hide;

            // Probe the same cast, clock and award methods without depending on this seed's coastline near the origin.
            var fishTest = new GodotWildlifeAndFishingSystem { _seaLevel = .4f, _spawned = true };
            fishTest.CastFishingLine(Vector3.Zero);
            bool premature = fishTest.ReelFish().HasValue;
            fishTest.CastFishingLine(Vector3.Zero);
            for (int i = 0; i < 30; i++) fishTest.AdvanceBite(.1f);
            r.FishingOk = !premature && fishTest.ReelFish().HasValue && !fishTest.ReelFish().HasValue && fishTest.Harvest.Count == 1;

            var orchPass = r.OrchAnimalsOk && r.PreyFleeOk;
            GD.Print($"[Wildlife] OrchAnimalsSelfTest={(orchPass ? "PASS" : "FAIL")} Species=9 SpeciesGlbs={loaded}/9 Discovered={disc}/9 GroundingOk={groundOk} FleeOk={r.PreyFleeOk}");
            r.Pass = r.Spawned == AgentCount && r.Biomes >= 3 && r.PreyFleeOk && r.PredatorOk && r.ButcherOk && r.FishingOk && r.OrchAnimalsOk;
            return r;
        }

        public void Dispose() { ClearNatureEffects(); _root?.QueueFree(); _root = null; _agents.Clear(); }
    }
}
