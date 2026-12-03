// GodotVehiclePool.cs — Pooled MultiMesh renderer for all 56 real svp_* and mil_* vehicle GLBs.
// Splits primary shadow-casting body/chassis (surface 0, VisibilityRangeEnd=750m) from non-shadow
// trim/light sub-surfaces (CastShadow=Off, VisibilityRangeEnd=200m), hides unused pools (Visible=false),
// and aligns every moving vehicle flush to terrain with 2-point pitch/roll slope (zero GC in SyncCars).

using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed class GodotVehiclePool
    {
        private const int DefaultPoolCapacity = 32;
        private const float GroundLiftBias = 0.02f;

        // Civilian traffic pool only — military vehicles (mil_*) are strictly gated behind AllowMilitaryEvents!
        private static readonly string[] CommonArchetypes =
        {
            "svp_sedan1", "svp_car1", "svp_car2", "svp_jeep1", "svp_jeep2",
            "svp_microbus1", "svp_microbus2", "svp_sportcar1", "svp_truck1", "svp_specialcar1"
        };

        public bool AllowMilitaryEvents { get; set; }

        private sealed class VehicleArchetypePool
        {
            public string Kind;
            public ArrayMesh Mesh;
            public float BottomY;
            public Vector3 BoundsSize;
            public Aabb LocalAabb;
            public VehicleLampRigSpec LampSpec;
            public float HalfLen, HalfWid;
            public MultiMesh BodyMultiMesh;
            public MultiMeshInstance3D BodyInstance;
            public MultiMesh TrimMultiMesh;
            public MultiMeshInstance3D TrimInstance;
            public int BaseCount;
            public int ActiveCount;
        }

        private readonly Dictionary<string, string> _glbPathByKind = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _kindToPoolIndex = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<VehicleArchetypePool> _pools = new(64);
        private readonly HashSet<string> _failedKinds = new(StringComparer.OrdinalIgnoreCase);

        private Node3D _root;
        private int _fallbackPoolIndex = -1;

        private const float WheelRadius = 0.26f;
        private const int WheelsPerCar = 4;
        private MultiMesh _wheelMm;
        private MultiMeshInstance3D _wheelInst;
        private readonly Dictionary<int, float> _wheelAngleById = new(64);
        private ulong _lastSyncMs, _lastTrafficSyncMs;
        private int _baseWheelCount;
        private IReadOnlyList<AutonomousTrafficAgent> _cachedTrafficAgents;

        public int LoadedVehicleGlbCount => _pools.Count;
        public int AvailableVehicleGlbCount => _glbPathByKind.Count;

        public void Initialize(Node3D parent, ZomberaAssetPaths paths)
        {
            _root = new Node3D { Name = "RealVehicles" };
            parent.AddChild(_root);

            ScanVehiclesDirectory(paths?.VehiclesDir);
            if (_glbPathByKind.Count == 0 && !string.IsNullOrEmpty(paths?.VehicleGlbPath) && File.Exists(paths.VehicleGlbPath))
                _glbPathByKind[Path.GetFileNameWithoutExtension(paths.VehicleGlbPath)] = paths.VehicleGlbPath;

            var opts = GodotRuntimeOptions.Parse(OS.GetCmdlineUserArgs());
            var preloadCount = opts.FastPlaytest ? 1 : CommonArchetypes.Length;
            for (var i = 0; i < preloadCount; i++)
                EnsurePoolLoaded(CommonArchetypes[i]);

            if (_pools.Count == 0)
            {
                foreach (var kv in _glbPathByKind)
                    if (EnsurePoolLoaded(kv.Key) >= 0) break;
            }

            if (_pools.Count > 0) _fallbackPoolIndex = 0;

            var totalSurfaces = 0;
            for (var i = 0; i < _pools.Count; i++)
                totalSurfaces += _pools[i].Mesh.GetSurfaceCount();
            var avg = _pools.Count > 0 ? (float)totalSurfaces / _pools.Count : 0f;
            GD.Print($"[Vehicles] Loaded={_pools.Count} AvgSurfaces={avg:F1}");
            BuildWheelPool();
        }

        public ArrayMesh GetVehicleMesh(string kind, out float bottomY, out Vector3 boundsSize)
        {
            var idx = ResolvePoolIndex(kind);
            if (idx >= 0 && idx < _pools.Count)
            {
                var p = _pools[idx];
                bottomY = p.BottomY;
                boundsSize = p.BoundsSize;
                return p.Mesh;
            }

            bottomY = 0f;
            boundsSize = new Vector3(1.9f, 1.45f, 4.1f);
            return null;
        }

        public ArrayMesh GetVehicleMesh(string kind) => GetVehicleMesh(kind, out _, out _);

        public bool TryGetVehicleLampSpec(string kind, out VehicleLampRigSpec spec)
        {
            var idx = ResolvePoolIndex(kind);
            if (idx >= 0 && idx < _pools.Count) { spec = _pools[idx].LampSpec; return true; }
            spec = GodotVehicleLampAnchors.ComputeAnchors(new Aabb(new Vector3(-0.95f, 0f, -2.06f), new Vector3(1.90f, 1.18f, 4.12f)));
            return false;
        }

        public int CollectLoadedVehicleAabbs(List<Aabb> dst)
        {
            if (dst == null) return 0;
            for (var i = 0; i < _pools.Count; i++) dst.Add(_pools[i].LocalAabb);
            return _pools.Count;
        }

        public void SyncCars(List<WorldSimCarDto> cars, WorldTerrainSampler terrain, GodotWalkableSurfaceSampler surface = null)
        {
            var poolCount = _pools.Count;
            for (var p = 0; p < poolCount; p++)
            {
                _pools[p].ActiveCount = 0;
                _pools[p].BaseCount = 0;
            }

            var carCount = cars?.Count ?? 0;
            var nowMs = Time.GetTicksMsec();
            var dt = Mathf.Clamp((nowMs - _lastSyncMs) / 1000f, 0f, 0.1f);
            _lastSyncMs = nowMs;
            EnsureWheelCapacity(0, carCount * WheelsPerCar);
            var wheelIdx = 0;

            for (var i = 0; i < carCount; i++)
            {
                var c = cars[i];
                var pool = ResolveAndPreparePool(SanitizeTrafficKind(c.Kind, c.Id));
                if (pool == null) continue;

                var xform = ComputePoseTransform(c.X, c.Y, c.Z, c.Yaw, pool, terrain, surface);
                pool.BodyMultiMesh.SetInstanceTransform(pool.ActiveCount, xform);
                pool.TrimMultiMesh?.SetInstanceTransform(pool.ActiveCount, xform);
                pool.ActiveCount++;

                _wheelAngleById.TryGetValue(c.Id, out var ang);
                if (c.Speed > 0.25f && !IsMilitaryKind(pool.Kind))
                {
                    ang = (ang + c.Speed * dt / WheelRadius) % (MathF.PI * 2f);
                    _wheelAngleById[c.Id] = ang;
                    PlaceWheels(xform, pool, ang, ref wheelIdx);
                }
            }

            for (var p = 0; p < _pools.Count; p++) _pools[p].BaseCount = _pools[p].ActiveCount;
            _baseWheelCount = wheelIdx;
            if (_cachedTrafficAgents != null && _cachedTrafficAgents.Count > 0)
            {
                AppendTrafficInternal(_cachedTrafficAgents, terrain, surface, 0f);
                return;
            }
            FinalizePoolVisibility(wheelIdx);
        }

        public void SyncAutonomousTraffic(
            IReadOnlyList<AutonomousTrafficAgent> agents,
            WorldTerrainSampler terrain,
            GodotWalkableSurfaceSampler surface = null)
        {
            _cachedTrafficAgents = agents;
            if (_wheelMm == null) return;
            var nowMs = Time.GetTicksMsec();
            var dt = _lastTrafficSyncMs == 0 ? 0f : Mathf.Clamp((nowMs - _lastTrafficSyncMs) / 1000f, 0f, 0.1f);
            _lastTrafficSyncMs = nowMs;
            AppendTrafficInternal(agents, terrain, surface, dt);
        }

        private void AppendTrafficInternal(
            IReadOnlyList<AutonomousTrafficAgent> agents,
            WorldTerrainSampler terrain,
            GodotWalkableSurfaceSampler surface,
            float dt)
        {
            for (var p = 0; p < _pools.Count; p++) _pools[p].ActiveCount = _pools[p].BaseCount;
            var count = agents?.Count ?? 0;
            var wheelIdx = _baseWheelCount;
            EnsureWheelCapacity(_baseWheelCount, _baseWheelCount + count * WheelsPerCar);

            for (var i = 0; i < count; i++)
            {
                var a = agents[i];
                var pool = ResolveAndPreparePool(SanitizeTrafficKind(a.VehicleKind, a.AgentId));
                if (pool == null) continue;

                var xform = ComputePoseTransform(a.X, a.Y, a.Z, a.YawRad, pool, terrain, surface);
                pool.BodyMultiMesh.SetInstanceTransform(pool.ActiveCount, xform);
                pool.TrimMultiMesh?.SetInstanceTransform(pool.ActiveCount, xform);
                pool.ActiveCount++;

                _wheelAngleById.TryGetValue(a.AgentId, out var ang);
                if (a.CurrentSpeedMps > 0.1f && dt > 0f)
                {
                    ang = (ang + a.CurrentSpeedMps * dt / WheelRadius) % (MathF.PI * 2f);
                    _wheelAngleById[a.AgentId] = ang;
                }
                if (!IsMilitaryKind(pool.Kind)) PlaceWheels(xform, pool, ang, ref wheelIdx);
            }
            FinalizePoolVisibility(wheelIdx);
        }

        private VehicleArchetypePool ResolveAndPreparePool(string kind)
        {
            var poolIdx = ResolvePoolIndex(kind);
            if (poolIdx < 0) return null;
            var pool = _pools[poolIdx];
            if (pool.ActiveCount >= pool.BodyMultiMesh.InstanceCount) GrowPoolCapacity(pool);
            return pool;
        }

        private void EnsureWheelCapacity(int existingCount, int required)
        {
            if (_wheelMm == null || _wheelMm.InstanceCount >= required) return;
            var newCap = Math.Max(required * 2, DefaultPoolCapacity * WheelsPerCar);
            if (existingCount > 0) ResizeMultiMesh(_wheelMm, existingCount, newCap);
            else _wheelMm.InstanceCount = newCap;
        }

        private void FinalizePoolVisibility(int wheelIdx)
        {
            if (_wheelMm != null)
            {
                _wheelMm.VisibleInstanceCount = wheelIdx;
                _wheelInst.Visible = wheelIdx > 0;
            }
            for (var p = 0; p < _pools.Count; p++)
            {
                var pool = _pools[p];
                var hasActive = pool.ActiveCount > 0;
                pool.BodyMultiMesh.VisibleInstanceCount = pool.ActiveCount;
                pool.BodyInstance.Visible = hasActive;
                if (pool.TrimMultiMesh != null)
                {
                    pool.TrimMultiMesh.VisibleInstanceCount = pool.ActiveCount;
                    pool.TrimInstance.Visible = hasActive;
                }
            }
        }

        private void ScanVehiclesDirectory(string vehiclesDir)
        {
            if (string.IsNullOrWhiteSpace(vehiclesDir) || !Directory.Exists(vehiclesDir)) return;
            var files = Directory.GetFiles(vehiclesDir, "*.glb", SearchOption.TopDirectoryOnly);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < files.Length; i++)
            {
                var stem = Path.GetFileNameWithoutExtension(files[i]);
                if (!string.IsNullOrEmpty(stem)) _glbPathByKind[stem] = files[i];
            }
        }

        private int ResolvePoolIndex(string kind)
        {
            if (string.IsNullOrWhiteSpace(kind)) return _fallbackPoolIndex;
            if (_kindToPoolIndex.TryGetValue(kind, out var existing)) return existing;

            var loaded = EnsurePoolLoaded(kind);
            if (loaded >= 0) return loaded;

            var fallback = FindFamilyFallback(kind);
            _kindToPoolIndex[kind] = fallback;
            return fallback;
        }

        private int EnsurePoolLoaded(string kind)
        {
            if (string.IsNullOrWhiteSpace(kind) || _failedKinds.Contains(kind)) return -1;
            if (_kindToPoolIndex.TryGetValue(kind, out var existing)) return existing;
            if (!_glbPathByKind.TryGetValue(kind, out var glbPath)) return -1;

            var fullMesh = GodotGlbMeshExtractor.ExtractMergedMesh(glbPath, out var bottomY, out var boundsSize, out _);
            if (fullMesh == null) { _failedKinds.Add(kind); return -1; }

            var surfCount = fullMesh.GetSurfaceCount();
            var bodyMesh = surfCount > 1 ? GodotGlbMeshExtractor.ExtractSurfaceRange(fullMesh, 0, 1) : fullMesh;
            var trimMesh = surfCount > 1 ? GodotGlbMeshExtractor.ExtractSurfaceRange(fullMesh, 1, surfCount - 1) : null;

            var (bodyMm, bodyInst) = CreateMultiMeshNode($"VehPool_{kind}", bodyMesh, GeometryInstance3D.ShadowCastingSetting.On);
            MultiMesh trimMm = null;
            MultiMeshInstance3D trimInst = null;
            if (trimMesh != null)
                (trimMm, trimInst) = CreateMultiMeshNode($"VehTrim_{kind}", trimMesh, GeometryInstance3D.ShadowCastingSetting.Off);

            var localAabb = fullMesh.GetAabb();
            var pool = new VehicleArchetypePool
            {
                Kind = kind, Mesh = fullMesh, BottomY = bottomY, BoundsSize = boundsSize,
                LocalAabb = localAabb, LampSpec = GodotVehicleLampAnchors.ComputeAnchors(localAabb),
                HalfLen = Math.Clamp(boundsSize.Z * 0.42f, 1.1f, 3.4f),
                HalfWid = Math.Clamp(boundsSize.X * 0.42f, 0.65f, 1.5f),
                BodyMultiMesh = bodyMm, BodyInstance = bodyInst,
                TrimMultiMesh = trimMm, TrimInstance = trimInst
            };

            var idx = _pools.Count;
            _pools.Add(pool);
            _kindToPoolIndex[kind] = idx;
            if (_fallbackPoolIndex < 0) _fallbackPoolIndex = idx;
            return idx;
        }

        private (MultiMesh, MultiMeshInstance3D) CreateMultiMeshNode(
            string name, ArrayMesh mesh, GeometryInstance3D.ShadowCastingSetting shadowMode)
        {
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = false,
                InstanceCount = DefaultPoolCapacity,
                VisibleInstanceCount = 0,
                Mesh = mesh
            };
            var mmi = new MultiMeshInstance3D
            {
                Name = name,
                Multimesh = mm,
                CastShadow = shadowMode,
                ExtraCullMargin = 64f,
                IgnoreOcclusionCulling = true,
                VisibilityRangeEnd = 0f,
                Visible = false
            };
            _root.AddChild(mmi);
            return (mm, mmi);
        }

        private void BuildWheelPool()
        {
            var wheelMat = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.08f, 0.085f, 0.09f).SrgbToLinear(),
                Roughness = 0.88f,
                Metallic = 0.05f
            };
            var wheelMesh = new CylinderMesh
            {
                TopRadius = WheelRadius, BottomRadius = WheelRadius, Height = 0.09f,
                RadialSegments = 12, Rings = 1, Material = wheelMat
            };
            _wheelMm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = false, InstanceCount = DefaultPoolCapacity * WheelsPerCar,
                VisibleInstanceCount = 0, Mesh = wheelMesh
            };
            _wheelInst = new MultiMeshInstance3D
            {
                Name = "VehWheels", Multimesh = _wheelMm, MaterialOverride = wheelMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                ExtraCullMargin = 64f, IgnoreOcclusionCulling = true,
                VisibilityRangeEnd = 0f, Visible = false
            };
            _root.AddChild(_wheelInst);
            _lastSyncMs = Time.GetTicksMsec();
        }

        // Rolls 4 matte dark-rubber hub/tire discs snugly inside each vehicle's AABB wheel arches (det +1 right-handed basis!).
        private void PlaceWheels(Transform3D xform, VehicleArchetypePool pool, float angle, ref int wheelIdx)
        {
            var b = xform.Basis;
            Vector3 right = b.X, up = b.Y, fwd = b.Z;
            var c = MathF.Cos(angle); var s = MathF.Sin(angle);
            var rolledUp = up * c + fwd * s;
            var rolledFwd = fwd * c - up * s;
            var wheelR = Math.Clamp(pool.BoundsSize.Y * 0.21f, 0.22f, 0.29f);
            var radScale = wheelR / WheelRadius;
            var wb = new Basis(-rolledUp * radScale, right, rolledFwd * radScale); // det +1: (-up) x right = +fwd
            var hw = Math.Clamp(pool.BoundsSize.X * 0.43f, 0.58f, 1.15f);
            var hl = Math.Clamp(pool.BoundsSize.Z * 0.30f, 0.95f, 1.95f);
            var yOff = up * (pool.BottomY + wheelR);
            for (var sx = -1; sx <= 1; sx += 2)
            for (var sz = -1; sz <= 1; sz += 2)
            {
                if (wheelIdx >= _wheelMm.InstanceCount) return;
                var pos = xform.Origin + yOff + right * (sx * hw) + fwd * (sz * hl);
                _wheelMm.SetInstanceTransform(wheelIdx++, new Transform3D(wb, pos));
            }
        }

        private string SanitizeTrafficKind(string kind, int carId) =>
            !AllowMilitaryEvents && IsMilitaryKind(kind)
                ? CommonArchetypes[Math.Abs(carId) % CommonArchetypes.Length]
                : kind;

        public static bool IsMilitaryKind(string kind) =>
            !string.IsNullOrWhiteSpace(kind) && (
                kind.StartsWith("mil_", StringComparison.OrdinalIgnoreCase)
                || kind.Contains("tank", StringComparison.OrdinalIgnoreCase)
                || kind.Contains("armored", StringComparison.OrdinalIgnoreCase)
                || kind.Contains("apc", StringComparison.OrdinalIgnoreCase)
                || kind.Contains("military", StringComparison.OrdinalIgnoreCase));

        private int FindFamilyFallback(string kind)
        {
            var isMil = kind.StartsWith("mil_", StringComparison.OrdinalIgnoreCase);
            for (var i = 0; i < _pools.Count; i++)
                if (_pools[i].Kind.StartsWith("mil_", StringComparison.OrdinalIgnoreCase) == isMil) return i;
            return _fallbackPoolIndex;
        }

        private static void GrowPoolCapacity(VehicleArchetypePool pool)
        {
            var newCap = Math.Max(DefaultPoolCapacity, pool.BodyMultiMesh.InstanceCount * 2);
            ResizeMultiMesh(pool.BodyMultiMesh, pool.ActiveCount, newCap);
            if (pool.TrimMultiMesh != null) ResizeMultiMesh(pool.TrimMultiMesh, pool.ActiveCount, newCap);
        }

        private static void ResizeMultiMesh(MultiMesh mm, int activeCount, int newCap)
        {
            var saved = new Transform3D[activeCount];
            for (var i = 0; i < activeCount; i++) saved[i] = mm.GetInstanceTransform(i);
            mm.InstanceCount = newCap;
            for (var i = 0; i < activeCount; i++) mm.SetInstanceTransform(i, saved[i]);
        }

        private static Transform3D ComputePoseTransform(
            float x, float y, float z, float yaw, VehicleArchetypePool pool, WorldTerrainSampler terrain, GodotWalkableSurfaceSampler surface)
        {
            // Sim moves cars along (sin Yaw, cos Yaw) at raw (X,Z); forward-facing needs +Yaw, not -Yaw.
            var fx = MathF.Sin(yaw); var fz = MathF.Cos(yaw);
            var rx = MathF.Cos(yaw); var rz = -MathF.Sin(yaw);
            if (surface?.CrossingData?.TryTunnelCarPose(new Vector2(x, z), y, new Vector2(fx, fz), out var laneY, out var pitch) == true)
                return new Transform3D(Basis.FromEuler(new Vector3(pitch, yaw, 0f)), new Vector3(x, laneY - pool.BottomY + GroundLiftBias, z));

            if (terrain == null && surface == null)
                return new Transform3D(Basis.FromEuler(new Vector3(0f, yaw, 0f)), new Vector3(x, y - pool.BottomY + GroundLiftBias, z));

            var halfLen = pool.HalfLen; var halfWid = pool.HalfWid;
            var yCenter = SampleGround(terrain, surface, x, z);
            var yFront = SampleGround(terrain, surface, x + fx * halfLen, z + fz * halfLen);
            var yBack = SampleGround(terrain, surface, x - fx * halfLen, z - fz * halfLen);
            var yRight = SampleGround(terrain, surface, x + rx * halfWid, z + rz * halfWid);
            var yLeft = SampleGround(terrain, surface, x - rx * halfWid, z - rz * halfWid);

            var pitchDy = Math.Clamp(yFront - yBack, -halfLen * 0.72f, halfLen * 0.72f);
            var rollDy = Math.Clamp(yRight - yLeft, -halfWid * 0.55f, halfWid * 0.55f);

            var fwd = new Vector3(fx * (2f * halfLen), pitchDy, fz * (2f * halfLen)).Normalized();
            var right = new Vector3(rx * (2f * halfWid), rollDy, rz * (2f * halfWid)).Normalized();
            var up = fwd.Cross(right);
            up = up.LengthSquared() < 1e-5f ? Vector3.Up : up.Normalized();
            if (up.Y < 0f) up = -up;

            right = up.Cross(fwd).Normalized();
            var avgY = (yCenter * 2f + yFront + yBack) * 0.25f;
            return new Transform3D(new Basis(right, up, fwd), new Vector3(x, MathF.Max(yCenter, avgY) - pool.BottomY + GroundLiftBias, z));
        }

        private static float SampleGround(WorldTerrainSampler terrain, GodotWalkableSurfaceSampler surface, float x, float z) =>
            surface != null ? surface.SampleGroundY(terrain, x, z) : terrain.Sample(x, z);
    }
}
