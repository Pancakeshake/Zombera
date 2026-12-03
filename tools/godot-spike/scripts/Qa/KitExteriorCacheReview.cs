// Check binary cache hits, atomic replacement and asset changes that retain both file size and timestamp.
using System;
using System.IO;
using Godot;

namespace Zombera.GodotSpike
{
    internal static class KitExteriorCacheReview
    {
        internal static void Check(GodotKitLibrary lib, string index, string directory)
        {
            var scratch = Path.Combine(directory, "cache-review-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            var name = lib.Entries[0].Name;
            var source = Path.Combine(scratch, "source.glb");
            File.Copy(Path.Combine(Path.GetDirectoryName(index), lib.Entries[0].File), source);
            var cache = new KitExteriorDiskCache(scratch, lib.ArchitectureFingerprint);
            if (cache.Load(source, name, out var first) != null || first == null) throw new InvalidDataException("Expected a cold exterior");
            var original = (ArrayMesh)lib.Exterior(0);
            cache.Save(first, original);
            if (cache.Load(source, name, out _) is not { } warm || warm.SurfaceGetArrayLen(0) != original.SurfaceGetArrayLen(0))
                throw new InvalidDataException("Saved exterior did not load");
            var stamp = File.GetLastWriteTimeUtc(source);
            string originalDigest;
            using (var portable = File.OpenRead(source)) originalDigest = KitModelRevision.Get(portable, false);
            using (var changed = File.Open(source, FileMode.Open, System.IO.FileAccess.ReadWrite))
            {
                changed.Position = changed.Length - 1;
                byte last = (byte)changed.ReadByte();
                changed.Position--;
                changed.WriteByte((byte)(last ^ 1));
            }
            File.SetLastWriteTimeUtc(source, stamp);
            using (var portable = File.OpenRead(source))
                if (KitModelRevision.Get(portable, false) == originalDigest) throw new InvalidDataException("Portable content key missed the change");
            if (cache.Load(source, name, out var revised) != null || revised == first) throw new InvalidDataException("Changed source retained a cached exterior");
            if (cache.Load(source, name + "-variant", out var named) != null || named == revised) throw new InvalidDataException("Kit names collided");
            var changedSidecar = new KitExteriorDiskCache(scratch, lib.ArchitectureFingerprint + "-different");
            if (changedSidecar.Load(source, name, out var other) != null || other == revised) throw new InvalidDataException("Architecture revision was ignored");
            using var incomplete = new ArrayMesh();
            if (ResourceSaver.Save(incomplete, revised) != Error.Ok || cache.Load(source, name, out _) != null)
                throw new InvalidDataException("An incomplete exterior was accepted");
            cache.Save(revised, original);
            if (cache.Load(source, name, out _) == null || Directory.GetFiles(scratch, "*.tmp.res").Length != 0)
                throw new InvalidDataException("Exterior cache did not replace a damaged entry");
        }
    }
}
