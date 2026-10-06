using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     The single owner of the pause and speed-button art: the sheet it is cut from, what its eight tiles are
    ///     called, and the space the speed group gives them.
    /// </summary>
    /// <remarks>
    ///     THE STATES ARE THE SELECTION, NOT A HOVER. The sheet's dark row is a speed that is NOT current and the
    ///     green row is the one that IS - so the lit tile is this control's equivalent of the tab row's gold, and it
    ///     is driven by <c>TopBarController.RefreshSpeedHighlights</c> exactly as the old colour tint was. Pause is
    ///     green while time is paused, and 1x/2x/4x green while that rate is the one running.
    ///     <para>
    ///         THE ART IS WIDER THAN THE TAB ART BY A LONG WAY - 2.21 against 1.48 - which is what makes it a
    ///         layout question rather than a straight substitution. See <see cref="Spec" /> for the arithmetic.
    ///     </para>
    /// </remarks>
    public static class WorldHudSpeedButtonArt
    {
        /// <summary>THE SHEET'S OWN FACTS.</summary>
        public static readonly UiSheetSpec Spec = new()
        {
            SheetPath = "Assets/02_Shared/Art/UI/PauseButtons.png",
            RectsPath = "artifacts/hud/pause-button-art-rects.txt",
            JobName = "hud-speed-button-art-slice",
            CropFolder = "artifacts/hud/pause-button-art",

            // PREFIXED TO MATCH THE PREFAB'S OWN NODE NAMES, as the tab row does: Btn_Pause, Btn_1x, Btn_2x,
            // Btn_4x. That is what lets a verification compare a sprite's name against the node wearing it.
            NamePrefix = "Btn_",
            Columns = new[] { "Pause", "1x", "2x", "4x" },

            // 200 SEPARATES THIS SHEET CLEANLY, unlike the tab sheet - measured: 40.9% of pixels are empty at that
            // cutoff and the flood fill returns exactly 8 components, one per button, with 16-26 px gutters.
            AlphaCutoff = 200,

            // THE SHEET IS 2172 WIDE AND 2048 DOES NOT HOLD IT. At the tab sheet's ceiling it would be downscaled
            // to fit, silently - the inspector preview still draws the source, and the only place the damage shows
            // is the imported texture, which the slicer re-reads and compares.
            MaxTextureSize = 4096,

            // THE SPEED GROUP'S SPACE, and the reason the whole bar had to be re-budgeted. The tab row keeps its
            // own 100 px height, which at the tab art's 1.48 aspect costs 8 x 147 + 20 = 1200 px of the 1920
            // reference. That leaves 720 px, and four buttons at this art's 2.21 aspect are 2.21 x h + 28 wide
            // together - so h cannot exceed (720 - 28) / (4 x 2.21) = 78. At 76 the group asks for 700 and the bar
            // totals 1900, leaving 20 px of slack rather than the 2 px that 78 would leave.
            SlotHeight = 76f,
            RegionWidth = 720f,
            Chrome = 28f
        };

        /// <summary>Name of the child on each button that carries the lit art.</summary>
        public static string SelectedOverlayName => Spec.SelectedOverlayName;

        /// <summary>Height of a speed button, from the spec so there is one place the group's geometry is stated.</summary>
        public static float ButtonHeight => Spec.SlotHeight;

        /// <summary>The region the speed group owns, in canvas units.</summary>
        public static float GroupWidth => Spec.RegionWidth;

        /// <summary>What the group spends before any button is placed: 8 px padding each side plus 3 gaps of 4 px.</summary>
        public static float GroupChrome => Spec.Chrome;

        /// <summary>Sprite name for a column in the resting state.</summary>
        public static string Name(int column) => Spec.Name(column);

        /// <summary>Sprite name for a column in the lit state.</summary>
        public static string SelectedName(int column) => Spec.SelectedName(column);

        /// <summary>Loads a published tile by name, or null if the sheet does not carry that name.</summary>
        public static Sprite Sprite(string name) => Spec.Sprite(name);

        /// <summary>Drops the sprite cache, so a re-slice is picked up without restarting the editor.</summary>
        public static void Invalidate() => Spec.Invalidate();
    }
}
