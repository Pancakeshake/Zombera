// Sanitising, ordinal sorting and duplicate-id rejection for the three input kinds.
namespace Zombera.Power
{
    using System.Collections.Generic;

    internal static class PowerAcceptRules
    {
        internal sealed class Accepted
        {
            public List<PowerNode> Sources { get; } = new List<PowerNode>();

            public List<PowerNode> Poles { get; } = new List<PowerNode>();

            public List<PowerNode> Loads { get; } = new List<PowerNode>();

            public List<string> RejectedIds { get; } = new List<string>();
        }

        public static Accepted Accept(
            IReadOnlyList<PowerSourceInput> sources,
            IReadOnlyList<PowerPoleInput> poles,
            IReadOnlyList<PowerLoadInput> loads)
        {
            var accepted = new Accepted();
            var claimed = new HashSet<string>(System.StringComparer.Ordinal);
            var rejected = new HashSet<string>(System.StringComparer.Ordinal);

            AcceptSources(sources, accepted, claimed, rejected);
            AcceptPoles(poles, accepted, claimed, rejected);
            AcceptLoads(loads, accepted, claimed, rejected);

            accepted.RejectedIds.AddRange(rejected);
            accepted.RejectedIds.Sort(System.StringComparer.Ordinal);
            return accepted;
        }

        public static double SanitiseMagnitude(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f)
            {
                return 0.0;
            }

            return value;
        }

        private static void AcceptSources(
            IReadOnlyList<PowerSourceInput> inputs,
            Accepted accepted,
            HashSet<string> claimed,
            HashSet<string> rejected)
        {
            var ordered = new List<PowerSourceInput>();
            if (inputs != null)
            {
                for (int i = 0; i < inputs.Count; i++)
                {
                    if (inputs[i] != null)
                    {
                        ordered.Add(inputs[i]);
                    }
                }
            }

            ordered.Sort(CompareSources);
            for (int i = 0; i < ordered.Count; i++)
            {
                PowerSourceInput input = ordered[i];
                if (!TryClaim(input.Id, claimed, rejected))
                {
                    continue;
                }

                var node = new PowerNode(input.Id, input.X, input.Z);
                node.RatedWatts = SanitiseMagnitude(input.RatedWatts);
                node.RangeMeters = SanitiseMagnitude(input.RangeMeters);
                node.Running = input.Running;
                accepted.Sources.Add(node);
            }
        }

        private static void AcceptPoles(
            IReadOnlyList<PowerPoleInput> inputs,
            Accepted accepted,
            HashSet<string> claimed,
            HashSet<string> rejected)
        {
            var ordered = new List<PowerPoleInput>();
            if (inputs != null)
            {
                for (int i = 0; i < inputs.Count; i++)
                {
                    if (inputs[i] != null)
                    {
                        ordered.Add(inputs[i]);
                    }
                }
            }

            ordered.Sort(ComparePoles);
            for (int i = 0; i < ordered.Count; i++)
            {
                PowerPoleInput input = ordered[i];
                if (!TryClaim(input.Id, claimed, rejected))
                {
                    continue;
                }

                accepted.Poles.Add(new PowerNode(input.Id, input.X, input.Z));
            }
        }

        private static void AcceptLoads(
            IReadOnlyList<PowerLoadInput> inputs,
            Accepted accepted,
            HashSet<string> claimed,
            HashSet<string> rejected)
        {
            var ordered = new List<PowerLoadInput>();
            if (inputs != null)
            {
                for (int i = 0; i < inputs.Count; i++)
                {
                    if (inputs[i] != null)
                    {
                        ordered.Add(inputs[i]);
                    }
                }
            }

            ordered.Sort(CompareLoads);
            for (int i = 0; i < ordered.Count; i++)
            {
                PowerLoadInput input = ordered[i];
                if (!TryClaim(input.Id, claimed, rejected))
                {
                    continue;
                }

                var node = new PowerNode(input.Id, input.X, input.Z);
                node.Watts = SanitiseMagnitude(input.Watts);
                node.ShedRank = input.ShedRank;
                node.SwitchedOn = input.SwitchedOn;
                accepted.Loads.Add(node);
            }
        }

        private static bool TryClaim(string id, HashSet<string> claimed, HashSet<string> rejected)
        {
            if (string.IsNullOrEmpty(id))
            {
                return false;
            }

            if (claimed.Add(id))
            {
                return true;
            }

            rejected.Add(id);
            return false;
        }

        private static int CompareSources(PowerSourceInput left, PowerSourceInput right)
        {
            int byId = string.CompareOrdinal(left.Id, right.Id);
            if (byId != 0)
            {
                return byId;
            }

            int byX = left.X.CompareTo(right.X);
            if (byX != 0)
            {
                return byX;
            }

            int byZ = left.Z.CompareTo(right.Z);
            if (byZ != 0)
            {
                return byZ;
            }

            int byRated = SanitiseMagnitude(left.RatedWatts).CompareTo(SanitiseMagnitude(right.RatedWatts));
            if (byRated != 0)
            {
                return byRated;
            }

            int byRange = SanitiseMagnitude(left.RangeMeters).CompareTo(SanitiseMagnitude(right.RangeMeters));
            if (byRange != 0)
            {
                return byRange;
            }

            return CompareBool(left.Running, right.Running);
        }

        private static int ComparePoles(PowerPoleInput left, PowerPoleInput right)
        {
            int byId = string.CompareOrdinal(left.Id, right.Id);
            if (byId != 0)
            {
                return byId;
            }

            int byX = left.X.CompareTo(right.X);
            if (byX != 0)
            {
                return byX;
            }

            return left.Z.CompareTo(right.Z);
        }

        private static int CompareLoads(PowerLoadInput left, PowerLoadInput right)
        {
            int byId = string.CompareOrdinal(left.Id, right.Id);
            if (byId != 0)
            {
                return byId;
            }

            int byX = left.X.CompareTo(right.X);
            if (byX != 0)
            {
                return byX;
            }

            int byZ = left.Z.CompareTo(right.Z);
            if (byZ != 0)
            {
                return byZ;
            }

            int byWatts = SanitiseMagnitude(left.Watts).CompareTo(SanitiseMagnitude(right.Watts));
            if (byWatts != 0)
            {
                return byWatts;
            }

            int byRank = left.ShedRank.CompareTo(right.ShedRank);
            if (byRank != 0)
            {
                return byRank;
            }

            return CompareBool(left.SwitchedOn, right.SwitchedOn);
        }

        private static int CompareBool(bool left, bool right)
        {
            if (left == right)
            {
                return 0;
            }

            return left ? 1 : -1;
        }
    }
}
