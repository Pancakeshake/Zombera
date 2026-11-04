// Scenarios 4-5: smooth (variance down, slope not up) and a brush across a two-tile seam.
using System;
using Zombera.Landscaping;
using Zombera.LandscapingLab.Render;
using Zombera.LandscapingLab.World;

namespace Zombera.LandscapingLab.Scenarios
{
    internal sealed class SmoothScenario : LabScenario
    {
        public SmoothScenario() : base("smooth")
        {
        }

        public override ScenarioResult Run(WorldData world, string outRoot)
        {
            var result = new ScenarioResult(Name, ExpectFail);
            EditResult edit = ScenarioEdits.Smooth(world);
            double before = ScenarioSupport.VarianceCore(edit.Before, edit.GeometryWeights);
            double after = ScenarioSupport.VarianceCore(edit.After, edit.GeometryWeights);
            float slopeBefore = ScenarioSupport.MaxSlopeDegrees(edit.Before);
            float slopeAfter = ScenarioSupport.MaxSlopeDegrees(edit.After);
            FrameRenderer.WriteAll(DirectoryFor(outRoot), edit.Before, edit.After, edit.Mask, edit.Committed);
            result.Info("coreVarBefore=" + Num.F(before, 5) + " coreVarAfter=" + Num.F(after, 5)
                        + " slopeBefore=" + Num.F(slopeBefore, 2) + " slopeAfter=" + Num.F(slopeAfter, 2)
                        + " core=" + ScenarioSupport.CoreCount(edit.GeometryWeights));
            result.Check(after < before, "core variance drops");
            result.Check(slopeAfter <= slopeBefore + 1e-4f, "max slope does not increase");
            result.Check(ScenarioSupport.CoreCount(edit.GeometryWeights) >= 20, "core has samples");
            return result;
        }
    }

    internal sealed class SeamScenario : LabScenario
    {
        public SeamScenario() : base("seam")
        {
        }

        public override ScenarioResult Run(WorldData world, string outRoot)
        {
            var result = new ScenarioResult(Name, ExpectFail);
            float edgeX = (world.TileX + 1) * 1000f;
            float falloff = 3f;
            float z = PlacementSearch.FindSeamZ(world, falloff);
            BrushShape brush = BrushShape.Circle(edgeX, z, 15f, falloff);
            HeightPatch patch = world.BuildPatchAround(brush.MinX, brush.MinZ, brush.MaxX, brush.MaxZ, 8f);
            EditResult edit = EditEngine.Apply(world, patch, brush, LandscapeOp.Lower, OpParams.Lower(1f),
                                               ConstraintLimits.Default(), true);
            FrameRenderer.WriteAll(DirectoryFor(outRoot), edit.Before, edit.After, edit.Mask, edit.Committed);

            HeightPatch tileA = world.BuildTilePatch(world.TileX, world.TileZ);
            HeightPatch tileB = world.BuildTilePatch(world.TileX + 1, world.TileZ);
            var baseA = (float[])tileA.Metres.Clone();
            WriteBothTiles(world, patch, edit.Committed, tileA, tileB);

            bool equal = true;
            int changed = 0;
            int rowStride = LandscapeConstants.SamplesPerTile;
            int edge = LandscapeConstants.CellsPerTileEdge;
            for (int row = 0; row < LandscapeConstants.SamplesPerTile; row++)
            {
                int av = BitConverter.SingleToInt32Bits(tileA.Metres[row * rowStride + edge]);
                int bv = BitConverter.SingleToInt32Bits(tileB.Metres[row * rowStride]);
                if (av != bv) equal = false;
                if (av != BitConverter.SingleToInt32Bits(baseA[row * rowStride + edge])) changed++;
            }

            result.Info("edgeX=" + Num.F(edgeX, 2) + " z=" + Num.F(z, 2)
                        + " edgeRowsEqual=" + equal + " edgeRowsChanged=" + changed
                        + " committed=" + EditEngine.ChangedCount(edit.Committed));
            result.Check(equal, "shared-edge column bit-identical");
            result.Check(changed > 0, "shared-edge column changed");
            return result;
        }

        private static void WriteBothTiles(WorldData world, HeightPatch patch, float[] delta,
                                           HeightPatch tileA, HeightPatch tileB)
        {
            for (int z = 0; z < patch.Height; z++)
            {
                for (int x = 0; x < patch.Width; x++)
                {
                    float value = delta[z * patch.Width + x];
                    if (value == 0f) continue;
                    int wx = patch.OriginX + x;
                    int wz = patch.OriginZ + z;
                    WorldSampleGrid.WorldToTile(wx, out int tx, out int lx);
                    WorldSampleGrid.WorldToTile(wz, out int tz, out int lz);
                    AddOwner(world, tileA, tileB, tx, tz, lx, lz, value);
                    if (WorldSampleGrid.TryGetSecondaryOwner(wx, out int sx, out int slx))
                    {
                        AddOwner(world, tileA, tileB, sx, tz, slx, lz, value);
                    }

                    if (WorldSampleGrid.TryGetSecondaryOwner(wz, out int sz, out int slz))
                    {
                        AddOwner(world, tileA, tileB, tx, sz, lx, slz, value);
                        if (WorldSampleGrid.TryGetSecondaryOwner(wx, out int sx2, out int slx2))
                        {
                            AddOwner(world, tileA, tileB, sx2, sz, slx2, slz, value);
                        }
                    }
                }
            }
        }

        private static void AddOwner(WorldData world, HeightPatch tileA, HeightPatch tileB,
                                     int tileX, int tileZ, int localX, int localZ, float value)
        {
            int stride = LandscapeConstants.SamplesPerTile;
            if (tileX == world.TileX && tileZ == world.TileZ)
                tileA.Metres[localZ * stride + localX] += value;
            else if (tileX == world.TileX + 1 && tileZ == world.TileZ)
                tileB.Metres[localZ * stride + localX] += value;
        }
    }
}
