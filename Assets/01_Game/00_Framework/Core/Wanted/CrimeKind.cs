// Crime taxonomy used by the pure wanted core; heat values live in WantedTuning.
namespace Zombera.Wanted
{
    public enum CrimeKind
    {
        None = 0,
        Trespass,
        RestrictedTrespass,
        ForcedEntry,
        Pickpocket,
        FailedPickpocket,
        ContainerTheft,
        VehicleTheft,
        Assault,
        Knockout,
        Murder,
        AssaultPolice,
        KillPolice,
        Vandalism,
        PoliceVehicleTheft,
        GunDischarge
    }
}
