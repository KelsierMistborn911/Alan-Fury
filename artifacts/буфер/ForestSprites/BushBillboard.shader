// Кусты-билборды для SpriteVegetationPlacer (streaming): ветер + прогиб от игрока, GPU Instancing.
// Квад уже повёрнут по камере самим плейсером, поэтому вершины двигаем в мировом пространстве.
// Положение игрока читаем из ГЛОБАЛЬНОГО вектора _BushPlayerPos (ставит SpriteVegetationPlacer раз в кадр) —
// не в Properties и не в CBUFFER, иначе значение материала перекроет глобальное.
Shader "Nature/BushBillboard"
{
    Properties
    {
        [MainTexture] _BaseMap ("Sprite", 2D) = "white" {}
        _Color ("Tint", Color) = (0.95, 1.12, 0.95, 1)
        _Brightness ("Brightness", Range(0.2, 2.5)) = 1.15
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.5
        _LightInfluence ("Light Influence", Range(0, 1)) = 1
        _WindStrength ("Wind Strength (m)", Range(0, 0.6)) = 0.10
        _WindSpeed ("Wind Speed", Range(0, 4)) = 0.9
        _PushRadius ("Push Radius (m)", Range(0.2, 6)) = 1.8
        _PushStrength ("Push Strength (m)", Range(0, 2)) = 0.55
        _PushDip ("Push Dip (bow down)", Range(0, 1)) = 0.25
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "TransparentCutout"
            "Queue" = "AlphaTest"
        }

        Cull Off
        ZWrite On
        ZTest LEqual

        Pass
        {
            Name "BushBillboard"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _Color;
                float _Brightness;
                float _Cutoff;
                float _LightInfluence;
                float _WindStrength;
                float _WindSpeed;
                float _PushRadius;
                float _PushStrength;
                float _PushDip;
            CBUFFER_END

            // глобально, вне CBUFFER: xyz = позиция игрока в мире
            float4 _BushPlayerPos;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half fogCoord : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);

                float3 pos = TransformObjectToWorld(v.positionOS.xyz);
                float3 root = TransformObjectToWorld(float3(0, 0, 0)); // пятка куста
                // низ квада (y=0) стоит на месте, верх (y>0) качается: tip = 0 или 1
                float tip = v.positionOS.y > 0.001 ? 1.0 : 0.0;

                // «вправо» относительно камеры (квад смотрит в камеру)
                float3 camRight = normalize(UNITY_MATRIX_V[0].xyz);

                // постоянный лёгкий ветер: sin(время) * сила * tip, фаза от позиции куста
                float phase = dot(root.xz, float2(0.17, 0.13));
                pos += camRight * (sin(_Time.y * _WindSpeed + phase) * _WindStrength * tip);

                // игрок рядом: отталкивание от _BushPlayerPos, сильнее у верха
                float2 d = root.xz - _BushPlayerPos.xz;
                float pdSq = dot(d, d);
                float r = max(_PushRadius, 0.05);
                if (pdSq < r * r && pdSq > 0.000001)
                {
                    float pd = sqrt(pdSq);
                    float k = 1.0 - pd / r;
                    k = k * k * tip * _PushStrength;
                    pos.xz += (d / pd) * k;
                    pos.y -= k * _PushDip;
                }

                o.positionCS = TransformWorldToHClip(pos);
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                o.fogCoord = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv);
                clip(tex.a - _Cutoff);

                // мягкий свет: ambient + главный свет (half-lambert по «вверх»), как у соседних спрайтов
                Light mainLight = GetMainLight();
                half3 lit = SampleSH(half3(0, 1, 0)) + mainLight.color * (0.5h + 0.5h * mainLight.direction.y);
                lit = lerp(half3(1, 1, 1), lit, _LightInfluence);

                half3 col = tex.rgb * _Color.rgb * _Brightness * lit;
                col = MixFog(col, i.fogCoord);
                return half4(col, 1);
            }
            ENDHLSL
        }
    }
    FallBack Off
}