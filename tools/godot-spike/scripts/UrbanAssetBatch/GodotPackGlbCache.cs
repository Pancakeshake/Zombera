// GodotPackGlbCache.cs — Lightweight cached GltfDocument loader for G59 (urban-packs) and
// G60 (prop-packs / interior-packs) .glb assets. Extracts static meshes once per session,
// seats every mesh bottom flush at Y=0 (XZ centered), sanitizes materials, tightens MultiMesh
// culling AABBs, and degrades cleanly.

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Godot;

namespace Zombera.GodotSpike
{
    public readonly record struct GroundedPackMesh(ArrayMesh Mesh, Aabb Bounds, string SourcePath);

    public static class GodotPackGlbCache
    {
        private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));
        private static readonly Dictionary<string, GroundedPackMesh> Cache = new(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> Failed = new(StringComparer.OrdinalIgnoreCase);

        public static int CachedMeshCount => Cache.Count;
        public static int CachedResCount { get; private set; }
        public static int LivePackGlbs { get; private set; }

        public static GroundedPackMesh? TryLoadFirstExisting(string packSubdir, string[] relGlbPaths, ZomberaAssetPaths paths = null)
        {
            if (relGlbPaths == null) return null;
            for (var i = 0; i < relGlbPaths.Length; i++)
            {
                var loaded = TryLoadGrounded(packSubdir, relGlbPaths[i], paths);
                if (loaded.HasValue) return loaded;
            }
            return null;
        }

        public static GroundedPackMesh? TryLoadGrounded(string packSubdir, string relGlbPath, ZomberaAssetPaths paths = null)
        {
            if (string.IsNullOrWhiteSpace(packSubdir) || string.IsNullOrWhiteSpace(relGlbPath)) return null;
            var fullPath = ResolveGlbPath(packSubdir, relGlbPath, paths);
            return string.IsNullOrEmpty(fullPath) ? null : TryLoadGroundedByFullPath(fullPath, paths);
        }

        public static GroundedPackMesh? TryLoadGroundedByFullPath(string fullPath, ZomberaAssetPaths paths = null)
        {
            if (string.IsNullOrWhiteSpace(fullPath) || !File.Exists(fullPath)) return null;
            var normalized = Path.GetFullPath(fullPath);
            if (Cache.TryGetValue(normalized, out var cached)) return cached;
            if (Failed.Contains(normalized)) return null;

            var resPath = ComputeResPath(paths, normalized);
            if (TryLoadDiskRes(resPath, normalized, out var diskEntry)) return diskEntry;

            var mesh = ParseAndGroundGlb(normalized, out var bounds);
            if (mesh == null || mesh.GetSurfaceCount() == 0) { Failed.Add(normalized); return null; }

            var entry = new GroundedPackMesh(mesh, bounds, normalized);
            SaveCachedRes(mesh, resPath);
            Cache[normalized] = entry;
            LivePackGlbs++;
            return entry;
        }

        public static bool IsGroundedAtOrigin(Aabb bounds, float toleranceM = 0.03f) =>
            MathF.Abs(bounds.Position.Y) <= toleranceM && bounds.Size.Y > 0.005f;

        public static MultiMesh CreateGroundedBatch(
            Node3D parent, string name, GroundedPackMesh asset, int capacity, out MultiMeshInstance3D instance) =>
            CreateGroundedBatch(parent, name, asset, capacity, useColors: false, visibilityRangeEndM: 0f, out instance);

        public static MultiMesh CreateGroundedBatch(
            Node3D parent, string name, GroundedPackMesh asset, int capacity,
            bool useColors, float visibilityRangeEndM, out MultiMeshInstance3D instance)
        {
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = useColors,
                InstanceCount = Math.Max(1, capacity),
                VisibleInstanceCount = 0,
                Mesh = asset.Mesh
            };
            RenderingServer.MultimeshSetCustomAabb(mm.GetRid(), WorldBoundsAabb);
            instance = new MultiMeshInstance3D
            {
                Name = name,
                Multimesh = mm,
                CustomAabb = WorldBoundsAabb,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            };
            ApplyVisibilityRange(instance, visibilityRangeEndM);
            parent.AddChild(instance);
            return mm;
        }

        public static void FinalizeGroundedBatch(
            MultiMesh mm, MultiMeshInstance3D instance, Aabb meshBounds, int visibleCount, float visibilityRangeEndM = 0f)
        {
            if (mm == null) return;
            var clamped = Math.Clamp(visibleCount, 0, mm.InstanceCount);
            mm.VisibleInstanceCount = clamped;
            var aabb = clamped > 0 ? ComputeTightMultiMeshAabb(mm, meshBounds, clamped) : WorldBoundsAabb;
            RenderingServer.MultimeshSetCustomAabb(mm.GetRid(), aabb);
            if (instance != null && GodotObject.IsInstanceValid(instance))
            {
                instance.CustomAabb = aabb;
                if (visibilityRangeEndM > 0f) ApplyVisibilityRange(instance, visibilityRangeEndM);
            }
        }

        public static Vector3 ComputeFitScale(Aabb bounds, Vector3 targetSizeM, float minScale = 0.01f, float maxScale = 12f) =>
            new(Math.Clamp(targetSizeM.X / MathF.Max(0.02f, bounds.Size.X), minScale, maxScale),
                Math.Clamp(targetSizeM.Y / MathF.Max(0.02f, bounds.Size.Y), minScale, maxScale),
                Math.Clamp(targetSizeM.Z / MathF.Max(0.02f, bounds.Size.Z), minScale, maxScale));

        public static Vector3 ComputeUniformHeightScale(Aabb bounds, float targetHeightM, float minScale = 0.01f, float maxScale = 12f)
        {
            var s = Math.Clamp(targetHeightM / MathF.Max(0.02f, bounds.Size.Y), minScale, maxScale);
            return new Vector3(s, s, s);
        }

        public static void ClearCache() { Cache.Clear(); Failed.Clear(); CachedResCount = 0; LivePackGlbs = 0; }

        private static bool TryLoadDiskRes(string resPath, string fullPath, out GroundedPackMesh entry)
        {
            entry = default;
            if (string.IsNullOrEmpty(resPath) || !File.Exists(resPath)) return false;
            try
            {
                var diskMesh = ResourceLoader.Load<ArrayMesh>(resPath, "", ResourceLoader.CacheMode.Ignore);
                if (diskMesh == null || diskMesh.GetSurfaceCount() == 0) return false;
                entry = new GroundedPackMesh(diskMesh, diskMesh.GetAabb(), fullPath);
                Cache[fullPath] = entry;
                CachedResCount++;
                return true;
            }
            catch { return false; }
        }

        private static void ApplyVisibilityRange(GeometryInstance3D instance, float visibilityRangeEndM)
        {
            if (instance == null || visibilityRangeEndM <= 0f) return;
            instance.VisibilityRangeEnd = visibilityRangeEndM;
            instance.VisibilityRangeEndMargin = MathF.Min(25f, visibilityRangeEndM * 0.12f);
            instance.VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled;
        }

        private static Aabb ComputeTightMultiMeshAabb(MultiMesh mm, Aabb meshBounds, int count)
        {
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            var lo = meshBounds.Position;
            var hi = meshBounds.End;
            for (var i = 0; i < count; i++)
            {
                var xf = mm.GetInstanceTransform(i);
                ExpandTransformedBounds(xf, lo, hi, ref min, ref max);
            }
            var pad = new Vector3(0.5f, 0.5f, 0.5f);
            min -= pad;
            max += pad;
            return new Aabb(min, (max - min).Max(Vector3.One));
        }

        private static void ExpandTransformedBounds(Transform3D xf, Vector3 lo, Vector3 hi, ref Vector3 min, ref Vector3 max)
        {
            var c0 = xf * new Vector3(lo.X, lo.Y, lo.Z);
            var c1 = xf * new Vector3(hi.X, lo.Y, lo.Z);
            var c2 = xf * new Vector3(lo.X, hi.Y, lo.Z);
            var c3 = xf * new Vector3(hi.X, hi.Y, lo.Z);
            var c4 = xf * new Vector3(lo.X, lo.Y, hi.Z);
            var c5 = xf * new Vector3(hi.X, lo.Y, hi.Z);
            var c6 = xf * new Vector3(lo.X, hi.Y, hi.Z);
            var c7 = xf * new Vector3(hi.X, hi.Y, hi.Z);
            min = min.Min(c0).Min(c1).Min(c2).Min(c3).Min(c4).Min(c5).Min(c6).Min(c7);
            max = max.Max(c0).Max(c1).Max(c2).Max(c3).Max(c4).Max(c5).Max(c6).Max(c7);
        }

        // Cache key is deterministic from source file size + mtime; grounding has no target-height dimension.
        private static string ComputeResPath(ZomberaAssetPaths paths, string fullPath)
        {
            if (!File.Exists(fullPath)) return "";
            var fi = new FileInfo(fullPath);
            var sig = $"packnorm1|{fullPath}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}";
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sig))).ToLowerInvariant().Substring(0, 12);
            var cacheBase = !string.IsNullOrEmpty(paths?.WorldSimCacheDir)
                ? paths.WorldSimCacheDir
                : (Directory.Exists(@"A:\ZomberaTemp") ? @"A:\ZomberaTemp\worldsim-cache" : Path.GetTempPath());
            var safe = Path.GetFileNameWithoutExtension(fullPath);
            return Path.Combine(cacheBase, "pack-assets-norm-res", $"{safe}_{hash}.res");
        }

        private static void SaveCachedRes(ArrayMesh mesh, string cachePath)
        {
            if (mesh == null || string.IsNullOrEmpty(cachePath)) return;
            try
            {
                var dir = Path.GetDirectoryName(cachePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var tmp = $"{cachePath}.{System.Environment.ProcessId}.tmp.res";
                if (ResourceSaver.Save(mesh, tmp) == Error.Ok && File.Exists(tmp))
                    File.Move(tmp, cachePath, overwrite: true);
                else if (File.Exists(tmp)) File.Delete(tmp);
            }
            catch { /* non-fatal cache save */ }
        }

        private static string ResolveGlbPath(string packSubdir, string relGlbPath, ZomberaAssetPaths paths)
        {
            var cleanRel = relGlbPath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
            var subdirs = packSubdir.Equals("interior-packs", StringComparison.OrdinalIgnoreCase)
                ? new[] { "interior-packs", "prop-packs" } : new[] { packSubdir };
            foreach (var root in EnumerateAssetRoots(paths))
                for (var s = 0; s < subdirs.Length; s++)
                {
                    var cand = Path.Combine(root, subdirs[s], cleanRel);
                    if (File.Exists(cand)) return Path.GetFullPath(cand);
                }
            return "";
        }

        private static IEnumerable<string> EnumerateAssetRoots(ZomberaAssetPaths paths)
        {
            if (!string.IsNullOrWhiteSpace(paths?.DataDir))
            {
                yield return paths.DataDir;
                yield return Path.Combine(paths.DataDir, "gamesim-assets");
            }
            if (!string.IsNullOrWhiteSpace(paths?.RepoRoot))
                yield return Path.Combine(paths.RepoRoot, "artifacts", "orch", "gamesim-assets");
            var envRoot = System.Environment.GetEnvironmentVariable("ZOMBERA_REPO_ROOT");
            if (!string.IsNullOrWhiteSpace(envRoot))
                yield return Path.Combine(envRoot, "artifacts", "orch", "gamesim-assets");
            yield return @"A:\Zombera\artifacts\orch\gamesim-assets";
        }

        private static ArrayMesh ParseAndGroundGlb(string glbPath, out Aabb groundedBounds)
        {
            groundedBounds = new Aabb(Vector3.Zero, Vector3.One);
            var doc = new GltfDocument();
            var state = new GltfState();
            if (doc.AppendFromFile(glbPath, state) != Error.Ok) return null;
            var scene = doc.GenerateScene(state);
            if (scene == null) return null;

            try
            {
                var surfaces = new List<(Vector3[] Verts, Godot.Collections.Array Arrays, Material Mat)>(4);
                var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                CollectTransformedSurfaces(scene, Transform3D.Identity, surfaces, ref min, ref max);
                if (surfaces.Count == 0 || min.X > max.X) return null;

                var shift = new Vector3(-0.5f * (min.X + max.X), -min.Y, -0.5f * (min.Z + max.Z));
                var dst = new ArrayMesh();
                for (var i = 0; i < surfaces.Count; i++)
                {
                    var (verts, arr, mat) = surfaces[i];
                    for (var v = 0; v < verts.Length; v++) verts[v] += shift;
                    arr[(int)Mesh.ArrayType.Vertex] = verts;
                    var surfIdx = dst.GetSurfaceCount();
                    dst.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arr);
                    if (mat != null && dst.GetSurfaceCount() > surfIdx)
                        dst.SurfaceSetMaterial(surfIdx, SanitizeMaterial(mat, arr));
                }
                groundedBounds = dst.GetAabb();
                return dst;
            }
            finally { scene.Free(); }
        }

        private static void CollectTransformedSurfaces(
            Node node, Transform3D parentXf,
            List<(Vector3[] Verts, Godot.Collections.Array Arrays, Material Mat)> dst,
            ref Vector3 min, ref Vector3 max)
        {
            var cur = node is Node3D n3 ? parentXf * n3.Transform : parentXf;
            if (node is MeshInstance3D mi && mi.Mesh != null)
                AppendMeshSurfaces(mi, cur, dst, ref min, ref max);
            for (var c = 0; c < node.GetChildCount(); c++)
                CollectTransformedSurfaces(node.GetChild(c), cur, dst, ref min, ref max);
        }

        private static void AppendMeshSurfaces(
            MeshInstance3D mi, Transform3D cur,
            List<(Vector3[] Verts, Godot.Collections.Array Arrays, Material Mat)> dst,
            ref Vector3 min, ref Vector3 max)
        {
            var normBasis = cur.Basis.Inverse().Transposed();
            for (var s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
            {
                var srcArr = mi.Mesh.SurfaceGetArrays(s);
                if (srcArr == null || srcArr.Count < (int)Mesh.ArrayType.Max) continue;
                var srcVerts = srcArr[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                if (srcVerts == null || srcVerts.Length == 0) continue;

                var verts = new Vector3[srcVerts.Length];
                for (var v = 0; v < srcVerts.Length; v++)
                {
                    var wp = cur * srcVerts[v];
                    verts[v] = wp;
                    min = min.Min(wp); max = max.Max(wp);
                }

                var clean = new Godot.Collections.Array();
                clean.Resize((int)Mesh.ArrayType.Max);
                clean[(int)Mesh.ArrayType.Vertex] = verts;
                TransformNormals(srcArr, clean, normBasis);
                CopySlot(srcArr, clean, Mesh.ArrayType.TexUV);
                CopySlot(srcArr, clean, Mesh.ArrayType.Color);
                CopySlot(srcArr, clean, Mesh.ArrayType.Index);
                dst.Add((verts, clean, mi.GetActiveMaterial(s) ?? mi.Mesh.SurfaceGetMaterial(s)));
            }
        }

        private static void TransformNormals(Godot.Collections.Array src, Godot.Collections.Array dst, Basis normBasis)
        {
            if (src[(int)Mesh.ArrayType.Normal].VariantType == Variant.Type.Nil) return;
            var srcN = src[(int)Mesh.ArrayType.Normal].AsVector3Array();
            if (srcN == null || srcN.Length == 0) return;
            var outN = new Vector3[srcN.Length];
            for (var i = 0; i < srcN.Length; i++)
            {
                var n = normBasis * srcN[i];
                outN[i] = n.LengthSquared() > 1e-6f ? n.Normalized() : Vector3.Up;
            }
            dst[(int)Mesh.ArrayType.Normal] = outN;
        }

        private static void CopySlot(Godot.Collections.Array src, Godot.Collections.Array dst, Mesh.ArrayType slot)
        {
            var val = src[(int)slot];
            if (val.VariantType != Variant.Type.Nil) dst[(int)slot] = val;
        }

        private static Material SanitizeMaterial(Material mat, Godot.Collections.Array arrays)
        {
            if (mat is not StandardMaterial3D sm) return mat;
            var dup = (StandardMaterial3D)sm.Duplicate();
            if (dup.NormalEnabled && arrays[(int)Mesh.ArrayType.Tangent].VariantType == Variant.Type.Nil)
                dup.NormalEnabled = false;
            if (dup.RoughnessTexture == null) dup.Roughness = Math.Clamp(dup.Roughness, 0.38f, 0.90f);
            dup.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
            return dup;
        }
    }
}
