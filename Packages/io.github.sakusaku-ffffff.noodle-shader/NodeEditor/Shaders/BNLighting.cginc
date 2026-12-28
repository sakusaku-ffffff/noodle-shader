// =============================================================================
//  BNLighting.cginc  —  Noodle Shader : シェーダーノード（クロージャ）と照明
//
//  Blender のシェーダーソケットは「その場で照明計算した結果の色」として扱う。
//    BNClosure.color  : 照明済みの放射輝度（アルファを掛けた状態 = 乗算済み）
//    BNClosure.transp : 透過量（Transparent BSDF / Alpha）
//  Mix Shader / Add Shader はこの 2 つを線形に混ぜるだけで Blender と同じ結果になる。
//  Shader to RGB は color と 1-transp を返す。
// =============================================================================
#ifndef BN_LIGHTING_INCLUDED
#define BN_LIGHTING_INCLUDED

#include "UnityCG.cginc"
#include "UnityPBSLighting.cginc"
#include "BNCore.cginc"

// ---- マテリアル共通の設定 --------------------------------------------------------
// #ifndef のものは、定数ロック書き出しのとき生成シェーダーが #define で定数にする（分岐がコンパイル時に消える）
#ifndef _BN_EnvMode
float _BN_EnvMode;            // 0 World, 1 Auto, 2 Cubemap
#endif
samplerCUBE _BN_EnvCube;
float4 _BN_EnvCube_HDR;
float _BN_EnvIntensity;
float _BN_EnvRotation;
float _BN_EnvAutoThreshold;
float _BN_LightMin;
float _BN_LightMax;
#ifndef _BN_LimitReflection
float _BN_LimitReflection;    // 1: 反射（プローブ / キューブマップ）にも明るさの上限をかける
#endif
#ifndef _BN_AddLightMode
float _BN_AddLightMode;       // ForwardAdd の合成: 0 加算 / 4 明るい方（BlendOp Max）
#endif
float _BN_LightmapIntensity;  // ライトマップの強さ
#ifndef _BN_LightmapBypassClamp
float _BN_LightmapBypassClamp;// 1: ライトマップ（ベイクした間接光）には明るさの上限をかけない
#endif
#ifndef _BN_LightmapSpecular
float _BN_LightmapSpecular;   // 指向性ライトマップの主方向から出すハイライトの強さ
#endif
#ifndef _BN_SpecOcclusion
float _BN_SpecOcclusion;      // 鏡面オクルージョン（地平線・ライトマップの暗さ）の強さ
#endif
float _Udon_BN_IsReflectionPass; // 平面反射のカメラで描画中なら 1（グローバル。VRChat では Udon が設定できるのは _Udon で始まる名前だけ）

// ---- ライトマップの読み先 ------------------------------------------------------------
// BN_LIGHTMAP     : ライトマップを使う（Unity のライトマップ LIGHTMAP_ON、またはマテリアルのテクスチャ BN_BAKED_LM_TEX）
// BN_LIGHTMAP_DIR : 指向性ライトマップを使う
// BN_BAKED_LM_TEX : ライトマップをマテリアルのテクスチャ（_BN_BakedLM）から読む。区間ごとにベイクしたライトマップを
//   マテリアルに持たせるためのもの（Udon からは LightmapSettings / Renderer.lightmapIndex を書き換えられないため）。
//   LIGHTMAP_ON より優先する。キーワードは FORWARD パスにだけあり、ForwardAdd / アウトライン / Meta パスは今までどおり
#if defined(BN_BAKED_LM_TEX)
    #define BN_LIGHTMAP 1
    UNITY_DECLARE_TEX2D(_BN_BakedLM);
    float4 _BN_BakedLM_ST;        // UV1 に掛ける倍率と位置（Renderer.lightmapScaleOffset と同じ意味）
    half4 _BN_BakedLM_HDR;        // 復号の値（Unity がテクスチャから設定する。物体にライトマップがないと unity_Lightmap_HDR は使えない）
    float _BN_BakedLMDirect;      // 0: ライトマップに太陽の直接光が入っている（Subtractive 相当） / 1: 間接光だけ（リアルタイムの直接光を足す）
    #define BN_LM_ST _BN_BakedLM_ST
    #define BN_LM_COLOR(uv) DecodeLightmap(UNITY_SAMPLE_TEX2D(_BN_BakedLM, uv), _BN_BakedLM_HDR)
    #if defined(BN_BAKED_LM_DIR)
        #define BN_LIGHTMAP_DIR 1
        UNITY_DECLARE_TEX2D_NOSAMPLER(_BN_BakedLMDir);
        #define BN_LM_DIR(uv) UNITY_SAMPLE_TEX2D_SAMPLER(_BN_BakedLMDir, _BN_BakedLM, uv)
    #endif
#elif defined(LIGHTMAP_ON)
    #define BN_LIGHTMAP 1
    #define BN_LM_ST unity_LightmapST
    #define BN_LM_COLOR(uv) DecodeLightmap(UNITY_SAMPLE_TEX2D(unity_Lightmap, uv))
    #if defined(DIRLIGHTMAP_COMBINED)
        #define BN_LIGHTMAP_DIR 1
        #define BN_LM_DIR(uv) UNITY_SAMPLE_TEX2D_SAMPLER(unity_LightmapInd, unity_Lightmap, uv)
    #endif
#endif

// ライトマップに太陽の直接光が入っているか（Subtractive: リアルタイムの直接光は足さず、リアルタイムの影の分だけライトマップから引く）
// LIGHTMAP_ON では Unity のキーワードで決まる。テクスチャから読むときは物体にライトマップがない扱いなので
// LIGHTMAP_SHADOW_MIXING に頼れず、マテリアルの設定で決める
bool bn_lm_has_direct()
{
    #if defined(BN_BAKED_LM_TEX)
    return _BN_BakedLMDirect < 0.5;
    #elif defined(LIGHTMAP_ON) && defined(LIGHTMAP_SHADOW_MIXING) && !defined(SHADOWS_SHADOWMASK) && defined(SHADOWS_SCREEN)
    return true;
    #else
    return false;
    #endif
}

// パスの種類（BNLightCtx.passId）
#define BN_PASSID_BASE          0
#define BN_PASSID_ADD           1
#define BN_PASSID_OUTLINE       2
#define BN_PASSID_SHADOW        3
#define BN_PASSID_META_ALBEDO   4   // Meta パス: アルベド（ライト 1、環境光なし）
#define BN_PASSID_META_EMISSION 5   // Meta パス: 放射だけ

// ---- 入力 ------------------------------------------------------------------------
struct BNInput
{
    // Blender 座標系（Z-up）
    float3 P;        // ワールド位置
    float3 N;        // シェーディング法線（裏面では反転済み）
    float3 Ng;       // 面の法線
    float3 T;        // 接線（正規化前の補間値）
    float  Tsign;    // 従法線の符号
    float3 I;        // Incoming: 点からカメラへの単位ベクトル
    float3 objP;     // オブジェクト空間の位置
    float3 objN;     // オブジェクト空間の法線
    float3 camP;     // カメラ空間の位置（-Z が前）
    float3 window;   // スクリーン座標 (0-1)
    float4 screen;   // 割る前のスクリーン座標（ComputeScreenPos）
    float2 lmUV;     // ライトマップ UV（BN_LM_ST 適用済み。なければ 0）
    float2 uv0, uv1, uv2, uv3;
    float4 vcol;     // 頂点カラー
    float  backfacing;
    float3 objOrigin;
    // Unity 座標系（照明計算用）
    float3 Pu;
    float3 Nu;
    float3 Vu;       // 点からカメラへ
};

struct BNLightCtx
{
    float3 dirU;     // Unity 空間。ライトへ向かう単位ベクトル（ライトなしなら 0）
    float3 color;    // 減衰・影を含むライトの色
    float  atten;    // 減衰・影
    float  isBase;   // 1: ForwardBase（環境光・放射を含む） / 0: ForwardAdd
    float  limit;    // 明るさの上限に収めるための倍率（環境光・頂点ライト・反射に掛ける。color は掛け済み）
    float  passId;   // BN_PASSID_*（定数なのでパスごとの分岐はコンパイル時に消える。"pass" は HLSL の予約語なので使えない）
    float  envW;     // 環境キューブマップの重み（環境光の判定は 1 回だけ）
    float3 lmColor;  // ライトマップ（デコード・強さ込み。ライトマップがなければ 0）
    float4 lmDir;    // 指向性ライトマップ（BN_LIGHTMAP_DIR のときだけ）
    float  lmLimit;  // ライトマップに掛ける上限の倍率
    float  ao;       // AO 出力ノード: 間接光（ディフューズ）に掛ける値
    float  specAOMode; // AO 出力ノード: 0 自動（Lagarde） / 1 AO と同じ / 2 オフ
    float3 bentN;    // AO 出力ノード: ベントノーマル（Unity 空間。0 なら使わない）
    float  dist;     // ライトまでの距離 [m]（ForwardAdd のポイント / スポットライトだけ。それ以外は -1。Light Falloff ノード用）
};

// ライトなし（影・Meta・アウトライン幅など）
BNLightCtx bn_light_none(float passId)
{
    BNLightCtx L;
    L.dirU = 0; L.color = 0; L.atten = 0; L.isBase = 0.0; L.limit = 1.0;
    L.passId = passId; L.envW = 0.0; L.lmColor = 0; L.lmDir = 0; L.lmLimit = 1.0;
    L.ao = 1.0; L.specAOMode = 2.0; L.bentN = 0; L.dist = -1.0;
    return L;
}
bool bn_is_meta(BNLightCtx L) { return L.passId > 3.5; }

struct BNClosure
{
    float3 color;
    float3 transp;
    float3 emit;     // ボリュームだけ: 単位長さあたりの放射（プリンシプルボリュームの放射・黒体）
    float3 gsc;      // ボリュームだけ: 散乱の異方性 g × 散乱係数（ミックス・加算でも係数と同じく線形に混ざる）
};

