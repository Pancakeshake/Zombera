// Chunk-door half of HouseInteriorViewService: when a chunk is rented its DoorControllers are bound to
// (house, plan door index), snapped to the stored open state, and their own DoorBlockerNode carve is disabled so the
// persistent HouseDoorRuntime obstacle is the single source of truth. Binding is retried on every view tick: the
// runtime service ticks at 0.5 s and can be created after the chunk, and a chunk rented before that would otherwise
// keep every blocker enabled for the whole session. Returning the chunk to the pool gives its own blockers back.

using System.Collections.Generic;
using UnityEngine;
using Zombera.BuildingSystem;

namespace Zombera.World.Interiors
{
    public sealed partial class HouseInteriorViewService
    {
        private readonly List<DoorBlocker> _doorBlockerScan = new(8);
        private bool _loggedChunkDoorBind;

        private void BindChunkDoors(int houseId, GameObject instance)
        {
            if (instance == null) return;
            if (HouseDoorRuntime.IsChunkBound(houseId, instance)) return;
            if (!HouseDoorRuntime.BindChunkFor(houseId, instance, out var disabled, out var bound)) return;

            if (_loggedChunkDoorBind || (disabled == 0 && bound == 0)) return;
            _loggedChunkDoorBind = true;
            Debug.Log("[HouseInteriorViewService] chunk door blockers disabled=" + disabled + " bound=" + bound, this);
        }

        /// <summary>
        ///     Retries binding for the chunks that are currently rented. A chunk cannot bind while its house has no
        ///     live runtime yet, and the view only applies a plan on a transition, so without this pass a missed bind
        ///     is permanent and every DoorBlockerNode keeps carving the doorway open.
        /// </summary>
        private void RetryChunkDoorBinds(int houseId)
        {
            if (houseId <= 0 || _live.Count == 0) return;

            foreach (var pair in _live)
            {
                var live = pair.Value;
                if (live != null && live.Instance != null) BindChunkDoors(houseId, live.Instance);
            }
        }

        private void UnbindChunkDoors(GameObject instance)
        {
            if (instance == null) return;

            // Clear the runtime's own record first, otherwise re-renting this pooled instance would look already
            // bound and the next bind would report success without disabling anything.
            HouseDoorRuntime.UnbindChunkFor(instance);

            _doorBlockerScan.Clear();
            instance.GetComponentsInChildren(true, _doorBlockerScan);
            for (var i = 0; i < _doorBlockerScan.Count; i++)
                if (_doorBlockerScan[i] != null) _doorBlockerScan[i].SetManagedExternally(false);
        }
    }
}
