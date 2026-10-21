#region

using UnityEngine;
using Zombera.AI;
using Zombera.Systems;

#endregion

namespace Zombera.World.Regions
{
    /// <summary>
    ///     The prefabs the region-materialisation path instantiates, resolved at runtime.
    /// </summary>
    /// <remarks>
    ///     WHY THIS ASSET EXISTS. <see cref="RegionManager" /> drives two materialisers and both begin with
    ///     <c>if (prefab == null) return;</c>; neither logs, so an unbound spawner produces no spawn, no error and
    ///     no warning. Their prefab fields are private <c>[SerializeField]</c> values, and the world-scene
    ///     provisioner is RUNTIME code - it cannot call <c>AssetDatabase.LoadAssetAtPath</c>. The Boot-authored
    ///     copies of those components cannot supply the reference either: they are destroyed with Boot.unity
    ///     (measured - zero <c>SurvivorSpawner</c> instances once the world scene is up). So the prefab has to
    ///     arrive through a route runtime code can reach.
    ///     <para>
    ///         WHY RESOURCES, NOT ADDRESSABLES. Addressables is not installed in this project
    ///         (<c>Packages/manifest.json</c>), and <c>Resources.Load</c> is already how this project hands runtime
    ///         code its configuration - <c>World/CityStreetscapeConfig</c>, <c>World/StreamedCityCatalog</c>,
    ///         <c>RoadNetworkSettings</c>, <c>FactionDefinitionRegistry</c>. This asset sits beside those.
    ///     </para>
    ///     <para>
    ///         WHY Survivor.prefab IS NOT MOVED INTO Resources. Five editor tools hard-code its current path
    ///         (<c>SurvivorPrefabBuilder</c> writes it; <c>SurvivorSceneWiring</c>, two render checks and a lineup
    ///         tool read it), so moving the asset would churn all of them to gain nothing this catalog does not
    ///         already provide.
    ///     </para>
    /// </remarks>
    [CreateAssetMenu(menuName = "Zombera/World/Region Runtime Catalog", fileName = "RegionRuntimeCatalog")]
    public sealed class RegionRuntimeCatalog : ScriptableObject
    {
        /// <summary>Resources-relative path of the authored catalog, without extension.</summary>
        public const string ResourcesPath = "World/RegionRuntimeCatalog";

        [Header("Region Materialisation")] [SerializeField]
        private SurvivorController survivorPrefab;

        [SerializeField] private ZombieController zombiePrefab;

        public SurvivorController SurvivorPrefab => survivorPrefab;

        public ZombieController ZombiePrefab => zombiePrefab;

        /// <summary>Loads the catalog, or null when it has not been authored.</summary>
        public static RegionRuntimeCatalog Load()
        {
            return Resources.Load<RegionRuntimeCatalog>(ResourcesPath);
        }
    }
}