BNClosure bn_cl_zero() { BNClosure c; c.color = 0; c.transp = 0; c.emit = 0; c.gsc = 0; return c; }
BNClosure bn_cl_mix(float fac, BNClosure a, BNClosure b)
{
    BNClosure c;
    fac = saturate(fac);
    c.color = lerp(a.color, b.color, fac);
    c.transp = lerp(a.transp, b.transp, fac);
    c.emit = lerp(a.emit, b.emit, fac);
    c.gsc = lerp(a.gsc, b.gsc, fac);
    return c;
}
BNClosure bn_cl_add(BNClosure a, BNClosure b)
{
    BNClosure c; c.color = a.color + b.color; c.transp = a.transp + b.transp; c.emit = a.emit + b.emit; c.gsc = a.gsc + b.gsc; return c;
}
// 放射はライトに依存しないので、追加ライトのパスでは「ライトあり − ライトなし」の差分で自然に 0 になる
// （Shader to RGB → 放射 のようなトゥーンでも、ポイントライトの分だけが加算される）
BNClosure bn_cl_emission(BNLightCtx L, float3 color, float strength)
{
    BNClosure c = bn_cl_zero(); c.color = (L.passId == BN_PASSID_META_ALBEDO) ? 0.0 : color * strength; return c;
}
BNClosure bn_cl_transparent(float3 color)
{
    BNClosure c = bn_cl_zero(); c.transp = max(color, 0.0); return c;
}
BNClosure bn_cl_holdout() { return bn_cl_zero(); }
float4 bn_shader_to_rgb(BNClosure c)
{
    return float4(c.color, 1.0 - saturate(bn_v2f(c.transp)));
}
// 色 → シェーダー（Blender は放射として扱う）
BNClosure bn_color_to_closure(BNLightCtx L, float3 c) { return bn_cl_emission(L, c, 1.0); }
// シェーダーをRGBに を経由した（照明済みの）色 → シェーダー。Meta パスではアルベドとして渡し、放射にはしない
BNClosure bn_lit_color_to_closure(BNLightCtx L, float3 c)
{
    BNClosure r = bn_cl_zero();
    r.color = (L.passId == BN_PASSID_META_EMISSION) ? 0.0 : c;
    return r;
}

// ---- 環境光 ----------------------------------------------------------------------
float3 bn_rotate_y(float3 d, float degrees)
{
    float s, c;
    sincos(radians(degrees), s, c);
    return float3(c * d.x + s * d.z, d.y, -s * d.x + c * d.z);
}
float3 bn_env_cube(float3 dirU, float perceptualRoughness)
{
    float mip = perceptualRoughness * (1.7 - 0.7 * perceptualRoughness) * UNITY_SPECCUBE_LOD_STEPS;
    float4 c = texCUBElod(_BN_EnvCube, float4(bn_rotate_y(dirU, _BN_EnvRotation), mip));
    return DecodeHDR(c, _BN_EnvCube_HDR) * _BN_EnvIntensity;
}
float3 bn_world_probe(float3 R, float perceptualRoughness, float3 Pu, float3 Vu)
{
    UnityGIInput d;
    UNITY_INITIALIZE_OUTPUT(UnityGIInput, d);
    d.worldPos = Pu;
    d.worldViewDir = Vu;
    d.probeHDR[0] = unity_SpecCube0_HDR;
    d.probeHDR[1] = unity_SpecCube1_HDR;
    #if defined(UNITY_SPECCUBE_BLENDING) || defined(UNITY_SPECCUBE_BOX_PROJECTION)
    d.boxMin[0] = unity_SpecCube0_BoxMin;
    #endif
    #ifdef UNITY_SPECCUBE_BOX_PROJECTION
    d.boxMax[0] = unity_SpecCube0_BoxMax;
    d.probePosition[0] = unity_SpecCube0_ProbePosition;
    d.boxMax[1] = unity_SpecCube1_BoxMax;
    d.boxMin[1] = unity_SpecCube1_BoxMin;
    d.probePosition[1] = unity_SpecCube1_ProbePosition;
    #endif
    Unity_GlossyEnvironmentData g;
    g.roughness = perceptualRoughness;
    g.reflUVW = R;
    return UnityGI_IndirectSpecular(d, 1.0, g);
}
// ライトプローブ（Light Probe Proxy Volume にも対応）
float3 bn_shade_sh(float3 Nu, float3 Pu)
{
    #if UNITY_LIGHT_PROBE_PROXY_VOLUME
    if (unity_ProbeVolumeParams.x == 1.0)
    {
        float3 c = SHEvalLinearL0L1_SampleProbeVolume(float4(Nu, 1.0), Pu);
        if (dot(Nu, Nu) > 0.0) c += SHEvalLinearL2(float4(Nu, 1.0));
        #ifdef UNITY_COLORSPACE_GAMMA
        c = LinearToGammaSpace(c);
        #endif
        return max(c, 0.0);
    }
    #endif
    return max(ShadeSH9(float4(Nu, 1.0)), 0.0);
}
float bn_env_cube_weight(float3 Nu, float3 Pu)
{
    if (_BN_EnvMode < 0.5) return 0.0;
    if (_BN_EnvMode > 1.5) return 1.0;
    #if defined(BN_LIGHTMAP)
    return 0.0;   // ライトマップのあるオブジェクトは World として扱う（SH は暗くてもライトマップは明るいことがある）
    #endif
    float3 sh = bn_shade_sh(Nu, Pu);
    float3 env = DecodeHDR(UNITY_SAMPLE_TEXCUBE_LOD(unity_SpecCube0, Nu, UNITY_SPECCUBE_LOD_STEPS), unity_SpecCube0_HDR);
    float b = max(bn_luma(sh), bn_luma(env));
    return saturate(1.0 - b / max(_BN_EnvAutoThreshold, 1e-4));
}
float3 bn_light_floor(float3 c)
{
    #if defined(BN_LIGHTMAP)
    return c;   // ベイクした暗がりを持ち上げない
    #else
    return max(c, _BN_LightMin);
    #endif
}
// ライトマップ（指向性ならこの法線での値）
float3 bn_lightmap_diffuse(BNInput IN, BNLightCtx L, float3 Nu)
{
    float3 c = L.lmColor;
    #if defined(BN_LIGHTMAP)
        #if defined(BN_LIGHTMAP_DIR)
        c = DecodeDirectionalLightmap(c, L.lmDir, Nu);
        #endif
        #if defined(SHADOWS_SCREEN)
        // Subtractive: 太陽はライトマップに入っているので、リアルタイムの影の分だけ引く
        if (bn_lm_has_direct())
            c = SubtractMainLightWithRealtimeAttenuationFromLightmap(c, L.atten, float4(c, 1.0), Nu);
        #endif
    #endif
    return c * L.lmLimit;
}
float3 bn_ambient_diffuse(BNInput IN, BNLightCtx L, float3 Nu)
{
    if (dot(L.bentN, L.bentN) > 0.0) Nu = L.bentN;
    #if defined(BN_LIGHTMAP)
    float3 irr = bn_lightmap_diffuse(IN, L, Nu);   // ライトマップのあるオブジェクトには SH を足さない
    if (L.envW > 0.0) irr = lerp(irr, bn_env_cube(Nu, 1.0) * L.limit, L.envW);
    #else
    float3 irr = bn_light_floor(bn_shade_sh(Nu, IN.Pu));
    if (L.envW > 0.0) irr = lerp(irr, bn_env_cube(Nu, 1.0), L.envW);
    irr *= L.limit;
    #endif
    return irr * L.ao;
}
// 鏡面オクルージョン: AO 出力ノード（Lagarde）× 地平線 × ライトマップの暗さ
float bn_specular_occlusion(BNInput IN, BNLightCtx L, float3 Nu, float3 R, float perceptualRoughness)
{
    float occ = 1.0;
    float NoV = saturate(dot(Nu, IN.Vu));
    if (L.specAOMode < 0.5)
    {
        float a = perceptualRoughness * perceptualRoughness;
        occ = saturate(pow(NoV + L.ao, exp2(-16.0 * a - 1.0)) - 1.0 + L.ao);
    }
    else if (L.specAOMode < 1.5) occ = L.ao;
    if (_BN_SpecOcclusion > 0.0)
    {
        // 地平線: 面の下へ向かう反射を消す（ノーマルマップで反射が面の裏へ回り込むのを防ぐ）
        float h = saturate(1.0 + 1.1 * dot(R, IN.Nu));
        float so = h * h;
        #if defined(BN_LIGHTMAP)
        // ライトマップがプローブより暗い所（谷間・壁の根元）はプローブの反射も届きにくい
        float probe = bn_luma(bn_shade_sh(Nu, IN.Pu));
        so *= saturate(bn_luma(bn_lightmap_diffuse(IN, L, Nu)) / max(probe, 1e-3));
        #endif
        occ *= lerp(1.0, so, saturate(_BN_SpecOcclusion));
    }
    return occ;
}
float3 bn_ambient_specular(BNInput IN, BNLightCtx L, float3 Nu, float perceptualRoughness)
{
    float3 R = reflect(-IN.Vu, Nu);
    float3 pre = bn_world_probe(R, perceptualRoughness, IN.Pu, IN.Vu);
    if (L.envW > 0.0) pre = lerp(pre, bn_env_cube(R, perceptualRoughness), L.envW);
    pre *= bn_specular_occlusion(IN, L, Nu, R, perceptualRoughness);
    return (_BN_LimitReflection > 0.5) ? pre * L.limit : pre;
}

// 頂点ライト（重要度の低いポイントライト 4 つ）をピクセルで評価（拡散のみ）
// total: 向きを無視して、この点に届いている光の量（明るさの上限の計算用）
float3 bn_vertex_lights(float3 Pu, float3 Nu, out float3 total)
{
    float3 r = 0;
    total = 0;
    #if defined(VERTEXLIGHT_ON)
    float4 toLightX = unity_4LightPosX0 - Pu.x;
    float4 toLightY = unity_4LightPosY0 - Pu.y;
    float4 toLightZ = unity_4LightPosZ0 - Pu.z;
    float4 lengthSq = toLightX * toLightX + toLightY * toLightY + toLightZ * toLightZ;
    lengthSq = max(lengthSq, 0.000001);
    float4 ndotl = max(0, (toLightX * Nu.x + toLightY * Nu.y + toLightZ * Nu.z) * rsqrt(lengthSq));
    float4 atten = 1.0 / (1.0 + lengthSq * unity_4LightAtten0);
    float4 diff = ndotl * atten;
    r = unity_LightColor[0].rgb * diff.x + unity_LightColor[1].rgb * diff.y + unity_LightColor[2].rgb * diff.z + unity_LightColor[3].rgb * diff.w;
    total = unity_LightColor[0].rgb * atten.x + unity_LightColor[1].rgb * atten.y + unity_LightColor[2].rgb * atten.z + unity_LightColor[3].rgb * atten.w;
    #endif
    return r;
}
float3 bn_vertex_lights(float3 Pu, float3 Nu) { float3 t; return bn_vertex_lights(Pu, Nu, t); }

