// BaseAnchors.cs
// Scope: the allocation-free read Squad Jobs needs on a scheduler tick - "where is the nearest claim
// flag, and how far does its claim reach?" - without a scene scan.
//
// WHY A STATIC READ OVER ONE BaseClaims INSTANCE. The claims themselves are session data (a flag creates
// one on completion, deconstruct releases it, session teardown clears it), so the write side stays on
// StructureRegistryHost, the session host that already sees placed/removed. The read side is static and
// allocation-free, so a tick can call it from any assembly without resolving a MonoBehaviour.
using System.Collections.Generic;

namespace Zombera.Building
{
    /// <summary>Nearest claim-flag anchor, read from the session's one <see cref="BaseClaims"/>.</summary>
    public static class BaseAnchors
    {
        private static readonly BaseClaims LiveClaims = new BaseClaims();

        /// <summary>
        ///     The one live claim set. StructureRegistryHost adds/releases claims here and clears it when
        ///     the world session ends; readers should use <see cref="TryGetNearest"/>.
        /// </summary>
        public static BaseClaims Claims => LiveClaims;

        /// <summary>
        ///     True when at least one base exists. Returns the claim flag's XZ position and its radius
        ///     (25 m, PLAN §8.4) for the claim nearest to <paramref name="x"/>, <paramref name="z"/>.
        ///     No allocation; false zeroes the outputs.
        /// </summary>
        public static bool TryGetNearest(float x, float z, out float anchorX, out float anchorZ, out float radius)
        {
            anchorX = 0f;
            anchorZ = 0f;
            radius = 0f;

            IReadOnlyList<BaseClaim> claims = LiveClaims.Claims;
            var found = false;
            var bestDistanceSquared = float.MaxValue;
            var bestBaseId = long.MaxValue;

            for (var i = 0; i < claims.Count; i++)
            {
                var claim = claims[i];
                var dx = x - claim.Position.X;
                var dz = z - claim.Position.Z;
                var distanceSquared = (dx * dx) + (dz * dz);

                // Ties go to the lower base id, so the answer does not depend on removal order.
                if (found &&
                    (distanceSquared > bestDistanceSquared ||
                     (distanceSquared == bestDistanceSquared && claim.BaseId.Value >= bestBaseId)))
                {
                    continue;
                }

                found = true;
                bestDistanceSquared = distanceSquared;
                bestBaseId = claim.BaseId.Value;
                anchorX = claim.Position.X;
                anchorZ = claim.Position.Z;
                radius = claim.Radius;
            }

            return found;
        }
    }
}
