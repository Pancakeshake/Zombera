// Scope: the one shared-resolver provider for a downed body: kind "ko_body", priority 250. Tap loots
// through Money Trade's OpenLoot seam; a hold hands the choice (tie/kill) to a presenter. It never
// claims a corpse (the existing loot_body/drop path owns those) or a zombie. It deliberately does not
// report theft: theft is decided per transfer by the inventory transfer route, not when the window opens.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Systems;

namespace Zombera.Interaction
{
    /// <summary>
    ///     Money Trade's landed call shape, isolated so this assembly builds before its World adapter does.
    ///     Ownership/theft is not this seam's business; the transfer route decides it.
    /// </summary>
    public interface IKoBodyLootService
    {
        bool OpenLoot(Unit looter, Unit target);
    }

    /// <summary>Scene UI seam: a tap is done; a hold opens this choice. Faked offline.</summary>
    public interface IKoBodyChoicePresenter
    {
        bool Show(Unit actor, Unit target, in InteractionCandidate candidate, in InteractionQuery query);
    }

    /// <summary>
    ///     Provider for a KO'd or tied living person. Registered once per world session (idempotent).
    ///     Candidates carry the unit instance id so <see cref="InteractionPending" /> can re-resolve.
    /// </summary>
    public sealed class KoBodyInteractionProvider : IInteractionTargetProvider
    {
        public const int KoBodyPriority = 250;
        public const string KoBodyKindName = "ko_body";

        private const float ApproachOffsetMeters = 0.9f;
        private const int QueryCapacity = 32;

        private static readonly KoBodyInteractionProvider _instance = new();
        private static bool _registered;
        private static bool _loggedMissingLoot;

        private readonly List<Unit> _nearby = new(QueryCapacity);

        public static KoBodyInteractionProvider Instance => _instance;

        /// <summary>Injected by the World adapter (a fake in tests). Null refuses a tap and logs once.</summary>
        public static IKoBodyLootService LootService { get; set; }

        /// <summary>Choice UI seam; null means a hold is refused rather than silently looting.</summary>
        public static IKoBodyChoicePresenter ChoicePresenter { get; set; }

        public int Priority => KoBodyPriority;
        public string Kind => KoBodyKindName;

        /// <summary>Idempotent: the registry already de-duplicates, this also skips the call.</summary>
        public static void EnsureRegistered()
        {
            if (_registered) return;

            InteractionTargetRegistry.Register(_instance);
            _registered = true;
        }

        public static void Unregister()
        {
            if (!_registered) return;

            InteractionTargetRegistry.Unregister(_instance);
            _registered = false;
        }

        public bool TryClaimHit(in RaycastHit hit, in InteractionQuery query,
            out InteractionCandidate candidate)
        {
            candidate = default;
            var unit = hit.collider != null ? hit.collider.GetComponentInParent<Unit>() : null;
            if (!KoBodyRules.IsLootable(unit)) return false;

            return TryBuild(unit, in query, out candidate);
        }

        public bool TryGetNearest(in InteractionQuery query, out InteractionCandidate candidate)
        {
            candidate = default;
            if (!UnitManager.HasInstance || query.Actor == null) return false;

            var radius = query.Reach > 0.1f ? query.Reach : 0.1f;
            UnitManager.Instance.FindNearbyUnits(query.ActorPosition, radius, _nearby);

            Unit best = null;
            var bestDistance = float.MaxValue;
            for (var i = 0; i < _nearby.Count; i++)
            {
                var unit = _nearby[i];
                if (!KoBodyRules.IsLootable(unit)) continue;

                var distance = (unit.transform.position - query.ActorPosition).sqrMagnitude;
                if (distance >= bestDistance) continue;

                bestDistance = distance;
                best = unit;
            }

            if (best == null) return false;
            return TryBuild(best, in query, out candidate);
        }

