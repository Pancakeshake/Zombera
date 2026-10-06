#if UNITY_EDITOR
// WorldHudPrefabAsset.cs
//
// THE SINGLE OWNER of the WorldHUDCanvas prefab's path, now that the builder has been retired.
//
// WHY IT EXISTS AT ALL. This constant used to live on WorldHudSetupTool, which was fine while that tool
// built the HUD - the path and the builder were one concern. The builder is gone: WorldHUDCanvas.prefab is
// the source of truth for the entire world HUD, and it is edited by the patch jobs in this folder. The path
// outlived the tool, so it moved here rather than keeping a dead builder file alive for one string.
//
// The path has a recorded failure history worth keeping in mind: it moved once (2026-07-30, a pure git
// rename) and two tools that had hardcoded it as a string literal kept pointing at the old location and
// silently failed for weeks. Git moves an asset but cannot rewrite a string. One owner, referenced by every
// tool that touches the prefab, is the fix.

using TMPro;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Shared facts about the canonical world-HUD prefab asset.</summary>
    public static class WorldHudPrefabAsset
    {
        /// <summary>
        ///     THE single owner of this path. Every tool that loads, patches or audits the HUD prefab must
        ///     reference this and must not restate the string.
        /// </summary>
        public const string Path = "Assets/02_Shared/Prefabs/Systems/UI/HUD/WorldHUDCanvas.prefab";

        /// <summary>
        ///     Name of the full-screen base surface. Owned here because two things depend on the exact string:
        ///     the patch that creates the node and the layout test that asserts where it sits.
        /// </summary>
        public const string BackdropName = "Backdrop";

        /// <summary>
        ///     Base surface colour. Alpha is the only channel the runtime changes
        ///     (<c>WorldHUDController.backdropColor</c> applies its own), so the RGB here is what a designer
        ///     sees in the editor.
        /// </summary>
        public static readonly Color BackdropColor = new(0.05f, 0.06f, 0.08f, 0.97f);

        /// <summary>
        ///     Normalises text overflow across a HUD subtree.
        ///     <para>
        ///     TMP's <c>Ellipsis</c> overflow mode is not used anywhere in this HUD, and a stray one renders
        ///     "..." inside a fixed-size tile where the design wants a clean cut. Only <c>Ellipsis</c> is
        ///     rewritten; every other mode, and text that is already <c>Truncate</c>, is left alone.
        ///     </para>
        /// </summary>
        public static void NormalizeHudTextOverflow(Transform root)
        {
            if (root == null) return;

            var texts = root.GetComponentsInChildren<TextMeshProUGUI>(true);
            foreach (var text in texts)
            {
                if (text == null || text.overflowMode != TextOverflowModes.Ellipsis) continue;
                text.overflowMode = TextOverflowModes.Truncate;
            }
        }
    }
}
#endif
