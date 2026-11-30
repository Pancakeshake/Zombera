// GodotGlbMeshExtractor.cs — Runtime glTF/GLB loader for Godot 4.7.2: merges multi-part
// vehicle/prop GLBs by material bucket (capped <= 4 surfaces, largest body first) with exact
// bottomY, builds single-surface Tier-1 humanoid meshes, and extracts AnimationLibraries.

using System;
using System.Collections.Generic;
using System.IO;
using Godot;

namespace Zombera.GodotSpike
{
    public static class GodotGlbMeshExtractor
    {
        private const int MaxMergedSurfaces = 4;

        private readonly record struct SurfacePart(Mesh Mesh, int SurfaceIndex, Transform3D Transform, Material Material);

        private sealed class SurfaceBucket
        {
            public Material Material;
            public bool Transparent, HasTexture, HasNormals, HasUvs, HasUv2s, HasColors;
            public readonly List<Vector3> Verts = new(256), Normals = new(256);
            public readonly List<Vector2> Uvs = new(256), Uv2s = new(0);
            public readonly List<Color> Colors = new(0);
            public readonly List<int> Indices = new(384);
        }

        public static Node3D LoadScene(string glbPath)
        {
            if (string.IsNullOrWhiteSpace(glbPath) || !File.Exists(glbPath)) return null;
            var doc = new GltfDocument();
            var state = new GltfState();
            var err = doc.AppendFromFile(glbPath, state);
            if (err != Error.Ok) { GD.PushWarning($"[GodotGlbMeshExtractor] AppendFromFile failed ({err}): {glbPath}"); return null; }
            var generated = doc.GenerateScene(state);
            if (generated is Node3D root3D) return root3D;
            generated?.Free();
            return null;
        }

        public static ArrayMesh ExtractMergedMesh(string glbPath, out float bottomY, out Vector3 boundsSize, out StandardMaterial3D primaryMat) =>
            ExtractMeshFromFile(glbPath, 0, out bottomY, out boundsSize, out primaryMat);

        public static ArrayMesh ExtractStaticHumanoidMesh(string characterGlbPath, int armMode, out float bottomY, out Vector3 boundsSize, out StandardMaterial3D primaryMat) =>
            ExtractMeshFromFile(characterGlbPath, armMode, out bottomY, out boundsSize, out primaryMat);

        public static ArrayMesh ExtractStaticHumanoidMeshFromScene(Node3D root, int armMode, out float bottomY, out Vector3 boundsSize, out StandardMaterial3D primaryMat)
        {
            bottomY = 0f; boundsSize = Vector3.One; primaryMat = null;
            if (root == null) return null;
            var parts = new List<SurfacePart>(16);
            CollectSurfaceParts(root, Transform3D.Identity, parts);
            return parts.Count > 0 ? BuildMergedArrayMesh(parts, armMode, out bottomY, out boundsSize, out primaryMat) : null;
        }

        public static ArrayMesh ExtractSurfaceRange(ArrayMesh source, int startSurface, int surfaceCount)
        {
            if (source == null || surfaceCount <= 0) return null;
            var total = source.GetSurfaceCount();
            if (startSurface < 0 || startSurface >= total) return null;
            var end = Math.Min(total, startSurface + surfaceCount);
            var dst = new ArrayMesh();
            for (var s = startSurface; s < end; s++)
            {
                var idx = dst.GetSurfaceCount();
                dst.AddSurfaceFromArrays(source.SurfaceGetPrimitiveType(s), source.SurfaceGetArrays(s));
                var mat = source.SurfaceGetMaterial(s);
                if (mat != null) dst.SurfaceSetMaterial(idx, mat);
            }
            return dst.GetSurfaceCount() > 0 ? dst : null;
        }

