// =============================================================================
//  BNPass.cginc  —  Noodle Shader : 各パスの頂点/フラグメントシェーダー
//  生成シェーダー側で以下を定義してからインクルードする:
//    BN_PASS_BASE / BN_PASS_ADD / BN_PASS_OUTLINE / BN_PASS_SHADOW / BN_PASS_META
//    BN_RENDER_OPAQUE / BN_RENDER_CLIP / BN_RENDER_DITHER / BN_RENDER_BLEND
//  そして関数 BN_EvalSurface / BN_EvalOutlineWidth / BN_EvalOutlineColor を実装済みであること。
// =============================================================================
#ifndef BN_PASS_INCLUDED
#define BN_PASS_INCLUDED

#include "AutoLight.cginc"

float _Cutoff;
float _BN_OutlineScale;

struct bn_appdata
{
    float4 vertex    : POSITION;
    float3 normal    : NORMAL;
    float4 tangent   : TANGENT;
    float4 texcoord  : TEXCOORD0;
    float4 texcoord1 : TEXCOORD1;
    float4 texcoord2 : TEXCOORD2;
    float4 texcoord3 : TEXCOORD3;
    float4 color     : COLOR;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

// 4x4 Bayer ディザ（Blender の Dithered の代わり）
float bn_dither(float2 pixel)
{
    const float4x4 m = float4x4( 0.0,  8.0,  2.0, 10.0,
                                12.0,  4.0, 14.0,  6.0,
                                 3.0, 11.0,  1.0,  9.0,
                                15.0,  7.0, 13.0,  5.0);
    uint2 p = uint2(pixel) & 3u;
    return (m[p.y][p.x] + 0.5) / 16.0;
}

// 補間された値から入力を作る（すべてのパスで共通。BNInput に項目を足すときはここだけ）
// worldTangent.w は unity_WorldTransformParams.w を掛けた従法線の符号
BNInput bn_make_input(float3 Pu, float3 worldNormal, float4 worldTangent, float3 objPos, float3 objNormal,
                      float4 uv01, float4 uv23, float4 color, float4 screenPos, float2 lmUV, bool front, bool derivatives)
{
    BNInput IN;
    float3 Nu = normalize(worldNormal);
    if (!front) Nu = -Nu;
    IN.Pu = Pu;
    IN.Nu = Nu;
    IN.Vu = normalize(_WorldSpaceCameraPos.xyz - Pu);
    IN.P = bn_u2b(Pu);
    IN.N = bn_u2b(Nu);
    IN.Ng = IN.N;
    if (derivatives)
    {
        float3 ngu = cross(ddy(Pu), ddx(Pu));
        ngu = (dot(ngu, ngu) > 1e-20) ? normalize(ngu) : Nu;
        if (dot(ngu, Nu) < 0.0) ngu = -ngu;
        IN.Ng = bn_u2b(ngu);
    }
    IN.T = bn_u2b(worldTangent.xyz);
    IN.Tsign = -worldTangent.w;   // Blender 空間は左右が反転するので符号も反転
    IN.I = bn_u2b(IN.Vu);
    IN.objP = bn_u2b(objPos);
    IN.objN = bn_u2b(normalize(objNormal));
    IN.camP = mul(bn_matrix_v(), float4(Pu, 1.0)).xyz;
    IN.screen = screenPos;
    IN.window = (screenPos.w != 0.0) ? float3(screenPos.xy / max(screenPos.w, 1e-6), 0.0) : float3(0, 0, 0);
    IN.lmUV = lmUV;
    IN.uv0 = uv01.xy; IN.uv1 = uv01.zw; IN.uv2 = uv23.xy; IN.uv3 = uv23.zw;
    IN.vcol = color;
    IN.backfacing = front ? 0.0 : 1.0;
    IN.objOrigin = bn_u2b(unity_ObjectToWorld._m03_m13_m23);
    return IN;
}

// 頂点データから（ddx の使えない）入力を作る。アウトライン幅の評価などで使う
BNInput bn_input_from_vertex(bn_appdata v)
{
    return bn_make_input(mul(unity_ObjectToWorld, v.vertex).xyz, UnityObjectToWorldNormal(v.normal),
                         float4(UnityObjectToWorldDir(v.tangent.xyz), v.tangent.w * unity_WorldTransformParams.w),
                         v.vertex.xyz, v.normal, float4(v.texcoord.xy, v.texcoord1.xy), float4(v.texcoord2.xy, v.texcoord3.xy),
                         v.color, float4(0, 0, 0, 0), float2(0, 0), true, false);
}

// LOD のクロスフェード（設定でオンのときだけキーワードがある）
void bn_lod_crossfade(float4 pos)
{
    #if defined(LOD_FADE_CROSSFADE)
    UNITY_APPLY_DITHER_CROSSFADE(pos.xy);
    #endif
}

#if defined(BN_PASS_BASE) || defined(BN_PASS_ADD) || defined(BN_PASS_OUTLINE)

struct bn_varyings
{
    float4 pos          : SV_POSITION;
    float4 uv01         : TEXCOORD0;
    float4 uv23         : TEXCOORD1;
    float3 worldPos     : TEXCOORD2;
    float3 worldNormal  : TEXCOORD3;
    float4 worldTangent : TEXCOORD4;
    float4 color        : TEXCOORD5;
    float3 objPos       : TEXCOORD6;
    float3 objNormal    : TEXCOORD7;
    float4 screenPos    : TEXCOORD8;
    UNITY_LIGHTING_COORDS(9, 10)
    UNITY_FOG_COORDS(11)
    #if defined(BN_LIGHTMAP)
    float2 lmapUV       : TEXCOORD12;   // BN_LM_ST 適用済み（Unity のライトマップ、またはマテリアルの _BN_BakedLM）
    #endif
    UNITY_VERTEX_INPUT_INSTANCE_ID
    UNITY_VERTEX_OUTPUT_STEREO
};

bn_varyings bn_vert(bn_appdata v)
{
    bn_varyings o;
    UNITY_SETUP_INSTANCE_ID(v);
    UNITY_INITIALIZE_OUTPUT(bn_varyings, o);
    UNITY_TRANSFER_INSTANCE_ID(v, o);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

    float3 worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
    float3 worldNormal = UnityObjectToWorldNormal(v.normal);
    #if defined(BN_PASS_OUTLINE)
    {
        BNInput INv = bn_input_from_vertex(v);
        float width = BN_EvalOutlineWidth(INv) * 0.01 * _BN_OutlineScale;   // cm 単位
        worldPos += worldNormal * width;
        v.vertex.xyz = mul(unity_WorldToObject, float4(worldPos, 1.0)).xyz;
    }
    #endif
    o.pos = UnityWorldToClipPos(worldPos);
    o.uv01 = float4(v.texcoord.xy, v.texcoord1.xy);
    o.uv23 = float4(v.texcoord2.xy, v.texcoord3.xy);
    o.worldPos = worldPos;
    o.worldNormal = worldNormal;
    o.worldTangent = float4(UnityObjectToWorldDir(v.tangent.xyz), v.tangent.w * unity_WorldTransformParams.w);
    o.color = v.color;
    o.objPos = v.vertex.xyz;
    o.objNormal = v.normal;
    o.screenPos = ComputeScreenPos(o.pos);
    #if defined(BN_LIGHTMAP)
    o.lmapUV = v.texcoord1.xy * BN_LM_ST.xy + BN_LM_ST.zw;
    #endif
    UNITY_TRANSFER_LIGHTING(o, v.texcoord1.xy);
    UNITY_TRANSFER_FOG(o, o.pos);
    return o;
}

BNInput bn_input_from_v2f(bn_varyings i, bool front)
{
    #if defined(BN_LIGHTMAP)
    float2 lmUV = i.lmapUV;
    #else
    float2 lmUV = float2(0, 0);
    #endif
    return bn_make_input(i.worldPos, i.worldNormal, i.worldTangent, i.objPos, i.objNormal, i.uv01, i.uv23, i.color,
                         i.screenPos, lmUV, front, true);
}

float4 bn_finish_alpha(float4 c, float4 screenPos)
{
    #if defined(BN_RENDER_OPAQUE)
        c.a = 1.0;
    #elif defined(BN_RENDER_CLIP)
        clip(c.a - _Cutoff);
        c.rgb /= max(c.a, 1e-4);
        c.a = 1.0;
    #elif defined(BN_RENDER_DITHER)
        float2 pix = (screenPos.xy / max(screenPos.w, 1e-6)) * _ScreenParams.xy;
        clip(c.a - bn_dither(pix));
        c.rgb /= max(c.a, 1e-4);
        c.a = 1.0;
    #elif defined(BN_RENDER_BLEND) && defined(BN_DISCARD_INVISIBLE)
        clip(max(c.a, max(max(c.r, c.g), c.b)) - 1e-6);   // 色もアルファも 0 なら、見た目は同じで深度だけ書かれなくなる
    #endif
    return c;
}

#if defined(BN_PASS_BASE) || defined(BN_PASS_OUTLINE)
float4 bn_frag(bn_varyings i, bool front : SV_IsFrontFace) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(i);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
    #if defined(BN_PASS_OUTLINE)
    BNInput IN = bn_input_from_v2f(i, true);
    #else
    BNInput IN = bn_input_from_v2f(i, front);
    #endif

