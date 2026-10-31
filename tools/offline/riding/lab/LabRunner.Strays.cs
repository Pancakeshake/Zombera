// R8 lab scenario: per-seed stray counts over a 100x100 tile grid.
using Zombera.Riding;

namespace Zombera.RidingLab
{
    internal sealed partial class LabRunner
    {
        private const int StrayGridSide = 100;
        private const double StrayGridTiles = StrayGridSide * StrayGridSide;

        private ScenarioResult Strays()
        {
            var result = New("strays", 1);
            var expected = StrayGridTiles / 40.0;
            var seeds = new[] { 1, 2, 3, 7, 42 };

            result.Values["tiles"] = StrayGridTiles;
            result.Values["expectedPerGrid"] = expected;

            for (var i = 0; i < seeds.Length; i++)
            {
                var seed = seeds[i];
                var total = 0;
                var pairs = 0;

                for (var z = 0; z < StrayGridSide; z++)
                {
                    for (var x = 0; x < StrayGridSide; x++)
                    {
                        var count = StraySpawnRules.CountForTile(seed, x, z);
                        total += count;
                        if (count == 2) pairs++;
                    }
                }

                result.Values["seed" + seed + "_count"] = total;
                result.Values["seed" + seed + "_pairs"] = pairs;

                var low = (int)(expected * 0.8);
                var high = (int)(expected * 1.2);
                Add(
                    result,
                    "strays.seed" + seed + ".density_within_tolerance",
                    total >= low && total <= high,
                    "seed " + seed + " count=" + total + " expected=" + LabMath.Fmt(expected)
                        + " tolerance=" + low + ".." + high + ", pairs=" + pairs);
            }

            return result;
        }
    }
}
