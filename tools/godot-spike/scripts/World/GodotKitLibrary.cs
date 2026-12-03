// GodotKitLibrary.cs — loads Layout_Kit / edge-kit index.json and GLBs at runtime. Kit GLB slot materials are flat
// colours, so each kit's surfaces merge into ONE surface (COLOR = albedo + wall flag, UV = roughness/metallic)
// that shares one building_tint material: one draw call per kit pool instead of one per slot.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    public readonly record struct KitDoorSlot(float LocalX, float MinY, float LocalZ, float OutX, float OutZ, float Width);

    public readonly record struct KitArchMeta(
        bool HasWallBounds, float WallMinX, float WallMaxX, float WallMinZ, float WallMaxZ, float WallMinY,
        KitDoorSlot[] ExteriorDoors);

    public sealed class GodotKitLibrary
    {
        private readonly string _dir;
        private readonly Dictionary<string, Mesh> _exterior = new();
        private readonly Dictionary<string, Mesh> _full = new();
        private readonly Dictionary<string, Mesh> _raw = new();
        private readonly Dictionary<int, KitArchMeta> _archMeta = new();

        public readonly List<KitEntry> Entries = new();
        public readonly Dictionary<string, float> PlaceScale = new();

        public GodotKitLibrary(string indexPath)
        {
            _dir = Path.GetDirectoryName(indexPath) ?? "";
            if (!File.Exists(indexPath)) return;
            using var doc = JsonDocument.Parse(File.ReadAllBytes(indexPath));
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                var name = e.GetProperty("name").GetString();
                Entries.Add(new KitEntry(name, Num(e, "width"), Num(e, "depth"), Num(e, "height"), e.GetProperty("file").GetString()));
                PlaceScale[name] = e.TryGetProperty("placeScale", out var ps) && ps.ValueKind == JsonValueKind.Number ? ps.GetSingle() : 1f;
            }
        }

        public int Count => Entries.Count;

        // Merged exterior: wall_int and stair surfaces dropped (building-lod.js exterior LOD).
        public Mesh Exterior(int kit) => Cached(_exterior, kit, true);

        // Merged full mesh with interior walls and stairs, for the roof cutaway.
        public Mesh Full(int kit) => Cached(_full, kit, false);

        // Cached wall-only XZ bounds (excluding roof eaves) + ground-floor exterior doors scanned directly from Exterior(kit).
        public KitArchMeta GetArchMeta(int kit)
        {
            if (_archMeta.TryGetValue(kit, out var cached)) return cached;
            var meta = ExtractArchMeta(Exterior(kit));
            _archMeta[kit] = meta;
            return meta;
        }

        // Untouched GLB mesh (edge-kit props keep their own materials).
        public Mesh Raw(string name)
        {
            if (_raw.TryGetValue(name, out var m)) return m;
            var i = Entries.FindIndex(e => e.Name == name);
            return _raw[name] = i < 0 ? null : LoadGlbMesh(Path.Combine(_dir, Entries[i].File));
        }

        private Mesh Cached(Dictionary<string, Mesh> cache, int kit, bool exteriorOnly)
        {
            if (kit < 0 || kit >= Entries.Count) return null;
            var name = Entries[kit].Name;
            if (cache.TryGetValue(name, out var m)) return m;
            var raw = Raw(name);
            return cache[name] = raw == null ? null : MergeSlots(raw, exteriorOnly);
        }

        private static float Num(JsonElement e, string key) =>
            e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetSingle() : 1f;

        private static Mesh LoadGlbMesh(string path)
        {
            if (!File.Exists(path)) return null;
            var gltf = new GltfDocument();
            var state = new GltfState();
            if (gltf.AppendFromFile(path, state) != Error.Ok) return null;
            var root = gltf.GenerateScene(state);
            var mi = FindMesh(root);
            var mesh = mi?.Mesh;
            root.Free();
            return mesh;
        }

        private static MeshInstance3D FindMesh(Node n)
        {
            if (n is MeshInstance3D mi) return mi;
            foreach (var c in n.GetChildren())
            {
                var hit = FindMesh(c);
                if (hit != null) return hit;
            }
            return null;
        }

        private static ArrayMesh MergeSlots(Mesh src, bool exteriorOnly)
        {
            var verts = new List<Vector3>();
            var normals = new List<Vector3>();
            var colors = new List<Color>();
            var uvs = new List<Vector2>();
            var indices = new List<int>();
            for (var s = 0; s < src.GetSurfaceCount(); s++)
            {
                var mat = src.SurfaceGetMaterial(s);
                var slot = mat?.ResourceName ?? "";
                if (exteriorOnly && (slot == "KitSlot_wall_int" || slot == "KitSlot_stair")) continue;
                // Lift KitSlot_roof +0.045 m so flat roof membranes never Z-fight against coplanar KitSlot_wall/floor caps.
                float yBias = slot == "KitSlot_roof" ? 0.045f : 0f;
                AppendSurface(src.SurfaceGetArrays(s), mat as BaseMaterial3D, slot == "KitSlot_wall", yBias, verts, normals, colors, uvs, indices);
            }
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = normals.ToArray();
            arrays[(int)Mesh.ArrayType.Color] = colors.ToArray();
            arrays[(int)Mesh.ArrayType.TexUV] = uvs.ToArray();
            arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();
            var mesh = new ArrayMesh();
            if (verts.Count > 0) mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            return mesh;
        }

        private static void AppendSurface(Godot.Collections.Array a, BaseMaterial3D mat, bool isWall, float yBias, List<Vector3> verts,
            List<Vector3> normals, List<Color> colors, List<Vector2> uvs, List<int> indices)
        {
            var v = a[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var n = a[(int)Mesh.ArrayType.Normal].AsVector3Array();
            var idx = a[(int)Mesh.ArrayType.Index].AsInt32Array();
            var albedo = (mat?.AlbedoColor ?? Colors.Gray).SrgbToLinear(); // shader ALBEDO is linear
            var col = new Color(albedo.R, albedo.G, albedo.B, isWall ? 1f : 0f);
            var rm = new Vector2(mat?.Roughness ?? 0.85f, mat?.Metallic ?? 0f);
            var baseIndex = verts.Count;
            if (yBias != 0f)
                for (var i = 0; i < v.Length; i++) verts.Add(new Vector3(v[i].X, v[i].Y + yBias, v[i].Z));
            else
                verts.AddRange(v);
            for (var i = 0; i < v.Length; i++)
            {
                normals.Add(n.Length == v.Length ? n[i] : Vector3.Up);
                colors.Add(col);
                uvs.Add(rm);
            }
            if (idx.Length == 0) { for (var i = 0; i < v.Length; i++) indices.Add(baseIndex + i); return; }
            foreach (var i in idx) indices.Add(baseIndex + i);
        }

        private static KitArchMeta ExtractArchMeta(Mesh mesh)
        {
            if (mesh == null || mesh.GetSurfaceCount() <= 0)
                return new KitArchMeta(false, 0f, 0f, 0f, 0f, 0f, Array.Empty<KitDoorSlot>());
            var arrays = mesh.SurfaceGetArrays(0);
            if (arrays == null || arrays.Count <= (int)Mesh.ArrayType.TexUV)
                return new KitArchMeta(false, 0f, 0f, 0f, 0f, 0f, Array.Empty<KitDoorSlot>());
            var verts = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var cols = arrays[(int)Mesh.ArrayType.Color].AsColorArray();
            var uvs = arrays[(int)Mesh.ArrayType.TexUV].AsVector2Array();
            if (verts == null || cols == null || uvs == null || verts.Length != cols.Length)
                return new KitArchMeta(false, 0f, 0f, 0f, 0f, 0f, Array.Empty<KitDoorSlot>());

            float wMinX = float.MaxValue, wMaxX = float.MinValue;
            float wMinZ = float.MaxValue, wMaxZ = float.MinValue, wMinY = float.MaxValue;
            var hasWall = false;
            var doorPts = new List<Vector3>(32);

            for (var i = 0; i < verts.Length; i++)
            {
                var v = verts[i];
                var c = cols[i];
                if (c.A > 0.5f)
                {
                    hasWall = true;
                    if (v.X < wMinX) wMinX = v.X;
                    if (v.X > wMaxX) wMaxX = v.X;
                    if (v.Z < wMinZ) wMinZ = v.Z;
                    if (v.Z > wMaxZ) wMaxZ = v.Z;
                    if (v.Y < wMinY) wMinY = v.Y;
                }
                else if (v.Y >= 0.35f && v.Y <= 0.85f && uvs[i].X > 0.60f
                         && c.R > 0.008f && c.R < 0.28f && c.R > c.G * 1.75f && c.R > c.B * 2.5f)
                {
                    doorPts.Add(v);
                }
            }
            if (!hasWall)
                return new KitArchMeta(false, 0f, 0f, 0f, 0f, 0f, Array.Empty<KitDoorSlot>());

            var doors = ClusterExteriorDoors(doorPts, wMinX, wMaxX, wMinZ, wMaxZ);
            return new KitArchMeta(true, wMinX, wMaxX, wMinZ, wMaxZ, wMinY, doors);
        }

        private static KitDoorSlot[] ClusterExteriorDoors(
            List<Vector3> pts, float wMinX, float wMaxX, float wMinZ, float wMaxZ)
        {
            if (pts.Count == 0) return Array.Empty<KitDoorSlot>();
            const float wallTol = 0.42f;
            var ext = new List<(Vector3 P, int Side)>(pts.Count);
            for (var i = 0; i < pts.Count; i++)
            {
                var p = pts[i];
                int side = ClosestExteriorWallSide(p.X, p.Z, wMinX, wMaxX, wMinZ, wMaxZ, wallTol);
                if (side >= 0) ext.Add((p, side));
            }
            if (ext.Count == 0) return Array.Empty<KitDoorSlot>();

            var used = new bool[ext.Count];
            var result = new List<KitDoorSlot>(4);
            for (var i = 0; i < ext.Count && result.Count < 4; i++)
            {
                if (used[i]) continue;
                int side = ext[i].Side;
                float minX = ext[i].P.X, maxX = ext[i].P.X;
                float minZ = ext[i].P.Z, maxZ = ext[i].P.Z, minY = ext[i].P.Y;
                used[i] = true;
                for (var j = i + 1; j < ext.Count; j++)
                {
                    if (used[j] || ext[j].Side != side) continue;
                    var q = ext[j].P;
                    float distAlong = side < 2 ? MathF.Abs(q.Z - (minZ + maxZ) * 0.5f) : MathF.Abs(q.X - (minX + maxX) * 0.5f);
                    if (distAlong > 1.85f) continue;
                    used[j] = true;
                    if (q.X < minX) minX = q.X;
                    if (q.X > maxX) maxX = q.X;
                    if (q.Z < minZ) minZ = q.Z;
                    if (q.Z > maxZ) maxZ = q.Z;
                    if (q.Y < minY) minY = q.Y;
                }
                float width = Math.Clamp(side < 2 ? (maxZ - minZ) : (maxX - minX), 0.90f, 2.20f);
                result.Add(side switch
                {
                    0 => new KitDoorSlot(wMinX, minY, (minZ + maxZ) * 0.5f, -1f, 0f, width),
                    1 => new KitDoorSlot(wMaxX, minY, (minZ + maxZ) * 0.5f, 1f, 0f, width),
                    2 => new KitDoorSlot((minX + maxX) * 0.5f, minY, wMinZ, 0f, -1f, width),
                    _ => new KitDoorSlot((minX + maxX) * 0.5f, minY, wMaxZ, 0f, 1f, width),
                });
            }
            return result.ToArray();
        }

        private static int ClosestExteriorWallSide(
            float x, float z, float wMinX, float wMaxX, float wMinZ, float wMaxZ, float tol)
        {
            float d0 = MathF.Abs(x - wMinX), d1 = MathF.Abs(x - wMaxX);
            float d2 = MathF.Abs(z - wMinZ), d3 = MathF.Abs(z - wMaxZ);
            float best = d0; int side = 0;
            if (d1 < best) { best = d1; side = 1; }
            if (d2 < best) { best = d2; side = 2; }
            if (d3 < best) { best = d3; side = 3; }
            return best <= tol ? side : -1;
        }
    }
}
