#if UNITY_EDITOR
// ZomberaMainDevelopmentToolsMenu.cs
// A short front door on the top-level "Zombera" menu for the windows a content session actually opens: the
// World Builder hub, the Terrain Live profiler, the Item Pipeline, the modular building generator, and room
// prop placement.
//
// WHY THIS EXISTS: those windows are already reachable under Tools/World and Zombera/Content, but those menus
// have grown to ~60 and ~10 entries across Style Match, City, Zombies, Water, Weather, weapons and UMA slots.
// The windows an author opens first were buried in the middle of them. This menu is the entry point; the other
// menus stay exactly as they were, so nothing that already works is moved or removed, and this file is the only
// menu code to touch when the "open these first" set changes.
//
// WHY IT ONLY FORWARDS: the menu items deliberately contain no window logic. Each target window owns its own
// open path (GetWindow + minSize + Show), and duplicating that here would let the two drift - a size or
// docking change would apply to one entry and not the other. Every handler is a one-line call into the
// window's own opener, which also keeps this file tiny enough to read at a glance.

using UnityEditor;

namespace Zombera.Editor
{
    /// <summary>Front-door entries for the world-building windows. Menu: <c>Zombera/Main Development Tools/…</c>.</summary>
    public static class ZomberaMainDevelopmentToolsMenu
    {
        private const string Root = "Zombera/Main Development Tools/";

        /// <summary>The World Builder development hub, which owns the pipeline stage list and run controls.</summary>
        [MenuItem(Root + "World Builder", priority = 1)]
        public static void OpenWorldBuilder() => CityPipelineRunnerWindow.ShowWindow();

        /// <summary>The terrain profile knobs plus the affected-stage re-run, for tuning and watching the result.</summary>
        [MenuItem(Root + "Terrain Live", priority = 2)]
        public static void OpenTerrainLive() => WorldTerrainLiveEditorWindow.Open();

        /// <summary>
        ///     Re-imports all modular garments and hairstyles from catalog_manifest.json into ModularCharacterCatalog.
        /// </summary>
        [MenuItem(Root + "Import Modular Garment Catalog", priority = 3)]
        public static void OpenItemPipeline() => Zombera.Editor.ModularRig.ModularGarmentManifestImporter.ImportFromManifest();

        /// <summary>
        ///     The modular building generator: assembles kit parts on the 3 m grid into a building prefab,
        ///     stamps the door/window gameplay wiring, and bakes the matching proxy.
        ///     The generator's own items stay under <c>Tools/Build/Mod Kits/Building Generator</c>; this is a
        ///     front door to the same window, not a relocation.
        /// </summary>
        [MenuItem(Root + "Modular Building Generator", priority = 4)]
        public static void OpenModularBuildingGenerator() => ModularSingleLevelHouseGeneratorWindow.ShowWindow();

        /// <summary>
        ///     Room furniture placement: stage a generated building, dress a room from its palette, and save
        ///     the result as a layout prefab — automatically, or after adjusting it by hand.
        ///     Sits beside the Modular Building Generator because it is the step that follows it: the
        ///     generator emits the rooms, and this fills them.
        /// </summary>
        [MenuItem(Root + "Build Prop Placement", priority = 5)]
        public static void OpenBuildPropPlacement() => BuildPropPlacementWindow.ShowWindow();
    }
}
#endif
