// Snapping behaviour of a piece (PLAN §5.2). Socket pieces still fall back to the 3 m grid.
namespace Zombera.Building
{
    public enum SnapKind
    {
        Grid3m = 0,
        Socket = 1,
        Free15 = 2,
        HouseFace = 3,
        HouseOpening = 4
    }
}
