using UnityEngine;
using Zombera.Visibility;
using Zombera.World.Crowd;

namespace Zombera.World.Traffic
{
    // The rider half of the Unity binding: which pooled bikes get a rider, the one-rider-per-frame
    // instantiation through the adoption budget, the async catalog load and the distance cull.
    public sealed partial class TrafficSystem
    {
        [Header("Bike riders")]
        [Tooltip("Prefab-name substrings that carry a rider, the bike-local seat/bar/peg offsets, the " +
                 "deterministic body choice and the rider cull distance. Default: Harley only.")]
        [SerializeField] private TrafficRiderPolicy riderPolicy = new();

        private CivilianCrowdCatalog _riderCatalog;
        private bool _riderCatalogResolved;

        /// <summary>
        ///     Retries riders for bikes bound before the catalog finished loading. Only runs while traffic
        ///     target is above zero (a full outbreak has no bikes, so it has no riders), instantiates at
        ///     most one rider body per frame, and charges it to the frame's <see cref="AdoptionBudget" />.
        /// </summary>
        private void UpdateRiders()
        {
            if (riderPolicy == null || _simulation == null) return;
            if (_simulation.TargetCount <= 0)
            {
                // Full outbreak: traffic target is zero, so no rider may be visible at all.
                HideRiders();
                return;
            }

            if (!TryResolveRiderCatalog(out var catalog)) return;
            if (catalog.Count == 0) return;

            var gate = AgentVisualGate.Current;
            var needsGate = gate != null || _hiddenVisualCount > 0;
            for (var i = 0; i < _cars.Count; i++)
            {
                var car = _cars[i];
                if (!car.RiderPending || car.RiderAttachment == null) continue;
                if (!_adoption.HasTimeLeft()) return;

                var bodyIndex = riderPolicy.ResolveBodyIndex(car.Id, catalog.Count);
                var prefab = catalog.PrefabAt(bodyIndex);
                car.RiderAttachment.AttachRider(prefab, catalog.RiderController);
                car.RiderPending = false;
                _adoption.NoteStep();
                // The rider just bound: ask the gate now so its first visible frame is current.
                if (needsGate) ApplyRiderVisualGate(car, gate);
                return;
            }
        }

        private void HideRiders()
        {
            for (var i = 0; i < _cars.Count; i++)
            {
                var attachment = _cars[i].RiderAttachment;
                if (attachment != null) attachment.SetRiderVisible(false);
            }
        }

        /// <summary>
        ///     Polls the shared civilian catalog's async load; starts it once, never synchronously. Returns
        ///     false until it is ready, so a bike bound early simply keeps its rider pending.
        /// </summary>
        private bool TryResolveRiderCatalog(out CivilianCrowdCatalog catalog)
        {
            catalog = _riderCatalog;
            if (_riderCatalogResolved) return catalog != null;

            if (CivilianCrowdCatalog.TryTakeLoaded(out catalog))
            {
                _riderCatalog = catalog;
                _riderCatalogResolved = true;
                return catalog != null;
            }

            if (!CivilianCrowdCatalog.IsLoadInFlight) CivilianCrowdCatalog.BeginLoadFromResources();
            return false;
        }

        /// <summary>
        ///     Cull check on the existing height-sample cadence (not every frame): a rider past the policy
        ///     distance, or on an inactive pooled bike, is toggled off. The anchor is used because it stays
        ///     valid while the rider root itself is inactive.
        /// </summary>
        private void UpdateRiderCull(TrafficCarAgent car)
        {
            var attachment = car.RiderAttachment;
            if (attachment == null || !attachment.HasRider) return;

            var instance = car.Instance;
            var bikeActive = instance != null && instance.activeInHierarchy;
            var riderWanted = bikeActive && _simulation != null && _simulation.TargetCount > 0;
            var distance = attachment.Seat != null
                ? TrafficSpawnPolicy.HorizontalDistance(attachment.Seat.position, _focus)
                : float.PositiveInfinity;
            attachment.SetRiderVisible(riderPolicy.ShouldShowRider(distance, riderWanted));
        }
    }
}
