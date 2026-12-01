// GodotWildlifeAndFishingSystem.cs — G43 living wildlife ecosystem, hunting/butchering & coastal fishing.
// Zero-GPU-safe: batched MultiMesh (CastShadow Off, SrgbToLinear colors), no per-frame allocation.
using Godot;
using System;
using System.Collections.Generic;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike.Wildlife
{
    public sealed partial class GodotWildlifeAndFishingSystem
    {
        private enum WildState { Graze, Roam, Flee, Aggro, Dead }

        private sealed class WildAgent
        {
            public int Id;
            public int PoolSlot;
            public WildlifeDef Def;
            public Vector3 Pos, Home;
            public float Heading, Hp, WanderTimer, StridePhase, IdlePhase, LungeTimer;
            public WildState State;
            public bool Dead, Butchered, Visible = true;
        }

        private sealed class SpeciesBatch
        {
            public MultiMesh Mesh;
            public bool UsesGlb;
            public int Count;
        }

        public const int AgentCount = 32;
        private const int SpeciesCount = 10;
        private const float FleeRadius = 28f, LivestockShy = 8f, PredatorAggro = 24f, AttackRange = 2.5f;

        // (species, count) spawn plan — 17 forest, 12 farm, 3 coast = 32, all 3 biomes present.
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

        // Threat raised by a gunshot (loud, large radius, decays).
        private Vector3 _alarmPos;
        private float _alarmTimer;

        // Fishing state.
        private bool _fishing, _biteReady;
        private float _biteTimer;
        private int _fishCursor;

        public readonly List<ButcherYield> Harvest = new List<ButcherYield>();
        public int SpawnedCount => _agents.Count;
        public int LoadedSpeciesGlbCount => _loadedSpeciesGlbCount;

        public void Initialize(Node3D owner, WorldTerrainSampler terrain, ZomberaAssetPaths paths = null)
        {
            _terrain = terrain;
            _root = new Node3D { Name = "G43_Wildlife" };
            owner.AddChild(_root);
            _loadedSpeciesGlbCount = 0;

            var fallbackMesh = new CapsuleMesh { Radius = 0.35f, Height = 1.1f, RadialSegments = 6, Rings = 2 };
            var fallbackMat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.75f, Metallic = 0f };
            var worldAabb = new Aabb(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));

            foreach (var (species, count) in SpawnPlan)
            {
                var glbId = WildlifeCatalog.GlbIdFor(species);
                var heightM = WildlifeCatalog.TargetHeightM(species);
                var hasGlb = GodotBoughtGlbLoader.TryGetNormalizedMesh(paths, "animals", glbId, heightM, out var glbMesh);
                if (hasGlb) _loadedSpeciesGlbCount++;

                var mm = new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                    UseColors = !hasGlb,
                    InstanceCount = count,
                    VisibleInstanceCount = 0,
                    Mesh = hasGlb ? glbMesh : fallbackMesh,
                };
                RenderingServer.MultimeshSetCustomAabb(mm.GetRid(), worldAabb);
                var mmi = new MultiMeshInstance3D
                {
                    Name = $"Wildlife_{glbId}",
                    Multimesh = mm,
                    CustomAabb = worldAabb,
                    ExtraCullMargin = 4096f,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                };
                if (!hasGlb) mmi.MaterialOverride = fallbackMat;
                _root.AddChild(mmi);
                _batches[(int)species] = new SpeciesBatch { Mesh = mm, UsesGlb = hasGlb, Count = count };
            }
            BuildWildlifeFeedbackVisuals(worldAabb);
        }

        private float Ground(float x, float z) => _terrain?.Sample(x, z) ?? 0f;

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
            // Search rings for the lowest point near sea level — the shoreline.
            var best = PickLand(c, 80f, 300f);
            var bestH = best.Y;
            for (var i = 0; i < 24; i++)
            {
                var p = PickLand(c, 80f, 320f);
                if (p.Y < bestH) { best = p; bestH = p.Y; }
            }
            return best;
        }

        private void Spawn(Vector2 center)
        {
            _spawned = true;
            EstimateSeaLevel(center);
            var id = 0;
            foreach (var (species, n) in SpawnPlan)
            {
                var def = WildlifeCatalog.Def(species);
                var batch = _batches[(int)species];
                for (var k = 0; k < n; k++)
                {
                    var pos = def.Biome == WildlifeBiome.Coast ? PickCoast(center)
                            : def.Biome == WildlifeBiome.Farmland ? PickLand(center, 40f, 160f)
                            : PickLand(center, 120f, 360f);
                    var agent = new WildAgent
                    {
                        Id = id++, PoolSlot = k, Def = def, Pos = pos, Home = pos,
                        Heading = (float)_rng.NextDouble() * Mathf.Tau, Hp = def.Hp,
                        State = WildState.Graze, WanderTimer = (float)_rng.NextDouble() * 3f,
                        StridePhase = (float)_rng.NextDouble() * Mathf.Tau,
                        IdlePhase = (float)_rng.NextDouble() * Mathf.Tau
                    };
                    _agents.Add(agent);
                    if (batch?.Mesh != null && !batch.UsesGlb)
                        batch.Mesh.SetInstanceColor(k, def.Tint.SrgbToLinear());
                    WriteInstance(agent);
                }
                if (batch?.Mesh != null)
                {
                    batch.Mesh.VisibleInstanceCount = n;
                    if (batch.UsesGlb) GodotBoughtGlbLoader.RecordBatchInstances(n);
                }
            }
        }

        public void Tick(Vector2 focus, float dt)
        {
            if (!_spawned) Spawn(focus);
            _visualClock += MathF.Max(0f, dt);
            if (_alarmTimer > 0f) _alarmTimer -= dt;
            if (_fishing && !_biteReady) { _biteTimer -= dt; if (_biteTimer <= 0f) _biteReady = true; }

            var player = new Vector3(focus.X, 0f, focus.Y);
            for (var i = 0; i < _agents.Count; i++)
                StepAgent(_agents[i], player, dt, i);
            UpdateCarcassMarkers();
            UpdateCoastalFishingVisuals(dt);
        }

        private void StepAgent(WildAgent a, Vector3 player, float dt, int index)
        {
            if (a.Dead)
            {
                if (a.Visible && a.Butchered) { HideInstance(a); a.Visible = false; }
                return;
            }

            var toPlayer = new Vector2(player.X - a.Pos.X, player.Z - a.Pos.Z);
            var dPlayer = toPlayer.Length();
            var alarmed = _alarmTimer > 0f &&
                          new Vector2(_alarmPos.X - a.Pos.X, _alarmPos.Z - a.Pos.Z).Length() < FleeRadius * 1.8f;

            switch (a.Def.Temperament)
            {
                case WildlifeTemperament.Prey:
                    a.State = (dPlayer < FleeRadius || alarmed) ? WildState.Flee : Idle(a, dt);
                    break;
                case WildlifeTemperament.Predator:
                    var wounded = a.Hp < a.Def.Hp * 0.30f;
                    a.State = wounded ? WildState.Flee : ((dPlayer < PredatorAggro || alarmed) ? WildState.Aggro : Idle(a, dt));
                    break;
                default:
                    a.State = dPlayer < LivestockShy ? WildState.Flee : Idle(a, dt);
                    break;
            }

            if (a.LungeTimer > 0f) a.LungeTimer = MathF.Max(0f, a.LungeTimer - dt);
            a.IdlePhase += dt * (a.State == WildState.Graze ? 2.4f : 1.1f);

            var dir = Vector2.Zero;
            if (a.State == WildState.Flee && (dPlayer > 0.01f || alarmed))
            {
                var src = alarmed ? new Vector2(_alarmPos.X - a.Pos.X, _alarmPos.Z - a.Pos.Z) : toPlayer;
                dir = (-src).Normalized();
            }
            else if (a.State == WildState.Aggro)
            {
                if (dPlayer > AttackRange) dir = toPlayer.Normalized();
                else if (a.LungeTimer <= 0f) a.LungeTimer = 0.45f;
            }
            else if (a.State == WildState.Roam)
            {
                dir = new Vector2(Mathf.Cos(a.Heading), Mathf.Sin(a.Heading));
                if (new Vector2(a.Pos.X - a.Home.X, a.Pos.Z - a.Home.Z).Length() > 40f)
                    dir = new Vector2(a.Home.X - a.Pos.X, a.Home.Z - a.Pos.Z).Normalized();
            }

            if (dir != Vector2.Zero)
            {
                var speed = a.Def.Speed * (a.State == WildState.Graze ? 0.3f : 1f);
                a.Pos.X += dir.X * speed * dt;
                a.Pos.Z += dir.Y * speed * dt;
                a.Heading = Mathf.Atan2(dir.X, dir.Y);
                a.StridePhase += dt * (3.5f + speed * 0.9f);
            }
            a.Pos.Y = Ground(a.Pos.X, a.Pos.Z);
            WriteInstance(a);
        }

        private WildState Idle(WildAgent a, float dt)
        {
            a.WanderTimer -= dt;
            if (a.WanderTimer <= 0f)
            {
                a.WanderTimer = 2f + (float)_rng.NextDouble() * 4f;
                a.Heading = (float)_rng.NextDouble() * Mathf.Tau;
                return WildState.Roam;
            }
            return a.State == WildState.Roam ? WildState.Roam : WildState.Graze;
        }

        private void WriteInstance(WildAgent a)
        {
            var batch = _batches[(int)a.Def.Species];
            if (batch?.Mesh == null) return;
            var lungeAlpha = a.LungeTimer > 0f ? MathF.Sin((a.LungeTimer / 0.45f) * MathF.PI) : 0f;
            var grazePitch = a.State == WildState.Graze ? (0.14f + 0.12f * MathF.Sin(a.IdlePhase)) : 0f;
            var pitch = grazePitch - lungeAlpha * 0.24f;
            var basis = new Basis(Vector3.Up, a.Heading) * new Basis(Vector3.Right, pitch);
            var lungeFwd = lungeAlpha * 0.35f;
            var yOff = batch.UsesGlb ? (MathF.Abs(MathF.Sin(a.StridePhase)) * 0.04f + lungeAlpha * 0.08f) : 0.55f;
            var pos = a.Pos + new Vector3(MathF.Sin(a.Heading) * lungeFwd, yOff, MathF.Cos(a.Heading) * lungeFwd);
            batch.Mesh.SetInstanceTransform(a.PoolSlot, new Transform3D(basis, pos));
        }

        private void HideInstance(WildAgent a)
        {
            var batch = _batches[(int)a.Def.Species];
            if (batch?.Mesh == null) return;
            batch.Mesh.SetInstanceTransform(a.PoolSlot, new Transform3D(Basis.Identity, new Vector3(0f, -9999f, 0f)));
        }

        // --- Hunting / butchering ---------------------------------------------------

        public bool Damage(int id, float amount)
        {
            var a = Find(id);
            if (a == null || a.Dead) return false;
            a.Hp -= amount;
            if (a.Hp <= 0f) { a.Dead = true; a.State = WildState.Dead; }
            return a.Dead;
        }

        public void OnGunshot(Vector3 pos)
        {
            _alarmPos = pos;
            _alarmTimer = 4f;
        }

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
            foreach (var a in _agents)
            {
                if (!a.Dead || a.Butchered) continue;
                var d = new Vector2(a.Pos.X - focus.X, a.Pos.Z - focus.Y).Length();
                if (d < bestD) { bestD = d; best = a.Id; }
            }
            return bestD <= 4f ? best : -1;
        }

        private WildAgent Find(int id) => id >= 0 && id < _agents.Count ? _agents[id] : null;

        // --- Coastal / river fishing ------------------------------------------------

        public bool IsWater(Vector3 pos)
        {
            var depth = _seaLevel - Ground(pos.X, pos.Z);
            return depth >= 0f && depth <= 2.5f; // shallow shoreline / pier-reachable
        }

        public bool CastFishingLine(Vector3 pos)
        {
            if (!IsWater(pos)) return false;
            _fishing = true;
            _biteReady = false;
            _wasBiteReady = false;
            _fishBobberPos = pos;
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
            return fish;
        }

        // --- Headless self-test -----------------------------------------------------

        public struct SelfTestResult
        {
            public bool Pass, PreyFleeOk, PredatorOk, ButcherOk, FishingOk;
            public int Spawned, Biomes;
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

            // Prey flee: park a deer, fire a gunshot next to it, tick, expect it to flee outward.
            var prey = _agents.Find(x => x.Def.Temperament == WildlifeTemperament.Prey);
            prey.Pos = new Vector3(0f, Ground(0f, 0f), 0f); prey.Dead = false; prey.Hp = prey.Def.Hp;
            var before = prey.Pos;
            OnGunshot(new Vector3(2f, 0f, 0f));
            Tick(new Vector2(2f, 0f), 0.5f);
            r.PreyFleeOk = prey.State == WildState.Flee &&
                           new Vector2(prey.Pos.X, prey.Pos.Z).DistanceTo(new Vector2(2f, 0f)) >
                           new Vector2(before.X, before.Z).DistanceTo(new Vector2(2f, 0f));

            // Predator aggro: a wolf should charge an intruder standing on it.
            var pred = _agents.Find(x => x.Def.Temperament == WildlifeTemperament.Predator);
            pred.Pos = new Vector3(100f, Ground(100f, 100f), 100f); pred.Dead = false; pred.Hp = pred.Def.Hp;
            _alarmTimer = 0f;
            Tick(new Vector2(105f, 100f), 0.5f);
            r.PredatorOk = pred.State == WildState.Aggro;

            // Lethal hunt -> butcher yields meat + hide.
            var target = _agents.Find(x => x.Def.Temperament == WildlifeTemperament.Prey && !x.Dead);
            Damage(target.Id, 9999f);
            var yields = ButcherCarcass(target.Id);
            var meat = false; var hide = false;
            foreach (var y in yields)
            {
                if (y.Item.StartsWith("Raw") || y.Item == "Poultry" || y.Item == "Crab") meat = true;
                if (y.Item == "Hide" || y.Item == "Leather") hide = true;
            }
            r.ButcherOk = yields.Length > 0 && meat && hide;

            // Coastal fishing: find a submerged point, cast, let the bite window elapse, reel.
            var wx = 0f; var wz = 0f; var found = false;
            for (var i = 0; i < 64 && !found; i++)
            {
                var a = i * 0.5f; var rr = 40f + i * 6f;
                var tx = Mathf.Cos(a) * rr; var tz = Mathf.Sin(a) * rr;
                if (IsWater(new Vector3(tx, 0f, tz))) { wx = tx; wz = tz; found = true; }
            }
            if (found && CastFishingLine(new Vector3(wx, 0f, wz)))
            {
                Tick(new Vector2(wx, wz), 4f);
                r.FishingOk = ReelFish().HasValue;
            }

            r.Pass = r.Spawned == AgentCount && r.Biomes >= 3 &&
                     r.PreyFleeOk && r.PredatorOk && r.ButcherOk && r.FishingOk;
            return r;
        }

        public void Dispose()
        {
            _root?.QueueFree();
            _root = null;
            _agents.Clear();
        }
    }
}
