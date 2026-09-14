// TerrainSnapshotIO.cs
// Path resolution, gzip payload IO and hashing for terrain paint snapshots.
// Snapshots live outside Assets/ (artifacts/terrain-snapshots/<label>/) so Unity never imports them.

using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace Zombera.Editor.TerrainSnapshot
{
    internal static class TerrainSnapshotIO
    {
        internal const string FolderName = "terrain-snapshots";
        internal const string ArtifactsFolder = "artifacts";
        internal const string ManifestFile = "manifest.json";

        internal static string ProjectRoot
        {
            get
            {
                var parent = Directory.GetParent(Application.dataPath);
                return parent != null ? parent.FullName : Application.dataPath;
            }
        }

        internal static string RootDir => Path.Combine(ProjectRoot, ArtifactsFolder, FolderName);

        internal static string MarkersDir => Path.Combine(ProjectRoot, ArtifactsFolder, "terrain-markers");

        internal static string SnapshotDir(string label) => Path.Combine(RootDir, label);

        internal static string ManifestPath(string dir) => Path.Combine(dir, ManifestFile);

        internal static string AlphaPath(string dir, string terrainName) => Path.Combine(dir, terrainName + ".alpha.gz");

        internal static string HeightPath(string dir, string terrainName) => Path.Combine(dir, terrainName + ".height.gz");

        internal static string DeltaImagePath(string dir, string terrainName) => Path.Combine(dir, terrainName + "_delta.png");

        internal static void EnsureDirectory(string path)
        {
            if (!Directory.Exists(path))
                Directory.CreateDirectory(path);
        }

        internal static void ResetDirectory(string path)
        {
            if (Directory.Exists(path))
                Directory.Delete(path, true);
            EnsureDirectory(path);
        }

        internal static void WriteText(string path, string text)
        {
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }

        internal static void WriteAllBytes(string path, byte[] data)
        {
            File.WriteAllBytes(path, data);
        }

        internal static string ReadTextIfExists(string path)
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }

        internal static void WriteGzip(string path, byte[] data)
        {
            using var file = File.Create(path);
            using var gzip = new GZipStream(file, System.IO.Compression.CompressionLevel.Fastest);
            gzip.Write(data, 0, data.Length);
        }

        internal static byte[] ReadGzip(string path)
        {
            if (!File.Exists(path))
                return null;

            using var file = File.OpenRead(path);
            using var gzip = new GZipStream(file, CompressionMode.Decompress);
            using var output = new MemoryStream();
            gzip.CopyTo(output);
            return output.ToArray();
        }

        internal static string HashBytes(byte[] data)
        {
            using var sha = SHA256.Create();
            return ToHex(sha.ComputeHash(data));
        }

        internal static string HashStrings(params string[] values)
        {
            using var sha = SHA256.Create();
            var joined = string.Join("|", values);
            return ToHex(sha.ComputeHash(Encoding.UTF8.GetBytes(joined)));
        }

        private static string ToHex(byte[] hash)
        {
            var builder = new StringBuilder(hash.Length * 2);
            foreach (var value in hash)
                builder.Append(value.ToString("x2"));
            return builder.ToString();
        }
    }
}
