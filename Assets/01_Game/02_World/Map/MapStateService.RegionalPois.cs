using System.Collections.Generic;
using UnityEngine;
using Zombera.Core;
using Zombera.World.CityPipeline.WorldBuilder.State;

namespace Zombera.World
{
    public sealed partial class MapStateService
    {
        private const float RegionalDiscoveryRadius = 90f;
        private readonly HashSet<string> _regionalPoiIds = new();
        private WorldStateManager _regionalWorldState;
        private long _regionalMapRevision = -1;
        private float _nextRegionalMapRefresh;

        private void UpdateRegionalPois(Vector3 playerPosition)
        {
            if (Time.unscaledTime < _nextRegionalMapRefresh ||
                GameManager.Instance == null || GameManager.Instance.CurrentState != GameState.Playing)
                return;
            _nextRegionalMapRefresh = Time.unscaledTime + 1f;
            _regionalWorldState ??= FindFirstObjectByType<WorldStateManager>();
            if (_regionalWorldState == null || !_regionalWorldState.HasState)
                return;
            _regionalWorldState.RevealRegionalSites(new Vector2(playerPosition.x, playerPosition.z),
                RegionalDiscoveryRadius);
            if (_regionalMapRevision == _regionalWorldState.Revision)
                return;
            _regionalMapRevision = _regionalWorldState.Revision;
            RefreshRegionalMarkers();
        }

        private void RefreshRegionalMarkers()
        {
            var visible = new HashSet<string>();
            foreach (var site in _regionalWorldState.CopyDiscoveredRegionalSites())
            {
                var id = site.id.ToString();
                visible.Add(id);
                var label = site.archetypeId == "BusStop" ? site.mapMarkerId + " · Bus stop" : site.archetypeId;
                if (!string.IsNullOrEmpty(site.regionalHazard))
                    label += " · " + site.regionalHazard;
                RegisterPoi(new MapPoiRuntimeData(id, label,
                    new Vector3(site.positionXZ.x, 0f, site.positionXZ.y)));
            }
            foreach (var id in _regionalPoiIds)
                if (!visible.Contains(id))
                    UnregisterPoi(id);
            _regionalPoiIds.Clear();
            _regionalPoiIds.UnionWith(visible);
        }
    }
}
