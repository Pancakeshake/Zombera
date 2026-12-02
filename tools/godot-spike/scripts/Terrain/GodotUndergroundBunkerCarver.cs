// GodotUndergroundBunkerCarver.cs — Carves subterranean 6m x 8m x 3m survival bunkers / root
// cellars beneath editable terrain cutouts with timber/concrete-shored descending stair ramp,
// reinforced walls, support posts & cutaway ceiling joists, warm emergency worklamp OmniLight3D,
// survival supply props, Jolt StaticBody3D floor/wall/ramp colliders, and JSON persistence.

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed record SavedBunkerDto(float X, float Z, float SurfaceY, float Width, float Length, float Depth);

    public sealed class GodotUndergroundBunkerCarver
    {
        public const int MaxBunkers = 4;
        public const float DefaultWidth = 6.0f, DefaultLength = 8.0f, DefaultDepth = 3.0f;

        private sealed class CarvedBunker
        {
            public SavedBunkerDto Spec;
            public Vector4 HoleRect;
            public Node3D Root, RoofGroup;
            public CollisionShape3D RoofCollider;
            public bool RoofOpen = true;
            public int ColliderCount;
        }

        private readonly List<CarvedBunker> _bunkers = new(MaxBunkers);
        private readonly List<Vector4> _holeRects = new(MaxBunkers);
        private readonly List<float> _holeDepths = new(MaxBunkers);
        private Node3D _root;
        private StandardMaterial3D _matConcrete, _matFloor, _matTimber, _matSteel, _matCrate, _matLampGlow, _matMed, _matWater, _matHazard;
        private bool? _manualRoofOpenOverride;

        public int BunkerCount => _bunkers.Count;
        public int TotalJoltColliders { get; private set; }
        public int RimCollarCount { get; private set; }
        public IReadOnlyList<Vector4> HoleRects => _holeRects;
        public bool IsRoofOpen => _bunkers.Count > 0 && _bunkers[_bunkers.Count - 1].RoofOpen;

        public void Initialize(Node3D parent) { _root = new Node3D { Name = "UndergroundBunkers" }; parent.AddChild(_root); EnsureMaterials(); }

        public void SetRoofCutaway(bool open)
        {
            _manualRoofOpenOverride = open;
            for (var i = 0; i < _bunkers.Count; i++) ApplyRoofState(_bunkers[i], open);
        }

        public void UpdateProximityCutaway(Vector2 focusXZ, float cameraDist)
        {
            if (_manualRoofOpenOverride.HasValue || _bunkers.Count == 0) return;
            for (var i = 0; i < _bunkers.Count; i++)
            {
                var b = _bunkers[i];
                var dx = focusXZ.X - b.Spec.X; var dz = focusXZ.Y - b.Spec.Z;
                var open = (dx * dx + dz * dz <= 16f * 16f) && cameraDist < 34f;
                if (b.RoofOpen != open) ApplyRoofState(b, open);
            }
        }

        public SavedBunkerDto CarveBunker(
            float x, float z, float surfaceY,
            float width = DefaultWidth, float length = DefaultLength, float depth = DefaultDepth)
        {
            if (_bunkers.Count >= MaxBunkers) RemoveAt(0);
            var spec = new SavedBunkerDto(x, z, surfaceY, Math.Clamp(width, 4.5f, 10f), Math.Clamp(length, 6.0f, 12f), Math.Clamp(depth, 2.4f, 4.5f));
            SpawnBunker(spec); SyncShaderHoles();
            return spec;
        }

        public List<SavedBunkerDto> ExportBunkers()
        {
            var list = new List<SavedBunkerDto>(_bunkers.Count);
            for (var i = 0; i < _bunkers.Count; i++) list.Add(_bunkers[i].Spec);
            return list;
        }

        public void CopyBunkerPositions(List<Vector2> dest)
        {
            for (var i = 0; i < _bunkers.Count; i++) dest.Add(new Vector2(_bunkers[i].Spec.X, _bunkers[i].Spec.Z));
        }

        public void RestoreBunkers(IReadOnlyList<SavedBunkerDto> saved)
        {
            ClearAll();
            if (saved != null)
                for (var i = 0; i < saved.Count && i < MaxBunkers; i++)
                    SpawnBunker(saved[i]);
            SyncShaderHoles();
        }

        public void ClearAll()
        {
            for (var i = 0; i < _bunkers.Count; i++)
                if (_bunkers[i].Root != null && GodotObject.IsInstanceValid(_bunkers[i].Root))
                    _bunkers[i].Root.QueueFree();
            _bunkers.Clear();
            _holeRects.Clear();
            _holeDepths.Clear();
            TotalJoltColliders = 0;
            RimCollarCount = 0;
            SyncShaderHoles();
        }

        public bool TrySampleBunkerWalkHeight(float worldX, float worldZ, out float heightY)
        {
            for (var i = 0; i < _bunkers.Count; i++)
            {
                var b = _bunkers[i];
                var r = b.HoleRect;
                if (worldX < r.X || worldX > r.Z || worldZ < r.Y || worldZ > r.W) continue;
                var s = b.Spec;
                var floorY = s.SurfaceY - s.Depth;
                var localX = worldX - s.X;
                var localZ = worldZ - s.Z;
                var halfL = s.Length * 0.5f;
                // Descending stair ramp runs along +X half from south (+halfL) down to center (localZ = -0.2).
                if (localX >= 0.1f && localZ >= -0.4f)
                {
                    var t = Math.Clamp((localZ + 0.4f) / (halfL + 0.4f), 0f, 1f);
                    heightY = floorY + t * s.Depth;
                    return true;
                }
                heightY = floorY;
                return true;
            }
            heightY = 0f;
            return false;
        }

        private void SpawnBunker(SavedBunkerDto s)
        {
            EnsureMaterials();
            var hw = s.Width * 0.5f; var hl = s.Length * 0.5f;
            var floorY = s.SurfaceY - s.Depth;
            var hole = new Vector4(s.X - hw + 0.14f, s.Z - hl + 0.14f, s.X + hw - 0.14f, s.Z + hl - 0.14f);

            var root = new Node3D { Name = $"SurvivalBunker_{_bunkers.Count}", Position = new Vector3(s.X, floorY, s.Z) };
            _root.AddChild(root);

            var colliders = 0;
            // Floor slab + 4 perimeter retaining walls with surface concrete curb lip.
            AddSolidBox(root, "BunkerFloor", new Vector3(0f, -0.10f, 0f), new Vector3(s.Width + 0.24f, 0.20f, s.Length + 0.24f), _matFloor, ref colliders);
            var wallH = s.Depth + 0.24f; var wallY = wallH * 0.5f;
            AddSolidBox(root, "WallNorth", new Vector3(0f, wallY, -hl), new Vector3(s.Width + 0.36f, wallH, 0.30f), _matConcrete, ref colliders);
            AddSolidBox(root, "WallWest", new Vector3(-hw, wallY, 0f), new Vector3(0.30f, wallH, s.Length + 0.36f), _matConcrete, ref colliders);
            AddSolidBox(root, "WallEast", new Vector3(hw, wallY, 0f), new Vector3(0.30f, wallH, s.Length + 0.36f), _matConcrete, ref colliders);
            // South wall leaves a 2.3 m stair portal opening on the east (+X) side.
            var southW = s.Width - 2.4f;
            AddSolidBox(root, "WallSouth", new Vector3(-hw + southW * 0.5f, wallY, hl), new Vector3(southW, wallH, 0.30f), _matConcrete, ref colliders);

            BuildPerimeterRimCollar(root, s, hw, hl);
            BuildStairRamp(root, s, hw, hl, ref colliders);
            BuildTimberFramingAndProps(root, s, hw, hl, ref colliders);
            AddWorklamp(root, s);
            var (roofGroup, roofCol) = BuildSurfaceRoofAndHatch(root, s, hw, hl, ref colliders);

            var carved = new CarvedBunker
            {
                Spec = s, HoleRect = hole, Root = root, RoofGroup = roofGroup,
                RoofCollider = roofCol, RoofOpen = true, ColliderCount = colliders
            };
            ApplyRoofState(carved, _manualRoofOpenOverride ?? true);
            _bunkers.Add(carved);
            _holeRects.Add(hole);
            _holeDepths.Add(s.Depth);
            TotalJoltColliders += colliders;
        }

        private void BuildPerimeterRimCollar(Node3D root, SavedBunkerDto s, float hw, float hl)
        {
            // Overlapping concrete apron skirt seals the terrain cutout rim against slope/grid seam gaps.
            const float collarW = 0.56f;
            const float collarH = 0.42f;
            var cy = s.Depth - 0.04f;
            var outW = s.Width + collarW * 2f;
            var outL = s.Length + collarW * 2f;
            var southCollarW = MathF.Max(1.0f, s.Width - 2.35f + collarW);

            AddVisualBox(root, new Vector3(0f, cy, -hl - collarW * 0.35f), new Vector3(outW, collarH, collarW), _matConcrete);
            AddVisualBox(root, new Vector3(-hw - collarW * 0.35f, cy, 0f), new Vector3(collarW, collarH, outL), _matConcrete);
            AddVisualBox(root, new Vector3(hw + collarW * 0.35f, cy, 0f), new Vector3(collarW, collarH, outL), _matConcrete);
            AddVisualBox(root, new Vector3(-hw - collarW * 0.5f + southCollarW * 0.5f, cy, hl + collarW * 0.35f), new Vector3(southCollarW, collarH, collarW), _matConcrete);
            // Flush stair-portal threshold sill across the South-East entry lip.
            AddVisualBox(root, new Vector3(hw - 1.24f, s.Depth - 0.14f, hl + collarW * 0.25f), new Vector3(2.44f, 0.24f, collarW * 0.85f), _matFloor);
            RimCollarCount += 5;
        }

        private (Node3D Group, CollisionShape3D Col) BuildSurfaceRoofAndHatch(Node3D root, SavedBunkerDto s, float hw, float hl, ref int colliders)
        {
            var roof = new Node3D { Name = "BunkerSurfaceRoofHatch" };
            root.AddChild(roof);

            // Sealed concrete bunker cap flush with terrain rim + Jolt roof collider (disabled in cutaway).
            var body = new StaticBody3D { Name = "BunkerRoofBody", Position = new Vector3(0f, s.Depth + 0.08f, 0f), CollisionLayer = 3, CollisionMask = 3 };
            var col = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(s.Width + 0.34f, 0.24f, s.Length + 0.34f) } };
            body.AddChild(col);
            body.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(s.Width + 0.34f, 0.24f, s.Length + 0.34f) }, MaterialOverride = _matConcrete });
            roof.AddChild(body);
            colliders++;

            // Hinged ribbed dark-steel cellar hatch door over stairwell + hinges + yellow hazard trim.
            var hx = hw - 1.32f; var hz = hl - 1.65f; var hy = s.Depth + 0.26f;
            AddVisualBox(roof, new Vector3(hx, hy, hz), new Vector3(2.25f, 0.12f, 2.65f), _matSteel);
            AddVisualBox(roof, new Vector3(hx, hy + 0.08f, hz - 0.85f), new Vector3(2.10f, 0.06f, 0.14f), _matSteel);
            AddVisualBox(roof, new Vector3(hx, hy + 0.08f, hz + 0.85f), new Vector3(2.10f, 0.06f, 0.14f), _matSteel);
            AddVisualBox(roof, new Vector3(hx - 1.08f, hy + 0.06f, hz), new Vector3(0.18f, 0.10f, 2.35f), _matHazard);
            // Galvanized steel mushroom air-vent pipe rising cleanly from north-west bunker roof.
            var vx = -hw + 1.05f; var vz = -hl + 1.05f;
            roof.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.14f, BottomRadius = 0.14f, Height = 0.96f, RadialSegments = 10 }, MaterialOverride = _matSteel, Position = new Vector3(vx, s.Depth + 0.64f, vz) });
            roof.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.26f, BottomRadius = 0.28f, Height = 0.14f, RadialSegments = 10 }, MaterialOverride = _matSteel, Position = new Vector3(vx, s.Depth + 1.14f, vz) });
            return (roof, col);
        }

        private static void ApplyRoofState(CarvedBunker b, bool open)
        {
            b.RoofOpen = open;
            if (b.RoofGroup != null && GodotObject.IsInstanceValid(b.RoofGroup)) b.RoofGroup.Visible = !open;
            if (b.RoofCollider != null && GodotObject.IsInstanceValid(b.RoofCollider)) b.RoofCollider.Disabled = open;
        }

        private void BuildStairRamp(Node3D root, SavedBunkerDto s, float hw, float hl, ref int colliders)
        {
            var rampW = 2.2f; var rampRun = hl + 0.4f;
            var rampX = hw - rampW * 0.5f - 0.18f;
            var rampLen = MathF.Sqrt(rampRun * rampRun + s.Depth * s.Depth);
            var pitch = MathF.Atan2(s.Depth, rampRun);

            // Sloped Jolt collider ramp for smooth actor traversal down the stairs.
            var rampBody = new StaticBody3D
            {
                Name = "BunkerStairRampBody", CollisionLayer = 3, CollisionMask = 3,
                Transform = new Transform3D(Basis.FromEuler(new Vector3(-pitch, 0f, 0f)), new Vector3(rampX, s.Depth * 0.5f - 0.14f, rampRun * 0.5f - 0.2f))
            };
            rampBody.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(rampW, 0.22f, rampLen) } });
            root.AddChild(rampBody);
            colliders++;

            // Crisp stepped concrete treads + timber shoring stringers along the shaft.
            const int steps = 11;
            var stepH = s.Depth / steps; var stepD = rampRun / steps;
            for (var i = 0; i < steps; i++)
            {
                var sy = (i + 0.5f) * stepH;
                var sz = -0.35f + (i + 0.5f) * stepD;
                AddVisualBox(root, new Vector3(rampX, sy * 0.5f, sz), new Vector3(rampW - 0.16f, sy, stepD + 0.04f), _matFloor);
            }
            AddVisualBox(root, new Vector3(rampX - rampW * 0.5f, s.Depth * 0.5f, rampRun * 0.5f - 0.2f), new Vector3(0.14f, 0.24f, rampLen), _matTimber, -pitch);
            AddVisualBox(root, new Vector3(rampX + rampW * 0.5f, s.Depth * 0.5f, rampRun * 0.5f - 0.2f), new Vector3(0.14f, 0.24f, rampLen), _matTimber, -pitch);
        }

        private void BuildTimberFramingAndProps(Node3D root, SavedBunkerDto s, float hw, float hl, ref int colliders)
        {
            // 4 corner timber shoring posts + partial cutaway ceiling joists across north half (open sightlines!).
            var postH = s.Depth - 0.05f;
            float[] px = { -hw + 0.34f, hw - 0.34f };
            float[] pz = { -hl + 0.34f, -0.35f, hl - 0.34f };
            for (var ix = 0; ix < px.Length; ix++)
                for (var iz = 0; iz < pz.Length; iz++)
                {
                    if (ix == 1 && iz == 2) continue; // keep stairwell opening clear
                    AddVisualBox(root, new Vector3(px[ix], postH * 0.5f, pz[iz]), new Vector3(0.22f, postH, 0.22f), _matTimber);
                }
            for (var j = 0; j < 4; j++)
            {
                var jz = -hl + 0.55f + j * 1.15f;
                AddVisualBox(root, new Vector3(0f, s.Depth - 0.12f, jz), new Vector3(s.Width - 0.32f, 0.20f, 0.18f), _matTimber);
            }
            // Supply crates, shelving & steel workbench positioned in warm worklamp pool for clear sightlines.
            AddSolidBox(root, "SupplyCrateA", new Vector3(-hw + 1.25f, 0.36f, -1.45f), new Vector3(1.10f, 0.72f, 0.80f), _matCrate, ref colliders);
            AddVisualBox(root, new Vector3(-hw + 1.20f, 0.96f, -1.48f), new Vector3(0.76f, 0.48f, 0.58f), _matTimber);
            AddVisualBox(root, new Vector3(-hw + 1.25f, 0.74f, -1.45f), new Vector3(1.12f, 0.05f, 0.82f), _matSteel);
            AddSolidBox(root, "BunkerBench", new Vector3(0.45f, 0.42f, -2.05f), new Vector3(1.90f, 0.84f, 0.75f), _matTimber, ref colliders);
            AddVisualBox(root, new Vector3(0.10f, 0.96f, -2.05f), new Vector3(0.44f, 0.24f, 0.34f), _matMed);
            AddVisualBox(root, new Vector3(0.85f, 0.98f, -2.05f), new Vector3(0.32f, 0.28f, 0.28f), _matWater);
            AddVisualBox(root, new Vector3(-hw + 0.58f, 0.85f, 1.05f), new Vector3(0.54f, 1.70f, 1.85f), _matSteel);
            AddVisualBox(root, new Vector3(-hw + 0.62f, 1.82f, 0.65f), new Vector3(0.38f, 0.24f, 0.36f), _matMed);
            AddVisualBox(root, new Vector3(-hw + 0.62f, 1.82f, 1.35f), new Vector3(0.34f, 0.28f, 0.32f), _matWater);
        }

        private void AddWorklamp(Node3D root, SavedBunkerDto s)
        {
            var lampPos = new Vector3(-0.35f, s.Depth - 0.52f, -1.15f);
            AddVisualBox(root, lampPos + new Vector3(0f, 0.22f, 0f), new Vector3(0.06f, 0.42f, 0.06f), _matSteel);
            AddVisualBox(root, lampPos, new Vector3(0.28f, 0.22f, 0.28f), _matLampGlow);
            root.AddChild(new OmniLight3D
            {
                Name = "EmergencyWorklamp", Position = lampPos - new Vector3(0f, 0.16f, 0f),
                LightColor = new Color(1.0f, 0.74f, 0.36f), LightEnergy = 4.6f,
                OmniRange = 13.5f, OmniAttenuation = 1.25f, LightVolumetricFogEnergy = 0f, ShadowEnabled = false
            });
        }

        private void AddSolidBox(Node3D parent, string name, Vector3 pos, Vector3 size, Material mat, ref int colliders)
        {
            var body = new StaticBody3D { Name = name, Position = pos, CollisionLayer = 3, CollisionMask = 3 };
            body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
            body.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = mat });
            parent.AddChild(body);
            colliders++;
        }

        private static void AddVisualBox(Node3D parent, Vector3 pos, Vector3 size, Material mat, float pitchX = 0f)
        {
            var xf = pitchX == 0f ? new Transform3D(Basis.Identity, pos) : new Transform3D(Basis.FromEuler(new Vector3(pitchX, 0f, 0f)), pos);
            parent.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = mat, Transform = xf });
        }

        private void RemoveAt(int idx)
        {
            var b = _bunkers[idx];
            if (b.Root != null && GodotObject.IsInstanceValid(b.Root)) b.Root.QueueFree();
            TotalJoltColliders = Math.Max(0, TotalJoltColliders - b.ColliderCount);
            _bunkers.RemoveAt(idx);
            _holeRects.RemoveAt(idx);
            if (idx < _holeDepths.Count) _holeDepths.RemoveAt(idx);
            RimCollarCount = Math.Max(0, RimCollarCount - 5);
        }

        private void SyncShaderHoles() => GodotEditableTerrainChunk.SetHoleCutouts(_holeRects, _holeDepths);

        private void EnsureMaterials()
        {
            if (_matConcrete != null) return;
            _matConcrete = MakeMat(new Color(0.30f, 0.30f, 0.29f), 0.90f, 0.04f);
            _matFloor = MakeMat(new Color(0.24f, 0.25f, 0.24f), 0.88f, 0.04f);
            _matTimber = MakeMat(new Color(0.36f, 0.24f, 0.14f), 0.84f, 0.02f);
            _matSteel = MakeMat(new Color(0.18f, 0.20f, 0.22f), 0.48f, 0.55f);
            _matCrate = MakeMat(new Color(0.24f, 0.32f, 0.18f), 0.80f, 0.08f);
            _matMed = MakeMat(new Color(0.72f, 0.16f, 0.15f), 0.58f, 0.05f);
            _matWater = MakeMat(new Color(0.14f, 0.40f, 0.72f), 0.42f, 0.06f);
            _matHazard = MakeMat(new Color(0.84f, 0.62f, 0.12f), 0.55f, 0.15f);
            _matLampGlow = new StandardMaterial3D
            {
                AlbedoColor = new Color(1.0f, 0.86f, 0.52f), EmissionEnabled = true,
                Emission = new Color(1.0f, 0.72f, 0.30f), EmissionEnergyMultiplier = 3.2f, Roughness = 0.25f
            };
        }

        private static StandardMaterial3D MakeMat(Color srgb, float rough, float metal) =>
            new() { AlbedoColor = srgb, Roughness = rough, Metallic = metal };
    }
}
