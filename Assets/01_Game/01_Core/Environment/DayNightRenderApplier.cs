#region

using UnityEngine;
using UnityEngine.Rendering;

#endregion

namespace Zombera.Environment
{
    internal struct DayNightRenderContext
    {
        public Light Sun;
        public Gradient SunColor;
        public AnimationCurve SunIntensity;
        public Gradient AmbientSkyColor;
        public Gradient AmbientEquatorColor;
        public Gradient AmbientGroundColor;
        public Gradient FogColor;
        public AnimationCurve FogDensity;
        public Material SkyboxMaterial;
        public AnimationCurve SkyboxAtmosphere;
        public AnimationCurve SkyboxExposure;
        public int AtmosphereThicknessShaderId;
        public int ExposureShaderId;
    }

    internal static class DayNightRenderApplier
    {
        private static Material _runtimeSkybox;
        private static Material _sourceSkybox;

        public static void Apply(in DayNightRenderContext context, float normalizedTime, bool forceGi)
        {
            RotateSun(context.Sun, normalizedTime);

            if (context.Sun != null)
            {
                context.Sun.color = EvaluateGradient(context.SunColor, normalizedTime, Color.white);
                context.Sun.intensity = EvaluateCurve(context.SunIntensity, normalizedTime, 1f);
            }

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = EvaluateGradient(context.AmbientSkyColor, normalizedTime, RenderSettings.ambientSkyColor);
            RenderSettings.ambientEquatorColor = EvaluateGradient(context.AmbientEquatorColor, normalizedTime,
                RenderSettings.ambientEquatorColor);
            RenderSettings.ambientGroundColor = EvaluateGradient(context.AmbientGroundColor, normalizedTime,
                RenderSettings.ambientGroundColor);

            if (RenderSettings.fog)
            {
                RenderSettings.fogColor = EvaluateGradient(context.FogColor, normalizedTime, RenderSettings.fogColor);
                RenderSettings.fogDensity = EvaluateCurve(context.FogDensity, normalizedTime, RenderSettings.fogDensity);
            }

            var skybox = ResolveRuntimeSkybox(context.SkyboxMaterial);
            if (skybox != null)
            {
                ApplySkyboxFloat(skybox, context.AtmosphereThicknessShaderId, context.SkyboxAtmosphere, normalizedTime);
                ApplySkyboxFloat(skybox, context.ExposureShaderId, context.SkyboxExposure, normalizedTime);
            }

            if (forceGi) DynamicGI.UpdateEnvironment();
        }

        /// <summary>
        ///     Destroys the runtime skybox instance. The controller calls this from OnDestroy so the clone never
        ///     outlives its owner.
        /// </summary>
        public static void ReleaseRuntimeSkybox()
        {
            if (_runtimeSkybox == null)
            {
                _sourceSkybox = null;
                return;
            }

            if (RenderSettings.skybox == _runtimeSkybox)
                RenderSettings.skybox = _sourceSkybox;

            DestroyMaterial(_runtimeSkybox);
            _runtimeSkybox = null;
            _sourceSkybox = null;
        }

        /// <summary>
        ///     Returns a per-run clone of the serialized skybox material. The shared asset is never written: the
        ///     scene reference is swapped only when it currently points at that exact shared material.
        /// </summary>
        private static Material ResolveRuntimeSkybox(Material shared)
        {
            if (shared == null) return null;
            if (_runtimeSkybox != null && _sourceSkybox == shared) return _runtimeSkybox;

            ReleaseRuntimeSkybox();

            _sourceSkybox = shared;
            _runtimeSkybox = new Material(shared)
            {
                name = shared.name + " (Runtime)"
            };

            if (RenderSettings.skybox == shared)
                RenderSettings.skybox = _runtimeSkybox;

            return _runtimeSkybox;
        }

        private static void ApplySkyboxFloat(Material material, int propertyId, AnimationCurve curve, float normalizedTime)
        {
            if (!material.HasProperty(propertyId)) return;

            var value = EvaluateCurve(curve, normalizedTime, material.GetFloat(propertyId));
            material.SetFloat(propertyId, value);
        }

        private static void DestroyMaterial(Material material)
        {
            if (Application.isPlaying)
                UnityEngine.Object.Destroy(material);
            else
                UnityEngine.Object.DestroyImmediate(material);
        }

        private static void RotateSun(Light sun, float normalizedTime)
        {
            if (sun == null) return;

            var xAngle = normalizedTime * 360f - 90f;
            sun.transform.rotation = Quaternion.Euler(xAngle, -30f, 0f);
        }

        private static Color EvaluateGradient(Gradient gradient, float t, Color fallback)
        {
            return gradient == null ? fallback : gradient.Evaluate(t);
        }

        private static float EvaluateCurve(AnimationCurve curve, float t, float fallback)
        {
            return curve == null ? fallback : curve.Evaluate(t);
        }
    }
}