        /// <summary>Tap: loot. An out-of-reach tap walks to the body first, as containers do.</summary>
        public bool Execute(in InteractionCandidate candidate, in InteractionQuery query)
        {
            var target = candidate.Target as Unit;
            if (target == null) return false;

            if (!query.DirectMode && candidate.OutOfReach && query.Actor != null &&
                query.Actor.Controller != null && InteractionPending.Begin(in candidate, in query))
            {
                return true;
            }

            return TryLoot(query.Actor, target);
        }

        /// <summary>Tap action. Refuses an awake unit, a corpse, a zombie and a downed actor.</summary>
        public bool TryLoot(Unit actor, Unit target)
        {
            if (!KoBodyRules.CanAct(actor) || !KoBodyRules.IsLootable(target)) return false;

            var loot = LootService;
            if (loot == null)
            {
                LogMissingLootOnce();
                return false;
            }

            // No theft report here. Money Trade's transfer route owns "owned items moved", and this
            // provider only asks for the window; reporting here charged looking, not taking.
            return loot.OpenLoot(actor, target);
        }

        /// <summary>Hold choice: tie. The candidate's reach rule is the interaction's, not a new one.</summary>
        public bool TryTie(Unit actor, Unit target, in InteractionCandidate candidate)
        {
            if (candidate.OutOfReach) return false;
            if (!KoBodyRules.CanAct(actor) || !KoBodyRules.CanTie(target)) return false;

            return UnitRestraint.GetOrAdd(target)?.TryTie(actor) == true;
        }

        /// <summary>Hold choice: kill through the manager's damage path, with the actor as source.</summary>
        public bool TryKill(Unit actor, Unit target, in InteractionCandidate candidate)
        {
            if (candidate.OutOfReach) return false;
            if (!KoBodyRules.CanAct(actor) || !KoBodyRules.CanKill(target)) return false;

            var manager = CombatEncounterManager.Instance;
            return manager != null && manager.TryKillIncapacitated(actor, target);
        }

        /// <summary>Frees a tied person through the same interaction. Untied or out of reach is a no-op.</summary>
        public bool TryFree(Unit actor, Unit target, in InteractionCandidate candidate)
        {
            if (candidate.OutOfReach) return false;
            if (!KoBodyRules.CanAct(actor) || !KoBodyRules.CanFree(target)) return false;

            var restraint = target.GetComponent<UnitRestraint>();
            return restraint != null && restraint.TryFree(actor);
        }

        /// <summary>Hold action: opens the scene's choice UI. Returns false when no presenter is wired.</summary>
        public bool OpenChoice(Unit actor, Unit target, in InteractionCandidate candidate,
            in InteractionQuery query)
        {
            if (!KoBodyRules.CanAct(actor) || !KoBodyRules.IsLootable(target)) return false;

            var presenter = ChoicePresenter;
            return presenter != null && presenter.Show(actor, target, in candidate, in query);
        }

        private static void LogMissingLootOnce()
        {
            if (_loggedMissingLoot) return;

            _loggedMissingLoot = true;
            Debug.LogWarning(
                "[KoBody] No loot service installed; tapping a KO'd or tied body is refused until the " +
                "Money Trade adapter registers.");
        }

        private bool TryBuild(Unit unit, in InteractionQuery query, out InteractionCandidate candidate)
        {
            candidate = default;
            if (unit == null) return false;

            var position = unit.transform.position;
            var offset = position - query.ActorPosition;
            offset.y = 0f;
            var distance = offset.magnitude;
            var towardActor = distance > 0.0001f ? -offset / distance : Vector3.zero;

            candidate = new InteractionCandidate
            {
                Provider = this,
                Target = unit,
                TargetIndex = unit.GetInstanceID(),
                StableKey = unit.GetInstanceID(),
                Position = position,
                ApproachPoint = position + towardActor * ApproachOffsetMeters,
                Distance = distance,
                FacingAngle = distance > 0.0001f ? Vector3.Angle(query.ActorForward, offset) : 0f,
                OutOfReach = distance > (query.Reach > 0.1f ? query.Reach : 0.1f)
            };
            return true;
        }
    }
}
