// Fenrir home arena, VISUAL ONLY: painted floor. Phase 1 = ice channels, phase 2 = lava; the lava spreads from the centre
// along the carved channels (arrival time baked in _DataTex.r).
Shader "Fenrir/ArenaFloor" {
    Properties {
        _IceTex ("Ice (phase 1)", 2D) = "gray" {}
        _LavaTex ("Lava (phase 2)", 2D) = "black" {}
        _DataTex ("Data: R arrival, G channels, B frost", 2D) = "black" {}
        _NoiseTex ("Noise", 2D) = "gray" {}
        _Progress ("Lava progress", Range(0, 1)) = 0
        _Glow ("Extra channel glow (flare)", Float) = 0
    }
    SubShader {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }
        Pass {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_IceTex); SAMPLER(sampler_IceTex);
            TEXTURE2D(_LavaTex); SAMPLER(sampler_LavaTex);
            TEXTURE2D(_DataTex); SAMPLER(sampler_DataTex);
            TEXTURE2D(_NoiseTex); SAMPLER(sampler_NoiseTex);
            CBUFFER_START(UnityPerMaterial)
                float _Progress;
                float _Glow;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };

            Varyings vert(Attributes i) {
                Varyings o;
                o.positionCS = TransformObjectToHClip(i.positionOS.xyz);
                o.uv = i.uv;
                return o;
            }

            half4 frag(Varyings i) : SV_Target {
                float t = _Time.y;
                half3 ice = SAMPLE_TEXTURE2D(_IceTex, sampler_IceTex, i.uv).rgb;
                half3 lava = SAMPLE_TEXTURE2D(_LavaTex, sampler_LavaTex, i.uv).rgb;
                half3 data = SAMPLE_TEXTURE2D(_DataTex, sampler_DataTex, i.uv).rgb;

                // phase 1: the channels breathe; _Glow = flare just before they break
                float breathe = 0.5 + 0.5 * sin(t * 1.3 - data.r * 9.0);
                ice += data.g * (0.10 * breathe + _Glow) * half3(0.50, 0.85, 1.00);

                // phase 2: slow flicker running through the lava channels
                float n1 = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, i.uv * 3.0 + float2(t * 0.030, -t * 0.050)).r;
                float n2 = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, i.uv * 7.0 - float2(t * 0.060, t * 0.020)).g;
                lava *= lerp(1.0, 0.62 + 1.25 * n1 * n2, saturate(data.g * 1.5));

                // lava front
                float p = _Progress * 1.12 - 0.06;
                float w = 0.03;
                float k = smoothstep(data.r - w, data.r + w, p);
                float front = saturate(1.0 - abs(p - data.r) / (w * 3.0)) * step(0.002, _Progress) * step(_Progress, 0.998);
                half3 col = lerp(ice, lava, k);
                col += front * (0.25 + 0.75 * data.g) * half3(1.00, 0.50, 0.10);
                return half4(col, 1.0);
            }
            ENDHLSL
        }
    }
}
