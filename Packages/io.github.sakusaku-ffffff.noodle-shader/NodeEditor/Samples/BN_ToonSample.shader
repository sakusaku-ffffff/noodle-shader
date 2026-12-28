// 自動生成: Noodle Shader — このファイルは直接編集しないでください
// グラフ: Packages/io.github.sakusaku-ffffff.noodle-shader/NodeEditor/Samples/BN_ToonSample.asset
// GraphGUID: 2e932bd018b9b194781dc4a457a9e52a
// BNLibVersion: 3
Shader "NoodleShader/Nodes/BN_ToonSample"
{
    Properties
    {
        _EmissionStrength ("Emission Strength", Float) = 0.0
        _MatCapStrength ("MatCap Strength", Float) = 0.0
        [NoScaleOffset] _MainTex ("Main Texture (N2)", 2D) = "white" {}
        [HDR] _Color ("Main Color", Color) = (1.0, 1.0, 1.0, 1.0)
        [NoScaleOffset] _BumpMap ("Normal Map (N30)", 2D) = "white" {}
        [HDR] _RimColor ("Rim Color", Color) = (0.3810918, 0.3810918, 0.436627, 1.0)
        [NoScaleOffset] _MatCapTex ("MatCap (N20)", 2D) = "white" {}
        _OutlineWidth ("Outline Width", Float) = 0.08

        [Header(Blender Port)]
        [HideInInspector] _Cutoff ("Clip Threshold", Range(0, 1)) = 0.5
        _BN_OutlineScale ("アウトライン幅の倍率", Float) = 1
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
        [HideInInspector] _N13_Blend ("N13 Blend", Float) = 0.5
        [HideInInspector] _N14_From_Min ("N14 From Min", Float) = 0.68
        [HideInInspector] _N14_From_Max ("N14 From Max", Float) = 0.85
        [HideInInspector] _N14_To_Min ("N14 To Min", Float) = 0.0
        [HideInInspector] _N14_To_Max ("N14 To Max", Float) = 1.0
        [HideInInspector] _N12_Factor_Float ("N12 Factor_Float", Float) = 1.0
        [HideInInspector] _N9_Factor_Float ("N9 Factor_Float", Float) = 1.0
        [HideInInspector] _N4_Factor_Float ("N4 Factor_Float", Float) = 1.0
        [HideInInspector] _N8_ramp0 ("N8 #ramp0", Vector) = (0.5, 0.44, 0.62, 1.0)
        [HideInInspector] _N8_rampPos0 ("N8 #rampPos0", Float) = 0.0
        [HideInInspector] _N8_ramp1 ("N8 #ramp1", Vector) = (0.5, 0.44, 0.62, 1.0)
        [HideInInspector] _N8_rampPos1 ("N8 #rampPos1", Float) = 0.3
        [HideInInspector] _N8_ramp2 ("N8 #ramp2", Vector) = (1.0, 1.0, 1.0, 1.0)
        [HideInInspector] _N8_rampPos2 ("N8 #rampPos2", Float) = 0.36
        [HideInInspector] _N5_Color ("N5 Color", Vector) = (1.0, 1.0, 1.0, 1.0)
        [HideInInspector] _N5_Roughness ("N5 Roughness", Float) = 0.0
        [HideInInspector] _N31_Strength ("N31 Strength", Float) = 0.0
        [HideInInspector] _N11_Factor_Float ("N11 Factor_Float", Float) = 1.0
        [HideInInspector] _N19_Location ("N19 Location", Vector) = (0.5, 0.5, 0.0, 0.0)
        [HideInInspector] _N19_Rotation ("N19 Rotation", Vector) = (0.0, 0.0, 0.0, 0.0)
        [HideInInspector] _N19_Scale ("N19 Scale", Vector) = (0.5, 0.5, 1.0, 0.0)
        [HideInInspector] _N25_Strength ("N25 Strength", Float) = 1.0
        [HideInInspector] _N27_Factor_Float ("N27 Factor_Float", Float) = 1.0
        [HideInInspector] _N27_B_Color ("N27 B_Color", Vector) = (0.35, 0.3, 0.35, 1.0)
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

        float _EmissionStrength;
        float _MatCapStrength;
        float _N13_Blend;
        float _N14_From_Min;
        float _N14_From_Max;
        float _N14_To_Min;
        float _N14_To_Max;
        float _N12_Factor_Float;
        float _N9_Factor_Float;
        float _N4_Factor_Float;
        Texture2D _MainTex; SamplerState sampler_MainTex; float4 _MainTex_TexelSize;
        float4 _Color;
        float4 _N8_ramp0;
        float _N8_rampPos0;
        float4 _N8_ramp1;
        float _N8_rampPos1;
        float4 _N8_ramp2;
        float _N8_rampPos2;
        float4 _N5_Color;
        float _N5_Roughness;
        float _N31_Strength;
        Texture2D _BumpMap; SamplerState sampler_BumpMap; float4 _BumpMap_TexelSize;
        float _N11_Factor_Float;
        float4 _RimColor;
        Texture2D _MatCapTex; SamplerState sampler_MatCapTex; float4 _MatCapTex_TexelSize;
        SamplerState bn_trilinear_clamp_sampler;
        float4 _N19_Location;
        float4 _N19_Rotation;
        float4 _N19_Scale;
        float _N25_Strength;
        float _OutlineWidth;
        float _N27_Factor_Float;
        float4 _N27_B_Color;

        float4 BN_EvalSurface(BNInput IN, BNLightCtx L)
        {
            // Emission (N25)
            // Mix (N24)
            // Value (N23)
            // Mix (N22)
            // Value (N21)
            // Mix (N16)
            // Map Range (N14)
            // Layer Weight (N13)
            float nN13_Fresnel;
            float nN13_Facing;
            bn_layer_weight(_N13_Blend, IN.I, IN.N, IN.backfacing > 0.5, nN13_Fresnel, nN13_Facing);
            float nN14_Result = bn_map_range(0, nN13_Facing, _N14_From_Min, _N14_From_Max, _N14_To_Min, _N14_To_Max, 4.0, true);
            // Mix (N12)
            // Mix (N9)
            // Mix (N4)
            // Image Texture (N2)
            // Texture Coordinate (N1)
            float3 tN2_0 = float3(IN.uv0, 0.0);
            float4 tN2_1 = _MainTex.Sample(sampler_MainTex, tN2_0.xy);
            float4 nN2_Color = float4((tN2_1.rgb) * tN2_1.a, 1.0);
            // Color (N3)
            float4 nN4_Result_Color = float4(bn_mix_color(2, saturate(_N4_Factor_Float), (nN2_Color).rgb, (_Color).rgb), 1.0);
            // Color Ramp (N8)
            // RGB to BW (N7)
            // Shader to RGB (N6)
            // Diffuse BSDF (N5)
            // Normal Map (N31)
            // Image Texture (N30)
            float3 tN30_2 = float3(IN.uv0, 0.0);
            float4 tN30_3 = _BumpMap.Sample(sampler_BumpMap, tN30_2.xy);
            float4 nN30_Color = float4(tN30_3.rgb, 1.0);
            float3 nN31_Normal = bn_normal_map(IN, 0, nN30_Color, _N31_Strength);
            BNClosure nN5_BSDF = bn_bsdf_diffuse(IN, L, _N5_Color, _N5_Roughness, nN31_Normal);
            float4 tN6_4 = bn_shader_to_rgb(nN5_BSDF);
            float nN7_Val = bn_c2f(float4(tN6_4.rgb, 1.0));
            float tN8_5 = saturate(nN7_Val);
            float4 nN8_Color_rgba = _N8_ramp0;
            nN8_Color_rgba = lerp(nN8_Color_rgba, _N8_ramp1, saturate((tN8_5 - _N8_rampPos0) / max(_N8_rampPos1 - _N8_rampPos0, 1e-8)));
            nN8_Color_rgba = lerp(nN8_Color_rgba, _N8_ramp2, saturate((tN8_5 - _N8_rampPos1) / max(_N8_rampPos2 - _N8_rampPos1, 1e-8)));
            float4 nN9_Result_Color = float4(bn_mix_color(2, saturate(_N9_Factor_Float), (nN4_Result_Color).rgb, (float4(nN8_Color_rgba.rgb, 1.0)).rgb), 1.0);
            // Mix (N11)
            // Light Info (N10)
            float4 nN11_Result_Color = float4(saturate(bn_mix_color(1, saturate(_N11_Factor_Float), (float4(L.color, 1.0)).rgb, (bn_light_ambient(IN, L)).rgb)), 1.0);
            float4 nN12_Result_Color = float4(bn_mix_color(2, saturate(_N12_Factor_Float), (nN9_Result_Color).rgb, (nN11_Result_Color).rgb), 1.0);
            // Color (N15)
            float4 nN16_Result_Color = float4(bn_mix_color(1, saturate(nN14_Result), (nN12_Result_Color).rgb, (_RimColor).rgb), 1.0);
            // Image Texture (N20)
            // Mapping (N19)
            // Vector Transform (N17)
            // Geometry (N18)
            float3 nN17_Vector = bn_vector_transform(2, 0, 2, IN.N);
            float3 nN19_Vector = bn_mapping(0, nN17_Vector, _N19_Location.xyz, _N19_Rotation.xyz, _N19_Scale.xyz);
            float3 tN20_6 = nN19_Vector;
            float4 tN20_7 = _MatCapTex.Sample(bn_trilinear_clamp_sampler, tN20_6.xy);
            float4 nN20_Color = float4((tN20_7.rgb) * tN20_7.a, 1.0);
            float4 nN22_Result_Color = float4(bn_mix_color(4, saturate(_MatCapStrength), (nN16_Result_Color).rgb, (nN20_Color).rgb), 1.0);
            float4 nN24_Result_Color = float4(bn_mix_color(1, saturate(_EmissionStrength), (nN22_Result_Color).rgb, (nN4_Result_Color).rgb), 1.0);
            BNClosure nN25_Emission = bn_lit_color_to_closure(L, (nN24_Result_Color).rgb * (_N25_Strength));
            BNClosure bn_surface = nN25_Emission;
            return bn_shader_to_rgb(bn_surface);
        }

        float BN_EvalOutlineWidth(BNInput IN)
        {
            BNLightCtx L = bn_light_none(BN_PASSID_OUTLINE);
            // Value (N28)
            return max(_OutlineWidth, 0.0);
        }

        float4 BN_EvalOutlineColor(BNInput IN, BNLightCtx L)
        {
            // Mix (N27)
            // Mix (N12)
            // Mix (N9)
            // Mix (N4)
            // Image Texture (N2)
            // Texture Coordinate (N1)
            float3 tN2_0 = float3(IN.uv0, 0.0);
            float4 tN2_1 = _MainTex.Sample(sampler_MainTex, tN2_0.xy);
            float4 nN2_Color = float4((tN2_1.rgb) * tN2_1.a, 1.0);
            // Color (N3)
            float4 nN4_Result_Color = float4(bn_mix_color(2, saturate(_N4_Factor_Float), (nN2_Color).rgb, (_Color).rgb), 1.0);
            // Color Ramp (N8)
            // RGB to BW (N7)
            // Shader to RGB (N6)
            // Diffuse BSDF (N5)
            // Normal Map (N31)
            // Image Texture (N30)
            float3 tN30_2 = float3(IN.uv0, 0.0);
            float4 tN30_3 = _BumpMap.Sample(sampler_BumpMap, tN30_2.xy);
            float4 nN30_Color = float4(tN30_3.rgb, 1.0);
            float3 nN31_Normal = bn_normal_map(IN, 0, nN30_Color, _N31_Strength);
            BNClosure nN5_BSDF = bn_bsdf_diffuse(IN, L, _N5_Color, _N5_Roughness, nN31_Normal);
            float4 tN6_4 = bn_shader_to_rgb(nN5_BSDF);
            float nN7_Val = bn_c2f(float4(tN6_4.rgb, 1.0));
            float tN8_5 = saturate(nN7_Val);
            float4 nN8_Color_rgba = _N8_ramp0;
            nN8_Color_rgba = lerp(nN8_Color_rgba, _N8_ramp1, saturate((tN8_5 - _N8_rampPos0) / max(_N8_rampPos1 - _N8_rampPos0, 1e-8)));
            nN8_Color_rgba = lerp(nN8_Color_rgba, _N8_ramp2, saturate((tN8_5 - _N8_rampPos1) / max(_N8_rampPos2 - _N8_rampPos1, 1e-8)));
            float4 nN9_Result_Color = float4(bn_mix_color(2, saturate(_N9_Factor_Float), (nN4_Result_Color).rgb, (float4(nN8_Color_rgba.rgb, 1.0)).rgb), 1.0);
            // Mix (N11)
            // Light Info (N10)
            float4 nN11_Result_Color = float4(saturate(bn_mix_color(1, saturate(_N11_Factor_Float), (float4(L.color, 1.0)).rgb, (bn_light_ambient(IN, L)).rgb)), 1.0);
            float4 nN12_Result_Color = float4(bn_mix_color(2, saturate(_N12_Factor_Float), (nN9_Result_Color).rgb, (nN11_Result_Color).rgb), 1.0);
            float4 nN27_Result_Color = float4(bn_mix_color(2, saturate(_N27_Factor_Float), (nN12_Result_Color).rgb, (_N27_B_Color).rgb), 1.0);
            return nN27_Result_Color;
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
            Name "OUTLINE"
            Tags { "LightMode"="ForwardBase" }
            Cull Front
            CGPROGRAM
            #pragma target 5.0
            #pragma vertex bn_vert
            #pragma fragment bn_frag
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma skip_variants LIGHTMAP_ON DYNAMICLIGHTMAP_ON DIRLIGHTMAP_COMBINED LIGHTMAP_SHADOW_MIXING SHADOWS_SHADOWMASK
            #define BN_PASS_OUTLINE 1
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
