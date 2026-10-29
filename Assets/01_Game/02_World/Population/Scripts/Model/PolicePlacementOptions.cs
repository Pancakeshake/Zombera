// PolicePlacementOptions.cs
// Scope: the named constants the deterministic police placement is configured with. The defaults are the
// user-approved rules from the Wanted/Police plan; the generator takes an instance so an offline parity run can
// switch police placement off without changing any other part of generation. Unity-free on purpose.

namespace Zombera.World.Population
{
    /// <summary>Tunable police-placement rule set. Every rule has a named constant; none is repeated inline.</summary>
    public sealed class PolicePlacementOptions
    {
        /// <summary>One station per this many residents, plus the mandatory first station.</summary>
        public const int ResidentsPerExtraStation = 1500;

        /// <summary>Officers every city fields per station, unless the resident formula asks for more.</summary>
        public const int MinOfficersPerStation = 2;

        /// <summary>One officer per this many residents, on top of <see cref="MinOfficersPerStation" />.</summary>
        public const int ResidentsPerOfficer = 150;

        /// <summary>
        ///     Fixed salt mixed into the police RNG stream. It keeps the stream independent of every stream the
        ///     pre-police generator consumed, so adding officers cannot move a single other record.
        /// </summary>
        public const ulong PoliceSalt = 0xC0FFEE5EED1234ABUL;

        /// <summary>False generates the pre-change city, for the untouched-fields parity check only.</summary>
        public bool Enabled = true;
    }
}
