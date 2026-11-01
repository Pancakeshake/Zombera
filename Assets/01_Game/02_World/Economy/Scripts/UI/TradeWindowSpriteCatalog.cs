using System;
using UnityEngine;

namespace Zombera.World.Economy.UI
{
    /// <summary>
    ///     The HUD sprites the code-built trade window resolves at runtime.
    /// </summary>
    /// <remarks>
    ///     WHY THIS ASSET EXISTS. The trade window is built at runtime by <c>EconomyServiceBootstrap</c>, so
    ///     there is no prefab instance whose serialized fields can carry the references. The window used to
    ///     call <c>AssetDatabase.LoadAssetAtPath</c> under <c>#if UNITY_EDITOR</c>; a built player therefore
    ///     resolved none of the 17 sprites and drew flat colours. A runtime code path cannot call
    ///     <c>AssetDatabase</c>, so the sprites have to arrive through a route a player can reach.
    ///     <para>
    ///         WHY RESOURCES, NOT ADDRESSABLES. Addressables is not installed in this project
    ///         (<c>Packages/manifest.json</c>), and <c>Resources.Load</c> is already how this project hands
    ///         runtime code its configuration - <c>World/RegionRuntimeCatalog</c>, <c>World/CityStreetscapeConfig</c>,
    ///         <c>World/StreamedCityCatalog</c>, <c>RoadNetworkSettings</c>. This catalog sits beside them.
    ///     </para>
    ///     <para>
    ///         WHY THE ART IS NOT MOVED. The 17 PNGs live in <c>HudPreview/Sprites</c>, which is the import target
    ///         the E5c slot and its importer use; moving them would churn that importer and every path in the
    ///         slot for no gain, because a Resources asset can reference sprites outside Resources and the build
    ///         pulls them in through this asset's dependencies.
    ///     </para>
    /// </remarks>
    [CreateAssetMenu(menuName = "Zombera/Economy/Trade Window Sprite Catalog", fileName = "TradeWindowSprites")]
    public sealed class TradeWindowSpriteCatalog : ScriptableObject
    {
        /// <summary>Resources-relative path of the authored catalog, without extension.</summary>
        public const string ResourcesPath = "UI/TradeWindowSprites";

        [SerializeField] private Sprite[] _sprites;

        /// <summary>Returns the sprite whose asset name matches, or null when it is not in the catalog.</summary>
        public Sprite Find(string spriteName)
        {
            if (_sprites == null || string.IsNullOrEmpty(spriteName)) return null;

            for (var i = 0; i < _sprites.Length; i++)
            {
                var sprite = _sprites[i];
                if (sprite != null && string.Equals(sprite.name, spriteName, StringComparison.Ordinal)) return sprite;
            }

            return null;
        }

        /// <summary>Loads the catalog, or null when it has not been authored.</summary>
        public static TradeWindowSpriteCatalog Load()
        {
            return Resources.Load<TradeWindowSpriteCatalog>(ResourcesPath);
        }
    }
}
