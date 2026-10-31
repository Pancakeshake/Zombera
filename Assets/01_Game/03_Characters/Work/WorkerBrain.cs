// The executor: it no longer polls for work. The board's ClaimChanged (routed by WorkManager) tells it
// which work point to walk to; monitoring only keeps the claim and keeps re-pathing if needed.
using UnityEngine;
using UnityEngine.AI;
using Zombera.Systems;

namespace Zombera.Characters.Work
{
    [DisallowMultipleComponent]
    public sealed partial class WorkerBrain : MonoBehaviour
    {
        [SerializeField] private SquadMember squadMember;
        [SerializeField] private NavMeshAgent navAgent;

        /// <summary>Upper bound on the monitor cadence for a far worker; also the old poll interval.</summary>
        [SerializeField] [Min(0.25f)] private float pollIntervalSeconds = 0.75f;

        [SerializeField] [Min(0.05f)] private float monitorIntervalSeconds = 0.2f;

        [SerializeField] [Min(0.5f)] private float interactionRange = 2.2f;

        private long _workerId;
        private float _monitorTimer;
        private bool _hasClaim;
        private bool _resumeAfterCombatHold;
        private bool _wasDirectlyControlled;

        internal SquadMember Member => squadMember;

        internal long WorkerId => _workerId;

        private bool IsCombatHeld => squadMember != null && squadMember.IsHeldForCombat;
    }
}
