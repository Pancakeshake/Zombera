// Checks how the public walkable-height sampler combines a streamed tile with landscaping edits.
using System;
using Godot;
using Zombera.Landscaping;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    internal static class GodotWalkableTerrainEditSmoke
    {
        internal static (bool Ok, string Detail) Run(Node3D host)
        {
            const float rawY = 8f, tileY = 14f;
            var raw = FlatTerrain(rawY);
            var sampler = new GodotWalkableSurfaceSampler();
            var world = new Node3D();
            host.AddChild(world);
            try
            {
                // The production index discovers streamed tiles by name under TerrainAndWater.
                world.GlobalTransform = Transform3D.Identity;
                var root = new GodotTerrainContactMap { Name = "TerrainAndWater" };
                world.AddChild(root);
                using var mesh = GodotTerrainAndWaterBuilder.BuildTerrainGrid(FlatTerrain(tileY), 0f, 0f,
                    GodotTerrainAndWaterBuilder.TileM, GodotTerrainAndWaterBuilder.StepM);
                root.AddChild(new MeshInstance3D { Name = "Terrain_0_0", Mesh = mesh, Visible = false });
                using var surface = mesh.SurfaceGetArrays(0);
                root.RememberTile(0, 0, surface[(int)Mesh.ArrayType.Vertex].AsVector3Array(), surface[(int)Mesh.ArrayType.Normal].AsVector3Array());
                sampler.SyncFromRoot(world);
                Check("indexed tile count", sampler.IndexedTerrainTileCount, 1f);
                var landscape = new GodotLandscapingSurfaceAdapter();
                landscape.Initialize(world, raw, 1);
                landscape.TryGet(0, 0, out var editTile);
                sampler.SetModifiedTerrainSampler(landscape.SampleModifiedHeight, landscape.SampleWalkableEdit);
                const int inside = 32, outside = 160;
                float x = WorldSampleGrid.MetresFromSample(inside), farX = WorldSampleGrid.MetresFromSample(outside);
                foreach (float delta in new[] { 0f, -1.75f, 0.625f })
                {
                    editTile.WriteHeightsDelayLod(inside, inside, 1, 1, [rawY + delta]);
                    editTile.WriteHeightsDelayLod(outside, inside, 1, 1, [rawY + delta]);
                    Check("streamed tile and edit", sampler.SampleWalkableGroundY(raw, x, x), tileY + delta);
                    Check("off-tile edited height", sampler.SampleWalkableGroundY(raw, farX, x), rawY + delta);
                    Check("absolute height query", sampler.SampleModifiedHeight(raw, x, x), tileY + delta);
                }

                sampler.SetModifiedTerrainSampler((_, _) => rawY - 0.5f);
                Check("height-only callback on tile", sampler.SampleWalkableGroundY(raw, x, x), tileY - 0.5f);
                Check("height-only callback off tile", sampler.SampleWalkableGroundY(raw, farX, x), rawY - 0.5f);
                sampler.SetModifiedTerrainSampler(null);
                Check("cleared callback on tile", sampler.SampleWalkableGroundY(raw, x, x), tileY);
                Check("cleared callback off tile", sampler.SampleWalkableGroundY(raw, farX, x), rawY);
                return (true, "Streamed, off-tile, dig, raise and height-only callback checks passed");
            }
            catch (InvalidOperationException error) { return (false, error.Message); }
            finally { world.Free(); }
        }

        private static WorldTerrainSampler FlatTerrain(float height) =>
            new([height, height, height, height], 2, 2, 256f, 0f, 0f);

        private static void Check(string step, float actual, float expected)
        {
            if (!Mathf.IsEqualApprox(actual, expected))
                throw new InvalidOperationException($"{step} sampled {actual:F3}, expected {expected:F3}");
        }
    }
}
