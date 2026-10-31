// R5/R6 probe entries: mounted spread, firing at a gallop, the 110-degree arc and the bow draw gate.
using System.Text;
using UnityEngine;
using Zombera.Characters.Riding;
using Zombera.Combat;
using Zombera.Riding;
using Zombera.Systems;
using Zombera.World.Input;
using Zombera.World.Riding;

namespace AgentScripts
{
    public static partial class RidingProbe
    {
        /// <summary>
        ///     The trap made visible: the mount's speed drives the spread while the rider's disabled agent still
        ///     reports zero world velocity.
        /// </summary>
        public static string SpreadNow()
        {
            var horse = SeatedHorse();
            if (horse == null) return "[FAIL] no seated horse; mount first";

            var rider = horse.Rider;
            var weapons = rider != null ? rider.GetComponent<WeaponSystem>() : null;
            var controller = rider != null ? rider.Controller : null;
            var multiplier = weapons != null ? weapons.ResolveMountSpreadMultiplier() : 1f;
            var riderVelocity = controller != null ? controller.WorldVelocity.magnitude : 0f;

            return "[spread] horseSpeed=" + horse.Speed.ToString("F2") +
                   " ratio=" + horse.SpeedRatio.ToString("F2") +
                   " gunSpread=" + multiplier.ToString("F2") +
                   " riderWorldVelocity=" + riderVelocity.ToString("F2") +
                   " aiming=" + (weapons != null && weapons.IsAiming);
        }

        /// <summary>Queues four gait-ups and holds synthetic fire 15 m ahead of the horse's nose.</summary>
        public static string FireAtGallop()
        {
            var horse = SeatedHorse();
            if (horse == null) return "[FAIL] no seated horse; mount first";

            var aim = horse.transform.position + (horse.transform.forward * 15f) + (Vector3.up * 1.2f);
            RidingSyntheticInput.Clear();
            RidingSyntheticInput.Enabled = true;
            RidingSyntheticInput.GaitUpPresses = 4;

            DirectControlSyntheticInput.Enabled = true;
            DirectControlSyntheticInput.FireHeld = true;
            DirectControlSyntheticInput.AimOverride = true;
            DirectControlSyntheticInput.AimPoint = aim;

            return "queued 4 gait-ups and held fire at " + Format(aim) +
                   "; call SpreadNow after about 2 s to read the gallop spread";
        }

        /// <summary>Evaluates the arc at both edges, just outside and directly behind the horse's yaw.</summary>
        public static string ArcCheck()
        {
            var horse = SeatedHorse();
            if (horse == null) return "[FAIL] no seated horse; mount first";

            var yaw = horse.State.YawDegrees;
            var edge = MountedAccuracy.FiringHalfArcDegrees;
            var inside = MountedAccuracy.IsWithinFiringArc(yaw, yaw + edge, edge);
            var insideNegative = MountedAccuracy.IsWithinFiringArc(yaw, yaw - edge, edge);
            var outside = MountedAccuracy.IsWithinFiringArc(yaw, yaw + edge + 0.5f, edge);
            var behind = MountedAccuracy.IsWithinFiringArc(yaw, yaw + 180f, edge);

            return "[arc] half=" + edge.ToString("F0") +
                   " inside(+)" + inside + " inside(-)" + insideNegative +
                   " outside" + outside + " behind" + behind;
        }

        /// <summary>Reports whether the mounted draw gate can open for the equipped bow and its arc.</summary>
        public static string BowDrawMounted()
        {
            var horse = SeatedHorse();
            if (horse == null) return "[FAIL] no seated horse; mount first";

            var rider = horse.Rider;
            var weapons = rider != null ? rider.GetComponent<WeaponSystem>() : null;
            var input = UnityEngine.Object.FindFirstObjectByType<PlayerInputController>(FindObjectsInactive.Include);
            var motion = MountOccupancy.TryGetMotion(rider, out var mounted) && mounted != null;

            var sb = new StringBuilder(256);
            sb.Append("[bow] equipped=").Append(weapons != null && weapons.IsBowEquipped);
            sb.Append(" charging=").Append(input != null && input.IsMountedBowCharging);
            sb.Append(" rangedActive=").Append(input != null && input.IsRangedCombatActive);
            sb.Append(" motion=").Append(motion);
            sb.Append(" arcHalf=").Append(MountedAccuracy.FiringHalfArcDegrees.ToString("F0"));
            return sb.ToString();
        }
    }
}
