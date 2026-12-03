// Fenrir home arena, VISUAL ONLY: wall of painted (toon) flames. UV: x along the wall (metres), y = 0 bottom .. 1 top.
// Vertex colour R = layer (0 front, 1 back). Local +Z of the object = outwards.
Shader "Fenrir/ArenaFire" {
    Properties {
        _NoiseTex ("Noise", 2D) = "gray" {}
        [HDR] _ColA ("Core colour", Color) = (1.0, 0.90, 0.46, 1)
        [HDR] _ColB ("Mid colour", Color) = (1.0, 0.47, 0.05, 1)
        [HDR] _ColC ("Edge colour", Color) = (0.78, 0.10, 0.02, 1)
        _Rise ("Rise", Range(0, 1)) = 1
        _Intensity ("Intensity", Float) = 1
        _Width ("Wall width (m)", Float) = 1.9
        _Tall ("Height falloff (bigger = lower flames)", Float) = 1.45
        _ViewFade ("Alpha factor seen from outside", Range(0, 1)) = 0.10
        _Near ("Near fade: start, end (m)", Vector) = (0.9, 1.9, 0, 0)
    }
    SubShader {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+10" "RenderPipeline" = "UniversalPipeline" }
        Pass {
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_NoiseTex); SAMPLER(sampler_NoiseTex);
            CBUFFER_START(UnityPerMaterial)
                half4 _ColA, _ColB, _ColC;
                float4 _Near;
                float _Rise, _Intensity, _Width, _ViewFade, _Tall;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 positionWS : TEXCOORD1; float2 fade : TEXCOORD2; };

            Varyings vert(Attributes i) {
                Varyings o;
                o.positionWS = TransformObjectToWorld(i.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.uv = i.uv;
                // a wall standing between the camera and the fight goes almost clear
                float3 outward = normalize(TransformObjectToWorldDir(float3(0.0, 0.0, 1.0)));
                float3 view = normalize(o.positionWS - _WorldSpaceCameraPos);
                o.fade = float2(lerp(_ViewFade, 1.0, smoothstep(0.02, 0.42, dot(view, outward))), i.color.r);
                return o;
            }

            half4 frag(Varyings i) : SV_Target {
                float layer = i.fade.y;
                float t = _Time.y * (1.0 + 0.18 * layer);
                float3 origin = TransformObjectToWorld(float3(0.0, 0.0, 0.0));
                float x = i.uv.x + dot(origin.xz, float2(0.37, 0.61)) + layer * 3.7;      // different pattern on every wall / layer
                float h = i.uv.y / max(_Rise, 0.001);
                float sway = (SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, float2(x * 0.35 + t * 0.11, i.uv.y * 0.25 - t * 0.30)).g - 0.5) * 0.22 * h;
                float xs = x + sway;
                float n1 = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, float2(xs * 0.52, i.uv.y * 0.16 - t * 0.42)).r;
                float n2 = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, float2(xs * 1.25 + 0.37, i.uv.y * 0.34 - t * 0.78)).g;
                float n3 = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, float2(xs * 0.21 - t * 0.03, 0.5 + layer * 0.3)).b;     // slow tall / short tongues
                float top = 0.42 + 0.58 * smoothstep(0.15, 0.85, n3);
                float f = (n1 * 0.60 + n2 * 0.40) * 1.5 + 0.34 - h / top * _Tall;
                // painted bands: dark red silhouette, orange body, pale yellow core
                float edge = smoothstep(0.30, 0.335, f) * smoothstep(1.0, 0.86, h);
                float mid = smoothstep(0.52, 0.56, f);
                float core = smoothstep(1.02, 1.10, f);
                half3 col = lerp(_ColC.rgb, _ColB.rgb, mid);
                col = lerp(col, _ColA.rgb, core);
                col *= 1.0 - 0.22 * layer;
                float k = _Intensity * i.fade.x * smoothstep(_Near.x, _Near.y, distance(i.positionWS, _WorldSpaceCameraPos));
                float a = edge * lerp(0.66, 0.90, mid) * saturate(k);
                return half4(col * a * max(1.0, sqrt(max(_Intensity, 0.0))), a);
            }
            ENDHLSL
        }
    }
}
