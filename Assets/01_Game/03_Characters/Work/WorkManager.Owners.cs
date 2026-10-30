// Owner-handler API for Crafting, Base Building, Landscaping and Inventory. They register their handler
// here instead of editing WorkManager; the legacy poll bridge for that type id retires in the same call.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Jobs;

namespace Zombera.Characters.Work
{
    public sealed partial class WorkManager
    {
        private readonly Dictionary<string, IJobWorkHandler> _ownerHandlers = new(StringComparer.Ordinal);
        private readonly Dictionary<string, IJobWorkHandler> _pendingOwnerHandlers = new(StringComparer.Ordinal);

        /// <summary>Raised when a world session builds the board; check <see cref="HasBoard" /> if subscribing late.</summary>
        public static event Action<JobBoard> BoardReady;

        public static bool HasBoard => _instance != null && _instance._board != null;

        public JobBoard Board => _board;

        /// <summary>
        ///     Registers an owner's handler on the board and retires the legacy bridge for that type id
        ///     (stops posting it and cancels what it already posted). Safe before the board exists.
        /// </summary>
        public void RegisterOwnerHandler(string typeId, IJobWorkHandler handler)
        {
            if (string.IsNullOrEmpty(typeId) || handler == null)
            {
                Debug.LogWarning("[Jobs] RegisterOwnerHandler ignored a null/empty argument.", this);
                return;
            }

            if (_ownerHandlers.TryGetValue(typeId, out var existing) && ReferenceEquals(existing, handler))
            {
                return;
            }

            if (_board == null)
            {
                _pendingOwnerHandlers[typeId] = handler;
                return;
            }

            ApplyOwnerHandler(typeId, handler);
        }

        /// <summary>Removes the owner handler and re-enables the legacy bridge for that type id.</summary>
        public void UnregisterOwnerHandler(string typeId)
        {
            if (string.IsNullOrEmpty(typeId))
            {
                return;
            }

            _pendingOwnerHandlers.Remove(typeId);
            if (!_ownerHandlers.Remove(typeId))
            {
                return;
            }

            if (_board == null)
            {
                return;
            }

            _board.RegisterHandler(typeId, null);
            _poster?.RestoreType(typeId);
            NotifyChanged();
        }

        private void ApplyOwnerHandler(string typeId, IJobWorkHandler handler)
        {
            // Retire before installing the owner handler so the legacy jobs are interrupted by the
            // legacy handler, never by the system that is taking the type over.
            var wasRetired = _poster != null && _poster.IsRetired(typeId);
            var cancelled = _poster?.RetireType(typeId) ?? 0;
            _ownerHandlers[typeId] = handler;
            _board.RegisterHandler(typeId, handler);

            if (!wasRetired)
            {
                Debug.Log(
                    "[Jobs] Owner handler registered for '" + typeId +
                    "'; legacy bridge retired, " + cancelled + " legacy job(s) cancelled.", this);
            }
        }

        private void ApplyPendingOwnerHandlers()
        {
            if (_pendingOwnerHandlers.Count == 0)
            {
                return;
            }

            foreach (var pair in _pendingOwnerHandlers)
            {
                ApplyOwnerHandler(pair.Key, pair.Value);
            }

            _pendingOwnerHandlers.Clear();
        }
    }
}
