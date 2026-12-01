// GodotGlbMeshExtractor.cs — Runtime glTF/GLB loader for Godot 4.7.2: merges multi-part
// vehicle/prop GLBs by material bucket (capped <= 4 surfaces, largest body first) with exact
// bottomY, builds single-surface Tier-1 humanoid meshes, and extracts AnimationLibraries.

using System;
using System.Collections.Generic;
using System.IO;
using Godot;

namespace Zombera.GodotSpike
{
    public static partial class GodotGlbMeshExtractor
    {
        private const int MaxMergedSurfaces = 4;

        private readonly record struct SurfacePart(
            Mesh Mesh, int SurfaceIndex, Transform3D Transform, Material Material,
            Color? BakedColor = null, float OutwardInflateM = 0f, Color? BootColor = null, float CullCoreMinY = -1f);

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
            if (TryLoadCachedScene(glbPath, out var cachedScene, out var cachePath)) return cachedScene;
            var doc = new GltfDocument();
            var state = new GltfState();
            var err = doc.AppendFromFile(glbPath, state);
            if (err != Error.Ok) { GD.PushWarning($"[GodotGlbMeshExtractor] AppendFromFile failed ({err}): {glbPath}"); return null; }
            var generated = doc.GenerateScene(state);
            if (generated is Node3D root3D) { SaveCachedScene(root3D, cachePath); return root3D; }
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

        public static ArrayMesh ExtractClothedHumanoidMesh(
            Node3D bodyRoot, GodotGarmentLibrary garments, string[] garmentNames, int armMode,
            Color skinCol, Color shirtCol, Color pantsCol, Color bootsCol, out float bottomY,
            bool isFemale = false, Color? hairCol = null)
        {
            bottomY = 0f;
            if (bodyRoot == null) return null;
            var rawBody = new List<SurfacePart>(8);
            CollectSurfaceParts(bodyRoot, Transform3D.Identity, rawBody);
            if (rawBody.Count == 0) return null;

            var parts = new List<SurfacePart>(rawBody.Count + 8);
            bool hasChest = false, hasAnyLegs = false, hasFullLegs = false;
            if (garments != null && garmentNames != null)
            {
                for (var g = 0; g < garmentNames.Length; g++)
                {
                    if (!garments.TryGetTemplate(isFemale, garmentNames[g], out var tpl)) continue;
                    if (tpl.MeshName.StartsWith("G_Chest", StringComparison.OrdinalIgnoreCase)) hasChest = true;
                    if (tpl.MeshName.StartsWith("G_Legs", StringComparison.OrdinalIgnoreCase))
                    {
                        hasAnyLegs = true;
                        if (!tpl.MeshName.Contains("Shorts", StringComparison.OrdinalIgnoreCase)) hasFullLegs = true;
                    }
                    var col = PickGarmentSlotColor(tpl.MeshName, shirtCol, pantsCol, bootsCol);
                    var xform = tpl.Skin != null ? Transform3D.Identity : tpl.Transform;
                    for (var s = 0; s < tpl.Mesh.GetSurfaceCount(); s++)
                        parts.Add(new SurfacePart(tpl.Mesh, s, xform, tpl.Material, col, 0.008f));
                }
            }
            if (hairCol.HasValue && GodotCharacterHairBuilder.TryComputeHeadRestTransform(bodyRoot, out var headXf))
                parts.Add(new SurfacePart(GodotCharacterHairBuilder.BuildCrowdHairMesh(isFemale), 0, headXf, null, hairCol.Value, 0f));
            var cullMinY = (hasChest && hasFullLegs) ? 0.24f : (hasChest && hasAnyLegs ? 0.80f : -1f);
            for (var i = 0; i < rawBody.Count; i++)
                parts.Insert(i, rawBody[i] with { BakedColor = skinCol, BootColor = bootsCol, CullCoreMinY = cullMinY });
            return BuildMergedArrayMesh(parts, armMode, out bottomY, out _, out _);
        }

