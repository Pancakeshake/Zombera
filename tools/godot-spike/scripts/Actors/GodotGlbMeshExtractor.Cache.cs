// GodotGlbMeshExtractor.Cache.cs — Atomic, self-invalidating native Godot .res binary cache
// for heavy runtime GLB extractions (14.4 MB clips_zombie_combat.glb, 4.9 MB clips_ual_combat.glb,
// 10 vehicle GLBs, and static humanoid meshes) to achieve sub-3s warm startup (EXP-025).

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Godot;

namespace Zombera.GodotSpike
{
    public static partial class GodotGlbMeshExtractor
    {
        private const string GlbCacheVersion = "GLBCACHE-v1";
        private static readonly Dictionary<string, ArrayMesh> MemMeshCache = new(StringComparer.OrdinalIgnoreCase);

        private static bool IsGlbCacheDisabled() =>
            string.Equals(System.Environment.GetEnvironmentVariable("ZOMBERA_DISABLE_WORLDSIM_CACHE"), "1", StringComparison.Ordinal);

        private static string ResolveGlbCachePath(string prefix, string glbPath, string extraKey)
        {
            if (IsGlbCacheDisabled() || string.IsNullOrWhiteSpace(glbPath) || !File.Exists(glbPath)) return null;
            var fi = new FileInfo(glbPath);
            var payload = string.Join("|", GlbCacheVersion, prefix, Path.GetFullPath(glbPath).ToLowerInvariant(), fi.Length, fi.LastWriteTimeUtc.Ticks, extraKey ?? "");
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant().Substring(0, 16);
            var root = Directory.Exists(@"A:\ZomberaTemp")
                ? Path.Combine(@"A:\ZomberaTemp", "worldsim-cache")
                : Path.Combine(Path.GetTempPath(), "zombera-worldsim-cache");
            return Path.Combine(root, $"{prefix}-{hash}.res");
        }

        private static bool TryLoadCachedAnimLibrary(string glbPath, string targetSkeletonPath, bool hasValidSkeleton, out AnimationLibrary lib, out string cachePath)
        {
            lib = null;
            cachePath = ResolveGlbCachePath("anim", glbPath, $"{targetSkeletonPath}|{hasValidSkeleton}");
            if (string.IsNullOrEmpty(cachePath) || !File.Exists(cachePath)) return false;
            try
            {
                var loaded = ResourceLoader.Load<AnimationLibrary>(cachePath, "", ResourceLoader.CacheMode.Ignore);
                if (loaded != null && loaded.GetAnimationList().Count > 0) { lib = loaded; return true; }
            }
            catch { }
            return false;
        }

        private static void SaveCachedResource(Resource res, string cachePath)
        {
            if (res == null || string.IsNullOrEmpty(cachePath)) return;
            var dir = Path.GetDirectoryName(cachePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmpPath = $"{cachePath}.{System.Environment.ProcessId}.{Guid.NewGuid():N}.tmp.res";
            try
            {
                if (ResourceSaver.Save(res, tmpPath) == Error.Ok && File.Exists(tmpPath))
                    File.Move(tmpPath, cachePath, overwrite: true);
                else if (File.Exists(tmpPath)) File.Delete(tmpPath);
            }
            catch { try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { } }
        }

        private static bool TryLoadCachedMesh(
            string glbPath, int armMode, out ArrayMesh mesh, out float bottomY, out Vector3 boundsSize, out StandardMaterial3D primaryMat, out string cachePath)
        {
            mesh = null; bottomY = 0f; boundsSize = Vector3.One; primaryMat = null;
            cachePath = ResolveGlbCachePath("mesh", glbPath, armMode.ToString());
            if (string.IsNullOrEmpty(cachePath)) return false;
            if (MemMeshCache.TryGetValue(cachePath, out var mem) && mem != null)
            {
                mesh = mem; PopulateMeshMeta(mesh, out bottomY, out boundsSize, out primaryMat);
                return true;
            }
            if (!File.Exists(cachePath)) return false;
            try
            {
                var loaded = ResourceLoader.Load<ArrayMesh>(cachePath, "", ResourceLoader.CacheMode.Ignore);
                if (loaded != null && loaded.GetSurfaceCount() > 0)
                {
                    MemMeshCache[cachePath] = loaded;
                    mesh = loaded; PopulateMeshMeta(mesh, out bottomY, out boundsSize, out primaryMat);
                    return true;
                }
            }
            catch { }
            return false;
        }

        private static void PopulateMeshMeta(ArrayMesh mesh, out float bottomY, out Vector3 boundsSize, out StandardMaterial3D primaryMat)
        {
            var aabb = mesh.GetAabb();
            bottomY = aabb.Position.Y;
            boundsSize = aabb.Size;
            primaryMat = null;
            for (var s = 0; s < mesh.GetSurfaceCount(); s++)
            {
                if (mesh.SurfaceGetMaterial(s) is StandardMaterial3D std) { primaryMat = std; break; }
            }
        }
    }
}
