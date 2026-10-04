#if UNITY_EDITOR
using System;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     One colour of a garment: a name for the inventory, and the tint that produces it.
    ///     <para>
    ///     A variant is authored as DATA, not as art. The shape supplies the mesh, the slot and the overlay;
    ///     the variant supplies only a colour, which is applied as a UMA shared tint on the shape's white
    ///     mask. That is why adding a colour costs one recipe and one item rather than a mesh or a texture -
    ///     see docs/uma-content-pipeline.md §19-22.
    ///     </para>
    /// </summary>
    [Serializable]
    public sealed class UmaContentVariant
    {
        [SerializeField] private string _name = "Red";
        [SerializeField] private Color _colour = new Color(0.78f, 0.13f, 0.12f, 1f);

        public UmaContentVariant()
        {
        }

        public UmaContentVariant(string name, Color colour)
        {
            _name = name;
            _colour = colour;
        }

        /// <summary>Shown in the inventory, and used to name the variant's assets.</summary>
        public string Name
        {
            get => _name;
            set => _name = value;
        }

        /// <summary>
        ///     The tint. Multiplied into the shape's albedo, so this is the colour the garment IS - white would
        ///     mean "no tint", which is not a variant, it is the shape.
        /// </summary>
        public Color Colour
        {
            get => _colour;
            set => _colour = value;
        }

        /// <summary>
        ///     A variant has to be nameable and has to actually change something. White is rejected because it
        ///     is the identity for the tint multiply: it would produce an item indistinguishable from the
        ///     shape while still costing a recipe, an item and an icon.
        /// </summary>
        public bool IsValid(out string reason)
        {
            reason = null;

            if (string.IsNullOrWhiteSpace(_name))
            {
                reason = "no name.";
                return false;
            }

            if (!IsSafeAssetName(_name))
            {
                reason = "name '" + _name + "' contains characters that cannot go in an asset name.";
                return false;
            }

            if (IsEffectivelyWhite(_colour))
            {
                reason = "colour is white, which is the identity for the tint - it would duplicate the shape.";
                return false;
            }

            return true;
        }

        /// <summary>
        ///     Asset names come from the variant name, so path separators and the characters Unity rejects in
        ///     file names have to be refused here rather than failing somewhere deeper with a worse message.
        /// </summary>
        public static bool IsSafeAssetName(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return false;

            var invalid = new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|' };
            for (var i = 0; i < invalid.Length; i++)
            {
                if (value.IndexOf(invalid[i]) >= 0)
                    return false;
            }

            return value.Trim().Length > 0;
        }

        private static bool IsEffectivelyWhite(Color colour) =>
            colour.r > 0.98f && colour.g > 0.98f && colour.b > 0.98f;

        public override string ToString() =>
            _name + " " + ColorUtility.ToHtmlStringRGB(_colour);
    }
}
#endif
