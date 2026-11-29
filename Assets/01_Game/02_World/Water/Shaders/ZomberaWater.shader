Shader "Zombera/Water/URP Water"
{
    Properties
    {
        [Header(Shading)]
        _ShallowColor("Shallow Scatter Color", Color) = (0.16, 0.85, 0.70, 0.80)
        _DeepColor("Deep Scatter Color", Color) = (0.01, 0.13, 0.30, 0.96)
        _DepthFadeMeters("Depth Fade (m)", Range(0.1, 200)) = 45
        _Absorption("Absorption", Color) = (0.70, 0.22, 0.18, 0)

        [Header(Surface)]
        _Smoothness("Smoothness", Range(0, 1)) = 0.92
        _NormalStrength("Normal Detail Strength", Range(0, 2)) = 0.6
        _NormalScale("Normal Detail Scale", Range(0.01, 4)) = 0.25

        [Header(Reflection)]
        _ReflectionStrength("Reflection Strength", Range(0, 1)) = 0.32
        _ReflectionRoughness("Reflection Roughness", Range(0, 1)) = 0.08
        // Extra roughness at full rain (_ZomberaRain01 = 1): drop splashes dull the mirror.
        _RainRoughness("Rain Roughness", Range(0, 1)) = 0.35
        _FresnelPower("Fresnel Power", Range(0.5, 8)) = 5

        [Header(Refraction)]
        _RefractionStrength("Refraction Strength (m)", Range(0, 4)) = 0.35

        [Header(Foam)]
        _FoamStrength("Foam Strength", Range(0, 2)) = 0.35
        _FoamShoreWidth("Foam Shore Width (m)", Range(0, 200)) = 20
        _FoamColor("Foam Color", Color) = (0.92, 0.96, 0.98, 1)

        [Header(Flow)]
        _FlowStrength("Flow Strength", Range(0, 1)) = 0
        _FlowScale("Flow Scale", Range(0.01, 4)) = 0.5

        [Header(Quality)]
        _QualityTier("Quality Tier", Range(0, 2)) = 1

        [Header(Waves)]
        _WaveAmplitudeScale("Wave Amplitude Scale", Range(0, 3)) = 1
        _Steepness("Wave Steepness", Range(0, 1)) = 0.6
        _WaveDetailScale("Wave Detail Scale", Range(0.01, 2)) = 0.15

        [Header(Underwater)]
        _UnderwaterFogColor("Underwater Fog Color", Color) = (0.03, 0.16, 0.22, 1)
        _UnderwaterFogDensity("Underwater Fog Density", Range(0, 1)) = 0.055
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "WaterForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            // Water is a surface, not a volume: it writes depth so geometry behind it is occluded, but it must still be
            // drawn after opaque geometry so it can read the scene depth behind it for refraction and absorption.
            ZWrite On
            ZTest LEqual
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex WaterVertex
            #pragma fragment WaterFragment
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            // The scene colour must be in the camera's opaque texture for refraction and for the absorption tint of what
            // shows through the water. Both must be enabled on the URP asset, which is why the underwater renderer
            // feature exists alongside this shader rather than the shader demanding the settings silently.
            #pragma require mrt4

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"
            #include "ZomberaWaterWaves.hlsl"
            #include "ZomberaWaterRipples.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _ShallowColor;
                float4 _DeepColor;
                float _DepthFadeMeters;
                float4 _Absorption;
                float _Smoothness;
                float _NormalStrength;
                float _NormalScale;
                float _ReflectionStrength;
                float _ReflectionRoughness;
                float _RainRoughness;
                float _FresnelPower;
                float _RefractionStrength;
                float _FoamStrength;
                float _FoamShoreWidth;
                float4 _FoamColor;
                float _FlowStrength;
                float _FlowScale;
                float _QualityTier;
                float _WaveAmplitudeScale;
                float _Steepness;
                float _WaveDetailScale;
                float4 _UnderwaterFogColor;
                float _UnderwaterFogDensity;
            CBUFFER_END

            // One float4 per wave slot: x wavenumber, y angular frequency, z scaled amplitude, w steepness. The
            // direction travels in the parallel _WaveDirections array. Uploaded by WaterMaterialSet.ApplyCommon and
            // consumed by ZomberaWaterWaves.hlsl.
            float4 _Waves[ZOMBERA_WATER_MAX_WAVES];
            float4 _WaveDirections[ZOMBERA_WATER_MAX_WAVES];
            int _WaveCount;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float2 uv : TEXCOORD1;
                float fogCoord : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings WaterVertex(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                VertexPositionInputs positions = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = positions.positionCS;
                output.positionWS = positions.positionWS;
                output.uv = input.uv;
                output.fogCoord = ComputeFogFactor(positions.positionCS.z);
                return output;
            }

            // Cheap value noise, used for surface detail and foam breakup. A texture would be a second asset to ship and
            // a sample to pay for; at the scale water detail reads at, a hash is indistinguishable and free.
            float ZomberaHash(float2 p)
            {
                return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
            }

            float ZomberaNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                float a = ZomberaHash(i);
                float b = ZomberaHash(i + float2(1.0, 0.0));
                float c = ZomberaHash(i + float2(0.0, 1.0));
                float d = ZomberaHash(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            // Number of detail octaves by quality tier: Low keeps one, Medium two, High three.
            int ZomberaDetailOctaves()
            {
                int tier = (int)round(_QualityTier);
                return tier <= 0 ? 1 : (tier >= 2 ? 3 : 2);
            }

            float ZomberaDetailNormalHeight(float2 worldXZ, float time)
            {
                int octaves = ZomberaDetailOctaves();
                float total = 0.0;
                float amplitude = 1.0;
                float frequency = _NormalScale;
                float normalization = 0.0;
                for (int i = 0; i < 3; i++)
                {
                    if (i >= octaves)
                        break;
                    total += ZomberaNoise(worldXZ * frequency + float2(time * 0.06, time * -0.04) * frequency * 8.0)
                             * amplitude;
                    normalization += amplitude;
                    amplitude *= 0.5;
                    frequency *= 2.1;
                }

                return normalization > 0.0 ? total / normalization : 0.0;
            }

            // Combined wave normal plus detail. The wave part comes from the SHARED include so it cannot disagree with a
            // query, and the detail octaves are a purely visual addition that a query does not model.
            float3 ZomberaSurfaceNormal(float2 worldXZ, float time)
            {
                float3 waveNormal = ZomberaWaterWaveNormal(worldXZ, time, _WaveDirections, _Waves, _WaveCount, _WaveAmplitudeScale);

                float2 detailOffset = float2(_WaveDetailScale, 0.0) * _NormalStrength;
                float2 sampleXZ = worldXZ + detailOffset;
                float h = ZomberaDetailNormalHeight(sampleXZ, time);
                float hx = ZomberaDetailNormalHeight(sampleXZ + float2(1.0, 0.0), time);
                float hz = ZomberaDetailNormalHeight(sampleXZ + float2(0.0, 1.0), time);

                float3 detailNormal = normalize(float3(-(hx - h), 1.0, -(hz - h)));
                return normalize(waveNormal + detailNormal - float3(0.0, 1.0, 0.0));
            }

            half4 WaterFragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float3 cameraWS = GetCameraPositionWS();
                float2 worldXZ = input.positionWS.xz;
                float time = _Time.y;

                // Reconstruct the water surface at the displaced position so the shading follows the wave, not the flat
                // plane the mesh was built on.
                float waveHeight = ZomberaWaterWaveHeightAll(worldXZ, time, _WaveDirections, _Waves, _WaveCount, _WaveAmplitudeScale);
                float3 surfaceWS = float3(input.positionWS.x, input.positionWS.y + waveHeight, input.positionWS.z);
                float3 normalWS = ZomberaSurfaceNormal(worldXZ, time);

                float3 viewWS = normalize(cameraWS - surfaceWS);
                float viewDistance = distance(cameraWS, surfaceWS);

                // ---- Scene depth, absorption and refraction -----------------------------------------------------
                // Screen-space depth read of what is BEHIND the water, which is what the refraction offset displaces
                // and what the absorption tint is measured against. At the Low tier the offset is skipped entirely,
                // because the depth read is the expensive part of this pass.
                int tier = (int)round(_QualityTier);
                // The tier gate is inside the ripple entry point's caller rather than in the shader variant, so the
                // low tier keeps its exact previous arithmetic and no material property or SRP-batcher field changes.
                if (tier >= 1) normalWS = ZomberaApplyRipples(normalWS, worldXZ, viewDistance, time);
                float sceneDepth = SampleSceneDepth(input.positionCS.xy / _ScreenParams.xy);
                float sceneEyeDepth = LinearEyeDepth(sceneDepth, _ZBufferParams);
                float waterEyeDepth = LinearEyeDepth(input.positionCS.z, _ZBufferParams);
                float waterColumnDepth = max(sceneEyeDepth - waterEyeDepth, 0.0);

                float2 refractionOffset = 0.0;
                if (tier >= 1 && _RefractionStrength > 0.001)
                {
                    refractionOffset = normalWS.xz * (_RefractionStrength / max(viewDistance, 1.0));
                }

                float2 refractedUV = saturate(input.positionCS.xy / _ScreenParams.xy + refractionOffset);
                // At the Low tier refraction is skipped wholesale, because both the depth read and the scene-colour copy
                // are the expensive part of this pass and the tier exists to turn them off.
                float3 sceneColor = tier >= 1 ? SampleSceneColor(refractedUV).rgb : _ShallowColor.rgb;

                // ---- Base water colour ---------------------------------------------------------------------------
                // SINGLE-SCATTERING BODY COLOUR, so the sea has a colour of its own.
                //
                // The previous model MULTIPLIED the bed by the tint and then by Beer-Lambert absorption:
                //     transmitted = sceneColor * lerp(shallow, deep, depthT) * exp(-absorption * depth)
                // Three multiplies can only ever remove light, and at real ocean depths the last one wins:
                // exp(-0.32 * 50) is 1e-7 in red, so the water body went to BLACK and the only thing left on screen
                // was the sky reflection. That is why deep water read as flat grey - it was a mirror, not water, and
                // no amount of editing the tint could fix it, because a multiplier cannot add the missing colour.
                //
                // The standard single-scattering form keeps both terms and lets depth choose between them:
                //     L = L_bed * T + L_scatter * (1 - T),   T = exp(-absorption * depth)
                // Shallow water is mostly the bed (T -> 1); deep water is entirely the water's own scattered colour
                // (T -> 0), which is exactly where a sea gets its saturated blue-green from.
                float depthT = saturate(waterColumnDepth / max(_DepthFadeMeters, 0.001));
                float3 scatterColor = lerp(_ShallowColor.rgb, _DeepColor.rgb, depthT);

                float3 transmission = exp(-_Absorption.rgb * waterColumnDepth);
                float3 transmitted = sceneColor * transmission + scatterColor * (1.0 - transmission);

                // ---- Reflection ----------------------------------------------------------------------------------
                Light mainLight = GetMainLight();
                float3 reflectedWS = reflect(-viewWS, normalWS);
                // A rough sky lookup: the reflection is desaturated toward the sky colour rather than being a mirror,
                // which is what keeps the surface from reading as chrome.
                float3 skyColor = lerp(half3(0.55, 0.70, 0.88), mainLight.color, 0.35) *
                                  max(mainLight.distanceAttenuation, 0.6);
                float reflectionMix = lerp(1.0, 0.35, saturate(_ReflectionRoughness + saturate(_ZomberaRain01) * _RainRoughness));
                float3 reflection = lerp(skyColor, skyColor * 1.2, saturate(reflectedWS.y)) * reflectionMix;

                float fresnel = pow(1.0 - saturate(dot(normalWS, viewWS)), _FresnelPower);
                float reflectionAmount = saturate(fresnel * _ReflectionStrength);

                float3 color = lerp(transmitted, reflection, reflectionAmount);

                // ---- Diffuse shading of the surface --------------------------------------------------------------
                float3 lightDir = normalize(mainLight.direction);
                float diffuse = saturate(dot(normalWS, lightDir)) * 0.5 + 0.5;
                color *= lerp(0.75, 1.15, diffuse * mainLight.distanceAttenuation);

                // ---- Foam ----------------------------------------------------------------------------------------
                // Intersection foam where the water meets geometry: the water column collapses to nearly nothing, which is
                // exactly the shoreline (and a hull, and a pier leg) without needing a separate mask.
                float shoreline = 1.0 - saturate(waterColumnDepth / max(_FoamShoreWidth, 0.001));
                float foam = saturate(shoreline * shoreline);
                // Break the foam edge up so it does not read as a drawn band.
                foam *= saturate(ZomberaDetailNormalHeight(worldXZ * 2.0, time) * 1.6 + 0.35);
                // Wave-crest foam: the tops of steep crests.
                foam = max(foam, saturate((waveHeight / max(_WaveAmplitudeScale, 0.001)) * 0.35 + 0.15) *
                                 saturate(_Steepness - 0.4) * 2.0);
                foam = saturate(foam * _FoamStrength);
                color = lerp(color, _FoamColor.rgb, foam);

                // ---- Flow ----------------------------------------------------------------------------------------
                // A river darkens and carries directional streaks along its flow; the mesh's UV.x runs downstream.
                if (_FlowStrength > 0.001)
                {
                    float streaks = ZomberaNoise(float2(input.uv.x * 12.0 - time * 1.4, input.uv.y * 3.0));
                    color *= lerp(1.0, 0.85 + streaks * 0.3, _FlowStrength);
                }

                // ---- Output --------------------------------------------------------------------------------------
                float alpha = lerp(_ShallowColor.a, _DeepColor.a, depthT);
                // Foam is opaque; everything else keeps the profile's transparency.
                alpha = saturate(max(alpha, foam));
                color = MixFog(color, input.fogCoord);
                return half4(color, alpha);
            }
            ENDHLSL
        }

        // Depth-only pass, so the water can be rendered into a depth prepass and so the underwater pass can find the
        // surface from below.
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DepthVertex
            #pragma fragment DepthFragment

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct DepthAttributes
            {
                float4 positionOS : POSITION;
            };

            struct DepthVaryings
            {
                float4 positionCS : SV_POSITION;
            };

            DepthVaryings DepthVertex(DepthAttributes input)
            {
                DepthVaryings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return output;
            }

            half4 DepthFragment(DepthVaryings input) : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }
    }

    FallBack "Universal Render Pipeline/Unlit"
}
