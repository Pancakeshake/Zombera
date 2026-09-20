using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// Applies the owned underwater look - fog, tint, absorption and a waterline transition - when the camera is in water.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     The effect is driven entirely by the camera's own water query, so there is no trigger volume, no second camera
    ///     and no physics. Each frame the feature asks the registered water query how far below the surface the camera is,
    ///     and blends the effect in across the transition band. That is what makes crossing the waterline a smooth fade
    ///     rather than a hard cut between two different looks.
    ///     </para>
    ///     <para>
    ///     Register this feature on the URP renderer asset. It must run AFTER rendering, because it grades the scene
    ///     colour rather than adding geometry.
    ///     </para>
    /// </remarks>
    public sealed class ZomberaUnderwaterRendererFeature : ScriptableRendererFeature
    {
        /// <summary>
        ///     Tuning for the underwater effect.
        /// </summary>
        /// <remarks>
        ///     The public FIELDS are authoring storage; the properties are what the feature reads, and they substitute
        ///     <see cref="Shipped"/> for any field left at its zero default. That indirection exists because a renderer
        ///     feature added to a URP asset by an automated edit (or by hand, without opening the inspector) has an empty
        ///     serialized block, which would otherwise leave fog density and distortion at zero and produce an underwater
        ///     view that silently did nothing.
        /// </remarks>
        [System.Serializable]
        public sealed class Settings
        {
            /// <summary>The values the feature uses when a field has not been authored.</summary>
            public static Settings Shipped => new()
            {
                Enabled = true,
                RenderPassEvent = RenderPassEvent.AfterRenderingPostProcessing,
                TransitionMeters = 1.2f,
                FogDensityScale = 1f,
                TintStrength = 0.75f,
                DistortionStrength = 0.004f
            };

            [Tooltip("When false the feature is skipped entirely, which is the cheapest way to disable the underwater look.")]
            public bool Enabled;

            [Tooltip("Where in the frame the effect runs. Must be after rendering for the scene colour to be available.")]
            public RenderPassEvent RenderPassEvent;

            [Tooltip("Vertical distance in metres over which the effect fades in across the waterline.")]
            [Min(0.01f)]
            public float TransitionMeters;

            [Tooltip("Multiplies the profile's own fog density for this camera.")]
            [Range(0f, 4f)]
            public float FogDensityScale;

            [Tooltip("How strongly the scene is tinted toward the water fog colour.")]
            [Range(0f, 1f)]
            public float TintStrength;

            [Tooltip("Strength of the moving distortion on the underwater lookup. Zero reads as tinted glass rather than water.")]
            [Range(0f, 0.05f)]
            public float DistortionStrength;

            public bool IsEnabled => Enabled;
            public RenderPassEvent ResolvedPassEvent => RenderPassEvent == 0 ? Shipped.RenderPassEvent : RenderPassEvent;
            public float ResolvedTransitionMeters => TransitionMeters > 0f ? TransitionMeters : Shipped.TransitionMeters;

            public float ResolvedFogDensityScale =>
                FogDensityScale > 0f ? FogDensityScale : Shipped.FogDensityScale;

            public float ResolvedTintStrength => TintStrength > 0f ? TintStrength : Shipped.TintStrength;

            public float ResolvedDistortionStrength =>
                DistortionStrength > 0f ? DistortionStrength : Shipped.DistortionStrength;
        }

        [SerializeField]
        private Settings _settings = new();

        private ZomberaUnderwaterRendererPass _pass;
        private Material _material;

        /// <summary>Blend the last frame computed: 0 above water, 1 fully submerged.</summary>
        public float LastTransition { get; private set; }

        /// <summary>True when the last evaluation found the camera below the water surface.</summary>
        public bool LastFrameWasUnderwater { get; private set; }

        public override void Create()
        {
            _pass = new ZomberaUnderwaterRendererPass(_settings.ResolvedPassEvent);
        }

        protected override void Dispose(bool disposing)
        {
            CoreUtils.Destroy(_material);
            _material = null;
        }

        /// <summary>
        ///     Queries the camera's water state for this frame and returns the blend to apply.
        /// </summary>
        /// <remarks>
        ///     Public so a test can assert the transition ramp without a rendered frame, which is the only way to check the
        ///     waterline blend in EditMode.
        /// </remarks>
        public float EvaluateCamera(Camera camera, in WaterSettings settings)
        {
            LastTransition = 0f;
            LastFrameWasUnderwater = false;
            if (camera == null)
                return 0f;

            var query = WorldWaterQueryRegistry.ResolveActive();
            if (query == null)
                return 0f;

            if (!query.TrySample(camera.transform.position, out var sample))
                return 0f;

            LastFrameWasUnderwater = sample.IsSubmerged;
            // Fully underwater once the camera is TransitionMeters below the surface; the band either side is blended.
            var band = Mathf.Max(0.01f, _settings.ResolvedTransitionMeters);
            LastTransition = Mathf.Clamp01(sample.SubmersionDepth / band);
            _ = settings;
            return LastTransition;
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            if (!_settings.IsEnabled || renderer == null || _pass == null)
                return;

            var cameraType = renderingData.cameraData.cameraType;
            if (cameraType == CameraType.Preview || cameraType == CameraType.Reflection)
                return;

            var camera = renderingData.cameraData.camera;
            var settings = ResolveUnderwaterSettings();
            if (EvaluateCamera(camera, settings) <= 0f)
            {
                // Above the waterline. Skipping the pass entirely is what keeps the effect free while the player is on
                // land, which is almost always.
                return;
            }

            EnsureMaterial(settings);
            if (_material == null)
                return;

            // The camera's distance below the surface thickens the water column ahead of it, so a camera deep underwater
            // fogs more than one that has just broken the surface. Read from the same query the transition used, so the
            // two cannot describe different water.
            var waterlineDepth = 0f;
            var query = WorldWaterQueryRegistry.ResolveActive();
            if (query != null && query.TrySample(camera.transform.position, out var cameraSample))
                waterlineDepth = Mathf.Max(0f, cameraSample.SubmersionDepth);

            _pass.renderPassEvent = _settings.ResolvedPassEvent;
            _pass.SetFields(_material, LastTransition, waterlineDepth);
            renderer.EnqueuePass(_pass);
        }

        /// <summary>
        ///     Reads the fog colour and density the water system is configured with.
        /// </summary>
        /// <remarks>
        ///     Taken from the system rather than duplicated on the feature, so the underwater look and the surface shader
        ///     cannot disagree about what the water is. The feature keeps only the knobs that are genuinely per-camera
        ///     presentation: transition width, tint strength and distortion.
        /// </remarks>
        private static WaterSettings ResolveUnderwaterSettings()
        {
            var query = WorldWaterQueryRegistry.ResolveActive();
            return query is WorldWaterSystem system ? system.Settings : WaterSettings.Default;
        }

        private void EnsureMaterial(in WaterSettings settings)
        {
            if (_material == null)
            {
                var shader = Shader.Find("Zombera/Water/Underwater");
                if (shader == null)
                {
                    Debug.LogWarning(
                        "[ZomberaUnderwater] Shader 'Zombera/Water/Underwater' was not found; the underwater effect will be " +
                        "skipped. Check that it is included in the build.");
                    return;
                }

                _material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            }

            _material.SetColor("_FogColor", settings.UnderwaterFogColor);
            _material.SetFloat("_FogDensity", Mathf.Max(0f, settings.UnderwaterFogDensity) * _settings.ResolvedFogDensityScale);
            _material.SetFloat("_TintStrength", _settings.ResolvedTintStrength);
            _material.SetFloat("_DistortionStrength", _settings.ResolvedDistortionStrength);
        }
    }
}
