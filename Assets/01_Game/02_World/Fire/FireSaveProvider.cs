// Scope: F1a world fire - ISaveProvider for lit structure fires and free-standing fire records.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Core;
using Zombera.Fire;
using Zombera.Systems;

namespace Zombera.World.Fire
{
    /// <summary>
    ///     Serializes the director's fires into <see cref="GameSaveData.fireState" /> and stages the
    ///     decoded records in <see cref="FireSaveCache" /> on load. It never instantiates a fire: roots
    ///     are rebuilt by the structure stream, and the director spawns free-standing fires on its first
    ///     tick after the load.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class FireSaveProvider : MonoBehaviour, ISaveProvider
    {
        private readonly List<FireSaveRecord> _allRecords = new(32);
        private readonly List<FireSaveRecord> _records = new(32);

        /// <summary>Same slot as the other world-content providers: after player state, before loot.</summary>
        public int Priority => 30;

        public void OnSave(GameSaveData saveData)
        {
            if (saveData == null) return;

            _allRecords.Clear();
            _records.Clear();

            var director = FireDirector.Instance;
            if (director != null) director.CollectRecords(_allRecords);

            FireSaveCache.CopyStructureRecords(_allRecords);

            var nowGameHour = FireDirector.NowGameHour();
            for (var i = 0; i < _allRecords.Count; i++)
            {
                var record = _allRecords[i];
                if (!FireSaveRules.ShouldSave(in record, nowGameHour)) continue;

                _records.Add(record);
            }

            if (_records.Count == 0)
            {
                saveData.fireState = string.Empty;
                return;
            }

            saveData.fireState = FireSaveCodec.Encode(_records, director != null ? director.SpreadState : default);
        }

        public void OnLoad(GameSaveData saveData)
        {
            FireSaveCache.Clear();
            if (saveData == null) return;

            if (string.IsNullOrEmpty(saveData.fireState))
            {
                // An empty payload is the normal shape of an old save with no fires; nothing to report.
                return;
            }

            try
            {
                var decoded = FireSaveCodec.Decode(saveData.fireState, out var spread);
                FireSaveCache.Set(decoded, spread);
            }
            catch (Exception exception)
            {
                FireSaveCache.Clear();
                Debug.LogWarning(
                    "[FireSaveProvider] Ignoring unreadable fireState: " + exception.Message,
                    this);
            }
        }
    }
}
