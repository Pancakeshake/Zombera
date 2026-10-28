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
        public Color zombieSkinTint = new(0.47f, 0.52f, 0.44f, 1f);
        public float skinTintStrength = 0.75f;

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
        public int version = 1;
    }
}
