// CityPowerLinePlacer kit: which street-furniture kit pole each placed pole takes (strain at run ends, a transformer
// every few spans, timber between) and the kit wire height.
using System.Collections.Generic;

namespace Zombera.World.Roads
{
    public static partial class CityPowerLinePlacer
    {
        public const string TimberPole = "SM_PowerPole_Timber_11";
        public const string StrainPole = "SM_PowerPole_Strain_11";
        public const string TransformerPole = "SM_PowerPole_Transformer_11";

        // A transformer on every 4th in-line pole of a run (4 spans, ~160 m at 40 m spacing).
        private const int TransformerEverySpans = 4;

        /// <summary>Kit pole per placed pole: strain where a wire run ends, transformer every few spans, timber
        /// otherwise (and for a lone pole). Spans index consecutive poles, so index order walks each run.</summary>
        internal static string[] KitPoles(int count, List<(int A, int B)> spans)
        {
            var degree = new int[count];
            foreach (var (a, b) in spans)
            {
                degree[a]++;
                degree[b]++;
            }
            var kinds = new string[count];
            var inRun = 0;
            for (var i = 0; i < count; i++)
            {
                inRun = degree[i] == 2 ? inRun + 1 : 0;
                kinds[i] = degree[i] == 1 ? StrainPole
                    : inRun > 0 && inRun % TransformerEverySpans == 0 ? TransformerPole
                    : TimberPole;
            }
            return kinds;
        }

        /// <summary>Wire attach height above the pole base (kit manifest wire_attach y).</summary>
        public static float KitWireHeight(string kitPole) => kitPole == StrainPole ? 10.5f : 10.71f;
    }
}
