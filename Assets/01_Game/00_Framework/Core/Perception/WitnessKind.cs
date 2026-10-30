// What an observer witnessed; drives faction standing and police / wanted consumers.
//
// APPEND-ONLY VALUES. Existing numbers are load-bearing for the wanted/police lab, which links this enum read-only.
namespace Zombera.Perception
{
    public enum WitnessKind
    {
        Theft = 0,
        Pickpocket = 1,
        Burglary = 2,
        Trespass = 3,
        Assassination = 4,
        Knockout = 5,

        /// <summary>Property damage (Wanted maps this to its CrimeKind.Vandalism).</summary>
        Vandalism = 6,

        /// <summary>A non-lethal hostile hit on a non-zombie (Wanted maps this to CrimeKind.Assault).</summary>
        Assault = 7,

        /// <summary>A kill of a non-zombie (Wanted maps this to CrimeKind.Murder).</summary>
        Murder = 8,

        /// <summary>Taking a vehicle that is not yours (Wanted maps this to its vehicle-theft crime).</summary>
        VehicleTheft = 9,

        /// <summary>Taking a police or armed-response vehicle (Wanted maps this to its vehicle-theft crime).</summary>
        PoliceVehicleTheft = 10,

        /// <summary>Firing a gun in sight of someone with no fight nearby (Wanted maps this to a low-heat crime).</summary>
        GunDischarge = 11
    }
}
