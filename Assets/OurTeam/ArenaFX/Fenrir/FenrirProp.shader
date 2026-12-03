// Fenrir home arena, VISUAL ONLY: painted low-poly rock / snow / iron. Own stylised light (no scene lights).
// Vertex colour: R = snow, G = shade (ambient occlusion), B = hot core (glows with _Heat), A = lava veins amount.
Shader "Fenrir/ArenaProp" {
    Properties {
        _RockA ("Rock lit", Color) = (0.42, 0.46, 0.52, 1)
        _RockB ("Rock shadow", Color) = (0.13, 0.16, 0.22, 1)
        _SnowA ("Snow lit", Color) = (0.90, 0.95, 1.00, 1)
        _SnowB ("Snow shadow", Color) = (0.45, 0.58, 0.78, 1)
        _CharA ("Charred lit", Color) = (0.16, 0.12, 0.11, 1)
        _CharB ("Charred shadow", Color) = (0.035, 0.025, 0.025, 1)
        [HDR] _HotCol ("Hot colour", Color) = (1.0, 0.36, 0.05, 1)
        _RimCold ("Rim cold", Color) = (0.10, 0.22, 0.30, 1)
        _RimHot ("Rim hot", Color) = (0.45, 0.12, 0.02, 1)
        _NoiseTex ("Noise", 2D) = "gray" {}
        _LightDir ("Light direction (object space of the set)", Vector) = (-0.35, 0.8, -0.45, 0)
        _Heat ("Heat", Range(0, 1)) = 0
        _Flash ("Flash", Color) = (0, 0, 0, 0)
        _Near ("Near dissolve: start, end (m)", Vector) = (0.55, 0.85, 0, 0)
    }
    SubShader {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }
        Pass {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_NoiseTex); SAMPLER(sampler_NoiseTex);
            CBUFFER_START(UnityPerMaterial)
                half4 _RockA, _RockB, _SnowA, _SnowB, _CharA, _CharB, _HotCol, _RimCold, _RimHot, _Flash;
                float4 _LightDir, _Near;
                float _Heat;
            CBUFFER_END

            // near-camera dissolve (screen-door), so a pillar never blocks a rotating camera
            void NearClip(float3 positionWS, float4 positionCS, float2 nearFade) {
                float nf = smoothstep(nearFade.x, nearFade.y, distance(positionWS, _WorldSpaceCameraPos));
                float d = frac(52.9829189 * frac(dot(positionCS.xy, float2(0.06711056, 0.00583715))));
                clip(nf * 1.01 - d - 0.005);
            }

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; half4 color : COLOR; };
            struct Varyings {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                half4 color : COLOR;
            };

            Varyings vert(Attributes i) {
                Varyings o;
                o.positionWS = TransformObjectToWorld(i.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(i.normalOS);
                o.color = i.color;
                return o;
            }

            half4 frag(Varyings i) : SV_Target {
                NearClip(i.positionWS, i.positionCS, _Near.xy);
                float3 N = normalize(i.normalWS);
                float3 V = normalize(GetWorldSpaceViewDir(i.positionWS));
                float ndl = dot(N, normalize(_LightDir.xyz));
                float lit = smoothstep(-0.20, 0.60, ndl);
                lit = lerp(lit, floor(lit * 2.0 + 0.5) * 0.5, 0.55);                 // painted two-and-a-half tones
                float2 nuv = i.positionWS.xz * 0.33 + i.positionWS.y * float2(0.21, 0.17);
                half3 nz = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, nuv).rgb;
                float ao = i.color.g;

                half3 rock = lerp(_RockB.rgb, _RockA.rgb, lit) * (0.80 + 0.40 * nz.g) * ao;
                half3 charred = lerp(_CharB.rgb, _CharA.rgb, lit) * (0.80 + 0.40 * nz.g) * ao;
                rock = lerp(rock, charred, saturate(_Heat * 1.15));
                half3 snow = lerp(_SnowB.rgb, _SnowA.rgb, lit) * (0.86 + 0.14 * ao);
                float snowMask = saturate((i.color.r + (nz.r - 0.5) * 0.30 - _Heat * 1.75) * 8.0);
                half3 col = lerp(rock, snow, snowMask);

                float rim = pow(1.0 - saturate(dot(N, V)), 3.0);
                col += rim * lerp(_RimCold.rgb, _RimHot.rgb, _Heat) * (0.4 + 0.6 * ao);

                // heat: hot cores (vertex B) and lava veins creeping over the rock (vertex A)
                float cell = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, nuv * 0.55).b;
                float veins = (1.0 - smoothstep(0.0, 0.11, cell)) * i.color.a * (1.0 - snowMask);
                float flick = 0.75 + 0.5 * SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, nuv * 0.8 + _Time.y * float2(0.04, 0.03)).r;
                col += _HotCol.rgb * _Heat * flick * (i.color.b * 1.2 + veins * smoothstep(0.25, 0.9, _Heat) * 0.9);
                col += _Flash.rgb;
                return half4(col, 1.0);
            }
            ENDHLSL
        }
    }
}