    bn_lod_crossfade(i.pos);

    #if defined(BN_PASS_OUTLINE) && defined(BN_OUTLINE_NO_SHADOWS)
    float atten = 1.0;   // 設定「アウトラインは影を受けない」
    #else
    UNITY_LIGHT_ATTENUATION(atten, i, i.worldPos);
    #endif
    #if defined(HANDLE_SHADOWS_BLENDING_IN_GI)
    {
        // ライトマップのあるオブジェクト: シャドウマスク（ベイクした影）とリアルタイムの影をここで混ぜる
        // シャドウマスクは Unity のライトマップと同じ UV（BN_BAKED_LM_TEX のとき lmapUV はマテリアルの倍率なので使わない）
        float2 shadowmaskUV = i.uv01.zw * unity_LightmapST.xy + unity_LightmapST.zw;
        float bakedAtten = UnitySampleBakedOcclusion(shadowmaskUV, i.worldPos);
        float zDist = dot(_WorldSpaceCameraPos - i.worldPos, UNITY_MATRIX_V[2].xyz);
        float fadeDist = UnityComputeShadowFadeDistance(i.worldPos, zDist);
        atten = UnityMixRealtimeAndBakedShadows(atten, bakedAtten, UnityComputeShadowFade(fadeDist));
    }
    #endif
    #if defined(BN_PASS_OUTLINE)
    BNLightCtx L = bn_light_base(IN, _WorldSpaceLightPos0.xyz, _LightColor0.rgb, atten, BN_PASSID_OUTLINE);
    #else
    BNLightCtx L = bn_light_base(IN, _WorldSpaceLightPos0.xyz, _LightColor0.rgb, atten, BN_PASSID_BASE);
    #endif

