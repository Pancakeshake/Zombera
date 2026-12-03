// Store the one-surface render mesh when a district first asks for its detailed exterior.
using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed class KitExteriorDiskCache
    {
        private readonly string _directory, _signature;
        private bool? _useFileIdentity;
        private long _readTicks;
        internal int Hits { get; private set; }
        internal int Saves { get; private set; }
        internal long ReadMs => _readTicks * 1000 / Stopwatch.Frequency;

        internal KitExteriorDiskCache(string directory, string architecture)
        {
            _directory = directory;
            _signature = "kit-exterior-v5|" + Engine.GetVersionInfo()["hash"].AsString() + "|" + BuilderSignature() +
                "|" + architecture + "|" + StorefrontLettering.MetricFingerprint;
        }

        private static string BuilderSignature()
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (var file in new[] { "GodotKitLibrary.cs", "GodotKitLibrary.Lod.cs", "StorefrontLettering.cs", "KitDoorNotices.cs", "KitNoticeBacking.cs" })
            {
                var path = ProjectSettings.GlobalizePath("res://scripts/World/" + file);
                if (!File.Exists(path)) return typeof(GodotKitLibrary).Module.ModuleVersionId.ToString();
                hash.AppendData(File.ReadAllBytes(path));
            }
            return Convert.ToHexString(hash.GetHashAndReset());
        }

        private string ResolvePath(string model, string name)
        {
            using var input = File.OpenRead(model);
            _useFileIdentity ??= KitModelRevision.SupportsLocalIdentity(model);
            string revision = KitModelRevision.Get(input, _useFileIdentity.Value);
            var key = Encoding.UTF8.GetBytes(_signature + "|" + name + "|" + revision);
            return Path.Combine(_directory, "ext-" + Convert.ToHexString(SHA256.HashData(key)) + ".res");
        }

        internal ArrayMesh Load(string model, string name, out string path)
        {
            path = null;
            long start = Stopwatch.GetTimestamp();
            try
            {
                path = ResolvePath(model, name);
                if (!File.Exists(path)) return null;
                var mesh = ResourceLoader.Load(path, "ArrayMesh", ResourceLoader.CacheMode.Ignore) as ArrayMesh;
                if (mesh == null || mesh.GetSurfaceCount() == 0) return null;
                Hits++;
                return mesh;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
            finally { _readTicks += Stopwatch.GetTimestamp() - start; }
        }

        internal void Save(string path, ArrayMesh mesh)
        {
            if (path == null || mesh == null || mesh.GetSurfaceCount() == 0) return;
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp.res";
            try
            {
                Directory.CreateDirectory(_directory);
                if (ResourceSaver.Save(mesh, tmp) != Error.Ok) return;
                File.Move(tmp, path, overwrite: true);
                Saves++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            finally
            {
                try { File.Delete(tmp); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
    }
}
