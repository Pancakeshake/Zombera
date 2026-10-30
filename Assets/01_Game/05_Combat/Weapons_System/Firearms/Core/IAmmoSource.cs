// Ammo seam between the firearm runtime and whatever owns the reserve (the per-weapon dictionary
// today, a shared inventory pool later). CountAvailable/Take are the only reserve operations reload
// performs, so swapping this interface changes ammo ownership without touching cadence or damage.
namespace Zombera.Combat
{
    public interface IAmmoSource
    {
        int CountAvailable(string ammoId);

        /// <summary>Removes up to <paramref name="count" /> rounds and returns how many were actually taken.</summary>
        int Take(string ammoId, int count);
    }
}
