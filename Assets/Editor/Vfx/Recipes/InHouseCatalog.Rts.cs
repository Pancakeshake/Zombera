using Zombera.Vfx;
using Zombera.Vfx.Runtime;

namespace Zombera.Vfx.Editor
{
    /// <summary>
    ///     One-shot RTS markers. They are never priority-evicted by the budget; category caps and the per-frame
    ///     admission limit still apply. No RTS prefab or definition requests a light.
    /// </summary>
    public static partial class InHouseCatalog
    {
        internal static readonly InHouseEffect[] Rts =
        {
            new InHouseEffect("rts.order.move", "RtsOrderMove", VfxCategory.Rts, OverdrawClass.Small,
                2, 8, InHouseTexture.Ring, new InHouseColor(0.25f, 1f, 0.35f, 0.9f),
                0.6f, 2.4f, 1.4f, 1, 0f, InHouseShape.Ring, false, false),
            new InHouseEffect("rts.order.attack", "RtsOrderAttack", VfxCategory.Rts, OverdrawClass.Small,
                2, 8, InHouseTexture.Ring, new InHouseColor(1f, 0.2f, 0.15f, 0.9f),
                0.6f, 2.4f, 1.4f, 1, 0f, InHouseShape.Ring, false, false),
            new InHouseEffect("rts.levelup", "RtsLevelUp", VfxCategory.Rts, OverdrawClass.Medium,
                2, 8, InHouseTexture.Ring, new InHouseColor(1f, 0.85f, 0.3f, 0.95f),
                0.6f, 1.2f, 1.2f, 1, 0f, InHouseShape.Ring, false, false)
        };
    }
}
