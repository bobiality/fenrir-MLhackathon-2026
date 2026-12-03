// Fenrir home arena, VISUAL ONLY: heat shimmer of the background in phase 2 (a big shell around the arena seen from inside).
// Needs the camera opaque texture (URP asset "Opaque Texture"); the driver keeps the shell switched off when it is not there.
Shader "Fenrir/ArenaHaze" {
    Properties {
        _NoiseTex ("Noise", 2D) = "gray" {}
        _Heat ("Heat", Range(0, 1)) = 0
        _Strength ("Strength (screen)", Float) = 0.0055
    }
    SubShader {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-60" "RenderPipeline" = "UniversalPipeline" }
        Pass {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            TEXTURE2D(_NoiseTex); SAMPLER(sampler_NoiseTex);
            CBUFFER_START(UnityPerMaterial)
                float _Heat, _Strength;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float4 screen : TEXCOORD1; };

            Varyings vert(Attributes i) {
                Varyings o;
                o.positionCS = TransformObjectToHClip(i.positionOS.xyz);
                o.uv = i.uv;
                o.screen = ComputeScreenPos(o.positionCS);
                return o;
            }

            half4 frag(Varyings i) : SV_Target {
                float t = _Time.y;
                float2 suv = i.screen.xy / i.screen.w;
                // rising ripples, anchored to the screen so they stay fine at any distance
                float2 p = suv * float2(3.2, 1.8);
                float2 a = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, p + float2(0.0, -t * 0.55)).rg - 0.5;
                float2 b = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, p * 2.3 + float2(0.3, -t * 1.10)).gr - 0.5;
                float2 wob = a + b * 0.6;
                float mask = _Heat * smoothstep(1.0, 0.55, i.uv.y) * smoothstep(0.0, 0.06, i.uv.y);     // strongest low over the lava
                mask *= 0.45 + 0.55 * (1.0 - i.uv.y);
                float2 off = wob * float2(1.0, 0.6) * _Strength * mask;
                half3 col = SampleSceneColor(saturate(suv + off));
                float ok = step(16.0, _CameraOpaqueTexture_TexelSize.z);       // no opaque texture: draw nothing
                return half4(col, saturate(mask * 6.0) * ok);
            }
            ENDHLSL
        }
    }
}