// ---- 明るさの上限 ------------------------------------------------------------------
// ライトの明るさの上限は「この点が受ける光の合計」にかける（lilToon と同じ考え方）。
// 合計 = メインライト（影は除く）+ 環境光の平均 + 頂点ライト。超えた分は色味を保ったまま全体を暗くする。
float bn_limit_scale(float3 total)
{
    float m = max(max(total.r, total.g), total.b);
    return (m > _BN_LightMax) ? _BN_LightMax / m : 1.0;
}
// ForwardBase のライト情報。mainColor は影・減衰を掛ける前のメインライトの色
BNLightCtx bn_light_base(BNInput IN, float3 dirU, float3 mainColor, float atten, float passId)
{
    BNLightCtx L = bn_light_none(passId);
    float3 mainC = bn_light_floor(mainColor);
    L.envW = bn_env_cube_weight(IN.Nu, IN.Pu);
    float3 vert;
    bn_vertex_lights(IN.Pu, IN.Nu, vert);
    #if defined(BN_LIGHTMAP)
    // ライトマップのあるオブジェクト: SH は足さず、ベイクした間接光は（初期値では）上限の計算から外す
    L.lmColor = BN_LM_COLOR(IN.lmUV) * _BN_LightmapIntensity;
    #if defined(BN_LIGHTMAP_DIR)
    L.lmDir = BN_LM_DIR(IN.lmUV);
    #endif
    if (bn_lm_has_direct()) mainC = 0;   // Subtractive: 太陽の直接光はライトマップに入っている
    float3 amb = (_BN_LightmapBypassClamp > 0.5) ? 0.0 : L.lmColor;
    if (L.envW > 0.0) amb = lerp(amb, bn_env_cube(float3(0.0, 1.0, 0.0), 1.0), L.envW);
    L.limit = bn_limit_scale(mainC + amb + vert);
    L.lmLimit = (_BN_LightmapBypassClamp > 0.5) ? 1.0 : L.limit;
    #else
    float3 amb = bn_light_floor(bn_shade_sh(0.0, IN.Pu));
    if (L.envW > 0.0) amb = lerp(amb, bn_env_cube(float3(0.0, 1.0, 0.0), 1.0), L.envW);
    L.limit = bn_limit_scale(mainC + amb + vert);
    #endif
    L.dirU = dirU;
    L.atten = atten;
    L.isBase = 1.0;
    L.color = mainC * L.limit * atten;
    return L;
}
// ForwardAdd のライト情報（ライト 1 つ分を上限に収める）
BNLightCtx bn_light_add(float3 dirU, float3 lightColor, float atten)
{
    BNLightCtx L = bn_light_none(BN_PASSID_ADD);
    L.dirU = dirU;
    L.atten = atten;
    float3 c = lightColor * atten;
    L.color = c * bn_limit_scale(c);
    return L;
}


// ---- マイクロファセット ------------------------------------------------------------
float bn_pow5(float x) { float x2 = x * x; return x2 * x2 * x; }
float2 bn_env_brdf_approx(float perceptualRoughness, float NoV)
{
    const float4 c0 = float4(-1.0, -0.0275, -0.572, 0.022);
    const float4 c1 = float4(1.0, 0.0425, 1.04, -0.04);
    float4 r = perceptualRoughness * c0 + c1;
    float a004 = min(r.x * r.x, exp2(-9.28 * NoV)) * r.x + r.y;
    return float2(-1.04, 1.04) * a004 + r.zw;
}
// ---- 異方性・Beckmann・Ashikhmin-Shirley・薄膜干渉つきの鏡面反射 --------------------------
// 鏡面反射の追加パラメータ。bn_ggx（等方 GGX）は、これを既定値にして bn_ggx_ex を呼ぶだけ
struct BNSpecParams
{
    float3 Tu;            // 異方性の接線（Unity 空間。正規化済みで法線に直交）。0 なら等方
    float  aniso;         // 異方性の量（Tu が 0 でないときだけ有効）
    float  anisoMode;     // 0: プリンシプル / メタリック（Cycles と同じく正の値だけ。αx = α / sqrt(1 - 0.9 a), αy = α sqrt(1 - 0.9 a)）
                          // 1: 光沢 / ガラス（-1〜1。正: αx = α (1 - a), αy = α / (1 - a)。負: αx = α / (1 + a), αy = α (1 + a)）
    float  dist;          // 0 GGX / 1 Beckmann / 2 Ashikhmin-Shirley
    float  filmThickness; // 薄膜干渉の厚さ (nm)。0 なら薄膜なし
    float  filmIor;       // 薄膜の IOR
};
BNSpecParams bn_spec_default()
{
    BNSpecParams X;
    X.Tu = float3(0.0, 0.0, 0.0); X.aniso = 0.0; X.anisoMode = 0.0; X.dist = 0.0; X.filmThickness = 0.0; X.filmIor = 1.33;
    return X;
}
// Blender 空間の接線 Tb から異方性の接線を作る。rotation は 1 = 一周（法線まわりに回す）。Tb が使えなければ等方
BNSpecParams bn_spec_make(float3 Nu, float3 Tb, float aniso, float rotation, float anisoMode, float dist, float filmThickness, float filmIor)
{
    BNSpecParams X = bn_spec_default();
    X.dist = dist;
    X.anisoMode = anisoMode;
    X.filmThickness = max(filmThickness, 0.0);
    X.filmIor = max(filmIor, 1e-5);
    float an = (anisoMode < 0.5) ? saturate(aniso) : clamp(aniso, -0.99, 0.99);
    if (abs(an) > 1e-4)
    {
        float3 Nb = bn_u2b(Nu);
        float3 T = Tb - Nb * dot(Nb, Tb);
        float l = dot(T, T);
        if (l > 1e-12)
        {
            T *= rsqrt(l);
            if (rotation != 0.0)
            {
                float s, c;
                sincos(rotation * 6.28318530718, s, c);
                T = T * c + cross(Nb, T) * s;   // Blender 空間（右手系）で法線まわりに回す
            }
            X.Tu = bn_b2u(T);
            X.aniso = an;
        }
    }
    return X;
}
// 接線方向 / 従法線方向のアルファ（a = 知覚ラフネスの 2 乗）
float2 bn_spec_alpha(float a, BNSpecParams X)
{
    float2 al = float2(a, a);
    if (dot(X.Tu, X.Tu) > 0.5)
    {
        if (X.anisoMode < 0.5) { float asp = sqrt(1.0 - X.aniso * 0.9); al = float2(a / asp, a * asp); }
        else if (X.aniso < 0.0) al = float2(a / (1.0 + X.aniso), a * (1.0 + X.aniso));
        else al = float2(a * (1.0 - X.aniso), a / (1.0 - X.aniso));
        al = max(al, 0.002);
    }
    return al;
}
// 薄膜干渉（簡易）: 空気 → 膜（厚さ d nm・IOR filmIor）→ 基板、の 1 層の Airy の式を R/G/B の代表波長で評価して s/p 偏光を平均する。
// 基板の屈折率は、垂直入射の反射率 f0 から n = (1 + sqrt(f0)) / (1 - sqrt(f0)) で求める（金属も実数の屈折率で近似）
float3 bn_thin_film_fresnel(float cosI, float d, float filmIor, float3 f0)
{
    float n2 = lerp(1.0, max(filmIor, 1e-5), smoothstep(0.0, 1.0, d));   // Cycles と同じく、1nm 未満では膜が消える
    float3 sq = sqrt(clamp(f0, 0.0, 0.98));
    float3 n3 = (1.0 + sq) / (1.0 - sq);
    cosI = clamp(cosI, 1e-4, 1.0);
    float sin1sq = 1.0 - cosI * cosI;
    float cos2 = sqrt(max(1.0 - sin1sq / (n2 * n2), 0.0));
    float3 cos3 = sqrt(max(1.0 - sin1sq / (n3 * n3), 0.0));
    float r12s = (cosI - n2 * cos2) / (cosI + n2 * cos2);
    float r12p = (n2 * cosI - cos2) / (n2 * cosI + cos2);
    float3 r23s = (n2 * cos2 - n3 * cos3) / (n2 * cos2 + n3 * cos3);
    float3 r23p = (n3 * cos2 - n2 * cos3) / (n3 * cos2 + n2 * cos3);
    float3 delta = (4.0 * UNITY_PI * n2 * d * cos2) / float3(612.0, 549.0, 465.0);
    float3 c = cos(delta);
    float3 ps = r12s * r23s;
    float3 pp = r12p * r23p;
    float3 Rs = (r12s * r12s + r23s * r23s + 2.0 * ps * c) / (1.0 + ps * ps + 2.0 * ps * c);
    float3 Rp = (r12p * r12p + r23p * r23p + 2.0 * pp * c) / (1.0 + pp * pp + 2.0 * pp * c);
    return saturate(0.5 * (Rs + Rp));
}
// Beckmann の Smith のΛ（a = 1 / (α tanθ)。Walter らの有理式近似）
float bn_beckmann_lambda(float a)
{
    a = max(a, 1e-4);
    return (a < 1.6) ? (1.0 - 1.259 * a + 0.396 * a * a) / (3.535 * a + 2.181 * a * a) : 0.0;
}
// 鏡面反射の D × V（F と cos を掛ける前の BRDF）。BNSpecParams の分布・異方性に従う
// al: bn_spec_alpha の結果 / a: 等方のアルファ
float bn_spec_dv(float3 Nu, float3 Vu, float3 Ld, float3 H, float NoV, float NoL, float NoH, float LoH, float a, float2 al, BNSpecParams X)
{
    bool an = dot(X.Tu, X.Tu) > 0.5;
    float sin2V = max(1.0 - NoV * NoV, 0.0);
    float sin2L = max(1.0 - NoL * NoL, 0.0);
    float sin2H = max(1.0 - NoH * NoH, 0.0);
    float lenV2 = a * a * sin2V;       // (αx ToV)^2 + (αy BoV)^2（等方なら α^2 sin^2）
    float lenL2 = a * a * sin2L;
    float xyH = sin2H / (a * a);       // ToH^2 / αx^2 + BoH^2 / αy^2
    float ToH = 0.0, BoH = 0.0;
    if (an)
    {
        float3 Bu = cross(Nu, X.Tu);
        float ToV = dot(X.Tu, Vu), BoV = dot(Bu, Vu);
        float ToL = dot(X.Tu, Ld), BoL = dot(Bu, Ld);
        ToH = dot(X.Tu, H); BoH = dot(Bu, H);
        lenV2 = al.x * al.x * ToV * ToV + al.y * al.y * BoV * BoV;
        lenL2 = al.x * al.x * ToL * ToL + al.y * al.y * BoL * BoL;
        xyH = ToH * ToH / (al.x * al.x) + BoH * BoH / (al.y * al.y);
    }
    if (X.dist < 0.5)
    {
        // 異方性 GGX（高さ相関 Smith）
        float d = xyH + NoH * NoH;
        float D = 1.0 / (UNITY_PI * al.x * al.y * d * d + 1e-7);
        float Vis = 0.5 / max(NoL * sqrt(lenV2 + NoV * NoV) + NoV * sqrt(lenL2 + NoL * NoL), 1e-5);
        return D * Vis;
    }
    if (X.dist < 1.5)
    {
        // Beckmann（高さ相関 Smith）
        float n2 = max(NoH * NoH, 1e-6);
        float D = exp(-xyH / n2) / (UNITY_PI * al.x * al.y * n2 * n2 + 1e-7);
        float G2 = 1.0 / (1.0 + bn_beckmann_lambda(NoV * rsqrt(max(lenV2, 1e-10))) + bn_beckmann_lambda(NoL * rsqrt(max(lenL2, 1e-10))));
        return D * G2 / (4.0 * max(NoL * NoV, 1e-4));
    }
    // Ashikhmin-Shirley（Cycles と同じ式。alpha から指数 n = 2 / α^2 - 2）
    float2 aa = clamp(al, 0.01, 1.0);
    float nx = max(2.0 / (aa.x * aa.x) - 2.0, 0.0);
    float ny = max(2.0 / (aa.y * aa.y) - 2.0, 0.0);
    float e = an ? (nx * ToH * ToH + ny * BoH * BoH) / max(sin2H, 1e-5) : nx;
    float lobe = pow(max(NoH, 1e-6), e);
    float norm = sqrt((nx + 1.0) * (ny + 1.0)) / (8.0 * UNITY_PI);
    return norm * lobe / (max(LoH, 1e-6) * max(max(NoL, NoV), 1e-6));
}

