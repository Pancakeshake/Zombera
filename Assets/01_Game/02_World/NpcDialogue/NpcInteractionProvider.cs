// Scope: NPCs as the shared E-resolver's provider (kind "npc", priority 300) plus the dialogue hover cursor.
using UnityEngine;
using UnityEngine.InputSystem;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Interaction;
using Zombera.Systems;

namespace Zombera.Social
{
    /// <summary>
    ///     Registered by <see cref="NpcDialogueService" /> in OnEnable/OnDisable. It holds no per-instance Unity
    ///     state, so one instance lives for the service's lifetime and never needs a scene lookup.
    /// </summary>
    public sealed class NpcInteractionProvider : IInteractionTargetProvider
    {
        private const int PriorityNpc = 300;
        private const float OpenMeters = 2.0f;
        private const float ApproachOffsetMeters = 1.0f;
        private const int HoverHitCapacity = 8;
        private const int HoverLayerMask = 1 << NpcTalkable.HoverLayer;
        private const float CursorReachMeters = 2.5f;

        private static readonly RaycastHit[] HoverHits = new RaycastHit[HoverHitCapacity];
        private static Camera _camera;
        private static NpcTalkable _hovered;
        private static bool _dialogueCursor;

        public int Priority => PriorityNpc;
        public string Kind => "npc";

        public bool TryClaimHit(in RaycastHit hit, in InteractionQuery query, out InteractionCandidate candidate)
        {
            candidate = default;
            var talkable = NpcTalkable.FromCollider(hit.collider);
            if (talkable == null || !talkable.isActiveAndEnabled) return false;

            return TryBuild(talkable, in query, out candidate);
        }

        public bool TryGetNearest(in InteractionQuery query, out InteractionCandidate candidate)
        {
            candidate = default;
            var service = NpcDialogueService.Instance;
            if (service != null && service.IsOpen)
            {
                // E while a conversation is open always closes it, wherever the pointer is.
                candidate = new InteractionCandidate { Provider = this, ForceWin = true };
                return true;
            }

            var actor = query.Actor;
            if (actor == null) return false;

            var actorTransform = actor.transform;
            var actorPosition = actorTransform.position;
            var actorForward = actorTransform.forward;
            var reachSqr = query.Reach * query.Reach;

            // The pointer is allowed to force its talkable, but only one E could open anyway: it must be within
            // reach of the actor. The same hover raycast is reused (no allocation); the proximity scan below
            // still runs when the pointer is invalid or points at a talkable out of reach.
            if (query.PointerValid)
            {
                var hovered = RaycastTalkable();
                if (hovered != null)
                {
                    var hoverOffset = hovered.transform.position - actorPosition;
                    hoverOffset.y = 0f;
                    if (hoverOffset.sqrMagnitude <= reachSqr
                        && TryBuildFrom(hovered, actorPosition, actorForward, out var hoverCandidate))
                    {
                        hoverCandidate.ForceWin = true;
                        candidate = hoverCandidate;
                        return true;
                    }
                }
            }

            var active = NpcTalkable.Active;
            var found = false;
            for (var i = 0; i < active.Count; i++)
            {
                var talkable = active[i];
                if (talkable == null) continue;

                var offset = talkable.transform.position - actorPosition;
                offset.y = 0f;
                if (offset.sqrMagnitude > reachSqr) continue;

                InteractionCandidate nearby;
                if (!TryBuildFrom(talkable, actorPosition, actorForward, out nearby)) continue;
                if (found && !InteractionRanking.IsBetterProximity(in nearby, in candidate)) continue;

                candidate = nearby;
                found = true;
            }

            return found;
        }

        public bool Execute(in InteractionCandidate candidate, in InteractionQuery query)
        {
            var service = NpcDialogueService.Instance;
            if (service == null) service = NpcDialogueService.EnsureInstalled();
            if (service == null) return false;

            if (service.IsOpen)
            {
                service.Close();
                return true;
            }

            var talkable = candidate.Target as NpcTalkable;
            if (talkable == null) return false;

            var actor = query.Actor;
            if (actor == null) return false;

            // Direct mode never walks to the target; it opens from wherever the controlled unit stands.
            if (query.DirectMode || !candidate.OutOfReach || actor.Controller == null)
            {
                return service.TryOpen(actor, talkable);
            }

            if (InteractionPending.Begin(in candidate, in query)) return true;

            return service.TryOpen(actor, talkable);
        }

