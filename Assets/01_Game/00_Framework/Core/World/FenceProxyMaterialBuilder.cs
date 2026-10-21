using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World
{
    /// <summary>
    ///     Derives the OPAQUE copy of a fence kit material that the merged proxy renders with.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Turning alpha clip OFF is what fixes the chain-link panel disappearing at range.
    ///         Its wire covers 7.0% of the tile, so the mip chain averages alpha toward 0.07 and
    ///         falls below <c>_Cutoff</c> - at which point the ENTIRE panel clips away, not just
    ///         its holes. With clip off, the averaged colour is what renders, which is exactly
    ///         the grey haze real chain-link reads as from far away.
    ///     </para>
    ///     <para>
    ///         Derived from the real material rather than authored fresh, so the proxy
    ///         inherits the colour and is guaranteed to reference a shader that is in the
    ///         build. A <c>Shader.Find</c> at runtime is the thing AGENTS.md warns about.
    ///     </para>
    ///     <para>
    ///         Shared between the two callers the same way <see cref="FenceProxyMeshBuilder" /> is:
    ///         <c>FenceProxyManager</c> makes a runtime copy and caches it per source, while the
    ///         city pipeline makes a MATERIAL ASSET, because a proxy baked into a saved scene
    ///         cannot reference a material that only exists in memory.
    ///     </para>
    /// </remarks>
    public static class FenceProxyMaterialBuilder
    {
        /// <summary>
        ///     An opaque copy of <paramref name="source" />, or null when the source is null.
        ///     The caller owns the result and is responsible for caching or saving it.
        /// </summary>
        public static Material MakeOpaqueCopy(Material source)
        {
            if (source == null) return null;

            var proxy = new Material(source) { name = source.name + FenceProxyNaming.ProxyMaterialSuffix };

            proxy.SetFloat("_AlphaClip", 0f);
            proxy.DisableKeyword("_ALPHATEST_ON");
            proxy.SetFloat("_Surface", 0f);
            if (proxy.HasProperty("_Cutoff")) proxy.SetFloat("_Cutoff", 0f);
            proxy.renderQueue = -1;
            proxy.SetOverrideTag("RenderType", "Opaque");
            proxy.enableInstancing = true;

            return proxy;
        }

        /// <summary>
        ///     First usable material in a piece list, so the proxy renders in the kit's own
        ///     colour rather than in magenta or white.
        /// </summary>
        public static Material FirstMaterial(IReadOnlyList<Renderer> pieces)
        {
            if (pieces == null) return null;

            for (var i = 0; i < pieces.Count; i++)
            {
                var renderer = pieces[i];
                if (renderer == null) continue;

                var shared = renderer.sharedMaterials;
                if (shared == null || shared.Length == 0) continue;
                if (shared[0] != null) return shared[0];
            }

            return null;
        }
    }
}
