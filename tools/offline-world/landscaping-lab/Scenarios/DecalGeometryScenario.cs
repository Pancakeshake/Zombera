// L4 offline decal proof: the SHARED LandscapeDecalBuilder geometry, rasterised on recorded heights as
// brush outline / falloff ring / protected tint mask for circle and rect, every op.
using System;
using System.Collections.Generic;
using System.IO;
using Zombera.Landscaping;
using Zombera.LandscapingLab.Render;
using Zombera.LandscapingLab.World;

namespace Zombera.LandscapingLab.Scenarios
{
    internal sealed class DecalGeometryScenario : LabScenario
    {
        private static readonly LandscapeOp[] Ops =
        {
            LandscapeOp.Raise, LandscapeOp.Lower, LandscapeOp.Flatten, LandscapeOp.Smooth
        };

        public DecalGeometryScenario() : base("decal-geometry")
        {
        }

        public override ScenarioResult Run(WorldData world, string outRoot)
        {
            var result = new ScenarioResult(Name, ExpectFail);
            string directory = Path.Combine(world.RepoRoot, "artifacts", "landscaping", "l4", "decals");
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
            Directory.CreateDirectory(directory);

            var surfaces = new RecordedSurfaceSource(world, world.TileX, world.TileZ);
            var protection = new RecordedProtectionSource(world);
            var sources = new IProtectionSource[] { protection };
            var buffers = new LandscapeDecalBuffers();
            Centre(world, out float x, out float z);
            BrushShape circle = BrushShape.Circle(x, z, 18f, 6f);
            BrushShape rect = BrushShape.Rect(x, z, 34f, 20f, 20f, 5f);

            int built = 0;
            int pngs = 0;
            int clipped = 0;
            int protectedVertices = 0;
            int freeVertices = 0;
            float maxHeightError = 0f;
            foreach (BrushShape brush in new[] { circle, rect })
            {
                foreach (LandscapeOp op in Ops)
                {
                    bool ok = LandscapeDecalBuilder.BuildInto(brush, op, surfaces, sources, buffers);
                    result.Check(ok, Kind(brush) + " " + op + " geometry built");
                    if (!ok) continue;

                    built++;
                    maxHeightError = Math.Max(maxHeightError, HeightError(world, buffers));
                    protectedVertices += CountProtection(buffers, true);
                    freeVertices += CountProtection(buffers, false);
                    DecalRenderStats stats = DecalRenderer.WriteAll(directory, buffers, world);
                    pngs += stats.PngCount;
                    clipped += stats.ClippedOutlinePoints + stats.ClippedRingPoints;
                }
            }

            result.Info("centre=(" + Num.F(x, 1) + "," + Num.F(z, 1) + ") built=" + built + "/8 pngs=" + pngs
                        + " protectedVerts=" + protectedVertices + " freeVerts=" + freeVertices
                        + " maxHeightError=" + Num.F(maxHeightError, 3) + " clipped=" + clipped
                        + " h=" + Num.F(world.HeightAtWorld(x, z), 2)
                        + " hx=" + Num.F(world.HeightAtWorld(x + 20f, z), 2)
                        + " hz=" + Num.F(world.HeightAtWorld(x, z + 20f), 2));
            result.Check(built == 8, "circle and rect built for every op");
            result.Check(pngs == 24, "3 PNGs per shape/op (outline, falloff, protected)");
            result.Check(clipped == 0, "no outline/ring point is clipped by the view");
            result.Check(protectedVertices > 0, "the brush overlaps protected ground");
            result.Check(freeVertices > 0, "the brush also covers unprotected ground");
            result.Check(maxHeightError <= 0.02f, "every vertex sits on the recorded height");
            result.Check(Files(directory) == 24, "24 PNG files on disk");
            return result;
        }

        private static float HeightError(WorldData world, LandscapeDecalBuffers buffers)
        {
            float worst = 0f;
            for (int i = 0; i < buffers.VertexCount; i++)
            {
                float x = buffers.Positions[i * 3];
                float z = buffers.Positions[i * 3 + 2];
                float expected = world.HeightAtWorld(x, z) + LandscapeDecalBuilder.DecalLiftMeters;
                float error = Math.Abs(buffers.Positions[i * 3 + 1] - expected);
                if (error > worst) worst = error;
            }

            return worst;
        }

        private static int CountProtection(LandscapeDecalBuffers buffers, bool protectedOnly)
        {
            int count = 0;
            for (int i = 0; i < buffers.VertexCount; i++)
            {
                bool isProtected = buffers.Protection[i] >= 0.5f;
                if (isProtected == protectedOnly) count++;
            }

            return count;
        }

        private static int Files(string directory)
        {
            return Directory.GetFiles(directory, "*.png").Length;
        }

        private static string Kind(BrushShape brush) => brush.Kind == BrushKind.Circle ? "circle" : "rect";

        /// <summary>
        ///     A building corner inside the selected tile gives BOTH protected and free samples; the street
        ///     fallback offsets the brush so part of it still overlaps the street's protection band.
        /// </summary>
        private static void Centre(WorldData world, out float x, out float z)
        {
            float minX = world.TileX * 1000f + 45f;
            float minZ = world.TileZ * 1000f + 45f;
            float maxX = (world.TileX + 1) * 1000f - 45f;
            float maxZ = (world.TileZ + 1) * 1000f - 45f;
            var buildings = new List<BuildingRecord>();
            foreach (BuildingRecord building in world.BuildingsNear(minX, minZ, maxX, maxZ, 0f))
            {
                if (building.X >= minX && building.X + building.Width <= maxX &&
                    building.Z >= minZ && building.Z + building.Height <= maxZ)
                {
                    buildings.Add(building);
                }
            }

            buildings.Sort((a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Z.CompareTo(b.Z));
            if (buildings.Count > 0)
            {
                // Midpoint of the min-Z edge: roughly half the brush is over the footprint, half is free.
                x = buildings[0].X + buildings[0].Width * 0.5f;
                z = buildings[0].Z;
                return;
            }

            Placement streetPoint = PlacementSearch.FindStreetPoint(world);
            StreetSegment street = world.StreetsInTile(world.TileX, world.TileZ)[0];
            x = streetPoint.X + (street.IsColumn ? 14f : 0f);
            z = streetPoint.Z + (street.IsColumn ? 0f : 14f);
        }
    }
}