        public static AnimationLibrary ExtractAnimationClips(string glbPath, string targetSkeletonPath = "", Skeleton3D validSkeleton = null)
        {
            var root = LoadScene(glbPath);
            if (root == null) return null;
            try
            {
                var player = FindFirst<AnimationPlayer>(root);
                if (player == null) return null;
                var lib = new AnimationLibrary();
                var names = player.GetAnimationList();
                var added = 0;
                for (var i = 0; i < names.Length; i++)
                {
                    var src = player.GetAnimation(names[i]);
                    if (src == null) continue;
                    var clone = (Animation)src.Duplicate(true);
                    if (!string.IsNullOrEmpty(targetSkeletonPath)) RemapSkeletonTrackPaths(clone, targetSkeletonPath, validSkeleton);
                    if (ShouldLoopClip(names[i])) clone.LoopMode = Animation.LoopModeEnum.Linear;
                    lib.AddAnimation(names[i], clone); added++;
                }
                return added > 0 ? lib : null;
            }
            finally { root.Free(); }
        }

        public static T FindFirst<T>(Node node) where T : Node
        {
            if (node is T match) return match;
            for (var i = 0; i < node.GetChildCount(); i++) { var found = FindFirst<T>(node.GetChild(i)); if (found != null) return found; }
            return null;
        }

        public static void CollectAll<T>(Node node, List<T> results) where T : Node
        {
            if (node is T match) results.Add(match);
            for (var i = 0; i < node.GetChildCount(); i++) CollectAll(node.GetChild(i), results);
        }

        private static ArrayMesh ExtractMeshFromFile(string glbPath, int armMode, out float bottomY, out Vector3 boundsSize, out StandardMaterial3D primaryMat)
        {
            bottomY = 0f; boundsSize = Vector3.One; primaryMat = null;
            var root = LoadScene(glbPath);
            if (root == null) return null;
            try { return ExtractStaticHumanoidMeshFromScene(root, armMode, out bottomY, out boundsSize, out primaryMat); }
            finally { root.Free(); }
        }

        private static void CollectSurfaceParts(Node node, Transform3D parentXform, List<SurfacePart> parts)
        {
            var xform = node is Node3D n3 ? parentXform * n3.Transform : parentXform;
            if (node is MeshInstance3D mi && mi.Mesh != null)
            {
                var bakeXform = mi.Skin != null ? Transform3D.Identity : xform;
                for (var s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
                    parts.Add(new SurfacePart(mi.Mesh, s, bakeXform, mi.GetActiveMaterial(s) ?? mi.Mesh.SurfaceGetMaterial(s)));
            }
            for (var i = 0; i < node.GetChildCount(); i++) CollectSurfaceParts(node.GetChild(i), xform, parts);
        }

        private static ArrayMesh BuildMergedArrayMesh(
            List<SurfacePart> parts, int armMode, out float bottomY, out Vector3 boundsSize, out StandardMaterial3D primaryMat)
        {
            var buckets = new List<SurfaceBucket>(8);
            var byKey = new Dictionary<string, SurfaceBucket>(StringComparer.Ordinal);
            var min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);

            for (var i = 0; i < parts.Count; i++) AppendPartToBuckets(parts[i], armMode, buckets, byKey, ref min, ref max);
            if (buckets.Count == 0 || float.IsInfinity(min.Y)) { bottomY = 0f; boundsSize = Vector3.One; primaryMat = null; return null; }

            // Largest opaque surface first so surface 0 is always the primary shadow-casting chassis/body.
            buckets.Sort((a, b) => a.Transparent != b.Transparent ? (a.Transparent ? 1 : -1) : b.Verts.Count.CompareTo(a.Verts.Count));
            if (armMode == 0 && buckets.Count > MaxMergedSurfaces) CollapseOverflowBuckets(buckets, MaxMergedSurfaces);

            var merged = new ArrayMesh();
            primaryMat = null;
            for (var i = 0; i < buckets.Count; i++)
            {
                var b = buckets[i];
                if (b.Verts.Count == 0 || b.Indices.Count == 0) continue;
                var surfIdx = merged.GetSurfaceCount();
                merged.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, BuildSurfaceArrays(b));
                if (b.Material == null) continue;
                merged.SurfaceSetMaterial(surfIdx, b.Material);
                if (primaryMat == null && b.Material is StandardMaterial3D std) primaryMat = std;
            }
            bottomY = min.Y; boundsSize = max - min;
            return merged.GetSurfaceCount() > 0 ? merged : null;
        }

