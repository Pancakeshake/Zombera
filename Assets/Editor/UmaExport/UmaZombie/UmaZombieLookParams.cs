// Serializable tuning data for the baked zombie look (§2.1 pass 1). No logic: UmaZombieLook reads it.
// "Pure" by the UMA-zombies brief: UnityEngine value types only, no UnityEditor and no native Unity APIs.

using System;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     Every colour and strength that <see cref="UmaZombieLook" /> applies to a civilian at bake time.
    ///     One instance is wrapped by <see cref="UmaZombieLookSettings" /> so the look is tunable per asset.
    /// </summary>
    [Serializable]
    public sealed class UmaZombieLookParams
    {
        /// <summary>Default skin darkening: the target luminance is this fraction of the civilian's.</summary>
        public const float DefaultSkinDarken = 0.52f;

        // The F14e calibration against the real Unity renders showed the bake multiplies the warm body
        // texture in the DISPLAY (sRGB) domain by the linear skin colour, so the neutralising multiplier
        // is the inverse of the texture's sRGB ratio, not of its linear ratio (F14d inverted the linear
        // ratio and rendered bright blue). These are that inverse shape, normalised to max channel 1.0:
        // male texture 1.000/0.741/0.582, female 1.000/0.846/0.725.
        public Color zombieSkinTintMale = new(0.5736f, 0.7833f, 1.0f, 1f);
        public Color zombieSkinTintFemale = new(0.7187f, 0.8553f, 1.0f, 1f);
        public float skinTintStrength = 1.0f;

        /// <summary>Target skin luminance × the civilian's (0..1); ≤ 0 means the 0.52 default.</summary>
        public float skinDarken = DefaultSkinDarken;

        /// <summary>Uniform ± fraction applied to skin after the tint lerp (0.04 = ±4%).</summary>
        public float skinJitter = 0.04f;

        public Color irisColor = new(0.80f, 0.80f, 0.74f, 1f);
        public Color eyeBaseColor = new(0.85f, 0.80f, 0.62f, 1f);

        public float hairDesaturate = 0.5f;
        public float hairDarken = 0.15f;

        /// <summary>RGB scale applied to every garment after desaturation (0.70 = 30% darker).</summary>
        public float garmentMultiply = 0.70f;

        public float garmentDesaturate = 0.35f;
        public Color grimeColor = new(0.55f, 0.48f, 0.40f, 1f);
        public float grimeStrength = 0.20f;

        public Color lipColor = new(0.42f, 0.38f, 0.42f, 1f);

        /// <summary>Male-only complexion overlays in seam B; female has no equivalent in the project.</summary>
        public bool addDecayOverlaysMale = true;

        /// <summary>Bumped when the parameter meaning changes, so stale sidecars can be told apart.</summary>
        public int version = 3;
    }
}
