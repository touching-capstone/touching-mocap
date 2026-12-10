// 반투명 캐릭터 (상대 캐릭터, 12/10)
// URP Lit 투명은 깊이를 쓰지 않아서 몸 안쪽 면 · 뒤쪽 팔다리가 겹쳐 비쳐 얼룩덜룩해 보였다.
// 1) 깊이만 먼저 쓰고  2) 가장 앞 면만 색을 섞는다 → 겉모습 한 겹만 반투명. 뒤의 다른 캐릭터 · 배경은 그대로 비친다.
// URP는 SRPDefaultUnlit 패스를 UniversalForward보다 먼저 그린다.
Shader "Touching/Ghost"
{
    Properties
    {
        _BaseColor ("Color", Color) = (1, 1, 1, 0.8)
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "DepthFirst"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            ZWrite On
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };
            Varyings vert(Attributes v) { Varyings o; o.positionCS = TransformObjectToHClip(v.positionOS.xyz); return o; }
            half4 frag(Varyings i) : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "Color"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Back
            // 캐릭터는 몸 · 옷이 따로 그려진다(렌더러 여러 개) → 깊이만으로는 먼저 그린 몸이 옷 밑으로 비친다.
            // 한 픽셀에는 한 번만 섞는다 (스텐실) → 어디서나 같은 투명도의 한 겹
            Stencil { Ref 7 Comp NotEqual Pass Replace }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; half3 normalWS : TEXCOORD0; half3 viewWS : TEXCOORD1; };
            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 ws = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(ws);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.viewWS = GetWorldSpaceNormalizeViewDir(ws);
                return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                half3 n = normalize(i.normalWS);
                half lambert = saturate(dot(n, _MainLightPosition.xyz)) * 0.45 + 0.55;      // 그늘도 너무 어둡지 않게
                half rim = pow(1.0 - saturate(dot(n, normalize(i.viewWS))), 3.0) * 0.25;    // 윤곽이 살짝 밝게 → 겹쳐도 모양이 읽힌다
                return half4(_BaseColor.rgb * lambert + rim, _BaseColor.a);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
