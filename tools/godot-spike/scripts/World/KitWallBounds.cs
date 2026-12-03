// Read only the wall POSITION accessor extrema from a layout kit's GLB header.
using System;
using System.IO;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    internal static class KitWallBounds
    {
        internal static bool TryRead(string path, out KitArchMeta bounds)
        {
            bounds = default;
            try
            {
                using var file = File.OpenRead(path);
                using var reader = new BinaryReader(file);
                if (reader.ReadUInt32() != 0x46546c67 || reader.ReadUInt32() != 2 || reader.ReadUInt32() != file.Length) return false;
                uint jsonBytes = reader.ReadUInt32();
                if (reader.ReadUInt32() != 0x4e4f534a || jsonBytes > file.Length - file.Position || jsonBytes > 8 * 1024 * 1024) return false;
                using var json = JsonDocument.Parse(reader.ReadBytes((int)jsonBytes));
                return ReadSingleMesh(json.RootElement, out bounds);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or
                InvalidOperationException or System.Collections.Generic.KeyNotFoundException or IndexOutOfRangeException or
                ArgumentOutOfRangeException or FormatException)
            {
                return false;
            }
        }

        private static bool ReadSingleMesh(JsonElement root, out KitArchMeta bounds)
        {
            bounds = default;
            var meshes = root.GetProperty("meshes");
            if (meshes.GetArrayLength() != 1 || !IsLayoutModel(root)) return false;
            var materials = root.GetProperty("materials");
            var accessors = root.GetProperty("accessors");
            var min = Vector3.One * float.MaxValue;
            var max = Vector3.One * float.MinValue;
            foreach (var primitive in meshes[0].GetProperty("primitives").EnumerateArray())
            {
                if (!primitive.TryGetProperty("material", out var index) ||
                    materials[index.GetInt32()].GetProperty("name").GetString() != "KitSlot_wall") continue;
                var position = accessors[primitive.GetProperty("attributes").GetProperty("POSITION").GetInt32()];
                if (position.GetProperty("componentType").GetInt32() != 5126 || position.GetProperty("type").GetString() != "VEC3") return false;
                var start = ReadVector(position.GetProperty("min"));
                // Godot stores surface bounds as float position + size. Reconstruct the same rounded upper edge.
                var wall = new Aabb(start, ReadVector(position.GetProperty("max")) - start);
                min = min.Min(wall.Position);
                max = max.Max(wall.End);
            }
            if (!min.IsFinite() || !max.IsFinite() || min.X > max.X || min.Y > max.Y || min.Z > max.Z) return false;
            bounds = new KitArchMeta(true, min.X, max.X, min.Z, max.Z, min.Y, Array.Empty<KitDoorSlot>());
            return true;
        }

        private static Vector3 ReadVector(JsonElement coordinates) =>
            new(coordinates[0].GetSingle(), coordinates[1].GetSingle(), coordinates[2].GetSingle());

        private static bool IsLayoutModel(JsonElement root)
        {
            if (root.TryGetProperty("extensionsRequired", out _)) return false;
            var nodes = root.GetProperty("nodes");
            var scenes = root.GetProperty("scenes");
            if (nodes.GetArrayLength() != 1 || scenes.GetArrayLength() != 1) return false;
            var roots = scenes[0].GetProperty("nodes");
            return roots.GetArrayLength() == 1 && roots[0].GetInt32() == 0 && nodes[0].GetProperty("mesh").GetInt32() == 0;
        }
    }
}
