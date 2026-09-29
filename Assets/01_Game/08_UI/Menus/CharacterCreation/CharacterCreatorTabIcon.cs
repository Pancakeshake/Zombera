using System;
using UnityEngine;

namespace Zombera.UI.Menus.CharacterCreation
{
    /// <summary>
    ///     One tab's two tiles - idle and selected - bound to the tab that shows them.
    /// </summary>
    /// <remarks>
    ///     THE ART ALREADY DRAWS WHICH TAB IS CHOSEN, so the button swaps between these two rather than tinting one.
    ///     It used to be painted over: <c>SetTabButtonState</c> set the image colour to <c>tabActiveTint</c> or
    ///     <c>tabNormalTint</c>, which put a dark red rectangle on the selected tab and a grey one on the rest, on top
    ///     of gold and dark tiles that already said the same thing. The tints survive below as the fallback for a
    ///     project with no tab art bound.
    ///     <para>
    ///         A SERIALIZED PAIR FOR THE SAME REASON <see cref="CharacterCreatorRowIcon" /> IS ONE: the tiles live
    ///         under <c>Assets/02_Shared/Art/</c>, which is not a <c>Resources</c> folder, so the runtime has no path
    ///         to them.
    ///     </para>
    /// </remarks>
    [Serializable]
    public struct CharacterCreatorTabIcon
    {
        [Tooltip("Tab name as SetActiveTab uses it: Body, Hair, Skin or Presets.")]
        public string tabName;

        [Tooltip("Tile shown while this tab is not the active one.")]
        public Sprite idle;

        [Tooltip("Tile shown while this tab is the active one.")]
        public Sprite selected;
    }
}
