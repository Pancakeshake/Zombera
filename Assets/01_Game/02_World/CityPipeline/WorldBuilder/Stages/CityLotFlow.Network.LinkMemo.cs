using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // The component join's pair search, with each pair's answers kept for one join pass.
    public static partial class CityLotFlow
    {
        // The join re-tries every group after each link; blocks, field and water do not change while it runs,
        // so a pair's answers do not either. Steep towns fail most pairs, which made the re-tries cost minutes.
        private sealed class LinkMemo
        {
            private readonly Dictionary<(Vector2, Vector2), bool> _graded = new();
            private readonly Dictionary<(Vector2, Vector2), bool> _clear = new();
            private readonly Dictionary<(Vector2, Vector2), bool> _kept = new();

            public bool Graded(Vector2 a, Vector2 b, TownInput input) =>
                Ask(_graded, a, b, () => GradedLink(a, b, input));

            public bool Clear(Vector2 a, Vector2 b, TownInput input) =>
                Ask(_clear, a, b, () => ClearLink(a, b, input, false));

            public bool Kept(List<CityNamedArea> blocks, Vector2 a, Vector2 b, TownInput input) =>
                Ask(_kept, a, b, () => LinkKept(blocks, a, b, input));

            public bool TryLink(List<CityNamedArea> blocks, List<RoadPolyline> roads,
                int[] component, bool[] inMain, int target, TownInput input, out Vector2 from, out Vector2 to)
            {
                from = default;
                to = default;
                var sources = DryPoints(ComponentPoints(roads, component, target, 48), input);
                var sinks = DryPoints(SinkPoints(roads, component, inMain, target, sources), input);
                if (sources.Count == 0 || sinks.Count == 0)
                    return false;
                var pairs = new List<(float D, int I, int J)>(sources.Count * sinks.Count);
                for (var i = 0; i < sources.Count; i++)
                for (var j = 0; j < sinks.Count; j++)
                    pairs.Add(((sources[i] - sinks[j]).sqrMagnitude, i, j));
                pairs.Sort((a, b) => a.D.CompareTo(b.D));
                var tries = PairsInShoreReach(roads, component, target, pairs);
                for (var p = 0; p < tries; p++)
                {
                    var a = sources[pairs[p].I];
                    var b = sinks[pairs[p].J];
                    if (!Graded(a, b, input) || !Kept(blocks, a, b, input))
                        continue;
                    from = a;
                    to = b;
                    return true;
                }

                // Grade-legal first; a steep dry link is still a street and the ground pass levels it.
                for (var p = 0; p < tries; p++)
                {
                    var a = sources[pairs[p].I];
                    var b = sinks[pairs[p].J];
                    if (!Clear(a, b, input) || !Kept(blocks, a, b, input))
                        continue;
                    from = a;
                    to = b;
                    return true;
                }

                // Last resort: link the nearest pair. A component left out fragments the town
                // network; the link is a street across open ground, and the split pass nodes it.
                if (tries > 0)
                {
                    from = sources[pairs[0].I];
                    to = sinks[pairs[0].J];
                    return true;
                }

                return false;
            }

            private static bool Ask(Dictionary<(Vector2, Vector2), bool> answers, Vector2 a, Vector2 b,
                Func<bool> ask)
            {
                if (!answers.TryGetValue((a, b), out var answer))
                    answers[(a, b)] = answer = ask();
                return answer;
            }
        }
    }
}
