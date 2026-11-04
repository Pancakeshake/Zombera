// ISaveProvider for the landscaping section. It iterates the runtime's own tile
// registry (never FindObjectsByType per tile) and hands in-progress jobs back to
// the runtime after load; tile reapply happens on TileAppliedForGameplay in a catalog
// session, or on the runtime's adopted-terrain pass when the catalog never reaches ContentReady.
using UnityEngine;
using Zombera.Core;
using Zombera.Landscaping;
using Zombera.Systems;

namespace Zombera.World.Landscaping
{
    public sealed class LandscapeSaveProvider : MonoBehaviour, ISaveProvider
    {
        [SerializeField] private LandscapingRuntime runtime;

        public int Priority => 40;

        public void OnSave(GameSaveData saveData)
        {
            if (saveData == null)
            {
                return;
            }

            EnsureReferences();
            saveData.landscape ??= new LandscapeSaveData();
            if (runtime == null)
            {
                saveData.landscape.tiles.Clear();
                saveData.landscape.jobs.Clear();
                return;
            }

            runtime.CaptureInto(saveData.landscape);
        }

        public void OnLoad(GameSaveData saveData)
        {
            if (saveData?.landscape == null)
            {
                return;
            }

            EnsureReferences();
            runtime?.LoadFrom(saveData.landscape);
        }

        private void EnsureReferences()
        {
            if (runtime == null)
            {
                runtime = Object.FindFirstObjectByType<LandscapingRuntime>(FindObjectsInactive.Include);
            }
        }
    }
}