        /// <summary>Dialogue cursor feedback on hover, applied only when the hovered NPC changes.</summary>
        public static void TickHoverCursor()
        {
            var hovered = RaycastTalkable();
            if (hovered != null && !IsWithinCursorReach(hovered)) hovered = null;
            if (hovered == _hovered) return;

            _hovered = hovered;
            var manager = CursorManager.RuntimeInstance;
            if (manager == null) return;

            var wantsDialogue = hovered != null;
            if (wantsDialogue == _dialogueCursor) return;

            _dialogueCursor = wantsDialogue;
            manager.SetIconIntent(wantsDialogue ? CursorIconIntent.Dialogue : CursorIconIntent.Default);
        }

        /// <summary>
        ///     A far person must not show an E the actor cannot honour. The actor order matches
        ///     PlayerInputController.BuildInteractionQuery without a scene search (README: no FindObjectsByType).
        /// </summary>
        private static bool IsWithinCursorReach(NpcTalkable talkable)
        {
            var actor = ResolveCursorActor();
            if (actor == null) return false;

            var offset = talkable.transform.position - actor.transform.position;
            offset.y = 0f;
            return offset.sqrMagnitude <= CursorReachMeters * CursorReachMeters;
        }

        private static Unit ResolveCursorActor()
        {
            if (DirectControlRegistry.HasActive && DirectControlRegistry.Current != null)
            {
                return DirectControlRegistry.Current;
            }

            var squad = SquadManager.Instance;
            if (squad != null && squad.SelectedMembers.Count > 0)
            {
                var member = squad.SelectedMembers[0];
                if (member != null && member.Unit != null) return member.Unit;
            }

            // BuildInteractionQuery falls back to the serialized player unit; the first Player-role unit is the
            // allocation-free equivalent and is the same object in a normal session.
            var units = UnitManager.Instance;
            return units != null ? units.FindFirstUnitByRole(UnitRole.Player) : null;
        }

        private bool TryBuild(NpcTalkable talkable, in InteractionQuery query, out InteractionCandidate candidate)
        {
            candidate = default;
            var actor = query.Actor;
            if (actor == null) return false;

            var actorTransform = actor.transform;
            return TryBuildFrom(talkable, actorTransform.position, actorTransform.forward, out candidate);
        }

        private bool TryBuildFrom(NpcTalkable talkable, Vector3 actorPosition, Vector3 actorForward,
            out InteractionCandidate candidate)
        {
            candidate = default;
            if (talkable == null) return false;

            var npcPosition = talkable.transform.position;
            var toNpc = npcPosition - actorPosition;
            toNpc.y = 0f;
            var distance = toNpc.magnitude;

            var towardActor = distance > 0.0001f ? -toNpc / distance : Vector3.zero;
            var approach = npcPosition + towardActor * ApproachOffsetMeters;
            var facing = distance > 0.0001f ? Vector3.Angle(actorForward, toNpc) : 0f;

            candidate = new InteractionCandidate
            {
                Provider = this,
                Target = talkable,
                TargetIndex = 0,
                StableKey = StableKeyFor(talkable.Key),
                Position = npcPosition,
                ApproachPoint = approach,
                Distance = distance,
                FacingAngle = facing,
                OutOfReach = distance > OpenMeters
            };
            return true;
        }

        /// <summary>Allocation-free stable identity (FNV-1a over the key); only equality across ticks is needed.</summary>
        private static long StableKeyFor(in NpcKey key)
        {
            var hash = 1469598103934665603UL ^ (ulong)key.Prefix;
            var value = key.Value;
            if (value != null)
            {
                for (var i = 0; i < value.Length; i++)
                {
                    hash ^= value[i];
                    hash *= 1099511628211UL;
                }
            }

            return unchecked((long)hash);
        }

        private static NpcTalkable RaycastTalkable()
        {
            var camera = ResolveCamera();
            if (camera == null || Mouse.current == null) return null;

            var ray = camera.ScreenPointToRay(Mouse.current.position.ReadValue());
            var count = Physics.RaycastNonAlloc(ray, HoverHits, 200f, HoverLayerMask, QueryTriggerInteraction.Collide);
            NpcTalkable nearest = null;
            var nearestDistance = float.MaxValue;
            for (var i = 0; i < count; i++)
            {
                var hit = HoverHits[i];
                if (hit.collider == null || hit.distance >= nearestDistance) continue;

                var talkable = NpcTalkable.FromCollider(hit.collider);
                if (talkable == null || !talkable.isActiveAndEnabled) continue;

                nearestDistance = hit.distance;
                nearest = talkable;
            }

            return nearest;
        }

        private static Camera ResolveCamera()
        {
            if (_camera != null) return _camera;
            _camera = Camera.main;
            return _camera;
        }
    }
}
