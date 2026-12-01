// GodotPhysicsAndNavSystem.cs — Jolt Physics terrain + bounded nearby building static colliders,
// non-blocking async streaming NavigationServer3D rebake (double-buffered, zero main-thread hitch),
// dynamic NavigationObstacle3D carving, and multi-storey NavigationLink3D stairs for Godot 4.7.2.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed class GodotPhysicsAndNavSystem
    {
        private const int HeightGridSize = 129;
        private const float HeightCellStep = 3.5f;
        private const float BuildingColliderRadius = 220f;
        private const int MaxBuildingColliders = 192;
        private const float NavHalfExtent = 96f;
        private const int NavGridSteps = 40;
        private const float NavRebakeDistanceSq = 75f * 75f;
        private const int MaxStairLinks = 24;

        private readonly List<FootprintBox> _solidFootprints = new(MaxBuildingColliders + 32);
        private readonly List<NavigationObstacle3D> _dynamicObstacles = new(32);
        private readonly List<Node3D> _placedBarricades = new(32);
        private readonly HashSet<int> _breachedBuildingIndices = new(32);
        private readonly Dictionary<int, CollisionShape3D> _buildingColliderShapes = new(MaxBuildingColliders);
        private readonly Vector3[] _navTerrainFaces = new Vector3[NavGridSteps * NavGridSteps * 6];
        private readonly Vector3[] _navBoxFaces = new Vector3[24];
        private readonly Stopwatch _asyncBakeWatch = new();

        private Node3D _root;
        private StaticBody3D _terrainBody;
        private NavigationRegion3D _navRegion;
        private NavigationMesh _navMesh;
        private NavigationMesh _stagingNavMesh;
        private Callable _asyncBakeCallback;
        private bool _bakeInFlight;
        private bool _isSmokeTest;
        private LoadedWorldSimScene _scene;
        private Vector2 _navCenterXZ;
        private PhysicsRayQueryParameters3D _rayQuery;
        private StandardMaterial3D _barricadeMat;
        private Func<float, float, float> _modifiedTerrainSampler;
        private int _baseJoltColliderCount, _editableTerrainColliderCount;
        private bool _navRebakePending;
        private Vector2 _pendingNavCenterXZ;

        public int JoltColliderCount => _baseJoltColliderCount + _editableTerrainColliderCount;
        public double LastNavBakeMs { get; private set; }
        public int DynamicObstacleCount => _dynamicObstacles.Count;
        public int StairLinkCount { get; private set; }
        public bool IsNavBakeInFlight => _bakeInFlight;
        public NavigationRegion3D NavRegion => _navRegion;
        public StaticBody3D TerrainBody => _terrainBody;

        private readonly struct FootprintBox
        {
            public readonly float X, Z, HalfW, HalfD, CosYaw, SinYaw;

            public FootprintBox(float x, float z, float halfW, float halfD, float yawRad)
            {
                X = x; Z = z; HalfW = halfW; HalfD = halfD;
                CosYaw = MathF.Cos(yawRad); SinYaw = MathF.Sin(yawRad);
            }
        }

        public void Initialize(Node3D parent, LoadedWorldSimScene scene, Vector2 focusXZ)
        {
            _scene = scene;
            _navCenterXZ = focusXZ;
            _bakeInFlight = false;
            _solidFootprints.Clear();
            _dynamicObstacles.Clear();
            _placedBarricades.Clear();
            _breachedBuildingIndices.Clear();
            _buildingColliderShapes.Clear();
            _baseJoltColliderCount = 0;
            _editableTerrainColliderCount = 0;
            _navRebakePending = false;
            StairLinkCount = 0;

            _root = new Node3D { Name = "PhysicsAndNavRoot" };
            parent.AddChild(_root);

            _barricadeMat = new StandardMaterial3D { AlbedoColor = new Color(0.52f, 0.36f, 0.24f), Roughness = 0.85f, Metallic = 0.08f };
            _rayQuery = new PhysicsRayQueryParameters3D { CollisionMask = 1 };
            _asyncBakeCallback = Callable.From(OnAsyncNavBakeCompleted);

            BuildTerrainCollider(scene?.Terrain, focusXZ);
            BuildBuildingColliders(scene, focusXZ);
            BuildNavigationRegion(scene, focusXZ);
            BuildMultiStoreyStairLinks(scene, focusXZ);
        }

        public void SetModifiedTerrainSampler(Func<float, float, float> sampler) => _modifiedTerrainSampler = sampler;

        public void SetBuildingColliderExcluded(int buildingIndex, bool excluded)
        {
            if (buildingIndex < 0) return;
            if (excluded) _breachedBuildingIndices.Add(buildingIndex);
            else _breachedBuildingIndices.Remove(buildingIndex);
            if (_buildingColliderShapes.TryGetValue(buildingIndex, out var shape) && GodotObject.IsInstanceValid(shape))
                shape.Disabled = excluded;
        }

        public void NotifyBuildingBreached(Vector2 worldXZ, int buildingIndex = -1)
        {
            if (buildingIndex >= 0) SetBuildingColliderExcluded(buildingIndex, true);
            if (_isSmokeTest || _scene == null || _navRegion == null) return;
            if (_bakeInFlight) { _navRebakePending = true; _pendingNavCenterXZ = worldXZ; return; }
            _navCenterXZ = worldXZ;
            BeginAsyncNavigationBake(_scene, worldXZ);
        }

        public void RequestTerrainNavRebake(Vector2 focusXZ, int editableTerrainColliderCount)
        {
            _editableTerrainColliderCount = Math.Max(0, editableTerrainColliderCount);
            if (_scene == null || _navRegion == null) return;
            if (_bakeInFlight)
            {
                _navRebakePending = true;
                _pendingNavCenterXZ = focusXZ;
                return;
            }
            _navCenterXZ = focusXZ;
            BeginAsyncNavigationBake(_scene, focusXZ);
        }

        public void UpdateStreaming(Vector2 focusXZ)
        {
            if (_scene == null || _navRegion == null || _bakeInFlight) return;
            var dx = focusXZ.X - _navCenterXZ.X;
            var dz = focusXZ.Y - _navCenterXZ.Y;
            if (dx * dx + dz * dz < NavRebakeDistanceSq) return;

            _navCenterXZ = focusXZ;
            BeginAsyncNavigationBake(_scene, focusXZ);
        }

        public bool TryRaycastWorld(
            Vector3 from, Vector3 to, out Vector3 hitPos, out Vector3 hitNormal, out Node3D hitCollider, uint mask = 1)
        {
            hitPos = Vector3.Zero;
            hitNormal = Vector3.Up;
            hitCollider = null;
            return TryPhysicsRaycast(from, to, mask, out hitPos, out hitNormal, out hitCollider)
                || TryAnalyticalTerrainRay(from, to, out hitPos, out hitNormal);
        }

        public bool IsPlacementBlocked(Vector3 worldPos, Vector3 halfExtents)
        {
            var pad = MathF.Max(halfExtents.X, halfExtents.Z);
            for (var i = 0; i < _solidFootprints.Count; i++)
            {
                var box = _solidFootprints[i];
                var dx = worldPos.X - box.X;
                var dz = worldPos.Z - box.Z;
                var lx = dx * box.CosYaw - dz * box.SinYaw;
                var lz = dx * box.SinYaw + dz * box.CosYaw;
                if (MathF.Abs(lx) < box.HalfW + pad && MathF.Abs(lz) < box.HalfD + pad)
                    return true;
            }
            return false;
        }

        public NavigationObstacle3D AddBarricadeObstacle(Vector3 pos, Vector3 size, float yawRad = 0f)
        {
            if (_root == null) return null;

            var rot = Basis.FromEuler(new Vector3(0f, yawRad, 0f));
            var body = new StaticBody3D
            {
                Name = $"Barricade_{_placedBarricades.Count}",
                CollisionLayer = 1, CollisionMask = 1,
                Transform = new Transform3D(rot, pos + new Vector3(0f, size.Y * 0.5f, 0f))
            };
            body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
            body.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = _barricadeMat });
            _root.AddChild(body);
            _placedBarricades.Add(body);
            _baseJoltColliderCount++;

            var hx = size.X * 0.5f + 0.15f;
            var hz = size.Z * 0.5f + 0.15f;
            var obstacle = new NavigationObstacle3D
            {
                Name = $"BarricadeNavObstacle_{_dynamicObstacles.Count}",
                Transform = new Transform3D(rot, pos),
                Radius = MathF.Max(hx, hz), Height = size.Y,
                AffectNavigationMesh = true, CarveNavigationMesh = true, AvoidanceEnabled = true,
                Vertices = new[]
                {
                    new Vector3(-hx, 0f, -hz), new Vector3(hx, 0f, -hz),
                    new Vector3(hx, 0f, hz), new Vector3(-hx, 0f, hz)
                }
            };
            _root.AddChild(obstacle);
            _dynamicObstacles.Add(obstacle);
            _solidFootprints.Add(new FootprintBox(pos.X, pos.Z, size.X * 0.5f, size.Z * 0.5f, -yawRad));
            return obstacle;
        }

        public NavigationLink3D AddStairLink(Vector3 startWorld, Vector3 endWorld, bool bidirectional = true)
        {
            if (_root == null) return null;
            var link = new NavigationLink3D { Name = $"StairLink_{StairLinkCount}", Bidirectional = bidirectional, StartPosition = startWorld, EndPosition = endWorld, EnterCost = 1.0f, TravelCost = 1.25f };
            _root.AddChild(link);
            StairLinkCount++;
            return link;
        }

        private void BuildTerrainCollider(WorldTerrainSampler terrain, Vector2 focusXZ)
        {
            var heights = new float[HeightGridSize * HeightGridSize];
            var half = (HeightGridSize - 1) * 0.5f;
            for (var gz = 0; gz < HeightGridSize; gz++)
            {
                var wz = focusXZ.Y + (gz - half) * HeightCellStep;
                var row = gz * HeightGridSize;
                for (var gx = 0; gx < HeightGridSize; gx++)
                    heights[row + gx] = SampleHeight(terrain, focusXZ.X + (gx - half) * HeightCellStep, wz);
            }

            var shape = new HeightMapShape3D { MapWidth = HeightGridSize, MapDepth = HeightGridSize, MapData = heights };
            _terrainBody = new StaticBody3D
            {
                Name = "JoltTerrainCollider", CollisionLayer = 1, CollisionMask = 1,
                Position = new Vector3(focusXZ.X, 0f, focusXZ.Y)
            };
            _terrainBody.AddChild(new CollisionShape3D
            {
                Name = "TerrainHeightShape", Shape = shape,
                Scale = new Vector3(HeightCellStep, 1f, HeightCellStep)
            });
            _root.AddChild(_terrainBody);
            _baseJoltColliderCount++;
        }

        private void BuildBuildingColliders(LoadedWorldSimScene scene, Vector2 focusXZ)
        {
            if (scene?.Buildings == null || scene.Buildings.Count == 0) return;
            var r2 = BuildingColliderRadius * BuildingColliderRadius;
            var group = new Node3D { Name = "JoltBuildingColliders" };
            _root.AddChild(group);

            var added = 0;
            for (var i = 0; i < scene.Buildings.Count && added < MaxBuildingColliders; i++)
            {
                var b = scene.Buildings[i];
                var dx = b.X - focusXZ.X; var dz = b.Z - focusXZ.Y;
                if (dx * dx + dz * dz > r2) continue;

                var groundY = SampleHeight(scene.Terrain, b.X, b.Z);
                var w = Math.Clamp(b.Width, 4f, 65f);
                var d = Math.Clamp(b.Depth, 4f, 65f);
                var h = Math.Clamp(b.Height, 3.8f, 34f) + 1.6f;

                var body = new StaticBody3D
                {
                    Name = $"BldgCol_{i}", CollisionLayer = 1, CollisionMask = 1,
                    Transform = new Transform3D(Basis.FromEuler(new Vector3(0f, -b.YawRad, 0f)), new Vector3(b.X, groundY - 1.6f + h * 0.5f, b.Z))
                };
                body.SetMeta("building_idx", i);
                var colShape = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(w, h, d) } };
                body.AddChild(colShape);
                _buildingColliderShapes[i] = colShape;
                group.AddChild(body);

                _solidFootprints.Add(new FootprintBox(b.X, b.Z, w * 0.5f, d * 0.5f, b.YawRad));
                _baseJoltColliderCount++;
                added++;
            }
        }

        private static NavigationMesh CreateNavMeshConfig() => new()
        {
            CellSize = 0.50f, CellHeight = 0.25f,
            AgentRadius = 0.50f, AgentHeight = 1.75f,
            AgentMaxClimb = 0.50f, AgentMaxSlope = 42.0f,
            GeometryParsedGeometryType = NavigationMesh.ParsedGeometryType.StaticColliders
        };

        private void BuildNavigationRegion(LoadedWorldSimScene scene, Vector2 focusXZ)
        {
            _navMesh = CreateNavMeshConfig();
            _stagingNavMesh = CreateNavMeshConfig();
            _navRegion = new NavigationRegion3D { Name = "StreamingCityNavRegion", NavigationMesh = _navMesh };
            _root.AddChild(_navRegion);
            var opts = GodotRuntimeOptions.Parse(OS.GetCmdlineUserArgs());
            _isSmokeTest = opts.SmokeTest;
            if (opts.FastPlaytest) return;
            if (opts.SmokeTest) BakeLocalNavigationMeshSync(scene, focusXZ);
            else BeginAsyncNavigationBake(scene, focusXZ);
        }

        private void BakeLocalNavigationMeshSync(LoadedWorldSimScene scene, Vector2 focusXZ)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var sourceGeom = BuildSourceGeometry(scene, focusXZ);
                NavigationServer3D.BakeFromSourceGeometryData(_navMesh, sourceGeom);
                _navRegion.NavigationMesh = _navMesh;
            }
            catch (Exception ex) { GD.PrintErr($"[GodotPhysicsAndNavSystem] NavMesh bake warning: {ex.Message}"); }
            finally { sw.Stop(); LastNavBakeMs = sw.Elapsed.TotalMilliseconds; }
        }

        private void BeginAsyncNavigationBake(LoadedWorldSimScene scene, Vector2 focusXZ)
        {
            if (_stagingNavMesh == null || NavigationServer3D.IsBakingNavigationMesh(_stagingNavMesh)) return;
            _bakeInFlight = true;
            _asyncBakeWatch.Restart();
            try
            {
                var sourceGeom = BuildSourceGeometry(scene, focusXZ);
                NavigationServer3D.BakeFromSourceGeometryDataAsync(_stagingNavMesh, sourceGeom, _asyncBakeCallback);
            }
            catch (Exception ex)
            {
                _bakeInFlight = false;
                _asyncBakeWatch.Stop();
                GD.PrintErr($"[GodotPhysicsAndNavSystem] Async NavMesh bake warning: {ex.Message}");
            }
        }

        private void OnAsyncNavBakeCompleted()
        {
            _asyncBakeWatch.Stop();
            LastNavBakeMs = _asyncBakeWatch.Elapsed.TotalMilliseconds;
            if (_navRegion != null && GodotObject.IsInstanceValid(_navRegion) && _stagingNavMesh != null)
            {
                (_navMesh, _stagingNavMesh) = (_stagingNavMesh, _navMesh);
                _navRegion.NavigationMesh = _navMesh;
            }
            _bakeInFlight = false;
            if (_navRebakePending && _scene != null)
            {
                _navRebakePending = false;
                _navCenterXZ = _pendingNavCenterXZ;
                BeginAsyncNavigationBake(_scene, _pendingNavCenterXZ);
            }
        }

        private NavigationMeshSourceGeometryData3D BuildSourceGeometry(LoadedWorldSimScene scene, Vector2 focusXZ)
        {
            var sourceGeom = new NavigationMeshSourceGeometryData3D();
            FillLocalTerrainNavFaces(scene?.Terrain, focusXZ);
            sourceGeom.AddFaces(_navTerrainFaces, Transform3D.Identity);
            AppendBuildingObstacleFaces(sourceGeom, scene, focusXZ);
            return sourceGeom;
        }

        private void FillLocalTerrainNavFaces(WorldTerrainSampler terrain, Vector2 focusXZ)
        {
            var step = (NavHalfExtent * 2f) / NavGridSteps;
            var idx = 0;
            for (var gz = 0; gz < NavGridSteps; gz++)
            {
                var z0 = focusXZ.Y - NavHalfExtent + gz * step;
                var z1 = z0 + step;
                for (var gx = 0; gx < NavGridSteps; gx++)
                {
                    var x0 = focusXZ.X - NavHalfExtent + gx * step;
                    var x1 = x0 + step;
                    var p00 = new Vector3(x0, SampleHeight(terrain, x0, z0), z0);
                    var p10 = new Vector3(x1, SampleHeight(terrain, x1, z0), z0);
                    var p01 = new Vector3(x0, SampleHeight(terrain, x0, z1), z1);
                    var p11 = new Vector3(x1, SampleHeight(terrain, x1, z1), z1);
                    _navTerrainFaces[idx++] = p00; _navTerrainFaces[idx++] = p10; _navTerrainFaces[idx++] = p11;
                    _navTerrainFaces[idx++] = p00; _navTerrainFaces[idx++] = p11; _navTerrainFaces[idx++] = p01;
                }
            }
        }

        private void AppendBuildingObstacleFaces(
            NavigationMeshSourceGeometryData3D sourceGeom, LoadedWorldSimScene scene, Vector2 focusXZ)
        {
            if (scene?.Buildings == null || scene.Buildings.Count == 0) return;
            var r2 = (NavHalfExtent + 12f) * (NavHalfExtent + 12f);

            for (var i = 0; i < scene.Buildings.Count; i++)
            {
                if (_breachedBuildingIndices.Contains(i)) continue;
                var b = scene.Buildings[i];
                var dx = b.X - focusXZ.X; var dz = b.Z - focusXZ.Y;
                if (dx * dx + dz * dz > r2) continue;

                var groundY = SampleHeight(scene.Terrain, b.X, b.Z);
                FillBoxSideFaces(_navBoxFaces, Math.Clamp(b.Width, 4f, 65f) * 0.5f, Math.Clamp(b.Depth, 4f, 65f) * 0.5f, Math.Clamp(b.Height, 3.8f, 18f));
                sourceGeom.AddFaces(_navBoxFaces, new Transform3D(Basis.FromEuler(new Vector3(0f, -b.YawRad, 0f)), new Vector3(b.X, groundY - 0.5f, b.Z)));
            }
        }

        private static void FillBoxSideFaces(Vector3[] f, float hw, float hd, float h)
        {
            var b0 = new Vector3(-hw, 0f, -hd); var b1 = new Vector3(hw, 0f, -hd);
            var b2 = new Vector3(hw, 0f, hd); var b3 = new Vector3(-hw, 0f, hd);
            var t0 = new Vector3(-hw, h, -hd); var t1 = new Vector3(hw, h, -hd);
            var t2 = new Vector3(hw, h, hd); var t3 = new Vector3(-hw, h, hd);
            var k = 0;
            WriteQuad(f, ref k, b0, b1, t1, t0);
            WriteQuad(f, ref k, b1, b2, t2, t1);
            WriteQuad(f, ref k, b2, b3, t3, t2);
            WriteQuad(f, ref k, b3, b0, t0, t3);
        }

        private static void WriteQuad(Vector3[] f, ref int k, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            f[k++] = a; f[k++] = b; f[k++] = c;
            f[k++] = a; f[k++] = c; f[k++] = d;
        }

        private void BuildMultiStoreyStairLinks(LoadedWorldSimScene scene, Vector2 focusXZ)
        {
            if (scene?.Buildings == null) return;
            var r2 = 110f * 110f;
            for (var i = 0; i < scene.Buildings.Count && StairLinkCount < MaxStairLinks; i++)
            {
                var b = scene.Buildings[i];
                if (b.Height < 5.5f) continue;
                var dx = b.X - focusXZ.X; var dz = b.Z - focusXZ.Y;
                if (dx * dx + dz * dz > r2) continue;

                var groundY = SampleHeight(scene.Terrain, b.X, b.Z);
                AddStairLink(new Vector3(b.X, groundY + 0.15f, b.Z), new Vector3(b.X + 1.8f, groundY + 3.15f, b.Z), true);
            }
        }

        private bool TryPhysicsRaycast(
            Vector3 from, Vector3 to, uint mask, out Vector3 hitPos, out Vector3 hitNormal, out Node3D hitCollider)
        {
            hitPos = Vector3.Zero; hitNormal = Vector3.Up; hitCollider = null;
            var space = _root?.GetWorld3D()?.DirectSpaceState;
            if (space == null || _rayQuery == null) return false;

            _rayQuery.From = from; _rayQuery.To = to; _rayQuery.CollisionMask = mask;
            var hit = space.IntersectRay(_rayQuery);
            if (hit == null || hit.Count == 0) return false;

            hitPos = (Vector3)hit["position"];
            hitNormal = (Vector3)hit["normal"];
            hitCollider = hit["collider"].As<Node3D>();
            return true;
        }

        private bool TryAnalyticalTerrainRay(Vector3 from, Vector3 to, out Vector3 hitPos, out Vector3 hitNormal)
        {
            hitPos = Vector3.Zero; hitNormal = Vector3.Up;
            var dir = to - from;
            if (dir.Y >= -0.001f) return false;

            var t = (SampleHeight(_scene?.Terrain, from.X, from.Z) - from.Y) / dir.Y;
            if (t <= 0f || t > 1f) return false;

            var p = from + dir * t;
            t = (SampleHeight(_scene?.Terrain, p.X, p.Z) - from.Y) / dir.Y;
            if (t <= 0f || t > 1f) return false;

            p = from + dir * t;
            hitPos = new Vector3(p.X, SampleHeight(_scene?.Terrain, p.X, p.Z), p.Z);
            return true;
        }

        private float SampleHeight(WorldTerrainSampler terrain, float x, float z) =>
            _modifiedTerrainSampler != null ? _modifiedTerrainSampler(x, z) : (terrain != null ? terrain.Sample(x, z) : 0f);
    }
}
