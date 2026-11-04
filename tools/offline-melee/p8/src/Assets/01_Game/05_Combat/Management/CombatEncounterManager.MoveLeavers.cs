// Scope: the click-leaver order record. A player click that ends an encounter issues a move; a zombie
// re-opens the fight on its next AI tick while the runner is still inside engageRange, and both that
// re-open and the following round would Stop() the runner again. The record keeps ONE standing order
// protected and is dropped the moment it ends, changes, or the unit dies/despawns or attacks again.

using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;

namespace Zombera.Combat
{
    public sealed partial class CombatEncounterManager
    {
        // One entry per unit; the target is captured lazily because the local click asks to leave before
        // it calls MoveTo. PruneMoveLeavers runs every frame, so the dictionary is bounded by units.
        private readonly Dictionary<Unit, MoveLeaverOrder> _moveLeavers = new();
        private readonly List<Unit> _moveLeaverBuffer = new(8);

        /// <summary>
        ///     Keeps a unit that ended a fight with a click from being stopped by the next zombie re-open
        ///     or round. One entry per unit; <see cref="PruneMoveLeavers" /> owns removal.
        /// </summary>
        private void RecordMoveLeaver(Unit unit)
        {
            if (unit == null || !unit.IsAlive) return;

            // The local click path asks to leave BEFORE it calls MoveTo, so the order may not exist yet.
            // IsMoveLeaver captures the target on its first check instead.
            var order = new MoveLeaverOrder();
            var controller = unit.Controller;
            if (controller != null && controller.HasMoveTarget)
            {
                order.Target = controller.MoveTarget;
                order.HasTarget = true;
            }

            _moveLeavers[unit] = order;
        }

        /// <summary>
        ///     True while <paramref name="unit" /> left by a click and still holds that exact move order.
        ///     Adopts the target when the order arrived after the disengage. Any other order clears it.
        /// </summary>
        private bool IsMoveLeaver(Unit unit)
        {
            if (unit == null || !_moveLeavers.TryGetValue(unit, out var order)) return false;

            var controller = unit.Controller;
            if (!unit.IsAlive || controller == null || !controller.HasMoveTarget)
            {
                _moveLeavers.Remove(unit);
                return false;
            }

            if (!order.HasTarget)
            {
                order.Target = controller.MoveTarget;
                order.HasTarget = true;
                _moveLeavers[unit] = order;
                return true;
            }

            if (SameMoveTarget(controller.MoveTarget, order.Target)) return true;

            _moveLeavers.Remove(unit);
            return false;
        }

        /// <summary>
        ///     Drops every entry whose order ended or changed, and every dead/despawned unit, so the
        ///     record can never grow without bound even if no encounter is ever re-opened.
        /// </summary>
        private void PruneMoveLeavers()
        {
            if (_moveLeavers.Count == 0) return;

            _moveLeaverBuffer.Clear();
            foreach (var pair in _moveLeavers)
            {
                var unit = pair.Key;
                if (unit == null || !unit.IsAlive)
                {
                    _moveLeaverBuffer.Add(unit);
                    continue;
                }

                var controller = unit.Controller;
                if (controller == null || !controller.HasMoveTarget)
                {
                    _moveLeaverBuffer.Add(unit);
                    continue;
                }

                if (pair.Value.HasTarget && !SameMoveTarget(controller.MoveTarget, pair.Value.Target))
                    _moveLeaverBuffer.Add(unit);
            }

            for (var i = 0; i < _moveLeaverBuffer.Count; i++) _moveLeavers.Remove(_moveLeaverBuffer[i]);
        }

        /// <summary>
        ///     Compares order points without Vector3's operator (which the offline shim does not provide).
        ///     A new order to a visibly different point is a different move, not the click's leave.
        /// </summary>
        private static bool SameMoveTarget(Vector3 a, Vector3 b)
        {
            return (a - b).sqrMagnitude <= 1e-6f;
        }

        /// <summary>A unit that attacks again is no longer leaving; its encounter may stop it as usual.</summary>
        private void ReleaseMoveLeaver(Unit unit)
        {
            if (unit != null) _moveLeavers.Remove(unit);
        }

        /// <summary>The one move order a click-leaver is protected on; HasTarget is captured lazily.</summary>
        private struct MoveLeaverOrder
        {
            public Vector3 Target;
            public bool HasTarget;
        }
    }
}