// GGX（多重散乱の補正つき）。F0/F90 のシュリック、useFresnel=false なら反射率 = F0（Glossy BSDF 用）
// X: 異方性・分布（GGX / Beckmann / Ashikhmin-Shirley）・薄膜干渉。Beckmann / Ashikhmin-Shirley は Cycles と同じく多重散乱の補正なし
float3 bn_ggx_ex(BNInput IN, BNLightCtx L, float3 Nu, float3 F0, float3 F90, float perceptualRoughness, bool useFresnel, BNSpecParams X)
{
    float r = saturate(perceptualRoughness);
    float a = max(r * r, 0.002);
    float a2 = a * a;
    float NoV = max(abs(dot(Nu, IN.Vu)), 1e-4);
    bool hasT = dot(X.Tu, X.Tu) > 0.5;
    bool plain = (X.dist < 0.5) && !hasT;      // 等方 GGX（従来と同じ式）
    bool multi = X.dist < 0.5;
    bool film = useFresnel && (X.filmThickness > 0.1);
    float2 al = bn_spec_alpha(a, X);
    float2 AB = bn_env_brdf_approx(r, NoV);
    float Ess = AB.x + AB.y;
    float3 F0e = F0;
    if (film) F0e = bn_thin_film_fresnel(NoV, X.filmThickness, X.filmIor, F0);   // 環境光用: 視線方向の反射率
    float3 FssEss = useFresnel ? (F0e * AB.x + F90 * AB.y) : F0 * Ess;
    float3 Favg = useFresnel ? (F0e + (1.0 - F0e) / 21.0) : F0;
    float3 Fms = FssEss * Favg / (1.0 - (1.0 - Ess) * Favg);
    float3 albedo = multi ? FssEss + Fms * (1.0 - Ess) : FssEss;
    float3 comp = multi ? albedo / max(FssEss, 1e-4) : float3(1.0, 1.0, 1.0);

    if (L.passId == BN_PASSID_META_ALBEDO) return F0 * (r * r) * 0.5 * comp;   // UnityStandardMeta と同じ（SmoothnessToRoughness = 知覚ラフネスの 2 乗）
    if (L.passId == BN_PASSID_META_EMISSION) return 0.0;
    float3 result = 0;
    // 直接光
    float3 Ld = L.dirU;
    float NoL = saturate(dot(Nu, Ld));
    if (NoL > 0.0) {
        float3 H = (Ld + IN.Vu) * rsqrt(max(dot(Ld + IN.Vu, Ld + IN.Vu), 1e-8));
        float NoH = saturate(dot(Nu, H));
        float LoH = saturate(dot(Ld, H));
        float dv;
        if (plain) {
            float d = NoH * NoH * (a2 - 1.0) + 1.0;
            float D = a2 / (UNITY_PI * d * d + 1e-7);
            float lv = NoL * sqrt(NoV * NoV * (1.0 - a2) + a2);
            float ll = NoV * sqrt(NoL * NoL * (1.0 - a2) + a2);
            float Vis = 0.5 / max(lv + ll, 1e-5);
            dv = D * Vis;
        } else {
            dv = bn_spec_dv(Nu, IN.Vu, Ld, H, NoV, NoL, NoH, LoH, a, al, X);
        }
        float3 F = F0;
        if (useFresnel) F = film ? bn_thin_film_fresnel(LoH, X.filmThickness, X.filmIor, F0) : F0 + (F90 - F0) * bn_pow5(1.0 - LoH);
        result += dv * F * comp * UNITY_PI * NoL * L.color;
    }
    // 環境光
    if (L.isBase > 0.5) {
        float3 Nenv = Nu;
        if (hasT) {
            // 異方性: 環境の反射を滑らかな軸のほうへ曲げる（Filament の近似）。ラフネスが小さいほど弱める
            float3 S = (al.x >= al.y) ? cross(Nu, X.Tu) : X.Tu;
            float3 aN = IN.Vu - S * dot(S, IN.Vu);
            float l = dot(aN, aN);
            if (l > 1e-8) {
                float k = abs(al.x - al.y) / (al.x + al.y) * saturate(5.0 * r);
                Nenv = normalize(lerp(Nu, aN * rsqrt(l), k));
            }
        }
        result += bn_ambient_specular(IN, L, Nenv, r) * albedo;
    }
    #if defined(BN_LIGHTMAP_DIR)
    // 指向性ライトマップの主方向をライトとみなしたハイライト
    if (L.isBase > 0.5 && _BN_LightmapSpecular > 0.0)
    {
        float3 dl = L.lmDir.xyz * 2.0 - 1.0;
        float dlen = length(dl);
        float3 Ldl = dl / max(dlen, 1e-4);
        float NoLl = saturate(dot(Nu, Ldl));
        float3 Hl = (Ldl + IN.Vu) * rsqrt(max(dot(Ldl + IN.Vu, Ldl + IN.Vu), 1e-8));
        float dd = saturate(dot(Nu, Hl)); dd = dd * dd * (a2 - 1.0) + 1.0;
        float Dl = a2 / (UNITY_PI * dd * dd + 1e-7);
        float3 Fl = useFresnel ? (F0 + (F90 - F0) * bn_pow5(1.0 - saturate(dot(Ldl, Hl)))) : F0;
        result += Dl * 0.25 * Fl * comp * NoLl * L.lmColor * L.lmLimit * dlen * L.ao * _BN_LightmapSpecular;
    }
    #endif
    return result;
}
float3 bn_ggx(BNInput IN, BNLightCtx L, float3 Nu, float3 F0, float3 F90, float perceptualRoughness, bool useFresnel)
{
    return bn_ggx_ex(IN, L, Nu, F0, F90, perceptualRoughness, useFresnel, bn_spec_default());
}
float bn_dielectric_albedo(float f0, float perceptualRoughness, float NoV)
{
    float2 AB = bn_env_brdf_approx(saturate(perceptualRoughness), NoV);
    float Ess = AB.x + AB.y;
    float EssF = f0 * AB.x + AB.y;
    float Favg = f0 + (1.0 - f0) / 21.0;
    return EssF + EssF * Favg / (1.0 - (1.0 - Ess) * Favg) * (1.0 - Ess);
}
float3 bn_lambert(BNInput IN, BNLightCtx L, float3 Nu, float3 albedo)
{
    if (L.passId == BN_PASSID_META_ALBEDO) return albedo;
    if (L.passId == BN_PASSID_META_EMISSION) return 0.0;
    float3 r = saturate(dot(Nu, L.dirU)) * L.color;
    if (L.isBase > 0.5) r += bn_vertex_lights(IN.Pu, Nu) * L.limit + bn_ambient_diffuse(IN, L, Nu);
    return albedo * r;
}
// Oren-Nayar（Cycles の bsdf_oren_nayar.h と同じ式: Fujii の改良版 + OpenPBR の多重散乱項）。
// weight: ディフューズの重み（色など） / color: 多重散乱の計算に使う色（Cycles は saturate して使う）/ sigma: ラフネス
// 直接光だけ Oren-Nayar で、環境光・頂点ライトは（滑らかなので）ランバートのまま。sigma ≈ 0 ならランバートと同じ
float bn_on_G(float c)
{
    if (c < 1e-6) return (1.57079632679 - 2.0 / 3.0) - c;
    float s = sqrt(max(1.0 - c * c, 0.0));
    return s * (acos(min(c, 1.0)) - 2.0 / 3.0 - s * c) + 2.0 / 3.0 * (s / c) * (1.0 - s * s * s);
}
float3 bn_oren_nayar(BNInput IN, BNLightCtx L, float3 Nu, float3 weight, float3 color, float sigma)
{
    sigma = saturate(sigma);
    if (sigma < 1e-5) return bn_lambert(IN, L, Nu, weight);
    if (L.passId == BN_PASSID_META_ALBEDO) return weight;
    if (L.passId == BN_PASSID_META_EMISSION) return 0.0;
    const float k = 1.57079632679 - 2.0 / 3.0;
    float a = 1.0 / (UNITY_PI + sigma * k);
    float b = sigma * a;
    float omAp = sigma * k * a;                                  // 1 - a * pi（桁落ちを避けて直接求める）
    float omEavg = omAp - ((6.28318530718 - 5.6) / 3.0) * b;     // 1 - Eavg
    float3 alb = saturate(color);
    float3 Ems = (1.0 / UNITY_PI) * alb * ((1.0 - omEavg) / max(omEavg, 1e-6)) / (1.0 - alb * omEavg);
    float3 r = 0;
    float nl = saturate(dot(Nu, L.dirU));
    if (nl > 0.0)
    {
        float nv = saturate(dot(Nu, IN.Vu));
        float t = dot(L.dirU, IN.Vu) - nl * nv;
        if (t > 0.0) t /= max(nl, nv) + 1e-30;
        float3 multi = Ems * (omAp - b * bn_on_G(nv)) * (omAp - b * bn_on_G(nl));
        r = nl * (a + b * t + multi) * UNITY_PI * L.color;
    }
    if (L.isBase > 0.5) r += bn_vertex_lights(IN.Pu, Nu) * L.limit + bn_ambient_diffuse(IN, L, Nu);
    return weight * r;
}

