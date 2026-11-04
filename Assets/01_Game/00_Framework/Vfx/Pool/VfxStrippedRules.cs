using System;

namespace Zombera.Vfx.Runtime
{
    /// <summary>What one prefab node must do in a stripped or haze-limited pack instance.</summary>
    public readonly struct VfxStrippedDecision
    {
        public VfxStrippedDecision(bool disable, float emissionScale, bool distortionActive)
        {
            Disable = disable;
            EmissionScale = emissionScale;
            DistortionActive = distortionActive;
        }

        /// <summary>Lights are always off; stripped/haze-off distortion children are switched off.</summary>
        public bool Disable { get; }

        /// <summary>Emission multiplier applied to a particle system (0.5 on stripped, 1 otherwise).</summary>
        public float EmissionScale { get; }

        public bool DistortionActive { get; }
    }

    /// <summary>
    ///     The stripped-variant rule, deliberately pure so a fake prefab tree proves it without Unity:
    ///     every Light is disabled at prewarm, distortion children are off in Stripped and whenever heat haze is
    ///     off, and a stripped particle system emits at half rate. Distortion is allowed only in Near.
    /// </summary>
    public static class VfxStrippedRules
    {
        public const float StrippedEmissionScale = 0.5f;

        public static VfxStrippedDecision Decide(
            bool isLight,
            bool usesDistortionMaterial,
            VfxVariant variant,
            bool distortionAllowed)
        {
            if (isLight) return new VfxStrippedDecision(true, EmissionScale(variant), false);

            var distortionActive = usesDistortionMaterial && variant != VfxVariant.Stripped && distortionAllowed;
            var disable = usesDistortionMaterial && !distortionActive;
            return new VfxStrippedDecision(disable, EmissionScale(variant), distortionActive);
        }

        /// <summary>Near only, and only when the global heat-haze switch is on (it defaults off).</summary>
        public static bool DistortionAllowed(VfxLodBand band, bool heatHazeEnabled)
        {
            return band == VfxLodBand.Near && heatHazeEnabled;
        }

        public static float EmissionScale(VfxVariant variant)
        {
            return variant == VfxVariant.Stripped ? StrippedEmissionScale : 1f;
        }

        /// <summary>Vefects names both the material and the shader with "Distortion" (case-insensitive).</summary>
        public static bool IsDistortionMaterial(string materialName, string shaderName)
        {
            return Contains(materialName, "distortion") || Contains(shaderName, "distortion");
        }

        private static bool Contains(string value, string token)
        {
            return !string.IsNullOrEmpty(value) && value.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
