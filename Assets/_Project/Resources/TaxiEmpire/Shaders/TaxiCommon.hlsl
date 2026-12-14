#ifndef TAXI_COMMON_INCLUDED
#define TAXI_COMMON_INCLUDED

// Ortak aydınlatma: ana ışık (gölgeli), yarım küre ortam ışığı, hafif sarmal (wrap) diffuse ve Blinn-Phong parlama.
// Global değerler DayNightController tarafından her kare ayarlanır.

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

float4 _TaxiAmbientSky;      // rgb: gökyüzü ortam rengi (doğrusal)
float4 _TaxiAmbientGround;   // rgb: zemin ortam rengi (doğrusal)
float4 _TaxiWindowColor;     // rgb: gece pencere ışığı, a: yoğunluk
float  _TaxiNight;           // 0 gündüz .. 1 gece
float  _TaxiWetness;         // 0..1 yağmur ıslaklığı (ileride)
float4 _TaxiDistrictTint[8]; // rgb çarpan, a: gri tonlama (kilitli bölgeler)

half3 TaxiSrgbToLinear(half3 c)
{
    return c * (c * (c * 0.305306011 + 0.682171111) + 0.012522878);
}

half3 TaxiAmbient(half3 normalWS)
{
    half t = saturate(normalWS.y * 0.5 + 0.5);
    return lerp(_TaxiAmbientGround.rgb, _TaxiAmbientSky.rgb, t);
}

half3 TaxiDistrictTint(half3 color, float districtId)
{
    int d = clamp((int)(districtId + 0.5), 0, 7);
    float4 tint = _TaxiDistrictTint[d];
    half lum = dot(color, half3(0.299, 0.587, 0.114));
    half3 grey = lerp(color, lum.xxx, tint.a);
    return grey * tint.rgb;
}

half3 TaxiLight(half3 albedo, float3 positionWS, half3 normalWS, float3 viewDirWS, half specular, half smoothness, half shadowOn)
{
    float4 shadowCoord = TransformWorldToShadowCoord(positionWS);
    Light mainLight = GetMainLight(shadowCoord);
    half shadow = lerp(1.0, mainLight.shadowAttenuation, shadowOn);
    half ndl = dot(normalWS, mainLight.direction);
    half wrap = saturate((ndl + 0.2) / 1.2);
    half3 direct = mainLight.color * (wrap * shadow * mainLight.distanceAttenuation);
    half3 color = albedo * (direct + TaxiAmbient(normalWS));
    if (specular > 0.001)
    {
        half3 h = SafeNormalize(mainLight.direction + viewDirWS);
        half power = exp2(10.0 * smoothness + 1.0);
        half s = pow(saturate(dot(normalWS, h)), power) * specular * shadow * saturate(ndl * 4.0);
        color += mainLight.color * s;
        // gökyüzü yansıması (cam ve boya için): bakış açısına göre fresnel
        half fres = pow(1.0 - saturate(dot(normalWS, viewDirWS)), 4.0) * specular;
        color += _TaxiAmbientSky.rgb * fres * 0.6;
    }
    return color;
}

// Gölge geçişi için konum (URP ShadowCasterPass ile aynı mantık)
float3 _LightDirection;
float3 _LightPosition;

float4 TaxiShadowPositionCS(float3 positionWS, float3 normalWS)
{
#if _CASTING_PUNCTUAL_LIGHT_SHADOW
    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
#else
    float3 lightDirectionWS = _LightDirection;
#endif
    float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
    positionCS = ApplyShadowClamping(positionCS);
    return positionCS;
}

float TaxiHash12(float2 p)
{
    float3 p3 = frac(float3(p.xyx) * 0.1031);
    p3 += dot(p3, p3.yzx + 33.33);
    return frac((p3.x + p3.y) * p3.z);
}

#endif