// ---- BSDF ノード ------------------------------------------------------------------
// 法線はノードから Blender 空間で来るので Unity 空間へ変換して使う
// 0（BN_NORMAL_UNLINKED。BSDF の法線ソケットが未接続）なら、補間した法線 IN.Nu をそのまま使う（正規化し直さない）
#define BN_NORMAL_UNLINKED float3(0.0, 0.0, 0.0)
float3 bn_shading_normal(BNInput IN, float3 Nb)
{
    float3 n = bn_b2u(Nb);
    float l = dot(n, n);
    return (l > 1e-12) ? n * rsqrt(l) : IN.Nu;
}

BNClosure bn_bsdf_diffuse(BNInput IN, BNLightCtx L, float4 color, float roughness, float3 N)
{
    BNClosure c = bn_cl_zero();
    // Roughness は Cycles と同じく Oren-Nayar（0 ならランバート）
    c.color = bn_oren_nayar(IN, L, bn_shading_normal(IN, N), max(color.rgb, 0.0), color.rgb, roughness);
    return c;
}

BNClosure bn_bsdf_glossy(BNInput IN, BNLightCtx L, float4 color, float roughness, float3 N)
{
    BNClosure c = bn_cl_zero();
    float3 Nu = bn_shading_normal(IN, N);
    c.color = bn_ggx(IN, L, Nu, max(color.rgb, 0.0), max(color.rgb, 0.0), roughness, false);
    return c;
}
// 異方性・分布つき。Tb: Blender 空間の接線 / rotation: 0〜1 / dist: 0 GGX（MULTI_GGX も同じ）/ 1 Beckmann / 2 Ashikhmin-Shirley
BNClosure bn_bsdf_glossy_ex(BNInput IN, BNLightCtx L, float4 color, float roughness, float3 N, float3 Tb, float anisotropy, float rotation, float dist)
{
    BNClosure c = bn_cl_zero();
    float3 Nu = bn_shading_normal(IN, N);
    BNSpecParams X = bn_spec_make(Nu, Tb, anisotropy, rotation, 1.0, dist, 0.0, 1.0);
    c.color = bn_ggx_ex(IN, L, Nu, max(color.rgb, 0.0), max(color.rgb, 0.0), roughness, false, X);
    return c;
}

BNClosure bn_bsdf_metallic(BNInput IN, BNLightCtx L, float4 baseColor, float4 edgeTint, float roughness, float3 N)
{
    BNClosure c = bn_cl_zero();
    float3 Nu = bn_shading_normal(IN, N);
    c.color = bn_ggx(IN, L, Nu, saturate(baseColor.rgb), lerp(1.0, saturate(edgeTint.rgb), 0.5), roughness, true);
    return c;
}
// 異方性・分布・薄膜干渉つき（thickness: nm）
BNClosure bn_bsdf_metallic_ex(BNInput IN, BNLightCtx L, float4 baseColor, float4 edgeTint, float roughness, float3 N,
                              float3 Tb, float anisotropy, float rotation, float dist, float thickness, float filmIor)
{
    BNClosure c = bn_cl_zero();
    float3 Nu = bn_shading_normal(IN, N);
    BNSpecParams X = bn_spec_make(Nu, Tb, anisotropy, rotation, 0.0, dist, thickness, filmIor);
    c.color = bn_ggx_ex(IN, L, Nu, saturate(baseColor.rgb), lerp(1.0, saturate(edgeTint.rgb), 0.5), roughness, true, X);
    return c;
}

// ---- SSS (B担当) -------------------------------------------------------------------
// サブサーフェススキャタリングのリアルタイム近似（SSS ノードと Principled の Subsurface で共用）。
// Cycles の拡散プロファイル（Burley / ランダムウォーク）や画面空間のぼかしは行わず、次の 2 つだけを近似する:
//   1. 波長（RGB）ごとのラップ拡散: 平均自由行程 mfp = Radius × Scale [m] が長いチャンネルほど、明暗の境目を越えて光が回り込む
//      （初期値の Radius (1, 0.2, 0.1) なら赤がいちばん回り込み、境目が赤く色づく）
//   2. 薄い部分の透過光: 想定の厚み BN_SSS_THICKNESS を mfp でビア・ランバート減衰させ、逆光側から抜ける光を足す
#define BN_SSS_THICKNESS 0.02    // 想定の厚み [m]（耳・指先くらいの薄さ）
#define BN_SSS_WRAP_K    0.02    // ラップ量が飽和していく長さ [m]
#define BN_SSS_WRAP_MAX  0.75    // ラップ量の上限

float3 bn_sss_diffuse(BNInput IN, BNLightCtx L, float3 Nu, float3 albedo, float3 radius, float scale, float anisotropy)
{
    if (L.passId == BN_PASSID_META_ALBEDO) return albedo;
    if (L.passId == BN_PASSID_META_EMISSION) return 0.0;
    float3 mfp = max(radius, 0.0) * max(scale, 0.0);
    float3 wrap = BN_SSS_WRAP_MAX * mfp / (mfp + BN_SSS_WRAP_K);
    float NoL = dot(Nu, L.dirU);
    float3 r = saturate((NoL + wrap) / (1.0 + wrap)) * L.color;
    // 透過光（光が面の裏側にあり、カメラがその反対側にあるときに強い）
    float3 att = exp(-BN_SSS_THICKNESS / max(mfp, 1e-4));
    float3 Lb = L.dirU + Nu * 0.3;
    float vdl = saturate(dot(IN.Vu, -Lb * rsqrt(max(dot(Lb, Lb), 1e-8))));
    float back = saturate(0.5 - 2.0 * NoL);
    r += att * (pow(vdl, lerp(3.0, 12.0, saturate(anisotropy))) * back * 0.5) * L.color;
    if (L.isBase > 0.5) r += bn_vertex_lights(IN.Pu, Nu) * L.limit + bn_ambient_diffuse(IN, L, Nu);
    return albedo * r;
}
// ---- SSS (B担当) ここまで ----------------------------------------------------------

struct BNPrincipled
{
    float3 baseColor; float metallic; float roughness; float ior; float alpha; float3 N;
    float specularIorLevel; float3 specularTint;
    float transmission;
    float subsurfaceWeight; float3 subsurfaceRadius; float subsurfaceScale; float subsurfaceAniso;   // SSS (B担当)
    float coatWeight; float coatRoughness; float coatIor; float3 coatTint; float3 coatN;
    float sheenWeight; float sheenRoughness; float3 sheenTint;
    float3 emissionColor; float emissionStrength;
    float diffuseRoughness;
    float anisotropic; float anisotropicRotation; float3 T;
    float thinFilmThickness; float thinFilmIor;
};

BNClosure bn_bsdf_principled(BNInput IN, BNLightCtx L, BNPrincipled p)
{
    float3 Nu = bn_shading_normal(IN, p.N);
    float NoV = max(abs(dot(Nu, IN.Vu)), 1e-4);
    float metallic = saturate(p.metallic);
    float rough = saturate(p.roughness);
    float transmission = saturate(p.transmission) * (1.0 - metallic);
    float3 base = max(p.baseColor, 0.0);

    float f = (p.ior - 1.0) / (p.ior + 1.0);
    float f0d = saturate(f * f * 2.0 * max(p.specularIorLevel, 0.0));
    float3 F0 = lerp(f0d * p.specularTint, base, metallic);
    float3 F90 = lerp(saturate(2.0 * p.specularIorLevel), 1.0, metallic);

    BNSpecParams X = bn_spec_make(Nu, p.T, p.anisotropic, p.anisotropicRotation, 0.0, 0.0, p.thinFilmThickness, p.thinFilmIor);
    float3 spec = bn_ggx_ex(IN, L, Nu, F0, F90, rough, true, X);
    float Ed = bn_dielectric_albedo(f0d, rough, NoV);
    float3 diffAlbedo = base * (1.0 - metallic) * (1.0 - transmission) * saturate(1.0 - Ed);
    float3 diff = bn_oren_nayar(IN, L, Nu, diffAlbedo, base, p.diffuseRoughness);

    // Subsurface（SSS 近似。ベースカラーを散乱色として、拡散を SSS に置き換える）(B担当)
    if (p.subsurfaceWeight > 0.0)
        diff = lerp(diff, bn_sss_diffuse(IN, L, Nu, diffAlbedo, p.subsurfaceRadius, p.subsurfaceScale, p.subsurfaceAniso), saturate(p.subsurfaceWeight));

    // Sheen（簡易: 布のような縁の明るさ）
    if (p.sheenWeight > 0.0) {
        float edge = pow(1.0 - NoV, lerp(5.0, 1.5, saturate(p.sheenRoughness)));
        diff += bn_lambert(IN, L, Nu, p.sheenTint * p.sheenWeight * edge * (1.0 - metallic));
    }

    float3 col = diff + spec;

    // Coat（上に重ねる GGX 層）
    if (p.coatWeight > 0.0) {
        float3 Ncu = bn_shading_normal(IN, p.coatN);
        float cf = (p.coatIor - 1.0) / (p.coatIor + 1.0);
        float cf0 = cf * cf;
        float cNoV = max(abs(dot(Ncu, IN.Vu)), 1e-4);
        float cE = bn_dielectric_albedo(cf0, p.coatRoughness, cNoV);
        float cw = saturate(p.coatWeight);
        col *= lerp(1.0, p.coatTint * (1.0 - cE), cw);
        col += cw * bn_ggx(IN, L, Ncu, cf0, 1.0, p.coatRoughness, true);
    }

    // 透過（屈折は行わず、色付きの透過として扱う）
    float3 transp = transmission * base;

    // 放射
    if (L.passId != BN_PASSID_META_ALBEDO) col += p.emissionColor * p.emissionStrength;

    BNClosure c = bn_cl_zero();
    float a = saturate(p.alpha);
    c.color = col * a;
    c.transp = lerp(1.0, transp, a);
    return c;
}

// ---- Unity 拡張ノード用 -------------------------------------------------------------
float3 bn_light_dir_b(BNLightCtx L) { return bn_u2b(L.dirU); }


// ---- ベクトル系ノード（入力情報が必要なもの）------------------------------------------
// Normal Map: space 0 TANGENT, 1 OBJECT, 2 WORLD, 3 BLENDER_OBJECT, 4 BLENDER_WORLD
float3 bn_normal_map(BNInput IN, int space, float4 color, float strength)
{
    float3 c = 2.0 * (color.rgb - 0.5);
    float3 N;
    if (space == 0) {
        c.xy *= strength;
        c.z = lerp(1.0, c.z, saturate(strength));
        float3 N0 = (IN.backfacing > 0.5) ? -IN.N : IN.N;
        float3 B = IN.Tsign * cross(N0, IN.T);
        N = bn_safe_normalize(c.x * IN.T + c.y * B + c.z * N0);
        if (IN.backfacing > 0.5) N = -N;
        return (dot(N, N) > 0.0) ? N : IN.N;
    }
    if (space == 3 || space == 4) { c.y = -c.y; c.z = -c.z; }
    if (space == 0 || space == 1 || space == 3) N = bn_u2b(UnityObjectToWorldNormal(bn_b2u(c)));
    else N = bn_safe_normalize(c);
    if (IN.backfacing > 0.5) N = -N;
    if (strength != 1.0) N = bn_safe_normalize(IN.N + (N - IN.N) * max(strength, 0.0));
    return (dot(N, N) > 0.0) ? N : IN.N;
}