        private static void AppendPartToBuckets(
            SurfacePart part, int armMode, List<SurfaceBucket> buckets,
            Dictionary<string, SurfaceBucket> byKey, ref Vector3 min, ref Vector3 max)
        {
            var prim = part.Mesh is ArrayMesh am ? am.SurfaceGetPrimitiveType(part.SurfaceIndex) : Mesh.PrimitiveType.Triangles;
            if (prim != Mesh.PrimitiveType.Triangles) return;
            var src = part.Mesh.SurfaceGetArrays(part.SurfaceIndex);
            if (src == null || src.Count <= (int)Mesh.ArrayType.Vertex) return;
            var verts = src[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            if (verts == null || verts.Length == 0) return;

            var normals = src[(int)Mesh.ArrayType.Normal].AsVector3Array();
            TransformGeometry(verts, normals, part.Transform, armMode, ref min, ref max);

            var isTrans = false; var hasTex = false;
            var key = armMode != 0 ? "tier1_single" : BuildMaterialKey(part.Material, out isTrans, out hasTex);
            if (!byKey.TryGetValue(key, out var b))
            {
                b = new SurfaceBucket { Material = part.Material, Transparent = isTrans, HasTexture = hasTex };
                byKey[key] = b; buckets.Add(b);
            }

            var uvs = src.Count > (int)Mesh.ArrayType.TexUV ? src[(int)Mesh.ArrayType.TexUV].AsVector2Array() : null;
            var uv2s = src.Count > (int)Mesh.ArrayType.TexUV2 ? src[(int)Mesh.ArrayType.TexUV2].AsVector2Array() : null;
            var cols = src.Count > (int)Mesh.ArrayType.Color ? src[(int)Mesh.ArrayType.Color].AsColorArray() : null;
            var idx = src.Count > (int)Mesh.ArrayType.Index ? src[(int)Mesh.ArrayType.Index].AsInt32Array() : null;
            AppendGeometryToBucket(b, verts, normals, uvs, uv2s, cols, idx);
        }

        private static void AppendGeometryToBucket(
            SurfaceBucket b, Vector3[] verts, Vector3[] normals, Vector2[] uvs, Vector2[] uv2s, Color[] cols, int[] idx)
        {
            var baseVert = b.Verts.Count;
            var hasN = normals != null && normals.Length == verts.Length;
            var hasUv = uvs != null && uvs.Length == verts.Length;
            var hasUv2 = uv2s != null && uv2s.Length == verts.Length;
            var hasCol = cols != null && cols.Length == verts.Length;

            if (hasN && !b.HasNormals) { b.HasNormals = true; PadList(b.Normals, baseVert, Vector3.Up); }
            if (hasUv && !b.HasUvs) { b.HasUvs = true; PadList(b.Uvs, baseVert, Vector2.Zero); }
            if (hasUv2 && !b.HasUv2s) { b.HasUv2s = true; PadList(b.Uv2s, baseVert, Vector2.Zero); }
            if (hasCol && !b.HasColors) { b.HasColors = true; PadList(b.Colors, baseVert, Colors.White); }

            for (var v = 0; v < verts.Length; v++)
            {
                b.Verts.Add(verts[v]);
                if (b.HasNormals) b.Normals.Add(hasN ? normals[v] : Vector3.Up);
                if (b.HasUvs) b.Uvs.Add(hasUv ? uvs[v] : Vector2.Zero);
                if (b.HasUv2s) b.Uv2s.Add(hasUv2 ? uv2s[v] : Vector2.Zero);
                if (b.HasColors) b.Colors.Add(hasCol ? cols[v] : Colors.White);
            }
            if (idx != null && idx.Length > 0) for (var k = 0; k < idx.Length; k++) b.Indices.Add(baseVert + idx[k]);
            else for (var k = 0; k < verts.Length; k++) b.Indices.Add(baseVert + k);
        }

        private static void CollapseOverflowBuckets(List<SurfaceBucket> buckets, int maxCount)
        {
            var targetIdx = -1;
            for (var i = maxCount - 1; i < buckets.Count; i++)
                if (!buckets[i].HasTexture && !buckets[i].Transparent) { targetIdx = i; break; }
            if (targetIdx < 0) return;

            var target = buckets[targetIdx];
            var mergedAny = false;
            for (var i = targetIdx + 1; i < buckets.Count; i++)
            {
                var src = buckets[i];
                if (src.HasTexture || src.Transparent) continue;
                if (!mergedAny) { EnsureVertexColors(target); mergedAny = true; }
                EnsureVertexColors(src);
                AppendGeometryToBucket(target, src.Verts.ToArray(), src.HasNormals ? src.Normals.ToArray() : null,
                    src.HasUvs ? src.Uvs.ToArray() : null, null, src.Colors.ToArray(), src.Indices.ToArray());
                buckets.RemoveAt(i--);
            }
            if (!mergedAny) return;
            var sm = target.Material as StandardMaterial3D;
            target.Material = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = sm?.Roughness ?? 0.28f, Metallic = sm?.Metallic ?? 0.05f };
        }

