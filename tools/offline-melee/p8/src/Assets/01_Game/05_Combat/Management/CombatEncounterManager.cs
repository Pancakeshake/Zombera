#region

using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Factions;

#endregion

namespace Zombera.Combat
{
    /// <summary>
    ///     Authoritative encounter gatekeeper and tactical exchange runner.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed partial class CombatEncounterManager : MonoBehaviour
    {
        [Header("Encounter Rules")] [SerializeField]
        private float engageRange = 1.4f;

        [SerializeField] private float disengageRange = 1.75f;
        [SerializeField] private bool singleEncounterMode;

        [Tooltip("Allow a unit to fight more than one opponent at once, so several zombies can attack the same " +
                 "survivor and several survivors can attack the same zombie. When off, a unit already fighting " +
                 "one opponent cannot open a second encounter of its own.")]
        [SerializeField]
        private bool allowMultipleEngagements = true;

        [SerializeField] private bool pauseNavigationDuringEncounter = true;
        [SerializeField] private bool persistAcrossScenes = true;

        [Header("Combat Math")] [SerializeField]
        private float baseDamage = 8f;

        [SerializeField] private float hitBias01;
        [SerializeField] private float criticalChance01 = 0.05f;
        [SerializeField] private float criticalMultiplier = 1.5f;

        [Header("Animation Sync")]
        [Tooltip("Contact point as a fraction of the announced swing. Placeholder at the measured-clip stage; " +
                 "replace with per-clip contact frames once they exist.")]
        [SerializeField]
        [Range(0f, 1f)]
        private float attackHitFraction = 0.45f;

        [Tooltip("Player.prefab:1139 sword chain window. A windup inside it advances to the next measured link; " +
                 "at the shipped 1.65 s encounter cadence every encounter swing resets to link 0.")]
        [SerializeField]
        [Min(0f)]
        private float swordComboWindowSeconds = CombatSwingCatalog.SwordComboWindowSeconds;

        [Header("Facing Validation")] [SerializeField]
        private bool requireFacingToLandHit = true;

        [SerializeField] private bool alignAttackerToDefenderBeforeAttack = true;
        [SerializeField] private bool smoothFacingDuringWindup = true;
        [SerializeField] [Min(0f)] private float facingTurnSpeedDegreesPerSecond = 720f;
        [SerializeField] [Range(0f, 180f)] private float requiredFacingAngleDegrees = 65f;

        [Header("Survivor Attack Focus")]
        [Tooltip(
            "When enabled, unarmed survivor counterattacks are locked to the encounter opponent they are currently facing most directly.")]
        [SerializeField]
        private bool lockUnarmedSurvivorCounterattacksToFocusTarget = true;

        [SerializeField] [Range(0f, 180f)] private float survivorCounterattackFocusAngleDegrees = 80f;

        [Header("Hit Distance Validation")] [SerializeField]
        private bool requireMeleeRangeToLandHit = true;

        [SerializeField] [Min(0.1f)] private float requiredMeleeHitRange = 1.0f;

        [Tooltip("Refuse a hit when something solid stands between attacker and defender. Without this, melee " +
                 "range and facing are both satisfied by two units on opposite sides of a wall.")]
        [SerializeField]
        private bool requireLineOfSightToLandHit = true;

        [SerializeField]
        [Min(0f)]
        [Tooltip("Height above the feet that the sight check is cast from.")]
        private float sightCheckEyeHeight = 1.4f;

        [Header("Knockback")] [SerializeField] [Min(0f)]
        private float knockbackImpulseForce = 5f;

        [Header("Services")] [SerializeField] private CombatTickScheduler tickScheduler;

        private readonly Dictionary<Unit, int> _encounterIdByUnit = new();
        private readonly Dictionary<long, int> _encounterIdByPair = new();
        private readonly List<int> _encounterIdsBuffer = new(32);

        // Disengage is click-time, not per-frame. It needs its own buffer because EndEncounter publishes
        // an event and a subscriber must not clear the Update loop's _encounterIdsBuffer underneath it.
        private readonly List<int> _disengageEncounterIdsBuffer = new(32);

        private readonly Dictionary<int, EncounterState> _encountersById = new();
        private readonly CombatSwingClock _swingClock = new();

        private int _nextEncounterId = 1;
        private int _swordLinkIndex;
        private float _lastSwordSwingAt = float.NegativeInfinity;

        public static CombatEncounterManager Instance { get; private set; }

        public float EngageRange => CombatTuningConfig.EngageRangeOr(Mathf.Max(0.1f, engageRange));
        public float DisengageRange => CombatTuningConfig.DisengageRangeOr(Mathf.Max(EngageRange + 0.1f, disengageRange));

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;

            if (persistAcrossScenes) DontDestroyOnLoad(gameObject);

            if (tickScheduler == null) tickScheduler = GetComponent<CombatTickScheduler>();

            if (tickScheduler == null) tickScheduler = gameObject.AddComponent<CombatTickScheduler>();
        }

