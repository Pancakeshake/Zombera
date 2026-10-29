#if UNITY_EDITOR
// OutbreakStartDayOverride.cs
// Editor-only helper that pins the outbreak start day for a probe/play-test session. A static set before
// play is wiped by the play-mode domain reload, so the value lives in SessionState and the static
// constructor below re-applies it in the new domain.
//
// TEST ONLY: SessionState is never saved, so a player build and a saved game are both unaffected.

using UnityEditor;
using UnityEngine;
using Zombera.Systems;

namespace Zombera.Editor
{
    /// <summary>Arms a test-only outbreak start-day override that survives the play-mode domain reload.</summary>
    [InitializeOnLoad]
    public static class OutbreakStartDayOverride
    {
        /// <summary>SessionState key holding the armed day; 0 (or absent) means no override.</summary>
        public const string SessionKey = "Zombera.PlayTest.OutbreakStartDay";

        static OutbreakStartDayOverride()
        {
            var stored = SessionState.GetInt(SessionKey, 0);
            if (stored > 0) Apply(stored);
        }

        /// <summary>Arms the override for the rest of the editor session and applies it now.</summary>
        public static string Arm(int startDay)
        {
            if (startDay <= 0) return Disarm();

            SessionState.SetInt(SessionKey, startDay);
            Apply(startDay);
            return "armed: outbreakStartDay=" + startDay + " (Editor session only; not saved)";
        }

        /// <summary>
        ///     Erases the override and turns it off. The day already applied stays until a new session
        ///     applies a schedule, because clearing must never un-start an outbreak that has begun.
        /// </summary>
        public static string Disarm()
        {
            SessionState.EraseInt(SessionKey);
            OutbreakGate.SetTestOverrideStartDay(0);
            return "disarmed: outbreakStartDay override cleared (applied day stays until the next schedule)";
        }

        /// <summary>One-line status of the override and what the gate currently reports.</summary>
        public static string Status()
        {
            var stored = SessionState.GetInt(SessionKey, 0);
            if (stored <= 0)
                return "off: no outbreakStartDay override (startDay=" + OutbreakGate.OutbreakStartDay +
                       " source=" + OutbreakGate.ScheduleSource + ")";

            return "armed: outbreakStartDay=" + stored + " (Editor session only; not saved) gate startDay=" +
                   OutbreakGate.OutbreakStartDay + " source=" + OutbreakGate.ScheduleSource;
        }

        private static void Apply(int startDay)
        {
            OutbreakGate.SetTestOverrideStartDay(startDay);
            Debug.Log("[OutbreakStartDayOverride] outbreak start day forced to " + startDay +
                      " (test override; not saved)");
        }
    }
}
#endif
