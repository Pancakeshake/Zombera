#if UNITY_EDITOR
// TerrainTreePrototypeCatalog.cs
// THE list of source trees that become Terrain tree prototypes, in one place.
//
// WHY THIS FILE EXISTS. Two editor tools need the same list and they live in DIFFERENT assemblies:
//
//   FixTerrainTreeSoftOcclusionWarning  Assembly-CSharp-Editor      (Assets/Editor)
//   TerrainTreeSizeVariantTool          Zombera.World.City.Editor   (Assets/Editor/CityPipeline)
//
// Generation runs wrappers -> then size variants, so each tool has to know which prefabs are the BASE
// prototypes: a size class is named "<base>_Size16", and the variant tool must never treat a "_Size" prefab
// as a base (or a second run would build variants of variants). Keeping that knowledge in one array stops
// the two lists drifting apart, which is exactly the bug the MeshCollider stripping had to work around.
//
// NAMING RULE for the generated prototype prefabs: "<Kind>_<Species>_TerrainLod", optionally suffixed
// "_Size16" / "_Size23". The suffix is load-bearing - TerrainTreeSizeVariantTool.CollectBasePrefabPaths
// skips any name containing "_Size".

namespace Zombera.Editor
{
    /// <summary>One source tree and the LOD-wrapped Terrain tree prototype generated from it.</summary>
    public readonly struct TerrainTreePrototypeSource
    {
        public TerrainTreePrototypeSource(string sourcePath, string prefabName)
        {
            SourcePath = sourcePath;
            PrefabName = prefabName;
        }

        /// <summary>Project-relative path of the model or prefab to wrap.</summary>
        public string SourcePath { get; }

        /// <summary>File name (no extension) of the generated prototype prefab.</summary>
        public string PrefabName { get; }

        /// <summary>
        ///     Enables <c>foreach (var (sourcePath, prefabName) in ...)</c>. Kept because the generators read this
        ///     as a pair and positional deconstruction says that more directly than two property reads.
        /// </summary>
        public void Deconstruct(out string sourcePath, out string prefabName)
        {
            sourcePath = SourcePath;
            prefabName = PrefabName;
        }
    }

    /// <summary>
    ///     The source trees that become Terrain tree prototypes. Order is stable and makes no promise about
    ///     prototype INDEX - WorldNaturePlacer resolves prototype indices by prefab instance id at runtime, so
    ///     reordering this array cannot mis-assign an entry.
    /// </summary>
    public static class TerrainTreePrototypeCatalog
    {
        private const string PostApocalyptic =
            "Assets/03_ThirdParty/GameReady3D/Post_Apocalyptic_Asset_Pack/Prefabs/";

        private const string StylizedNature =
            "Assets/03_ThirdParty/Mind Code Interactive/Easy Build System/Packages/Samples/Shared/Art/Models/Stylized Nature/Models/";

        private const string NatureProps = "Assets/02_Shared/Prefabs/Props/Nature/";

        /// <summary>
        ///     GameReady3D "Post Apocalyptic Asset Pack" - the active wilderness tree set.
        /// </summary>
        /// <remarks>
        ///     Chosen over the CGAxis volumes that were originally trialled: measured, these are 7.6k-17.7k
        ///     triangles WITH an authored LODGroup, against 326k-2.6M triangles and no LODs from CGAxis. The
        ///     terrain-tree path draws a prototype instance at full detail with nothing to fall back to, so a
        ///     multi-million-triangle prototype is not usable here at any density.
        ///     <para>
        ///         All six inherit a MeshCollider from their base, which Unity refuses on terrain - see
        ///         <see cref="TerrainTreeColliderSanitizer" />. The generator strips it.
        ///     </para>
        /// </remarks>
        public static readonly TerrainTreePrototypeSource[] PostApocalypticTrees =
        {
            new(PostApocalyptic + "SM_Pine_Tree_A.prefab", "GA_Pine_A_TerrainLod"),
            new(PostApocalyptic + "SM_Pine_Tree_B.prefab", "GA_Pine_B_TerrainLod"),
            new(PostApocalyptic + "SM_Pine_Tree_C.prefab", "GA_Pine_C_TerrainLod")
        };

        /// <summary>
        ///     Large deciduous trees from the same pack, for hero / low-density placement only.
        /// </summary>
        /// <remarks>
        ///     Measured 29 m, 40 m and 49 m tall. That is 3-5x the conifers, so they are deliberately NOT wired
        ///     into <c>WorldNatureProfile</c> at the conifer densities - a 49 m tree at 90 per km2 would read as
        ///     a wall rather than a forest. Wrapped here so they are ready for a low-density or hand-placed
        ///     entry when one is wanted.
        /// </remarks>
        public static readonly TerrainTreePrototypeSource[] PostApocalypticLargeTrees =
        {
            new(PostApocalyptic + "SM_Trees_A.prefab", "GA_Tree_A_TerrainLod"),
            new(PostApocalyptic + "SM_Trees_B.prefab", "GA_Tree_B_TerrainLod"),
            new(PostApocalyptic + "SM_Trees_C.prefab", "GA_Tree_C_TerrainLod")
        };

        /// <summary>
        ///     Every source the generator wraps, base prototypes first. Size classes are produced FROM the base
        ///     prefabs by <c>TerrainTreeSizeVariantTool</c>, so they must never appear here as sources.
        /// </summary>
        public static TerrainTreePrototypeSource[] All()
        {
            var conifers = PostApocalypticTrees;
            var large = PostApocalypticLargeTrees;
            var all = new TerrainTreePrototypeSource[conifers.Length + large.Length];
            conifers.CopyTo(all, 0);
            large.CopyTo(all, conifers.Length);
            return all;
        }
    }
}
#endif
