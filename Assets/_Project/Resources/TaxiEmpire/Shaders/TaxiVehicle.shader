// Araçlar (GPU instancing, Graphics.RenderMeshInstanced).
// COLOR: rgb sRGB renk, a: boya maskesi (1 = gövde boyası, örnek rengiyle değişir)
// TEXCOORD0: x ışık tipi (0 yok, 1 far, 2 stop/arka, 3 taksi tepe lambası, 4 sinyal), y parlaklık (0..1)
// Örnek verisi: _Paint (rgb boya, a fren 0/1), _State (x tepe lambası 0/1, y seçili vurgusu, z soluklaşma, w sinyal)
Shader "TaxiEmpire/Vehicle"
{
    Properties
    {
        _Paint("Paint", Color) = (1, 0.8, 0.1, 0)
        _State("State", Vector) = (1, 0, 0, 0)
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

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
            #include "TaxiCommon.hlsl"

            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(float4, _Paint)
                UNITY_DEFINE_INSTANCED_PROP(float4, _State)
            UNITY_INSTANCING_BUFFER_END(Props)

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
                float2 uv0 : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half3 albedo : TEXCOORD2;
                half3 emission : TEXCOORD3;
                half gloss : TEXCOORD4;
                half fogFactor : TEXCOORD5;
            };

            Varyings vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                float4 paint = UNITY_ACCESS_INSTANCED_PROP(Props, _Paint);
                float4 state = UNITY_ACCESS_INSTANCED_PROP(Props, _State);
                half3 baseCol = TaxiSrgbToLinear(v.color.rgb);
                half3 paintCol = TaxiSrgbToLinear(paint.rgb) * (0.55 + 0.45 * v.color.r);
                half3 albedo = lerp(baseCol, paintCol, v.color.a);
                int light = (int)(v.uv0.x + 0.5);
                half3 em = 0;
                if (light == 1) em = half3(1.0, 0.92, 0.75) * (0.15 + _TaxiNight * 3.5);
                else if (light == 2) em = half3(1.0, 0.08, 0.05) * (0.25 + _TaxiNight * 1.6 + paint.a * 3.0);
                else if (light == 3) em = half3(1.0, 0.75, 0.15) * state.x * (0.6 + _TaxiNight * 2.5);
                else if (light == 4) em = half3(1.0, 0.55, 0.05) * state.w * (1.0 + _TaxiNight * 2.0);
                albedo = lerp(albedo, half3(1.0, 0.85, 0.25), state.y * 0.35);
                o.albedo = albedo;
                o.emission = em + state.y * half3(0.25, 0.2, 0.05);
                o.gloss = v.uv0.y;
                o.fogFactor = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half3 n = normalize(i.normalWS);
                float3 viewDir = GetWorldSpaceNormalizeViewDir(i.positionWS);
                half3 color = TaxiLight(i.albedo, i.positionWS, n, viewDir, i.gloss, 0.75, 1.0);
                color += i.emission;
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
            #include "TaxiCommon.hlsl"

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; };

            Varyings vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                float3 positionWS = TransformObjectToWorld(v.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.positionCS = TaxiShadowPositionCS(positionWS, normalWS);
                return o;
            }
            half4 frag(Varyings i) : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
