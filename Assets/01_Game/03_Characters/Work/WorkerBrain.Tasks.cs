// WorkerBrain movement helpers: walk to the claim's work point through UnitController (the central path),
// with the NavMeshAgent only as a fallback. Nothing here polls the world or allocates.
using UnityEngine;
using UnityEngine.AI;
using Zombera.Jobs;

namespace Zombera.Characters.Work
{
    public sealed partial class WorkerBrain
    {
        private void MoveToClaim(in JobClaim claim)
        {
            var target = new Vector3(claim.WorkPoint.X, transform.position.y, claim.WorkPoint.Z);
            MoveTowards(target);
        }

        private bool IsInsideClaim(in JobClaim claim)
        {
            var position = transform.position;
            var dx = position.x - claim.WorkPoint.X;
            var dz = position.z - claim.WorkPoint.Z;
            var limit = claim.Radius > 0f ? claim.Radius + 0.75f : interactionRange;
            return (dx * dx) + (dz * dz) <= limit * limit;
        }

        private bool IsNavigationActive()
        {
            var controller = squadMember != null && squadMember.Unit != null ? squadMember.Unit.Controller : null;
            if (controller != null)
            {
                return controller.IsMoving || controller.HasMoveTarget;
            }

            return navAgent != null && navAgent.enabled && navAgent.isOnNavMesh &&
                   !navAgent.isStopped && navAgent.hasPath;
        }

        private void MoveTowards(Vector3 destination)
        {
            var controller = squadMember != null && squadMember.Unit != null ? squadMember.Unit.Controller : null;
            if (controller != null)
            {
                controller.MoveTo(destination);
                return;
            }

            if (navAgent == null)
            {
                navAgent = GetComponent<NavMeshAgent>();
            }

            if (navAgent == null || !navAgent.isOnNavMesh)
            {
                return;
            }

            navAgent.isStopped = false;
            navAgent.SetDestination(destination);
        }

        private void StopNavigation()
        {
            var controller = squadMember != null && squadMember.Unit != null ? squadMember.Unit.Controller : null;
            if (controller != null)
            {
                controller.Stop();
                return;
            }

            if (navAgent != null && navAgent.isOnNavMesh)
            {
                navAgent.isStopped = true;
            }
        }

        private void ClearClaim()
        {
            _hasClaim = false;
            _monitorTimer = 0f;
            if (!IsCombatHeld)
            {
                StopNavigation();
            }
        }
    }
}
