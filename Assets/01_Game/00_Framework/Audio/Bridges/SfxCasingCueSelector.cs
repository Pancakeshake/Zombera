// Scope: pure, allocation-free mapping from a landed casing's caliber to the v3p casing cue.

#region

using Zombera.Combat.Firearms;

#endregion

namespace Zombera.Audio
{
    /// <summary>
    ///     Selection table for <c>CasingLandedEvent</c>. Static and stateless: no Unity types, no allocation.
    ///     A null result means "silent" for an unknown caliber (including <see cref="CasingCaliber.None" />).
    /// </summary>
    public static class SfxCasingCueSelector
    {
        public static SfxCueKind? Select(CasingCaliber caliber)
        {
            switch (caliber)
            {
                case CasingCaliber.P9: return SfxCueKind.CasingPistol;
                case CasingCaliber.R556:
                case CasingCaliber.R762: return SfxCueKind.CasingRifle;
                case CasingCaliber.Sg: return SfxCueKind.CasingShotgun;
                case CasingCaliber.B50: return SfxCueKind.CasingHeavy;
                default: return null;
            }
        }
    }
}
