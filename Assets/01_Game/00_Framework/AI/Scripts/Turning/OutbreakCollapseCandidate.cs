// OutbreakCollapseCandidate.cs
// Opt-in marker for an NPC that may fall down during the outbreak. It only registers itself with the
// director; the decision (phase, budget, distance, weighted draw) lives in the pure core.

#region

using UnityEngine;
using Zombera.Characters;
using Zombera.Systems;

#endregion

namespace Zombera.AI.Turning
{
    /// <summary>
    ///     Put this on the NPC prefabs a designer wants to be eligible for an outbreak collapse. The
    ///     component registers in <c>OnEnable</c> and unregisters in <c>OnDisable</c>, so the director
    ///     never searches the scene for candidates.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class OutbreakCollapseCandidate : MonoBehaviour
    {
        [Tooltip("Relative chance of being drawn once this candidate is eligible.")]
        [SerializeField, Min(0f)] private float _weight = 1f;

        [Tooltip("Outbreak phase at which this NPC may start collapsing.")]
        [SerializeField] private OutbreakPhase _earliestPhase = OutbreakPhase.Incipient;

        [Tooltip("Story NPCs and other units that must never collapse on their own.")]
        [SerializeField] private bool _exempt;

        private Unit _unit;
        private UnitController _controller;
        private UnitHealth _health;

        /// <summary>True once the director has made this candidate fall; it is never drawn again.</summary>
        public bool HasCollapsed { get; set; }

        public float Weight => _weight;

        public OutbreakPhase EarliestPhase => _earliestPhase;

        public bool Exempt => _exempt;

        public UnitRole Role
        {
            get
            {
                if (_unit != null) return _unit.Role;
                return _controller != null ? _controller.Role : UnitRole.Survivor;
            }
        }

        public string UnitId =>
            _unit != null && !string.IsNullOrEmpty(_unit.UnitId) ? _unit.UnitId : name;

        public UnitHealth Health => _health;

        private void Awake()
        {
            _unit = GetComponent<Unit>();
            _controller = GetComponent<UnitController>();
            _health = GetComponent<UnitHealth>();
        }

        private void OnEnable()
        {
            OutbreakCollapseDirector.Register(this);
        }

        private void OnDisable()
        {
            OutbreakCollapseDirector.Unregister(this);
        }
    }
}
