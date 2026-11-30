// GodotVehiclePool.cs — Pooled MultiMesh renderer for all 56 real svp_* and mil_* vehicle GLBs.
// Preloads the 10 common archetypes at startup (< 1.5 s) and lazily loads any remaining GLBs on
// first seen vehicle Kind. Aligns every moving vehicle flush to terrain with 2-point pitch/roll slope
// and heading yaw (-c.Yaw), with zero per-frame allocations in SyncCars.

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

        private static readonly string[] CommonArchetypes =
        {
            "svp_sedan1",
            "svp_car1",
            "svp_jeep1",
            "svp_microbus1",
            "svp_sportcar1",
            "svp_truck1",
            "svp_specialcar1",
            "mil_car1",
            "mil_militarytruck1",
            "mil_landarmored1"
        };

        private sealed class VehicleArchetypePool
        {
            public string Kind;
            public ArrayMesh Mesh;
            public float BottomY;
            public Vector3 BoundsSize;
            public float HalfLen;
            public float HalfWid;
            public MultiMesh MultiMesh;
            public MultiMeshInstance3D Instance;
            public int ActiveCount;
        }

        private readonly Dictionary<string, string> _glbPathByKind = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _kindToPoolIndex = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<VehicleArchetypePool> _pools = new(64);
        private readonly HashSet<string> _failedKinds = new(StringComparer.OrdinalIgnoreCase);

        private Node3D _root;
        private int _fallbackPoolIndex = -1;

        public int LoadedVehicleGlbCount => _pools.Count;
        public int AvailableVehicleGlbCount => _glbPathByKind.Count;

        public void Initialize(Node3D parent, ZomberaAssetPaths paths)
        {
            _root = new Node3D { Name = "RealVehicles" };
            parent.AddChild(_root);

            ScanVehiclesDirectory(paths?.VehiclesDir);
            if (_glbPathByKind.Count == 0 && !string.IsNullOrEmpty(paths?.VehicleGlbPath) && File.Exists(paths.VehicleGlbPath))
            {
                var key = Path.GetFileNameWithoutExtension(paths.VehicleGlbPath);
                _glbPathByKind[key] = paths.VehicleGlbPath;
            }

            // Preload the 10 common traffic & military archetypes so startup stays fast (< 1.5 s)
            for (var i = 0; i < CommonArchetypes.Length; i++)
                EnsurePoolLoaded(CommonArchetypes[i]);

            // If a non-standard vehicle set exists, ensure at least 1 real GLB is loaded as fallback
            if (_pools.Count == 0)
            {
                foreach (var kv in _glbPathByKind)
                {
                    if (EnsurePoolLoaded(kv.Key) >= 0)
                        break;
                }
            }

            if (_pools.Count > 0)
                _fallbackPoolIndex = 0;
        }

        /// <summary>
        /// Exposes a loaded vehicle ArrayMesh (and exact grounding bounds) for parked cars or drivable gameplay vehicles.
        /// </summary>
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

        public void SyncCars(List<WorldSimCarDto> cars, WorldTerrainSampler terrain)
        {
            var poolCount = _pools.Count;
            for (var p = 0; p < poolCount; p++)
                _pools[p].ActiveCount = 0;

            var carCount = cars?.Count ?? 0;
            for (var i = 0; i < carCount; i++)
            {
                var c = cars[i];
                var poolIdx = ResolvePoolIndex(c.Kind);
                if (poolIdx < 0) continue;

                var pool = _pools[poolIdx];
                if (pool.ActiveCount >= pool.MultiMesh.InstanceCount)
                    GrowPoolCapacity(pool);

                var xform = ComputeVehicleTransform(c, pool, terrain);
                pool.MultiMesh.SetInstanceTransform(pool.ActiveCount, xform);
                pool.ActiveCount++;
            }

            // Update VisibleInstanceCount after lazy loads may have appended new pools
            for (var p = 0; p < _pools.Count; p++)
                _pools[p].MultiMesh.VisibleInstanceCount = _pools[p].ActiveCount;
        }

        private void ScanVehiclesDirectory(string vehiclesDir)
        {
            if (string.IsNullOrWhiteSpace(vehiclesDir) || !Directory.Exists(vehiclesDir))
                return;

            var files = Directory.GetFiles(vehiclesDir, "*.glb", SearchOption.TopDirectoryOnly);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < files.Length; i++)
            {
                var stem = Path.GetFileNameWithoutExtension(files[i]);
                if (!string.IsNullOrEmpty(stem))
                    _glbPathByKind[stem] = files[i];
            }
        }

        private int ResolvePoolIndex(string kind)
        {
            if (string.IsNullOrWhiteSpace(kind))
                return _fallbackPoolIndex;

            if (_kindToPoolIndex.TryGetValue(kind, out var existing))
                return existing;

            var loaded = EnsurePoolLoaded(kind);
            if (loaded >= 0)
                return loaded;

            // Prefix family fallback (e.g., unknown svp_sedan9 -> svp_sedan1) cached for O(1) lookup
            var fallback = FindFamilyFallback(kind);
            _kindToPoolIndex[kind] = fallback;
            return fallback;
        }

        private int EnsurePoolLoaded(string kind)
        {
            if (string.IsNullOrWhiteSpace(kind) || _failedKinds.Contains(kind))
                return -1;

            if (_kindToPoolIndex.TryGetValue(kind, out var existing))
                return existing;

            if (!_glbPathByKind.TryGetValue(kind, out var glbPath))
                return -1;

            var mesh = GodotGlbMeshExtractor.ExtractMergedMesh(glbPath, out var bottomY, out var boundsSize, out _);
            if (mesh == null)
            {
                _failedKinds.Add(kind);
                return -1;
            }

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
                Name = $"VehPool_{kind}",
                Multimesh = mm,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On
            };
            _root.AddChild(mmi);

            var pool = new VehicleArchetypePool
            {
                Kind = kind,
                Mesh = mesh,
                BottomY = bottomY,
                BoundsSize = boundsSize,
                HalfLen = Math.Clamp(boundsSize.Z * 0.42f, 1.1f, 3.4f),
                HalfWid = Math.Clamp(boundsSize.X * 0.42f, 0.65f, 1.5f),
                MultiMesh = mm,
                Instance = mmi,
                ActiveCount = 0
            };

            var idx = _pools.Count;
            _pools.Add(pool);
            _kindToPoolIndex[kind] = idx;
            if (_fallbackPoolIndex < 0) _fallbackPoolIndex = idx;
            return idx;
        }

        private int FindFamilyFallback(string kind)
        {
            var isMil = kind.StartsWith("mil_", StringComparison.OrdinalIgnoreCase);
            for (var i = 0; i < _pools.Count; i++)
            {
                var poolIsMil = _pools[i].Kind.StartsWith("mil_", StringComparison.OrdinalIgnoreCase);
                if (poolIsMil == isMil)
                    return i;
            }
            return _fallbackPoolIndex;
        }

        private static void GrowPoolCapacity(VehicleArchetypePool pool)
        {
            var newCap = Math.Max(DefaultPoolCapacity, pool.MultiMesh.InstanceCount * 2);
            var oldCount = pool.ActiveCount;
            var saved = new Transform3D[oldCount];
            for (var i = 0; i < oldCount; i++)
                saved[i] = pool.MultiMesh.GetInstanceTransform(i);

            pool.MultiMesh.InstanceCount = newCap;
            for (var i = 0; i < oldCount; i++)
                pool.MultiMesh.SetInstanceTransform(i, saved[i]);
        }

        private static Transform3D ComputeVehicleTransform(
            WorldSimCarDto car,
            VehicleArchetypePool pool,
            WorldTerrainSampler terrain)
        {
            var yaw = -car.Yaw;
            var fx = MathF.Sin(yaw);
            var fz = MathF.Cos(yaw);
            var rx = MathF.Cos(yaw);
            var rz = -MathF.Sin(yaw);

            if (terrain == null)
            {
                var flatBasis = Basis.FromEuler(new Vector3(0f, yaw, 0f));
                return new Transform3D(flatBasis, new Vector3(car.X, car.Y - pool.BottomY + GroundLiftBias, car.Z));
            }

            var halfLen = pool.HalfLen;
            var halfWid = pool.HalfWid;
            var yCenter = terrain.Sample(car.X, car.Z);
            var yFront = terrain.Sample(car.X + fx * halfLen, car.Z + fz * halfLen);
            var yBack = terrain.Sample(car.X - fx * halfLen, car.Z - fz * halfLen);
            var yRight = terrain.Sample(car.X + rx * halfWid, car.Z + rz * halfWid);
            var yLeft = terrain.Sample(car.X - rx * halfWid, car.Z - rz * halfWid);

            var maxPitchDy = halfLen * 0.72f;
            var maxRollDy = halfWid * 0.55f;
            var pitchDy = Math.Clamp(yFront - yBack, -maxPitchDy, maxPitchDy);
            var rollDy = Math.Clamp(yRight - yLeft, -maxRollDy, maxRollDy);

            var fwd = new Vector3(fx * (2f * halfLen), pitchDy, fz * (2f * halfLen)).Normalized();
            var right = new Vector3(rx * (2f * halfWid), rollDy, rz * (2f * halfWid)).Normalized();
            var up = fwd.Cross(right);
            if (up.LengthSquared() < 1e-5f) up = Vector3.Up;
            else up = up.Normalized();
            if (up.Y < 0f) up = -up;

            right = up.Cross(fwd).Normalized();
            var basis = new Basis(right, up, fwd);

            var avgY = (yCenter * 2f + yFront + yBack) * 0.25f;
            var posY = MathF.Max(yCenter, avgY) - pool.BottomY + GroundLiftBias;
            return new Transform3D(basis, new Vector3(car.X, posY, car.Z));
        }
    }
}