    #if defined(BN_PASS_OUTLINE)
    float4 c = BN_EvalOutlineColor(IN, L);
    c.a = 1.0;
    #else
    float4 c = BN_EvalSurface(IN, L);
    c = bn_finish_alpha(c, i.screenPos);
    #endif
    #if defined(BN_RENDER_BLEND) && !defined(BN_PASS_OUTLINE)
    UNITY_APPLY_FOG_COLOR(i.fogCoord, c, unity_FogColor * c.a);
    #else
    UNITY_APPLY_FOG(i.fogCoord, c);
    #endif
    return c;
}
#endif

#if defined(BN_PASS_ADD)
float4 bn_frag(bn_varyings i, bool front : SV_IsFrontFace) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(i);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
    BNInput IN = bn_input_from_v2f(i, front);
    bn_lod_crossfade(i.pos);

    UNITY_LIGHT_ATTENUATION(atten, i, i.worldPos);
    BNLightCtx L = bn_light_add(normalize(UnityWorldSpaceLightDir(i.worldPos)), _LightColor0.rgb, atten);
    L.dist = (_WorldSpaceLightPos0.w > 0.5) ? distance(_WorldSpaceLightPos0.xyz, i.worldPos) : -1.0;   // Light Falloff ノード用（ポイント / スポットだけ）
    float4 c1 = BN_EvalSurface(IN, L);
    float4 c;
    #if defined(BN_RENDER_BLEND)
    bool maxMode = false;   // 半透明は背景と混ざるので常に加算
    #else
    bool maxMode = _BN_AddLightMode > 0.5;
    #endif
    if (maxMode)
    {
        // 明るい方（BlendOp Max）: このライトだけで照らした色と比べて明るい方を残す。何個重なっても上限を超えない
        c = float4(max(c1.rgb, 0.0), c1.a);
    }
    else
    {
        // 加算: このライトによる増分だけを足す（Shader to RGB などの非線形な使い方でも二重にならない）
        BNLightCtx L0 = L;
        L0.color = 0;
        L0.atten = 0;
        float4 c0 = BN_EvalSurface(IN, L0);
        c = float4(max(c1.rgb - c0.rgb, 0.0), c1.a);
    }
    c = bn_finish_alpha(c, i.screenPos);
    #if defined(BN_RENDER_BLEND)
    c.rgb *= 1.0;   // 乗算済みのまま加算
    #endif
    UNITY_APPLY_FOG_COLOR(i.fogCoord, c, float4(0, 0, 0, 0));
    return float4(c.rgb, 0.0);
}
#endif

