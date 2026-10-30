// Squad threat posture: raise-only state machine, decay timer, priority steps and Alert pause rule.
using System;

namespace Zombera.Jobs
{
    public sealed class ThreatPostureModel
    {
        public const float AlertToWaryHours = 1f;
        public const float WaryToCalmHours = 2f;

        public ThreatPosture Posture { get; private set; }
        public float LastRaiseHour { get; private set; }
        public string Reason { get; private set; }

        public void Raise(ThreatPosture to, float gameHourNow, string reason)
        {
            // A raise to the current level refreshes the decay timer (PLAN 9.1: decay is measured from the
            // last raise); a lower raise must never lower the posture nor touch the higher level's timer.
            if ((int)to < (int)Posture)
            {
                return;
            }

            Posture = to;
            LastRaiseHour = gameHourNow;
            Reason = reason;
        }

        public void Restore(ThreatPosture posture, float lastRaiseHour, string reason)
        {
            Posture = posture;
            LastRaiseHour = lastRaiseHour;
            Reason = reason;
        }

        public void Tick(float gameHourNow)
        {
            var elapsed = gameHourNow - LastRaiseHour;
            if (elapsed < 0f)
            {
                elapsed = 0f;
            }

            if (Posture == ThreatPosture.Alert && elapsed >= WaryToCalmHours)
            {
                Posture = ThreatPosture.Calm;
                return;
            }

            if (Posture == ThreatPosture.Alert && elapsed >= AlertToWaryHours)
            {
                Posture = ThreatPosture.Wary;
                return;
            }

            if (Posture == ThreatPosture.Wary && elapsed >= WaryToCalmHours)
            {
                Posture = ThreatPosture.Calm;
            }
        }

        public int EffectivePriority(string columnId, int stored, bool playerSet) =>
            EffectivePriorityFor(Posture, columnId, stored, playerSet);

        public bool IsPaused(string columnId) => IsPausedFor(Posture, columnId);

        public static int EffectivePriorityFor(
            ThreatPosture posture,
            string columnId,
            int stored,
            bool playerSet)
        {
            if (stored <= 0)
            {
                return 0;
            }

            // Only a player click may create a priority 1; an untrusted saved 1 degrades to 2.
            if (stored == 1)
            {
                return playerSet ? 1 : 2;
            }

            var value = stored > 4 ? 4 : stored;
            if (posture != ThreatPosture.Wary)
            {
                return value;
            }

            if (JobColumns.IsNoisyOutdoor(columnId))
            {
                return value < 4 ? value + 1 : 4;
            }

            if (JobColumns.IsGuardOrPatrol(columnId))
            {
                return value > 2 ? value - 1 : 2;
            }

            return value;
        }

        public static bool IsPausedFor(ThreatPosture posture, string columnId) =>
            posture == ThreatPosture.Alert && JobColumns.PausesOnAlert(columnId);
    }
}
