// Fenrir home arena, VISUAL ONLY: carved glowing glyph / crack decal. Texture: R = sharp core, G = tight halo, B = wide halo.
// _Intensity 0 = a dead, dark groove (_Dark); > 0 = glowing in _Color.
Shader "Fenrir/ArenaGlow" {
    Properties {
        _MainTex ("Glyph", 2D) = "black" {}
        [HDR] _Color ("Glow colour", Color) = (0.45, 0.80, 1.0, 1)
        _Intensity ("Intensity", Float) = 1
        _Dark ("Groove darkness", Range(0, 1)) = 0.8
        _Near ("Near fade: start, end (m)", Vector) = (0.3, 0.5, 0, 0)
    }
    SubShader {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-10" "RenderPipeline" = "UniversalPipeline" }
        Pass {
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Back
            Offset -1, -1
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float4 _Near;
                float _Intensity, _Dark;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 positionWS : TEXCOORD1; };

            Varyings vert(Attributes i) {
                Varyings o;
                o.positionWS = TransformObjectToWorld(i.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.uv = i.uv;
                return o;
            }

            half4 frag(Varyings i) : SV_Target {
                half4 t = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                float k = max(_Intensity, 0.0);
                half3 glow = _Color.rgb * (t.g * 0.75 + t.b * 0.45) * k;
                glow += lerp(_Color.rgb, half3(1, 1, 1), saturate(0.25 + 0.35 * k)) * t.r * min(k, 1.6);
                float near = smoothstep(_Near.x, _Near.y, distance(i.positionWS, _WorldSpaceCameraPos));
                return half4(glow, t.r * _Dark) * near;
            }
            ENDHLSL
        }
    }
}
