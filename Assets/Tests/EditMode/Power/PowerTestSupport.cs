// Shared test helpers: concise input factories, a whole-state dump and a seeded shuffle.
namespace Zombera.Tests.Power
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;
    using Zombera.Power;

    internal static class PowerTestSupport
    {
        public static PowerSourceInput Source(string id, float x, float z, float ratedWatts, float rangeMeters)
        {
            return new PowerSourceInput(id, x, z, ratedWatts, rangeMeters, true);
        }

        public static PowerSourceInput StoppedSource(string id, float x, float z, float ratedWatts, float rangeMeters)
        {
            return new PowerSourceInput(id, x, z, ratedWatts, rangeMeters, false);
        }

        public static PowerPoleInput Pole(string id, float x, float z)
        {
            return new PowerPoleInput(id, x, z);
        }

        public static PowerLoadInput Load(string id, float x, float z, float watts, int shedRank)
        {
            return new PowerLoadInput(id, x, z, watts, shedRank, true);
        }

        public static PowerLoadInput OffLoad(string id, float x, float z, float watts, int shedRank)
        {
            return new PowerLoadInput(id, x, z, watts, shedRank, false);
        }

        public static PowerGridState Build(
            IReadOnlyList<PowerSourceInput> sources,
            IReadOnlyList<PowerPoleInput> poles,
            IReadOnlyList<PowerLoadInput> loads)
        {
            return PowerNetworkBuilder.Build(sources, poles, loads, PowerTuning.Default);
        }

        public static string Dump(PowerGridState state)
        {
            var text = new StringBuilder();
            text.Append("networks=").Append(state.Networks.Count).Append('\n');
            for (int i = 0; i < state.Networks.Count; i++)
            {
                PowerNetwork network = state.Networks[i];
                text.Append("network|").Append(network.Id)
                    .Append('|').Append(Join(network.SourceIds))
                    .Append('|').Append(Join(network.PoleIds))
                    .Append('|').Append(Join(network.LoadIds))
                    .Append('|').Append(Join(network.ShedLoadIds))
                    .Append('|').Append(Format(network.AvailableWatts))
                    .Append('|').Append(Format(network.DemandWatts))
                    .Append('|').Append(Format(network.UsedWatts))
                    .Append('|').Append(network.Overloaded ? "1" : "0")
                    .Append('\n');
            }

            for (int i = 0; i < state.Loads.Count; i++)
            {
                PowerLoadResult load = state.Loads[i];
                text.Append("load|").Append(load.Id)
                    .Append('|').Append(load.State.ToString())
                    .Append('|').Append(load.NetworkId)
                    .Append('|').Append(Format(load.Watts))
                    .Append('\n');
            }

            text.Append("dead|").Append(Join(state.DeadPoleIds)).Append('\n');
            text.Append("rejected|").Append(Join(state.RejectedIds)).Append('\n');
            text.Append("any|").Append(state.AnyOverload ? "1" : "0").Append('\n');
            return text.ToString();
        }

        public static List<T> Shuffle<T>(IReadOnlyList<T> items, Random random)
        {
            var copy = new List<T>(items.Count);
            for (int i = 0; i < items.Count; i++)
            {
                copy.Add(items[i]);
            }

            for (int i = copy.Count - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                T held = copy[i];
                copy[i] = copy[j];
                copy[j] = held;
            }

            return copy;
        }

        private static string Join(IReadOnlyList<string> ids)
        {
            var text = new StringBuilder();
            for (int i = 0; i < ids.Count; i++)
            {
                if (i > 0)
                {
                    text.Append(',');
                }

                text.Append(ids[i]);
            }

            return text.ToString();
        }

        private static string Format(double value)
        {
            return value.ToString("R", CultureInfo.InvariantCulture);
        }
    }
}
