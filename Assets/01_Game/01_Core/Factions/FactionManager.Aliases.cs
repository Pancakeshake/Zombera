// FactionManager.Aliases.cs
// Scope: save-compatibility handling for the obsolete law.police faction id. Police units still carry
// that member id; every standing lookup canonicalises it to Government (FactionIds.Canonical). Restoring
// a save folds a saved law.police row into the single government row so two rows can never coexist.

namespace Zombera.Factions
{
    public sealed partial class FactionManager
    {
        /// <summary>
        /// Folds a restored law.police standing into government. When the save also had a government row
        /// the lower standing (and its diplomacy state) wins; discovered is kept when either was discovered.
        /// Otherwise the police row is re-keyed as government. The law.police key is always removed.
        /// </summary>
        private void FoldPoliceStandingIntoGovernment(bool hasRestoredGovernment)
        {
            if (!_standings.TryGetValue(FactionIds.LawPolice, out var police) || police == null)
            {
                return;
            }

            _standings.Remove(FactionIds.LawPolice);

            if (hasRestoredGovernment
                && _standings.TryGetValue(FactionIds.Government, out var government)
                && government != null)
            {
                var kept = police.standingValue < government.standingValue ? police : government;
                var dropped = ReferenceEquals(kept, police) ? government : police;
                kept.factionId = FactionIds.Government;
                kept.discovered = kept.discovered || dropped.discovered;
                _standings[FactionIds.Government] = kept;
                return;
            }

            police.factionId = FactionIds.Government;
            _standings[FactionIds.Government] = police;
        }
    }
}
