// Fenrir home arena, VISUAL ONLY: painted fjord water that turns into a lava sea; the heat spreads outwards from the island.
// UV = position in metres (set space).
Shader "Fenrir/ArenaWater" {
    Properties {
        _NoiseTex ("Noise", 2D) = "gray" {}
        _Heat ("Heat", Range(0, 1)) = 0
        _Far ("Far radius (m)", Float) = 60
    }
    SubShader {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry+60" "RenderPipeline" = "UniversalPipeline" }
        Pass {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_NoiseTex); SAMPLER(sampler_NoiseTex);
            CBUFFER_START(UnityPerMaterial)
                float _Heat, _Far;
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
                float2 p = i.uv;
                float r = length(p);
                float fog = smoothstep(_Far * 0.25, _Far, r);

                // ---------- cold water: dark navy, painted ripple lines, aurora glints
                float n1 = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, p * 0.050 + float2(t * 0.010, t * 0.006)).r;
                float n2 = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, p * 0.130 - float2(t * 0.014, -t * 0.008)).g;
                float h = n1 * 0.6 + n2 * 0.4;
                float lines = smoothstep(0.035, 0.0, abs(frac(h * 7.0) - 0.5) - 0.02);
                half3 cold = lerp(half3(0.018, 0.050, 0.100), half3(0.040, 0.110, 0.180), h);
                cold += lines * half3(0.10, 0.26, 0.30) * (0.35 + 0.65 * n2);
                cold += half3(0.04, 0.30, 0.22) * smoothstep(0.55, 0.85, n1) * 0.22;        // aurora reflection
                float shore = smoothstep(4.3, 3.2, r);
                cold += shore * half3(0.10, 0.22, 0.28) * (0.5 + 0.5 * sin(r * 9.0 - t * 1.2 + n2 * 6.0));
                cold = lerp(cold, half3(0.115, 0.215, 0.330), fog * 0.85);

                // ---------- lava sea: dark crust plates with bright seams
                float c1 = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, p * 0.060 + float2(t * 0.004, 0.0)).b;
                float c2 = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, p * 0.021 - float2(0.0, t * 0.003)).b;
                float seam = 1.0 - smoothstep(0.0, 0.085, min(c1, c2 + 0.02));
                float pulse = 0.70 + 0.60 * SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, p * 0.035 + t * float2(0.012, 0.009)).r;
                half3 crust = lerp(half3(0.032, 0.011, 0.011), half3(0.095, 0.026, 0.015), n2);
                half3 hot = crust + half3(0.85, 0.22, 0.02) * seam * pulse;
                hot += half3(1.00, 0.62, 0.15) * pow(seam, 4.0) * 0.28 * pulse;
                hot = lerp(hot, half3(0.42, 0.095, 0.022), fog * 0.85);

                // heat front running outwards
                float reach = 1.0 + 14.0 * _Heat + (_Far * 1.3 - 7.0) * pow(_Heat, 12.0);
                float k = smoothstep(reach - 3.0, reach + 0.5, r + (n1 - 0.5) * 5.0);
                half3 col = lerp(hot, cold, k);
                col += half3(1.00, 0.50, 0.10) * saturate(1.0 - abs(k - 0.5) * 2.0) * 0.6 * step(0.001, _Heat);
                return half4(col, 1.0);
            }
            ENDHLSL
        }
    }
}
