// Fenrir home arena, VISUAL ONLY: glowing molten wall ("lava glass") under the walls of fire.
// Vertex colour R = crust (dark slag) amount, G = shade. Local +Z of the object = outwards.
Shader "Fenrir/ArenaMagma" {
    Properties {
        _NoiseTex ("Noise", 2D) = "gray" {}
        [HDR] _ColA ("Hot", Color) = (1.0, 0.80, 0.32, 1)
        [HDR] _ColB ("Mid", Color) = (1.0, 0.40, 0.05, 1)
        [HDR] _ColC ("Deep", Color) = (0.62, 0.07, 0.02, 1)
        _Crust ("Crust", Color) = (0.085, 0.045, 0.04, 1)
        _Fade ("Fade", Range(0, 1)) = 1
        _Flash ("Flash", Color) = (0, 0, 0, 0)
        _ViewFade ("Alpha factor seen from outside", Range(0, 1)) = 0.35
        _Near ("Near fade: start, end (m)", Vector) = (0.8, 1.7, 0, 0)
    }
    SubShader {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+5" "RenderPipeline" = "UniversalPipeline" }
        Pass {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_NoiseTex); SAMPLER(sampler_NoiseTex);
            CBUFFER_START(UnityPerMaterial)
                half4 _ColA, _ColB, _ColC, _Crust, _Flash;
                float4 _Near;
                float _Fade, _ViewFade;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; half4 color : COLOR; float2 uv : TEXCOORD0; };
            struct Varyings {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 uvf : TEXCOORD2;
                half4 color : COLOR;
            };

            Varyings vert(Attributes i) {
                Varyings o;
                o.positionWS = TransformObjectToWorld(i.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(i.normalOS);
                float3 outward = normalize(TransformObjectToWorldDir(float3(0.0, 0.0, 1.0)));
                float3 view = normalize(o.positionWS - _WorldSpaceCameraPos);
                o.uvf = float3(i.uv, lerp(_ViewFade, 1.0, smoothstep(0.02, 0.42, dot(view, outward))));
                o.color = i.color;
                return o;
            }

            half4 frag(Varyings i) : SV_Target {
                float t = _Time.y;
                float3 N = normalize(i.normalWS);
                float3 V = normalize(GetWorldSpaceViewDir(i.positionWS));
                float fres = pow(1.0 - saturate(dot(N, V)), 2.0);
                float2 uv = i.uvf.xy + dot(i.positionWS.xz, float2(0.31, 0.53));
                float n1 = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, uv * 0.85 + t * float2(0.010, -0.030)).r;
                float n2 = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, uv * 2.10 - t * float2(0.020, 0.050)).g;
                float cell = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, uv * 1.30).b;
                float plates = smoothstep(0.03, 0.20, cell);                         // dark plates between bright cracks
                float crust = saturate(plates * (i.color.r * 1.25 - 0.22 + (n1 - 0.45) * 1.3));
                float glow = saturate(n1 * 0.7 + n2 * 0.5 + fres * 0.35 - 0.15);
                half3 hot = lerp(_ColC.rgb, _ColB.rgb, smoothstep(0.15, 0.55, glow));
                hot = lerp(hot, _ColA.rgb, smoothstep(0.62, 1.05, glow + (1.0 - plates) * 0.22));
                hot *= 0.85 + 0.25 * sin(t * 2.3 + uv.x * 3.0);
                half3 col = lerp(hot, _Crust.rgb * (0.7 + 0.6 * i.color.g), crust * 0.88) + _Flash.rgb;
                float a = lerp(0.80, 0.97, crust);
                float near = smoothstep(_Near.x, _Near.y, distance(i.positionWS, _WorldSpaceCameraPos));
                return half4(col, a * _Fade * i.uvf.z * near);
            }
            ENDHLSL
        }
    }
}