        private static void EnsureVertexColors(SurfaceBucket b)
        {
            var tint = b.Material is StandardMaterial3D sm
                ? (sm.EmissionEnabled ? sm.AlbedoColor.Lerp(sm.Emission, 0.5f) : sm.AlbedoColor) : Colors.White;
            if (!b.HasColors) { b.HasColors = true; PadList(b.Colors, b.Verts.Count, tint); return; }
            for (var i = 0; i < b.Colors.Count; i++) b.Colors[i] *= tint;
        }

        private static Godot.Collections.Array BuildSurfaceArrays(SurfaceBucket b)
        {
            var arr = new Godot.Collections.Array();
            arr.Resize((int)Mesh.ArrayType.Max);
            arr[(int)Mesh.ArrayType.Vertex] = b.Verts.ToArray();
            if (b.HasNormals) arr[(int)Mesh.ArrayType.Normal] = b.Normals.ToArray();
            if (b.HasUvs) arr[(int)Mesh.ArrayType.TexUV] = b.Uvs.ToArray();
            if (b.HasUv2s) arr[(int)Mesh.ArrayType.TexUV2] = b.Uv2s.ToArray();
            if (b.HasColors) arr[(int)Mesh.ArrayType.Color] = b.Colors.ToArray();
            arr[(int)Mesh.ArrayType.Index] = b.Indices.ToArray();
            return arr;
        }

        private static string BuildMaterialKey(Material mat, out bool transparent, out bool hasTexture)
        {
            transparent = false; hasTexture = false;
            if (mat == null) return "null";
            if (mat is not StandardMaterial3D sm) return $"m:{mat.GetInstanceId()}";
            transparent = sm.Transparency != BaseMaterial3D.TransparencyEnum.Disabled;
            var texId = sm.AlbedoTexture != null ? sm.AlbedoTexture.GetInstanceId() : 0UL;
            hasTexture = texId != 0UL;
            var rb = (int)MathF.Round(sm.Roughness * 4f);
            var mb = (int)MathF.Round(sm.Metallic * 4f);
            if (hasTexture) return $"t:{texId}:{(int)sm.Transparency}:{rb}:{mb}";
            var c = sm.AlbedoColor; var e = sm.EmissionEnabled ? sm.Emission : Colors.Black;
            return $"c:{Q(c.R)}_{Q(c.G)}_{Q(c.B)}:{(int)sm.Transparency}:{rb}:{mb}:e:{Q(e.R)}_{Q(e.G)}_{Q(e.B)}";
        }

