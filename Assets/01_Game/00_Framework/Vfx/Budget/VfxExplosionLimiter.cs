namespace Zombera.Vfx.Runtime
{
    /// <summary>
    ///     One Large/Artillery/Hellfire/vehicle explosion may play Full in Near; every other Near large explosion
    ///     gets the stripped set. The slot is released when its one-shot leaves the budget, so the next large one
    ///     can be full again. Pure, no allocation.
    /// </summary>
    public sealed class VfxExplosionLimiter
    {
        private int _largeNearSlot = -1;

        public int LargeNearSlot => _largeNearSlot;

        public VfxVariant Select(int slot, bool largeNearCap, VfxLodBand band)
        {
            if (!largeNearCap || band != VfxLodBand.Near) return VfxVariant.Full;
            if (_largeNearSlot < 0 || _largeNearSlot == slot)
            {
                _largeNearSlot = slot;
                return VfxVariant.Full;
            }

            return VfxVariant.Stripped;
        }

        public void Release(int slot)
        {
            if (_largeNearSlot == slot) _largeNearSlot = -1;
        }

        public void Clear()
        {
            _largeNearSlot = -1;
        }
    }
}
