// GodotPhysicsAndNavSystem.cs — Jolt Physics terrain + bounded nearby building static colliders,
// streaming NavigationServer3D bake from source geometry, dynamic NavigationObstacle3D carving,
// and multi-storey NavigationLink3D stairs hooks for Godot 4.7.2.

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

        private Node3D _root;
        private StaticBody3D _terrainBody;
        private NavigationRegion3D _navRegion;
        private NavigationMesh _navMesh;
        private LoadedWorldSimScene _scene;
        private Vector2 _navCenterXZ;
        private PhysicsRayQueryParameters3D _rayQuery;
        private StandardMaterial3D _barricadeMat;

        public int JoltColliderCount { get; private set; }
        public double LastNavBakeMs { get; private set; }
        public int DynamicObstacleCount => _dynamicObstacles.Count;
        public int StairLinkCount { get; private set; }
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
            _solidFootprints.Clear();
            _dynamicObstacles.Clear();
            _placedBarricades.Clear();
            JoltColliderCount = 0;
            StairLinkCount = 0;

            _root = new Node3D { Name = "PhysicsAndNavRoot" };
            parent.AddChild(_root);

            _barricadeMat = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.52f, 0.36f, 0.24f),
                Roughness = 0.85f,
                Metallic = 0.08f
            };
            _rayQuery = new PhysicsRayQueryParameters3D { CollisionMask = 1 };

            BuildTerrainCollider(scene?.Terrain, focusXZ);
            BuildBuildingColliders(scene, focusXZ);
            BuildNavigationRegion(scene, focusXZ);
            BuildMultiStoreyStairLinks(scene, focusXZ);
        }

        public void UpdateStreaming(Vector2 focusXZ)
        {
            if (_scene == null || _navRegion == null) return;
            var dx = focusXZ.X - _navCenterXZ.X;
            var dz = focusXZ.Y - _navCenterXZ.Y;
            if (dx * dx + dz * dz < NavRebakeDistanceSq) return;

            _navCenterXZ = focusXZ;
            BakeLocalNavigationMesh(_scene, focusXZ);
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
                CollisionLayer = 1,
                CollisionMask = 1,
                Transform = new Transform3D(rot, pos + new Vector3(0f, size.Y * 0.5f, 0f))
            };
            body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
            body.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = _barricadeMat });
            _root.AddChild(body);
            _placedBarricades.Add(body);
            JoltColliderCount++;

            var hx = size.X * 0.5f + 0.15f;
            var hz = size.Z * 0.5f + 0.15f;
            var obstacle = new NavigationObstacle3D
            {
                Name = $"BarricadeNavObstacle_{_dynamicObstacles.Count}",
                Transform = new Transform3D(rot, pos),
                Radius = MathF.Max(hx, hz),
                Height = size.Y,
                AffectNavigationMesh = true,
                CarveNavigationMesh = true,
                AvoidanceEnabled = true,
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
            var link = new NavigationLink3D
            {
                Name = $"StairLink_{StairLinkCount}",
                Bidirectional = bidirectional,
                StartPosition = startWorld,
                EndPosition = endWorld,
                EnterCost = 1.0f,
                TravelCost = 1.25f
            };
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
                Name = "JoltTerrainCollider",
                CollisionLayer = 1,
                CollisionMask = 1,
                Position = new Vector3(focusXZ.X, 0f, focusXZ.Y)
            };
            _terrainBody.AddChild(new CollisionShape3D
            {
                Name = "TerrainHeightShape",
                Shape = shape,
                Scale = new Vector3(HeightCellStep, 1f, HeightCellStep)
            });
            _root.AddChild(_terrainBody);
            JoltColliderCount++;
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
                var dx = b.X - focusXZ.X;
                var dz = b.Z - focusXZ.Y;
                if (dx * dx + dz * dz > r2) continue;

                var groundY = SampleHeight(scene.Terrain, b.X, b.Z);
                var w = Math.Clamp(b.Width, 4f, 65f);
                var d = Math.Clamp(b.Depth, 4f, 65f);
                var h = Math.Clamp(b.Height, 3.8f, 34f) + 1.6f;

                var body = new StaticBody3D
                {
                    Name = $"BldgCol_{i}",
                    CollisionLayer = 1,
                    CollisionMask = 1,
                    Transform = new Transform3D(Basis.FromEuler(new Vector3(0f, -b.YawRad, 0f)), new Vector3(b.X, groundY - 1.6f + h * 0.5f, b.Z))
                };
                body.SetMeta("building_idx", i);
                body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(w, h, d) } });
                group.AddChild(body);

                _solidFootprints.Add(new FootprintBox(b.X, b.Z, w * 0.5f, d * 0.5f, b.YawRad));
                JoltColliderCount++;
                added++;
            }
        }

        private void BuildNavigationRegion(LoadedWorldSimScene scene, Vector2 focusXZ)
        {
            _navMesh = new NavigationMesh
            {
                CellSize = 0.25f,
                CellHeight = 0.25f,
                AgentRadius = 0.50f,
                AgentHeight = 1.75f,
                AgentMaxClimb = 0.50f,
                AgentMaxSlope = 42.0f,
                GeometryParsedGeometryType = NavigationMesh.ParsedGeometryType.StaticColliders
            };
            _navRegion = new NavigationRegion3D { Name = "StreamingCityNavRegion", NavigationMesh = _navMesh };
            _root.AddChild(_navRegion);
            BakeLocalNavigationMesh(scene, focusXZ);
        }

        private void BakeLocalNavigationMesh(LoadedWorldSimScene scene, Vector2 focusXZ)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var sourceGeom = new NavigationMeshSourceGeometryData3D();
                sourceGeom.AddFaces(BuildLocalTerrainNavFaces(scene?.Terrain, focusXZ), Transform3D.Identity);
                AppendBuildingObstacleFaces(sourceGeom, scene, focusXZ);
                NavigationServer3D.BakeFromSourceGeometryData(_navMesh, sourceGeom);
                _navRegion.NavigationMesh = _navMesh;
            }
            catch (Exception ex)
            {
                GD.PrintErr($"[GodotPhysicsAndNavSystem] NavMesh bake warning: {ex.Message}");
            }
            finally
            {
                sw.Stop();
                LastNavBakeMs = sw.Elapsed.TotalMilliseconds;
            }
        }

        private static Vector3[] BuildLocalTerrainNavFaces(WorldTerrainSampler terrain, Vector2 focusXZ)
        {
            var step = (NavHalfExtent * 2f) / NavGridSteps;
            var faces = new Vector3[NavGridSteps * NavGridSteps * 6];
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
                    faces[idx++] = p00; faces[idx++] = p10; faces[idx++] = p11;
                    faces[idx++] = p00; faces[idx++] = p11; faces[idx++] = p01;
                }
            }
            return faces;
        }

        private static void AppendBuildingObstacleFaces(
            NavigationMeshSourceGeometryData3D sourceGeom, LoadedWorldSimScene scene, Vector2 focusXZ)
        {
            if (scene?.Buildings == null || scene.Buildings.Count == 0) return;
            var r2 = (NavHalfExtent + 12f) * (NavHalfExtent + 12f);
            var boxFaces = new Vector3[24];

            for (var i = 0; i < scene.Buildings.Count; i++)
            {
                var b = scene.Buildings[i];
                var dx = b.X - focusXZ.X;
                var dz = b.Z - focusXZ.Y;
                if (dx * dx + dz * dz > r2) continue;

                var groundY = SampleHeight(scene.Terrain, b.X, b.Z);
                FillBoxSideFaces(boxFaces, Math.Clamp(b.Width, 4f, 65f) * 0.5f, Math.Clamp(b.Depth, 4f, 65f) * 0.5f, Math.Clamp(b.Height, 3.8f, 18f));
                sourceGeom.AddFaces(boxFaces, new Transform3D(Basis.FromEuler(new Vector3(0f, -b.YawRad, 0f)), new Vector3(b.X, groundY - 0.5f, b.Z)));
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
                var dx = b.X - focusXZ.X;
                var dz = b.Z - focusXZ.Y;
                if (dx * dx + dz * dz > r2) continue;

                var groundY = SampleHeight(scene.Terrain, b.X, b.Z);
                AddStairLink(new Vector3(b.X, groundY + 0.15f, b.Z), new Vector3(b.X + 1.8f, groundY + 3.15f, b.Z), true);
            }
        }

        private bool TryPhysicsRaycast(
            Vector3 from, Vector3 to, uint mask, out Vector3 hitPos, out Vector3 hitNormal, out Node3D hitCollider)
        {
            hitPos = Vector3.Zero;
            hitNormal = Vector3.Up;
            hitCollider = null;

            var space = _root?.GetWorld3D()?.DirectSpaceState;
            if (space == null || _rayQuery == null) return false;

            _rayQuery.From = from;
            _rayQuery.To = to;
            _rayQuery.CollisionMask = mask;
            var hit = space.IntersectRay(_rayQuery);
            if (hit == null || hit.Count == 0) return false;

            hitPos = (Vector3)hit["position"];
            hitNormal = (Vector3)hit["normal"];
            hitCollider = hit["collider"].As<Node3D>();
            return true;
        }

        private bool TryAnalyticalTerrainRay(Vector3 from, Vector3 to, out Vector3 hitPos, out Vector3 hitNormal)
        {
            hitPos = Vector3.Zero;
            hitNormal = Vector3.Up;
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

        private static float SampleHeight(WorldTerrainSampler terrain, float x, float z) =>
            terrain != null ? terrain.Sample(x, z) : 0f;
    }
}
