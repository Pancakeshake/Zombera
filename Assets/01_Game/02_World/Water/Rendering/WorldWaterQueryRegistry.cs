using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// Process-wide access to the active water query, for consumers that cannot hold a scene reference.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     A <c>ScriptableRendererFeature</c> is an ASSET, not a scene object: it is instantiated by the render pipeline
    ///     and has no serialized reference to anything in a scene. The underwater pass therefore cannot be handed a
    ///     <c>WorldWaterSystem</c> through the inspector, and searching the scene from inside a render pass would be both
    ///     illegal on the render thread and a per-frame cost. This registry is the seam: the system registers itself when
    ///     it is enabled and the effect reads it.
    ///     </para>
    ///     <para>
    ///     A list rather than a single slot because a test scene or a tooling scene can legitimately contain more than one
    ///     water system, and picking one arbitrarily would make which water the camera is under depend on scene order.
    ///     The first READY registered query wins, which is deterministic.
    ///     </para>
    /// </remarks>
    public static class WorldWaterQueryRegistry
    {
        private static readonly List<IWorldWaterVolumeQuery> Queries = new(4);

        /// <summary>True when at least one ready query is registered.</summary>
        public static bool HasQuery
        {
            get
            {
                for (var i = 0; i < Queries.Count; i++)
                {
                    if (Queries[i]?.IsReady == true)
                        return true;
                }

                return false;
            }
        }

        /// <summary>Registers a query. Idempotent: registering the same instance twice is a no-op.</summary>
        public static void Register(IWorldWaterVolumeQuery query)
        {
            if (query == null || !query.IsReady || Queries.Contains(query))
                return;
            Queries.Add(query);
        }

        public static void Unregister(IWorldWaterVolumeQuery query)
        {
            if (query != null)
                Queries.Remove(query);
        }

        /// <summary>
        ///     The first ready registered query, or null when water is not present.
        /// </summary>
        /// <remarks>
        ///     Returns the interface rather than a concrete system so the registry stays usable from a test double. A
        ///     caller must treat null as "no water", which is different from a query that reports the camera is dry.
        /// </remarks>
        public static IWorldWaterVolumeQuery ResolveActive()
        {
            for (var i = 0; i < Queries.Count; i++)
            {
                if (Queries[i]?.IsReady == true)
                    return Queries[i];
            }

            return null;
        }

        /// <summary>Clears the registry. For tests that must not see another fixture's system.</summary>
        public static void Clear() => Queries.Clear();
    }
}
