// GodotDestructibleBuildingSystem.cs — Milestone G24: Zero-idle-cost on-demand proxy building
// destruction manager across all 20,539 world buildings. Swaps intact MultiMesh buildings into
// live GodotDestructibleBuildingProxy rigs ONLY when damaged (<= 64 active proxy budget with LRU
// eviction of distant collapsed ruins into a shared 1-draw-call RubbleMultiMesh), fires NavMesh
// breach & spatial audio hooks, persists cleanly via GodotWorldSaveArchive, and includes self-test.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotDestructibleBuildingSystem
    {
        private const int MaxActiveProxies = 64;
        private const int MaxCollapsedRubble = 512;
        private const float SpatialCellMeters = 64f;
        private const float EvictDistanceSq = 115f * 115f;
        private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));

        private readonly Dictionary<long, List<int>> _spatialGrid = new(2048);
        private readonly Dictionary<int, BuildingDestructionState> _states = new(64);
        private readonly Dictionary<int, GodotDestructibleBuildingProxy> _activeProxies = new(MaxActiveProxies);
        private readonly Dictionary<int, (int MmIdx, Transform3D Wall, Transform3D Roof)> _hiddenBaseline = new(64);
        private readonly HashSet<int> _rubbleIndices = new(64);
        private readonly List<int> _evictScratch = new(16);
        private readonly GodotDestructionDustAndRubbleVfx _dustRubbleVfx = new();
        private readonly GodotBarricadeBoardingSystem _barricades = new();

        private ZomberaMain _host;
        private LoadedWorldSimScene _scene;
        private IGodotWorldBuilder _world;
        private GodotPhysicsAndNavSystem _physNav;
        private GodotSpatialAudio3D _spatialAudio;
        private Node3D _root;
        private MultiMesh _rubbleMesh;
        private double _clockSec;

        public event Action<int, bool> OnBuildingProxyExclusionChanged;
        public event Action<BuildingDamageEvent> OnBuildingDamaged;
        public event Action<Vector2, float> OnNavMeshBreachRegion;

        public int WorldBuildingCount => _scene?.Buildings?.Count ?? 0;
        public int DamagedBuildingCount => _states.Count;
        public int ActiveProxyCount => _activeProxies.Count;
        public int CollapsedRubbleCount => _rubbleIndices.Count;
        public int TotalDamageEvents { get; private set; }
        public GodotDestructionDustAndRubbleVfx DustAndRubbleVfx => _dustRubbleVfx;
        public GodotBarricadeBoardingSystem Barricades => _barricades;

        public void Initialize(
            ZomberaMain host, LoadedWorldSimScene scene, IGodotWorldBuilder world,
            GodotPhysicsAndNavSystem physNav, GodotSpatialAudio3D spatialAudio)
        {
            _host = host; _scene = scene; _world = world; _physNav = physNav; _spatialAudio = spatialAudio;
            _root = new Node3D { Name = "ZomberaDestructibleBuildings" };
            host.AddChild(_root);
            BuildSpatialIndex();
            BuildRubbleMultiMesh();
            _dustRubbleVfx.Initialize(_root, SampleY);
            _barricades.Initialize(_root, SampleY);
        }

        public void Update(Vector2 focusXZ, float dt)
        {
            _clockSec += dt;
            _dustRubbleVfx.Update(dt);
            _barricades.Update(dt);
            if (_activeProxies.Count == 0) return;
            foreach (var kv in _activeProxies)
                if (kv.Value.HasActiveDebris) kv.Value.TickDebris(dt);
            EvictDistantCollapsedProxies(focusXZ, EvictDistanceSq);
        }

        public BuildingDamageEvent? DamageBuildingAtPoint(
            Vector3 worldPos, float damage, BuildingDamageSource source, float blastRadius = 0f)
        {
            if (_scene?.Buildings == null || _scene.Buildings.Count == 0 || damage <= 0f) return null;
            var searchR = MathF.Max(4.5f, blastRadius + 8.0f);
            BuildingDamageEvent? primary = null;
            var bestIdx = -1; var bestD2 = searchR * searchR;

            var cx = (int)MathF.Floor(worldPos.X / SpatialCellMeters);
            var cz = (int)MathF.Floor(worldPos.Z / SpatialCellMeters);
            var span = Math.Clamp((int)MathF.Ceiling(searchR / SpatialCellMeters), 1, 3);

            for (var oz = -span; oz <= span; oz++)
                for (var ox = -span; ox <= span; ox++)
                {
                    if (!_spatialGrid.TryGetValue(PackCell(cx + ox, cz + oz), out var bucket)) continue;
                    for (var k = 0; k < bucket.Count; k++)
                    {
                        var idx = bucket[k];
                        var b = _scene.Buildings[idx];
                        var dx = b.X - worldPos.X; var dz = b.Z - worldPos.Z;
                        var edgeDist = MathF.Max(0f, MathF.Sqrt(dx * dx + dz * dz) - MathF.Max(b.Width, b.Depth) * 0.5f);
                        var d2 = edgeDist * edgeDist;
                        if (blastRadius > 0.5f && edgeDist <= blastRadius)
                        {
                            var falloff = Math.Clamp(1f - edgeDist / (blastRadius + 2f), 0.35f, 1f);
                            var ev = ApplyBlastToBuilding(idx, worldPos, damage * falloff, source);
                            if (primary == null && ev.HasValue) primary = ev;
                        }
                        if (d2 < bestD2) { bestD2 = d2; bestIdx = idx; }
                    }
                }

            if (primary.HasValue || bestIdx < 0) return primary;
            var state = GetOrCreateState(bestIdx);
            var proxy = EnsureActiveProxy(bestIdx, state);
            var part = proxy != null ? proxy.ResolveImpactedPart(worldPos, state) : StructuralPartKind.DoorEntry;
            return DamageBuildingByIndex(bestIdx, part, damage, source, worldPos);
        }

        public BuildingDamageEvent? DamageBuildingByIndex(
            int buildingIndex, StructuralPartKind part, float damage, BuildingDamageSource source, Vector3? explicitHitPos = null)
        {
            if (_scene?.Buildings == null || buildingIndex < 0 || buildingIndex >= _scene.Buildings.Count || damage <= 0f) return null;
            if (part == StructuralPartKind.DoorEntry
                && _barricades.TryDamageBuildingBarricade(buildingIndex, BarricadeOpeningKind.DoorEntry, damage, source, out var barRes))
            {
                var bHit = explicitHitPos ?? ResolveOpeningCenter(buildingIndex, BarricadeOpeningKind.DoorEntry);
                _dustRubbleVfx.EmitSplinterDust(bHit, false, barRes.PlanksBrokenThisHit > 0);
                PlayDestructionFeedback(bHit, barRes.Breached, false);
                if (!barRes.Breached)
                    return new BuildingDamageEvent(buildingIndex, part, source, damage, barRes.RemainingHp, false, false, bHit);
            }
            var st = GetOrCreateState(buildingIndex);
            var proxy = EnsureActiveProxy(buildingIndex, st);
            var pIdx = (int)part;
            var wasCollapsed = st.PartCollapsed[pIdx];
            var wasFull = st.IsFullyCollapsed;

            var mult = BuildingMaterialRules.ComputeDamageMultiplier(st.Material, part, source);
            var applied = damage * mult;
            st.PartHp[pIdx] = MathF.Max(0f, st.PartHp[pIdx] - applied);
            st.DamageEvents++;
            st.LastDamageSource = source;
            TotalDamageEvents++;

            var breached = false;
            if (st.PartHp[pIdx] <= 0.01f && !wasCollapsed)
            {
                st.PartCollapsed[pIdx] = true;
                breached = true;
            }

            var collapsedNow = false;
            if (!wasFull && (st.CollapsedWallCount >= 3 || st.Integrity01 < 0.22f))
            {
                st.IsFullyCollapsed = true;
                for (var i = 0; i < BuildingDestructionState.PartCount; i++) { st.PartHp[i] = 0f; st.PartCollapsed[i] = true; }
                collapsedNow = true;
            }

            var localCenter = proxy != null ? proxy.GetPartLocalCenter(part) : Vector3.Up;
            var hitPos = explicitHitPos ?? (proxy != null ? proxy.ToGlobal(localCenter) : new Vector3(st.WorldX, SampleY(st.WorldX, st.WorldZ) + 1.5f, st.WorldZ));
            if (proxy != null)
            {
                proxy.LastTouchedSec = _clockSec;
                proxy.ApplyVisualState(st);
                proxy.SpawnDebrisBurst(localCenter, collapsedNow ? 10 : (breached ? 6 : 3), collapsedNow);
            }
            _dustRubbleVfx.EmitImpact(hitPos, st.Material, breached, collapsedNow);

            PlayDestructionFeedback(hitPos, breached, collapsedNow);
            if (breached || collapsedNow)
            {
                var xz = new Vector2(st.WorldX, st.WorldZ);
                OnNavMeshBreachRegion?.Invoke(xz, collapsedNow ? 14f : 7f);
                _physNav?.NotifyBuildingBreached(xz, buildingIndex);
            }

            var ev = new BuildingDamageEvent(buildingIndex, part, source, applied, st.PartHp[pIdx], breached, collapsedNow, hitPos);
            OnBuildingDamaged?.Invoke(ev);
            return ev;
        }

        public bool TryGetState(int buildingIndex, out BuildingDestructionState state) => _states.TryGetValue(buildingIndex, out state);
        public bool TryGetActiveProxy(int buildingIndex, out GodotDestructibleBuildingProxy proxy) => _activeProxies.TryGetValue(buildingIndex, out proxy);
        public bool IsBuildingDamaged(int buildingIndex) => _states.ContainsKey(buildingIndex);
        public bool IsBuildingCollapsed(int buildingIndex) => _states.TryGetValue(buildingIndex, out var s) && s.IsFullyCollapsed;

        public int EvictDistantCollapsedProxies(Vector2 focusXZ, float maxDistSq = EvictDistanceSq)
        {
            _evictScratch.Clear();
            foreach (var kv in _activeProxies)
            {
                if (!_states.TryGetValue(kv.Key, out var st) || !st.IsFullyCollapsed || kv.Value.HasActiveDebris) continue;
                var dx = st.WorldX - focusXZ.X; var dz = st.WorldZ - focusXZ.Y;
                if (dx * dx + dz * dz >= maxDistSq) _evictScratch.Add(kv.Key);
            }
            for (var i = 0; i < _evictScratch.Count; i++) ConvertProxyToRubbleBatch(_evictScratch[i]);
            return _evictScratch.Count;
        }

        public List<BuildingDestructionState> CaptureSaveStates()
        {
            var list = new List<BuildingDestructionState>(_states.Count);
            foreach (var kv in _states) list.Add(kv.Value.Clone());
            return list;
        }

        public void RestoreSaveStates(List<BuildingDestructionState> saved)
        {
            ClearAllDestruction();
            if (saved == null || saved.Count == 0 || _scene?.Buildings == null) return;
            var focus = _host?.CameraController?.TargetXZ ?? _host?.CityCenter ?? Vector2.Zero;
            for (var i = 0; i < saved.Count; i++)
            {
                var st = saved[i];
                if (st == null || st.BuildingIndex < 0 || st.BuildingIndex >= _scene.Buildings.Count) continue;
                var clone = st.Clone();
                _states[clone.BuildingIndex] = clone;
                ExcludeStaticBuilding(clone.BuildingIndex, true);
                var dx = clone.WorldX - focus.X; var dz = clone.WorldZ - focus.Y;
                if (clone.IsFullyCollapsed && dx * dx + dz * dz >= EvictDistanceSq)
                    _rubbleIndices.Add(clone.BuildingIndex);
                else
                {
                    var p = EnsureActiveProxy(clone.BuildingIndex, clone);
                    p?.ApplyVisualState(clone);
                }
            }
            RebuildRubbleMultiMeshInstances();
        }

        public int BoardBuildingOpening(
            int buildingIndex, BarricadeOpeningKind opening, int plankCount,
            BarricadeMaterialKind material = BarricadeMaterialKind.WoodPlank)
        {
            if (_scene?.Buildings == null || buildingIndex < 0 || buildingIndex >= _scene.Buildings.Count) return -1;
            var b = _scene.Buildings[buildingIndex];
            var (center, yaw, width, height) = ComputeOpeningFrame(b, opening);
            var id = _barricades.BoardOpening(buildingIndex, opening, center, yaw, width, height, plankCount, material);
            if (id >= 0) _spatialAudio?.PlaySpatialCue("barricade_hammer", center, 0.72f);
            return id;
        }

        public BarricadeDamageResult DamageBuildingBarricade(
            int barricadeId, float damage, BuildingDamageSource source = BuildingDamageSource.ZombieMelee)
        {
            var hasMeta = _barricades.TryGetBarricadePositionAndMaterial(barricadeId, out var pos, out var isMetal);
            var res = _barricades.DamageBarricade(barricadeId, damage, source);
            if (res.SplintersSpawned > 0)
            {
                if (!hasMeta) pos = _host != null ? new Vector3(_host.CityCenter.X, SampleY(_host.CityCenter.X, _host.CityCenter.Y) + 1.2f, _host.CityCenter.Y) : Vector3.Up;
                _dustRubbleVfx.EmitSplinterDust(pos, isMetal, res.PlanksBrokenThisHit > 0);
                PlayDestructionFeedback(pos, res.Breached, false);
            }
            return res;
        }

        private Vector3 ResolveOpeningCenter(int buildingIndex, BarricadeOpeningKind opening) =>
            ComputeOpeningFrame(_scene.Buildings[buildingIndex], opening).Center;

        private (Vector3 Center, float YawRad, float Width, float Height) ComputeOpeningFrame(
            WorldSimBuildingMeta b, BarricadeOpeningKind opening)
        {
            var w = Math.Clamp(b.Width, 4f, 65f);
            var d = Math.Clamp(b.Depth, 4f, 65f);
            var baseYaw = -b.YawRad;
            var rot = Basis.FromEuler(new Vector3(0f, baseYaw, 0f));
            var gy = SampleY(b.X, b.Z);
            var (local, yawOff, ow, oh) = opening switch
            {
                BarricadeOpeningKind.WindowWest => (new Vector3(-w * 0.5f - 0.10f, 1.55f, 0f), -MathF.PI * 0.5f, 1.45f, 1.25f),
                BarricadeOpeningKind.WindowEast => (new Vector3(w * 0.5f + 0.10f, 1.55f, 0f), MathF.PI * 0.5f, 1.45f, 1.25f),
                BarricadeOpeningKind.WindowNorth => (new Vector3(0f, 1.55f, -d * 0.5f - 0.10f), MathF.PI, 1.45f, 1.25f),
                _ => (new Vector3(0f, 1.25f, d * 0.5f + 0.12f), 0f, Math.Clamp(w * 0.22f, 1.5f, 2.3f), 2.20f)
            };
            var worldCenter = new Vector3(b.X, gy, b.Z) + rot * local;
            return (worldCenter, baseYaw + yawOff, ow, oh);
        }

        public void ClearAllDestruction()
        {
            foreach (var kv in _activeProxies) kv.Value?.QueueFree();
            _activeProxies.Clear();
            foreach (var idx in _states.Keys) ExcludeStaticBuilding(idx, false);
            _states.Clear();
            _rubbleIndices.Clear();
            _dustRubbleVfx.Clear();
            _barricades.Clear();
            if (_rubbleMesh != null) _rubbleMesh.VisibleInstanceCount = 0;
        }

        private BuildingDamageEvent? ApplyBlastToBuilding(int idx, Vector3 blastPos, float damage, BuildingDamageSource source)
        {
            var st = GetOrCreateState(idx);
            var proxy = EnsureActiveProxy(idx, st);
            var mainPart = proxy != null ? proxy.ResolveImpactedPart(blastPos, st) : StructuralPartKind.WallSouth;
            var primary = DamageBuildingByIndex(idx, mainPart, damage, source, blastPos);
            DamageBuildingByIndex(idx, StructuralPartKind.DoorEntry, damage * 0.75f, source, blastPos);
            if (mainPart != StructuralPartKind.WallNorth) DamageBuildingByIndex(idx, StructuralPartKind.WallNorth, damage * 0.55f, source, blastPos);
            return primary;
        }

        private BuildingDestructionState GetOrCreateState(int idx)
        {
            if (!_states.TryGetValue(idx, out var st))
            {
                st = BuildingMaterialRules.CreateInitialState(idx, _scene.Buildings[idx]);
                _states[idx] = st;
            }
            return st;
        }

        private GodotDestructibleBuildingProxy EnsureActiveProxy(int idx, BuildingDestructionState st)
        {
            if (_activeProxies.TryGetValue(idx, out var existing)) return existing;
            if (_rubbleIndices.Remove(idx)) RebuildRubbleMultiMeshInstances();
            if (_activeProxies.Count >= MaxActiveProxies) EvictLruProxy();

            ExcludeStaticBuilding(idx, true);
            var b = _scene.Buildings[idx];
            var proxy = new GodotDestructibleBuildingProxy { LastTouchedSec = _clockSec };
            _root.AddChild(proxy);
            proxy.BuildForBuilding(idx, b, st.Material, SampleY(b.X, b.Z));
            proxy.ApplyVisualState(st);
            _activeProxies[idx] = proxy;
            return proxy;
        }

        private void EvictLruProxy()
        {
            var oldestIdx = -1; var oldestSec = double.MaxValue;
            foreach (var kv in _activeProxies)
                if (kv.Value.LastTouchedSec < oldestSec) { oldestSec = kv.Value.LastTouchedSec; oldestIdx = kv.Key; }
            if (oldestIdx >= 0) ConvertProxyToRubbleBatch(oldestIdx);
        }

        private void ConvertProxyToRubbleBatch(int idx)
        {
            if (!_activeProxies.TryGetValue(idx, out var proxy)) return;
            proxy.QueueFree();
            _activeProxies.Remove(idx);
            if (_states.TryGetValue(idx, out var st) && st.IsFullyCollapsed && _rubbleIndices.Count < MaxCollapsedRubble)
            {
                _rubbleIndices.Add(idx);
                RebuildRubbleMultiMeshInstances();
            }
        }

        private void ExcludeStaticBuilding(int idx, bool excluded)
        {
            if (excluded)
                (_host?.Subsystems?.InteriorSystem as GodotInteriorDresser)?.ReleaseCutawayForDestruction(idx);
            OnBuildingProxyExclusionChanged?.Invoke(idx, excluded);
            _world?.SetBuildingProxyExcluded(idx, excluded);
            _physNav?.SetBuildingColliderExcluded(idx, excluded);
            SyncBaselineMultiMeshExclusion(idx, excluded);
        }

        private void SyncBaselineMultiMeshExclusion(int idx, bool excluded)
        {
            var walls = _host?.GetNodeOrNull<MultiMeshInstance3D>("CityBuildingWalls")?.Multimesh;
            var roofs = _host?.GetNodeOrNull<MultiMeshInstance3D>("CityBuildingRoofs")?.Multimesh;
            if (walls == null || roofs == null) return;
            if (!excluded)
            {
                if (_hiddenBaseline.Remove(idx, out var saved) && saved.MmIdx < walls.InstanceCount && saved.MmIdx < roofs.InstanceCount)
                { walls.SetInstanceTransform(saved.MmIdx, saved.Wall); roofs.SetInstanceTransform(saved.MmIdx, saved.Roof); }
                return;
            }
            if (_hiddenBaseline.ContainsKey(idx) || _scene?.Buildings == null || idx >= _scene.Buildings.Count) return;
            var b = _scene.Buildings[idx];
            var best = -1;
            if (idx < walls.InstanceCount)
            {
                var o = walls.GetInstanceTransform(idx).Origin;
                if ((o.X - b.X) * (o.X - b.X) + (o.Z - b.Z) * (o.Z - b.Z) < 4.0f) best = idx;
            }
            if (best < 0)
            {
                var bestD2 = 4.0f;
                for (var i = 0; i < walls.InstanceCount; i++)
                {
                    var o = walls.GetInstanceTransform(i).Origin;
                    var d2 = (o.X - b.X) * (o.X - b.X) + (o.Z - b.Z) * (o.Z - b.Z);
                    if (d2 < bestD2) { bestD2 = d2; best = i; }
                }
            }
            if (best < 0 || best >= roofs.InstanceCount) return;
            var wXf = walls.GetInstanceTransform(best); var rXf = roofs.GetInstanceTransform(best);
            _hiddenBaseline[idx] = (best, wXf, rXf);
            walls.SetInstanceTransform(best, new Transform3D(Basis.FromScale(Vector3.Zero), wXf.Origin));
            roofs.SetInstanceTransform(best, new Transform3D(Basis.FromScale(Vector3.Zero), rXf.Origin));
        }

        private void BuildSpatialIndex()
        {
            _spatialGrid.Clear();
            var bldgs = _scene?.Buildings;
            if (bldgs == null) return;
            for (var i = 0; i < bldgs.Count; i++)
            {
                var key = PackCell((int)MathF.Floor(bldgs[i].X / SpatialCellMeters), (int)MathF.Floor(bldgs[i].Z / SpatialCellMeters));
                if (!_spatialGrid.TryGetValue(key, out var list)) _spatialGrid[key] = list = new List<int>(8);
                list.Add(i);
            }
        }

        private void BuildRubbleMultiMesh()
        {
            _rubbleMesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, InstanceCount = MaxCollapsedRubble, VisibleInstanceCount = 0, Mesh = new BoxMesh { Size = Vector3.One } };
            RenderingServer.MultimeshSetCustomAabb(_rubbleMesh.GetRid(), WorldBoundsAabb);
            _root.AddChild(new MultiMeshInstance3D
            {
                Name = "CollapsedBuildingsRubbleBatch", Multimesh = _rubbleMesh, CustomAabb = WorldBoundsAabb,
                ExtraCullMargin = 16384f, IgnoreOcclusionCulling = true, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.95f, Metallic = 0.02f }
            });
        }

        private void RebuildRubbleMultiMeshInstances()
        {
            if (_rubbleMesh == null || _scene?.Buildings == null) return;
            var cursor = 0;
            foreach (var idx in _rubbleIndices)
            {
                if (cursor >= MaxCollapsedRubble || idx < 0 || idx >= _scene.Buildings.Count) break;
                var b = _scene.Buildings[idx];
                var y = SampleY(b.X, b.Z) + 0.36f;
                var rot = Basis.FromEuler(new Vector3(0f, -b.YawRad, 0f)) * Basis.FromScale(new Vector3(MathF.Max(4f, b.Width * 0.86f), 0.72f, MathF.Max(4f, b.Depth * 0.86f)));
                _rubbleMesh.SetInstanceTransform(cursor, new Transform3D(rot, new Vector3(b.X, y, b.Z)));
                _rubbleMesh.SetInstanceColor(cursor, new Color(0.32f, 0.30f, 0.27f).SrgbToLinear());
                cursor++;
            }
            _rubbleMesh.VisibleInstanceCount = cursor;
        }

        private void PlayDestructionFeedback(Vector3 hitPos, bool breached, bool collapsed)
        {
            if (_spatialAudio == null) return;
            if (collapsed) _spatialAudio.PlaySpatialCue("fire_extinguish", hitPos, 0.58f);
            else if (breached) _spatialAudio.PlaySpatialCue("build_place", hitPos, 0.68f);
            else _spatialAudio.PlaySpatialCue("melee_hit", hitPos, 0.82f);
        }

        public int FindNearestBuildingIndex(Vector2 xz)
        {
            var bldgs = _scene?.Buildings;
            if (bldgs == null || bldgs.Count == 0) return 0;
            var best = 0; var bestD2 = float.MaxValue;
            for (var i = 0; i < bldgs.Count; i++)
            {
                var dx = bldgs[i].X - xz.X; var dz = bldgs[i].Z - xz.Y;
                var d2 = dx * dx + dz * dz;
                if (d2 < bestD2) { bestD2 = d2; best = i; }
            }
            return best;
        }

        private float SampleY(float x, float z) => _scene?.Terrain != null ? _scene.Terrain.Sample(x, z) : 0f;
        private static long PackCell(int cx, int cz) => ((long)cx << 32) | (uint)cz;
    }
}
