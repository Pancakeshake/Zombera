// R4 probe: save and load horses through HorseSaveProvider on an in-memory GameSaveData only.
using UnityEditor;
using UnityEngine;
using Zombera.Core;
using Zombera.Systems;
using Zombera.World.Riding;

namespace AgentScripts
{
    public static partial class RidingProbe
    {
        /// <summary>
        ///     Calls the provider's OnSave and OnLoad against a fresh in-memory snapshot. It never touches
        ///     SaveManager or a save file, so it is safe to run beside a real session.
        /// </summary>
        public static string SaveRoundTrip()
        {
            if (!Application.isPlaying) return "[FAIL] not in play mode";

            var provider = UnityEngine.Object.FindFirstObjectByType<HorseSaveProvider>();
            GameObject temporaryProvider = null;
            if (provider == null)
            {
                temporaryProvider = new GameObject("RidingProbeSaveProvider");
                provider = temporaryProvider.AddComponent<HorseSaveProvider>();
            }

            try
            {
                EnsureProbePrefab();

                var before = CountSaveableHorses();
                var data = new GameSaveData();
                provider.OnSave(data);
                var saved = data.horses != null ? data.horses.Count : 0;

                provider.OnLoad(data);
                var restored = CountSaveableHorses();
                var verdict = saved == restored ? "PASS" : "FAIL";
                return "[" + verdict + "] save round trip before=" + before + " saved=" + saved +
                       " restored=" + restored;
            }
            finally
            {
                if (temporaryProvider != null) Destroy(temporaryProvider);
            }
        }

        private static void EnsureProbePrefab()
        {
            var service = RidingService.Instance;
            if (service == null || service.HorsePrefab != null) return;

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab != null) service.SetHorsePrefab(prefab);
        }

        private static int CountSaveableHorses()
        {
            var count = 0;
            for (var i = 0; i < RideableHorseRegistry.Count; i++)
            {
                if (!RideableHorseRegistry.TryGetAt(i, out var horse)) continue;
                if (horse.Owned || horse.IsDead) count++;
            }

            return count;
        }
    }
}