        private static int Q(float v) => (int)MathF.Round(Math.Clamp(v, 0f, 1f) * 12f);
        private static void PadList<T>(List<T> list, int count, T val) { for (var i = list.Count; i < count; i++) list.Add(val); }

        private static void TransformGeometry(
            Vector3[] verts, Vector3[] normals, Transform3D xform, int armMode, ref Vector3 min, ref Vector3 max)
        {
            var isId = xform == Transform3D.Identity;
            var nBasis = isId ? Basis.Identity : xform.Basis.Inverse().Transposed();
            var hasNorm = normals != null && normals.Length == verts.Length;
            for (var v = 0; v < verts.Length; v++)
            {
                var p = isId ? verts[v] : xform * verts[v];
                var n = hasNorm ? (isId ? normals[v] : (nBasis * normals[v]).Normalized()) : Vector3.Up;
                if (armMode != 0) PoseTPoseArmVertex(ref p, ref n, armMode);
                verts[v] = p;
                if (hasNorm) normals[v] = n;
                if (p.X < min.X) min.X = p.X; if (p.Y < min.Y) min.Y = p.Y; if (p.Z < min.Z) min.Z = p.Z;
                if (p.X > max.X) max.X = p.X; if (p.Y > max.Y) max.Y = p.Y; if (p.Z > max.Z) max.Z = p.Z;
            }
        }

        private static void PoseTPoseArmVertex(ref Vector3 p, ref Vector3 n, int armMode)
        {
            var absX = MathF.Abs(p.X);
            if (absX < 0.24f || p.Y < 0.72f || p.Y > 1.62f) return;
            var side = p.X >= 0f ? 1f : -1f;
            var w = Math.Clamp((absX - 0.24f) / 0.16f, 0f, 1f);
            var pivot = new Vector3(side * 0.20f, 1.40f, 0f);
            var rel = p - pivot;
            if (armMode == 1)
            {
                var a = -side * (0.42f * w); var c = MathF.Cos(a); var s = MathF.Sin(a);
                p = pivot + new Vector3(rel.X * c - rel.Y * s, rel.X * s + rel.Y * c, rel.Z);
                n = new Vector3(n.X * c - n.Y * s, n.X * s + n.Y * c, n.Z).Normalized();
            }
            else if (armMode == 2)
            {
                var yaw = -side * (0.95f * w); var cy = MathF.Cos(yaw); var sy = MathF.Sin(yaw);
                p = pivot + new Vector3(rel.X * cy + rel.Z * sy, rel.Y + 0.06f * w, -rel.X * sy + rel.Z * cy);
                n = new Vector3(n.X * cy + n.Z * sy, n.Y, -n.X * sy + n.Z * cy).Normalized();
            }
        }

        private static void RemapSkeletonTrackPaths(Animation anim, string targetSkeletonPath, Skeleton3D validSkeleton)
        {
            for (var i = anim.GetTrackCount() - 1; i >= 0; i--)
            {
                var path = anim.TrackGetPath(i).ToString();
                var colon = path.IndexOf(':');
                var bone = colon >= 0 ? path.Substring(colon + 1) : (path.LastIndexOf('/') >= 0 ? path.Substring(path.LastIndexOf('/') + 1) : path);
                if (string.IsNullOrEmpty(bone) || (validSkeleton != null && validSkeleton.FindBone(bone) < 0)) anim.RemoveTrack(i);
                else anim.TrackSetPath(i, new NodePath(targetSkeletonPath + ":" + bone));
            }
        }

        private static bool ShouldLoopClip(string name) => !string.IsNullOrEmpty(name) && (
            name.Contains("Idle", StringComparison.OrdinalIgnoreCase) || name.Contains("Walk", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Run", StringComparison.OrdinalIgnoreCase) || name.Contains("Jog", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Sprint", StringComparison.OrdinalIgnoreCase) || name.Contains("Loop", StringComparison.OrdinalIgnoreCase));
    }
}
