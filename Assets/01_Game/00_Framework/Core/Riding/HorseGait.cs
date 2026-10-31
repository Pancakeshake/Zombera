// Horse gaits, ordered by speed so a gait press is a single step on the enum.
namespace Zombera.Riding
{
    /// <summary>Gait ladder from standing still to the fastest trained gallop.</summary>
    public enum HorseGait
    {
        Halt = 0,
        Walk = 1,
        Trot = 2,
        Canter = 3,
        Gallop = 4
    }
}
