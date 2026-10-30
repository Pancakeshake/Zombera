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
            if (tuning == null) return 0;
            switch (crime)
            {
                case CrimeKind.Assault: return tuning.AssaultPerExtraActHeat;
                case CrimeKind.GunDischarge: return tuning.GunDischargePerExtraActHeat;
                default: return 0;
            }
        }

        public static int ExtraCap(CrimeKind crime, WantedTuning tuning)
        {
            if (tuning == null) return 0;
            switch (crime)
            {
                case CrimeKind.Assault: return tuning.AssaultExtraCap;
                case CrimeKind.GunDischarge: return tuning.GunDischargeExtraCap;
                default: return 0;
            }
        }

        public static float GroupWindowSeconds(CrimeKind crime, WantedTuning tuning)
        {
            if (tuning == null) return 0f;
            switch (crime)
            {
                case CrimeKind.Assault: return tuning.AssaultWindowSeconds;
                case CrimeKind.GunDischarge: return tuning.GunDischargeWindowSeconds;
                default: return tuning.DedupeWindowSeconds;
            }
        }

        /// <summary>Violent crimes that consume a nearby gun discharge instead of reporting it separately.</summary>
        public static bool AbsorbsGunDischarge(CrimeKind crime)
        {
            switch (crime)
            {
                case CrimeKind.Assault:
                case CrimeKind.Murder:
                case CrimeKind.AssaultPolice:
                case CrimeKind.KillPolice:
                    return true;
                default:
                    return false;
            }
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
