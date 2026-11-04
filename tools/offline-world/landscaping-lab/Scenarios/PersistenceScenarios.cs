// Scenarios 9-10: TileDeltaStore round trip and the JobTimeEstimator table.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Zombera.Landscaping;
using Zombera.LandscapingLab.Render;
using Zombera.LandscapingLab.World;

namespace Zombera.LandscapingLab.Scenarios
{
    internal sealed class DeltaRoundtripScenario : LabScenario
    {
        public DeltaRoundtripScenario() : base("delta-roundtrip")
        {
        }

        public override ScenarioResult Run(WorldData world, string outRoot)
        {
            var result = new ScenarioResult(Name, ExpectFail);
            EditResult trench = ScenarioEdits.Trench(world);
            EditResult pad = ScenarioEdits.Pad(world, out _);
            var store = new TileDeltaStore(world.TileX, world.TileZ, world.Seed, "seed-1-post-tunnels");
            AddToStore(world, store, trench);
            AddToStore(world, store, pad);
            string encoded = store.Encode();
            TileDeltaStore decoded = TileDeltaStore.Decode(encoded, world.TileX, world.TileZ, world.Seed,
                                                           "seed-1-post-tunnels");

            HeightPatch baseline = world.BuildTilePatch(world.TileX, world.TileZ);
            var edited = (float[])baseline.Metres.Clone();
            ApplyToArray(world, edited, trench);
            ApplyToArray(world, edited, pad);
            var applied = (float[])baseline.Metres.Clone();
            decoded.ApplyTo(applied);

            float maxDifference = 0f;
            for (int i = 0; i < edited.Length; i++)
            {
                maxDifference = Math.Max(maxDifference, Math.Abs(edited[i] - applied[i]));
            }

            var delta = new float[edited.Length];
            for (int i = 0; i < delta.Length; i++) delta[i] = edited[i] - baseline.Metres[i];
            var after = new HeightPatch(baseline.OriginX, baseline.OriginZ, baseline.Width, baseline.Height, applied);
            FrameRenderer.WriteAll(DirectoryFor(outRoot), baseline, after, null, delta);

            result.Info("encodedChars=" + encoded.Length + " dirtyChunks=" + store.DirtyChunkCount
                        + " decodedChunks=" + decoded.DirtyChunkCount
                        + " maxHeightDiff=" + Num.F(maxDifference, 6) + " m");
            result.Check(store.DirtyChunkCount == decoded.DirtyChunkCount, "encode/decode keeps dirty chunk count");
            result.Check(maxDifference <= 0.0005f + 1e-9f, "decoded heights equal edited heights +/- 0.5 mm");
            result.Check(encoded.Length > 0, "encoded payload is non-empty");
            return result;
        }

        private static void AddToStore(WorldData world, TileDeltaStore store, EditResult edit)
        {
            int localX = edit.Before.OriginX - world.TileX * WorldData.EdgeSamples;
            int localZ = edit.Before.OriginZ - world.TileZ * WorldData.EdgeSamples;
            store.AddDelta(localX, localZ, edit.Before.Width, edit.Before.Height, edit.Committed);
        }

        private static void ApplyToArray(WorldData world, float[] heights, EditResult edit)
        {
            int localX = edit.Before.OriginX - world.TileX * WorldData.EdgeSamples;
            int localZ = edit.Before.OriginZ - world.TileZ * WorldData.EdgeSamples;
            int stride = LandscapeConstants.SamplesPerTile;
            for (int z = 0; z < edit.Before.Height; z++)
            {
                for (int x = 0; x < edit.Before.Width; x++)
                {
                    heights[(localZ + z) * stride + localX + x] += edit.Committed[z * edit.Before.Width + x];
                }
            }
        }
    }

    internal sealed class JobTableScenario : LabScenario
    {
        public JobTableScenario() : base("job-table")
        {
        }

        public override ScenarioResult Run(WorldData world, string outRoot)
        {
            var result = new ScenarioResult(Name, ExpectFail);
            string tablePath = Path.Combine(world.RepoRoot, "artifacts", "landscaping", "job-time-table.md");
            List<JobTableRow> rows = JobTableParser.Parse(tablePath);
            var output = new List<string>
            {
                "# Landscaping job-time table (recomputed by the L1 lab)",
                string.Empty,
                "| job | dimensions | crew | work game-min | wall game-h | file wall game-h | delta |",
                "|---|---|---|---|---|---|---|",
            };
            int mismatches = 0;
            foreach (JobTableRow row in rows)
            {
                CrewMember[] crew = JobTableParser.Crew(row, out float rain);
                JobTimeEstimate estimate = JobTimeEstimator.Estimate(row.CutM3, row.FillM3, row.Op,
                                                                     row.StoneFraction, crew, rain);
                float wallDelta = estimate.WallGameHours - row.ExpectedWallGameHours;
                if (Math.Abs(wallDelta) > 0.01f) mismatches++;
                string line = string.Format(CultureInfo.InvariantCulture,
                    "JOB {0,-34} {1,-16} {2,-24} work={3,9:0.0} wall={4,7:0.00} file={5,7:0.00} d={6,6:0.00}",
                    row.Job, row.Dimensions, row.CrewText, estimate.WorkGameMinutes, estimate.WallGameHours,
                    row.ExpectedWallGameHours, wallDelta);
                Console.WriteLine(line);
                output.Add(string.Format(CultureInfo.InvariantCulture,
                    "| {0} | {1} | {2} | {3:0.0} | {4:0.00} | {5:0.00} | {6:+0.00;-0.00;0.00} |",
                    row.Job, row.Dimensions, row.CrewText, estimate.WorkGameMinutes, estimate.WallGameHours,
                    row.ExpectedWallGameHours, wallDelta));
            }

            File.WriteAllLines(Path.Combine(outRoot, "job-table.md"), output);

            PlacementSearch.FindDepthPatch(world, 25, out int originX, out int originZ);
            HeightPatch patch = world.BuildPatch(originX, originZ, 25, 25);
            HeightPatch unchanged = EditEngine.Copy(patch);
            var delta = new float[patch.SampleCount];
            FrameRenderer.WriteAll(DirectoryFor(outRoot), patch, unchanged, ProtectBuilder.Build(world, patch), delta);

            result.Info("rows=" + rows.Count + " mismatches=" + mismatches);
            result.Check(rows.Count >= 20, "table rows parsed from job-time-table.md");
            result.Check(mismatches == 0, "every wall game-h matches the file +/- 0.01");
            return result;
        }
    }
}
