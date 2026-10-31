using System.Collections.Generic;

namespace Zombera.Inventory
{
    /// <summary>
    ///     Which wardrobe slots equipment wrote, and what each slot held before, so equipment only ever undoes its
    ///     own writes. An empty recipe name means the slot was empty.
    /// </summary>
    public sealed class EquipmentWardrobeLedger
    {
        private struct Claim
        {
            public string Underlying;
            public string Written;
        }

        private readonly Dictionary<string, Claim> _claims = new();

        /// <summary>Records a write. Something else changing the slot since the last write becomes the new underlying.</summary>
        public void Record(string slot, string current, string wanted)
        {
            current ??= string.Empty;
            if (_claims.TryGetValue(slot, out var claim) && claim.Written == current)
            {
                claim.Written = wanted;
                _claims[slot] = claim;
                return;
            }

            // A save written before this ledger existed holds the worn item as the profile's own recipe.
            _claims[slot] = new Claim { Underlying = current == wanted ? string.Empty : current, Written = wanted };
        }

        /// <summary>
        ///     Drops the claim. True when the caller must write <paramref name="restore" /> (empty means clear); false
        ///     when there was no claim, or something else has changed the slot since, which then stays as it is.
        /// </summary>
        public bool TryRelease(string slot, string current, out string restore)
        {
            restore = string.Empty;
            if (!_claims.TryGetValue(slot, out var claim))
            {
                return false;
            }

            _claims.Remove(slot);
            if (claim.Written != (current ?? string.Empty))
            {
                return false;
            }

            restore = claim.Underlying;
            return true;
        }

        /// <summary>What a save should record for a slot still holding equipment's write.</summary>
        public bool TryGetUnderlying(string slot, string current, out string underlying)
        {
            underlying = string.Empty;
            if (!_claims.TryGetValue(slot, out var claim) || claim.Written != (current ?? string.Empty))
            {
                return false;
            }

            underlying = claim.Underlying;
            return true;
        }

        public void CopySlots(List<string> destination)
        {
            destination.Clear();
            destination.AddRange(_claims.Keys);
        }
    }
}
