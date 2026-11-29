// Scope: the build placement cue. PlayerPlacementHost raises PlacementConfirmed for every confirmed
// piece. The host announces itself through the BuildModeChangedEvent it publishes before any
// placement can happen, so the bridge attaches there instead of searching the scene or polling.

using UnityEngine;
using Zombera.BuildingSystem;
using Zombera.Core;
using Zombera.World.Placement;

namespace Zombera.Audio
{
    public sealed partial class SfxGameplayBridge
    {
        private const string TagBuildPlace = "build.place";

        private PlacementHook _placementHook;

        private void SubscribeBuildPlace(CoreEventBus bus)
        {
            bus.Subscribe<BuildModeChangedEvent>(OnBuildModeChanged);
        }

        private void UnsubscribeBuildPlace(CoreEventBus bus)
        {
            bus.Unsubscribe<BuildModeChangedEvent>(OnBuildModeChanged);
            DetachPlacementHost();
        }

        private void OnBuildModeChanged(BuildModeChangedEvent gameEvent)
        {
            if (!(gameEvent.Source is PlayerPlacementHost host)) return;
            if (_placementHook != null && _placementHook.IsFor(host)) return;
            DetachPlacementHost();
            _placementHook = new PlacementHook(this, host);
        }

        private void DetachPlacementHost()
        {
            if (_placementHook == null) return;
            _placementHook.Dispose();
            _placementHook = null;
        }

        private void OnPlacementConfirmed(PlacementConfirmed placed)
        {
            if (!GameplayActive()) return;
            var point = placed.Pose.Position;
            Play(SfxCueKind.BuildPlace, new Vector3(point.X, point.Y, point.Z), TagBuildPlace);
        }

        /// <summary>
        /// Holds the Zombera.World host so the bridge's own fields and teardown never load that assembly;
        /// the offline SFX lab does not ship it, Unity always has it loaded.
        /// </summary>
        private sealed class PlacementHook
        {
            private readonly SfxGameplayBridge _bridge;
            private readonly PlayerPlacementHost _host;

            public PlacementHook(SfxGameplayBridge bridge, PlayerPlacementHost host)
            {
                _bridge = bridge;
                _host = host;
                host.PlacementConfirmed += OnConfirmed;
            }

            public bool IsFor(object source) => ReferenceEquals(_host, source);

            public void Dispose()
            {
                if (_host != null) _host.PlacementConfirmed -= OnConfirmed;
            }

            private void OnConfirmed(PlacementConfirmed placed) => _bridge.OnPlacementConfirmed(placed);
        }
    }
}
