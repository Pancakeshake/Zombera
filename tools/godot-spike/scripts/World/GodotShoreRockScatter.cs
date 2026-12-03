// Stream the world builder's authored shoreline formations with their owning terrain triangles.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed partial class GodotShoreRockScatter
    {
        private readonly record struct Stone(Vector3 Position, float Yaw, Vector3 Scale, float BankLevel = float.NaN, bool CliffTalus = false);
        private readonly record struct RockInstance(Transform3D Transform, Color Contact);
        private readonly Dictionary<Vector2I, Dictionary<string, List<Stone>>> _tiles = new();
        private readonly GodotKitLibrary _kit;
        private readonly Dictionary<(string, int), Mesh> _shelves = new();
        private readonly Dictionary<Mesh, Vector3[]> _talusFaces = new();
        private readonly Dictionary<string, Mesh> _talusMeshes = new();
        private const float TileM = GodotTerrainAndWaterBuilder.TileM;

        private GodotShoreRockScatter(GodotKitLibrary kit) => _kit = kit;

        internal static GodotShoreRockScatter Load(string scenePath, GodotKitLibrary kit)
        {
            if (kit == null || string.IsNullOrEmpty(scenePath)) return null;
            var path = Path.Combine(Path.GetDirectoryName(scenePath) ?? "", "placements", "placements-water-surfaces-rocks.json");
            var scatter = new GodotShoreRockScatter(kit);
            if (!File.Exists(path)) return scatter;
            try
            {
                using var stream = File.OpenRead(path);
                using var document = JsonDocument.Parse(stream);
                if (!document.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array) return scatter;
                foreach (var item in items.EnumerateArray()) scatter.Read(item);
                return scatter;
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                GD.PushWarning($"Could not load shoreline rocks from {path}: {ex.Message}");
                return scatter;
            }
        }

        private static float Number(JsonElement item, string key, float fallback) =>
            item.TryGetProperty(key, out var element) && element.ValueKind == JsonValueKind.Number &&
            element.TryGetSingle(out var n) && float.IsFinite(n) ? n : fallback;

        private void Read(JsonElement item)
        {
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("prefab", out var prefab) || prefab.ValueKind != JsonValueKind.String) return;
            string name = prefab.GetString();
            if (!name.StartsWith("SM_Shore_", StringComparison.Ordinal) && !name.StartsWith("SM_Rock_", StringComparison.Ordinal)) return;
            var position = new Vector3(Number(item, "x", float.NaN), Number(item, "y", float.NaN), Number(item, "z", float.NaN));
            var scale = new Vector3(Number(item, "sx", 1f), Number(item, "sy", 1f), Number(item, "sz", 1f));
            if (!position.IsFinite() || scale.X <= 0f || scale.Y <= 0f || scale.Z <= 0f) return;
            Add(name, new Stone(position, Mathf.DegToRad(Number(item, "yaw", 0f)), scale));
        }

        private void Add(string name, Stone stone)
        {
            var cell = new Vector2I(Mathf.FloorToInt(stone.Position.X / TileM), Mathf.FloorToInt(stone.Position.Z / TileM));
            if (!_tiles.TryGetValue(cell, out var groups)) _tiles[cell] = groups = new();
            if (!groups.TryGetValue(name, out var stones)) groups[name] = stones = new();
            stones.Add(stone);
        }

        internal void Attach(Node3D tile, Vector2I key, GodotTerrainContactMap ground, GodotTerrainAndWaterBuilder terrain)
        {
            if (!_tiles.TryGetValue(key, out var groups)) return;
            var center = new Vector3((key.X + 0.5f) * TileM, 0f, (key.Y + 0.5f) * TileM);
            var solidFaces = new List<Vector3>();
            var outlines = new List<Vector2[]>();
            foreach (var (name, stones) in groups)
            {
                var mesh = stones[0].CliffTalus ? TalusMesh(name) : _kit.Raw(name);
                if (mesh == null) continue;
                if (IsBeddedShelf(name))
                    AddShelves(tile, center, name, mesh, stones, ground, terrain);
                else AddBatch(tile, center, name, mesh, stones, ground, terrain, solidFaces, outlines);
            }
            if (solidFaces.Count > 0) AddTalusCollider(tile, center, solidFaces);
            terrain.RockSurf?.ReplaceTileContours(key,outlines);
        }

        private static bool IsBeddedShelf(string name) =>
            name.StartsWith("SM_Shore_Platform_", StringComparison.Ordinal) || name.StartsWith("SM_Shore_Shelf_", StringComparison.Ordinal);

        private void AddShelves(Node3D tile, Vector3 center, string name, Mesh source, List<Stone> stones,
            GodotTerrainContactMap ground, GodotTerrainAndWaterBuilder terrain)
        {
            var variants = new List<Stone>[4];
            foreach (var s in stones)
            {
                uint id = Mix(unchecked((uint)Mathf.RoundToInt(s.Position.X*4f)*73856093u ^ (uint)Mathf.RoundToInt(s.Position.Z*4f)*19349663u));
                int shape = (int)((id >> 16) & 3);
                (variants[shape] ??= new()).Add(s);
            }
            for (int shape=0; shape<variants.Length; shape++)
            {
                if (variants[shape] == null) continue;
                if (!_shelves.TryGetValue((name,shape),out var mesh))
                    _shelves[(name,shape)] = mesh = GodotWeatheredShelf.Build(source.GetAabb(),shape,source.SurfaceGetMaterial(0));
                AddBatch(tile,center,name+"_V"+shape,mesh,variants[shape],ground,terrain);
            }
        }

        private void AddBatch(Node3D tile, Vector3 center, string name, Mesh mesh, List<Stone> stones,
            GodotTerrainContactMap ground, GodotTerrainAndWaterBuilder terrain, List<Vector3> solidFaces = null,
            List<Vector2[]> outlines = null)
        {
            var bounds = mesh.GetAabb();
            var instances = new List<RockInstance>(stones.Count);
            bool boulder = name.Contains("Boulder", StringComparison.Ordinal) || name.StartsWith("SM_Rock_River", StringComparison.Ordinal);
            bool shelf = IsBeddedShelf(name);
            var talusFaces = stones[0].CliffTalus ? TalusFaces(mesh) : null;
            foreach (var stone in stones)
            {
                if (!TrySeat(stone, bounds, boulder, shelf, center, ground, terrain, out var instance, talusFaces)) continue;
                instances.Add(instance);
                if (stone.CliffTalus)
                    AddTalusGeometry(instance.Transform,bounds,talusFaces,center,
                        name.StartsWith("SM_Shore_Boulder_Round_S",StringComparison.Ordinal) ? null : solidFaces,outlines);
            }
            if (instances.Count == 0) return;
            var batch = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = mesh, InstanceCount = instances.Count };
            for (int i = 0; i < instances.Count; i++)
            {
                batch.SetInstanceTransform(i, instances[i].Transform);
                batch.SetInstanceCustomData(i, instances[i].Contact);
            }
            tile.AddChild(new MultiMeshInstance3D { Name = "ShoreRock_" + name, Position = center, Multimesh = batch, VisibilityRangeEnd = 900f });
        }

        private static bool TrySeat(Stone stone, Aabb bounds, bool boulder, bool shelf, Vector3 center, GodotTerrainContactMap ground,
            GodotTerrainAndWaterBuilder terrain, out RockInstance instance, Vector3[] talusFaces)
        {
            instance = default;
            var p = stone.Position;
            var size = bounds.Size * stone.Scale;
            float radius = 0.5f * MathF.Max(size.X, size.Z);
            if (terrain.Grader.IsNearRoad(p.X, p.Z, radius) || !ground.TrySampleTile(p.X, p.Z, out var y, out var normal)) return false;
            var yaw = new Basis(Vector3.Up, stone.Yaw);
            if (boulder)
            {
                // Rounded stones settle into the bank and follow part of its tilt.
                var up = Vector3.Up.Lerp(normal, stone.CliffTalus ? 0.72f : 0.55f).Normalized();
                yaw = new Basis(new Quaternion(Vector3.Up, up)) * yaw;
                p.Y = y - bounds.Position.Y * stone.Scale.Y - size.Y * (stone.CliffTalus ? 0.27f : 0.18f);
            }
            else
            {
                // Preserve the authored emergence of shelves, arches and stacks while keeping their feet in the bed.
                float embedded = y - bounds.Position.Y * stone.Scale.Y;
                p.Y = Mathf.Clamp(p.Y, embedded - size.Y * 0.55f, embedded - size.Y * 0.12f);
                if (shelf)
                {
                    var up = Vector3.Up.Lerp(normal,0.52f).Normalized();
                    yaw = new Basis(new Quaternion(Vector3.Up,up))*yaw;
                    p.Y -= MathF.Min(size.Y*0.28f, radius*(1f-normal.Y)*0.72f);
                }
            }
            var basis = yaw.ScaledLocal(stone.Scale);
            if (stone.CliffTalus)
                p.Y = SupportedTalusY(p,basis,bounds,size,normal,talusFaces,terrain);
            float waterY = stone.BankLevel;
            bool wet = float.IsFinite(waterY) || terrain.TrySampleWaterSurface(p.X, p.Z, out waterY, out _);
            var contact = new Color(wet ? waterY : 0f, wet ? 1f : 0f, Mathf.Clamp(size.Y * 0.14f, 0.06f, 0.32f), 0.625f);
            instance = new RockInstance(new Transform3D(basis, p - center), contact);
            return true;
        }
    }
}
