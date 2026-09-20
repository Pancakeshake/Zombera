using UnityEngine;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// Owns the three runtime water materials (ocean, lake, river) and pushes the shared settings into them.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     One material per body family rather than one shared material, because the families genuinely differ: the ocean
    ///     is deep, saline and heavily waved; a lake is shallow, still and green-tinted; a river is moving, shallow and
    ///     carries directional flow. Sharing one material would mean per-renderer property blocks, which cost more per
    ///     draw than the three materials cost in total.
    ///     </para>
    ///     <para>
    ///     Materials are created at runtime with <c>HideFlags.HideAndDontSave</c> rather than being serialized assets.
    ///     They are pure outputs of the profile - every property is derived - so an asset would be a second source of
    ///     truth that could be edited and then silently overwritten on the next build.
    ///     </para>
    ///     <para>
    ///     Property ids are resolved once into <see cref="Shader.PropertyToID"/> integers. String property names allocate
    ///     on every call and these are pushed on every weather change.
    ///     </para>
    /// </remarks>
    public sealed class WaterMaterialSet
    {
        private static readonly int WavesId = Shader.PropertyToID("_Waves");
        private static readonly int WaveDirectionsId = Shader.PropertyToID("_WaveDirections");
        private static readonly int WaveCountId = Shader.PropertyToID("_WaveCount");
        private static readonly int AmplitudeScaleId = Shader.PropertyToID("_WaveAmplitudeScale");
        private static readonly int ShallowColorId = Shader.PropertyToID("_ShallowColor");
        private static readonly int DeepColorId = Shader.PropertyToID("_DeepColor");
        private static readonly int DepthFadeId = Shader.PropertyToID("_DepthFadeMeters");
        private static readonly int AbsorptionId = Shader.PropertyToID("_Absorption");
        private static readonly int RefractionId = Shader.PropertyToID("_RefractionStrength");
        private static readonly int ReflectionStrengthId = Shader.PropertyToID("_ReflectionStrength");
        private static readonly int ReflectionRoughnessId = Shader.PropertyToID("_ReflectionRoughness");
        private static readonly int FoamStrengthId = Shader.PropertyToID("_FoamStrength");
        private static readonly int FoamShoreWidthId = Shader.PropertyToID("_FoamShoreWidth");
        private static readonly int FlowStrengthId = Shader.PropertyToID("_FlowStrength");
        private static readonly int QualityId = Shader.PropertyToID("_QualityTier");

        /// <summary>
        ///     Fallback shader name when the owned shader asset cannot be found, usually because a build stripped it.
        /// </summary>
        private const string WaterShaderName = "Zombera/Water/URP Water";
        private const string OceanShaderName = "Zombera/Water/URP Ocean";
        private const string FallbackShaderName = "Universal Render Pipeline/Lit";

        public Material OceanMaterial { get; private set; }
        public Material LakeMaterial { get; private set; }
        public Material RiverMaterial { get; private set; }

        /// <summary>True when every material resolved to the owned shader rather than to the fallback.</summary>
        public bool UsesOwnedShader { get; private set; }

        public WaterMaterialSet()
        {
            var shader = Shader.Find(WaterShaderName) ?? Shader.Find(OceanShaderName);
            UsesOwnedShader = shader != null && shader.name != FallbackShaderName;
            if (shader == null)
            {
                shader = Shader.Find(FallbackShaderName);
                Debug.LogWarning(
                    $"[WorldWater] Shader '{WaterShaderName}' was not found; water will render with " +
                    $"'{FallbackShaderName}' and none of its own features. Check that the shader is included in the build.",
                    null);
            }

            if (shader == null)
                return;

            OceanMaterial = Create(shader, "ZomberaOceanRuntime");
            LakeMaterial = Create(shader, "ZomberaLakeRuntime");
            RiverMaterial = Create(shader, "ZomberaRiverRuntime");
        }

        private static Material Create(Shader shader, string name) =>
            new(shader) { name = name, hideFlags = HideFlags.HideAndDontSave };

        /// <summary>
        ///     Pushes a settings snapshot into all three materials.
        /// </summary>
        /// <remarks>
        ///     Called on every profile bind and every weather change, so it is deliberately a flat sequence of sets with no
        ///     allocation. The per-family differences are applied afterwards by <see cref="ApplyFamilyTuning"/>, which is
        ///     what stops a lake from inheriting the ocean's depth and wave character.
        /// </remarks>
        public void Apply(in WaterSettings settings, in WaterWaveSettings oceanWaves, in WaterWaveSettings lakeWaves)
        {
            ApplyCommon(OceanMaterial, settings, oceanWaves);
            ApplyCommon(LakeMaterial, settings, lakeWaves);
            // A river has no wind-driven swell: it carries directional flow instead, so its amplitude is damped heavily
            // and its flow strength raised.
            ApplyCommon(RiverMaterial, settings, lakeWaves);
            ApplyFamilyTuning(settings);
        }

        private static void ApplyCommon(Material material, in WaterSettings settings, in WaterWaveSettings waves)
        {
            if (material == null)
                return;

            var parameters = waves.Parameters;
            // One vector per wave slot, uploaded as an array. The slots beyond the active count are zeroed rather than
            // omitted so the shader's loop bound is a uniform it reads, not a compile-time constant it must branch on.
            for (var i = 0; i < WaterWaveParameters.MaxWaves; i++)
            {
                var wave = parameters.GetWave(i);
                WaveVectors[i] = ToVector(wave);
                WaveDirections[i] = ToDirection(wave);
            }

            material.SetVectorArray(WavesId, WaveVectors);
            material.SetVectorArray(WaveDirectionsId, WaveDirections);
            material.SetInt(WaveCountId, parameters.ActiveWaveCount);
            material.SetFloat(AmplitudeScaleId, parameters.AmplitudeScale);
            material.SetColor(ShallowColorId, settings.ShallowColor);
            material.SetColor(DeepColorId, settings.DeepColor);
            material.SetFloat(DepthFadeId, Mathf.Max(0.1f, settings.DepthTintFadeMeters));
            material.SetColor(AbsorptionId, settings.Absorption);
            material.SetFloat(RefractionId, settings.RefractionStrengthMeters);
            material.SetFloat(ReflectionStrengthId, settings.ReflectionStrength);
            material.SetFloat(ReflectionRoughnessId, settings.ReflectionRoughness);
            material.SetFloat(FoamStrengthId, settings.FoamEnabled ? settings.FoamStrength : 0f);
            material.SetFloat(FoamShoreWidthId, Mathf.Max(0f, settings.FoamShoreWidthMeters));
            material.SetFloat(QualityId, (float)settings.Quality);
        }

        /// <summary>
        ///     Reused upload buffers. Static fields rather than locals so a weather change does not allocate, and rewritten
        ///     in full each time so a previous call's slots cannot survive into a shorter wave set.
        /// </summary>
        private static readonly Vector4[] WaveVectors = new Vector4[WaterWaveParameters.MaxWaves];
        private static readonly Vector4[] WaveDirections = new Vector4[WaterWaveParameters.MaxWaves];

        /// <summary>
        ///     Applies the differences between the three water families.
        /// </summary>
        /// <remarks>
        ///     Done as a second pass so the family-independent settings stay in one place and cannot drift between the
        ///     three materials, while the family-specific character is stated once, in one spot, where a reader comparing
        ///     a lake to the sea can see exactly what differs.
        /// </remarks>
        private void ApplyFamilyTuning(in WaterSettings settings)
        {
            // The sea is deep and saline: maximum depth fade, a strong reflection, and the profile's own foam.
            if (OceanMaterial != null)
            {
                OceanMaterial.SetFloat(FlowStrengthId, 0f);
                OceanMaterial.SetFloat(DepthFadeId, Mathf.Max(0.1f, settings.DepthTintFadeMeters));
            }

            // A lake is shallower and stiller, so its depth fade is compressed and its flow is zero.
            if (LakeMaterial != null)
            {
                LakeMaterial.SetFloat(FlowStrengthId, 0f);
                LakeMaterial.SetFloat(DepthFadeId, Mathf.Max(0.1f, settings.DepthTintFadeMeters * 0.55f));
                LakeMaterial.SetFloat(ReflectionStrengthId, settings.ReflectionStrength * 0.8f);
            }

            // A river moves: flow drives the surface detail, and its depth fade is short because it is shallow.
            if (RiverMaterial != null)
            {
                RiverMaterial.SetFloat(FlowStrengthId, 1f);
                RiverMaterial.SetFloat(DepthFadeId, Mathf.Max(0.1f, settings.DepthTintFadeMeters * 0.25f));
                RiverMaterial.SetFloat(ReflectionStrengthId, settings.ReflectionStrength * 0.6f);
                RiverMaterial.SetFloat(AmplitudeScaleId, settings.ResolveLakeWaves().Parameters.AmplitudeScale * 0.35f);
            }
        }

        /// <summary>
        ///     Packs one wave into a vector for the shader's wave array.
        /// </summary>
        /// <remarks>
        ///     x = wavenumber, y = angular frequency, z = amplitude in metres, w = steepness. The DIRECTION travels in a parallel
        ///     vector array because a float4 is already full. Sending the wavenumber and the steepness rather than letting
        ///     the shader derive them keeps a single arithmetic path for the phase and the normal, which is what makes the
        ///     CPU/GPU parity test exact instead of approximate.
        /// </remarks>
        private static Vector4 ToVector(in WaterWave wave)
        {
            if (wave.IsZero)
                return Vector4.zero;
            return new Vector4(
                wave.WaveNumber,
                wave.AngularFrequency,
                wave.Amplitude,
                wave.Steepness);
        }

        private static Vector4 ToDirection(in WaterWave wave) =>
            wave.IsZero ? Vector4.zero : new Vector4(wave.Direction.x, wave.Direction.y, 0f, 0f);

        /// <summary>
        ///     Destroys the runtime materials. Safe to call twice.
        /// </summary>
        public void Dispose()
        {
            Destroy(OceanMaterial);
            Destroy(LakeMaterial);
            Destroy(RiverMaterial);
            OceanMaterial = null;
            LakeMaterial = null;
            RiverMaterial = null;
        }

        private static void Destroy(Material material)
        {
            if (material == null)
                return;
            if (Application.isPlaying)
                Object.Destroy(material);
            else
                Object.DestroyImmediate(material);
        }
    }
}
