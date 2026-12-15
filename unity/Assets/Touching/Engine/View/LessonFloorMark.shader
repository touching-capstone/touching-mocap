// 바닥 표시 (12/11): _Mode 0 = 발밑 그림자(가운데가 진하고 가장자리로 흐려지는 원), 1 = 제자리 십자
// 쿼드(UV 0~1)에 그린다. 깊이를 쓰지 않는 반투명이라 캐릭터 발을 가리지 않는다
Shader "Touching/FloorMark"
{
    Properties
    {
        _BaseColor ("Color", Color) = (0, 0, 0, 0.35)
        _Mode ("Mode", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-10" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float _Mode;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings vert(Attributes v) { Varyings o; o.positionCS = TransformObjectToHClip(v.positionOS.xyz); o.uv = v.uv; return o; }
            half4 frag(Varyings i) : SV_Target
            {
                float2 c = i.uv - 0.5;
                float r = length(c) * 2.0;
                half a;
                if (_Mode < 0.5)
                {
                    a = saturate(1.0 - r);
                    a = a * a;
                }
                else
                {
                    float w = 0.035;
                    float bar = max(step(abs(c.x), w), step(abs(c.y), w));
                    float ring = step(abs(r - 0.92), 0.04);
                    a = max(bar * step(r, 1.0), ring) * saturate((1.0 - r) * 8.0 + 0.6);
                }
                return half4(_BaseColor.rgb, _BaseColor.a * a);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