#endif // forward passes

// -----------------------------------------------------------------------------
//  ShadowCaster
// -----------------------------------------------------------------------------
#if defined(BN_PASS_SHADOW)
struct bn_varyings_shadow
{
    V2F_SHADOW_CASTER;
    #if defined(BN_RENDER_CLIP) || defined(BN_RENDER_DITHER) || defined(BN_RENDER_BLEND)
    // サーフェスを評価する（アルファで抜く）ときだけ渡す。不透明では SHADOW_CASTER_FRAGMENT しか使わない
    float4 uv01        : TEXCOORD1;
    float4 uv23        : TEXCOORD2;
    float3 worldPos    : TEXCOORD3;
    float3 worldNormal : TEXCOORD4;
    float4 worldTangent: TEXCOORD5;
    float4 color       : TEXCOORD6;
    float3 objPos      : TEXCOORD7;
    float3 objNormal   : TEXCOORD8;
    float4 screenPos   : TEXCOORD9;
    #endif
    UNITY_VERTEX_INPUT_INSTANCE_ID
    UNITY_VERTEX_OUTPUT_STEREO
};

bn_varyings_shadow bn_vert_shadow(bn_appdata v)
{
    bn_varyings_shadow o;
    UNITY_SETUP_INSTANCE_ID(v);
    UNITY_INITIALIZE_OUTPUT(bn_varyings_shadow, o);
    UNITY_TRANSFER_INSTANCE_ID(v, o);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
    TRANSFER_SHADOW_CASTER_NORMALOFFSET(o)
    #if defined(BN_RENDER_CLIP) || defined(BN_RENDER_DITHER) || defined(BN_RENDER_BLEND)
    o.uv01 = float4(v.texcoord.xy, v.texcoord1.xy);
    o.uv23 = float4(v.texcoord2.xy, v.texcoord3.xy);
    o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
    o.worldNormal = UnityObjectToWorldNormal(v.normal);
    o.worldTangent = float4(UnityObjectToWorldDir(v.tangent.xyz), v.tangent.w * unity_WorldTransformParams.w);
    o.color = v.color;
    o.objPos = v.vertex.xyz;
    o.objNormal = v.normal;
    o.screenPos = ComputeScreenPos(UnityObjectToClipPos(v.vertex));
    #endif
    return o;
}

float4 bn_frag_shadow(bn_varyings_shadow i, bool front : SV_IsFrontFace) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(i);
    bn_lod_crossfade(i.pos);
    #if defined(BN_RENDER_CLIP) || defined(BN_RENDER_DITHER) || defined(BN_RENDER_BLEND)
    {
        BNInput IN = bn_make_input(i.worldPos, i.worldNormal, i.worldTangent, i.objPos, i.objNormal, i.uv01, i.uv23, i.color,
                                   i.screenPos, float2(0, 0), front, false);
        float a = BN_EvalSurface(IN, bn_light_none(BN_PASSID_SHADOW)).a;
        #if defined(BN_RENDER_CLIP)
        clip(a - _Cutoff);
        #else
        clip(a - bn_dither(i.pos.xy));
        #endif
    }
    #endif
    SHADOW_CASTER_FRAGMENT(i)
}
#endif

