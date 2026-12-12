// 用同一组粒子顶点流绘制立体主焰、放射尖芒、亮芯、火星与烟团。
Shader "SDC/Particles/Stylized Muzzle"
{
    Properties
    {
        [KeywordEnum(Radial, Flame, Core, Spark, Smoke)] _Layer("Layer", Float) = 0
        [HDR] _Hot("Hot center", Color) = (1.8, 1.55, 1.05, 1)
        [HDR] _Gold("Middle band", Color) = (1.3, 0.68, 0.04, 1)
        [HDR] _Edge("Outer band", Color) = (1, 0.12, 0.012, 1)
        _Opacity("Opacity", Range(0, 1)) = 1
        _Spikes("Radial spike count", Range(3, 12)) = 7
        _Sharpness("Radial spike sharpness", Range(1, 6)) = 2.5
        _Breakup("Edge breakup", Range(0, 1)) = 0.65
        [Enum(UnityEngine.Rendering.CullMode)] _Cull("Cull", Float) = 0
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Name "Muzzle"
            Tags { "LightMode"="SRPDefaultUnlit" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma shader_feature_local _LAYER_RADIAL _LAYER_FLAME _LAYER_CORE _LAYER_SPARK _LAYER_SMOKE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Hot, _Gold, _Edge;
                float _Opacity, _Spikes, _Sharpness, _Breakup;
                float _Layer, _Cull;
            CBUFFER_END

            // 自定义顶点流按 UV、AgePercent、StableRandomX 的顺序填满 TEXCOORD0。
            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
                float4 particle : TEXCOORD0;
            };

            // 主焰额外携带各切面的朝向，其他层只需要粒子自身的数据。
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 particle : TEXCOORD0;
                half4 color : COLOR;
                #if defined(_LAYER_FLAME)
                    half facing : TEXCOORD1;
                #endif
            };

            // 将粒子顶点投影到屏幕，主焰的掠射面在片元阶段着上橙色。
            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 positionWS = TransformObjectToWorld(input.positionOS);
                output.positionCS = TransformWorldToHClip(positionWS);
                output.particle = input.particle;
                output.color = input.color;
                #if defined(_LAYER_FLAME)
                    half3 normalWS = TransformObjectToWorldNormal(input.normalOS);
                    output.facing = abs(dot(normalWS, GetWorldSpaceNormalizeViewDir(positionWS)));
                #endif
                return output;
            }

            // 用整数格点生成可复现的噪声值，避免依赖纹理和全局时间。
            float CellHash(float2 cell)
            {
                float3 h = frac(cell.xyx * float3(0.1031, 0.1030, 0.0973));
                h += dot(h, h.yzx + 33.33);
                return frac((h.x + h.y) * h.z);
            }

            // 双线性插值相邻格点，让每个粒子的形状随年龄连续变化。
            float Noise(float2 p)
            {
                float2 cell = floor(p);
                float2 t = frac(p);
                t = t * t * (3.0 - 2.0 * t);
                float a = lerp(CellHash(cell), CellHash(cell + float2(1, 0)), t.x);
                float b = lerp(CellHash(cell + float2(0, 1)), CellHash(cell + 1.0), t.x);
                return lerp(a, b, t.y);
            }

            // 用屏幕像素宽度平滑色块边界，保留小尺寸下的尖角。
            float Inside(float distanceToEdge)
            {
                float width = clamp(fwidth(distanceToEdge), 0.002, 0.35);
                return saturate(0.5 - distanceToEdge / width);
            }

            // 从中心到边缘依次铺亮白、金黄和橙红三层色块。
            half3 FireBands(float radius)
            {
                half3 outer = lerp(_Edge.rgb, _Gold.rgb, Inside(radius - 0.72));
                return lerp(outer, _Hot.rgb, Inside(radius - 0.38));
            }

            // 按极角划分尖芒，每个扇区独立取长度，整发仅使用一份稳定随机值。
            float StarDistance(float2 p, float seed, float age)
            {
                float count = round(_Spikes);
                float angle = atan2(p.y, p.x + 0.00001) / TWO_PI;
                float sector = frac(angle + seed + 0.5) * count;
                float ray = 1.0 - abs(frac(sector) * 2.0 - 1.0);
                float reach = 1.0 - 0.46 * _Breakup * CellHash(float2(floor(sector), seed * 97.0));
                float radius = 0.21 + 0.74 * reach * pow(saturate(ray), _Sharpness);
                float erosion = Noise(p * 5.0 + seed * 37.0 + age) - 0.5;
                return length(p) / radius + _Breakup * erosion * (0.16 + age * 0.62);
            }

            // 输出预乘透明色，主焰越靠近尖端越先破碎，烟团稍晚显现。
            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.particle.xy;
                float2 p = uv * 2.0 - 1.0;
                float age = saturate(input.particle.z);
                float seed = input.particle.w;
                float fade = 1.0 - smoothstep(0.48, 1.0, age);
                half3 color;
                float alpha;

                #if defined(_LAYER_FLAME)
                    // U 绕每一瓣一周，V 从各自根部到尖端，周期采样消除接缝。
                    float2 ring = float2(cos(uv.x * TWO_PI), sin(uv.x * TWO_PI));
                    float n = Noise(ring * 1.5 + float2(seed * 41.0, uv.y * 5.0 - age * 1.6));
                    float chipped = (n - 0.5) * _Breakup;
                    float heat = uv.y * 0.76 + (1.0 - input.facing) * 0.43 + chipped * 0.48;
                    color = FireBands(heat + age * 0.22);
                    float erosion = smoothstep(0.25, 1.0, age);
                    alpha = Inside(uv.y - 1.05 + erosion * (1.05 + chipped * 1.8)) * fade;
                #elif defined(_LAYER_CORE)
                    float d = length(p);
                    float hot = Inside(d - 0.44);
                    color = lerp(_Gold.rgb, _Hot.rgb, hot);
                    alpha = (hot + (1.0 - hot) * 0.55 * saturate(1.0 - d)) * fade;
                #elif defined(_LAYER_SPARK)
                    float d = abs(p.x) + abs(p.y);
                    color = lerp(_Gold.rgb, _Hot.rgb, Inside(d - 0.48) * (1.0 - age));
                    alpha = Inside(d - 0.97) * fade;
                #elif defined(_LAYER_SMOKE)
                    float2 drift = float2(seed * 39.0, -age * 1.2);
                    float n = Noise(p * 2.4 + drift);
                    float wisps = Noise(p * 5.6 + drift + seed * 7.0);
                    float d = length(p) + _Breakup * (0.41 * (n - 0.5) + 0.19 * (wisps - 0.5));
                    float dissolve = smoothstep(0.45, 1.0, age);
                    color = lerp(_Edge.rgb, _Gold.rgb, Inside(d + p.y * 0.22 - 0.46));
                    alpha = Inside(d - 0.72 + dissolve * (0.45 + 0.42 * wisps));
                    alpha *= smoothstep(0.02, 0.18, age) * (1.0 - smoothstep(0.22, 1.0, age));
                #else
                    float d = StarDistance(p, seed, age) + age * age * 0.48;
                    color = FireBands(d);
                    alpha = Inside(d - 1.0) * fade;
                #endif

                alpha *= input.color.a * _Opacity;
                return half4(color * input.color.rgb * alpha, alpha);
            }
            ENDHLSL
        }
    }
}
