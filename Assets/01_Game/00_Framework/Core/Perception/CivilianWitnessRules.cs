// Pure civilian witness rules: which crowd bodies may witness a crime, when the victim's own awareness already
// settles it, and the nearest-first ordering that bounds a scan.
namespace Zombera.Perception
{
    /// <summary>
    ///     What the victim of a witnessed act already knows, so the victim can witness it without a sight check.
    ///     A pickpocket reports Unaware on success and Noticed on failure; every other act is Unknown.
    /// </summary>
    public enum VictimAwareness
    {
        Unknown = 0,
        Unaware = 1,
        Noticed = 2
    }

    public static class CivilianWitnessRules
    {
        /// <summary>Default per-act cap on civilian records, so a crowd cannot flood Wanted's pending reports.</summary>
        public const int MaxRecordsPerAct = 8;

        /// <summary>
        ///     Trespass has its own observer scan (a house is scanned separately), so reporting it must not scan
        ///     the crowd again; every other crime gets the civilian pass.
        /// </summary>
        public static bool ScansOnReport(WitnessKind kind)
        {
            return kind != WitnessKind.Trespass;
        }

        /// <summary>Only an identified person can own a witness record: -1 is an anonymous crowd filler.</summary>
        public static bool CanWitness(int personId)
        {
            return personId >= 0;
        }

        /// <summary>
        ///     The victim was unaware when the act happened, so it witnessed nothing and must not be recorded.
        ///     The keys must match and be real: victim key 0 marks an act with no victim.
        /// </summary>
        public static bool IsUnawareVictim(long observerKey, long victimKey, VictimAwareness awareness)
        {
            return awareness == VictimAwareness.Unaware && victimKey != 0L && observerKey == victimKey;
        }

        /// <summary>
        ///     The victim had already noticed the actor, so it witnesses this act without a sight check — a failed
        ///     pick leaves the victim looking straight at the thief.
        /// </summary>
        public static bool IsNoticingVictim(long observerKey, long victimKey, VictimAwareness awareness)
        {
            return awareness == VictimAwareness.Noticed && victimKey != 0L && observerKey == victimKey;
        }

        /// <summary>
        ///     Writes the indices of the nearest-first candidates into <paramref name="order" /> (ascending,
        ///     stable on ties) with insertion sort, so a scan with a small budget still visits the closest first
        ///     and no temporary array is allocated.
        /// </summary>
        public static void SortNearestFirst(float[] sqrDistances, int[] order, int count)
        {
            if (sqrDistances == null || order == null || count <= 0) return;

            if (count > sqrDistances.Length) count = sqrDistances.Length;
            if (count > order.Length) count = order.Length;

            for (var i = 0; i < count; i++) order[i] = i;

            for (var i = 1; i < count; i++)
            {
                var index = order[i];
                var distance = sqrDistances[index];
                var j = i - 1;
                while (j >= 0 && sqrDistances[order[j]] > distance)
                {
                    order[j + 1] = order[j];
                    j--;
                }

                order[j + 1] = index;
            }
        }
    }
}
