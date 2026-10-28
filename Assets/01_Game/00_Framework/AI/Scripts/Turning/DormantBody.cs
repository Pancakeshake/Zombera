// Dormant found body: a spawned zombie instance that lies at the end of a death clip, with its AI and
// NavMeshAgent off, until the player comes close enough for DormantBodyWatcher to wake it.
//
// The #if keeps this Unity-side component out of the offline test harness, which links
// Turning/**/*.cs but references only UnityEngine.CoreModule (no AI/Animation assemblies).


using UnityEngine;
using UnityEngine.AI;

namespace Zombera.AI.Turning
{
    /// <summary>
    ///     Holds one zombie twin instance dormant on the ground. The death pose is applied one frame
    ///     after <see cref="EnterDormant" /> and then the Animator is disabled, so the zombie animation
    ///     controller cannot restore its alive presentation over the body.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DormantBody : MonoBehaviour
    {
        [SerializeField] private float _wakeRadius = 6f;
        [SerializeField] private float _wakeDelayMin = 1f;
        [SerializeField] private float _wakeDelayMax = 4f;

        private ZombieController _zombie;
        private NavMeshAgent _agent;
        private Animator _animator;
        private bool _agentWasEnabled;
        private bool _animatorWasEnabled;
        private bool _posePending;
        private int _poseFrame;

        /// <summary>True when this body was rolled to get up; bodies that never rise are not checked.</summary>
        public bool WillRise { get; private set; }

        /// <summary>Death clip index, 1..3.</summary>
        public int DeathPose { get; private set; }

        /// <summary>True while the body is held down and registered with the watcher.</summary>
        public bool IsDormant { get; private set; }

        /// <summary>Seed the spawn plan was rolled from; only used to derive the wake delay.</summary>
        internal int PlanSeed { get; set; }

        /// <summary>Set by the watcher while a wake is scheduled, so it is queued once.</summary>
        internal bool HasPendingWake { get; set; }

        internal float WakeRadiusSqr
        {
            get { return _wakeRadius * _wakeRadius; }
        }

        internal float ResolveWakeDelay()
        {
            return FoundBodyPlan.WakeDelay(PlanSeed, transform.position, _wakeDelayMin, _wakeDelayMax);
        }

        private void Awake()
        {
            CacheReferences();
        }

        /// <summary>
        ///     Turns the instance into a body on the ground: AI off, agent off, dead pose queued, and
        ///     registered for the player-distance check. The pose waits one frame so it lands after the
        ///     animation controller's own <c>OnEnable</c> restore.
        /// </summary>
        public void EnterDormant(bool willRise, int deathPose)
        {
            CacheReferences();

            if (!IsDormant)
            {
                _agentWasEnabled = _agent != null && _agent.enabled;
                _animatorWasEnabled = _animator != null && _animator.enabled;
            }

            WillRise = willRise;
            DeathPose = Mathf.Clamp(deathPose, 1, 3);
            IsDormant = true;
            HasPendingWake = false;

            if (_zombie != null) _zombie.SetActive(false);

            if (_agent != null) _agent.enabled = false;

            _posePending = true;
            _poseFrame = Time.frameCount + 1;

            DormantBodyWatcher.Register(this);
        }

        /// <summary>
        ///     Brings the body back up: animator, agent and AI on, then <see cref="ZombieController.Initialize" />
        ///     so the controller enters its Spawn (rise) state.
        /// </summary>
        public void Wake()
        {
            if (!IsDormant) return;

            IsDormant = false;
            HasPendingWake = false;
            _posePending = false;

            DormantBodyWatcher.Unregister(this);

            if (_animator != null && !_animator.enabled) _animator.enabled = true;

            if (_agent != null) _agent.enabled = true;

            if (_zombie != null)
            {
                _zombie.SetActive(true);
                _zombie.Initialize();
            }

            _agentWasEnabled = false;
            _animatorWasEnabled = false;
        }

        private void LateUpdate()
        {
            if (!_posePending || Time.frameCount < _poseFrame) return;

            _posePending = false;
            ApplyDeathPose();
        }

        private void OnDisable()
        {
            // A pooled instance comes back through SetActive(false); it must not stay dormant (or keep
            // a frozen dead pose / a disabled agent) when the spawner hands it out again.
            var wasDormant = IsDormant;

            IsDormant = false;
            WillRise = false;
            DeathPose = 0;
            HasPendingWake = false;
            _posePending = false;

            DormantBodyWatcher.Unregister(this);

            if (!wasDormant) return;

            if (_agent != null && _agentWasEnabled && !_agent.enabled) _agent.enabled = true;
            if (_animator != null && _animatorWasEnabled && !_animator.enabled) _animator.enabled = true;

            _agentWasEnabled = false;
            _animatorWasEnabled = false;
        }

        private void CacheReferences()
        {
            if (_zombie == null) _zombie = GetComponent<ZombieController>();
            if (_agent == null) _agent = GetComponent<NavMeshAgent>();
            if (_animator == null) _animator = GetComponentInChildren<Animator>();
        }

        private void ApplyDeathPose()
        {
            if (_animator == null || _animator.runtimeAnimatorController == null) return;

            var stateName = "Dead" + DeathPose;
            var stateHash = Animator.StringToHash(stateName);

            // Play at the end of the clip, evaluate once so the pose is applied, then freeze the Animator:
            // while it is enabled the zombie animation controller would keep writing the alive state.
            if (_animator.HasState(0, stateHash)) _animator.Play(stateHash, 0, 1f);
            else _animator.Play(stateName, 0, 1f);

            _animator.Update(0f);
            _animator.enabled = false;
        }
    }
}

