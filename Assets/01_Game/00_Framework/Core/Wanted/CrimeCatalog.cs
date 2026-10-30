// Single table for crime heat, stacking window, grace and law-standing effects.
namespace Zombera.Wanted
{
    public static class CrimeCatalog
    {
        public static int BaseHeat(CrimeKind crime, WantedTuning tuning)
        {
            if (tuning == null) return 0;
            int index = (int)crime;
            int[] table = tuning.BaseHeatByCrime;
            if (index < 0 || index >= table.Length) return 0;
            return table[index];
        }

        public static int PerExtraAct(CrimeKind crime, WantedTuning tuning)
        {
            if (tuning == null || crime != CrimeKind.Assault) return 0;
            return tuning.AssaultPerExtraActHeat;
        }

        public static int ExtraCap(CrimeKind crime, WantedTuning tuning)
        {
            if (tuning == null || crime != CrimeKind.Assault) return 0;
            return tuning.AssaultExtraCap;
        }

        public static float GroupWindowSeconds(CrimeKind crime, WantedTuning tuning)
        {
            if (tuning == null) return 0f;
            return crime == CrimeKind.Assault ? tuning.AssaultWindowSeconds : tuning.DedupeWindowSeconds;
        }

        public static bool HasGrace(CrimeKind crime)
        {
            return crime == CrimeKind.Trespass;
        }

        public static int LawStandingDelta(CrimeKind crime, WantedTuning tuning)
        {
            if (tuning == null) return 0;
            if (crime == CrimeKind.AssaultPolice) return tuning.LawStandingAssaultPolice;
            if (crime == CrimeKind.KillPolice) return tuning.LawStandingKillPolice;
            return 0;
        }

        public static bool IsCrime(CrimeKind crime)
        {
            return crime != CrimeKind.None;
        }
    }
}
