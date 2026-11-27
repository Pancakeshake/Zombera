// Pure throttle + keying rules shared by the host's witness/report paths (trespass, takedown, pickpocket).
namespace Zombera.AI.Perception
{
    /// <summary>One trespass report per (observer, target, house) per window; kept pure so it is testable.</summary>
    public static class TrespassThrottleRules
    {
        /// <summary>Wanted/police asked for 1 report per observer+target+house per 10 s.</summary>
        public const float WindowSeconds = 10f;

        /// <summary>
        ///     True when a report may be written. A never-reported key (a sentinel at or below 0) always reports;
        ///     a clock that went backwards (scene reload / unscaled restart) also reports rather than waiting.
        /// </summary>
        public static bool ShouldReport(float lastReportedAt, float now)
        {
            if (lastReportedAt <= 0f) return true;
            if (now < lastReportedAt) return true;
            return now - lastReportedAt >= WindowSeconds;
        }
    }

    /// <summary>
    ///     Stable witness-ledger keys from plain ids. An observer that came from the population layer keeps its
    ///     Person identity (so one person is one witness across bodies); everyone else is keyed by unit instance id.
    /// </summary>
    public static class WitnessKeyMath
    {
        public static long ObserverKey(int personId, int unitInstanceId)
        {
            return personId >= 0 ? Zombera.Perception.PerceptionKeys.Person(personId)
                : Zombera.Perception.PerceptionKeys.Unit(unitInstanceId);
        }

        public static long VictimKey(int personId, int unitInstanceId)
        {
            return personId >= 0 ? Zombera.Perception.PerceptionKeys.Person(personId)
                : Zombera.Perception.PerceptionKeys.Unit(unitInstanceId);
        }
    }

    /// <summary>
    ///     The pure classification rules behind combat witness reports: which hits are Assault and which deaths
    ///     are Murder. Hostility is the caller's (FactionManager.AreUnitsHostile) answer; this type never guesses.
    /// </summary>
    public static class WitnessClassification
    {
        /// <summary>A hit is Assault only when it landed on another living, non-zombie, non-hostile unit.</summary>
        public static bool IsAssault(
            bool didHit,
            bool hasAttacker,
            bool hasDefender,
            bool sameUnit,
            bool attackerIsZombie,
            bool defenderIsZombie,
            bool hostile)
        {
            if (!didHit || !hasAttacker || !hasDefender || sameUnit) return false;
            if (attackerIsZombie || defenderIsZombie) return false;
            return !hostile;
        }

        /// <summary>A death is Murder only when a known non-zombie killer killed a non-zombie, non-hostile unit.</summary>
        public static bool IsMurder(
            bool hasKiller,
            bool sameUnit,
            bool killerIsZombie,
            bool victimIsZombie,
            bool hostile,
            bool takedownAlreadyRecorded)
        {
            if (!hasKiller || sameUnit) return false;
            if (killerIsZombie || victimIsZombie) return false;
            if (takedownAlreadyRecorded) return false;
            return !hostile;
        }

        /// <summary>True when a death at <paramref name="now" /> is the takeover of a just-resolved takedown.</summary>
        public static bool IsRecentTakedown(bool sameTarget, float resolvedAt, float now, float windowSeconds)
        {
            if (!sameTarget) return false;
            if (resolvedAt <= 0f || now < resolvedAt) return false;
            return now - resolvedAt <= windowSeconds;
        }
    }
}
