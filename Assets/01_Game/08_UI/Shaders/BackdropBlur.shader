Shader "Zombera/UI/BackdropBlur"
{
    // Soft backdrop for the loading slideshow.
    //
    // WHY THIS EXISTS. The slideshow ships two different image shapes (2048x1024 and 1024x1024) shown on a third
    // shape - whatever the display is. Covering the screen crops the art (a third of the width at 4:3) and fitting
    // it inside leaves bands. Blurring a covering copy behind a whole, fitted copy solves both: the frame stays full
    // with no distortion, and no slide has to be cropped to achieve it.
    //
    // WHY NOT A PACKAGE. The project ships no UI blur, and the only blurs present belong to Enviro's fog and
    // reflection probes - neither samples a UI texture. A backdrop blur is a handful of taps, so a dependency would
    // cost more than it saves.
    //
    // HOW THE RADIUS IS ACHIEVED. The caller blits the slide into a RenderTexture an eighth of screen size, which
    // does most of the softening by itself; these taps then smooth out the blockiness that downscaling leaves. That
    // is why one pass is enough here and a two-pass separable blur would be wasted work.

    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _BlurRadius ("Blur Radius (texels)", Range(0, 8)) = 2.5
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
            "PreviewType" = "Plane"
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest Always
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            float _BlurRadius;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                // Gaussian-ish weights: the centre tap dominates and the tails fade, because a flat box blur reads
                // as a visible square, which is more distracting than the banding it replaces.
                const float weights[5] = { 0.227027, 0.1945946, 0.1216216, 0.054054, 0.016216 };

                float2 texel = _MainTex_TexelSize.xy * _BlurRadius;

                // Diagonal taps only: on an already-downscaled source this covers the neighbourhood evenly, and it
                // costs five samples instead of the nine an axis-aligned cross would need for the same coverage.
                float2 diagonal = normalize(float2(1, 1)) * texel;

                float4 sum = tex2D(_MainTex, i.uv) * weights[0];

                [unroll]
                for (int tap = 1; tap < 5; tap++)
                {
                    float2 offset = diagonal * tap;
                    sum += tex2D(_MainTex, i.uv + offset) * weights[tap];
                    sum += tex2D(_MainTex, i.uv - offset) * weights[tap];
                }

                return sum * i.color;
            }
            ENDCG
        }
    }

    Fallback Off
}
