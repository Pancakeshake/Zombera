// Who controls a registered house. None is the only unowned state; Player is unique per world session, while any
// number of houses may be held by a Faction (the faction id itself is not part of the ownership type yet).

namespace Zombera.Interiors
{
    public enum HouseOwner
    {
        None = 0,
        Player = 1,
        Faction = 2,
    }
}
