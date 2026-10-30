// PlacementRunner.cs — §1: a 600 m × 600 m terrain validity heatmap for wall/foundation/workbench.
using System;
using System.Collections.Generic;
using System.Globalization;
using Zombera.Building;
using Zombera.Sandbox.Sim;

namespace Zombera.BuildingLab.Sim
{
    internal static class PlacementRunner
    {
        private static readonly string[] Pieces = { "wall", "foundation", "workbench" };

        public static void Run(LabScenario scenario, LabRunResult result, MetricBag metrics)
        {
            PlacementDef def = scenario.Placement;
            HeightGrid grid = HeightGrid.LoadChain(def.TerrainRepoRoot, scenario.Seed);
            var world = new TerrainPlacementWorld(grid);
            int columns = (int)MathF.Floor(def.WindowMeters / def.StepMeters) + 1;

            var pieceOk = new int[Pieces.Length];
            var reasons = new Dictionary<PlacementReason, int>();
            foreach (PlacementReason reason in Enum.GetValues(typeof(PlacementReason))) reasons[reason] = 0;

            var cells = new string[columns * columns];
            int allValid = 0;
            int cellSlope = 0;
            int cellPad = 0;
            int cellOther = 0;

            for (int row = 0; row < columns; row++)
            {
                float z = def.OriginZ + row * def.StepMeters;
                for (int col = 0; col < columns; col++)
                {
                    float x = def.OriginX + col * def.StepMeters;
                    var pose = new PiecePose(new Vec3(x, grid.HeightAt(x, z), z), def.YawDegrees);
                    bool ok = true;
                    bool slope = false;
                    bool pad = false;
                    bool other = false;
                    for (int p = 0; p < Pieces.Length; p++)
                    {
                        BuildPieceDef piece = BuildCatalog.Get(Pieces[p]);
                        PlacementResult placement = PlacementValidator.Validate(
                            piece, 1, pose, world, AlwaysMaterials.Instance);
                        reasons[placement.Reason]++;
                        if (placement.Ok)
                        {
                            pieceOk[p]++;
                        }
                        else
                        {
                            ok = false;
                            if (placement.Reason == PlacementReason.Slope) slope = true;
                            else if (placement.Reason == PlacementReason.NeedsPad) pad = true;
                            else other = true;
                        }
                    }
                    if (ok) allValid++;
                    else if (slope) cellSlope++;
                    else if (pad) cellPad++;
                    else if (other) cellOther++;
                    cells[row * columns + col] = ok ? "ok" : slope ? "slope" : pad ? "pad" : "other";
                }
            }

            int total = columns * columns;
            metrics.Add("terrain.repoRoot", def.TerrainRepoRoot);
            metrics.Add("terrain.seed", scenario.Seed);
            metrics.Add("terrain.originX", def.OriginX);
            metrics.Add("terrain.originZ", def.OriginZ);
            metrics.Add("terrain.windowMeters", def.WindowMeters);
            metrics.Add("terrain.stepMeters", def.StepMeters);
            metrics.Add("terrain.cellSizeMeters", grid.CellSize);
            metrics.Add("terrain.slopeIsApproximation", true);
            metrics.Add("terrain.gridWidth", grid.Width);
            metrics.Add("terrain.gridHeight", grid.Height);
            metrics.Add("sample.columns", columns);
            metrics.Add("sample.rows", columns);
            metrics.Add("sample.count", total);

            for (int p = 0; p < Pieces.Length; p++)
            {
                metrics.Add(Pieces[p] + ".valid", pieceOk[p]);
                metrics.Add(Pieces[p] + ".share", Share(pieceOk[p], total));
            }
            metrics.Add("all.valid", allValid);
            metrics.Add("all.share", Share(allValid, total));
            metrics.Add("cell.slope", cellSlope);
            metrics.Add("cell.pad", cellPad);
            metrics.Add("cell.other", cellOther);

            foreach (KeyValuePair<PlacementReason, int> entry in reasons)
            {
                string name = entry.Key.ToString();
                metrics.Add("reason." + name + ".count", entry.Value);
                metrics.Add("reason." + name + ".present", entry.Value > 0);
            }

            result.Frames.Add(new LabFrame("placement-heatmap", BuildFrame(scenario.Seed, def, grid, columns, cells,
                allValid, cellSlope, cellPad, cellOther)));
        }

        private static HeatmapFrame BuildFrame(int seed, PlacementDef def, HeightGrid grid, int columns, string[] cells,
            int ok, int slope, int pad, int other)
        {
            var frame = new HeatmapFrame
            {
                Title = "Placement validity — seed " + seed,
                Subtitle = "origin (" + Number(def.OriginX) + ", " + Number(def.OriginZ) + ")  "
                    + Number(def.WindowMeters) + " m x " + Number(def.WindowMeters) + " m  @ "
                    + Number(def.StepMeters) + " m; slope from " + Number(grid.CellSize) + " m cells (approx)",
                Columns = columns,
                Rows = columns,
                Cells = cells
            };
            frame.Legend.Add(new KeyValuePair<string, string>("ok (all 3 pieces)", ok.ToString(CultureInfo.InvariantCulture)));
            frame.Legend.Add(new KeyValuePair<string, string>("slope", slope.ToString(CultureInfo.InvariantCulture)));
            frame.Legend.Add(new KeyValuePair<string, string>("needs pad", pad.ToString(CultureInfo.InvariantCulture)));
            frame.Legend.Add(new KeyValuePair<string, string>("other", other.ToString(CultureInfo.InvariantCulture)));
            return frame;
        }

        private static double Share(int count, int total) => total == 0 ? 0d : (double)count / total;

        private static string Number(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
