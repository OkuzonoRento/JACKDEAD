// 病院の検査・手術の緑の光。向こうが透ける足し算の光で、_ClipY（ワールドの高さ）より下は描かない
// （手術では _ClipY を上から下へ動かして、部位を上から組み立てる。切り口は明るく光る）。
Shader "JackDead/Hologram"
{
    Properties
    {
        [HDR] _BaseColor ("色（アルファは濃さ）", Color) = (0.2, 1, 0.5, 0.8)
        _ClipY ("この高さより下は描かない", Float) = -1000
        _EdgeWidth ("切り口の光の幅（m）", Float) = 0.07
        _EdgeBoost ("切り口の明るさ", Float) = 3
        _Rim ("ふちの明るさ", Range(0, 4)) = 1.2
        _LineCount ("横じまの数（1m あたり）", Float) = 28
        _LineDepth ("横じまの濃さ", Range(0, 1)) = 0.35
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }

        Pass
        {
            Blend SrcAlpha One
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float _ClipY;
                float _EdgeWidth;
                float _EdgeBoost;
                float _Rim;
                float _LineCount;
                float _LineDepth;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs position = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = position.positionCS;
                output.positionWS = position.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float above = input.positionWS.y - _ClipY;
                clip(above);

                float3 viewDir = GetWorldSpaceNormalizeViewDir(input.positionWS);
                float rim = pow(saturate(1.0 - abs(dot(normalize(input.normalWS), viewDir))), 2.0);
                float stripe = 1.0 - _LineDepth * step(0.5, frac(input.positionWS.y * _LineCount - _Time.y * 2.0));
                float edge = 1.0 - saturate(above / max(_EdgeWidth, 0.001));

                half3 color = _BaseColor.rgb * (0.55 + _Rim * rim) * stripe;
                color += (_BaseColor.rgb + 0.35) * edge * _EdgeBoost;
                return half4(color, saturate(_BaseColor.a + edge));
            }
            ENDHLSL
        }
    }
}
