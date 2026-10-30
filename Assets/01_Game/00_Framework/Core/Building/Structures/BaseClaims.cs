// Claim-flag bases (PLAN §5.2, §8.4): one base per flag, radius containment, base lookup.
using System;
using System.Collections.Generic;

namespace Zombera.Building
{
    /// <summary>One claimed base: its id, the flag that created it, and its 25 m radius.</summary>
    public readonly struct BaseClaim
    {
        public readonly BaseId BaseId;
        public readonly StructureId ClaimFlagId;
        public readonly Vec3 Position;

        /// <summary>Claim radius in metres; <see cref="StructureTuning.BaseClaimRadiusMeters"/> by default.</summary>
        public readonly float Radius;

        public BaseClaim(BaseId baseId, StructureId claimFlagId, Vec3 position, float radius)
        {
            if (radius <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(radius), radius, "Claim radius must be positive.");
            }

            BaseId = baseId;
            ClaimFlagId = claimFlagId;
            Position = position;
            Radius = radius;
        }

        /// <summary>Horizontal containment; Y is ignored so a claim works across a slope.</summary>
        public bool Contains(Vec3 point)
        {
            var dx = point.X - Position.X;
            var dz = point.Z - Position.Z;
            return (dx * dx) + (dz * dz) <= Radius * Radius;
        }

        public float DistanceSquaredXZ(Vec3 point)
        {
            var dx = point.X - Position.X;
            var dz = point.Z - Position.Z;
            return (dx * dx) + (dz * dz);
        }
    }

    /// <summary>
    /// Base registry owned by the claim flags. The first claim on a flag allocates the next base id;
    /// a flag can never create a second base while it still owns one.
    /// </summary>
    public sealed class BaseClaims
    {
        private readonly List<BaseClaim> _claims = new List<BaseClaim>();
        private readonly Dictionary<BaseId, int> _indexByBaseId = new Dictionary<BaseId, int>();
        private readonly Dictionary<StructureId, BaseId> _baseIdByFlag = new Dictionary<StructureId, BaseId>();
        private long _lastAllocatedBaseId;

        public int Count => _claims.Count;

        public IReadOnlyList<BaseClaim> Claims => _claims;

        public long LastAllocatedBaseId => _lastAllocatedBaseId;

        /// <summary>Claims a flag and allocates a fresh base id (PLAN §8.4).</summary>
        public bool TryClaim(StructureId claimFlagId, Vec3 position, out BaseClaim claim) =>
            TryClaimCore(claimFlagId, BaseId.None, position, StructureTuning.BaseClaimRadiusMeters, out claim);

        /// <summary>Claims a flag with an explicit id (save restore / load order).</summary>
        public bool TryClaim(StructureId claimFlagId, BaseId baseId, Vec3 position, out BaseClaim claim) =>
            TryClaimCore(claimFlagId, baseId, position, StructureTuning.BaseClaimRadiusMeters, out claim);

        /// <summary>Claims a flag with an explicit id and radius.</summary>
        public bool TryClaim(StructureId claimFlagId, BaseId baseId, Vec3 position, float radius, out BaseClaim claim) =>
            TryClaimCore(claimFlagId, baseId, position, radius, out claim);

        public bool TryGet(BaseId baseId, out BaseClaim claim)
        {
            if (_indexByBaseId.TryGetValue(baseId, out var index))
            {
                claim = _claims[index];
                return true;
            }

            claim = default;
            return false;
        }

        public bool TryGetByFlag(StructureId claimFlagId, out BaseClaim claim)
        {
            if (_baseIdByFlag.TryGetValue(claimFlagId, out var baseId))
            {
                return TryGet(baseId, out claim);
            }

            claim = default;
            return false;
        }

        /// <summary>True when any claimed base contains the position.</summary>
        public bool Contains(Vec3 position) => TryFindBaseAt(position, out _);

        /// <summary>The base containing the position (nearest when claims overlap), or <see cref="BaseId.None"/>.</summary>
        public BaseId FindBaseAt(Vec3 position) =>
            TryFindBaseAt(position, out var claim) ? claim.BaseId : BaseId.None;

        public bool TryFindBaseAt(Vec3 position, out BaseClaim claim)
        {
            var found = false;
            var bestDistanceSquared = float.MaxValue;
            claim = default;
            for (var i = 0; i < _claims.Count; i++)
            {
                var candidate = _claims[i];
                if (!candidate.Contains(position))
                {
                    continue;
                }

                var distanceSquared = candidate.DistanceSquaredXZ(position);
                if (!found || distanceSquared < bestDistanceSquared ||
                    (distanceSquared == bestDistanceSquared && candidate.BaseId.Value < claim.BaseId.Value))
                {
                    claim = candidate;
                    bestDistanceSquared = distanceSquared;
                    found = true;
                }
            }

            return found;
        }

        /// <summary>Releases the base owned by a flag; returns false when the flag claimed nothing.</summary>
        public bool Release(StructureId claimFlagId)
        {
            if (!_baseIdByFlag.TryGetValue(claimFlagId, out var baseId))
            {
                return false;
            }

            RemoveCore(baseId);
            return true;
        }

        public bool Remove(BaseId baseId)
        {
            if (!_indexByBaseId.ContainsKey(baseId))
            {
                return false;
            }

            RemoveCore(baseId);
            return true;
        }

        public void Clear()
        {
            _claims.Clear();
            _indexByBaseId.Clear();
            _baseIdByFlag.Clear();
        }

        /// <summary>Restores the allocator cursor from the save's largest base id.</summary>
        public void RestoreFromMaxSavedId(long maxSavedBaseId)
        {
            if (maxSavedBaseId < 0L)
            {
                throw new ArgumentOutOfRangeException(nameof(maxSavedBaseId), maxSavedBaseId, "Saved base ids are non-negative.");
            }

            if (maxSavedBaseId > _lastAllocatedBaseId)
            {
                _lastAllocatedBaseId = maxSavedBaseId;
            }
        }

        private bool TryClaimCore(
            StructureId claimFlagId,
            BaseId requestedBaseId,
            Vec3 position,
            float radius,
            out BaseClaim claim)
        {
            if (claimFlagId.IsNone)
            {
                throw new ArgumentException("A claim needs a claim-flag structure id.", nameof(claimFlagId));
            }

            if (_baseIdByFlag.ContainsKey(claimFlagId))
            {
                claim = default;
                return false;
            }

            if (radius <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(radius), radius, "Claim radius must be positive.");
            }

            var baseId = requestedBaseId.IsNone ? new BaseId(++_lastAllocatedBaseId) : requestedBaseId;
            if (_indexByBaseId.ContainsKey(baseId))
            {
                claim = default;
                return false;
            }

            if (baseId.Value > _lastAllocatedBaseId)
            {
                _lastAllocatedBaseId = baseId.Value;
            }

            claim = new BaseClaim(baseId, claimFlagId, position, radius);
            _claims.Add(claim);
            _indexByBaseId.Add(baseId, _claims.Count - 1);
            _baseIdByFlag.Add(claimFlagId, baseId);
            return true;
        }

        private void RemoveCore(BaseId baseId)
        {
            var index = _indexByBaseId[baseId];
            var removed = _claims[index];
            var lastIndex = _claims.Count - 1;
            _claims[index] = _claims[lastIndex];
            _claims.RemoveAt(lastIndex);
            _indexByBaseId.Remove(baseId);
            _baseIdByFlag.Remove(removed.ClaimFlagId);
            if (index != lastIndex)
            {
                _indexByBaseId[_claims[index].BaseId] = index;
            }
        }
    }
}
