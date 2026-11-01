#region

using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Characters.Work;
using Zombera.Combat;
using Zombera.Core;
using Zombera.Data;

#endregion

namespace Zombera.Systems
{
    /// <summary>
    ///     Makes an idle squad member engage nearby enemies on its own.
    /// </summary>
    /// <remarks>
    ///     WHY THIS EXISTS. Every squad member could already attack - UnitCombat.Attack resolves cooldown, target
    ///     selection, weapon damage and the unarmed fallback - but NOTHING CALLED IT. The only callers were
    ///     CommandSystem, reached by a manual Attack order, and the player's own input. So a squad of four would
    ///     stand and watch while one of them fought, and "kill one zombie and the rest do nothing" was not a
    ///     missing behaviour so much as a missing caller.
    ///
    ///     The stance enum already promised this - MemberStance.Aggressive is documented as "Engages any nearby
    ///     enemy without waiting for orders" - and nothing read it. This is the thing that reads it.
    ///
    ///     IT REUSES THE ORDER PATH RATHER THAN INVENTING A SECOND ONE. Engagement marks the target on UnitCombat
    ///     and calls Attack, which is exactly what ExecuteMemberAttack does for a manual order, so auto-engagement
    ///     and ordered attacks behave identically once they start.
    ///
    ///     THROTTLED, because UnitManager.FindNearbyEnemies walks the unit registry. The player's own auto-engage
    ///     is throttled the same way and for the same reason; scanning per member per frame with twenty members
    ///     would be twenty world walks every frame.
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed partial class SquadAutoEngage : MonoBehaviour
    {
        [Header("Engagement")]
        [Tooltip("Seconds between enemy scans. The scan walks the unit registry, so it is deliberately slow.")]
        [SerializeField]
        [Min(0.05f)]
        private float scanIntervalSeconds = 0.5f;

        [Tooltip("How far a member will look for something to fight.")]
        [SerializeField]
        [Min(0.1f)]
        private float engageRadius = 12f;

        [Tooltip("How close a member tries to get before swinging. Melee encounters need roughly 1.4 m.")]
        [SerializeField]
        [Min(0.1f)]
        private float approachDistance = 1.1f;

        [Tooltip("Ranged standoff as a fraction of the weapon's effective range. Guns and bows stop and fire here.")]
        [SerializeField]
        [Range(0.1f, 1f)]
        private float rangedStandoffRangeFraction = 0.8f;

        [Tooltip("Re-path toward the target at most this often, so a moving enemy does not restart the path " +
                 "every scan.")]
        [SerializeField]
        [Min(0.1f)]
        private float repathIntervalSeconds = 1.5f;

        [Header("Rules")]
        [Tooltip("Neutral members help with a fight already in progress. Turn off to require the Aggressive stance.")]
        [SerializeField]
        private bool neutralMembersJoinExistingFights = true;

        [Tooltip("Leave this on to keep members fighting only what is already engaged. Off means they will also " +
                 "start fights with anything hostile in range.")]
        [SerializeField]
        private bool onlyHelpExistingFights;

        [Tooltip("How many members may focus the SAME enemy at once. UnitCombat already limits one unit to a " +
                 "0.5s swing, so without a cap four members on one zombie multiply that rate by four. Raise it " +
                 "for concentrated fire, set it to 1 to make the squad spread out completely.")]
        [SerializeField]
        [Range(1, 8)]
        private int maxSharersPerTarget = 2;

        [Header("Line of Sight")]
        [Tooltip("Only pick a target the member can actually see. Without this a member picks the nearest enemy, " +
                 "paths to the wall of whatever building it is standing in, and swings at that wall - the swing " +
                 "itself is refused, but only after the walk has already been wasted.")]
        [SerializeField]
        private bool requireLineOfSightToEngage = true;

        [Tooltip("Drop a target that becomes occluded while closing on it. A target with no sight probe of its own " +
                 "falls back to a plain raycast using this mask.")]
        [SerializeField]
        private LayerMask fallbackSightBlockerMask = ~0;

        [Tooltip("Chest height for the fallback probe, matching UnitCombat's own sight check.")]
        [SerializeField]
        [Min(0f)]
        private float fallbackSightCheckEyeHeight = 1.4f;

        private SquadMember _member;
        private Unit _unit;
        private UnitController _controller;
        private UnitCombat _combat;
        private WeaponSystem _weaponSystem;
        private UnitHealth _health;
        private CombatEncounterManager _encounters;

        // Frame of the last weapon lookup, so a member that genuinely has no WeaponSystem pays at most one
        // GetComponent per frame instead of one per engagement scan (see ResolveWeaponSystem).
        private int _weaponLookupFrame = -1;

        private readonly List<Unit> _scanBuffer = new(32);

        private float _nextScanAt;
        private float _nextRepathAt;
        private Unit _currentTarget;

        private void Awake()
        {
            _member = GetComponent<SquadMember>();
            _unit = GetComponent<Unit>();
            _controller = GetComponent<UnitController>();
            _combat = GetComponent<UnitCombat>();
            _weaponSystem = GetComponent<WeaponSystem>();
            _health = GetComponent<UnitHealth>();
            BindOutOfAmmoInventory();
        }

        private void OnDisable()
        {
            ReleaseTarget();
            UnbindOutOfAmmoInventory();
            EndOutOfAmmoBranch();
        }

        private void Update()
        {
            if (Time.time < _nextScanAt) return;
            _nextScanAt = Time.time + Mathf.Max(0.05f, scanIntervalSeconds);

            if (!CanEngage()) { ReleaseTarget(); EndBranchOnLeavingEngagement(); return; }

            // A player MOVE order owns this member's movement until it has been stationary for a full
            // second. Nothing here may chase, stop, shoot, claim or retreat while it is in flight - and
            // EndBranchOnLeavingEngagement is deliberately NOT called, because a retreat branch would
            // Stop() the ordered path. ReleaseTarget drops the mark and lease without touching movement.
            if (_member != null)
            {
                // Both flags: a pending path can stand still with HasMoveTarget set, so motion alone ends the latch.
                _member.TickMoveOrderInFlight(Time.time,
                    _controller != null && (_controller.IsMoving || _controller.HasMoveTarget));
                if (_member.IsMoveOrderInFlight)
                {
                    ReleaseTarget();
                    return;
                }
            }

            // The out-of-ammo retreat owns this scan when it is still running; a melee swap falls through
            // to the ordinary melee standoff below, and an ammo return ends the branch on the same scan.
            if (TickOutOfAmmoResponse()) return;

            // Keep fighting what we already picked while it is alive; only look for a new target when it is not.
            if (_currentTarget != null && !_currentTarget.IsAlive) ReleaseTarget();

            if (_currentTarget != null && IsOccluded(_currentTarget)) ReleaseTarget();

            if (_currentTarget == null) _currentTarget = FindTarget();
            if (_currentTarget == null)
            {
                SetCombatHold(false);
                return;
            }

            // CLAIM A SHARE OF THE TARGET BEFORE ENGAGING.
            //
            // Every member picks the nearest enemy, so without this they all converge on one and multiply the
            // squad's damage by its size. A failed claim sends the member back to look for something else - which
            // is what spreads them across the group instead of stacking on the first zombie they see.
            if (!SquadTargetClaims.TryClaim(_unit, _currentTarget, maxSharersPerTarget))
            {
                _currentTarget = null;
                var alternative = FindTarget();
                if (alternative == null || !SquadTargetClaims.TryClaim(_unit, alternative, maxSharersPerTarget))
                {
                    SetCombatHold(false);
                    return;
                }

                _currentTarget = alternative;
            }

            SetCombatHold(true);
            Engage(_currentTarget);
        }

        /// <summary>True when this member is allowed and able to pick a fight right now.</summary>
        private bool CanEngage()
        {
            if (_unit == null || _combat == null) return false;
            if (_health != null && _health.IsDead) return false;
            if (_member != null && !_member.IsAvailableForOrders()) return false;
            if (!_unit.IsAlive) return false;

            // A directly controlled member fights only when the player swings; auto-engage stands aside.
            if (DirectControlRegistry.IsDirectlyControlled(_unit)) return false;

            // A dead or downed member does not fight.
            var stance = _member != null ? _member.Stance : MemberStance.Neutral;

            // A member set to Fight answers an Alert even from Passive or Defensive. FallBack members keep
            // their stance rule: a Defensive member with a target in range still engages, and that combat
            // hold then beats fall back. One allocation-free lookup per scan.
            var alertFight = IsAlertFight();

            switch (stance)
            {
                case MemberStance.Passive:
                    return alertFight;

                case MemberStance.Aggressive:
                    return true;

                case MemberStance.Defensive:
                    // Holds position and only answers what is already hitting it.
                    return alertFight || IsBeingAttacked();

                default:
                    return neutralMembersJoinExistingFights;
            }
        }

        /// <summary>True at Alert for a member whose per-member response is Fight.</summary>
        private bool IsAlertFight()
        {
            var manager = WorkManager.Instance;
            return manager != null && _member != null && manager.IsAlertFightResponse(_member);
        }

        /// <summary>
        ///     Nearest hostile in range.
        /// </summary>
        /// <remarks>
        ///     Enemies already in an encounter are preferred, because the point of this system is to help finish a
        ///     fight rather than to scatter the squad across every hostile on the map. When
        ///     onlyHelpExistingFights is on, an unengaged enemy is not a candidate at all.
        /// </remarks>
        private Unit FindTarget()
        {
            if (UnitManager.Instance == null) return null;

            _scanBuffer.Clear();
            UnitManager.Instance.FindNearbyEnemies(_unit, Mathf.Max(0.1f, engageRadius), _scanBuffer);
            if (_scanBuffer.Count == 0) return null;

            ResolveEncounterManager();

            Unit best = null;
            var bestScore = float.MaxValue;

            for (var i = 0; i < _scanBuffer.Count; i++)
            {
                var candidate = _scanBuffer[i];
                if (candidate == null || !candidate.IsAlive) continue;

                var engaged = IsInEncounter(candidate);
                if (onlyHelpExistingFights && !engaged) continue;
                if (candidate == _unit) continue;

                // A target behind a wall is not a target. Skipped BEFORE the scoring below, so an invisible enemy
                // never wins on distance and never wins on "already fighting" either - otherwise the -10000 bias
                // would actively prefer a fight the member cannot reach.
                if (IsOccluded(candidate)) continue;

                var distance = (candidate.transform.position - transform.position).sqrMagnitude;

                // An enemy already in a fight sorts ahead of a nearer one that is not, so the squad converges on
                // the fight that is actually happening.
                var score = engaged ? distance - 10000f : distance;

                if (score >= bestScore) continue;
                bestScore = score;
                best = candidate;
            }

            return best;
        }

        private void Engage(Unit target)
        {
            if (target == null || _combat == null || _controller == null) return;

            _combat.SetMarkedTarget(target.Health != null ? target.Health : null);

            var flat = target.transform.position - transform.position;
            flat.y = 0f;
            var planarDistance = flat.magnitude;

            var ranged = TryResolveRangedWeapon(out var rangedWeapon, out var rangedData);
            var stopDistance = ranged
                ? Mathf.Max(0.5f, rangedData.effectiveRange * Mathf.Clamp01(rangedStandoffRangeFraction))
                : ResolveMeleeStopRadius();

            if (planarDistance > stopDistance)
            {
                // Close in, but do not restart the path every scan - a target that shuffles would otherwise
                // reset the agent's path continuously and the member would never arrive.
                if (Time.time >= _nextRepathAt || !_controller.HasMoveTarget)
                {
                    _nextRepathAt = Time.time + Mathf.Max(0.1f, repathIntervalSeconds);
                    // Ranged keeps the centre destination; melee stops short, inside the real hit reach.
                    if (ranged) _controller.MoveTo(target.transform.position);
                    else MoveToMeleeStop(target, stopDistance);
                }
                return;
            }

            // Ranged members fire from the standoff, and only with a clear shot.
            if (ranged && IsOccluded(target)) return;

            if (ranged && rangedWeapon.HasFirearmEquipped)
            {
                if (rangedWeapon.LoadedRounds <= 0)
                {
                    RespondToEmptyMagazine(rangedWeapon);
                    return;
                }

                if (rangedWeapon.IsReloading) return;
            }

            // In range: stop and swing/fire. Attack is cooldown-gated internally, so calling it on the scan tick
            // is enough and cannot spam.
            if (_controller.IsMoving) _controller.Stop();
            _combat.Attack(BuildSingleTargetList(target));
        }


        private bool TryResolveRangedWeapon(out WeaponSystem weapon, out WeaponData data)
        {
            weapon = ResolveWeaponSystem();
            data = weapon != null ? weapon.EquippedWeapon : null;
            return data != null && weapon.IsRangedWeaponEquipped;
        }

        /// <summary>
        ///     The weapon this member is holding, resolved on demand.
        /// </summary>
        /// <remarks>
        ///     THE CACHED FIELD ALONE IS NOT ENOUGH. Survivor.prefab carries no WeaponSystem, and the inventory
        ///     panel adds one to an already-active unit (InventoryPanelController.Equipment.cs,
        ///     EnsureWeaponSystemProvisioning) long after Awake ran. <see cref="SquadAutoEngageBootstrap" />
        ///     attaches this component to a newly recruited member on its own 3 s sweep, which normally wins
        ///     that race - so the member cached a null gun and kept closing to melee range with fists while
        ///     holding a firearm. A member that genuinely has none is looked up at most once per frame; the
        ///     scan is throttled to 0.5 s (Update) and Engage runs at most twice a second.
        /// </remarks>
        private WeaponSystem ResolveWeaponSystem()
        {
            if (_weaponSystem != null) return _weaponSystem;
            if (_weaponLookupFrame == Time.frameCount) return null;

            _weaponLookupFrame = Time.frameCount;
            _weaponSystem = GetComponent<WeaponSystem>();
            return _weaponSystem;
        }

        /// <summary>
        ///     Builds the one-entry list Attack expects.
        /// </summary>
        /// <remarks>
        ///     Allocates a list per swing rather than caching a field, because Attack only reads it during the call
        ///     and the engagement loop is throttled to two calls a second at most. Reusing a field was the obvious
        ///     alternative and is worse here: this component can be disabled mid-swing, and a stale buffer shared
        ///     with a mark target is a harder bug to find than a small allocation on a 0.5 s cadence.
        /// </remarks>
        private IReadOnlyList<IDamageable> BuildSingleTargetList(Unit target)
        {
            var list = new List<IDamageable>(1);
            if (target != null && target.Health != null) list.Add(target.Health);
            return list;
        }

        private bool IsBeingAttacked()
        {
            ResolveEncounterManager();
            return IsInEncounter(_unit);
        }


        /// <summary>True when this member cannot see <paramref name="candidate" /> right now.</summary>
        /// <remarks>
        ///     PREFERS THE UNIT'S OWN PROBE. UnitCombat already owns the sight test, its mask and its eye height, and
        ///     the swing is gated on that same method - so asking it keeps targeting and attacking in agreement. If a
        ///     unit has no UnitCombat, the local fallback runs an equivalent linecast rather than defaulting to "not
        ///     occluded", because failing open here is what let members walk into buildings in the first place.
        /// </remarks>
        private bool IsOccluded(Unit candidate)
        {
            if (!requireLineOfSightToEngage) return false;
            if (candidate == null) return true;

            var targetTransform = candidate.transform;
            if (targetTransform == null) return false;

            if (_combat != null) return !_combat.HasLineOfSightToTransform(targetTransform);

            var eyeHeight = Mathf.Max(0f, fallbackSightCheckEyeHeight);
            var origin = transform.position + Vector3.up * eyeHeight;
            var destination = targetTransform.position + Vector3.up * eyeHeight;

            if (!Physics.Linecast(origin, destination, out var hit, fallbackSightBlockerMask,
                    QueryTriggerInteraction.Ignore))
                return false;

            if (hit.collider == null) return false;

            var hitTransform = hit.collider.transform;
            return hitTransform != targetTransform && !hitTransform.IsChildOf(targetTransform);
        }

        private bool IsInEncounter(Unit candidate)
        {
            return _encounters != null && candidate != null && _encounters.IsUnitInEncounter(candidate);
        }

        private void ResolveEncounterManager()
        {
            if (_encounters != null) return;

            _encounters = CombatEncounterManager.Instance != null
                ? CombatEncounterManager.Instance
                : FindFirstObjectByType<CombatEncounterManager>();
        }

        /// <summary>Renews or releases the member's combat lease, so the null check lives in one place.</summary>
        private void SetCombatHold(bool held)
        {
            if (_member == null) return;

            if (held) _member.HoldForCombat();
            else _member.ReleaseCombatHold();
        }

        private void ReleaseTarget()
        {
            _currentTarget = null;
            _nextRepathAt = 0f;
            SetCombatHold(false);

            // Hand the share back, or the target stays permanently full for the rest of the fight.
            SquadTargetClaims.Release(_unit);

            if (_combat != null) _combat.ClearMarkedTarget();
        }
    }
}