        private static Color PickGarmentSlotColor(string name, Color shirt, Color pants, Color boots)
        {
            if (string.IsNullOrEmpty(name)) return shirt;
            if (name.StartsWith("G_Legs", StringComparison.OrdinalIgnoreCase)) return pants;
            if (name.StartsWith("G_Feet", StringComparison.OrdinalIgnoreCase)) return boots;
            if (name.StartsWith("G_Helmet", StringComparison.OrdinalIgnoreCase)) return boots.Lightened(0.10f);
            if (name.StartsWith("G_Hands", StringComparison.OrdinalIgnoreCase)) return boots.Lightened(0.06f);
            if (name.StartsWith("G_Cape", StringComparison.OrdinalIgnoreCase)) return new Color(0.24f, 0.27f, 0.22f);
            return shirt;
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
            if (TryLoadCachedAnimLibrary(glbPath, targetSkeletonPath, validSkeleton != null, out var cachedLib, out var cachePath))
                return cachedLib;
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
                if (added > 0) { SaveCachedResource(lib, cachePath); return lib; }
                return null;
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
            if (TryLoadCachedMesh(glbPath, armMode, out var cachedMesh, out bottomY, out boundsSize, out primaryMat, out var cachePath))
                return cachedMesh;
            bottomY = 0f; boundsSize = Vector3.One; primaryMat = null;
            var root = LoadScene(glbPath);
            if (root == null) return null;
            try
            {
                var mesh = ExtractStaticHumanoidMeshFromScene(root, armMode, out bottomY, out boundsSize, out primaryMat);
                if (mesh != null && !string.IsNullOrEmpty(cachePath)) { MemMeshCache[cachePath] = mesh; SaveCachedResource(mesh, cachePath); }
                return mesh;
            }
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
            TransformGeometry(verts, normals, part.Transform, armMode, part.OutwardInflateM, ref min, ref max);

            var isTrans = false; var hasTex = false;
            var key = armMode != 0 ? "tier1_single" : BuildMaterialKey(part.Material, out isTrans, out hasTex);
            if (!byKey.TryGetValue(key, out var b))
            {
                b = new SurfaceBucket { Material = part.Material, Transparent = isTrans, HasTexture = hasTex };
                byKey[key] = b; buckets.Add(b);
            }

            var uvs = src.Count > (int)Mesh.ArrayType.TexUV ? src[(int)Mesh.ArrayType.TexUV].AsVector2Array() : null;
            var uv2s = src.Count > (int)Mesh.ArrayType.TexUV2 ? src[(int)Mesh.ArrayType.TexUV2].AsVector2Array() : null;
            var cols = part.BakedColor.HasValue
                ? BuildBodyOrGarmentColors(verts, part.BakedColor.Value, part.BootColor)
                : (src.Count > (int)Mesh.ArrayType.Color ? src[(int)Mesh.ArrayType.Color].AsColorArray() : null);
            var idx = src.Count > (int)Mesh.ArrayType.Index ? src[(int)Mesh.ArrayType.Index].AsInt32Array() : null;
            if (part.CullCoreMinY >= 0f) idx = FilterUncoveredCoreIndices(verts, idx, part.CullCoreMinY);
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

        private static Color[] BuildBodyOrGarmentColors(Vector3[] verts, Color baseCol, Color? bootCol)
        {
            var arr = new Color[verts.Length];
            var hasBoot = bootCol.HasValue;
            var bc = bootCol ?? baseCol;
            for (var i = 0; i < verts.Length; i++)
                arr[i] = hasBoot && verts[i].Y < 0.21f ? bc : baseCol;
            return arr;
        }

        private static int[] FilterUncoveredCoreIndices(Vector3[] verts, int[] srcIdx, float minY)
        {
            var hasIdx = srcIdx != null && srcIdx.Length >= 3;
            var triCount = hasIdx ? srcIdx.Length / 3 : verts.Length / 3;
            var kept = new List<int>(triCount * 3);
            for (var t = 0; t < triCount; t++)
            {
                var i0 = hasIdx ? srcIdx[t * 3] : t * 3; var i1 = hasIdx ? srcIdx[t * 3 + 1] : t * 3 + 1; var i2 = hasIdx ? srcIdx[t * 3 + 2] : t * 3 + 2;
                if (IsCoveredCoreVert(verts[i0], minY) && IsCoveredCoreVert(verts[i1], minY) && IsCoveredCoreVert(verts[i2], minY)) continue;
                kept.Add(i0); kept.Add(i1); kept.Add(i2);
            }
            return kept.Count > 0 ? kept.ToArray() : srcIdx;
        }

        private static bool IsCoveredCoreVert(Vector3 v, float minY) =>
            v.Y > minY && v.Y < 1.32f && MathF.Abs(v.X) < 0.19f;

        private static void TransformGeometry(
            Vector3[] verts, Vector3[] normals, Transform3D xform, int armMode, float inflateM, ref Vector3 min, ref Vector3 max)
        {
            var isId = xform == Transform3D.Identity;
            var nBasis = isId ? Basis.Identity : xform.Basis.Inverse().Transposed();
            var hasNorm = normals != null && normals.Length == verts.Length;
            for (var v = 0; v < verts.Length; v++)
            {
                var p = isId ? verts[v] : xform * verts[v];
                var n = hasNorm ? (isId ? normals[v] : (nBasis * normals[v]).Normalized()) : Vector3.Up;
                if (inflateM > 0f && hasNorm) p += n * inflateM;
                if (armMode != 0) PoseHumanoidVertex(ref p, ref n, armMode);
                verts[v] = p;
                if (hasNorm) normals[v] = n;
                if (p.X < min.X) min.X = p.X; if (p.Y < min.Y) min.Y = p.Y; if (p.Z < min.Z) min.Z = p.Z;
                if (p.X > max.X) max.X = p.X; if (p.Y > max.Y) max.Y = p.Y; if (p.Z > max.Z) max.Z = p.Z;
            }
        }

        private static void PoseHumanoidVertex(ref Vector3 p, ref Vector3 n, int armMode)
        {
            if (armMode >= 2) armMode = 2 + ((armMode - 2) % 6);
            // 1. Distinct torso hunch, side tilt, yaw twist, and stride across 6 zombie modes (2..7).
            if (armMode >= 2)
            {
                if (p.Y < 0.88f)
                {
                    var lw = Math.Clamp((0.88f - p.Y) / 0.72f, 0f, 1f);
                    var dir = (armMode == 3 || armMode == 5 || armMode == 7) ? -1f : 1f;
                    var stride = (p.X >= 0f ? 0.24f : -0.20f) * dir * lw;
                    p.Z += armMode == 6 ? stride * 1.15f : (armMode == 4 ? stride * 0.65f : stride);
                    if (armMode == 4) { p.Y *= 0.89f; p.Z += MathF.Sin(lw * MathF.PI) * 0.10f; }
                    else if (armMode == 5 && p.X < 0f) p.Z -= 0.14f * lw;
                }
                else if (p.Y > 0.90f)
                {
                    var tw = Math.Clamp((p.Y - 0.90f) / 0.76f, 0f, 1f);
                    var hunch = armMode switch { 2 => 0.22f, 3 => 0.26f, 4 => 0.42f, 5 => 0.24f, 6 => 0.44f, 7 => 0.28f, _ => 0.24f };
                    RotateAroundX(ref p, ref n, new Vector3(0f, 0.90f, 0f), hunch * tw);
                    if (armMode == 3) RotateAroundY(ref p, ref n, new Vector3(0f, p.Y, 0f), 0.26f * tw);
                    else if (armMode == 4) { p.Y -= 0.11f * tw; RotateAroundY(ref p, ref n, new Vector3(0f, p.Y, 0f), -0.10f * tw); }
                    else if (armMode == 5) RotateAroundZ(ref p, ref n, new Vector3(0f, 0.90f, 0f), 0.18f * tw);
                    else if (armMode == 7) RotateAroundZ(ref p, ref n, new Vector3(0f, 0.90f, 0f), -0.16f * tw);
                }
            }
            else if (armMode == 1 && p.Y < 0.86f)
                p.Z += (p.X >= 0f ? 0.10f : -0.08f) * Math.Clamp((0.86f - p.Y) / 0.70f, 0f, 1f);

            // 2. FIRST fold wide 45-deg A-pose arms naturally DOWN & INWARD around Z so zero T/Y-pose wings remain!
            var absX = MathF.Abs(p.X);
            if (absX < 0.18f || p.Y < 0.54f || p.Y > 1.62f) return;
            var side = p.X >= 0f ? 1f : -1f;
            var w = Math.Clamp((absX - 0.18f) / 0.13f, 0f, 1f);
            var pivot = new Vector3(side * 0.16f, armMode == 4 ? 1.27f : 1.38f, armMode >= 2 ? 0.08f : 0f);

            var foldZ = armMode switch
            {
                1 => -side * 0.66f * w,
                2 => -side * 0.68f * w,                                 // Slouched Walker: both arms straight down
                3 => side > 0f ? -0.68f * w : 0.56f * w,                // Single-Arm Reacher: left down, right folded inward
                4 => -side * 0.74f * w,                                 // Crouched Stalker: narrow tucked chest
                5 => side > 0f ? -0.66f * w : 0.70f * w,                // Limping Drag-Leg: left dangling, right close
                6 => -side * 0.68f * w,                                 // Head-Down Charger: elbows tight against ribs
                7 => side > 0f ? -0.80f * w : 0.66f * w,                // Wounded Clutch: left wrapped across chest
                _ => -side * 0.66f * w
            };
            RotateAroundZ(ref p, ref n, pivot, foldZ);
            if (armMode == 1) { RotateAroundX(ref p, ref n, pivot, (side > 0f ? -0.22f : 0.18f) * w); return; }

            // 3. Author 6 unmistakable sagittal forward/back arm silhouettes (zero wide outstretched wings!).
            var pitchX = armMode switch
            {
                2 => (side > 0f ? -0.18f : 0.16f) * w,                  // Slouched Walker: relaxed hanging arms
                3 => (side > 0f ? 0.12f : -1.28f) * w,                  // Single-Arm Reacher: ONLY right arm straight forward
                4 => (side > 0f ? -0.56f : -0.44f) * w,                 // Crouched Stalker: tight tucked front
                5 => (side > 0f ? -0.10f : -0.82f) * w,                 // Limping Drag-Leg: left low dangle, right chest-bent
                6 => (side > 0f ? -0.64f : 0.48f) * w,                  // Head-Down Charger: tight runner pump
                7 => (side > 0f ? -0.58f : 0.28f) * w,                  // Wounded Clutch: left clutched, right trailing
                _ => -0.20f * w
            };
            RotateAroundX(ref p, ref n, pivot, pitchX);
            if (armMode == 7 && side > 0f) RotateAroundY(ref p, ref n, pivot, -0.42f * w);
            else if (armMode == 4) RotateAroundY(ref p, ref n, pivot, -side * 0.24f * w);
        }

        private static void RotateAroundZ(ref Vector3 p, ref Vector3 n, Vector3 pivot, float angle)
        {
            var c = MathF.Cos(angle); var s = MathF.Sin(angle); var r = p - pivot;
            p = pivot + new Vector3(r.X * c - r.Y * s, r.X * s + r.Y * c, r.Z);
            n = new Vector3(n.X * c - n.Y * s, n.X * s + n.Y * c, n.Z).Normalized();
        }

        private static void RotateAroundX(ref Vector3 p, ref Vector3 n, Vector3 pivot, float angle)
        {
            var c = MathF.Cos(angle); var s = MathF.Sin(angle); var r = p - pivot;
            p = pivot + new Vector3(r.X, r.Y * c - r.Z * s, r.Y * s + r.Z * c);
            n = new Vector3(n.X, n.Y * c - n.Z * s, n.Y * s + n.Z * c).Normalized();
        }

        private static void RotateAroundY(ref Vector3 p, ref Vector3 n, Vector3 pivot, float angle)
        {
            var c = MathF.Cos(angle); var s = MathF.Sin(angle); var r = p - pivot;
            p = pivot + new Vector3(r.X * c + r.Z * s, r.Y, -r.X * s + r.Z * c);
            n = new Vector3(n.X * c + n.Z * s, n.Y, -n.X * s + n.Z * c).Normalized();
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
