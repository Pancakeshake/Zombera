// Cutaway collider bookkeeping for HouseInteriorViewService. Split out of the host file (which stays under the
// 480-line budget) so the raycast policy lives in one place: every collider behind a piece the cutaway hides is
// recorded in HouseCutawayRaycastFilter, and the focused house's footprint plus focus-storey floor height are
// recorded alongside it. A collider is never disabled and its layer is never changed - the proxy blocker is a
// NavMesh bake input.

using System.Collections.Generic;
using UnityEngine;
using Zombera.Interiors;
using Zombera.World.City.Interiors;

namespace Zombera.World.Interiors
{
    public sealed partial class HouseInteriorViewService
    {
        private const float FallbackFocusHalfExtent = 3f;

        private readonly List<Collider> _colliderBuffer = new(16);

        /// <summary>
        ///     Rebuilds the shared filter for a house/storey focus: proxy colliders, the focused footprint and
        ///     the focus storey's floor height. Chunk colliders are added by <see cref="RecordHiddenChunkColliders" />
        ///     while the chunk states are applied.
        /// </summary>
        private void BeginCutawayFilter(int houseId, int storey)
        {
            HouseCutawayRaycastFilter.Clear();
            if (!HouseIdentity.TryGetHouse(houseId, out var identity)) return;

            var bounds = ResolveFocusBounds(identity);
            AddColliderIds(identity.transform);
            HouseCutawayRaycastFilter.SetFocus(bounds.min.x, bounds.max.x, bounds.min.z, bounds.max.z,
                ResolveFocusFloorY(identity, storey));
        }

        private void ClearCutawayFilter() => HouseCutawayRaycastFilter.Clear();

        /// <summary>
        ///     Records the colliders a chunk state hides: every collider on a fully hidden chunk, and only the
        ///     colliders under a ceiling renderer on the visible focus storey (its walls and floor stay clickable).
        /// </summary>
        private void RecordHiddenChunkColliders(RendererPlan plan, GameObject instance, HouseChunkRender state)
        {
            if (state == HouseChunkRender.Visible)
            {
                for (var i = 0; i < plan.Renderers.Length; i++)
                {
                    if (!plan.Ceilings[i] || plan.Renderers[i] == null) continue;
                    AddColliderIds(plan.Renderers[i].transform);
                }

                return;
            }

            AddColliderIds(instance.transform);
        }

        private void AddColliderIds(Transform root)
        {
            if (root == null) return;

            _colliderBuffer.Clear();
            root.GetComponentsInChildren(true, _colliderBuffer);
            for (var i = 0; i < _colliderBuffer.Count; i++)
            {
                var collider = _colliderBuffer[i];
                if (collider != null) HouseCutawayRaycastFilter.Add(collider.GetInstanceID());
            }
        }

        private Bounds ResolveFocusBounds(HouseIdentity identity)
        {
            _scanBuffer.Clear();
            identity.GetComponentsInChildren(true, _scanBuffer);

            var hasBounds = false;
            var bounds = default(Bounds);
            for (var i = 0; i < _scanBuffer.Count; i++)
            {
                var renderer = _scanBuffer[i];
                if (renderer == null) continue;
                if (!hasBounds)
                {
                    bounds = renderer.bounds;
                    hasBounds = true;
                    continue;
                }

                bounds.Encapsulate(renderer.bounds);
            }

            if (hasBounds) return bounds;

            var centre = identity.transform.position;
            return new Bounds(centre, Vector3.one * (FallbackFocusHalfExtent * 2f));
        }

        private static float ResolveFocusFloorY(HouseIdentity identity, int storey)
        {
            var plan = identity.Plan != null ? identity.Plan.Plan : null;
            if (plan == null) return identity.transform.position.y;

            var local = new Vector3(0f, plan.StoreyBaseLocalY(storey), 0f);
            return identity.transform.TransformPoint(local).y;
        }

        // ── Registration lifetime ────────────────────────────────────────
        // The cutaway is keyed by a registration id, so it must never outlive that registration. With stable ids a
        // re-register keeps the id; without one it gets a new id and this handler is what stops the old chunks and
        // the hidden shell from being animated for a house the registry no longer knows.

        private void SubscribeHouseEvents()
        {
            if (_houseEventsSubscribed) return;
            HouseRegistry.HouseRegistered += OnHouseRegistered;
            HouseRegistry.HouseUnregistered += OnHouseUnregistered;
            _houseEventsSubscribed = true;
        }

        private void UnsubscribeHouseEvents()
        {
            if (!_houseEventsSubscribed) return;
            HouseRegistry.HouseRegistered -= OnHouseRegistered;
            HouseRegistry.HouseUnregistered -= OnHouseUnregistered;
            _houseEventsSubscribed = false;
        }

        /// <summary>A live registration under the current id means the view may enter again; tick immediately.</summary>
        private void OnHouseRegistered(int houseId) => _tickTimer = TickSeconds;

        private void OnHouseUnregistered(int houseId)
        {
            if (houseId <= 0) return;
            if (_controller.HouseId != houseId && _shellHouseId != houseId) return;
            ReleaseHouseView(houseId);
        }

        private void ReleaseHouseView(int houseId)
        {
            ReleaseChunks();
            RestoreShell();
            ClearCutawayFilter();
            if (_controller.HouseId == houseId) _controller.Tick(InteriorViewController.OutsideHouse, 0, 0);
            PublishFocusOutside();
        }
    }
}
