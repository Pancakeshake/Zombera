Shader "Zombera/Water/Underwater"
{
    Properties
    {
        _FogColor("Fog Color", Color) = (0.03, 0.16, 0.22, 1)
        _FogDensity("Fog Density", Range(0, 1)) = 0.055
        _TintStrength("Tint Strength", Range(0, 1)) = 0.75
        _Transition("Transition", Range(0, 1)) = 1
        _WaterlineDepth("Waterline Depth (m)", Range(0, 20)) = 0
        _DistortionStrength("Distortion Strength", Range(0, 0.1)) = 0.004
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }

        Cull Off
        ZWrite Off
        ZTest Always

        Pass
        {
            Name "ZomberaUnderwater"

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex UnderwaterVertex
            #pragma fragment UnderwaterFragment

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            TEXTURE2D_X(_BlitTexture);
            SAMPLER(sampler_LinearClamp);

            CBUFFER_START(UnityPerMaterial)
                float4 _FogColor;
                float _FogDensity;
                float _TintStrength;
                float _Transition;
                float _WaterlineDepth;
                float _DistortionStrength;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings UnderwaterVertex(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                return output;
            }

            float UnderwaterHash(float2 p)
            {
                return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
            }

            half4 UnderwaterFragment(Varyings input) : SV_Target
            {
                float2 uv = input.uv;

                // A slow caustic-like wobble on the refracted lookup, which is what makes an underwater view read as
                // looking through moving water rather than through tinted glass. Deliberately cheap: the tier that turns
                // refraction off in the surface shader does not affect this, because underwater with no distortion at all
                // reads as a bug.
                float2 wobble = float2(
                    UnderwaterHash(uv * 40.0 + _Time.y * 0.35),
                    UnderwaterHash(uv * 40.0 + _Time.y * 0.35 + 17.0)) - 0.5;
                float2 distortedUV = saturate(uv + wobble * _DistortionStrength);

                float3 sceneColor = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, distortedUV).rgb;

                // Vertical position within the transition band, from 0 just below the surface to 1 fully underwater. This
                // is what makes crossing the waterline a smooth blend rather than a hard cut between two looks.
                float transition = saturate(_Transition);

                // Absorption over the distance to whatever was rendered. Using scene depth rather than a fixed distance
                // is what makes the fog thicken with distance instead of tinting the whole frame uniformly.
                float sceneDepth = SampleSceneDepth(uv);
                float eyeDepth = LinearEyeDepth(sceneDepth, _ZBufferParams);
                // The camera's own distance below the surface adds to the water column in front of it.
                float columnDepth = max(eyeDepth + max(_WaterlineDepth, 0.0), 0.0);
                float3 absorbed = exp(-_FogColor.rgb * _FogDensity * columnDepth);

                float3 tinted = lerp(sceneColor, sceneColor * absorbed, _TintStrength);
                float3 fogged = lerp(tinted, _FogColor.rgb, saturate(1.0 - absorbed.r));

                // Blend the whole effect in across the waterline band.
                return half4(lerp(sceneColor, fogged, transition), 1.0);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