// Bump（高さの画面微分を使う。EEVEE と同じ方式）
float3 bn_bump(BNInput IN, float strength, float dist, float height, float3 N, bool invert)
{
    N = bn_safe_normalize(N);
    dist *= ((IN.backfacing > 0.5) ? -1.0 : 1.0) * (invert ? -1.0 : 1.0);
    float3 dPdx = ddx(IN.P);
    float3 dPdy = ddy(IN.P);
    float3 Rx = cross(dPdy, N);
    float3 Ry = cross(N, dPdx);
    float det = dot(dPdx, Rx);
    float dHdx = ddx(height);
    float dHdy = ddy(height);
    float3 surfgrad = dHdx * Rx + dHdy * Ry;
    strength = max(strength, 0.0);
    float3 r = bn_safe_normalize(abs(det) * N - dist * sign(det) * surfgrad);
    r = bn_safe_normalize(lerp(N, r, strength));
    return (dot(r, r) > 0.0) ? r : N;
}

// ---- カメラ空間 ---------------------------------------------------------------------
// Unity のビュー行列は -Z が前（OpenGL 式）なので、普通のカメラでも行列式は負になる。
// ミラー（VRChat のミラーなど）はこれに反射行列を掛けて描画するので、行列式が正になり、カメラ空間の X が反転する。
// そのままだとマットキャップなどが左右逆になり、実際に見たときと見え方が変わる。
// 行列式が正のときだけ X 軸を戻して、ミラーの中でも「鏡の向こうの位置から実際に見たとき」と同じカメラ空間にする。
float bn_view_flip() { return (determinant((float3x3)UNITY_MATRIX_V) > 0.0) ? -1.0 : 1.0; }
float4x4 bn_matrix_v()
{
    float4x4 m = UNITY_MATRIX_V;
    m[0] *= bn_view_flip();
    return m;
}
float4x4 bn_matrix_i_v()
{
    float4x4 m = UNITY_MATRIX_I_V;
    m._m00_m10_m20_m30 *= bn_view_flip();
    return m;
}

// Vector Transform: type 0 POINT, 1 VECTOR, 2 NORMAL / space 0 WORLD, 1 OBJECT, 2 CAMERA
float3 bn_to_unity_world(int type, int space, float3 v)
{
    if (space == 0) return bn_b2u(v);
    if (space == 1) {
        float3 u = bn_b2u(v);
        if (type == 0) return mul(unity_ObjectToWorld, float4(u, 1.0)).xyz;
        if (type == 1) return mul((float3x3)unity_ObjectToWorld, u);
        return mul(u, (float3x3)unity_WorldToObject);
    }
    // camera（Blender と Unity のカメラ空間は同じ向き）
    if (type == 0) return mul(bn_matrix_i_v(), float4(v, 1.0)).xyz;
    if (type == 1) return mul((float3x3)bn_matrix_i_v(), v);
    return mul(v, (float3x3)bn_matrix_v());
}
float3 bn_from_unity_world(int type, int space, float3 u)
{
    if (space == 0) return bn_u2b(u);
    if (space == 1) {
        float3 o;
        if (type == 0) o = mul(unity_WorldToObject, float4(u, 1.0)).xyz;
        else if (type == 1) o = mul((float3x3)unity_WorldToObject, u);
        else o = mul(u, (float3x3)unity_ObjectToWorld);
        return bn_u2b(o);
    }
    if (type == 0) return mul(bn_matrix_v(), float4(u, 1.0)).xyz;
    if (type == 1) return mul((float3x3)bn_matrix_v(), u);
    return mul(u, (float3x3)bn_matrix_i_v());
}
float3 bn_vector_transform(int type, int from, int to, float3 v)
{
    float3 r = (from == to) ? v : bn_from_unity_world(type, to, bn_to_unity_world(type, from, v));
    return (type == 2) ? bn_safe_normalize(r) : r;
}

// 画像: ノーマルマップとしてインポートされたテクスチャを「生の RGB」に戻す
float4 bn_unpack_normal_texture(float4 packed)
{
    return float4(UnpackNormal(packed) * 0.5 + 0.5, 1.0);
}
bool bn_uv_outside(float2 uv) { return any(uv < 0.0) || any(uv > 1.0); }

// ---- テクスチャ座標 -----------------------------------------------------------------
// Generated: Blender のオブジェクト座標をメッシュのバウンズで 0-1 に正規化したもの
float4 _BN_BoundsMin;
float4 _BN_BoundsMax;
float3 bn_generated(BNInput IN)
{
    float3 size = _BN_BoundsMax.xyz - _BN_BoundsMin.xyz;
    size = (abs(size) < 1e-6) ? float3(1.0, 1.0, 1.0) : size;
    return (IN.objP - _BN_BoundsMin.xyz) / size;
}

// 画像テクスチャの投影 (svm_image)
float2 bn_map_to_sphere(float3 co)
{
    co = (co - 0.5) * 2.0;
    float l = dot(co, co);
    if (l <= 0.0) return float2(0.0, 0.0);
    float u = (co.x == 0.0 && co.y == 0.0) ? 0.0 : (0.5 - atan2(co.x, co.y) * (0.5 / BN_PI));
    float v = 1.0 - bn_safe_acos(co.z / sqrt(l)) * (1.0 / BN_PI);
    return float2(u, v);
}
float2 bn_map_to_tube(float3 co)
{
    co = (co - 0.5) * 2.0;
    float len = sqrt(co.x * co.x + co.y * co.y);
    if (len <= 0.0) return float2(0.0, 0.0);
    return float2((1.0 - atan2(co.x / len, co.y / len) / BN_PI) * 0.5, (co.z + 1.0) * 0.5);
}
// Box 投影の重み（N はオブジェクト空間の法線）
float3 bn_box_weights(float3 N, float blend)
{
    N = abs(N);
    float3 w = 0;
    float limit = 0.5 * (1.0 + blend);
    if (N.x > limit * (N.x + N.y) && N.x > limit * (N.x + N.z)) w.x = 1.0;
    else if (N.y > limit * (N.x + N.y) && N.y > limit * (N.y + N.z)) w.y = 1.0;
    else if (N.z > limit * (N.x + N.z) && N.z > limit * (N.y + N.z)) w.z = 1.0;
    else if (blend > 0.0) {
        if (N.z < (1.0 - limit) * (N.y + N.x)) {
            w.x = saturate((N.x / (N.x + N.y) - 0.5 * (1.0 - blend)) / blend);
            w.y = 1.0 - w.x;
        }
        else if (N.x < (1.0 - limit) * (N.y + N.z)) {
            w.y = saturate((N.y / (N.y + N.z) - 0.5 * (1.0 - blend)) / blend);
            w.z = 1.0 - w.y;
        }
        else if (N.y < (1.0 - limit) * (N.x + N.z)) {
            w.x = saturate((N.x / (N.x + N.z) - 0.5 * (1.0 - blend)) / blend);
            w.z = 1.0 - w.x;
        }
        else {
            w = ((2.0 - limit) * N + (limit - 1.0)) / (2.0 * limit - 1.0);
        }
    }
    else w.x = 1.0;
    return w;
}
// Cubic 補間（B スプライン、バイリニア 4 回）
float4 bn_tex_cubic(Texture2D t, SamplerState s, float2 uv, float4 texel)
{
    float2 st = uv * texel.zw - 0.5;
    float2 i = floor(st);
    float2 f = st - i;
    float2 f2 = f * f, f3 = f2 * f;
    float2 w0 = (-f3 + 3.0 * f2 - 3.0 * f + 1.0) / 6.0;
    float2 w1 = (3.0 * f3 - 6.0 * f2 + 4.0) / 6.0;
    float2 w2 = (-3.0 * f3 + 3.0 * f2 + 3.0 * f + 1.0) / 6.0;
    float2 w3 = f3 / 6.0;
    float2 g0 = w0 + w1, g1 = w2 + w3;
    float2 h0 = (i - 0.5 + w1 / g0) * texel.xy;
    float2 h1 = (i + 1.5 + w3 / g1) * texel.xy;
    return g0.y * (g0.x * t.Sample(s, float2(h0.x, h0.y)) + g1.x * t.Sample(s, float2(h1.x, h0.y)))
         + g1.y * (g0.x * t.Sample(s, float2(h0.x, h1.y)) + g1.x * t.Sample(s, float2(h1.x, h1.y)));
}

// メタリック BSDF（物理的導体: 複素屈折率から F0 を求める）
BNClosure bn_bsdf_metallic_physical(BNInput IN, BNLightCtx L, float3 n, float3 k, float roughness, float3 N)
{
    BNClosure c = bn_cl_zero();
    float3 Nu = bn_shading_normal(IN, N);
    float3 F0 = ((n - 1.0) * (n - 1.0) + k * k) / max((n + 1.0) * (n + 1.0) + k * k, 1e-6);
    c.color = bn_ggx(IN, L, Nu, saturate(F0), 1.0, roughness, true);
    return c;
}
BNClosure bn_bsdf_metallic_physical_ex(BNInput IN, BNLightCtx L, float3 n, float3 k, float roughness, float3 N,
                                       float3 Tb, float anisotropy, float rotation, float dist, float thickness, float filmIor)
{
    BNClosure c = bn_cl_zero();
    float3 Nu = bn_shading_normal(IN, N);
    float3 F0 = ((n - 1.0) * (n - 1.0) + k * k) / max((n + 1.0) * (n + 1.0) + k * k, 1e-6);
    BNSpecParams X = bn_spec_make(Nu, Tb, anisotropy, rotation, 0.0, dist, thickness, filmIor);
    c.color = bn_ggx_ex(IN, L, Nu, saturate(F0), 1.0, roughness, true, X);
    return c;
}

// ---- Toon/Translucent/Sheen/SSS/Tangent/Wireframe/Light Falloff (B担当) ----------------
// 透過BSDF（Translucent）: 法線の反対側の Lambert（Cycles と同じ。裏側からの光を拡散的に拾う）
BNClosure bn_bsdf_translucent(BNInput IN, BNLightCtx L, float4 color, float3 N)
{
    BNClosure c = bn_cl_zero(); c.transp = 0;
    c.color = bn_lambert(IN, L, -bn_shading_normal(IN, N), max(color.rgb, 0.0));
    return c;
}

