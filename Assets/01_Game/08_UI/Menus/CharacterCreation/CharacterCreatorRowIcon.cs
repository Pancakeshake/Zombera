using System;
using UnityEngine;

namespace Zombera.UI.Menus.CharacterCreation
{
    /// <summary>
    ///     One row's icon, bound to the control it belongs to.
    /// </summary>
    /// <remarks>
    ///     A SERIALIZED PAIR, NOT A NAMING RULE. The row header asks for its icon by the same <c>dnaName</c> the
    ///     catalog uses, and this is what connects the two. The sprite cannot be found by path at runtime: the art
    ///     lives under <c>Assets/02_Shared/Art/</c>, which is not a <c>Resources</c> folder, so there is no path the
    ///     running game can use - the same reason <c>optionCatalog</c> is a serialized reference.
    ///     <para>
    ///         THIS REPLACED A <c>TMP_SpriteAsset</c> AND ITS <c>&lt;sprite&gt;</c> TAGS. TMP draws a sprite glyph at
    ///         the sprite's own size regardless of the scale recorded on the asset, so each icon rendered hundreds of
    ///         units wide and pushed the row caption out of the row. A plain <c>Image</c> with an explicit size has no
    ///         such rule to get wrong.
    ///     </para>
    /// </remarks>
    [Serializable]
    public struct CharacterCreatorRowIcon
    {
        [Tooltip("The dnaControls entry this icon belongs to, e.g. \"upperMuscle\".")]
        public string dnaName;

        [Tooltip("Glyph drawn at the left of that row's label. Null leaves the row as text alone.")]
        public Sprite sprite;
    }
}
