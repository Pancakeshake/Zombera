// Outcome of linking and powering one load.
namespace Zombera.Power
{
    public enum PowerLoadState
    {
        Unlinked = 0,
        SwitchedOff = 1,
        NoSource = 2,
        Shed = 3,
        Powered = 4
    }
}
