// 自動生成: Noodle Shader — このファイルは直接編集しないでください
// グラフ: Packages/io.github.sakusaku-ffffff.noodle-shader/NodeEditor/Samples/BN_PrincipledSample.asset
// GraphGUID: d8f053593c868624f8b9c29ddbc5f014
// BNLibVersion: 3
Shader "NoodleShader/Nodes/BN_PrincipledSample"
{
    Properties
    {

        [Header(Blender Port)]
        [HideInInspector] _Cutoff ("Clip Threshold", Range(0, 1)) = 0.5
        [HideInInspector] _BN_OutlineScale ("Outline Width Scale", Float) = 1
        [Enum(World,0,Auto,1,Cubemap,2)] _BN_EnvMode ("環境光 (World / 暗いときキューブマップ / キューブマップ)", Float) = 1
        [NoScaleOffset] _BN_EnvCube ("環境キューブマップ（Blender のワールドの代わり）", Cube) = "" {}
        _BN_EnvIntensity ("キューブマップの強さ", Float) = 1
        _BN_EnvRotation ("キューブマップの回転", Range(0, 360)) = 0
        _BN_EnvAutoThreshold ("Auto: 暗いワールドとみなす明るさ", Range(0.001, 0.5)) = 0.05
        _BN_LightMin ("ライトの明るさの下限", Range(0, 1)) = 0.05
        _BN_LightMax ("ライトの明るさの上限（受ける光の合計）", Range(0, 10)) = 1
        [ToggleUI] _BN_LimitReflection ("反射にも明るさの上限をかける", Float) = 1
        [Enum(Add,0,Max,4)] _BN_AddLightMode ("追加ライトの合成 (Add 加算 / Max 明るい方)", Float) = 4
        [HideInInspector] _BN_LightmapIntensity ("Lightmap Intensity", Float) = 1
        [HideInInspector] _BN_LightmapBypassClamp ("Lightmap Bypasses Light Max", Float) = 1
        [HideInInspector] _BN_LightmapSpecular ("Directional Lightmap Specular", Float) = 0
        _BN_SpecOcclusion ("鏡面オクルージョン（地平線）", Range(0, 1)) = 0
        _BN_BoundsMin ("生成座標の範囲（最小, Blender 座標）", Vector) = (-1, -1, -1, 0)
        _BN_BoundsMax ("生成座標の範囲（最大, Blender 座標）", Vector) = (1, 1, 1, 0)
        [HideInInspector] _MainTex ("Fallback Texture", 2D) = "white" {}
        [HideInInspector] _Color ("Fallback Color", Color) = (1, 1, 1, 1)
        [HideInInspector] _N1_Base_Color ("N1 Base Color", Vector) = (0.8, 0.8, 0.8, 1.0)
        [HideInInspector] _N1_Metallic ("N1 Metallic", Float) = 0.0
        [HideInInspector] _N1_Roughness ("N1 Roughness", Float) = 0.5
        [HideInInspector] _N1_IOR ("N1 IOR", Float) = 1.5
        [HideInInspector] _N1_Alpha ("N1 Alpha", Float) = 1.0
        [HideInInspector] _N1_Specular_IOR_Level ("N1 Specular IOR Level", Float) = 0.5
        [HideInInspector] _N1_Specular_Tint ("N1 Specular Tint", Vector) = (1.0, 1.0, 1.0, 1.0)
        [HideInInspector] _N1_Transmission_Weight ("N1 Transmission Weight", Float) = 0.0
        [HideInInspector] _N1_Coat_Weight ("N1 Coat Weight", Float) = 0.0
        [HideInInspector] _N1_Coat_Roughness ("N1 Coat Roughness", Float) = 0.03
        [HideInInspector] _N1_Coat_IOR ("N1 Coat IOR", Float) = 1.5
        [HideInInspector] _N1_Coat_Tint ("N1 Coat Tint", Vector) = (1.0, 1.0, 1.0, 1.0)
        [HideInInspector] _N1_Sheen_Weight ("N1 Sheen Weight", Float) = 0.0
        [HideInInspector] _N1_Sheen_Roughness ("N1 Sheen Roughness", Float) = 0.5
        [HideInInspector] _N1_Sheen_Tint ("N1 Sheen Tint", Vector) = (1.0, 1.0, 1.0, 1.0)
        [HideInInspector] _N1_Emission_Color ("N1 Emission Color", Vector) = (1.0, 1.0, 1.0, 1.0)
        [HideInInspector] _N1_Emission_Strength ("N1 Emission Strength", Float) = 0.0
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" "VRCFallback"="Toon" }

        CGINCLUDE
        #define BN_RENDER_OPAQUE 1
        #include "UnityCG.cginc"
        #include "AutoLight.cginc"
        #include "Lighting.cginc"
        #include "Packages/io.github.sakusaku-ffffff.noodle-shader/NodeEditor/Shaders/BNLighting.cginc"
        #include "Packages/io.github.sakusaku-ffffff.noodle-shader/NodeEditor/Shaders/BNProcedural.cginc"
        #include "Packages/io.github.sakusaku-ffffff.noodle-shader/NodeEditor/Shaders/BNExtra.cginc"

        float4 _N1_Base_Color;
        float _N1_Metallic;
        float _N1_Roughness;
        float _N1_IOR;
        float _N1_Alpha;
        float _N1_Specular_IOR_Level;
        float4 _N1_Specular_Tint;
        float _N1_Transmission_Weight;
        float _N1_Coat_Weight;
        float _N1_Coat_Roughness;
        float _N1_Coat_IOR;
        float4 _N1_Coat_Tint;
        float _N1_Sheen_Weight;
        float _N1_Sheen_Roughness;
        float4 _N1_Sheen_Tint;
        float4 _N1_Emission_Color;
        float _N1_Emission_Strength;

        float4 BN_EvalSurface(BNInput IN, BNLightCtx L)
        {
            // Principled BSDF (N1)
            BNPrincipled pN1 = (BNPrincipled)0;
            pN1.baseColor = (_N1_Base_Color).rgb;
            pN1.metallic = _N1_Metallic;
            pN1.roughness = _N1_Roughness;
            pN1.ior = _N1_IOR;
            pN1.alpha = _N1_Alpha;
            pN1.N = BN_NORMAL_UNLINKED;
            pN1.specularIorLevel = _N1_Specular_IOR_Level;
            pN1.specularTint = (_N1_Specular_Tint).rgb;
            pN1.transmission = _N1_Transmission_Weight;
            pN1.coatWeight = _N1_Coat_Weight;
            pN1.coatRoughness = _N1_Coat_Roughness;
            pN1.coatIor = _N1_Coat_IOR;
            pN1.coatTint = (_N1_Coat_Tint).rgb;
            pN1.coatN = BN_NORMAL_UNLINKED;
            pN1.sheenWeight = _N1_Sheen_Weight;
            pN1.sheenRoughness = _N1_Sheen_Roughness;
            pN1.sheenTint = (_N1_Sheen_Tint).rgb;
            pN1.emissionColor = (_N1_Emission_Color).rgb;
            pN1.emissionStrength = _N1_Emission_Strength;
            pN1.diffuseRoughness = 0.0;
            pN1.anisotropic = 0.0;
            pN1.anisotropicRotation = 0.0;
            pN1.T = IN.T;
            pN1.thinFilmThickness = 0.0;
            pN1.thinFilmIor = 1.33;
            pN1.subsurfaceWeight = 0.0;
            pN1.subsurfaceRadius = float3(0.0, 0.0, 0.0);
            pN1.subsurfaceScale = 0.0;
            pN1.subsurfaceAniso = 0.0;
            BNClosure nN1_BSDF = bn_bsdf_principled(IN, L, pN1);
            BNClosure bn_surface = nN1_BSDF;
            return bn_shader_to_rgb(bn_surface);
        }

        float BN_EvalOutlineWidth(BNInput IN)
        {
            return max(0.0, 0.0);
        }

        float4 BN_EvalOutlineColor(BNInput IN, BNLightCtx L)
        {
            return float4(0.0, 0.0, 0.0, 1.0);
        }
        ENDCG

        Pass
        {
            Name "FORWARD"
            Tags { "LightMode"="ForwardBase" }
            Cull Back
            CGPROGRAM
            #pragma target 5.0
            #pragma vertex bn_vert
            #pragma fragment bn_frag
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma skip_variants LIGHTMAP_ON DYNAMICLIGHTMAP_ON DIRLIGHTMAP_COMBINED LIGHTMAP_SHADOW_MIXING SHADOWS_SHADOWMASK
            #define BN_PASS_BASE 1
            #include "Packages/io.github.sakusaku-ffffff.noodle-shader/NodeEditor/Shaders/BNPass.cginc"
            ENDCG
        }

        Pass
        {
            Name "FORWARD_DELTA"
            Tags { "LightMode"="ForwardAdd" }
            Cull Back
            Blend One One
            BlendOp [_BN_AddLightMode]
            ZWrite Off
            CGPROGRAM
            #pragma target 5.0
            #pragma vertex bn_vert
            #pragma fragment bn_frag
            #pragma multi_compile_fwdadd_fullshadows
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma skip_variants LIGHTMAP_ON DYNAMICLIGHTMAP_ON DIRLIGHTMAP_COMBINED LIGHTMAP_SHADOW_MIXING SHADOWS_SHADOWMASK
            #define BN_PASS_ADD 1
            #include "Packages/io.github.sakusaku-ffffff.noodle-shader/NodeEditor/Shaders/BNPass.cginc"
            ENDCG
        }

        Pass
        {
            Name "SHADOWCASTER"
            Tags { "LightMode"="ShadowCaster" }
            Cull Back
            CGPROGRAM
            #pragma target 5.0
            #pragma vertex bn_vert_shadow
            #pragma fragment bn_frag_shadow
            #pragma multi_compile_shadowcaster
            #pragma multi_compile_instancing
            #pragma skip_variants LIGHTMAP_ON DYNAMICLIGHTMAP_ON DIRLIGHTMAP_COMBINED LIGHTMAP_SHADOW_MIXING SHADOWS_SHADOWMASK
            #define BN_PASS_SHADOW 1
            #include "Packages/io.github.sakusaku-ffffff.noodle-shader/NodeEditor/Shaders/BNPass.cginc"
            ENDCG
        }
    }
    CustomEditor "NoodleShader.NodeEditor.BNMaterialGUI"
}
