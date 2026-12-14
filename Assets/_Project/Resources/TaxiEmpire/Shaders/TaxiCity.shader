// Şehir statik geometrisi: tek malzeme, doku atlası + köşe rengi.
// COLOR: rgb ton (sRGB), a: kendinden ışık (gece lamba/tabela)
// TEXCOORD0: atlas hücresi içinde tekrar eden koordinat (karo birimi)
// TEXCOORD1: x,y atlas hücresi (sütun,satır), z bölge no, w parlaklık (0 mat .. 1 cam)
Shader "TaxiEmpire/City"
{
    Properties
    {
        _Atlas("Atlas", 2D) = "white" {}
        _AtlasCells("Atlas Cells", Float) = 8
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #include "TaxiCommon.hlsl"

            TEXTURE2D(_Atlas); SAMPLER(sampler_Atlas);
            CBUFFER_START(UnityPerMaterial)
                float4 _Atlas_ST;
                float _AtlasCells;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
                float2 uv0 : TEXCOORD0;
                float4 uv1 : TEXCOORD1;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half4 color : TEXCOORD2;
                float2 uv0 : TEXCOORD3;
                float4 uv1 : TEXCOORD4;
                half fogFactor : TEXCOORD5;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                half3 tint = TaxiSrgbToLinear(v.color.rgb);
                o.color = half4(TaxiDistrictTint(tint, v.uv1.z), v.color.a);
                o.uv0 = v.uv0;
                o.uv1 = v.uv1;
                o.fogFactor = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float cells = max(_AtlasCells, 1.0);
                float inv = 1.0 / cells;
                float2 tileUV = frac(i.uv0) * 0.94 + 0.03;
                float2 atlasUV = (i.uv1.xy + tileUV) * inv;
                float2 gx = ddx(i.uv0) * (0.94 * inv);
                float2 gy = ddy(i.uv0) * (0.94 * inv);
                half4 tex = SAMPLE_TEXTURE2D_GRAD(_Atlas, sampler_Atlas, atlasUV, gx, gy);
                half3 albedo = tex.rgb * i.color.rgb;
                half window = tex.a < 0.5 ? (1.0 - tex.a * 2.0) : 0.0;   // a<0.5: pencere camı
                half3 n = normalize(i.normalWS);
                float3 viewDir = GetWorldSpaceNormalizeViewDir(i.positionWS);
                half gloss = saturate(i.uv1.w);
                half spec = max(gloss * 0.9, window * 0.45);
                half3 color = TaxiLight(albedo, i.positionWS, n, viewDir, spec, 0.55 + gloss * 0.35, 1.0);

                // Gece: rastgele yanan pencereler (dünya uzayında pencere hücresi başına karma)
                float2 cell = floor(i.uv0) + floor(i.positionWS.xz * 0.11) * 7.0 + i.uv1.xy * 13.0;
                half lit = step(TaxiHash12(cell), 0.62) * window;
                half3 warm = lerp(_TaxiWindowColor.rgb, _TaxiWindowColor.rgb * half3(0.75, 0.9, 1.25), step(TaxiHash12(cell + 17.0), 0.25));
                color += warm * lit * _TaxiNight * _TaxiWindowColor.a;
                color += albedo * i.color.a * (0.35 + _TaxiNight * 3.0);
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
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "TaxiCommon.hlsl"

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 positionWS = TransformObjectToWorld(v.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.positionCS = TaxiShadowPositionCS(positionWS, normalWS);
                return o;
            }
            half4 frag(Varyings i) : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };
            Varyings vert(Attributes v) { Varyings o; o.positionCS = TransformObjectToHClip(v.positionOS.xyz); return o; }
            half frag(Varyings i) : SV_Target { return i.positionCS.z; }
            ENDHLSL
        }
    }
}
