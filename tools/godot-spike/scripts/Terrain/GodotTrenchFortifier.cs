// GodotTrenchFortifier.cs — Automatically fortifies sculpted trenches and berms with staggered
// olive/tan sandbag parapets along berm crests (with Jolt cover colliders), timber duckboards
// along dug trench floors, angled wooden defense stakes on outer trench lips, and a subtle dark
// reflective groundwater / rain moat surface wherever excavations cut deep (deltaY <= -1.15 m).

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public readonly struct FortifyOutcome
    {
        public readonly bool Ok;
        public readonly int Sandbags, Duckboards, Stakes, MoatBasins, Colliders;

        public FortifyOutcome(bool ok, int sandbags, int duckboards, int stakes, int moatBasins, int colliders)
        {
            Ok = ok; Sandbags = sandbags; Duckboards = duckboards;
            Stakes = stakes; MoatBasins = moatBasins; Colliders = colliders;
        }
    }

    public sealed class GodotTrenchFortifier
    {
        private const float DeepMoatThreshold = -1.15f, DuckboardThreshold = -0.60f, BermCrestThreshold = 0.42f;

        private readonly List<Node3D> _groups = new(8);
        private readonly List<SavedFortifyZoneDto> _zones = new(8);
        private Node3D _root;
        private StandardMaterial3D _matBagTan, _matBagOlive, _matWood, _matStake, _matWater;

        public int ZoneCount => _zones.Count;
        public int SandbagCount { get; private set; }
        public int DuckboardCount { get; private set; }
        public int StakeCount { get; private set; }
        public int MoatBasinCount { get; private set; }
        public int TotalColliders { get; private set; }

        public void Initialize(Node3D parent) { _root = new Node3D { Name = "TrenchFortifications" }; parent.AddChild(_root); EnsureMaterials(); }

        public void ClearAll()
        {
            for (var i = 0; i < _groups.Count; i++)
                if (_groups[i] != null && GodotObject.IsInstanceValid(_groups[i])) _groups[i].QueueFree();
            _groups.Clear(); _zones.Clear();
            SandbagCount = DuckboardCount = StakeCount = MoatBasinCount = TotalColliders = 0;
        }

        public List<SavedFortifyZoneDto> ExportZones() => new(_zones);

        public void RestoreZones(
            IReadOnlyList<SavedFortifyZoneDto> saved,
            Func<float, float, (float Height, float Delta, byte Dirt)> sampleSurface,
            Func<float, float, float> sampleHeight)
        {
            ClearAll();
            if (saved == null) return;
            for (var i = 0; i < saved.Count; i++) FortifyArea(saved[i].X, saved[i].Z, saved[i].Radius, sampleSurface, sampleHeight);
        }

        public FortifyOutcome FortifyArea(
            float cx, float cz, float radius,
            Func<float, float, (float Height, float Delta, byte Dirt)> sampleSurface,
            Func<float, float, float> sampleHeight)
        {
            if (_root == null) return default;
            EnsureMaterials();
            var group = new Node3D { Name = $"FortifyZone_{_groups.Count}" };
            _root.AddChild(group); _groups.Add(group);

            var r = Math.Clamp(radius <= 0f ? 13f : radius, 5f, 24f);
            _zones.Add(new SavedFortifyZoneDto { X = cx, Z = cz, Radius = r });
            int bags = 0, boards = 0, stakes = 0, moats = 0, cols = 0;
            PlaceBermSandbags(group, cx, cz, r, sampleSurface, sampleHeight, ref bags, ref cols);
            PlaceTrenchDuckboardsAndMoats(group, cx, cz, r, sampleSurface, sampleHeight, ref boards, ref moats);
            PlaceOuterDefenseStakes(group, cx, cz, r, sampleSurface, sampleHeight, ref stakes, ref cols);

            SandbagCount += bags; DuckboardCount += boards; StakeCount += stakes; MoatBasinCount += moats; TotalColliders += cols;
            return new FortifyOutcome(true, bags, boards, stakes, moats, cols);
        }

        private void PlaceBermSandbags(
            Node3D group, float cx, float cz, float r,
            Func<float, float, (float Height, float Delta, byte Dirt)> sampleSurface,
            Func<float, float, float> sampleHeight, ref int bags, ref int cols)
        {
            var placed = new List<Vector2>(48);
            for (var dz = -r; dz <= r; dz += 1.25f)
                for (var dx = -r; dx <= r; dx += 1.25f)
                {
                    if (dx * dx + dz * dz > r * r) continue;
                    var wx = cx + dx; var wz = cz + dz;
                    var s = sampleSurface(wx, wz);
                    if (s.Delta < BermCrestThreshold) continue;
                    var nMax = MathF.Max(MathF.Max(sampleSurface(wx + 1.1f, wz).Delta, sampleSurface(wx - 1.1f, wz).Delta),
                                         MathF.Max(sampleSurface(wx, wz + 1.1f).Delta, sampleSurface(wx, wz - 1.1f).Delta));
                    if (s.Delta < nMax - 0.16f || IsNear(placed, wx, wz, 1.05f)) continue;

                    placed.Add(new Vector2(wx, wz));
                    var yaw = MathF.Atan2(sampleSurface(wx + 0.8f, wz).Delta - sampleSurface(wx - 0.8f, wz).Delta,
                                          sampleSurface(wx, wz + 0.8f).Delta - sampleSurface(wx, wz - 0.8f).Delta);
                    SpawnSandbagStack(group, wx, sampleHeight(wx, wz), wz, yaw, placed.Count, ref bags, ref cols);
                }
        }

        private void SpawnSandbagStack(Node3D group, float wx, float y, float wz, float yaw, int seed, ref int bags, ref int cols)
        {
            var rot = Basis.FromEuler(new Vector3(0f, yaw, 0f));
            var body = new StaticBody3D { Name = $"SandbagCover_{cols}", CollisionLayer = 1, CollisionMask = 1, Transform = new Transform3D(rot, new Vector3(wx, y + 0.24f, wz)) };
            body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(1.10f, 0.56f, 0.52f) } });
            group.AddChild(body); cols++;

            for (var row = 0; row < 2; row++)
                for (var b = 0; b < 2; b++)
                {
                    var lx = (row == 0 ? -0.26f : -0.16f) + b * 0.52f;
                    var pos = new Vector3(wx, y, wz) + rot * new Vector3(lx, 0.11f + row * 0.21f, ((seed + b + row) & 1) == 0 ? -0.04f : 0.04f);
                    group.AddChild(new MeshInstance3D
                    {
                        Mesh = new BoxMesh { Size = new Vector3(0.48f, 0.20f, 0.34f) },
                        MaterialOverride = ((seed + b + row) % 3) == 0 ? _matBagOlive : _matBagTan,
                        Transform = new Transform3D(rot * Basis.FromEuler(new Vector3(0f, ((b + row) & 1) == 0 ? 0.06f : -0.06f, 0f)), pos)
                    });
                    bags++;
                }
        }

        private void PlaceTrenchDuckboardsAndMoats(
            Node3D group, float cx, float cz, float r,
            Func<float, float, (float Height, float Delta, byte Dirt)> sampleSurface,
            Func<float, float, float> sampleHeight, ref int boards, ref int moats)
        {
            var placedBoards = new List<Vector2>(40); var placedMoats = new List<Vector2>(24);
            for (var dz = -r; dz <= r; dz += 1.45f)
                for (var dx = -r; dx <= r; dx += 1.45f)
                {
                    if (dx * dx + dz * dz > r * r) continue;
                    var wx = cx + dx; var wz = cz + dz;
                    var s = sampleSurface(wx, wz);
                    if (s.Delta <= DeepMoatThreshold && !IsNear(placedMoats, wx, wz, 2.2f))
                    {
                        placedMoats.Add(new Vector2(wx, wz));
                        var lipMin = MathF.Min(
                            MathF.Min(sampleHeight(wx + 1.15f, wz), sampleHeight(wx - 1.15f, wz)),
                            MathF.Min(sampleHeight(wx, wz + 1.15f), sampleHeight(wx, wz - 1.15f)));
                        var rawWaterY = MathF.Max(s.Height + 0.10f, (s.Height - s.Delta) - 1.12f);
                        var waterY = MathF.Min(rawWaterY, MathF.Max(s.Height + 0.05f, lipMin - 0.08f));
                        group.AddChild(new MeshInstance3D
                        {
                            Name = $"GroundwaterMoat_{moats}", Mesh = new PlaneMesh { Size = new Vector2(2.25f, 2.25f) },
                            MaterialOverride = _matWater, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Position = new Vector3(wx, waterY, wz)
                        });
                        moats++;
                    }
                    if (s.Delta > DuckboardThreshold || IsNear(placedBoards, wx, wz, 1.35f)) continue;

                    placedBoards.Add(new Vector2(wx, wz));
                    var yaw = MathF.Atan2(sampleSurface(wx + 0.9f, wz).Delta - sampleSurface(wx - 0.9f, wz).Delta,
                                          sampleSurface(wx, wz + 0.9f).Delta - sampleSurface(wx, wz - 0.9f).Delta) + MathF.PI * 0.5f;
                    var dirX = MathF.Sin(yaw); var dirZ = MathF.Cos(yaw);
                    var hFwd = sampleHeight(wx + dirX * 0.55f, wz + dirZ * 0.55f);
                    var hBack = sampleHeight(wx - dirX * 0.55f, wz - dirZ * 0.55f);
                    var pitch = Math.Clamp(MathF.Atan2(hBack - hFwd, 1.10f), -0.32f, 0.32f);
                    var rot = Basis.FromEuler(new Vector3(0f, yaw, 0f)) * Basis.FromEuler(new Vector3(pitch, 0f, 0f));
                    SpawnDuckboardPanel(group, new Vector3(wx, sampleHeight(wx, wz) + 0.07f, wz), rot);
                    boards++;
                }
        }

        private void SpawnDuckboardPanel(Node3D group, Vector3 center, Basis rot)
        {
            for (var slat = -1; slat <= 1; slat++)
                group.AddChild(new MeshInstance3D
                {
                    Mesh = new BoxMesh { Size = new Vector3(1.18f, 0.045f, 0.22f) }, MaterialOverride = _matWood,
                    Transform = new Transform3D(rot, center + rot * new Vector3(0f, 0.03f, slat * 0.28f))
                });
            for (var rail = -1; rail <= 1; rail += 2)
                group.AddChild(new MeshInstance3D
                {
                    Mesh = new BoxMesh { Size = new Vector3(0.08f, 0.05f, 0.84f) }, MaterialOverride = _matStake,
                    Transform = new Transform3D(rot, center + rot * new Vector3(rail * 0.42f, 0f, 0f))
                });
        }

        private void PlaceOuterDefenseStakes(
            Node3D group, float cx, float cz, float r,
            Func<float, float, (float Height, float Delta, byte Dirt)> sampleSurface,
            Func<float, float, float> sampleHeight, ref int stakes, ref int cols)
        {
            var placed = new List<Vector2>(32);
            for (var dz = -r; dz <= r; dz += 1.65f)
                for (var dx = -r; dx <= r; dx += 1.65f)
                {
                    if (dx * dx + dz * dz > r * r) continue;
                    var wx = cx + dx; var wz = cz + dz;
                    var s = sampleSurface(wx, wz);
                    if (s.Delta < -0.50f || s.Delta > 0.36f) continue;
                    var gx = sampleSurface(wx + 1.2f, wz).Delta - sampleSurface(wx - 1.2f, wz).Delta;
                    var gz = sampleSurface(wx, wz + 1.2f).Delta - sampleSurface(wx, wz - 1.2f).Delta;
                    if (gx * gx + gz * gz < 0.28f * 0.28f || IsNear(placed, wx, wz, 1.55f)) continue;

                    placed.Add(new Vector2(wx, wz));
                    var xf = new Transform3D(Basis.FromEuler(new Vector3(0.58f, MathF.Atan2(-gx, -gz), 0f)), new Vector3(wx, sampleHeight(wx, wz) + 0.34f, wz));
                    group.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.025f, BottomRadius = 0.075f, Height = 1.15f, RadialSegments = 6 }, MaterialOverride = _matStake, Transform = xf });
                    var body = new StaticBody3D { Name = $"StakeCol_{cols}", CollisionLayer = 1, CollisionMask = 1, Transform = xf };
                    body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(0.18f, 1.10f, 0.18f) } });
                    group.AddChild(body);
                    stakes++; cols++;
                }
        }

        private static bool IsNear(List<Vector2> pts, float x, float z, float minDist)
        {
            var d2 = minDist * minDist;
            for (var i = 0; i < pts.Count; i++)
                if ((pts[i].X - x) * (pts[i].X - x) + (pts[i].Y - z) * (pts[i].Y - z) < d2) return true;
            return false;
        }

        private void EnsureMaterials()
        {
            if (_matBagTan != null) return;
            _matBagTan = new StandardMaterial3D { AlbedoColor = new Color(0.46f, 0.40f, 0.28f), Roughness = 0.94f, Metallic = 0.0f };
            _matBagOlive = new StandardMaterial3D { AlbedoColor = new Color(0.28f, 0.34f, 0.22f), Roughness = 0.92f, Metallic = 0.0f };
            _matWood = new StandardMaterial3D { AlbedoColor = new Color(0.36f, 0.26f, 0.16f), Roughness = 0.88f, Metallic = 0.02f };
            _matStake = new StandardMaterial3D { AlbedoColor = new Color(0.26f, 0.18f, 0.11f), Roughness = 0.90f, Metallic = 0.02f };
            _matWater = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.05f, 0.08f, 0.07f, 0.78f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                Roughness = 0.08f, Metallic = 0.28f, CullMode = BaseMaterial3D.CullModeEnum.Disabled
            };
        }
    }
}
