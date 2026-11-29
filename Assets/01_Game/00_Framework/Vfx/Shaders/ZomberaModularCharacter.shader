// Zombera Modular Character URP Lit Shader
//
// Features (all driven via MaterialPropertyBlock — zero per-character material cloning):
//   - _BodyHideMask    : 24-bit integer bitmask sampling point-filtered _BodyZoneMap (UV0) to clip
//                        skin cleanly beneath clothing with zero mesh rebuilds.
//   - _SeveredZoneMask : 5-bit integer bitmask evaluated in the VERTEX shader against UV1.x
//                        (SeverZone / 255) so garments clip sleeves/trouser legs cleanly at
//                        dismemberment joints with zero cross-zone interpolation artifacts and
//                        automatic blood-soaked cut edges via UV1.y.
//   - _SkinTint, _BloodAmount, _InfectedProgress, _Wetness : per-character appearance & zombie rot.
Shader "Zombera/ModularCharacter"
{
    Properties
    {
        [MainTexture] _BaseMap("Base Map", 2D) = "white" {}
        [MainColor]   _BaseColor("Base Color / Tint", Color) = (1, 1, 1, 1)
        _BumpMap("Normal Map", 2D) = "bump" {}
        _BumpScale("Normal Scale", Range(0, 2)) = 1.0
        _MetallicGlossMap("Metallic (R) Smoothness (A)", 2D) = "black" {}
        _Metallic("Metallic", Range(0, 1)) = 0.0
        _Smoothness("Smoothness", Range(0, 1)) = 0.35

        [Header(Modular Body Hide and Dismemberment)]
        [NoScaleOffset] _BodyZoneMap("Body Zone Mask (Point, R=ZoneID/255)", 2D) = "black" {}
        _UseBodyHide("Enable Body Hide Mask", Range(0, 1)) = 0
        _BodyHideMask("Body Hide Bitmask", Float) = 0
        _SeveredZoneMask("Severed Zone Bitmask", Float) = 0

        [Header(Gore Blood and Infection)]
        _BloodColor("Blood Color", Color) = (0.34, 0.02, 0.02, 1)
        _BloodAmount("Blood Amount", Range(0, 1)) = 0
        _SeverEdgeBlood("Sever Cut Edge Blood", Range(0, 1)) = 0.85
        _InfectedProgress("Infected Rot Progress", Range(0, 1)) = 0
        _InfectedTint("Infected Tint", Color) = (0.46, 0.50, 0.42, 1)
        _VeinColor("Infected Vein Color", Color) = (0.20, 0.08, 0.14, 1)
        _Wetness("Wetness", Range(0, 1)) = 0

        [Header(Alpha Clip for Hair and Beards)]
        _AlphaClip("Enable Alpha Clip", Range(0, 1)) = 0
        _Cutoff("Alpha Cutoff", Range(0, 1)) = 0.25

        [Enum(Off, 0, Front, 1, Back, 2)] _Cull("Cull Mode", Float) = 2
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
        }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4  _BaseColor;
            half4  _BloodColor;
            half4  _InfectedTint;
            half4  _VeinColor;
            half   _BumpScale;
            half   _Metallic;
            half   _Smoothness;
            float  _UseBodyHide;
            float  _BodyHideMask;
            float  _SeveredZoneMask;
            half   _BloodAmount;
            half   _SeverEdgeBlood;
            half   _InfectedProgress;
            half   _Wetness;
            float  _AlphaClip;
            half   _Cutoff;
        CBUFFER_END

        TEXTURE2D(_BaseMap);          SAMPLER(sampler_BaseMap);
        TEXTURE2D(_BumpMap);          SAMPLER(sampler_BumpMap);
        TEXTURE2D(_MetallicGlossMap); SAMPLER(sampler_MetallicGlossMap);
        TEXTURE2D(_BodyZoneMap);      SAMPLER(sampler_BodyZoneMap);

        // Evaluated in the vertex shader so triangles straddling an intact and severed bone never
        // interpolate into an unrelated zone index.
        float ComputeVertexSeverFlag(float uv1x)
        {
            uint severZone = (uint)round(uv1x * 255.0);
            uint severMask = (uint)round(max(0.0, _SeveredZoneMask));
            if (severZone == 0u) return 0.0;
            return ((severMask & (1u << (severZone - 1u))) != 0u) ? 1.0 : 0.0;
        }

        // Evaluated in the vertex shader against UV2.x (UVHide) — immune to overlapping UV0 sheets!
        float ComputeVertexHideFlag(float uv2x)
        {
            if (_UseBodyHide <= 0.5) return 0.0;
            uint hideMask = (uint)round(max(0.0, _BodyHideMask));
            if (hideMask == 0u) return 0.0;
            uint zoneIdx = (uint)round(uv2x * 255.0);
            if (zoneIdx == 0u) return 0.0;
            return ((hideMask & (1u << (zoneIdx - 1u))) != 0u) ? 1.0 : 0.0;
        }

        void ClipModularFragments(float severFlag, float hideFlag)
        {
            // Tight 0.12 sever threshold prevents coarse garment triangles from dangling below cut seams.
            if (severFlag > 0.12 || hideFlag > 0.5)
                discard;
        }

        float Hash21(float2 p)
        {
            p = frac(p * float2(123.34, 456.21));
            p += dot(p, p + 45.32);
            return frac(p.x * p.y);
        }

        float ValueNoise2D(float2 p)
        {
            float2 i = floor(p);
            float2 f = frac(p);
            float2 u = f * f * (3.0 - 2.0 * f);
            float a = Hash21(i);
            float b = Hash21(i + float2(1.0, 0.0));
            float c = Hash21(i + float2(0.0, 1.0));
            float d = Hash21(i + float2(1.0, 1.0));
            return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
        }
        ENDHLSL

        // ── Forward Lit Pass ───────────────────────────────────────────────────────
        Pass
        {
            Name "UniversalForward"
            Tags { "LightMode" = "UniversalForward" }

            Cull [_Cull]
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex ForwardVert
            #pragma fragment ForwardFrag
            #pragma target 3.0

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv0        : TEXCOORD0;
                float2 uv1        : TEXCOORD1;
                float2 uv2        : TEXCOORD2;
            };

            struct Varyings
            {
                float4 positionCS  : SV_POSITION;
                float3 positionWS  : TEXCOORD0;
                float3 normalWS    : TEXCOORD1;
                float4 tangentWS   : TEXCOORD2;
                float2 uv0         : TEXCOORD3;
                float3 severData   : TEXCOORD4; // x = severFlag, y = cutEdgeDist, z = hideFlag
                float  fogFactor   : TEXCOORD5;
            };

            Varyings ForwardVert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(IN.normalOS, IN.tangentOS);

                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS = normInputs.normalWS;
                OUT.tangentWS = float4(normInputs.tangentWS, IN.tangentOS.w);
                OUT.uv0 = TRANSFORM_TEX(IN.uv0, _BaseMap);
                OUT.severData = float3(
                    ComputeVertexSeverFlag(IN.uv1.x),
                    IN.uv1.y,
                    ComputeVertexHideFlag(IN.uv2.x));
                OUT.fogFactor = ComputeFogFactor(posInputs.positionCS.z);
                return OUT;
            }

            half4 ForwardFrag(Varyings IN) : SV_Target
            {
                ClipModularFragments(IN.severData.x, IN.severData.z);

                half4 baseSample = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv0);
                if (_AlphaClip > 0.5 && baseSample.a < _Cutoff)
                    discard;
                half3 albedo = baseSample.rgb * _BaseColor.rgb;

                half4 metSample = SAMPLE_TEXTURE2D(_MetallicGlossMap, sampler_MetallicGlossMap, IN.uv0);
                half metallic = saturate(max(_Metallic, metSample.r));
                half smoothness = saturate(_Smoothness + metSample.a * 0.25h);

                // Unpack tangent-space normal
                half3 normalTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, IN.uv0), _BumpScale);
                float3 bitangentWS = cross(IN.normalWS, IN.tangentWS.xyz) * IN.tangentWS.w;
                float3 normalWS = normalize(
                    normalTS.x * IN.tangentWS.xyz +
                    normalTS.y * bitangentWS +
                    normalTS.z * IN.normalWS);

                // Progressive infection / zombie rot tint & procedural veins
                if (_InfectedProgress > 0.001h)
                {
                    float n1 = ValueNoise2D(IN.uv0 * 14.0);
                    float n2 = ValueNoise2D(IN.uv0 * 32.0 + 3.7);
                    float vein = saturate(1.0 - abs(n1 * 2.0 - 1.0) * 6.5) * n2;
                    half luma = dot(albedo, half3(0.299h, 0.587h, 0.114h));
                    half3 desaturated = lerp(albedo, luma.xxx * _InfectedTint.rgb * 1.4h, _InfectedProgress * 0.75h);
                    albedo = lerp(desaturated, _VeinColor.rgb, saturate(vein * _InfectedProgress * 0.75h));
                }

                // Combat blood splatter + automatic blood-soaked rim at severed clothing seams
                float seamRim = saturate((IN.severData.x - 0.02) / 0.10) * _SeverEdgeBlood;
                float bloodNoise = ValueNoise2D(IN.uv0 * 18.0 + 1.3);
                float bodyBlood = saturate((_BloodAmount * 1.35 - bloodNoise * 0.55));
                half totalBlood = (half)saturate(max(seamRim, bodyBlood * _BloodAmount));

                albedo = lerp(albedo, _BloodColor.rgb, totalBlood * 0.88h);
                smoothness = saturate(max(smoothness, max(totalBlood * 0.82h, _Wetness * 0.85h)));

                InputData inputData = (InputData)0;
                inputData.positionWS = IN.positionWS;
                inputData.normalWS = normalWS;
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(IN.positionWS);
                inputData.shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                inputData.fogCoord = IN.fogFactor;
                inputData.bakedGI = SampleSH(normalWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.positionCS);

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = albedo;
                surfaceData.metallic = metallic;
                surfaceData.smoothness = smoothness;
                surfaceData.normalTS = normalTS;
                surfaceData.occlusion = 1.0h;
                surfaceData.alpha = 1.0h;

                half4 color = UniversalFragmentPBR(inputData, surfaceData);
                color.rgb = MixFog(color.rgb, inputData.fogCoord);
                return color;
            }
            ENDHLSL
        }

        // ── Shadow Caster Pass (respects hide & sever clips!) ──────────────────────
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv0        : TEXCOORD0;
                float2 uv1        : TEXCOORD1;
                float2 uv2        : TEXCOORD2;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 clipFlags  : TEXCOORD0;
                float2 uv0        : TEXCOORD1;
            };

            Varyings ShadowVert(Attributes IN)
            {
                Varyings OUT;
                float3 positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(IN.normalOS);
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, _LightDirection));
                #if UNITY_REVERSED_Z
                    positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                OUT.positionCS = positionCS;
                OUT.clipFlags = float2(ComputeVertexSeverFlag(IN.uv1.x), ComputeVertexHideFlag(IN.uv2.x));
                OUT.uv0 = TRANSFORM_TEX(IN.uv0, _BaseMap);
                return OUT;
            }

            half4 ShadowFrag(Varyings IN) : SV_Target
            {
                ClipModularFragments(IN.clipFlags.x, IN.clipFlags.y);
                if (_AlphaClip > 0.5 && SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv0).a < _Cutoff)
                    discard;
                return 0;
            }
            ENDHLSL
        }

        // ── Depth Only Pass (respects hide & sever clips!) ─────────────────────────
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #pragma target 3.0

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv0        : TEXCOORD0;
                float2 uv1        : TEXCOORD1;
                float2 uv2        : TEXCOORD2;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 clipFlags  : TEXCOORD0;
                float2 uv0        : TEXCOORD1;
            };

            Varyings DepthVert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.clipFlags = float2(ComputeVertexSeverFlag(IN.uv1.x), ComputeVertexHideFlag(IN.uv2.x));
                OUT.uv0 = TRANSFORM_TEX(IN.uv0, _BaseMap);
                return OUT;
            }

            half4 DepthFrag(Varyings IN) : SV_Target
            {
                ClipModularFragments(IN.clipFlags.x, IN.clipFlags.y);
                if (_AlphaClip > 0.5 && SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv0).a < _Cutoff)
                    discard;
                return 0;
            }
            ENDHLSL
        }

        // ── Depth Normals Pass (SSAO / screen-space effects) ───────────────────────
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }

            ZWrite On
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex DepthNormalsVert
            #pragma fragment DepthNormalsFrag
            #pragma target 3.0

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv0        : TEXCOORD0;
                float2 uv1        : TEXCOORD1;
                float2 uv2        : TEXCOORD2;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS   : TEXCOORD0;
                float2 clipFlags  : TEXCOORD1;
                float2 uv0        : TEXCOORD2;
            };

            Varyings DepthNormalsVert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.clipFlags = float2(ComputeVertexSeverFlag(IN.uv1.x), ComputeVertexHideFlag(IN.uv2.x));
                OUT.uv0 = TRANSFORM_TEX(IN.uv0, _BaseMap);
                return OUT;
            }

            half4 DepthNormalsFrag(Varyings IN) : SV_Target
            {
                ClipModularFragments(IN.clipFlags.x, IN.clipFlags.y);
                if (_AlphaClip > 0.5 && SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv0).a < _Cutoff)
                    discard;
                return half4(NormalizeNormalPerPixel(IN.normalWS), 0.0);
            }
            ENDHLSL
        }
    }

    FallBack "Universal Render Pipeline/Lit"
}