// -----------------------------------------------------------------------------
//  Meta（ライトマッパーにアルベドと放射を渡す）
// -----------------------------------------------------------------------------
#if defined(BN_PASS_META)
#include "UnityMetaPass.cginc"

struct bn_varyings_meta
{
    float4 pos         : SV_POSITION;
    float4 uv01        : TEXCOORD0;
    float4 uv23        : TEXCOORD1;
    float3 worldPos    : TEXCOORD2;
    float3 worldNormal : TEXCOORD3;
    float4 worldTangent: TEXCOORD4;
    float4 color       : TEXCOORD5;
    float3 objPos      : TEXCOORD6;
    float3 objNormal   : TEXCOORD7;
    #ifdef EDITOR_VISUALIZATION
    float2 vizUV       : TEXCOORD8;
    float4 lightCoord  : TEXCOORD9;
    #endif
};

bn_varyings_meta bn_vert_meta(bn_appdata v)
{
    bn_varyings_meta o;
    UNITY_INITIALIZE_OUTPUT(bn_varyings_meta, o);
    o.pos = UnityMetaVertexPosition(v.vertex, v.texcoord1.xy, v.texcoord2.xy, unity_LightmapST, unity_DynamicLightmapST);
    o.uv01 = float4(v.texcoord.xy, v.texcoord1.xy);
    o.uv23 = float4(v.texcoord2.xy, v.texcoord3.xy);
    o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
    o.worldNormal = UnityObjectToWorldNormal(v.normal);
    o.worldTangent = float4(UnityObjectToWorldDir(v.tangent.xyz), v.tangent.w * unity_WorldTransformParams.w);
    o.color = v.color;
    o.objPos = v.vertex.xyz;
    o.objNormal = v.normal;
    #ifdef EDITOR_VISUALIZATION
    o.vizUV = 0;
    o.lightCoord = 0;
    if (unity_VisualizationMode == EDITORVIZ_TEXTURE)
        o.vizUV = UnityMetaVizUV(unity_EditorViz_UVIndex, v.texcoord.xy, v.texcoord1.xy, v.texcoord2.xy, unity_EditorViz_Texture_ST);
    else if (unity_VisualizationMode == EDITORVIZ_SHOWLIGHTMASK)
    {
        o.vizUV = v.texcoord1.xy * unity_LightmapST.xy + unity_LightmapST.zw;
        o.lightCoord = mul(unity_EditorViz_WorldToLight, mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1)));
    }
    #endif
    return o;
}

float4 bn_frag_meta(bn_varyings_meta i) : SV_Target
{
    // 画面座標はないので 0。法線は表として扱う
    BNInput IN = bn_make_input(i.worldPos, i.worldNormal, i.worldTangent, i.objPos, i.objNormal, i.uv01, i.uv23, i.color,
                               float4(0, 0, 0, 0), float2(0, 0), true, true);
    float4 a = BN_EvalSurface(IN, bn_light_none(BN_PASSID_META_ALBEDO));
    float4 e = BN_EvalSurface(IN, bn_light_none(BN_PASSID_META_EMISSION));
    #if defined(BN_RENDER_CLIP) || defined(BN_RENDER_DITHER)
    // 描画と同じく、抜くところは抜いて、残すところは乗算済みアルファを割り戻す（ディザーは 0.5 で切る）
    #if defined(BN_RENDER_CLIP)
    clip(a.a - _Cutoff);
    #else
    clip(a.a - 0.5);
    #endif
    a.rgb /= max(a.a, 1e-4);
    e.rgb /= max(e.a, 1e-4);
    #endif
    UnityMetaInput o;
    UNITY_INITIALIZE_OUTPUT(UnityMetaInput, o);
    o.Albedo = max(a.rgb, 0.0);
    o.Emission = max(e.rgb, 0.0);
    o.SpecularColor = 0;
    #ifdef EDITOR_VISUALIZATION
    o.VizUV = i.vizUV;
    o.LightCoord = i.lightCoord;
    #endif
    return UnityMetaFragment(o);
}
#endif

#endif // BN_PASS_INCLUDED
