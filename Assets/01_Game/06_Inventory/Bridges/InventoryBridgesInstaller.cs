using UnityEngine;

namespace Zombera.Inventory.Bridges
{
    /// <summary>
    /// Installs the real Stealth / Population / UMA Zombies implementations into
    /// <see cref="InventorySeams" /> and <see cref="CorpseOutfitSources" />. Idempotent: the same
    /// instances are re-installed on every call and the seams ignore that, so no log storm results.
    /// </summary>
    public static class InventoryBridgesInstaller
    {
        private static readonly NoiseEventSearchSink _noise = new NoiseEventSearchSink();
        private static readonly PerceptionTheftReporter _theft = new PerceptionTheftReporter();
        private static readonly PopulationHouseResidency _residency = new PopulationHouseResidency();
        private static readonly PopulationOutbreakStageSource _stages = new PopulationOutbreakStageSource();
        private static readonly BakedBodyCorpseOutfitSource _outfits = new BakedBodyCorpseOutfitSource();

        private static bool _installed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            EnsureInstalled();
        }

        public static void EnsureInstalled()
        {
            InventorySeams.InstallNoiseSink(_noise);
            InventorySeams.InstallTheftReporter(_theft);
            InventorySeams.InstallHouseResidency(_residency);
            InventorySeams.InstallOutbreakStageSource(_stages);
            if (!ReferenceEquals(CorpseOutfitSources.Current, _outfits))
            {
                CorpseOutfitSources.Current = _outfits;
            }

            if (_installed)
            {
                return;
            }

            _installed = true;
            Debug.Log("[InventoryBridgesInstaller] Installed Stealth noise/theft, Population residency/outbreak " +
                      "and UMA Zombies corpse outfits.");
        }
    }
}
