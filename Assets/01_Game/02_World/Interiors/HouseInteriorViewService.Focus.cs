// Focus half of HouseInteriorViewService: publishes the cut-away focus to weather-time's
// Zombera.Core.Environment.GameEnvironment on REAL edges only. The pair is cached here so a repeated tick, a
// repeat storey change or a second teardown never re-raises the ambient boost. Presentation only - the
// environment never feeds this back into gameplay light.

using UnityEngine;
using Zombera.Core.Environment;
using Zombera.Interiors;

namespace Zombera.World.Interiors
{
    public sealed partial class HouseInteriorViewService
    {
        private bool _focusInside;
        private int _focusHouseId = HouseInteriorFocusRules.OutsideHouseId;

        /// <summary>Publishes after a transition has been applied, using the chunk-sync outcome to decide the pair.</summary>
        private void PublishFocusFromTransition(InteriorViewTransition transition, bool chunksSynced)
        {
            if (!HouseInteriorFocusRules.TryResolve(transition.Kind, transition.HouseId, chunksSynced,
                    _focusInside, _focusHouseId, out var inside, out var houseId)) return;

            PublishFocus(inside, houseId);
        }

        /// <summary>
        ///     Leaves the focus outside: a released view (house unregistered), or the service disabled/destroyed by
        ///     the world-scene unload. A no-op once the pair is already outside.
        /// </summary>
        private void PublishFocusOutside()
        {
            if (!HouseInteriorFocusRules.TryResolveOutside(_focusInside, _focusHouseId, out var inside, out var houseId))
                return;

            PublishFocus(inside, houseId);
        }

        private void PublishFocus(bool inside, int houseId)
        {
            _focusInside = inside;
            _focusHouseId = houseId;
            GameEnvironment.PublishInteriorFocus(inside, houseId);
            Debug.Log("[HouseInteriorViewService] interior focus inside=" + inside + " house=" + houseId, this);
        }
    }
}
