// GodotBoughtGlbLoader.cs — Shared runtime loader & normalized ArrayMesh/Node3D cache for all 33
// bought textured .glb assets under A:\Zombera\artifacts\orch\gamesim-assets\bought-assets\.
// Bakes full node hierarchy, ground-bottom pivot (Y=0), +Z facing, and metric height; disk-caches
// normalized .res meshes under worldsim-cache/bought-assets-norm-res/ (zero per-frame allocs).

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Godot;

namespace Zombera.GodotSpike
{
    public static class GodotBoughtGlbLoader
    {
        private static readonly Dictionary<string, ArrayMesh> NormalizedMeshCache = new(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> LoadedGlbKeys = new(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> FailedKeys = new(StringComparer.OrdinalIgnoreCase);

        public static int LoadedUniqueGlbCount => LoadedGlbKeys.Count;
        public static int TotalInstancesCreated { get; private set; }
        public static IReadOnlyCollection<string> LoadedKeys => LoadedGlbKeys;

        public static void ResetSessionStats()
        {
            TotalInstancesCreated = 0;
        }

        public static void ClearCache()
        {
            NormalizedMeshCache.Clear();
            LoadedGlbKeys.Clear();
            FailedKeys.Clear();
            TotalInstancesCreated = 0;
        }

        public static string ResolveGlbPath(ZomberaAssetPaths paths, string category, string id)
        {
            if (string.IsNullOrWhiteSpace(category) || string.IsNullOrWhiteSpace(id)) return "";
            var cat = category.Trim().ToLowerInvariant();
            var stem = id.Trim().ToLowerInvariant();
            if (!stem.EndsWith(".glb", StringComparison.OrdinalIgnoreCase)) stem += ".glb";

            string[] roots =
            {
                !string.IsNullOrEmpty(paths?.DataDir) ? Path.Combine(paths.DataDir, "gamesim-assets", "bought-assets") : "",
                !string.IsNullOrEmpty(paths?.RepoRoot) ? Path.Combine(paths.RepoRoot, "artifacts", "orch", "gamesim-assets", "bought-assets") : "",
                @"A:\Zombera\artifacts\orch\gamesim-assets\bought-assets"
            };
            for (var i = 0; i < roots.Length; i++)
            {
                if (string.IsNullOrEmpty(roots[i])) continue;
                var candidate = Path.Combine(roots[i], cat, stem);
                if (File.Exists(candidate)) return candidate;
            }
            return "";
        }

        public static bool TryGetNormalizedMesh(
            ZomberaAssetPaths paths, string category, string id, float targetHeightM,
            out ArrayMesh mesh, float yawDeg = 0f)
        {
            mesh = null;
            if (targetHeightM <= 0.005f) return false;
            var glbKey = $"{category.Trim().ToLowerInvariant()}/{id.Trim().ToLowerInvariant()}";
            var cacheKey = $"{glbKey}@{targetHeightM:F2}@{yawDeg:F0}";

            if (NormalizedMeshCache.TryGetValue(cacheKey, out var mem) && mem != null && mem.GetSurfaceCount() > 0)
            {
                LoadedGlbKeys.Add(glbKey);
                mesh = mem;
                return true;
            }
            if (FailedKeys.Contains(cacheKey)) return false;

            var glbPath = ResolveGlbPath(paths, category, id);
            if (string.IsNullOrEmpty(glbPath)) { FailedKeys.Add(cacheKey); return false; }

            var resPath = ComputeNormResPath(paths, glbKey, glbPath, targetHeightM, yawDeg);
            if (!string.IsNullOrEmpty(resPath) && File.Exists(resPath))
            {
                try
                {
                    var diskMesh = ResourceLoader.Load<ArrayMesh>(resPath, "", ResourceLoader.CacheMode.Ignore);
                    if (diskMesh != null && diskMesh.GetSurfaceCount() > 0)
                    {
                        NormalizedMeshCache[cacheKey] = diskMesh;
                        LoadedGlbKeys.Add(glbKey);
                        mesh = diskMesh;
                        return true;
                    }
                }
                catch { /* fall back to fresh GLB parse */ }
            }

            var baked = ParseAndNormalizeGlb(glbPath, targetHeightM, yawDeg);
            if (baked == null || baked.GetSurfaceCount() == 0)
            {
                FailedKeys.Add(cacheKey);
                return false;
            }

            SaveCachedRes(baked, resPath);
            NormalizedMeshCache[cacheKey] = baked;
            LoadedGlbKeys.Add(glbKey);
            mesh = baked;
            return true;
        }

        public static bool TryInstantiateNormalizedNode(
            ZomberaAssetPaths paths, string category, string id, float targetHeightM,
            out Node3D node, float yawDeg = 0f, bool castShadow = true)
        {
            node = null;
            if (!TryGetNormalizedMesh(paths, category, id, targetHeightM, out var mesh, yawDeg))
                return false;

            var root = new Node3D { Name = $"Glb_{id}" };
            var mi = new MeshInstance3D
            {
                Name = "Mesh",
                Mesh = mesh,
                CastShadow = castShadow
                    ? GeometryInstance3D.ShadowCastingSetting.On
                    : GeometryInstance3D.ShadowCastingSetting.Off
            };
            root.AddChild(mi);
            TotalInstancesCreated++;
            node = root;
            return true;
        }

        public static void RecordBatchInstances(int count)
        {
            if (count > 0) TotalInstancesCreated += count;
        }

        private static ArrayMesh ParseAndNormalizeGlb(string glbPath, float targetHeightM, float yawDeg)
        {
            var doc = new GltfDocument();
            var state = new GltfState();
            if (doc.AppendFromFile(glbPath, state) != Error.Ok) return null;
            var scene = doc.GenerateScene(state);
            if (scene == null) return null;

            try
            {
                var parts = new List<(MeshInstance3D Mi, Transform3D WorldXform)>(8);
                GatherMeshes(scene, Transform3D.Identity, parts);
                if (parts.Count == 0) return null;

                if (!TryComputeBounds(parts, out var min, out var max)) return null;
                var rawH = MathF.Max(0.01f, max.Y - min.Y);
                var scale = targetHeightM / rawH;
                var centerXZ = new Vector3((min.X + max.X) * 0.5f, min.Y, (min.Z + max.Z) * 0.5f);
                var rot = MathF.Abs(yawDeg) > 0.01f
                    ? new Basis(Vector3.Up, Mathf.DegToRad(yawDeg))
                    : Basis.Identity;
                var normBasis = rot * Basis.FromScale(new Vector3(scale, scale, scale));
                var normXform = new Transform3D(normBasis, -(normBasis * centerXZ));

                var dst = new ArrayMesh();
                for (var i = 0; i < parts.Count; i++)
                    AppendTransformedSurfaces(parts[i].Mi, normXform * parts[i].WorldXform, dst);
                return dst.GetSurfaceCount() > 0 ? dst : null;
            }
            catch
            {
                return null;
            }
            finally
            {
                scene.Free();
            }
        }

        private static void GatherMeshes(Node node, Transform3D parentXform, List<(MeshInstance3D, Transform3D)> list)
        {
            var cur = node is Node3D n3 ? parentXform * n3.Transform : parentXform;
            if (node is MeshInstance3D mi && mi.Mesh != null) list.Add((mi, cur));
            for (var i = 0; i < node.GetChildCount(); i++)
                GatherMeshes(node.GetChild(i), cur, list);
        }

        private static bool TryComputeBounds(
            List<(MeshInstance3D Mi, Transform3D WorldXform)> parts, out Vector3 min, out Vector3 max)
        {
            min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            var any = false;

            for (var p = 0; p < parts.Count; p++)
            {
                var (mi, xf) = parts[p];
                var src = mi.Mesh;
                for (var s = 0; s < src.GetSurfaceCount(); s++)
                {
                    var arr = src.SurfaceGetArrays(s);
                    if (arr == null || arr.Count < (int)Mesh.ArrayType.Max) continue;
                    var verts = arr[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                    if (verts == null || verts.Length == 0) continue;
                    for (var v = 0; v < verts.Length; v++)
                    {
                        var wp = xf * verts[v];
                        min = min.Min(wp);
                        max = max.Max(wp);
                        any = true;
                    }
                }
            }
            return any;
        }

        private static void AppendTransformedSurfaces(MeshInstance3D mi, Transform3D xf, ArrayMesh dst)
        {
            var src = mi.Mesh;
            var normalBasis = xf.Basis.Determinant() != 0f ? xf.Basis.Inverse().Transposed() : Basis.Identity;

            for (var s = 0; s < src.GetSurfaceCount(); s++)
            {
                var srcArr = src.SurfaceGetArrays(s);
                if (srcArr == null || srcArr.Count < (int)Mesh.ArrayType.Max) continue;
                var srcVerts = srcArr[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                if (srcVerts == null || srcVerts.Length == 0) continue;

                var dstVerts = new Vector3[srcVerts.Length];
                for (var v = 0; v < srcVerts.Length; v++) dstVerts[v] = xf * srcVerts[v];

                var clean = new Godot.Collections.Array();
                clean.Resize((int)Mesh.ArrayType.Max);
                clean[(int)Mesh.ArrayType.Vertex] = dstVerts;

                var normVar = srcArr[(int)Mesh.ArrayType.Normal];
                if (normVar.VariantType != Variant.Type.Nil)
                {
                    var srcNorms = normVar.AsVector3Array();
                    if (srcNorms != null && srcNorms.Length == srcVerts.Length)
                    {
                        var dstNorms = new Vector3[srcNorms.Length];
                        for (var n = 0; n < srcNorms.Length; n++)
                        {
                            var tn = normalBasis * srcNorms[n];
                            dstNorms[n] = tn.LengthSquared() > 1e-8f ? tn.Normalized() : Vector3.Up;
                        }
                        clean[(int)Mesh.ArrayType.Normal] = dstNorms;
                    }
                }

                CopySlot(srcArr, clean, Mesh.ArrayType.TexUV);
                CopySlot(srcArr, clean, Mesh.ArrayType.TexUV2);
                CopySlot(srcArr, clean, Mesh.ArrayType.Color);
                CopySlot(srcArr, clean, Mesh.ArrayType.Index);

                var surfIdx = dst.GetSurfaceCount();
                dst.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, clean);
                var mat = mi.GetActiveMaterial(s) ?? src.SurfaceGetMaterial(s);
                if (mat != null && dst.GetSurfaceCount() > surfIdx)
                    dst.SurfaceSetMaterial(surfIdx, mat);
            }
        }

        private static void CopySlot(Godot.Collections.Array src, Godot.Collections.Array dst, Mesh.ArrayType slot)
        {
            var val = src[(int)slot];
            if (val.VariantType != Variant.Type.Nil) dst[(int)slot] = val;
        }

        private static string ComputeNormResPath(
            ZomberaAssetPaths paths, string glbKey, string glbPath, float targetHeightM, float yawDeg)
        {
            if (!File.Exists(glbPath)) return "";
            var fi = new FileInfo(glbPath);
            var sig = $"norm1|{glbKey}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}|{targetHeightM:F3}|{yawDeg:F1}";
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sig))).ToLowerInvariant().Substring(0, 12);
            var cacheBase = !string.IsNullOrEmpty(paths?.WorldSimCacheDir)
                ? paths.WorldSimCacheDir
                : (Directory.Exists(@"A:\ZomberaTemp") ? @"A:\ZomberaTemp\worldsim-cache" : Path.GetTempPath());
            var safe = glbKey.Replace('/', '_');
            return Path.Combine(cacheBase, "bought-assets-norm-res", $"{safe}_{hash}.res");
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
                else if (File.Exists(tmp))
                    File.Delete(tmp);
            }
            catch { /* non-fatal cache save */ }
        }
    }
}
