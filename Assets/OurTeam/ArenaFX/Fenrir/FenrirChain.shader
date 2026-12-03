// Fenrir home arena, VISUAL ONLY: painted chain strip (alpha cut-out). Vertex colour G = shade, B = red-hot amount.
Shader "Fenrir/ArenaChain" {
    Properties {
        _MainTex ("Chain", 2D) = "white" {}
        _Tint ("Tint", Color) = (1, 1, 1, 1)
        _Frost ("Frost tint (cold)", Color) = (0.80, 0.90, 1.05, 1)
        [HDR] _HotCol ("Hot colour", Color) = (1.0, 0.33, 0.05, 1)
        _Heat ("Heat", Range(0, 1)) = 0
        _Near ("Near dissolve: start, end (m)", Vector) = (0.9, 1.3, 0, 0)
    }
    SubShader {
        Tags { "RenderType" = "TransparentCutout" "Queue" = "AlphaTest" "RenderPipeline" = "UniversalPipeline" }
        Pass {
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                half4 _Tint, _Frost, _HotCol;
                float4 _Near;
                float _Heat;
            CBUFFER_END

            // near-camera dissolve (screen-door), so a pillar never blocks a rotating camera
            void NearClip(float3 positionWS, float4 positionCS, float2 nearFade) {
                float nf = smoothstep(nearFade.x, nearFade.y, distance(positionWS, _WorldSpaceCameraPos));
                float d = frac(52.9829189 * frac(dot(positionCS.xy, float2(0.06711056, 0.00583715))));
                clip(nf * 1.01 - d - 0.005);
            }

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 positionWS : TEXCOORD1; half4 color : COLOR; };

            Varyings vert(Attributes i) {
                Varyings o;
                o.positionWS = TransformObjectToWorld(i.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.uv = i.uv;
                o.color = i.color;
                return o;
            }

            half4 frag(Varyings i) : SV_Target {
                half4 t = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                clip(t.a - 0.5);
                NearClip(i.positionWS, i.positionCS, _Near.xy);
                half3 col = t.rgb * _Tint.rgb * i.color.g;
                col *= lerp(_Frost.rgb, half3(0.85, 0.55, 0.45), _Heat);
                col += _HotCol.rgb * _Heat * (0.08 + i.color.b * 0.60) * (0.25 + 0.75 * t.r);
                return half4(col, 1.0);
            }
            ENDHLSL
        }
    }
}
