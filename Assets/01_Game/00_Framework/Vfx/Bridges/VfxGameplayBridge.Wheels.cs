using UnityEngine;
using Zombera.Characters.Vehicles;
using Zombera.Vfx;
using Zombera.Vfx.Runtime;

namespace Zombera.Vfx.Bridges
{
    public sealed partial class VfxGameplayBridge
    {
        private readonly VfxWheelScrapeLimiter _scrapeLimiter = new VfxWheelScrapeLimiter();

        /// <summary>
        ///     VehicleHitEvent is the existing bus type. The bus itself allocates (GetInvocationList per publish),
        ///     so this path is deliberately low-rate and the handler allocates nothing. A future direct call from
        ///     the vehicles chat should replace this listener when they add their scrape hook.
        /// </summary>
        private void OnVehicleHit(VehicleHitEvent hit)
        {
            if (!_scrapeLimiter.TryAccept(hit.VehicleKey, Time.time)) return;

            var impact = new VfxImpact(
                hit.Point,
                Vector3.up,
                null,
                SurfaceKind.Unknown,
                ImpactClass.VehicleScrape,
                VfxWheelRules.StrengthFor(hit.ImpactSpeed),
                VfxPriority.ActiveCombat);
            VfxService.PlayImpact(in impact);
        }
    }
}
