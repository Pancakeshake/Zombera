// Folds lone steep cells inside farmland into it, so fields are not speckled with 30 m holes.
namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class CountrysidePlanner
    {
        private const float SpeckMaxSlopeDeg = 35f;

        private static void FillSteepSpecks(Context context)
        {
            var before = (bool[])context.Eligible.Clone();
            for (var i = 0; i < before.Length; i++)
            {
                if (!before[i] && IsSteepSpeck(context, before, i))
                    context.Eligible[i] = true;
            }
        }

        private static bool IsSteepSpeck(Context context, bool[] eligible, int i)
        {
            if (HardBlocked(context, i) || context.Slope[i] > SpeckMaxSlopeDeg)
                return false;
            int x = i % context.Cw, z = i / context.Cw;
            var neighbours = EligibleAt(context, eligible, x - 1, z) + EligibleAt(context, eligible, x + 1, z) +
                             EligibleAt(context, eligible, x, z - 1) + EligibleAt(context, eligible, x, z + 1);
            return neighbours >= 3;
        }

        private static int EligibleAt(Context context, bool[] eligible, int x, int z) =>
            x >= 0 && z >= 0 && x < context.Cw && z < context.Ch && eligible[z * context.Cw + x] ? 1 : 0;

        // Everything that bars farming except slope.
        private static bool HardBlocked(Context context, int i) =>
            context.IsWater[i] || context.H[i] < 1f ||
            context.WaterDist[i] < context.Set.WaterBufferMeters ||
            context.Floodplain[i] ||
            context.IsSettled[i] ||
            context.TownDist[i] < context.Set.SettledBufferMeters ||
            context.Cover[i] == 2 || context.Cover[i] == 3;
    }
}
