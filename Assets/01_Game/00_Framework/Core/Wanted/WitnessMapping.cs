// Pure mapping from Stealth's witness kinds to wanted crimes, plus deterministic act identity.
//
// The witness kind is an INT on purpose: the offline wanted-core test project links Core/Wanted only, so
// this file must not depend on Zombera.Perception (which lives in Core but is not part of that link set).
// The numbers are Stealth's append-only WitnessKind values; the host adapter passes (int)record.Kind.
namespace Zombera.Wanted
{
    public static class WitnessMapping
    {
        // Zombera.Perception.WitnessKind, mirrored by value. APPEND-ONLY.
        public const int Theft = 0;
        public const int Pickpocket = 1;
        public const int Burglary = 2;
        public const int Trespass = 3;
        public const int Assassination = 4;
        public const int Knockout = 5;
        public const int Vandalism = 6;
        public const int Assault = 7;
        public const int Murder = 8;
        public const int VehicleTheft = 9;          // hotwire or carjack of a civilian car
        public const int PoliceVehicleTheft = 10;   // the same act on a police / armed-response car
        public const int GunDischarge = 11;         // a shot seen by a witness, VictimKey 0

        /// <summary>The coarse witness kind to the precise crime the wanted catalogue knows.</summary>
        public static CrimeKind Map(int witnessKind)
        {
            switch (witnessKind)
            {
                case Theft: return CrimeKind.ContainerTheft;
                case Pickpocket: return CrimeKind.Pickpocket;
                case Burglary: return CrimeKind.ContainerTheft;
                case Trespass: return CrimeKind.Trespass;
                case Assassination: return CrimeKind.Murder;
                case Knockout: return CrimeKind.Knockout;
                case Vandalism: return CrimeKind.Vandalism;
                case Assault: return CrimeKind.Assault;
                case Murder: return CrimeKind.Murder;
                case VehicleTheft: return CrimeKind.VehicleTheft;
                case PoliceVehicleTheft: return CrimeKind.PoliceVehicleTheft;
                case GunDischarge: return CrimeKind.GunDischarge;
                default: return CrimeKind.None;
            }
        }

        /// <summary>Upgrades a civilian assault/murder when the victim role resolves to a police officer.</summary>
        public static CrimeKind WithPoliceVictim(CrimeKind crime, bool victimIsPolice)
        {
            if (!victimIsPolice) return crime;
            if (crime == CrimeKind.Assault) return CrimeKind.AssaultPolice;
            if (crime == CrimeKind.Murder) return CrimeKind.KillPolice;
            return crime;
        }

        /// <summary>A zombie never reports a crime, so its record maps to None whatever the act.</summary>
        public static CrimeKind ForObserver(CrimeKind crime, bool observerIsZombie)
        {
            return observerIsZombie ? CrimeKind.None : crime;
        }

        /// <summary>
        ///     Stable per-act identity for dedupe: one ledger record per witness per hit, so the act is the
        ///     (perpetrator, victim, kind, 0.25 s bucket) tuple. Never returns 0 (0 means "no act id" in core).
        /// </summary>
        public static uint DeriveActId(long targetKey, long victimKey, int witnessKind, float timeSeconds)
        {
            uint bucket = timeSeconds <= 0f ? 0u : (uint)(timeSeconds * 4f);
            uint hash = 2166136261u;
            hash = Mix(hash, (uint)targetKey);
            hash = Mix(hash, (uint)(targetKey >> 32));
            hash = Mix(hash, (uint)victimKey);
            hash = Mix(hash, (uint)(victimKey >> 32));
            hash = Mix(hash, (uint)witnessKind);
            hash = Mix(hash, bucket);
            return hash == 0u ? 1u : hash;
        }

        /// <summary>Deterministic seed for a keyed observer that has no PersonId (a unit).</summary>
        public static int SeedFromKey(long key)
        {
            uint hash = Mix(2166136261u, (uint)key);
            hash = Mix(hash, (uint)(key >> 32));
            return unchecked((int)hash);
        }

        private static uint Mix(uint hash, uint value)
        {
            hash ^= value;
            hash *= 16777619u;
            return hash;
        }
    }
}
