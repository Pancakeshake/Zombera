// Scope: pure per-owner suspension bookkeeping for direct control (reference-keyed, insertion ordered).

#region

using System;
using System.Collections.Generic;
using UnityEngine;

#endregion

namespace Zombera.Characters.DirectControl
{
    /// <summary>
    ///     Tracks the systems that currently have direct control suspended. Entries are keyed by reference
    ///     identity and kept in the order they were first inserted, so "the newest owner with a face point" is
    ///     well defined. A suspension is independent of which unit (if any) is directly controlled.
    /// </summary>
    public sealed class DirectControlSuspension
    {
        private readonly List<Entry> _entries = new(2);

        /// <summary>Raised only when <see cref="IsSuspended" /> flips between false and true.</summary>
        public event Action<bool> Changed;

        public bool IsSuspended => _entries.Count > 0;

        /// <summary>
        ///     Adds a suspension for <paramref name="owner" />, or updates the face point of an existing one.
        ///     A re-suspend keeps the owner's original position in the order. A null owner is ignored.
        /// </summary>
        public void Suspend(object owner, Vector3? facePoint = null)
        {
            if (ReferenceEquals(owner, null)) return;

            var wasSuspended = IsSuspended;
            var index = IndexOf(owner);

            if (index >= 0) _entries[index] = new Entry(owner, facePoint);
            else _entries.Add(new Entry(owner, facePoint));

            if (!wasSuspended) Raise(true);
        }

        /// <summary>Removes only <paramref name="owner" />'s suspension; an unknown or null owner is ignored.</summary>
        public void Resume(object owner)
        {
            if (ReferenceEquals(owner, null)) return;

            var index = IndexOf(owner);
            if (index < 0) return;

            _entries.RemoveAt(index);
            if (!IsSuspended) Raise(false);
        }

        /// <summary>Replaces the face point of an already-suspended owner; a no-op for any other owner.</summary>
        public void UpdateFacePoint(object owner, Vector3 facePoint)
        {
            if (ReferenceEquals(owner, null)) return;

            var index = IndexOf(owner);
            if (index < 0) return;

            _entries[index] = new Entry(owner, facePoint);
        }

        /// <summary>The face point held by the newest suspended owner that has one.</summary>
        public bool TryGetFacePoint(out Vector3 facePoint)
        {
            for (var i = _entries.Count - 1; i >= 0; i--)
            {
                var point = _entries[i].FacePoint;
                if (!point.HasValue) continue;

                facePoint = point.Value;
                return true;
            }

            facePoint = default;
            return false;
        }

        private void Raise(bool suspended)
        {
            Changed?.Invoke(suspended);
        }

        /// <summary>Reference-identity lookup: <c>ReferenceEquals</c>, never Unity's overloaded <c>==</c>.</summary>
        private int IndexOf(object owner)
        {
            for (var i = 0; i < _entries.Count; i++)
                if (ReferenceEquals(_entries[i].Owner, owner))
                    return i;

            return -1;
        }

        private readonly struct Entry
        {
            public readonly object Owner;
            public readonly Vector3? FacePoint;

            public Entry(object owner, Vector3? facePoint)
            {
                Owner = owner;
                FacePoint = facePoint;
            }
        }
    }
}
