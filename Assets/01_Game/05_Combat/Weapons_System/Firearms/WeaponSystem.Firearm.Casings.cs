// Shell-casing ejection hook: one call at the end of FireShot. The weapon list, the caliber and the
// port all come from WeaponData + the ammo id, so there is no per-gun code here. Port offsets are in
// the MUZZLE's own frame (behind / up / gun-right), never the view origin: the view origin is the
// muzzle, so a view-local offset would put the port outside the barrel.
using UnityEngine;
using Zombera.Combat.Firearms;
using Zombera.Data;

namespace Zombera.Combat
{
    public sealed partial class WeaponSystem
    {
        /// <summary>
        /// Closes the shot: the noise first, then the spent case. One call site keeps Shot.cs at
        /// its line budget and the two effects in the order they have always been emitted.
        /// </summary>
        private void PublishShotNoiseAndEjectCasing(WeaponData data, Vector3 muzzle, Vector3 axis)
        {
            PublishGunshotNoise(data, muzzle);
            EmitCasing(data, muzzle, axis);
        }

        private void EmitCasing(WeaponData data, Vector3 muzzle, Vector3 axis)
        {
            if (data == null || !data.EjectsCasings)
            {
                return;
            }

            if (!CasingSpec.TryForAmmoId(data.AmmoId, out var caliber) || !CasingSpec.HasCasing(caliber))
            {
                return;
            }

            ResolveCasingPort(data, muzzle, axis, caliber, out var port, out var direction);
            CasingPiles.NoteFired();
            var delay = data.CasingEjectDelaySeconds > 0f
                ? data.CasingEjectDelaySeconds
                : CasingSpec.EjectDelaySeconds(caliber);
            CasingFlightPool.Shared.Spawn(caliber, port, direction, delay);
        }

        /// <summary>
        /// Port = muzzle - barrel*behind + up*rise + right*lateral, all metres. The frame is rebuilt
        /// from the barrel and WORLD up, so the Glock's -x muzzle needs no special case and the
        /// Glock's rolled view cannot turn "up" into "down". A view-less NPC gets the same frame.
        /// </summary>
        private void ResolveCasingPort(WeaponData data, Vector3 muzzle, Vector3 axis, CasingCaliber caliber,
            out Vector3 port, out Vector3 direction)
        {
            var localPort = data.CasingPortLocal;
            if (localPort.sqrMagnitude < 0.000001f)
            {
                CasingSpec.DefaultPortLocal(caliber, out var x, out var y, out var z);
                localPort = new Vector3(x, y, z);
            }

            var localDirection = data.CasingPortDirection;
            if (localDirection.sqrMagnitude < 0.000001f)
            {
                CasingSpec.DefaultEjectDirection(out var dx, out var dy, out var dz);
                localDirection = new Vector3(dx, dy, dz);
            }

            var barrel = axis.sqrMagnitude > 0.000001f ? axis.normalized : Vector3.forward;
            if (!CasingSpec.TryResolveFrame(barrel.x, barrel.y, barrel.z,
                    out var upX, out var upY, out var upZ,
                    out var rightX, out var rightY, out var rightZ))
            {
                port = muzzle;
                direction = barrel;
                return;
            }

            CasingSpec.TryResolvePort(muzzle.x, muzzle.y, muzzle.z, barrel.x, barrel.y, barrel.z,
                localPort.x, localPort.y, localPort.z, out var portX, out var portY, out var portZ);
            port = new Vector3(portX, portY, portZ);

            // Same frame for the eject hint: x = back along the barrel, y = up, z = barrel-based right.
            var up = new Vector3(upX, upY, upZ);
            var right = new Vector3(rightX, rightY, rightZ);
            direction = (-barrel * localDirection.x) + (up * localDirection.y) + (right * localDirection.z);
        }
    }
}
