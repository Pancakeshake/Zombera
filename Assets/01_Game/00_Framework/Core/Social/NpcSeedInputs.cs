// Everything the deterministic profile generator is allowed to see. A plain struct so the lab needs no Unity shim.
namespace Zombera.Social
{
    public struct NpcSeedInputs
    {
        /// <summary>World/crowd/region seed already mixed by the owner of the identity (never hashed again here).</summary>
        public ulong Seed;

        /// <summary>Body id whose race prefix decides sex (HumanMale / HumanFemale, Civilian_&lt;Race&gt;_&lt;seed&gt;).</summary>
        public string BodyId;

        public NpcHouseKind HouseKind;
        public int Storeys;

        /// <summary>0 = resident household member, 1 = retiree (60-80 age band). PLAN 6 household role.</summary>
        public int WorkKind;

        public int HouseholdSize;

        /// <summary>Already-resolved display place ("Alder Street, Deadspring"); the core never resolves places itself.</summary>
        public string HomePlace;

        /// <summary>Wire name matching PLAN 5a: population | survivor | crowd | authored.</summary>
        public string SeedSource;

        public int PersonId;
        public string NpcKey;
    }

    public static class NpcWorkKind
    {
        public const int Resident = 0;
        public const int Retiree = 1;
    }
}
