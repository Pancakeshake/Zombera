using UnityEngine;
using Zombera.Characters;

namespace Zombera.Inventory
{
    /// <summary>
    ///     The I4 completion step: when the timed search finishes, take whatever fits into the searching
    ///     unit's bag through <see cref="ItemTransactions" />, mark theft through the core decision and
    ///     report it once via Stealth's <see cref="ITheftReporter" /> seam. No UI; I5/I6 own that.
    /// </summary>
    /// <remarks>
    ///     Hooked once per session with <see cref="InventoryWorld.SearchCompleted" />. Allocation only
    ///     happens on completion (one log string); the transfer reuses its own snapshot list.
    /// </remarks>
    public static class ContainerSearchCompletion
    {
        private static bool _hooked;
        private static bool _missingUnitLogged;

        public static bool IsHooked { get { return _hooked; } }

        /// <summary>Idempotent; the runtime initialiser and the provider both call it.</summary>
        public static void EnsureHooked()
        {
            if (_hooked)
            {
                return;
            }

            InventoryWorld.SearchCompleted += OnSearchCompleted;
            _hooked = true;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForSession()
        {
            if (_hooked)
            {
                InventoryWorld.SearchCompleted -= OnSearchCompleted;
            }

            _hooked = false;
            _missingUnitLogged = false;
        }

        private static void OnSearchCompleted(object source, ContainerSearchOutcome outcome)
        {
            if (!outcome.Result.Completed)
            {
                return;
            }

            if (!InventoryWorld.Registry.TryGet(outcome.ContainerId, out var record) ||
                !(record.Store is ItemContainer from))
            {
                return;
            }

            if (!TryResolveUnit(source, out var actor) || actor == null)
            {
                LogMissingUnit(outcome.ContainerId);
                return;
            }

            var inventory = actor.GetComponent<UnitInventory>();
            if (inventory == null)
            {
                LogMissingUnit(outcome.ContainerId);
                return;
            }

            var lapsed = ContainerLootTransfer.ResidentsAllDeadOrTurned(record.Owner);
            var moved = ContainerLootTransfer.TakeAll(
                from,
                inventory.Bag,
                record.Owner,
                lapsed,
                InventorySeams.TheftReporter,
                actor,
                record.Position,
                out var theftReported);

            inventory.NotifyInventoryChanged();
            Debug.Log("[ContainerSearch] " + outcome.ContainerId + ": took " + moved + " item(s)" +
                      (theftReported ? ", theft reported" : string.Empty) + ", " +
                      from.Contents.Count + " stack(s) left.");
        }

        private static bool TryResolveUnit(object source, out Unit unit)
        {
            if (source is Unit direct)
            {
                unit = direct;
                return true;
            }

            if (source is Component component)
            {
                unit = component.GetComponent<Unit>();
                return unit != null;
            }

            if (source is GameObject gameObject)
            {
                unit = gameObject.GetComponent<Unit>();
                return unit != null;
            }

            unit = null;
            return false;
        }

        private static void LogMissingUnit(string containerId)
        {
            if (_missingUnitLogged)
            {
                return;
            }

            _missingUnitLogged = true;
            Debug.LogWarning("[ContainerSearch] No Unit/UnitInventory resolved for the search of '" +
                             containerId + "'; the container stays untouched.");
        }
    }
}
