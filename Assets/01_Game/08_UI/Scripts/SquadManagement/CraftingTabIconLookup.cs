// C5 icons: PLAN.md §14 names a planned HUD icon and a stand-in for each one the sheet lacks.
// The HUD's name lookup is editor-only (WorldHudV3Skin / HudPreviewBuilder read the sprite folder
// through AssetDatabase), so runtime falls back to the stand-in the prefab patch assigned.
using UnityEngine;
using UnityEngine.UI;

namespace Zombera.UI.SquadManagement
{
    internal static class CraftingTabIconLookup
    {
        /// <summary>Planned name first (Resources index), then the caller's stand-in.</summary>
        public static Sprite Resolve(string plannedName, Sprite standIn)
        {
            if (string.IsNullOrEmpty(plannedName))
            {
                return standIn;
            }

            var planned = Resources.Load<Sprite>("UI/Icons/" + plannedName);
            return planned != null ? planned : standIn;
        }

        public static void Apply(Image image, string plannedName, Sprite standIn)
        {
            if (image == null)
            {
                return;
            }

            image.sprite = Resolve(plannedName, standIn);
            image.enabled = image.sprite != null;
        }
    }
}
