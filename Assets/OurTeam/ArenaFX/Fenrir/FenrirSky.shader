// Fenrir home arena, VISUAL ONLY: painted sky dome seen from inside. Phase 1 = polar night with aurora, phase 2 = burning sky.
Shader "Fenrir/ArenaSky" {
    Properties {
        _NoiseTex ("Noise", 2D) = "gray" {}
        _MountTex ("Mountains strip (RGBA)", 2D) = "black" {}
        _Heat ("Heat", Range(0, 1)) = 0
    }
    SubShader {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry+50" "RenderPipeline" = "UniversalPipeline" }
        Pass {
            Cull Front
            ZWrite Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_NoiseTex); SAMPLER(sampler_NoiseTex);
            TEXTURE2D(_MountTex); SAMPLER(sampler_MountTex);
            CBUFFER_START(UnityPerMaterial)
                float _Heat;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 dir : TEXCOORD0; };

            Varyings vert(Attributes i) {
                Varyings o;
                o.positionCS = TransformObjectToHClip(i.positionOS.xyz);
                o.dir = i.positionOS.xyz;
                return o;
            }

            float hash21(float2 p) {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            half4 frag(Varyings i) : SV_Target {
                float t = _Time.y;
                float3 d = normalize(i.dir);
                float az = atan2(d.x, d.z) / 6.2831853 + 0.5;          // 0..1 around
                float el = asin(clamp(d.y, -1.0, 1.0)) / 1.5707963;    // -1..1
                float e = saturate(el);

                // ---------- cold night
                half3 cold = lerp(half3(0.115, 0.215, 0.330), half3(0.012, 0.030, 0.085), pow(e, 0.55));
                cold += half3(0.10, 0.20, 0.26) * pow(1.0 - e, 6.0);                       // horizon haze
                float2 sg = float2(az * 220.0, el * 70.0);
                float2 cellId = floor(sg);
                float2 cf = frac(sg) - 0.5;
                float rnd = hash21(cellId);
                float star = step(0.90, rnd) * smoothstep(0.16, 0.0, length(cf + (hash21(cellId + 7.1) - 0.5) * 0.5));
                star *= 0.55 + 0.45 * sin(t * (1.0 + rnd * 3.0) + rnd * 40.0);
                cold += star * smoothstep(0.06, 0.30, el) * half3(0.80, 0.90, 1.00);
                // aurora: two soft curtains with vertical rays
                float wob = SAMPLE_TEXTURE2D_LOD(_NoiseTex, sampler_NoiseTex, float2(az * 2.0 + t * 0.006, 0.31), 0).r;
                float rays = SAMPLE_TEXTURE2D_LOD(_NoiseTex, sampler_NoiseTex, float2(az * 9.0 - t * 0.010, el * 0.25 + t * 0.004), 0).g;
                float band1 = exp(-pow((el - (0.30 + 0.16 * (wob - 0.5))) / 0.085, 2.0));
                float band2 = exp(-pow((el - (0.50 + 0.22 * (0.5 - wob))) / 0.060, 2.0)) * 0.6;
                float amask = smoothstep(0.25, 0.70, SAMPLE_TEXTURE2D_LOD(_NoiseTex, sampler_NoiseTex, float2(az * 1.0 - t * 0.004, 0.77), 0).r);
                float aur = (band1 + band2) * (0.35 + 1.0 * rays) * amask;
                cold += aur * lerp(half3(0.10, 0.85, 0.55), half3(0.30, 0.45, 0.95), saturate(el * 1.6)) * 0.62;

                // ---------- burning sky
                half3 hot = lerp(half3(0.42, 0.095, 0.022), half3(0.040, 0.010, 0.014), pow(e, 0.50));
                hot += half3(0.30, 0.10, 0.02) * pow(1.0 - e, 5.0);
                float sm1 = SAMPLE_TEXTURE2D_LOD(_NoiseTex, sampler_NoiseTex, float2(az * 3.0 + t * 0.010, el * 1.1 - t * 0.020), 0).r;
                float sm2 = SAMPLE_TEXTURE2D_LOD(_NoiseTex, sampler_NoiseTex, float2(az * 7.0 - t * 0.016, el * 2.3 - t * 0.035), 0).g;
                float smoke = smoothstep(0.42, 0.85, sm1 * 0.65 + sm2 * 0.45);
                hot = lerp(hot, half3(0.030, 0.012, 0.012), smoke * 0.70 * smoothstep(0.02, 0.35, el));
                hot += half3(0.50, 0.12, 0.01) * smoke * pow(1.0 - e, 3.0) * 0.5;       // underlit smoke near the horizon

                half3 col = lerp(cold, hot, _Heat);

                // ---------- mountains (texture: u = azimuth, v 0..1 = elevation -0.02 .. 0.30)
                float mv = (el + 0.02) / 0.32;
                half4 m = SAMPLE_TEXTURE2D_LOD(_MountTex, sampler_MountTex, float2(az * 2.0, saturate(mv)), 0);
                float ma = m.a * step(0.0, mv) * step(mv, 1.0);
                float lum = dot(m.rgb, half3(0.3, 0.5, 0.2));
                half3 mhot = lerp(half3(0.030, 0.012, 0.012), half3(0.55, 0.16, 0.03), smoothstep(0.35, 0.95, lum)) ;
                half3 mcol = lerp(m.rgb, mhot, _Heat);
                col = lerp(col, mcol, ma);

                // below the horizon: fade into the sea colour
                half3 seaCold = half3(0.030, 0.070, 0.130);
                half3 seaHot = half3(0.30, 0.060, 0.012);
                col = lerp(col, lerp(seaCold, seaHot, _Heat), smoothstep(0.0, -0.03, el));
                return half4(col, 1.0);
            }
            ENDHLSL
        }
    }
}
