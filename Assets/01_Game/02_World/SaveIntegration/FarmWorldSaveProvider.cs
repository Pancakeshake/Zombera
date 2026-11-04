// Save provider for FarmWorld: the plot field, orders and water state. Null means a fresh farm.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Core;
using Zombera.World.Farming;

namespace Zombera.Systems
{
    public sealed class FarmWorldSaveProvider : MonoBehaviour, ISaveProvider
    {
        [SerializeField] private FarmWorldHost farmWorldHost;

        private readonly HashSet<string> _loggedWarnings = new HashSet<string>();

        /// <summary>After world (1000) and player (100), before jobs (95).</summary>
        public int Priority => 98;

        public void OnSave(GameSaveData saveData)
        {
            if (saveData == null)
            {
                return;
            }

            EnsureHost();
            saveData.farm = farmWorldHost != null && farmWorldHost.World != null
                ? farmWorldHost.World.ToSave()
                : null;
        }

        public void OnLoad(GameSaveData saveData)
        {
            if (saveData == null)
            {
                return;
            }

            EnsureHost();
            if (farmWorldHost == null)
            {
                return;
            }

            var warnings = new List<string>();
            farmWorldHost.Restore(saveData.farm, warnings);
            for (var i = 0; i < warnings.Count; i++)
            {
                var warning = warnings[i];
                if (string.IsNullOrEmpty(warning) || !_loggedWarnings.Add(warning))
                {
                    continue;
                }

                Debug.LogWarning("[FarmWorldSaveProvider] " + warning, this);
            }
        }

        private void EnsureHost()
        {
            if (farmWorldHost != null)
            {
                return;
            }

            farmWorldHost = FarmWorldHost.Instance;
            if (farmWorldHost == null)
            {
                farmWorldHost = FarmWorldHost.EnsureInstalled();
            }
        }
    }
}
