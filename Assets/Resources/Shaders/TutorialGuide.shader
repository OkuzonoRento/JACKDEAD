// チュートリアルの道しるべの「光る虫」1匹ぶん。丸い光で、中心は白っぽく、まわりは黄緑ににじむ。
// 足し算で重ねて描くので、暗い場所でも光って見える（周りは照らさない）。壁の向こうは見えない。明るさは _Intensity で、道しるべが動かす
Shader "JackDead/TutorialGuide"
{
    Properties
    {
        _Color ("光の色", Color) = (0.63, 1, 0.27, 1)
        _Intensity ("明るさ", Range(0, 3)) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }

        Pass
        {
            Blend One One
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _Intensity;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv * 2.0 - 1.0; // 中心が 0
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float d = length(input.uv); // 0 = 中心、1 = 四角の端

                float core = 1.0 - smoothstep(0.02, 0.24, d);           // 虫の体（明るい点）
                float body = saturate((0.46 - d) / 0.3);                // まわりの濃い黄緑
                float halo = pow(saturate(1.0 - d), 2.0);               // 外へのにじみ

                float light = core * 1.1 + body * body * 0.55 + halo * 0.22;
                float3 color = lerp(_Color.rgb, float3(0.96, 1.0, 0.75), saturate(core));
                return half4(color * light * _Intensity, 0);
            }
            ENDHLSL
        }
    }
}
