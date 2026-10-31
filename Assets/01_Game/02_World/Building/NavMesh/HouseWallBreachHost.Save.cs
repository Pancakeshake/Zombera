// HouseWallBreachHost.Save.cs
// Save half of HouseWallBreachHost, split out so the owner file stays under the repo's 500-line limit. It owns
// nothing new: the breach dictionary is the record, and this file only turns it into / out of the stable text
// payload that HouseWallBreachSaveProvider puts on GameSaveData.

using UnityEngine;

namespace Zombera.World.Building.Navigation
{
    public sealed partial class HouseWallBreachHost
    {
        /// <summary>Serialises the live breach set for <see cref="Zombera.Systems.ISaveProvider" />.</summary>
        public string SavePayload()
        {
            _encodeBuffer.Clear();
            foreach (var entry in _breaches.Values) _encodeBuffer.Add(entry);
            return HouseWallBreachRules.Encode(_encodeBuffer);
        }

        /// <summary>Restores a saved breach set. Malformed payloads are ignored with one warning, never guessed.</summary>
        public bool LoadPayload(string payload)
        {
            if (string.IsNullOrEmpty(payload)) return false;
            EnsureSubscribed();

            if (!HouseWallBreachRules.TryDecode(payload, _decodeBuffer, out var error))
            {
                Debug.LogWarning("[HouseWallBreach] ignoring unreadable breach payload: " + error, this);
                return false;
            }

            var added = 0;
            for (var i = 0; i < _decodeBuffer.Count; i++)
            {
                var decoded = _decodeBuffer[i];
                if (_breaches.TryGetValue(decoded.HouseKey, out var existing))
                {
                    existing.SourceHash = decoded.SourceHash;
                    for (var e = 0; e < decoded.Edges.Count; e++)
                        HouseWallBreachRules.TryAddEdge(existing.Edges, decoded.Edges[e]);
                    continue;
                }

                _breaches[decoded.HouseKey] = decoded;
                added++;
            }

            Debug.Log("[HouseWallBreach] loaded houses=" + _decodeBuffer.Count + " new=" + added, this);
            _decodeBuffer.Clear();
            ApplyToRegisteredHouses();
            return true;
        }
    }
}
