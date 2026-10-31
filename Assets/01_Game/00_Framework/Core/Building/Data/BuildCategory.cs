// Catalogue category for a build piece (PLAN §4.1/§4.3).
namespace Zombera.Building
{
    public enum BuildCategory
    {
        Structure = 0,
        Barricade = 1,
        Trap = 2,
        Fortify = 3,
        Station = 4,
        Storage = 5,
        Claim = 6,

        /// <summary>Farming rows (B3, approved). Appended so no serialized category value moves.</summary>
        Farm = 7
    }
}
