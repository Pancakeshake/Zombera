// Zombera road surface — layered asphalt with wear, wheel tracks and lane markings.
//
// UV CONTRACT (this is the important part):
//   TEXCOORD0 (uv0) : world XZ / worldUnitsPerTile. Roads tile in WORLD space, so a strip that
//                     spans several meshes still samples one continuous sheet. No road-relative
//                     information is derivable from it.
//   TEXCOORD1 (uv1) : float3(acrossSigned, alongMeters, halfWidthMeters)
//                       acrossSigned  -1 at the left kerb, +1 at the right kerb
//                       alongMeters   distance travelled along the centreline
//                       halfWidth     half the carriageway width, so lateral = across*halfWidth
//                     Wheel tracks and markings are metric offsets from the centreline, which is
//                     exactly what a real road's wear pattern is. Meshes built before this channel
//                     existed leave uv1 at zero, which would pile every feature onto the centreline,
//                     so _AcrossUv strength gates all of it and the shader degrades to plain
//                     macro-varied asphalt.
Shader "Zombera/RoadSurface"
{
    Properties
    {
        [MainTexture] _BaseMap("Asphalt Albedo", 2D) = "white" {}
        [MainColor]   _BaseColor("Asphalt Tint", Color) = (1, 1, 1, 1)
        _NormalMap("Asphalt Normal", 2D) = "bump" {}
        _NormalScale("Normal Scale", Range(0, 2)) = 1.0
        _MaskMap("Asphalt ARM (AO/Rough/Metal)", 2D) = "white" {}
        _Smoothness("Base Smoothness", Range(0, 1)) = 0.42
        _Occlusion("Occlusion Strength", Range(0, 1)) = 1.0
        _MetallicScale("Mask Metallic Scale", Range(0, 1)) = 0.1
        _UvSwizzle("Swap UV Axes", Range(0, 1)) = 0

        [Header(Detail Layer)]
        _DetailMap("Detail Albedo", 2D) = "grey" {}
        _DetailNormalMap("Detail Normal", 2D) = "bump" {}
        _DetailTiling("Detail Tiling", Float) = 0.31
        _DetailStrength("Detail Blend", Range(0, 1)) = 0.55

        [Header(Macro Variation)]
        _MacroScale("Macro Scale (1/m)", Range(0.002, 0.2)) = 0.035
        _MacroTint("Macro Tint Strength", Range(0, 1)) = 0.22
        _AntiTileStrength("Anti-Tile Blend", Range(0, 1)) = 0.65
        _Base2Scale("Anti-Tile Scale", Range(0.1, 2)) = 0.61
        _Base2Angle("Anti-Tile Angle (deg)", Range(0, 180)) = 27
        _UvWarp("UV Warp (m)", Range(0, 2)) = 0.75
        _UvWarpScale("UV Warp Scale (1/m)", Range(0.01, 0.5)) = 0.11
        _PatchSize("Patch Cell Size (m)", Range(2, 60)) = 17
        _PatchChance("Patch Frequency", Range(0, 1)) = 0.3
        _PatchDarken("Patch Darkening", Range(0, 1)) = 0.3
        _StainScale("Stain Scale (1/m)", Range(0.01, 0.5)) = 0.09
        _StainStrength("Stain Strength", Range(0, 1)) = 0.45
        _StainDarken("Stain Darkening", Range(0, 1)) = 0.35

        [Header(Road Relative Wear)]
        _AcrossUv("Use Across-Road Channel", Range(0, 1)) = 1
        _TrackStrength("Wheel Track Strength", Range(0, 1)) = 0.85
        _TrackInner("Inner Track Offset (m)", Float) = 0.85
        _TrackOuter("Outer Track Offset (m)", Float) = 2.6
        _TrackWidth("Track Width (m)", Range(0.05, 1.5)) = 0.5
        _TrackSoftness("Track Softness (m)", Range(0.02, 1)) = 0.34
        _TrackDarken("Track Darkening", Range(0, 1)) = 0.32
        _TrackPolish("Track Polish", Range(0, 1)) = 0.5
        _EdgeDirtWidth("Edge Dirt Width (m)", Range(0.1, 3)) = 0.9
        _EdgeDirtStrength("Edge Dirt Strength", Range(0, 1)) = 0.6

        [Header(Lane Markings)]
        [Enum(None, 0, Solid, 1, Dashed, 2)] _CenterLineMode("Centre Line", Float) = 2
        _CenterLineWidth("Centre Line Width (m)", Range(0.04, 0.6)) = 0.14
        _EdgeLineInset("Edge Line Inset (m)", Range(0.05, 1.5)) = 0.35
        _EdgeLineWidth("Edge Line Width (m)", Range(0.04, 0.6)) = 0.12
        _EdgeLineOpacity("Edge Line Opacity", Range(0, 1)) = 0.6
        _DashLength("Dash Length (m)", Range(0.3, 12)) = 3.0
        _DashGap("Dash Gap (m)", Range(0.3, 12)) = 5.0
        [HDR] _MarkingColor("Marking Colour", Color) = (1, 1, 1, 1)
        _MarkingOpacity("Marking Opacity", Range(0, 1)) = 0.55
        _MarkingWear("Marking Wear", Range(0, 1)) = 0.65
        _MarkingWearScale("Marking Wear Scale (1/m)", Range(0.05, 2)) = 0.45

        // Depth bias, in depth-buffer units. Positive pulls this surface TOWARD the camera so it wins a
        // coplanar tie. Put a small positive value on a junction material so its paving and markings
        // sit cleanly over the road strips whose rims it abuts, instead of lifting the mesh in Y.
        [Header(Depth Bias)]
        _DepthOffset("Depth Offset", Range(-64, 64)) = 0
        _DepthOffsetFactor("Depth Offset Factor", Range(-4, 4)) = -1
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Geometry"
        }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            float4 _BaseColor;
            float4 _MarkingColor;
            float4 _DetailMap_ST;
            float  _NormalScale;
            float  _Smoothness;
            float  _Occlusion;
            float  _MetallicScale;
            float  _UvSwizzle;
            float  _DetailTiling;
            float  _DetailStrength;
            float  _MacroScale;
            float  _MacroTint;
            float  _AntiTileStrength;
            float  _Base2Scale;
            float  _Base2Angle;
            float  _UvWarp;
            float  _UvWarpScale;
            float  _PatchSize;
            float  _PatchChance;
            float  _PatchDarken;
            float  _StainScale;
            float  _StainStrength;
            float  _StainDarken;
            float  _AcrossUv;
            float  _TrackStrength;
            float  _TrackInner;
            float  _TrackOuter;
            float  _TrackWidth;
            float  _TrackSoftness;
            float  _TrackDarken;
            float  _TrackPolish;
            float  _EdgeDirtWidth;
            float  _EdgeDirtStrength;
            float  _CenterLineMode;
            float  _CenterLineWidth;
            float  _EdgeLineInset;
            float  _EdgeLineWidth;
            float  _EdgeLineOpacity;
            float  _DashLength;
            float  _DashGap;
            float  _MarkingOpacity;
            float  _MarkingWear;
            float  _MarkingWearScale;
        CBUFFER_END

        TEXTURE2D(_BaseMap);         SAMPLER(sampler_BaseMap);
        TEXTURE2D(_NormalMap);       SAMPLER(sampler_NormalMap);
        TEXTURE2D(_MaskMap);         SAMPLER(sampler_MaskMap);
        TEXTURE2D(_DetailMap);       SAMPLER(sampler_DetailMap);
        TEXTURE2D(_DetailNormalMap); SAMPLER(sampler_DetailNormalMap);
        ENDHLSL

        // ── Forward ──────────────────────────────────────────────────────────────
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            // Coplanar tie-break. Two surfaces at the same depth are resolved by this bias rather than
            // by moving geometry, which is what keeps a junction satisfyingly flush with its arms.
            Offset [_DepthOffsetFactor], [_DepthOffset]

            HLSLPROGRAM
            #pragma vertex RoadVertex
            #pragma fragment RoadFragment
            #pragma target 3.0

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "RoadSurfaceCommon.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
                float3 uv1        : TEXCOORD1;
            };

            struct Varyings
            {
                float4 positionCS  : SV_POSITION;
                float3 positionWS  : TEXCOORD0;
                float3 normalWS    : TEXCOORD1;
                float4 tangentWS   : TEXCOORD2;
                float2 uv          : TEXCOORD3;
                float3 uv1         : TEXCOORD4;
                float  fogCoord    : TEXCOORD5;
                float4 shadowCoord : TEXCOORD6;
                float4 screenPos   : TEXCOORD7;
            };

            Varyings RoadVertex(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs pos = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = pos.positionCS;
                OUT.positionWS = pos.positionWS;
                OUT.normalWS   = GetVertexNormalInputs(IN.normalOS, IN.tangentOS).normalWS;
                OUT.tangentWS  = float4(GetVertexNormalInputs(IN.normalOS, IN.tangentOS).tangentWS, IN.tangentOS.w);
                OUT.uv         = IN.uv;
                OUT.uv1        = IN.uv1;
                OUT.fogCoord   = ComputeFogFactor(pos.positionCS.z);
                OUT.shadowCoord = GetShadowCoord(pos);
                OUT.screenPos  = ComputeScreenPos(pos.positionCS);
                return OUT;
            }

            half4 RoadFragment(Varyings IN) : SV_Target
            {
                RoadSurface s = BuildRoadSurface(IN.positionWS, IN.uv, IN.uv1);
                if (_ZomberaWetness01 > 0.0)
                {
                    float3 wet = RoadWetness(IN.positionWS.xz, _ZomberaWetness01, s.smoothness);
                    s.albedo *= wet.x;
                    s.smoothness = wet.y;
                    s.normalTS = normalize(lerp(s.normalTS, half3(0, 0, 1), wet.z));
                }

                float3 normalWS = normalize(IN.normalWS);
                float3 tangentWS = normalize(IN.tangentWS.xyz);
                float3 bitangentWS = cross(normalWS, tangentWS) * IN.tangentWS.w;
                normalWS = normalize(mul(s.normalTS, float3x3(tangentWS, bitangentWS, normalWS)));

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = s.albedo;
                surfaceData.metallic = s.metallic;
                surfaceData.specular = 0;
                surfaceData.smoothness = s.smoothness;
                surfaceData.normalTS = s.normalTS;
                surfaceData.occlusion = s.occlusion;
                surfaceData.emission = 0;
                surfaceData.alpha = 1;
                surfaceData.clearCoatMask = 0;
                surfaceData.clearCoatSmoothness = 0;

                InputData inputData = (InputData)0;
                inputData.positionWS = IN.positionWS;
                inputData.normalWS = normalWS;
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(IN.positionWS);
                inputData.shadowCoord = IN.shadowCoord;
                inputData.fogCoord = IN.fogCoord;
                inputData.vertexLighting = half3(0, 0, 0);
                inputData.bakedGI = SampleSH(normalWS);
                inputData.normalizedScreenSpaceUV = IN.screenPos.xy / max(IN.screenPos.w, 1e-5);
                inputData.shadowMask = half4(1, 1, 1, 1);

                half4 color = UniversalFragmentPBR(inputData, surfaceData);
                color.rgb = MixFog(color.rgb, inputData.fogCoord);
                return color;
            }
            ENDHLSL
        }

        // ── Depth only (SSAO / depth texture) ────────────────────────────────────
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            Offset [_DepthOffsetFactor], [_DepthOffset]
            ColorMask R

            HLSLPROGRAM
            #pragma vertex DepthVertex
            #pragma fragment DepthFragment
            #pragma target 3.0

            struct DepthAttributes { float4 positionOS : POSITION; };
            struct DepthVaryings   { float4 positionCS : SV_POSITION; };

            DepthVaryings DepthVertex(DepthAttributes IN)
            {
                DepthVaryings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                return OUT;
            }

            half4 DepthFragment(DepthVaryings IN) : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }

        // ── Shadow caster ───────────────────────────────────────────────────────
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma vertex ShadowVertex
            #pragma fragment ShadowFragment
            #pragma target 3.0

            // ApplyShadowBias lives here, and the shadow pass deliberately does not pull in
            // Lighting.hlsl (which would drag the whole forward lighting model into it).
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;

            struct ShadowAttributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct ShadowVaryings   { float4 positionCS : SV_POSITION; };

            ShadowVaryings ShadowVertex(ShadowAttributes IN)
            {
                ShadowVaryings OUT;
                float3 positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(IN.normalOS);
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, _LightDirection));

                #if UNITY_REVERSED_Z
                    positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif

                OUT.positionCS = positionCS;
                return OUT;
            }

            half4 ShadowFragment(ShadowVaryings IN) : SV_Target { return 0; }
            ENDHLSL
        }
    }

    FallBack "Universal Render Pipeline/Lit"
}
