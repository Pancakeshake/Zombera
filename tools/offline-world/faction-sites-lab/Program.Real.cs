// Scope: --wb-maps mode: run the F2 gate on real offline World Builder output instead of synthetic maps.
using System;
using System.Collections.Generic;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.OfflineFactionSites
{
    static partial class Program
    {
        /// <summary>Plans every chain/seed-N under a wb-par lab run's maps dir at the tier its manifest names.</summary>
        static int RunRealMaps(string maps, string outDir)
        {
            int seeds = RealWbTerrain.SeedCount(maps);
            var size = RealWbTerrain.SizeOf(maps);
            Console.WriteLine($"real WB maps: {maps} ({seeds} seeds, {size})");
            var sizes = new List<object>();
            bool ok = seeds > 0 && RunSize(size, seeds, sizes, seed => new RealWbTerrain(maps, seed));
            bool control = RealNegativeControl(maps, seeds, size);
            ok &= control;
            Console.WriteLine($"negative control on real seeds: {(control ? "pass" : "FAIL")}");
            Console.WriteLine(ok ? "RESULT pass" : "RESULT FAIL");
            if (outDir != null) WriteReport(outDir, seeds, ok, control, sizes);
            return ok ? 0 : 1;
        }

        static bool RealNegativeControl(string maps, int seeds, FactionSiteMapSize size)
        {
            for (int seed = 1; seed <= seeds; seed++)
            {
                var terrain = new RealWbTerrain(maps, seed);
                FactionSitePlan plan;
                try { plan = FactionSitePlanner.Plan(seed, size, terrain); }
                catch (FactionSitePlacementException) { continue; }
                // The control needs a placed amateur gang; try the next seed without one.
                if (plan.Sites.Exists(s => s.Kind == FactionSiteKind.AmateurGang)) return NegativeControl(terrain, plan);
            }
            return false;
        }
    }
}