// トゥーンBSDF（Cycles の bsdf_toon と同じ定義）
//   角度 θ（ディフューズ: 法線とライトの角度 / 光沢: 反射ベクトルとライトの角度）が Size × 90° より小さいと 1、
//   そこから Smooth × 90° かけて 0 まで直線で下がる。立体角で正規化する（係数 1 / (2 (1 - cos(上限角)))。Unity の光の単位に合わせて π 倍済み）
#define BN_TOON_HALF_PI 1.5707963
float bn_toon_intensity(float maxAngle, float smoothAngle, float angle)
{
    return saturate((maxAngle + smoothAngle - angle) / max(smoothAngle, 1e-4));
}
// 立体角で平均した強さ（環境光用）。0〜a は 1、a〜sa は (a + s - θ) / s の直線、sinθ の重みで積分して cap の立体角で割る
float bn_toon_average(float a, float s, float sa)
{
    float cap = 1.0 - cos(a);
    float ramp = 0.0;
    if (s > 1e-4 && sa > a)
        ramp = (s * cos(a) + sin(a) - sin(sa) - (a + s - sa) * cos(sa)) / s;
    return saturate((cap + ramp) / max(1.0 - cos(sa), 1e-4));
}
BNClosure bn_bsdf_toon(BNInput IN, BNLightCtx L, float4 color, float size, float smoothness, float3 N, bool glossy)
{
    BNClosure c = bn_cl_zero(); c.transp = 0;
    float3 col = max(color.rgb, 0.0);
    if (L.passId == BN_PASSID_META_ALBEDO) { c.color = glossy ? 0.0 : col; return c; }
    if (L.passId == BN_PASSID_META_EMISSION) { c.color = 0.0; return c; }
    float3 Nu = bn_shading_normal(IN, N);
    float a = saturate(size) * BN_TOON_HALF_PI;
    float s = saturate(smoothness) * BN_TOON_HALF_PI;
    float sa = min(a + s, BN_TOON_HALF_PI);
    float NoL = dot(Nu, L.dirU);
    float cosA = NoL;
    float valid = step(1e-5, NoL);
    if (glossy)
    {
        cosA = dot(reflect(-IN.Vu, Nu), L.dirU);
        valid *= step(1e-5, dot(Nu, IN.Vu));
    }
    float inten = bn_toon_intensity(a, s, acos(saturate(cosA))) * step(1e-5, cosA) * valid;
    float norm = 0.5 / max(1.0 - cos(max(sa, 0.1)), 1e-4);
    float3 r = col * (inten * norm) * L.color;
    if (L.isBase > 0.5)
    {
        if (glossy) r += col * bn_ambient_specular(IN, L, Nu, saturate(sa / BN_TOON_HALF_PI));
        else r += col * (bn_ambient_diffuse(IN, L, Nu) * bn_toon_average(a, s, sa) + bn_vertex_lights(IN.Pu, Nu) * L.limit);
    }
    c.color = r;
    return c;
}

// シーンBSDF（Sheen）: Principled の Sheen と同じ縁の明るさ（視線が面に対して浅いほど明るい）に、
// ライトの当たり方（Lambert）と環境光を掛ける。分布: MICROFIBER（既定）は Principled と同じ広がり、ASHIKHMIN は縁に集まる
BNClosure bn_bsdf_sheen(BNInput IN, BNLightCtx L, float4 color, float roughness, float3 N, bool microfiber)
{
    BNClosure c = bn_cl_zero(); c.transp = 0;
    if (bn_is_meta(L)) { c.color = 0.0; return c; }
    float3 Nu = bn_shading_normal(IN, N);
    float NoV = saturate(abs(dot(Nu, IN.Vu)));
    float r = saturate(roughness);
    float edge = pow(1.0 - NoV, microfiber ? lerp(5.0, 1.5, r) : lerp(7.0, 2.0, r));
    c.color = bn_lambert(IN, L, Nu, max(color.rgb, 0.0) * edge);
    return c;
}

// サブサーフェススキャタリング: bn_sss_diffuse（上の SSS 近似）をそのままシェーダーにする
BNClosure bn_bsdf_sss(BNInput IN, BNLightCtx L, float4 color, float3 radius, float scale, float anisotropy, float3 N)
{
    BNClosure c = bn_cl_zero(); c.transp = 0;
    c.color = bn_sss_diffuse(IN, L, bn_shading_normal(IN, N), max(color.rgb, 0.0), radius, scale, anisotropy);
    return c;
}

// ライトフォールオフ: Cycles は Quadratic = 強さ / Linear = 強さ × 距離 / Constant = 強さ × 距離²、
// Smooth > 0 なら距離² / (Smooth + 距離²) を掛けて近距離の明るさを抑える。
// 距離はポイント / スポットライトの追加ライトのパス（ForwardAdd）だけ。それ以外（メインライト・環境光・影・Meta）は
// EEVEE と同じく強さをそのまま返す
void bn_light_falloff(BNLightCtx L, float strength, float smoothness, out float quadratic, out float lin, out float cst)
{
    quadratic = strength; lin = strength; cst = strength;
    if (L.dist < 0.0) return;
    float d = max(L.dist, 1e-4);
    float d2 = d * d;
    float sm = (smoothness > 0.0) ? d2 / (smoothness + d2) : 1.0;
    quadratic = strength * sm;
    lin = strength * d * sm;
    cst = strength * d2 * sm;
}

// タンジェント: 法線に直交するように直す（Cycles と同じ cross(N, normalize(cross(T, N)))）
float3 bn_tangent_orthogonalize(BNInput IN, float3 t)
{
    float3 B = bn_safe_normalize(cross(t, IN.N));
    float3 r = bn_safe_normalize(cross(IN.N, B));
    // BNType.Vector values are Blender-space; IN.N / IN.T and r are Unity-space.
    return bn_u2b((dot(r, r) > 0.0) ? r : bn_safe_normalize(IN.T));
}
// 放射状: 生成座標の中心を通る軸のまわりの接線方向（axis 0 X / 1 Y / 2 Z）
float3 bn_tangent_radial(BNInput IN, int axis)
{
    float3 g = bn_generated(IN) - 0.5;
    float3 t;
    if (axis == 0) t = float3(0.0, -g.z, g.y);
    else if (axis == 1) t = float3(-g.z, 0.0, g.x);
    else t = float3(-g.y, g.x, 0.0);
    t = bn_vector_transform(2, 1, 0, t);   // オブジェクト空間 → ワールド空間（法線として）
    return bn_tangent_orthogonalize(IN, t);
}
// UV マップ（UV0）: メッシュの接線
float3 bn_tangent_uv0(BNInput IN)
{
    return bn_tangent_orthogonalize(IN, IN.T);
}
// UV マップ（UV1〜UV3）: メッシュに接線がないので、画面微分から U が増える方向を求める
float3 bn_tangent_from_uv(BNInput IN, float2 uv)
{
    float3 dp1 = ddx(IN.P);
    float3 dp2 = ddy(IN.P);
    float2 duv1 = ddx(uv);
    float2 duv2 = ddy(uv);
    float det = duv1.x * duv2.y - duv2.x * duv1.y;
    float3 t = dp1 * duv2.y - dp2 * duv1.y;
    if (abs(det) < 1e-20) return bn_tangent_orthogonalize(IN, IN.T);
    return bn_tangent_orthogonalize(IN, (det < 0.0) ? -t : t);
}

// ワイヤーフレーム（近似）: 重心座標がないので、画面空間の微分で「面の向きが変わる辺（折れ目）」だけを検出する。
// 隣り合うピクセルの位置の差（ddx_fine / ddy_fine）から面の法線を作り、2×2 のピクセルの中で法線が変わっていれば辺とみなす。
// 線の太さは約 2 ピクセル（Size が細いと薄くなる）。平らな面の中の辺は出ない。ピクセルシェーダーでのみ使える
float bn_wireframe(BNInput IN, float size, bool pixelSize)
{
    float3 dx = ddx_fine(IN.camP);
    float3 dy = ddy_fine(IN.camP);
    float3 n = cross(dy, dx);
    n *= rsqrt(max(dot(n, n), 1e-30));
    float chg = length(ddx_fine(n)) + length(ddy_fine(n));
    float edge = smoothstep(0.1, 0.25, chg);
    float footprint = max(length(dx), 1e-6);   // 1 ピクセルの大きさ [m]
    float widthPx = pixelSize ? size : size / footprint;
    return edge * saturate(widthPx * 0.5);
}
// ---- Toon/Translucent/Sheen/SSS/Tangent/Wireframe/Light Falloff (B担当) ここまで ------

// ---- Unity 拡張ノード --------------------------------------------------------------
float4 bn_light_ambient(BNInput IN, BNLightCtx L)
{
    return float4(L.isBase * bn_ambient_diffuse(IN, L, IN.Nu), 1.0);
}

// ---- Hair BSDF (C担当) -----------------------------------------------------------------
// Hair BSDF / Principled Hair BSDF のリアルタイム近似。
//   毛 1 本を接線 T の円柱とみなし、Marschner / Chiang の R・TT・TRT ローブを
//   「縦方向（接線とのなす角）= ガウス分布」×「横方向（接線まわりの角）= 解析的な近似」で評価する（Kajiya-Kay より Cycles に近い）。
//   縦方向 M は ∫M cosθ dθ = 1、横方向 N は ∫N dφ = 1 になるよう正規化している。
//   ライトは「f × π × ライトの色」（BSDF の cos は毛の向きによる面積で打ち消される）。毛束どうしの多重散乱は
//   Kajiya-Kay の拡散項と環境光の拡散で足す。環境の鏡面反射は計算しない。
#define BN_HAIR_SQRT2PI 2.5066283

float bn_hair_gauss(float x, float s)
{
    s = max(s, 1e-3);
    return exp(-0.5 * x * x / (s * s)) / (BN_HAIR_SQRT2PI * s);
}
// 毛の接線（Blender 空間 → Unity 空間の単位ベクトル）
float3 bn_hair_tangent(BNInput IN, float3 Tb)
{
    float3 t = bn_b2u(Tb);
    float l = dot(t, t);
    return (l > 1e-12) ? t * rsqrt(l) : float3(0.0, 1.0, 0.0);
}
// UV の V 方向（Tangent 未接続で「従法線」を選んだとき。bn_normal_map と同じ求め方）
float3 bn_hair_bitangent(BNInput IN)
{
    // HairTangent passes this through bn_hair_tangent, which expects Blender-space.
    return bn_u2b(IN.Tsign * cross(IN.N, IN.T));
}