        private void Update()
        {
            PruneMoveLeavers();

            if (!IsCombatAllowedForCurrentState()) return;

            // Direct-route swings belong to the manager too, so they resolve even in a scene with no encounter.
            ProcessPendingDirectSwings();

            if (_encountersById.Count == 0 || tickScheduler == null) return;

            _encounterIdsBuffer.Clear();
            foreach (var pair in _encountersById)
                _encounterIdsBuffer.Add(pair.Key);

            foreach (var encounterId in _encounterIdsBuffer)
                ProcessEncounterTick(encounterId);
        }

        private void ProcessEncounterTick(int encounterId)
        {
            if (!_encountersById.TryGetValue(encounterId, out var state)) return;

            if (!ValidateEncounter(state, out var reason))
            {
                EndEncounter(encounterId, reason);
                return;
            }

            if (!state.HasPendingAttack)
            {
                if (tickScheduler.ShouldTick(encounterId, Time.deltaTime))
                    ExecuteTick(state);

                return;
            }

            // A hitch can jump past both the contact time and the end of the swing. Resolving then would land
            // a hit after the animation finished, so the swing is dropped instead (fewer attacks is correct).
            if (Time.time > state.PendingSwingEndsAt + 1e-4f)
            {
                AbandonPendingAttack(state);
                return;
            }

            if (alignAttackerToDefenderBeforeAttack && smoothFacingDuringWindup
                && !IsManualAttacker(state.PendingAttacker))
                AlignAttackerToDefender(state.PendingAttacker, state.PendingDefender, false);

            if (Time.time >= state.PendingResolveAt)
                ResolvePendingAttack(state);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void EnsureRuntimeManager()
        {
            if (Instance != null) return;

            var existing = FindFirstObjectByType<CombatEncounterManager>();
            if (existing != null)
            {
                Instance = existing;
                return;
            }

            var go = new GameObject("CombatEncounterManager");
            go.AddComponent<CombatTickScheduler>();
            go.AddComponent<CombatEncounterManager>();
        }

        public bool IsUnitInEncounter(Unit unit)
        {
            return unit != null && _encounterIdByUnit.ContainsKey(unit);
        }

        public bool TryGetEncounterOpponent(Unit unit, out Unit opponent)
        {
            opponent = null;

            if (unit == null) return false;

            if (!_encounterIdByUnit.TryGetValue(unit, out var encounterId)) return false;

            if (!_encountersById.TryGetValue(encounterId, out var state) || state == null) return false;

            if (state.UnitA != unit && state.UnitB != unit) return false;

            opponent = state.UnitA == unit ? state.UnitB : state.UnitA;
            if (opponent is { IsAlive: true }) return true;

            opponent = null;
            return false;
        }

        public bool TryDisengageUnit(Unit unit, string reason = "manual-disengage")
        {
            if (unit == null) return false;

            var resolvedReason = string.IsNullOrWhiteSpace(reason) ? "manual-disengage" : reason;
            var disengaged = false;

            if (_encounterIdByUnit.TryGetValue(unit, out var encounterId))
            {
                EndEncounter(encounterId, resolvedReason);
                disengaged = true;
            }

            if (_encountersById.Count > 0)
            {
                // _encounterIdByUnit deliberately holds only initiators so a defender can be in several
                // encounters. A defender asking to leave still has to find its own encounters, or the next
                // round's Stop() cancels the move.
                _disengageEncounterIdsBuffer.Clear();
                foreach (var pair in _encountersById)
                {
                    var state = pair.Value;
                    if (state == null || (state.UnitA != unit && state.UnitB != unit)) continue;
                    _disengageEncounterIdsBuffer.Add(pair.Key);
                }

                for (var i = 0; i < _disengageEncounterIdsBuffer.Count; i++)
                {
                    EndEncounter(_disengageEncounterIdsBuffer[i], resolvedReason);
                    disengaged = true;
                }
            }

            // A click that actually left a fight is a leaver for as long as the order it issued stands.
            // Bow/firearm disengage callers Stop() immediately after, so their record dies on the next
            // prune; a ranged shot also releases it through the attack entry points.
            if (disengaged) RecordMoveLeaver(unit);

            return disengaged;
        }

        public bool TryStartEncounter(Unit initiator, Unit target)
        {
            return TryStartEncounter(initiator, target, out _);
        }

        public bool TryStartEncounter(Unit initiator, Unit target, out int encounterId)
        {
            encounterId = 0;

            // Deliberately attacking again ends the leave: the encounter may stop this unit from now on.
            // A zombie re-opening its fight is the initiator here, so the runner it targets keeps its record.
            ReleaseMoveLeaver(initiator);

            if (!IsCombatAllowedForCurrentState()) return false;

            if (!CanStartEncounter(initiator, target)) return false;

            // One encounter per unordered pair. Opening (b,a) after (a,b) must return the SAME id, or the pair
            // runs two independent round clocks and both sides attack twice as often as their swings allow.
            var pairKey = PairKey(initiator, target);
            if (_encounterIdByPair.TryGetValue(pairKey, out var existingId) &&
                _encountersById.ContainsKey(existingId))
            {
                encounterId = existingId;
                return true;
            }

            var initiatorInEncounter = _encounterIdByUnit.TryGetValue(initiator, out var initiatorEncounterId);
            var targetInEncounter = _encounterIdByUnit.TryGetValue(target, out var targetEncounterId);

            if (initiatorInEncounter)
            {
                // Already trading blows with this exact opponent - nothing new to open.
                if (targetInEncounter && initiatorEncounterId == targetEncounterId)
                {
                    encounterId = initiatorEncounterId;
                    return true;
                }

                // ALREADY FIGHTING SOMEONE ELSE.
                //
                // The original rule refused here, which meant a unit was committed to whichever opponent it
                // engaged first. That is what stopped a survivor being swarmed: the first zombie to reach them
                // was reserved and every later zombie was refused, so a horde attacked one at a time. Measured
                // before this change: 1 of 4 zombies could engage the same survivor.
                //
                // AllowMultipleEngagements lifts that, and each encounter keeps its own round, its own
                // CurrentAttacker and its own pending attack - ValidateEncounter is per-encounter and needs only
                // both units alive and in range - so concurrent encounters already work at runtime and only this
                // gate ever prevented them.
                if (!allowMultipleEngagements) return false;
            }

            if (singleEncounterMode && _encountersById.Count > 0) return false;

            var id = _nextEncounterId++;
            var openingAttacker = ResolveOpeningAttacker(initiator, target);

            var state = new EncounterState
            {
                EncounterId = id,
                UnitA = initiator,
                UnitB = target,
                CurrentAttacker = openingAttacker
            };

            _encountersById[id] = state;
            // Important: allow many attackers to engage the same defender by only reserving the
            // encounter slot for the initiator. Defenders may participate in multiple encounters.
            _encounterIdByUnit[initiator] = id;
            _encounterIdByPair[pairKey] = id;

            tickScheduler?.RegisterEncounter(id);

            if (pauseNavigationDuringEncounter)
            {
                if (!IsManualAttacker(initiator) && !IsMoveLeaver(initiator)) initiator.Controller?.Stop();
                if (!IsManualAttacker(target) && !IsMoveLeaver(target)) target.Controller?.Stop();
            }

            CoreEventBus.PublishGlobal(new CombatEncounterStartedEvent
            {
                EncounterId = id,
                Initiator = initiator,
                Defender = target,
                Position = (initiator.transform.position + target.transform.position) * 0.5f
            });

            encounterId = id;
            return true;
        }

        private static long PairKey(Unit a, Unit b)
        {
            var first = a.GetInstanceID();
            var second = b.GetInstanceID();
            if (first > second)
            {
                var swap = first;
                first = second;
                second = swap;
            }

            return ((long)first << 32) | (uint)second;
        }

        private bool CanStartEncounter(Unit initiator, Unit target)
        {
            if (initiator == null || target == null || initiator == target) return false;

            if (!initiator.IsAlive || !target.IsAlive) return false;

            if (!CombatPermission.CanAttack(initiator, target)) return false;

            var engageRangeSqr = EngageRange * EngageRange;
            var distanceSqr = (initiator.transform.position - target.transform.position).sqrMagnitude;
            return distanceSqr <= engageRangeSqr;
        }

        private sealed class EncounterState
        {
            public Unit CurrentAttacker;
            public int EncounterId;
#pragma warning disable S3459 // Fields assigned in CombatEncounterManager.Resolution.cs
            public bool HasPendingAttack;
            public Unit PendingAttacker;
            public Unit PendingDefender;
            public float PendingResolveAt;
            public float PendingSwingEndsAt;

            /// <summary>P2: one swing can resolve several ordered hit parts (Combo = 3) from one roll.</summary>
            public int PendingPartIndex;
            public int PendingPartCount = 1;
            public float PendingSwingStartedAt;
            public CombatSwingProfile PendingSwingProfile;
#pragma warning restore S3459
            public CombatResult PendingResult;
            public Unit UnitA;
            public Unit UnitB;
        }
    }
}
