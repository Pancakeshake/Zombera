using UnityEngine;
using UnityEngine.UI;

namespace Zombera.UI.Menus.CharacterCreation
{
    /// <summary>
    ///     The one generated fill the character creator composites with, and the test for whether a surface is
    ///     carrying real art instead of it.
    /// </summary>
    /// <remarks>
    ///     TWO SOLID SPRITES USED TO EXIST, one per class, each with its own cached <c>Texture2D</c>. That made every
    ///     "does this already have art?" test unreliable: a surface filled by the factory's solid did not compare
    ///     equal to the controller's, so the guard read it as authored art, skipped the fallback styling and left the
    ///     surface looking unpainted. One instance makes the comparison mean what it says.
    ///     <para>
    ///         THE GUARD IS THE POINT. Several passes - the name field, the action buttons, the gender toggle - style
    ///         a surface only when it has no art of its own, because painting a solid over an atlas tile throws the
    ///         tile away. That condition was written out separately in four places, in three different spellings.
    ///     </para>
    /// </remarks>
    public static class CharacterCreatorSurface
    {
        private static Sprite _solid;

        /// <summary>A 1x1 white sprite, for surfaces that are a flat colour rather than a piece of art.</summary>
        public static Sprite Solid
        {
            get
            {
                if (_solid != null) return _solid;

                var texture = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                texture.SetPixel(0, 0, Color.white);
                texture.Apply(false, true);
                texture.hideFlags = HideFlags.HideAndDontSave;

                _solid = Sprite.Create(texture, new Rect(0f, 0f, 1f, 1f), new Vector2(0.5f, 0.5f), 1f);
                _solid.hideFlags = HideFlags.HideAndDontSave;
                return _solid;
            }
        }

        /// <summary>Whether a sprite is project art rather than the generated fill.</summary>
        public static bool IsAuthored(Sprite sprite)
        {
            return sprite != null && sprite != Solid;
        }

        /// <summary>Whether an image already carries project art, and so should not be painted over.</summary>
        public static bool IsAuthored(Image image)
        {
            return image != null && IsAuthored(image.sprite);
        }

        /// <summary>
        ///     Clears a button's interactive tint, so artwork shows as it was drawn.
        /// </summary>
        /// <remarks>
        ///     A SELECTABLE'S COLOUR BLOCK MULTIPLIES THE SPRITE, and every check of <c>Image.color</c> misses it -
        ///     the image reads white while the button renders tinted. That is exactly how the gender toggle kept
        ///     drawing blue and pink after it had been given the atlas art: the tint had been written into the colour
        ///     block by an earlier version of the code, the replacement never touched the colour block, and the two
        ///     multiplied - the gold selected tile turned olive, the dark one maroon.
        ///     <para>
        ///         IT IS SET TO WHITE RATHER THAN TO THE SPRITE'S OWN COLOUR, so a button that already carries the
        ///         states it needs - the atlas supplies hover and pressed tiles - is left alone by the transition.
        ///     </para>
        /// </remarks>
        public static void ClearTint(Button button)
        {
            if (button == null) return;

            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = Color.white;
            colors.pressedColor = Color.white;
            colors.selectedColor = Color.white;
            colors.disabledColor = Color.white;
            colors.colorMultiplier = 1f;
            button.colors = colors;
        }
    }
}
