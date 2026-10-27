// StreamingNavMeshTileService.Authority.cs
// Scope: resolves the ONE StreamingNavMeshTileService that actually drives the runtime NavMesh.
//
// WHY THIS EXISTS. World.unity carries two enabled services: the WorldManager's runtime authority
// (driveRuntimeNavMesh=true) and the WorldBuilder stack's bake-only child (driveRuntimeNavMesh=false).
// A bare FindFirstObjectByType returns whichever comes first, so consumers disagreed about the
// authority and the bake-only provider could answer a readiness gate as if it were the loader.
// Every runtime consumer resolves through here instead; the stack's child stays bake-only.

using UnityEngine;

namespace Zombera.World
{
    public sealed partial class StreamingNavMeshTileService
    {
        private static StreamingNavMeshTileService _resolvedRuntimeAuthority;
        private static bool _loggedMissingRuntimeAuthority;
        private static bool _loggedMultipleRuntimeAuthorities;

        /// <summary>
        ///     The enabled service whose <see cref="IsDrivingRuntimeNavMesh" /> is true - the runtime authority.
        /// </summary>
        /// <remarks>
        ///     Cached because consumers poll during a world load; the cache is dropped as soon as the authority is
        ///     destroyed, disabled or stops driving, so a scene change cannot pin a dead reference. The scene-wide
        ///     search therefore runs at most once per authority, not once per poll.
        /// </remarks>
        public static StreamingNavMeshTileService ResolveRuntimeAuthority()
        {
            if (IsUsableRuntimeAuthority(_resolvedRuntimeAuthority)) return _resolvedRuntimeAuthority;

            var services = FindObjectsByType<StreamingNavMeshTileService>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);

            _resolvedRuntimeAuthority = PickRuntimeAuthority(services);
            return _resolvedRuntimeAuthority;
        }

        private static bool IsUsableRuntimeAuthority(StreamingNavMeshTileService service)
        {
            return service != null && service.IsDrivingRuntimeNavMesh;
        }

        private static StreamingNavMeshTileService PickRuntimeAuthority(StreamingNavMeshTileService[] services)
        {
            StreamingNavMeshTileService first = null;
            StreamingNavMeshTileService second = null;
            for (var i = 0; i < services.Length; i++)
            {
                var candidate = services[i];
                if (!IsUsableRuntimeAuthority(candidate)) continue;

                if (first == null) first = candidate;
                else if (second == null) second = candidate;
            }

            if (first == null)
            {
                WarnMissingRuntimeAuthorityOnce();
                return null;
            }

            if (second != null) WarnMultipleRuntimeAuthoritiesOnce(first, second);
            return first;
        }

        private static void WarnMissingRuntimeAuthorityOnce()
        {
            if (_loggedMissingRuntimeAuthority) return;
            _loggedMissingRuntimeAuthority = true;
            Debug.LogWarning("[NavMesh] no StreamingNavMeshTileService is driving runtime NavMesh");
        }

        private static void WarnMultipleRuntimeAuthoritiesOnce(
            StreamingNavMeshTileService first,
            StreamingNavMeshTileService second)
        {
            if (_loggedMultipleRuntimeAuthorities) return;
            _loggedMultipleRuntimeAuthorities = true;
            Debug.LogWarning(
                "[NavMesh] multiple StreamingNavMeshTileService instances are driving runtime NavMesh ('" +
                first.name + "' and '" + second.name + "'); using '" + first.name + "'");
        }
    }
}
