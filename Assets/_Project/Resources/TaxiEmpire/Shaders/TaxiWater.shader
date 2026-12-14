// Boğaz / deniz: dalga normali, derinlik rengi, kıyı köpüğü, güneş parıltısı.
// COLOR: r derinlik (0 kıyı .. 1 derin), a kıyı köpüğü yakınlığı
Shader "TaxiEmpire/Water"
{
    Properties
    {
        _Shallow("Shallow", Color) = (0.22, 0.62, 0.66, 1)
        _Deep("Deep", Color) = (0.05, 0.25, 0.40, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry+10" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #include "TaxiCommon.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Shallow;
                float4 _Deep;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; half4 color : COLOR; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half4 color : TEXCOORD1;
                half fogFactor : TEXCOORD2;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 ws = TransformObjectToWorld(v.positionOS.xyz);
                float t = _Time.y;
                ws.y += (sin(ws.x * 0.08 + t * 0.9) + sin(ws.z * 0.06 - t * 0.7)) * 0.12 * v.color.r;
                o.positionWS = ws;
                o.positionCS = TransformWorldToHClip(ws);
                o.color = v.color;
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            float2 WaveGrad(float2 p, float t)
            {
                float2 g = 0;
                float2 d1 = normalize(float2(1.0, 0.35));
                float2 d2 = normalize(float2(-0.4, 1.0));
                float2 d3 = normalize(float2(0.7, -0.8));
                g += d1 * cos(dot(p, d1) * 0.35 + t * 1.3) * 0.35;
                g += d2 * cos(dot(p, d2) * 0.55 - t * 1.7) * 0.25;
                g += d3 * cos(dot(p, d3) * 1.10 + t * 2.3) * 0.12;
                g += float2(cos(p.x * 2.1 + t * 3.1), cos(p.y * 1.9 - t * 2.7)) * 0.05;
                return g;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float t = _Time.y;
                float2 g = WaveGrad(i.positionWS.xz, t);
                half3 n = normalize(half3(-g.x * 0.35, 1.0, -g.y * 0.35));
                float3 viewDir = GetWorldSpaceNormalizeViewDir(i.positionWS);
                half depth = saturate(i.color.r);
                half3 baseCol = lerp(TaxiSrgbToLinear(_Shallow.rgb), TaxiSrgbToLinear(_Deep.rgb), depth);

                float4 shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                half shadow = lerp(0.55, 1.0, mainLight.shadowAttenuation);
                half ndl = saturate(dot(n, mainLight.direction));
                half3 color = baseCol * (mainLight.color * (0.35 + 0.65 * ndl) * shadow + TaxiAmbient(n));
                half fres = pow(1.0 - saturate(dot(n, viewDir)), 3.0);
                color = lerp(color, _TaxiAmbientSky.rgb * 1.1, fres * 0.55);
                half3 h = SafeNormalize(mainLight.direction + viewDir);
                half spec = pow(saturate(dot(n, h)), 180.0) * 2.2 + pow(saturate(dot(n, h)), 24.0) * 0.12;
                color += mainLight.color * spec * shadow;
                // kıyı köpüğü: kıyıya paralel kayan bantlar
                half shore = saturate(i.color.a);
                half bands = 0.5 + 0.5 * sin(shore * 18.0 - t * 1.6 + g.x * 2.0);
                half foam = saturate(shore * shore * (0.55 + 0.45 * bands) * 1.4);
                color = lerp(color, (mainLight.color * shadow + TaxiAmbient(half3(0, 1, 0))) * 0.9, foam * 0.75);
                // gece: şehir ışıklarının denizdeki parıltısı (hafif sıcak ton)
                color += _TaxiWindowColor.rgb * _TaxiNight * 0.04 * (0.5 + 0.5 * sin(i.positionWS.x * 0.9 + t)) * (1.0 - depth * 0.5);
                color = MixFog(color, i.fogFactor);
                return half4(color, 1.0);
            }
            ENDHLSL
        }
    }
}