struct BNHairGeo
{
    float thetaI, thetaO;   // 接線に対する仰角（asin(dot(T, w))）。i = ライト、o = 視線
    float cosTi, cosTo, sinTo;
    float cosThetaD;        // cos((θi - θo) / 2)
    float phi;              // 接線まわりの方位差 0〜π（0 = 同じ側 = 後方散乱、π = 反対側 = 前方透過）
};
BNHairGeo bn_hair_geo(float3 T, float3 Wi, float3 Wo)
{
    BNHairGeo g;
    float sI = clamp(dot(T, Wi), -1.0, 1.0);
    float sO = clamp(dot(T, Wo), -1.0, 1.0);
    g.thetaI = asin(sI);
    g.thetaO = asin(sO);
    g.cosTi = sqrt(max(1.0 - sI * sI, 0.0));
    g.cosTo = sqrt(max(1.0 - sO * sO, 0.0));
    g.sinTo = sO;
    g.cosThetaD = cos(0.5 * (g.thetaI - g.thetaO));
    float3 pI = Wi - T * sI;
    float3 pO = Wo - T * sO;
    float d = dot(pI, pI) * dot(pO, pO);
    float cp = (d > 1e-10) ? dot(pI, pO) * rsqrt(d) : 1.0;
    g.phi = acos(clamp(cp, -1.0, 1.0));
    return g;
}
// 縦方向のローブ M。x = θi + θo'（ピークで 0）、sigma = θi 側の標準偏差。cosTo は視線の接線に対する cos
float bn_hair_M(float x, float sigma, float cosTo)
{
    sigma = max(sigma, 0.02);
    float z = BN_HAIR_SQRT2PI * sigma * tanh(min(1.3329 / sigma, 10.0));   // ∫exp dθ（±90° で打ち切り。erf を tanh で近似）
    float d = max(cosTo, 0.1) * z;
    d = lerp(d, 2.0, saturate(sigma - 0.5));                               // 粗いときは球面上でほぼ一様（M = 1/2）
    return exp(-0.5 * x * x / (sigma * sigma)) / d;
}
float bn_hair_fresnel(float c, float eta)
{
    float f0 = (eta - 1.0) / (eta + 1.0);
    f0 *= f0;
    return f0 + (1.0 - f0) * bn_pow5(1.0 - saturate(c));
}
float bn_hair_sigma_fac(float radialRoughness)
{
    float x = saturate(radialRoughness);
    return (((((0.245 * x) + 5.574) * x - 10.73) * x + 2.532) * x - 0.215) * x + 5.969;
}
// Cycles の bsdf_principled_hair_sigma_from_reflectance: 色 → 吸収係数
float3 bn_hair_sigma_reflectance(float3 color, float radialRoughness)
{
    float3 s = log(max(color, 1e-4)) / bn_hair_sigma_fac(radialRoughness);
    return s * s;
}
// Cycles のメラニン濃度 → 吸収係数（ランダム・0..1 → 0..∞ の変換・ティントまで同じ）
float3 bn_hair_sigma_melanin(float melanin, float redness, float3 tint, float randomColor, float rnd, float radialRoughness)
{
    float m = melanin * (1.0 + 2.0 * (rnd - 0.5) * saturate(randomColor));
    m = -log(max(1.0 - m, 0.0001));
    float eu = m * (1.0 - redness);
    float ph = m * redness;
    float3 sM = eu * float3(0.506, 0.841, 1.653) + ph * float3(0.343, 0.733, 1.924);
    return sM + bn_hair_sigma_reflectance(tint, radialRoughness);
}
// 吸収係数 → 毛束全体の拡散色（bn_hair_sigma_reflectance の逆）
float3 bn_hair_diffuse_color(float3 sigmaA, float radialRoughness)
{
    return exp(-bn_hair_sigma_fac(radialRoughness) * sqrt(max(sigmaA, 0.0)));
}
// 環境光（ライトプローブ・頂点ライト）の拡散。毛の向きは見ないので、面の法線で読む
float3 bn_hair_ambient(BNInput IN, BNLightCtx L)
{
    if (L.isBase < 0.5) return 0.0;
    return bn_vertex_lights(IN.Pu, IN.Nu) * L.limit + bn_ambient_diffuse(IN, L, IN.Nu);
}

// Chiang の 3 ローブ（R, TT, TRT）+ 残りの散乱。u = 縦粗さの標準偏差、s = 横方向の尺度
// alpha = キューティクルの傾き（Offset）、m0 = コートで R ローブを絞る係数、w = (R, TT, TRT) の重み
float3 bn_hair_chiang(BNHairGeo g, float3 sigmaA, float u, float s, float m0, float eta, float alpha, float3 w)
{
    eta = max(eta, 1.01);
    float sinTt = g.sinTo / eta;
    float cosTt = sqrt(max(1.0 - sinTt * sinTt, 1e-3));
    float etap = sqrt(max(eta * eta - g.sinTo * g.sinTo, 1e-3)) / max(g.cosTo, 0.05);
    float x0 = g.thetaI + g.thetaO;

    // R: 表面反射（無色）。方位 N = cos(φ/2) / 4
    float cH = cos(0.5 * g.phi);
    float fR = bn_hair_fresnel(g.cosThetaD * cH, eta);
    float3 r = fR * (0.25 * cH) * bn_hair_M(x0 + 2.0 * alpha, max(u * m0, 0.03), g.cosTo);

    // TT: 毛の中を抜ける透過（φ = π 付近に集まる）。通る長さを φ から求めた h で決める
    float dl = UNITY_PI - g.phi;
    float gT = min(dl / max(2.0 * (1.0 - 1.0 / etap), 0.2), 1.5708);
    float hT = sin(gT);
    float fT = bn_hair_fresnel(g.cosThetaD * cos(gT), eta);
    float cosGtT = sqrt(max(1.0 - (hT / etap) * (hT / etap), 1e-3));
    float3 Tt = exp(-sigmaA * (2.0 * cosGtT / cosTt));
    float3 tt = ((1.0 - fT) * (1.0 - fT)) * Tt * bn_hair_gauss(dl, sqrt(0.25 + 2.25 * s * s))
              * bn_hair_M(x0 - alpha, 0.5 * u, g.cosTo);

    // TRT: 内側で 1 回反射してから出る（後方に広がる。2 つ目のハイライトは縦方向のずれで出る）
    float gR = min(g.phi / max(4.0 / etap - 2.0, 0.3), 1.2);
    float hR = sin(gR);
    float fRR = bn_hair_fresnel(g.cosThetaD * cos(gR), eta);
    float cosGtR = sqrt(max(1.0 - (hR / etap) * (hR / etap), 1e-3));
    float3 T2 = exp(-sigmaA * (2.0 * cosGtR / cosTt));
    float3 aTRT = ((1.0 - fRR) * (1.0 - fRR)) * fRR * T2 * T2;
    float3 trt = aTRT * bn_hair_gauss(g.phi, sqrt(0.36 + 2.25 * s * s)) * bn_hair_M(x0 - 3.0 * alpha, 2.0 * u, g.cosTo);
    // それ以上の内部反射の合計（全方向に一様）
    float3 aRes = aTRT * fRR * T2 / max(1.0 - T2 * fRR, 0.05);
    float3 res = aRes * (0.5 / UNITY_PI) * bn_hair_M(x0, 2.0 * u, g.cosTo);

    return w.x * r + w.y * tt + w.z * (trt + res);
}

// Principled Hair BSDF（Chiang。Huang も同じ近似）
// sigmaA: 吸収係数、roughness / radialRoughness: 0..1、coat: Chiang の Coat、w: (R, TT, TRT) の重み（Huang の Reflection / Transmission / Secondary Reflection）
BNClosure bn_bsdf_hair_principled(BNInput IN, BNLightCtx L, float3 sigmaA, float roughness, float radialRoughness,
                                  float coat, float ior, float offset, float3 w, float3 Tb)
{
    BNClosure c = bn_cl_zero(); c.transp = 0;
    float b = saturate(roughness);
    float rr = saturate(radialRoughness);
    float3 Cd = bn_hair_diffuse_color(sigmaA, rr);
    if (L.passId == BN_PASSID_META_ALBEDO) { c.color = Cd; return c; }
    if (L.passId == BN_PASSID_META_EMISSION) { c.color = 0; return c; }

    float u = 0.726 * b + 0.812 * b * b + 3.7 * pow(b, 20.0);                        // Cycles の v = u^2
    float s = (0.265 * rr + 1.194 * rr * rr + 5.372 * pow(rr, 22.0)) * 0.6266571;    // sqrt(π/8) を掛けた横方向の尺度
    float3 T = bn_hair_tangent(IN, Tb);
    float3 result = 0;
    float3 Ld = L.dirU;
    if (dot(Ld, Ld) > 0.0)
    {
        BNHairGeo g = bn_hair_geo(T, Ld, IN.Vu);
        result += bn_hair_chiang(g, sigmaA, u, s, 1.0 - saturate(coat), ior, offset, w) * UNITY_PI * L.color;
        // 毛束どうしの多重散乱（Kajiya-Kay の拡散。Cycles は経路追跡で出るぶん）
        result += Cd * (0.5 * g.cosTi) * L.color;
    }
    result += Cd * bn_hair_ambient(IN, L);
    c.color = max(result, 0.0);
    return c;
}

// Hair BSDF（反射 / 透過のどちらか 1 つ。縦方向の粗さ = RoughnessU、横方向の粗さ = RoughnessV、Offset = ハイライトのずれ）
BNClosure bn_bsdf_hair(BNInput IN, BNLightCtx L, float4 color, float offset, float roughU, float roughV, float3 Tb, bool transmission)
{
    BNClosure c = bn_cl_zero(); c.transp = 0;
    float3 base = max(color.rgb, 0.0);
    if (L.passId == BN_PASSID_META_ALBEDO) { c.color = base; return c; }
    if (L.passId == BN_PASSID_META_EMISSION) { c.color = 0; return c; }

    float ru = max(roughU, 0.01);
    float rv = max(roughV, 0.01);
    float3 T = bn_hair_tangent(IN, Tb);
    float3 result = 0;
    float3 Ld = L.dirU;
    if (dot(Ld, Ld) > 0.0)
    {
        BNHairGeo g = bn_hair_geo(T, Ld, IN.Vu);
        float M = bn_hair_M(g.thetaI + g.thetaO - 2.0 * offset, 2.0 * ru, g.cosTo);   // θh = (θi + θo) / 2 が Offset のとき最大
        float N = transmission
            ? bn_hair_gauss(UNITY_PI - g.phi, rv) / tanh(min(2.665 / rv, 10.0))        // φ = π を中心にした横方向の広がり
            : 0.25 * cos(0.5 * g.phi);
        result += base * (M * N * UNITY_PI) * L.color;
    }
    result += base * bn_hair_ambient(IN, L);
    c.color = max(result, 0.0);
    return c;
}
// ---- Hair BSDF (C担当) ここまで --------------------------------------------------------

#endif // BN_LIGHTING_INCLUDED
