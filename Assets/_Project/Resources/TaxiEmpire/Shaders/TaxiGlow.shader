// Toplamalı (additive) yumuşak ışık: gece sokak lambası havuzları, far ışıkları, trafik lambası parlaması, seçim halkası.
// Örnek verisi: _Color (rgb renk, a yoğunluk). TEXCOORD0: 0..1 dörtgen; x/y merkezden uzaklık yarıçapı belirler.
// _Shape: 0 yuvarlak havuz, 1 halka
Shader "TaxiEmpire/Glow"
{
    Properties
    {
        _Color("Color", Color) = (1, 0.8, 0.5, 1)
        _Shape("Shape", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "IgnoreProjector" = "True" }

        Pass
        {
            Name "Glow"
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Shape;
            CBUFFER_END

            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(float4, _Color)
            UNITY_INSTANCING_BUFFER_END(Props)

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; half4 color : TEXCOORD1; };

            Varyings vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv * 2.0 - 1.0;
                float4 c = UNITY_ACCESS_INSTANCED_PROP(Props, _Color);
                o.color = half4(c.rgb * c.a, c.a);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half r = length(i.uv);
                half a;
                if (_Shape > 0.5) a = saturate(1.0 - abs(r - 0.8) * 7.0) * step(r, 1.0);
                else a = saturate(1.0 - r) * saturate(1.0 - r);
                return half4(i.color.rgb * a, 0);
            }
            ENDHLSL
        }
    }
}
