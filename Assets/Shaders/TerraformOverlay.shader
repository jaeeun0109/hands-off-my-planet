// Green (terraformed) and brown (attacked) ground drawn over the terrain tiles.
// Used as an extra material on each terrain tile, so it follows the tile mesh (also where it was dug).
// _Mask covers the map from above: R = green, G = brown (0..1, bilinear). _MaskRect = (xMin, zMin, 1/width, 1/depth).
Shader "HandsOffMyPlanet/TerraformOverlay"
{
    Properties
    {
        [NoScaleOffset] _Mask ("Mask (R green, G brown)", 2D) = "black" {}
        _MaskRect ("Mask rect (xMin, zMin, 1/w, 1/d)", Vector) = (0, 0, 0.01, 0.01)
        _GrassTex ("Grass texture (tile UV, like the ground top)", 2D) = "white" {}
        [Toggle] _UseGrassTex ("Use grass texture", Float) = 0
        _GrassColor ("Grass", Color) = (0.33, 0.58, 0.22, 1)
        _GrassDark ("Grass dark", Color) = (0.22, 0.45, 0.15, 1)
        _EdgeColor ("Grass edge", Color) = (0.55, 0.50, 0.22, 1)
        [Toggle] _ScarReveal ("Attacked = orange ground shows (off = brown)", Float) = 1
        _BrownColor ("Attacked ground", Color) = (0.40, 0.26, 0.14, 1)
        _BrownDark ("Attacked ground dark", Color) = (0.27, 0.17, 0.09, 1)
        _NoiseScale ("Pattern size (1/m)", Float) = 0.35
        _EdgeWobble ("Edge wobble", Range(0, 0.4)) = 0.18
        _EdgeWidth ("Edge band", Range(0, 0.5)) = 0.3
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent-20" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "TerraformOverlay"
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Offset -1, -1
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_Mask); SAMPLER(sampler_Mask);
            TEXTURE2D(_GrassTex); SAMPLER(sampler_GrassTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _MaskRect;
                float4 _GrassTex_ST;
                float _UseGrassTex;
                half4 _GrassColor, _GrassDark, _EdgeColor, _BrownColor, _BrownDark;
                float _NoiseScale, _EdgeWobble, _EdgeWidth, _ScarReveal;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = v.uv * _GrassTex_ST.xy + _GrassTex_ST.zw;
                return o;
            }

            float hash21(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }
            float vnoise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                float2 u = f * f * (3 - 2 * f);
                return lerp(lerp(hash21(i), hash21(i + float2(1, 0)), u.x),
                            lerp(hash21(i + float2(0, 1)), hash21(i + float2(1, 1)), u.x), u.y);
            }
            float fbm(float2 p) { return vnoise(p) * 0.6 + vnoise(p * 2.7 + 17.1) * 0.3 + vnoise(p * 6.1 + 3.7) * 0.1; }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 uv = (i.positionWS.xz - _MaskRect.xy) * _MaskRect.zw;
                half2 m = SAMPLE_TEXTURE2D(_Mask, sampler_Mask, uv).rg;
                if (max(m.r, m.g) < 0.02) discard;

                float2 p = i.positionWS.xz * _NoiseScale;
                float n = fbm(p);
                float wob = (fbm(p * 0.45 + 31.0) - 0.5) * 2.0 * _EdgeWobble;   // ragged, not perfectly round edges

                // green cover with a dry yellowish band at its edge
                float g = smoothstep(0.3 + wob, 0.5 + wob, m.r);
                float edge = g * (1 - smoothstep(0.5 + wob, 0.5 + wob + _EdgeWidth, m.r));
                half3 grass = lerp(_GrassDark.rgb, _GrassColor.rgb, n);
                grass = lerp(grass, _EdgeColor.rgb, edge * 0.85);
                // the team's low-poly green texture, laid out like the orange ground top
                if (_UseGrassTex > 0.5) grass = SAMPLE_TEXTURE2D(_GrassTex, sampler_GrassTex, i.uv).rgb;

                // attacked ground: _ScarReveal 1 = the green is torn away and the orange Mars ground shows again,
                // 0 = painted brown dirt instead
                float b = smoothstep(0.35 + wob, 0.5 + wob, m.g);
                half3 dirt = lerp(_BrownDark.rgb, _BrownColor.rgb, fbm(p * 1.7 + 9.0));
                half3 albedo = lerp(grass, dirt, b * (1 - _ScarReveal));
                float a = lerp(saturate(max(g, b)), g * (1 - b), _ScarReveal);
                if (a < 0.01) discard;

                float3 nrm = normalize(i.normalWS);
                Light light = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half3 lit = light.color * saturate(dot(nrm, light.direction)) * light.shadowAttenuation + SampleSH(nrm);
                return half4(albedo * lit, a);
            }
            ENDHLSL
        }
    }
}
