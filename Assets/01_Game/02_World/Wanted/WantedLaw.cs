// The law faction seam. The id is duplicated here (and in the shared patch's FactionIds) so the wanted host
// compiles and runs before the patch lands: FactionManager.AdjustStanding creates a missing standing state
// itself, so the only thing the patch adds is the definition the UI reads for a display name.
using Zombera.Factions;

namespace Zombera.Wanted.Host
{
    public static class WantedLaw
    {
        public const string FactionId = "law.police";

        /// <summary>Materialises the standing row early so a status query always has an answer.</summary>
        public static void EnsureStanding()
        {
            var manager = FactionManager.Instance;
            if (manager == null) return;
            manager.GetOrCreateStanding(FactionId);
        }

        /// <summary>Applies one standing delta and returns the resulting standing, or 0 when no manager exists.</summary>
        public static int Apply(int delta, string reason)
        {
            var manager = FactionManager.Instance;
            if (manager == null) return 0;
            manager.AdjustStanding(FactionId, delta, reason);
            return manager.TryGetStanding(FactionId, out FactionStandingState state) ? state.standingValue : 0;
        }
    }
}
