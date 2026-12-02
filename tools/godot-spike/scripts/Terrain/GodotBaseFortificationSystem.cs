// GodotBaseFortificationSystem.cs — Milestone G11: Generator-powered perimeter floodlight towers
// (SpotLight3D, LightVolumetricFogEnergy=0, ShadowEnabled=false) wired live to Tier-1 PlaytestHost
// PowerNodes, destructible wooden plank shelter/bunker barricades, and trench/moat/stake siege rules.

using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike
{
    public sealed class SiegeTestOutcome
    {
        public bool Ok { get; init; }
        public float TrenchSlowFactor { get; init; }
        public int SlowedZombies { get; init; }
        public int StakeHits { get; init; }
        public float TotalStakeDamage { get; init; }
        public float StakeDurability { get; init; }
        public float SandbagCoverBonus { get; init; }
        public float BarricadeHp { get; init; }
        public int BarricadePlanks { get; init; }
        public bool FloodlightsPowered { get; init; }
    }

    public sealed class GodotBaseFortificationSystem
    {
        public const float TrenchSlowFactor = 0.48f, TrenchDeltaThreshold = -0.60f;
        public const float StakeContactDamage = 18.0f, StakeWearPerHit = 12.0f, SandbagCoverBonus = 0.45f;

        private sealed class FloodlightTower { public Node3D Root; public MeshInstance3D LensA, LensB; public SpotLight3D Spot; }
        private sealed class PlankBarricade
        {
            public Node3D Root; public MeshInstance3D[] Planks; public CollisionShape3D Collider;
            public float X, Z, YawDeg, Hp = 100f;
            public int VisiblePlanks => Math.Clamp((int)MathF.Ceiling(Hp / 25f), 0, 4);
        }

        private readonly List<FloodlightTower> _towers = new(8);
        private readonly List<PlankBarricade> _barricades = new(8);
        private Node3D _root, _generatorNode;
        private MeshInstance3D _generatorLed;
        private MultiMesh _cableMm;
        private MultiMeshInstance3D _cableNode;
        private GameSimWorldHost _simHost;
        private GodotLandscapingController _landscaping;
        private StandardMaterial3D _matSteel, _matGenYellow, _matLensOn, _matLensOff, _matLedOn, _matLedOff, _matPlank, _matPlankChipped, _matCleat, _matCone;
        private readonly GodotBaseDebrisChunks _debris = new();
        private readonly GodotBaseBuildPreviewGhost _ghost = new();

        private string _generatorNodeId = "";
        private bool _isPowered = true, _powerToggleOk, _stakeDamageOk, _hasDeployedPerimeter;
        private float _stakeDurability = 100f, _lastSupplyWatts, _lastDemandWatts;
        private float _depTrenchX, _depTrenchZ, _depBunkerX, _depBunkerZ;

        public bool IsInitialized => _root != null;
        public int FloodlightCount => _towers.Count;
        public int BarricadeCount => _barricades.Count;
        public bool IsPowered => _isPowered;
        public string GeneratorNodeId => _generatorNodeId;
        public float StakeDurability => _stakeDurability;
        public float PowerSupplyWatts => _lastSupplyWatts;
        public float PowerDemandWatts => _lastDemandWatts;
        public bool PowerToggleOk => _powerToggleOk;
        public bool StakeDamageOk => _stakeDamageOk;
        public float LastBarricadeHp => _barricades.Count > 0 ? _barricades[_barricades.Count - 1].Hp : 0f;
        public int LastBarricadePlanks => _barricades.Count > 0 ? _barricades[_barricades.Count - 1].VisiblePlanks : 0;

        public void CopyFloodlightPositions(List<Vector2> dest)
        {
            for (var i = 0; i < _towers.Count; i++)
                if (_towers[i].Root != null && GodotObject.IsInstanceValid(_towers[i].Root))
                    dest.Add(new Vector2(_towers[i].Root.Position.X, _towers[i].Root.Position.Z));
        }

        public void Initialize(Node3D parent, GameSimWorldHost simHost, GodotLandscapingController landscaping)
        {
            _simHost = simHost; _landscaping = landscaping;
            _root = new Node3D { Name = "BaseFortifications" };
            parent.AddChild(_root);
            EnsureMaterials(); SyncFromPowerGrid();
            EnsureCableBatch();
            _debris.Initialize(_root);
            _ghost.Initialize(_root, new Vector3(2.5f, 1.4f, 0.5f));
        }

        public void Tick(float dt) => _debris.Tick(dt);

        public void ClearAll()
        {
            for (var i = 0; i < _towers.Count; i++)
                if (_towers[i].Root != null && GodotObject.IsInstanceValid(_towers[i].Root)) _towers[i].Root.QueueFree();
            for (var i = 0; i < _barricades.Count; i++)
                if (_barricades[i].Root != null && GodotObject.IsInstanceValid(_barricades[i].Root)) _barricades[i].Root.QueueFree();
            if (_generatorNode != null && GodotObject.IsInstanceValid(_generatorNode)) _generatorNode.QueueFree();
            _towers.Clear(); _barricades.Clear(); _generatorNode = null; _generatorLed = null; _stakeDurability = 100f; _hasDeployedPerimeter = false;
            if (_cableMm != null) _cableMm.VisibleInstanceCount = 0;
        }

        public SavedFortificationStateDto ExportState()
        {
            var dto = new SavedFortificationStateDto
            {
                HasDeployedPerimeter = _hasDeployedPerimeter, TrenchX = _depTrenchX, TrenchZ = _depTrenchZ,
                BunkerX = _depBunkerX, BunkerZ = _depBunkerZ, IsPowered = _isPowered, StakeDurability = _stakeDurability
            };
            for (var i = 0; i < _barricades.Count; i++)
                dto.Barricades.Add(new SavedBarricadeDto { X = _barricades[i].X, Z = _barricades[i].Z, YawDeg = _barricades[i].YawDeg, Hp = _barricades[i].Hp });
            return dto;
        }

        public void RestoreState(SavedFortificationStateDto state)
        {
            if (state == null || _root == null) return;
            ClearAll();
            if (state.HasDeployedPerimeter)
            {
                _hasDeployedPerimeter = true;
                _depTrenchX = state.TrenchX; _depTrenchZ = state.TrenchZ; _depBunkerX = state.BunkerX; _depBunkerZ = state.BunkerZ;
                SpawnGeneratorUnit(_depBunkerX - 5.2f, _depBunkerZ - 2.2f);
                SpawnFloodlightTower(_depTrenchX - 5.2f, _depTrenchZ - 7.2f, _depTrenchX + 1.0f, _depTrenchZ - 0.5f);
                SpawnFloodlightTower(_depTrenchX + 11.2f, _depTrenchZ - 9.0f, _depTrenchX + 6.5f, _depTrenchZ - 5.0f);
                SpawnFloodlightTower(_depBunkerX - 4.6f, _depBunkerZ + 5.6f, _depBunkerX + 0.5f, _depBunkerZ - 0.2f);
            }
            if (state.Barricades != null)
                for (var i = 0; i < state.Barricades.Count; i++)
                {
                    var b = state.Barricades[i];
                    DeployBarricade(b.X, b.Z, b.YawDeg);
                    if (b.Hp < 100f) DamageLastBarricade(100f - b.Hp);
                }
            _stakeDurability = Math.Clamp(state.StakeDurability, 0f, 100f);
            SyncFromPowerGrid();
            if (_isPowered != state.IsPowered) ToggleGeneratorPower();
        }

        public int DeployPerimeterDefense(float trenchX, float trenchZ, float bunkerX, float bunkerZ)
        {
            if (_root == null) return 0;
            ClearAll();
            _hasDeployedPerimeter = true; _depTrenchX = trenchX; _depTrenchZ = trenchZ; _depBunkerX = bunkerX; _depBunkerZ = bunkerZ;
            SpawnGeneratorUnit(bunkerX - 5.2f, bunkerZ - 2.2f);
            SpawnFloodlightTower(trenchX - 5.2f, trenchZ - 7.2f, trenchX + 1.0f, trenchZ - 0.5f);
            SpawnFloodlightTower(trenchX + 11.2f, trenchZ - 9.0f, trenchX + 6.5f, trenchZ - 5.0f);
            SpawnFloodlightTower(bunkerX - 4.6f, bunkerZ + 5.6f, bunkerX + 0.5f, bunkerZ - 0.2f);
            DeployBarricade(bunkerX + 1.6f, bunkerZ + 4.35f, 0f);
            SyncFromPowerGrid();
            return _towers.Count;
        }

        public int DeployBarricade(float x, float z, float yawDeg = 0f)
        {
            if (_root == null) return 0;
            EnsureMaterials();
            var rot = Basis.FromEuler(new Vector3(0f, Mathf.DegToRad(yawDeg), 0f));
            var node = new Node3D { Name = $"PlankBarricade_{_barricades.Count}", Transform = new Transform3D(rot, new Vector3(x, SampleY(x, z), z)) };
            _root.AddChild(node);

            var planks = new MeshInstance3D[4];
            for (var i = 0; i < 4; i++)
            {
                planks[i] = new MeshInstance3D
                {
                    Mesh = new BoxMesh { Size = new Vector3(2.25f, 0.22f, 0.08f) }, MaterialOverride = _matPlank,
                    Transform = new Transform3D(Basis.FromEuler(new Vector3(0f, 0f, (i & 1) == 0 ? 0.03f : -0.025f)), new Vector3(0f, 0.24f + i * 0.29f, 0f))
                };
                node.AddChild(planks[i]);
            }
            for (var s = -1; s <= 1; s += 2)
                node.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.11f, 1.38f, 0.11f) }, MaterialOverride = _matCleat, Position = new Vector3(s * 0.98f, 0.69f, -0.06f) });

            var body = new StaticBody3D { Name = "BarricadeBody", CollisionLayer = 1, CollisionMask = 1, Position = new Vector3(0f, 0.68f, 0f) };
            var col = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(2.25f, 1.36f, 0.24f) } };
            body.AddChild(col); node.AddChild(body);
            _barricades.Add(new PlankBarricade { Root = node, Planks = planks, Collider = col, X = x, Z = z, YawDeg = yawDeg, Hp = 100f });
            return _barricades.Count;
        }

        public float DamageLastBarricade(float damage)
        {
            if (_barricades.Count == 0) return 0f;
            var b = _barricades[_barricades.Count - 1];
            var prevVis = b.VisiblePlanks;
            var prevHp = b.Hp;
            b.Hp = Math.Clamp(b.Hp - MathF.Max(0f, damage), 0f, 100f);
            var vis = b.VisiblePlanks;
            if (b.Hp < prevHp && (vis < prevVis || damage >= 8f))
            {
                var gy = SampleY(b.X, b.Z);
                _debris.SpawnBurst(new Vector3(b.X, gy + 0.30f + Math.Max(0, vis) * 0.25f, b.Z), gy);
            }
            var topSliceRatio = vis > 0 ? Math.Clamp((b.Hp - (vis - 1) * 25f) / 25f, 0f, 1f) : 0f;
            for (var i = 0; i < b.Planks.Length; i++)
            {
                b.Planks[i].Visible = i < vis;
                if (i >= vis) continue;
                var chipped = i == vis - 1 && topSliceRatio < 0.72f;
                b.Planks[i].MaterialOverride = chipped ? _matPlankChipped : _matPlank;
                var baseRoll = (i & 1) == 0 ? 0.03f : -0.025f;
                var dmgRoll = chipped ? (topSliceRatio < 0.38f ? -0.14f : 0.07f) : 0f;
                b.Planks[i].Transform = new Transform3D(Basis.FromEuler(new Vector3(0f, 0f, baseRoll + dmgRoll)), new Vector3(0f, 0.24f + i * 0.29f, 0f));
            }
            if (b.Collider != null) b.Collider.Disabled = vis == 0;
            return b.Hp;
        }

        public bool ToggleGeneratorPower()
        {
            SyncFromPowerGrid();
            if (_simHost == null || string.IsNullOrEmpty(_generatorNodeId)) { _isPowered = !_isPowered; ApplyPowerVisuals(); return _isPowered; }
            _simHost.ExecutePlaytestAction(new PlaytestActionRequest
            {
                Action = "power.toggle",
                Args = new Dictionary<string, JsonElement> { ["nodeId"] = JsonSerializer.SerializeToElement(_generatorNodeId) }
            });
            SyncFromPowerGrid();
            return _isPowered;
        }

        public void SyncFromPowerGrid()
        {
            var snap = _simHost?.GetPlaytestState()?.Base;
            if (snap?.PowerNodes != null && snap.PowerNodes.Count > 0)
            {
                _lastSupplyWatts = snap.PowerProducedWatts; _lastDemandWatts = snap.PowerDemandWatts;
                bool anyLightPowered = false, foundLight = false;
                for (var i = 0; i < snap.PowerNodes.Count; i++)
                {
                    var n = snap.PowerNodes[i];
                    if (string.Equals(n.Role, "Source", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(_generatorNodeId)) _generatorNodeId = n.Id;
                    if (string.Equals(n.Kind, "floodlight", StringComparison.OrdinalIgnoreCase)) { foundLight = true; if (n.Powered) anyLightPowered = true; }
                }
                _isPowered = foundLight ? anyLightPowered : _lastSupplyWatts > 0f;
            }
            ApplyPowerVisuals();
        }

        public SiegeTestOutcome RunSiegeTest(float centerX, float centerZ)
        {
            var adapter = _landscaping?.Adapter;
            int slowed = 0, stakeHits = 0; float totalDmg = 0f; bool hasCover = false;
            for (var dz = -7f; dz <= 4f; dz += 1.5f)
                for (var dx = -5f; dx <= 10f; dx += 1.5f)
                {
                    if (adapter == null) continue;
                    var s = adapter.SampleSurfaceDetail(centerX + dx, centerZ + dz);
                    if (s.Delta <= TrenchDeltaThreshold) slowed++;
                    else if (s.Delta >= -0.45f && s.Delta <= 0.30f && s.Dirt > 0 && stakeHits < 3)
                    {
                        stakeHits++; totalDmg += StakeContactDamage;
                        _stakeDurability = MathF.Max(0f, _stakeDurability - StakeWearPerHit);
                    }
                    else if (s.Delta >= 0.42f) hasCover = true;
                }

            var barHp = _barricades.Count > 0 ? DamageLastBarricade(35f) : 0f;
            _stakeDamageOk = stakeHits > 0 && totalDmg > 0f && _stakeDurability < 100f;
            return new SiegeTestOutcome
            {
                Ok = slowed > 0 && _stakeDamageOk && hasCover, TrenchSlowFactor = TrenchSlowFactor,
                SlowedZombies = slowed, StakeHits = stakeHits, TotalStakeDamage = totalDmg,
                StakeDurability = _stakeDurability, SandbagCoverBonus = hasCover ? SandbagCoverBonus : 0f,
                BarricadeHp = barHp, BarricadePlanks = LastBarricadePlanks, FloodlightsPowered = _isPowered
            };
        }

        public bool RunHeadlessSelfTest(Vector2 centerXZ)
        {
            var tx = MathF.Floor(centerXZ.X) + 20f; var tz = MathF.Floor(centerXZ.Y) + 22f;
            DeployPerimeterDefense(tx, tz, tx + 4f, tz + 8f);

            var initOn = _isPowered;
            var afterOff = ToggleGeneratorPower(); var spotOff = _towers.Count > 0 && !_towers[0].Spot.Visible;
            var afterOn = ToggleGeneratorPower(); var spotOn = _towers.Count > 0 && _towers[0].Spot.Visible;
            _powerToggleOk = initOn && !afterOff && spotOff && afterOn && spotOn;

            var siege = RunSiegeTest(tx, tz);
            var ghostOk = _ghost.SelfCheck(_root);
            var debrisOk = _debris.SelfCheck(_root);
            var pass = _towers.Count >= 3 && _powerToggleOk && siege.Ok && _stakeDamageOk && siege.BarricadePlanks == 3 && ghostOk && debrisOk;
            GD.Print(
                $"[Fortification] SelfTest={(pass ? "PASS" : "FAIL")} Floodlights={_towers.Count} " +
                $"PowerToggleOk={_powerToggleOk} TrenchSlowFactor={siege.TrenchSlowFactor:F2} " +
                $"StakeDamageOk={_stakeDamageOk} (Hits={siege.StakeHits},Dmg={siege.TotalStakeDamage:F0},Dur={siege.StakeDurability:F0}) " +
                $"Barricades={_barricades.Count} Planks={siege.BarricadePlanks}/4 CoverBonus={siege.SandbagCoverBonus:F2} " +
                $"GhostOk={ghostOk} DebrisOk={debrisOk}");
            return pass;
        }

        private void SpawnGeneratorUnit(float x, float z)
        {
            _generatorNode = new Node3D { Name = "PerimeterGenerator", Position = new Vector3(x, SampleY(x, z), z) };
            _root.AddChild(_generatorNode);
            _generatorNode.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(1.35f, 0.90f, 0.85f) }, MaterialOverride = _matGenYellow, Position = new Vector3(0f, 0.45f, 0f) });
            _generatorNode.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(1.45f, 0.12f, 0.95f) }, MaterialOverride = _matSteel, Position = new Vector3(0f, 0.06f, 0f) });
            _generatorNode.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.05f, BottomRadius = 0.06f, Height = 0.55f, RadialSegments = 8 }, MaterialOverride = _matSteel, Position = new Vector3(0.45f, 1.12f, -0.22f) });
            _generatorLed = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.16f, 0.16f, 0.08f) }, MaterialOverride = _matLedOn, Position = new Vector3(-0.35f, 0.72f, 0.44f) };
            _generatorNode.AddChild(_generatorLed);
        }

        private void SpawnFloodlightTower(float x, float z, float aimX, float aimZ)
        {
            var y = SampleY(x, z); var aimY = SampleY(aimX, aimZ);
            var tower = new Node3D { Name = $"PerimeterFloodlight_{_towers.Count}", Position = new Vector3(x, y, z) };
            _root.AddChild(tower);

            var headRot = Basis.FromEuler(new Vector3(0f, MathF.Atan2(aimX - x, aimZ - z), 0f));
            tower.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.65f, 0.24f, 0.65f) }, MaterialOverride = _matSteel, Position = new Vector3(0f, 0.12f, 0f) });
            tower.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.06f, BottomRadius = 0.09f, Height = 4.6f, RadialSegments = 8 }, MaterialOverride = _matSteel, Position = new Vector3(0f, 2.35f, 0f) });
            tower.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(1.05f, 0.10f, 0.12f) }, MaterialOverride = _matSteel, Transform = new Transform3D(headRot, new Vector3(0f, 4.62f, 0f)) });
            var lensA = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.36f, 0.22f, 0.16f) }, MaterialOverride = _matLensOn, Transform = new Transform3D(headRot, headRot * new Vector3(-0.32f, 4.62f, 0.10f)) };
            var lensB = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.36f, 0.22f, 0.16f) }, MaterialOverride = _matLensOn, Transform = new Transform3D(headRot, headRot * new Vector3(0.32f, 4.62f, 0.10f)) };
            tower.AddChild(lensA); tower.AddChild(lensB);

            var spot = new SpotLight3D
            {
                Name = "FloodSpot", Position = new Vector3(0f, 4.55f, 0f),
                LightColor = new Color(1.0f, 0.94f, 0.80f), LightEnergy = 16.0f,
                SpotRange = 30.0f, SpotAngle = 48.0f, SpotAttenuation = 1.15f,
                LightVolumetricFogEnergy = 0f, ShadowEnabled = false
            };
            tower.AddChild(spot);
            spot.LookAt(new Vector3(aimX, aimY, aimZ), Vector3.Up);
            var cone = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 3.4f, BottomRadius = 0.12f, Height = 8f, RadialSegments = 12 }, MaterialOverride = _matCone, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Transform = new Transform3D(new Basis(Vector3.Right, -Mathf.Pi / 2f), new Vector3(0f, 0f, -4f)) };
            spot.AddChild(cone);
            _towers.Add(new FloodlightTower { Root = tower, LensA = lensA, LensB = lensB, Spot = spot });
        }

        private void ApplyPowerVisuals()
        {
            var lensMat = _isPowered ? _matLensOn : _matLensOff;
            for (var i = 0; i < _towers.Count; i++)
            {
                _towers[i].Spot.Visible = _isPowered;
                _towers[i].LensA.MaterialOverride = lensMat;
                _towers[i].LensB.MaterialOverride = lensMat;
            }
            if (_generatorLed != null) _generatorLed.MaterialOverride = _isPowered ? _matLedOn : _matLedOff;
            RebuildPowerCables();
        }

        private void EnsureCableBatch()
        {
            if (_root == null || _cableMm != null) return;
            _cableMm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, InstanceCount = 48, VisibleInstanceCount = 0, Mesh = new BoxMesh { Size = Vector3.One } };
            _cableNode = new MultiMeshInstance3D
            {
                Name = "PerimeterPowerCablesMM", Multimesh = _cableMm,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.80f, Metallic = 0.14f }
            };
            _root.AddChild(_cableNode);
        }

        private void RebuildPowerCables()
        {
            if (_cableMm == null || _generatorNode == null || !GodotObject.IsInstanceValid(_generatorNode)) return;
            var genTap = _generatorNode.Position + new Vector3(0.55f, 0.72f, 0f);
            var wireCol = _isPowered ? new Color(0.20f, 0.18f, 0.15f) : new Color(0.10f, 0.10f, 0.11f);
            var collarCol = _isPowered ? new Color(0.92f, 0.64f, 0.16f) : new Color(0.22f, 0.24f, 0.26f);
            var idx = 0;
            for (var t = 0; t < _towers.Count; t++)
            {
                if (_towers[t].Root == null || !GodotObject.IsInstanceValid(_towers[t].Root)) continue;
                var target = _towers[t].Root.Position + new Vector3(0f, 4.35f, 0f);
                const int segs = 6;
                for (var s = 0; s < segs && idx < 48; s++)
                {
                    var t0 = s / (float)segs; var t1 = (s + 1) / (float)segs;
                    var p0 = genTap.Lerp(target, t0) - new Vector3(0f, 2.2f * t0 * (1f - t0), 0f);
                    var p1 = genTap.Lerp(target, t1) - new Vector3(0f, 2.2f * t1 * (1f - t1), 0f);
                    var d = p1 - p0; var len = MathF.Max(0.05f, d.Length()); var dir = d / len;
                    var up = MathF.Abs(dir.Y) < 0.94f ? Vector3.Up : Vector3.Right;
                    var xf = new Transform3D(Basis.LookingAt(dir, up) * Basis.FromScale(new Vector3(0.045f, 0.045f, len + 0.02f)), (p0 + p1) * 0.5f);
                    _cableMm.SetInstanceTransform(idx, xf);
                    _cableMm.SetInstanceColor(idx, (s == 0 ? collarCol : wireCol).SrgbToLinear());
                    idx++;
                }
            }
            _cableMm.VisibleInstanceCount = idx;
        }

        private float SampleY(float x, float z) => _landscaping != null ? _landscaping.SampleModifiedHeight(x, z) : 0f;

        private void EnsureMaterials()
        {
            if (_matSteel != null) return;
            _matSteel = new StandardMaterial3D { AlbedoColor = new Color(0.22f, 0.24f, 0.27f), Roughness = 0.52f, Metallic = 0.55f };
            _matGenYellow = new StandardMaterial3D { AlbedoColor = new Color(0.84f, 0.62f, 0.12f), Roughness = 0.48f, Metallic = 0.25f };
            _matLensOff = new StandardMaterial3D { AlbedoColor = new Color(0.20f, 0.22f, 0.25f), Roughness = 0.35f, Metallic = 0.20f };
            _matLensOn = new StandardMaterial3D { AlbedoColor = new Color(1.0f, 0.96f, 0.84f), EmissionEnabled = true, Emission = new Color(1.0f, 0.90f, 0.65f), EmissionEnergyMultiplier = 4.4f, Roughness = 0.2f };
            _matLedOn = new StandardMaterial3D { AlbedoColor = new Color(0.20f, 0.92f, 0.36f), EmissionEnabled = true, Emission = new Color(0.20f, 0.92f, 0.36f), EmissionEnergyMultiplier = 3.0f };
            _matLedOff = new StandardMaterial3D { AlbedoColor = new Color(0.76f, 0.16f, 0.16f), EmissionEnabled = true, Emission = new Color(0.76f, 0.16f, 0.16f), EmissionEnergyMultiplier = 1.6f };
            _matPlank = new StandardMaterial3D { AlbedoColor = new Color(0.42f, 0.30f, 0.18f), Roughness = 0.88f, Metallic = 0.02f };
            _matPlankChipped = new StandardMaterial3D { AlbedoColor = new Color(0.30f, 0.20f, 0.11f), Roughness = 0.94f, Metallic = 0.02f };
            _matCleat = new StandardMaterial3D { AlbedoColor = new Color(0.26f, 0.18f, 0.11f), Roughness = 0.90f, Metallic = 0.02f };
            _matCone = new StandardMaterial3D { AlbedoColor = new Color(1.0f, 0.94f, 0.80f, 0.06f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, BlendMode = BaseMaterial3D.BlendModeEnum.Add, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
        }
    }
}
