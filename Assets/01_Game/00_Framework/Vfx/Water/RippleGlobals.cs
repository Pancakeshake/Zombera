using UnityEngine;

namespace Zombera.Vfx.Runtime
{
    /// <summary>Pushes the rain amount, ripple strengths, clock and 16 sources to shader globals. No allocation.</summary>
    public static class RippleGlobals
    {
        private static readonly Vector4[] Sources = new Vector4[RippleSourceBuffer.Capacity];
        private static int _rainId;
        private static int _rainStrengthId;
        private static int _interactionStrengthId;
        private static int _clockId;
        private static int _ripplesId;
        private static int _qualityId;
        private static int _wetnessId;
        private static bool _idsReady;
        private static float _wetness;
        private static float _lastNow = -1f;

        /// <summary>Test/dev view of the reused upload array; Reset must leave every entry at zero.</summary>
        internal static Vector4[] DevSources
        {
            get { return Sources; }
        }

        public static void Apply(RippleSourceBuffer ripples, float rain01, int qualityTier, float now)
        {
            if (ripples == null) return;

            EnsureIds();
            ripples.CopyTo(Sources);
            Shader.SetGlobalFloat(_rainId, Mathf.Clamp01(rain01));
            Shader.SetGlobalFloat(_rainStrengthId, VfxRippleRules.RainStrength);
            Shader.SetGlobalFloat(_interactionStrengthId, VfxRippleRules.InteractionStrength);
            Shader.SetGlobalVector(
                _clockId,
                new Vector4(now, VfxRippleRules.Lifetime, VfxRippleRules.Speed,
                    ripples.CountLive(now, VfxRippleRules.Lifetime)));
            Shader.SetGlobalVectorArray(_ripplesId, Sources);
            Shader.SetGlobalInt(_qualityId, qualityTier);
            Shader.SetGlobalFloat(_wetnessId, StepWetness(rain01, now));
        }

        // The first push after a reset snaps to the rain's wetness, so a world joined in a downpour is
        // already wet; after that it soaks and dries over time. A long hitch counts as half a second.
        private static float StepWetness(float rain01, float now)
        {
            _wetness = _lastNow < 0f
                ? VfxRippleRules.WetnessTarget(rain01)
                : VfxRippleRules.WetnessStep(_wetness, rain01, Mathf.Min(now - _lastNow, 0.5f));
            _lastNow = now;
            return _wetness;
        }

        /// <summary>
        ///     Clears every ripple global so edit-mode scene views do not keep the last play session's rain, strengths,
        ///     clock or sources alive. The array is cleared first, then reused for the upload; no allocation.
        /// </summary>
        public static void Reset()
        {
            for (var i = 0; i < Sources.Length; i++) Sources[i] = default;
            _wetness = 0f;
            _lastNow = -1f;

            // Reset runs from the director's OnDestroy, which can happen while the editor tears the native shader
            // bindings down. In that window the push throws SecurityException; the array is already clear, and a
            // failed push must not escape OnDestroy.
            try
            {
                EnsureIds();
                Shader.SetGlobalFloat(_rainId, 0f);
                Shader.SetGlobalFloat(_rainStrengthId, 0f);
                Shader.SetGlobalFloat(_interactionStrengthId, 0f);
                Shader.SetGlobalFloat(_wetnessId, 0f);
                Shader.SetGlobalVector(_clockId, Vector4.zero);
                Shader.SetGlobalVectorArray(_ripplesId, Sources);
            }
            catch (System.Security.SecurityException)
            {
            }
        }

        private static void EnsureIds()
        {
            if (_idsReady) return;

            _rainId = Shader.PropertyToID("_ZomberaRain01");
            _rainStrengthId = Shader.PropertyToID("_ZomberaRainRippleStrength");
            _interactionStrengthId = Shader.PropertyToID("_ZomberaInteractionRippleStrength");
            _clockId = Shader.PropertyToID("_ZomberaRippleClock");
            _ripplesId = Shader.PropertyToID("_ZomberaRipples");
            _qualityId = Shader.PropertyToID("_ZomberaQualityTier");
            _wetnessId = Shader.PropertyToID("_ZomberaWetness01");
            _idsReady = true;
        }
    }
}
