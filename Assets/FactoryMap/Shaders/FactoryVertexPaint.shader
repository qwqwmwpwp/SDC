// 工厂地图的三层表面使用顶点色和高度贴图混合各层反照率。
Shader "Factory/Vertex Paint"
{
    Properties
    {
        _BaseMap("Base", 2D) = "white" {}
        _Layer1("Second layer", 2D) = "white" {}
        _Layer2("Third layer", 2D) = "white" {}
        [NoScaleOffset] _Mask("Layer mask", 2D) = "white" {}
        _Tint0("Base tint (linear)", Vector) = (1,1,1,1)
        _Tint1("Second tint (linear)", Vector) = (1,1,1,1)
        _Tint2("Third tint (linear)", Vector) = (1,1,1,1)
        _Exponent("Blend exponent", Float) = 1
        [HideInInspector] _Cull("Cull", Float) = 0
        [HideInInspector] _ZWrite("Depth write", Float) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Name "Forward"
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull [_Cull]
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile _ _FORWARD_PLUS
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_Layer1); SAMPLER(sampler_Layer1);
            TEXTURE2D(_Layer2); SAMPLER(sampler_Layer2);
            TEXTURE2D(_Mask); SAMPLER(sampler_Mask);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST, _Layer1_ST, _Layer2_ST;
                float4 _Tint0, _Tint1, _Tint2;
                float _Exponent;
            CBUFFER_END
            struct Attributes
            {
                float4 position : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
            };
            struct Varyings
            {
                float4 clipPosition : SV_POSITION;
                float3 worldPosition : TEXCOORD0;
                half3 normal : TEXCOORD1;
                float2 uv : TEXCOORD2;
                half3 color : TEXCOORD3;
                half fog : TEXCOORD4;
                half3 vertexLight : TEXCOORD5;
            };
            // 保留原始 UV 与线性顶点色，并计算 URP 光照所需的空间位置。
            Varyings Vert(Attributes input)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(input.position.xyz);
                o.clipPosition = p.positionCS;
                o.worldPosition = p.positionWS;
                o.normal = TransformObjectToWorldNormal(input.normal);
                o.color = input.color.rgb;
                o.uv = input.uv;
                o.fog = ComputeFogFactor(p.positionCS.z);
                o.vertexLight = VertexLighting(p.positionWS, o.normal);
                return o;
            }
            // 与源场景使用相同的高度归一化和零权重回退，再应用 URP 表面光照。
            half4 Frag(Varyings v, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC) : SV_Target
            {
                float3 weights = v.color * SAMPLE_TEXTURE2D(_Mask, sampler_Mask, v.uv).rgb;
                float peak = max(max(weights.r, weights.g), weights.b);
                weights = pow(max(weights / max(peak, 0.00001), 0.00001), _Exponent);
                weights = peak > 0.00001 ? weights / max(dot(weights, float3(1,1,1)), 0.00001) : float3(1,0,0);
                half3 c0 = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, TRANSFORM_TEX(v.uv, _BaseMap)).rgb * _Tint0.rgb;
                half3 c1 = SAMPLE_TEXTURE2D(_Layer1, sampler_Layer1, TRANSFORM_TEX(v.uv, _Layer1)).rgb * _Tint1.rgb;
                half3 c2 = SAMPLE_TEXTURE2D(_Layer2, sampler_Layer2, TRANSFORM_TEX(v.uv, _Layer2)).rgb * _Tint2.rgb;
                SurfaceData surface = (SurfaceData)0;
                surface.albedo = c0 * weights.x + c1 * weights.y + c2 * weights.z;
                surface.normalTS = half3(0,0,1);
                surface.smoothness = 0.2;
                surface.occlusion = 1;
                surface.alpha = 1;
                InputData inputData = (InputData)0;
                inputData.positionWS = v.worldPosition;
                inputData.normalWS = NormalizeNormalPerPixel(v.normal) * IS_FRONT_VFACE(face, 1.0, -1.0);
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(v.worldPosition);
                inputData.bakedGI = SampleSH(inputData.normalWS);
                inputData.vertexLighting = v.vertexLight;
                inputData.shadowCoord = TransformWorldToShadowCoord(v.worldPosition);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(v.clipPosition);
                inputData.shadowMask = half4(1,1,1,1);
                half4 result = UniversalFragmentPBR(inputData, surface);
                result.rgb = MixFog(result.rgb, v.fog);
                return result;
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}