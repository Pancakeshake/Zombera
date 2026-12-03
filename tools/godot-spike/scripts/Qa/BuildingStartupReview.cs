// Time the player's complete building load on occupied lots with the active world's terrain and cache.
using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    public partial class BuildingStartupReview : Node
    {
        public override void _Ready()
        {
            var args = OS.GetCmdlineUserArgs();
            int verify = Array.IndexOf(args, "--verify-kit-architecture");
            if (verify < 0) return;
            SetProcess(false);
            try
            {
                var paths = ZomberaWorldLocator.Resolve();
                var lib = new GodotKitLibrary(paths.KitIndexPath);
                int doors = 0;
                for (int i = 0; i < lib.Count; i++) doors += lib.VerifyArchitectureAgainstMesh(i);
                if (Array.IndexOf(args, "--verify-saved-exteriors") >= 0)
                    KitExteriorCacheReview.Check(lib, paths.KitIndexPath, Path.GetDirectoryName(Path.GetFullPath(args[verify + 1])));
                int lotCases = Array.IndexOf(args, "--verify-lot-index") >= 0 ? GodotKitBuildingStreamer.VerifyLotIndexCases() : 0;
                File.WriteAllText(args[verify + 1], JsonSerializer.Serialize(new {
                    kits = lib.Count, doors, lotCases, exactBounds = true, exactEntrances = true, lib.ArchitectureFingerprint, paths.KitIndexPath }));
                GetTree().Quit();
            }
            catch (Exception e) { GD.PushError(e.ToString()); GetTree().Quit(1); }
        }

        public override void _Process(double delta)
        {
            var main = GetParent<ZomberaMain>();
            if (main.WorldScene == null || main.Subsystems?.WorldBuilder is not ZomberaSceneBuilder world ||
                world.BuildingKits == null) return;
            SetProcess(false);
            try
            {
                var args = OS.GetCmdlineUserArgs();
                var outPath = Array.IndexOf(args, "--building-startup-output");
                var output = args[outPath + 1];
                var paths = ZomberaWorldLocator.Resolve();
                var data = GodotWorldSceneData.Load(paths.SceneJsonPath);
                var positions = JsonSerializer.Deserialize<float[][]>(File.ReadAllText(args[outPath + 2]));
                var runs = new object[positions.Length];
                for (int i = 0; i < runs.Length; i++)
                {
                    var stage = new Node3D();
                    AddChild(stage);
                    var pos = positions[i];
                    Vector2? next = pos.Length == 4 ? new Vector2(pos[2], pos[3]) : null;
                    runs[i] = world.MeasureBuildingStartup(stage, paths, data, new Vector2(pos[0], pos[1]), next,
                        Array.IndexOf(args, "--measure-lot-index") >= 0);
                    stage.Free();
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                }
                var lib = new GodotKitLibrary(paths.KitIndexPath);
                var catalog = new KitArchMeta[lib.Count];
                var timer = Stopwatch.StartNew();
                long start = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < catalog.Length; i++) catalog[i] = lib.GetArchMeta(i);
                var catalogMs = timer.Elapsed.TotalMilliseconds;
                long catalogBytes = GC.GetAllocatedBytesForCurrentThread() - start;
                File.WriteAllText(output, JsonSerializer.Serialize(new { runs, catalogMs, catalogBytes, catalog }));
                GetTree().Quit();
            }
            catch (Exception e) { GD.PushError(e.ToString()); GetTree().Quit(1); }
        }
    }

    public sealed partial class GodotKitLibrary
    {
        internal int VerifyArchitectureAgainstMesh(int kit)
        {
            var actual = GetArchMeta(kit);
            var original = ExtractArchMeta(Exterior(kit));
            if (GroundFloors.TryGetValue(Entries[kit].Name, out var floor) && floor.Doors is { Length: > 0 } authored)
                original = original with { ExteriorDoors = Array.ConvertAll(authored, d =>
                    new KitDoorSlot(d.X, d.Y, d.Z, d.Nx, d.Nz, d.Width)) };
            if ((original with { ExteriorDoors = actual.ExteriorDoors }) != actual ||
                !original.ExteriorDoors.AsSpan().SequenceEqual(actual.ExteriorDoors))
                throw new InvalidDataException($"Kit architecture differs from the full mesh for {Entries[kit].Name}");
            return actual.ExteriorDoors.Length;
        }
    }

    public sealed partial class ZomberaSceneBuilder
    {
        internal object MeasureBuildingStartup(Node3D stage, ZomberaAssetPaths paths, GodotWorldSceneData data, Vector2 focus, Vector2? next, bool testIndex)
        {
            var sample = new ZomberaSceneBuilder { _terrain = _terrain, _scene = _scene };
            long start = GC.GetAllocatedBytesForCurrentThread();
            var timer = Stopwatch.StartNew();
            sample.BuildKitBuildings(stage, _scene, paths, data, focus);
            double ms = timer.Elapsed.TotalMilliseconds;
            long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            int detailedKits = sample._kits.LoadedKitCount, buildings = sample.RenderedBuildingCount;
            object route = null;
            if (next.HasValue)
            {
                var initial = sample._kits.ReviewDistrict();
                start = GC.GetAllocatedBytesForCurrentThread();
                timer.Restart();
                sample._kits.Update(next.Value);
                double moveMs = timer.Elapsed.TotalMilliseconds;
                long moveBytes = GC.GetAllocatedBytesForCurrentThread() - start;
                route = new { initial, moved = sample._kits.ReviewDistrict(), moveMs, moveBytes };
            }
            var index = testIndex ? sample._kits.MeasureLotIndex() : null;
            return new { x = focus.X, z = focus.Y, ms, bytes, buildings, detailedKits, tiers = sample._kits.DistantInstances, route, index };
        }
    }
}
