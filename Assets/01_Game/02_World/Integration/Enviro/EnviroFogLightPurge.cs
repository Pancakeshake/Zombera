// EnviroFogLightPurge.cs
// Unity-free list surgery for the Enviro configuration save guard.
//
// Why it exists: in edit mode EnviroManager binds Fog = configuration.fogModule
// (EnviroManagerBase.cs:484), the persistent sub-asset. [ExecuteInEditMode]
// EnviroVolumetricFogLight.OnEnable AddLight()s itself into the module's fogLights list
// (EnviroFogModule.cs:127); when a build DestroyImmediate()s Enviro instances the light's removal is
// skipped, leaving Unity-null entries that the build's AssetDatabase.SaveAssets writes. The purge is
// kept here, with no UnityEngine dependency, so it can be tested offline as well as in EditMode.

using System;
using System.Collections;

namespace Zombera.World.Enviro
{
    /// <summary>
    /// Removes dead entries from a fog-light list while preserving the order of the live entries.
    /// </summary>
    public static class EnviroFogLightPurge
    {
        /// <summary>The gitignored Enviro configuration whose <c>fogLights</c> list grows per build.</summary>
        public const string DefaultConfigPath =
            "Assets/03_ThirdParty/Enviro 3 - Sky and Weather/Profiles/Configurations/Default Enviro Configuration 3_3_2.asset";

        /// <summary>
        /// Removes every entry for which <paramref name="isDead"/> is true, iterating backwards so the
        /// live entries keep their original order.
        /// </summary>
        /// <param name="list">The list to edit; a null list is a no-op.</param>
        /// <param name="isDead">Unity-null-aware predicate supplied by the caller.</param>
        /// <returns>The number of entries removed.</returns>
        public static int RemoveDead(IList list, Func<object, bool> isDead)
        {
            if (list == null || isDead == null)
                return 0;

            var removed = 0;
            for (var i = list.Count - 1; i >= 0; i--)
            {
                if (!isDead(list[i]))
                    continue;

                list.RemoveAt(i);
                removed++;
            }

            return removed;
        }
    }
}
