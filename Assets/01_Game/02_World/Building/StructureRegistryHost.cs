// StructureRegistryHost.cs
// Scope: the ONE live StructureRegistryModel for this world session (B3). Pure model in Zombera.Core; this
// host owns its lifetime and feeds it from the streaming spawn, the construction complete, and every despawn
// or removal. Landscaping reads it as IStructureFootprints once that system is live - no Landscaping code is
// called from here.
//
// WHY A REAL HOST AND NOT A STATIC FIELD. A session that returns to the menu must leave nothing behind; the
// model dies with this component on the session root, and a new session starts from an empty registry.
using System;
using UnityEngine;
using Zombera.Building;

namespace Zombera.World.Building
{
    [AddComponentMenu("Zombera/World/Building/Structure Registry Host")]
    [DisallowMultipleComponent]
    public sealed class StructureRegistryHost : MonoBehaviour
    {
        private const string ClaimFlagDefId = "claim_flag";

        private static StructureRegistryHost _instance;
        private static bool _searched;

        private StructureRegistryModel _model;

        /// <summary>The session's registry host; null when no world session created one.</summary>
        public static StructureRegistryHost Instance
        {
            get
            {
                if (_instance != null) return _instance;
                if (_searched) return null;

                _searched = true;
                _instance = FindFirstObjectByType<StructureRegistryHost>(FindObjectsInactive.Exclude);
                return _instance;
            }
        }

        /// <summary>Read access for Landscaping (PLAN §2, agreed IStructureFootprints).</summary>
        public IStructureFootprints Footprints => EnsureModel();

        /// <summary>The live model itself, for hosts that feed it.</summary>
        public StructureRegistryModel Model => EnsureModel();

        /// <summary>Registers a piece, replacing a stale entry for the same id (an upgrade changes footprint).</summary>
        public static bool Register(StructureId id, Vec3 position, Footprint2D footprint)
        {
            var host = Instance;
            if (host == null || id.IsNone) return false;

            var model = host.EnsureModel();
            if (model.TryGet(id, out _)) model.Remove(id);
            return model.TryAdd(id, position, footprint);
        }

        /// <summary>Drops a piece: used by despawn, breach and removal. Not a lifecycle Removed event.</summary>
        public static void Unregister(StructureId id)
        {
            if (id.IsNone) return;
            Instance?._model?.Remove(id);
        }

        /// <summary>Drops every entry (session teardown / registry reset).</summary>
        public static void ClearAll()
        {
            Instance?._model?.Clear();
            BaseAnchors.Claims.Clear();
        }

        private void OnEnable()
        {
            if (_instance != null && _instance != this)
            {
                Debug.LogWarning("[StructureRegistry] duplicate host ignored; one per world session is expected.", this);
            }

            _instance = this;
            _searched = true;
            _model ??= new StructureRegistryModel();

            // Claims are session data owned here; the read side is the static BaseAnchors.
            StructureLifecycle.Changed -= HandleLifecycle;
            StructureLifecycle.Changed += HandleLifecycle;
        }

        private void OnDisable()
        {
            StructureLifecycle.Changed -= HandleLifecycle;

            // A session that returns to the menu must leave no base behind (same reason the model clears).
            BaseAnchors.Claims.Clear();
            _model?.Clear();
            if (_instance == this) _instance = null;
        }

        /// <summary>
        ///     A claim flag owns one base: Placed (build completion or a Complete save spawn) claims it,
        ///     Removed (deconstruct) releases it. A Broken flag raises no Removed, so its base survives as
        ///     PLAN §7.5 keeps the broken record as a repair target; streaming out raises nothing at all.
        /// </summary>
        private void HandleLifecycle(StructureLifecycleEvent lifecycleEvent)
        {
            if (lifecycleEvent.IsRemoved)
            {
                BaseAnchors.Claims.Release(lifecycleEvent.StructureId);
                return;
            }

            if (!lifecycleEvent.IsPlaced) return;
            if (!string.Equals(lifecycleEvent.DefId, ClaimFlagDefId, StringComparison.Ordinal)) return;

            // Placed is raised after the piece is registered, so the model already has its world position.
            if (EnsureModel().TryGet(lifecycleEvent.StructureId, out var entry))
            {
                BaseAnchors.Claims.TryClaim(lifecycleEvent.StructureId, entry.Position, out _);
            }
        }

        private StructureRegistryModel EnsureModel() => _model ??= new StructureRegistryModel();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticsForDomainReload()
        {
            _instance = null;
            _searched = false;
            BaseAnchors.Claims.Clear();
        }
    }
}
