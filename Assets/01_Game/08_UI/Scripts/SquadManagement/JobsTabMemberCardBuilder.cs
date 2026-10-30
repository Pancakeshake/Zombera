// Shared member portrait resolution for the Jobs tab. The old member-card row builder was replaced by
// the grid rows (JobsTabController.Rows.cs); only the portrait path is still shared.
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Zombera.Systems;

namespace Zombera.UI.SquadManagement
{
    /// <summary>
    ///     Resolves a squad member's portrait from the runtime portrait studio, falling back to the
    ///     initial letter. Extracted so the jobs grid has one portrait path.
    /// </summary>
    internal static class JobsTabMemberCardBuilder
    {
        internal static void ApplyPortrait(Image portraitImage, TMP_Text initialText, SquadMember member)
        {
            if (portraitImage == null) return;

            var unit = member?.Unit;
            if (unit == null)
            {
                portraitImage.sprite = null;
                if (initialText != null) initialText.gameObject.SetActive(true);
                return;
            }

            var studio = PortraitStudioManager.Instance;
            if (studio == null)
            {
                if (initialText != null) initialText.gameObject.SetActive(true);
                return;
            }

            var unitKey = string.IsNullOrWhiteSpace(unit.UnitId) ? unit.GetInstanceID().ToString() : unit.UnitId;
            if (studio.TryGetCachedPortrait(unitKey, out var cachedSprite) && cachedSprite != null)
            {
                portraitImage.sprite = cachedSprite;
                portraitImage.color = Color.white;
                if (initialText != null) initialText.gameObject.SetActive(false);
                return;
            }

            studio.RefreshPortraitFromUnit(unit);
            if (initialText != null) initialText.gameObject.SetActive(true);
        }
    }
}
