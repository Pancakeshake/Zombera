using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     The single owner of the F1-F8 tab button art: the sheet it is cut from, what its sixteen tiles are
    ///     called, and the space the row gives them.
    /// </summary>
    /// <remarks>
    ///     THE NAMES LIVE HERE BECAUSE A PUBLISHED SPRITE NAME IS A CONTRACT. A prefab binds a sprite by reference,
    ///     and a re-slice that renames one leaves the prefab holding null with nothing logged. The column order is
    ///     also the TAB order - these eight names are the same eight, in the same order, as the row itself, because
    ///     the sheet was drawn from that row.
    ///     <para>
    ///         THE SHAPE A RE-EXPORT MUST COME BACK IN: cells at <see cref="TargetAspect" />, with CLEAR GUTTERS
    ///         between them - at least 8 px of fully transparent space, since the slicer separates tiles with an
    ///         alpha flood fill and a sheet whose buttons touch comes back as ONE component. Cells of 240x132 land
    ///         on the slot's own 1.82 and leave room for those gutters.
    ///     </para>
    /// </remarks>
    public static class WorldHudTabArt
    {
        /// <summary>THE SHEET'S OWN FACTS. Everything sheet-specific lives here; the slicer reads it and nothing else.</summary>
        public static readonly UiSheetSpec Spec = new()
        {
            SheetPath = "Assets/02_Shared/Art/UI/JobButtons.png",
            RectsPath = "artifacts/hud/tab-art-rects.txt",
            JobName = "hud-tab-art-slice",
            CropFolder = "artifacts/hud/tab-art",
            NamePrefix = "Tab_",
            Columns = new[] { "Squad", "Inventory", "Crafting", "Map", "Missions", "Formations", "Jobs", "Factions" },

            // MEASURED, NOT GUESSED. The gold row's halo reaches far enough to touch its neighbour, and at the
            // character-creator atlas's 200 the flood fill returned 13 components for 16 buttons - three pairs fused
            // into single 430 px blobs. Swept on the current export: 200 -> 13, 215 -> 14, 230 -> 15, 240 -> 16, and
            // still 16 at 252 with the tight boxes barely moving (143 px tall at 240 against 144 at 200).
            AlphaCutoff = 240,

            // 1983 wide, so 2048 holds it - but only just, which is why the slicer re-reads the IMPORTED texture's
            // size rather than trusting this number. A DefaultTexturePlatform override of 128 once crushed a
            // 1774x887 plate on the settings page into a hard-edged dark band on every hovered button.
            MaxTextureSize = 2048,

            // The row's space, measured off the prefab rather than chosen: TabsGroup spans 0.77 x 1920 = 1478 px,
            // less 6 px of padding and 7 gaps of 2 px leaves 1458 across eight tabs.
            SlotHeight = 100f,
            RegionWidth = 1478f,
            Chrome = 20f
        };

        /// <summary>Name of the child on each tab that carries the lit art.</summary>
        public static string SelectedOverlayName => Spec.SelectedOverlayName;

        /// <summary>The sheet, for the tools that name it in a report or resolve a tile off it.</summary>
        public static string SheetPath => Spec.SheetPath;

        /// <summary>Columns of the sheet, left to right - the same order as the tab row itself.</summary>
        public static string[] Columns => Spec.Columns;

        /// <summary>Height of a tab, from the spec so there is one place the row's geometry is stated.</summary>
        public static float TabSlotHeight => Spec.SlotHeight;

        /// <summary>The region the tab row owns, in canvas units: <c>0.77 x 1920</c>.</summary>
        public static float TabRowWidth => Spec.RegionWidth;

        /// <summary>What the row spends before any tab is placed: 6 px of padding plus 7 gaps of 2 px.</summary>
        public static float TabRowChrome => Spec.Chrome;

        /// <summary>The aspect that exactly fills the row. Narrower art fits, with margin left over.</summary>
        public static float TargetAspect => Spec.TargetAspect;

        /// <summary>Sprite name for a column in the resting state.</summary>
        public static string Name(int column) => Spec.Name(column);

        /// <summary>Sprite name for a column in the highlighted state.</summary>
        public static string SelectedName(int column) => Spec.SelectedName(column);

        /// <summary>Loads a published tile by name, or null if the sheet does not carry that name.</summary>
        public static Sprite Sprite(string name) => Spec.Sprite(name);

        /// <summary>Drops the sprite cache, so a re-slice is picked up without restarting the editor.</summary>
        public static void Invalidate() => Spec.Invalidate();
    }
}
