using UnityEngine;

namespace Zombera.Vfx.Runtime
{
    /// <summary>Pushes the rain amount and the 16 ripple sources to shader globals. No allocation.</summary>
    public static class RippleGlobals
    {
        private static readonly int RainId = Shader.PropertyToID("_ZomberaRain01");
        private static readonly int RipplesId = Shader.PropertyToID("_ZomberaRipples");
        private static readonly int QualityId = Shader.PropertyToID("_ZomberaQualityTier");
        private static readonly Vector4[] Sources = new Vector4[RippleSourceBuffer.Capacity];

        public static void Apply(RippleSourceBuffer ripples, float rain01, int qualityTier)
        {
            if (ripples == null) return;

            ripples.CopyTo(Sources);
            Shader.SetGlobalFloat(RainId, Mathf.Clamp01(rain01));
            Shader.SetGlobalVectorArray(RipplesId, Sources);
            Shader.SetGlobalInt(QualityId, qualityTier);
        }
    }
}
