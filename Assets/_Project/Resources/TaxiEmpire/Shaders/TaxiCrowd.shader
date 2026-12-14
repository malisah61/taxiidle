// Kalabalık: köşe animasyon dokusu (VAT) + GPU instancing. Tek parça gövde, eklem yok.
// Ağ: TEXCOORD0.x = köşenin doku sütunu (u), TEXCOORD0.y = renk yuvası (0 ten, 1 üst, 2 alt, 3 ayakkabı, 4 saç, 5 göz, 6 beyaz)
// _VatPos: satır = kare, rgb = model uzayında konum (RGBAHalf). _VatNrm: rgb = normal*0.5+0.5.
// Örnek verisi: _Anim (x kare A satırı, y kare B satırı, z karışım, w saç tonu), _Top (rgb üst, a ten tonu), _Bottom (rgb alt, a ayakkabı tonu)
Shader "TaxiEmpire/Crowd"
{
    Properties
    {
        _VatPos("VAT Positions", 2D) = "black" {}
        _VatNrm("VAT Normals", 2D) = "gray" {}
        _Anim("Anim", Vector) = (0, 0, 0, 0.3)
        _Top("Top", Color) = (0.2, 0.4, 0.8, 0.3)
        _Bottom("Bottom", Color) = (0.2, 0.2, 0.25, 0.3)
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "TaxiCommon.hlsl"

        TEXTURE2D(_VatPos); SAMPLER(sampler_VatPos);
        TEXTURE2D(_VatNrm); SAMPLER(sampler_VatNrm);
        CBUFFER_START(UnityPerMaterial)
            float4 _VatPos_TexelSize;
        CBUFFER_END

        UNITY_INSTANCING_BUFFER_START(Props)
            UNITY_DEFINE_INSTANCED_PROP(float4, _Anim)
            UNITY_DEFINE_INSTANCED_PROP(float4, _Top)
            UNITY_DEFINE_INSTANCED_PROP(float4, _Bottom)
        UNITY_INSTANCING_BUFFER_END(Props)

        void CrowdPose(float u, float4 anim, out float3 positionOS, out float3 normalOS)
        {
            float vA = (anim.x + 0.5) * _VatPos_TexelSize.y;
            float vB = (anim.y + 0.5) * _VatPos_TexelSize.y;
            float3 pA = SAMPLE_TEXTURE2D_LOD(_VatPos, sampler_VatPos, float2(u, vA), 0).xyz;
            float3 pB = SAMPLE_TEXTURE2D_LOD(_VatPos, sampler_VatPos, float2(u, vB), 0).xyz;
            float3 nA = SAMPLE_TEXTURE2D_LOD(_VatNrm, sampler_VatNrm, float2(u, vA), 0).xyz * 2.0 - 1.0;
            float3 nB = SAMPLE_TEXTURE2D_LOD(_VatNrm, sampler_VatNrm, float2(u, vB), 0).xyz * 2.0 - 1.0;
            positionOS = lerp(pA, pB, anim.z);
            normalOS = normalize(lerp(nA, nB, anim.z) + float3(0, 1e-4, 0));
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"

            struct Attributes
            {
                float2 uv0 : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half3 albedo : TEXCOORD2;
                half fogFactor : TEXCOORD3;
            };

            half3 SlotColor(int slot, float4 anim, float4 top, float4 bottom)
            {
                half3 c;
                if (slot == 0) c = lerp(half3(0.97, 0.80, 0.68), half3(0.42, 0.28, 0.20), top.a);
                else if (slot == 1) c = top.rgb;
                else if (slot == 2) c = bottom.rgb;
                else if (slot == 3) c = lerp(half3(0.07, 0.06, 0.06), half3(0.45, 0.32, 0.22), bottom.a);
                else if (slot == 4) c = lerp(half3(0.05, 0.04, 0.035), half3(0.62, 0.45, 0.25), anim.w);
                else if (slot == 5) c = half3(0.05, 0.05, 0.06);
                else c = half3(0.95, 0.95, 0.95);
                return TaxiSrgbToLinear(c);
            }

            Varyings vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                float4 anim = UNITY_ACCESS_INSTANCED_PROP(Props, _Anim);
                float4 top = UNITY_ACCESS_INSTANCED_PROP(Props, _Top);
                float4 bottom = UNITY_ACCESS_INSTANCED_PROP(Props, _Bottom);
                float3 posOS, nrmOS;
                CrowdPose(v.uv0.x, anim, posOS, nrmOS);
                VertexPositionInputs p = GetVertexPositionInputs(posOS);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(nrmOS);
                o.albedo = SlotColor((int)(v.uv0.y + 0.5), anim, top, bottom);
                o.fogFactor = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half3 n = normalize(i.normalWS);
                float3 viewDir = GetWorldSpaceNormalizeViewDir(i.positionWS);
                half3 color = TaxiLight(i.albedo, i.positionWS, n, viewDir, 0.08, 0.3, 1.0);
                color = MixFog(color, i.fogFactor);
                return half4(color, 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            struct Attributes { float2 uv0 : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; };

            Varyings vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                float4 anim = UNITY_ACCESS_INSTANCED_PROP(Props, _Anim);
                float3 posOS, nrmOS;
                CrowdPose(v.uv0.x, anim, posOS, nrmOS);
                float3 positionWS = TransformObjectToWorld(posOS);
                float3 normalWS = TransformObjectToWorldNormal(nrmOS);
                o.positionCS = TaxiShadowPositionCS(positionWS, normalWS);
                return o;
            }
            half4 frag(Varyings i) : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
