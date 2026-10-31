// SquadAutoEngage - melee standoff. The main partial owns scanning, targeting and the Engage branch;
// this partial owns only WHERE a non-ranged member stops. The decision itself is the Unity-free
// MeleeStopDistance type.
//
// Why not reuse CombatEncounterManager.ResolveMeleeReach: it is private and that file is out of scope
// for this change, so the same rule is resolved here from the same two sources it reads - the equipped
// melee asset's reachMeters, then requiredMeleeHitRange through that manager's public
// RequiredMeleeHitRange accessor. Ranged members never touch this path.
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat.Melee;
using Zombera.Data;

namespace Zombera.Systems
{
    public sealed partial class SquadAutoEngage
    {
        /// <summary>
        ///     The radius at which a melee member stops and swings. Kept inside the equipped weapon's real
        ///     reach; with no melee data the encounter manager's centre-to-centre hit range (code default
        ///     1.0 m) is the reach, so a fist fighter stops at 0.9 m rather than outside its own swing.
        /// </summary>
        private float ResolveMeleeStopRadius()
        {
            return MeleeStopDistance.StopRadius(
                approachDistance,
                ResolveMeleeReachMeters(),
                MeleeStopDistance.DefaultMarginMeters,
                MeleeStopDistance.MinimumStopMeters);
        }

        private float ResolveMeleeReachMeters()
        {
            var weapon = ResolveWeaponSystem();
            var data = weapon != null ? weapon.EquippedWeapon : null;
            var melee = data != null ? data.meleeWeaponData : null;
            if (melee != null && melee.reachMeters > 0f) return melee.reachMeters;

            ResolveEncounterManager();
            return _encounters != null ? _encounters.RequiredMeleeHitRange : MeleeStopDistance.FallbackReachMeters;
        }

        /// <summary>
        ///     The distance from the target centre the agent is actually SENT to. It is the stop radius
        ///     minus <see cref="UnitController.ArrivalTolerance" />, because the agent counts a move order
        ///     arrived within that tolerance of its destination. Sending it to the stop radius itself made
        ///     it halt a tolerance OUTSIDE the swing gate, so it never entered the swing branch.
        /// </summary>
        private float ResolveMeleePathRadius(float stopRadius)
        {
            var arrivalTolerance = _controller != null ? _controller.ArrivalTolerance : 0f;
            return MeleeStopDistance.PathRadius(stopRadius, arrivalTolerance);
        }

        /// <summary>
        ///     Paths to a point short of the target instead of its centre. The old call passed
        ///     <c>target.transform.position</c>, so approachDistance gated only the swing and the agent's
        ///     own stoppingDistance decided the halt - which reached 0.0 m.
        /// </summary>
        private void MoveToMeleeStop(Unit target, float stopRadius)
        {
            var position = transform.position;
            var targetPosition = target.transform.position;
            var destination = MeleeStopDistance.Destination(
                new MeleeStopPoint(position.x, position.z),
                new MeleeStopPoint(targetPosition.x, targetPosition.z),
                ResolveMeleePathRadius(stopRadius));

            _controller.MoveTo(new Vector3(destination.X, targetPosition.y, destination.Z));
        }
    }
}
