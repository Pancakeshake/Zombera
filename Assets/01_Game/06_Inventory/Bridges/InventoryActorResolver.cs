using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Systems;

namespace Zombera.Inventory.Bridges
{
    /// <summary>
    /// Resolves whatever identity the Unity-free core passes as <c>object</c> (a <see cref="Unit" />,
    /// a GameObject/Component, an instance/person id, or a unit id string) to an active Unit.
    /// Uses <see cref="UnitManager" />'s reusable list; never a scene Find.
    /// </summary>
    public static class InventoryActorResolver
    {
        private static readonly List<Unit> _buffer = new List<Unit>(64);
        private static bool _loggedMissingManager;

        public static bool TryResolve(object actor, out Unit unit)
        {
            if (actor is Unit direct)
            {
                unit = direct;
                return true;
            }

            if (actor is GameObject gameObject)
            {
                return gameObject.TryGetComponent(out unit);
            }

            if (actor is Component component)
            {
                return component.TryGetComponent(out unit);
            }

            if (actor is int id)
            {
                return TryFindById(id, out unit);
            }

            if (actor is string unitId)
            {
                return TryFindByUnitId(unitId, out unit);
            }

            unit = null;
            return false;
        }

        public static GameObject ResolveGameObject(object actor)
        {
            if (actor is GameObject gameObject)
            {
                return gameObject;
            }

            return TryResolve(actor, out var unit) && unit != null ? unit.gameObject : null;
        }

        private static bool TryFindById(int id, out Unit unit)
        {
            unit = null;
            if (!RefreshActiveUnits())
            {
                return false;
            }

            for (var i = 0; i < _buffer.Count; i++)
            {
                var candidate = _buffer[i];
                if (candidate == null)
                {
                    continue;
                }

                if (candidate.GetInstanceID() == id || PopulationPersonId.Of(candidate) == id)
                {
                    unit = candidate;
                    return true;
                }
            }

            return false;
        }

        private static bool TryFindByUnitId(string unitId, out Unit unit)
        {
            unit = null;
            if (string.IsNullOrEmpty(unitId) || !RefreshActiveUnits())
            {
                return false;
            }

            for (var i = 0; i < _buffer.Count; i++)
            {
                var candidate = _buffer[i];
                if (candidate != null && string.Equals(candidate.UnitId, unitId, StringComparison.Ordinal))
                {
                    unit = candidate;
                    return true;
                }
            }

            return false;
        }

        private static bool RefreshActiveUnits()
        {
            if (UnitManager.HasInstance)
            {
                UnitManager.Instance.GetAllActiveUnits(_buffer);
                return true;
            }

            if (!_loggedMissingManager)
            {
                _loggedMissingManager = true;
                Debug.LogWarning("[InventoryActorResolver] UnitManager is absent; id-based actor lookups " +
                                 "cannot resolve until a unit is passed directly.");
            }

            _buffer.Clear();
            return false;
        }
    }
}
