// Collapse01 -> police presence band and the band's response multiplier / unit cap.
namespace Zombera.Wanted
{
    public enum PolicePresence
    {
        Normal = 0,
        Strained = 1,
        Collapsing = 2,
        Gone = 3
    }

    public static class PolicePresenceModel
    {
        public static PolicePresence Classify(float collapse01, WantedTuning tuning)
        {
            if (tuning == null) return PolicePresence.Normal;
            if (collapse01 >= tuning.PresenceGone01) return PolicePresence.Gone;
            if (collapse01 >= tuning.PresenceCollapsing01) return PolicePresence.Collapsing;
            if (collapse01 >= tuning.PresenceStrained01) return PolicePresence.Strained;
            return PolicePresence.Normal;
        }

        public static float Multiplier(PolicePresence presence, WantedTuning tuning)
        {
            if (tuning == null || tuning.PresenceMultiplier == null) return 0f;
            int index = (int)presence;
            if (index < 0 || index >= tuning.PresenceMultiplier.Length) return 0f;
            return tuning.PresenceMultiplier[index];
        }

        public static int MaxPackageStars(PolicePresence presence, WantedTuning tuning)
        {
            if (tuning == null || tuning.PresenceMaxPackageStars == null) return 0;
            int index = (int)presence;
            if (index < 0 || index >= tuning.PresenceMaxPackageStars.Length) return 0;
            return tuning.PresenceMaxPackageStars[index];
        }
    }
}
