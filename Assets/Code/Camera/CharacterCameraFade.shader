Shader "Hidden/SDC/CharacterCameraFade"
{
    // 与现有两款战斗外观的 URP Lit 材质同名，绑定时沿用贴图、色彩和渲染状态。
    Properties
    {
        [MainTexture] _BaseMap("Albedo", 2D) = "white" {}
        [MainColor] _BaseColor("Color", Color) = (1,1,1,1)
        _Cutoff("Alpha Cutoff", Range(0,1)) = 0.5
        _Smoothness("Smoothness", Range(0,1)) = 0.5
        _Metallic("Metallic", Range(0,1)) = 0
        _SpecColor("Specular", Color) = (0.2,0.2,0.2,1)
        [Normal] _BumpMap("Normal Map", 2D) = "bump" {}
        _BumpScale("Normal Scale", Float) = 1
        [HDR] _EmissionColor("Emission", Color) = (0,0,0,0)
        _EmissionMap("Emission Map", 2D) = "white" {}
        _Surface("Surface", Float) = 0
        _Cull("Cull", Float) = 2
        _SrcBlend("Source", Float) = 1
        _DstBlend("Destination", Float) = 0
        _SrcBlendAlpha("Source Alpha", Float) = 1
        _DstBlendAlpha("Destination Alpha", Float) = 0
        _ZWrite("Depth Write", Float) = 1
        _AlphaToMask("Alpha To Coverage", Float) = 0
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "UniversalMaterialType" = "Lit" }
        Cull [_Cull]

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Random.hlsl"

        // 相机级全局开关，不写入材质属性或 UnityPerMaterial。
        float _SDCCharacterCameraFade;

        // 以屏高计准星半径，以米计镜头前的深度。只裁掉确实占据这些像素的本机蒙皮。
        void ClipCameraOcclusion(float4 positionCS)
        {
            if (_SDCCharacterCameraFade < 0.5) return;
            float2 size = GetScaledScreenParams().xy;
            float radius = length(positionCS.xy - size * 0.5) / size.y;
            float depth = LinearEyeDepth(positionCS.z, _ZBufferParams);
            float visible = min(smoothstep(0.018, 0.06, radius), smoothstep(0.16, 0.50, depth));

            // 固定像素阈值让发片、皮肤和各预处理通道同时透出，避免层叠变暗或逐帧闪动。
            float threshold = InterleavedGradientNoise(floor(positionCS.xy), 0);
            clip(visible - lerp(0.001, 0.999, threshold));
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForwardOnly" }
            Blend [_SrcBlend] [_DstBlend], [_SrcBlendAlpha] [_DstBlendAlpha]
            ZWrite [_ZWrite]
            AlphaToMask [_AlphaToMask]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex LitPassVertex
            #pragma fragment FadeLit

            // 材质副本在运行时生成，显式保留人偶及照小兔所用的本地变体。
            #pragma multi_compile_local _ _NORMALMAP
            #pragma multi_compile_local_fragment _ _ALPHATEST_ON _SURFACE_TYPE_TRANSPARENT
            #pragma multi_compile_local_fragment _ _ALPHAPREMULTIPLY_ON
            #pragma multi_compile_local_fragment _ _EMISSION
            #pragma multi_compile_local_fragment _ _SPECULARHIGHLIGHTS_OFF
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl"

            void FadeLit(Varyings input, out half4 color : SV_Target0)
            {
                ClipCameraOcclusion(input.positionCS);
                LitPassFragment(input, color);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DepthOnlyVertex
            #pragma fragment FadeDepth
            #pragma multi_compile_local _ _ALPHATEST_ON
            #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl"

            half FadeDepth(Varyings input) : SV_Target
            {
                ClipCameraOcclusion(input.positionCS);
                return DepthOnlyFragment(input);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DepthNormalsVertex
            #pragma fragment FadeNormals
            #pragma multi_compile_local _ _ALPHATEST_ON
            #pragma multi_compile_local _ _NORMALMAP
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitDepthNormalsPass.hlsl"

            void FadeNormals(Varyings input, out half4 normal : SV_Target0)
            {
                ClipCameraOcclusion(input.positionCS);
                DepthNormalsFragment(input, normal);
            }
            ENDHLSL
        }

        // 光源仍投射完整角色阴影，只执行原材质自身的透明裁剪。
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ColorMask 0

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment
            #pragma multi_compile_local _ _ALPHATEST_ON
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl"
            ENDHLSL
        }
    }
}
