// Scope: which catalogued options the talk panel offers at all (the rest are not listed, not locked).
namespace Zombera.Social
{
    public static class SocialOptionOffering
    {
        /// <summary>
        ///     Trade is offered even when EconomyService.Instance is null: the click then resolves to a visible
        ///     generic refusal line, never to a silent no-op, so hiding it would hide a defect instead of
        ///     reporting one. Every other listed option follows the same rule.
        /// </summary>
        public static bool IsOffered(SocialOptionId id)
        {
            switch (id)
            {
                case SocialOptionId.Follow:
                case SocialOptionId.Beg:
                case SocialOptionId.Recruit:
                case SocialOptionId.Seduce:
                case SocialOptionId.Trade:
                case SocialOptionId.PoliceSurrender:
                case SocialOptionId.PoliceBribe:
                case SocialOptionId.PoliceTalkDown:
                case SocialOptionId.PoliceIntimidate:
                case SocialOptionId.PoliceFlee:
                    return true;

                default:
                    return false;
            }
        }
    }
}
