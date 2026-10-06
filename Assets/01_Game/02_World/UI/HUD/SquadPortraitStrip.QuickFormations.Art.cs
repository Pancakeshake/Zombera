#region

using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Zombera.Systems;

#endregion

namespace Zombera.UI
{
    /// <summary>One quick-formation button: the authored node, and the two plates it swaps between.</summary>
    /// <remarks>
    ///     THE PREFAB IS THE AUTHORITY, AND THIS IS HOW IT SAYS SO. Before this existed the strip built its buttons
    ///     at runtime and found them again by NAME, so the five nodes were absent from the prefab entirely - which
    ///     is why they showed up in play mode and were invisible in the Scene View. A name lookup is also silent
    ///     when it misses: the strip simply builds a second set and the authored ones sit there dead, looking
    ///     correct in the prefab and doing nothing on screen.
    ///     <para>
    ///         THE TWO PLATES ARE THE TWO STATES, the same arrangement <c>squadTabPlate</c> /
    ///         <c>squadTabPlateSelected</c> uses. They are cut out of <c>formationcontrols.png</c> by
    ///         <c>Tools &gt; World &gt; HUD - Extract Formation Plates</c> and live in Assets/02_Shared/Art/UI/HUD.
    ///     </para>
    /// </remarks>
    [Serializable]
    public struct QuickFormationBinding
    {
        public FormationType type;
        public Button button;
        public Sprite resting;
        public Sprite selected;
    }

    public sealed partial class SquadPortraitStrip
    {
        /// <summary>The five authored buttons and their art, filled by the formation-art binder.</summary>
        /// <remarks>
        ///     EMPTY IS A SUPPORTED STATE. Two of the four strips in the project - the inventory selector and the
        ///     roster modal - are not the bottom strip and never build this row at all, and a strip that has this
        ///     array empty falls back to the original find-or-create path rather than drawing nothing.
        /// </remarks>
        [SerializeField] private QuickFormationBinding[] quickFormationBindings = Array.Empty<QuickFormationBinding>();

        /// <summary>Puts the serialized prefab buttons into the map, one per formation type.</summary>
        /// <remarks>
        ///     THE CHILD TEST IS NOT DECORATION. A binding survives a prefab edit that moves a button out of the
        ///     strip, or repoints it at a node elsewhere in the HUD, and a button that is not under the strip would
        ///     then be laid out, shown and hidden by a row it does not belong to. A binding that fails the test is
        ///     skipped, so the find-or-create pass can supply a real button for that type instead - which is the
        ///     same rule the scene-dressing tools follow: a wrong reference is worse than a missing one.
        /// </remarks>
        private void BindAuthoredQuickFormationButtons()
        {
            if (quickFormationBindings == null || _quickFormationStripRoot == null) return;

            for (var i = 0; i < quickFormationBindings.Length; i++)
            {
                var binding = quickFormationBindings[i];
                if (binding.button == null) continue;
                if (!binding.button.transform.IsChildOf(_quickFormationStripRoot)) continue;

                _quickFormationButtonByType[binding.type] = binding.button;

                var label = binding.button.GetComponentInChildren<TextMeshProUGUI>(true);
                if (label != null) _quickFormationLabelByButton[binding.button] = label;
            }
        }

        /// <summary>The two plates bound to <paramref name="type" />, if the binder has run for this strip.</summary>
        private bool TryGetQuickFormationArt(FormationType type, out Sprite resting, out Sprite selected)
        {
            resting = null;
            selected = null;
            if (quickFormationBindings == null) return false;

            for (var i = 0; i < quickFormationBindings.Length; i++)
            {
                if (quickFormationBindings[i].type != type) continue;

                resting = quickFormationBindings[i].resting;
                selected = quickFormationBindings[i].selected;
                return resting != null || selected != null;
            }

            return false;
        }
    }
}
