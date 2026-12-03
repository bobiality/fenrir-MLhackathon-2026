// Fenrir home arena, VISUAL ONLY: translucent hewn ice. Vertex colour R = snow / frost (opaque white), G = shade.
// _ViewFade > 0: a wall standing between the camera and the fight goes clearer (local +Z of the object = outwards).
// _Near: everything closer to the camera than this fades out, so the rotating cameras are never blocked.
Shader "Fenrir/ArenaIce" {
    Properties {
        _Deep ("Deep", Color) = (0.16, 0.46, 0.70, 1)
        _Light ("Light", Color) = (0.74, 0.93, 1.00, 1)
        _Snow ("Snow", Color) = (0.92, 0.96, 1.00, 1)
        _NoiseTex ("Noise", 2D) = "gray" {}
        _Alpha ("Alpha facing", Range(0, 1)) = 0.55
        _Fade ("Fade", Range(0, 1)) = 1
        _Flash ("Flash", Color) = (0, 0, 0, 0)
        _ViewFade ("Alpha factor seen from outside (0 = off)", Range(0, 1)) = 0
        _Near ("Near fade: start, end (m)", Vector) = (0.3, 0.5, 0, 0)
    }
    SubShader {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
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
                half4 _Deep, _Light, _Snow, _Flash;
                float4 _Near;
                float _Alpha, _Fade, _ViewFade;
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
                float seen = lerp(_ViewFade, 1.0, smoothstep(0.02, 0.42, dot(view, outward)));
                o.uvf = float3(i.uv, _ViewFade > 0.001 ? seen : 1.0);
                o.color = i.color;
                return o;
            }

            half4 frag(Varyings i) : SV_Target {
                float3 N = normalize(i.normalWS);
                float3 V = normalize(GetWorldSpaceViewDir(i.positionWS));
                float fres = pow(1.0 - saturate(dot(N, V)), 2.0);
                half3 nz = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, i.uvf.xy * 0.9).rgb;
                half3 nz2 = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, i.uvf.xy * 0.37 + 0.31).rgb;
                float cracks = 1.0 - smoothstep(0.0, 0.07, nz.b);
                float up = saturate(N.y);
                half3 col = lerp(_Deep.rgb, _Light.rgb, saturate(fres * 0.9 + nz.r * 0.35 + up * 0.35 + (nz2.g - 0.5) * 0.5)) * (0.75 + 0.25 * i.color.g);
                col += cracks * 0.30;
                float a = saturate(lerp(_Alpha, 0.95, fres) + cracks * 0.30 + up * 0.20 + (nz2.r - 0.5) * 0.25);
                col = lerp(col, _Snow.rgb * (0.82 + 0.18 * i.color.g), i.color.r);
                a = max(a, i.color.r);
                col += _Flash.rgb;
                float near = smoothstep(_Near.x, _Near.y, distance(i.positionWS, _WorldSpaceCameraPos));
                return half4(col, a * _Fade * i.uvf.z * near);
            }
            ENDHLSL
        }
    }
}
