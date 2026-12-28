// =============================================================================
//  BNExtra.cginc  —  Noodle Shader : Blender のノードグループの代わりになる独自ノード
//  （BNCore / BNProcedural の後にインクルードする）
// =============================================================================
#ifndef BN_EXTRA_INCLUDED
#define BN_EXTRA_INCLUDED

// ---- アンタイリングマップ ------------------------------------------------------------
// Untiling 系ノードグループと同じ考え方の計算:
//   UV × Scale → ノイズ 2 枚（Linear Light）で揺らす → 4D ボロノイでセル分け
//   → セルの中心からの位置をセルごとの角度で回転し、(1 - Hide Seams) 倍して (0.5, 0.5) へ
// oAngle / oScale はミップ選択用の微分の計算に使う
void bn_untiling_map(float3 vec, float scale, float edgeWobble, float edgeBlend, float blendScale, float hideSeams, float seed,
                     out float3 oVec, out float4 oCell, out float oAngle, out float oScale)
{
    // Vector Math (SCALE)
    float3 P = vec * scale;

    // Noise Texture / Noise Texture.001（2D, fBM, Detail 0, Roughness 0.5, Lacunarity 2, Normalize）
    // Linear Light は係数 0 なら A のままでノイズを使わないので、そのときは呼ばない（結果は同じ）
    float tw = saturate(edgeWobble / 3.0), tb = saturate(edgeBlend / 3.0);
    float f1 = 0.0, f2 = 0.0; float4 c1 = 0, c2 = 0;
    if (tw > 0.0) bn_node_noise(2, P, 0.0, 3.0, 0.0, 0.5, 2.0, 0.0, 1.0, 0.0, 0, true, 3, f1, c1);
    if (tb > 0.0) bn_node_noise(2, P, 0.0, 5.0 * bn_safe_pow(10.0, blendScale), 0.0, 0.5, 2.0, 0.0, 1.0, 0.0, 0, true, 3, f2, c2);

    // Mix / Mix.001（Linear Light, 係数を制限）
    float3 m1 = bn_mix_color(BN_MIX_LINEAR, tw, P, c1.rgb);
    float3 m2 = bn_mix_color(BN_MIX_LINEAR, tb, m1, c2.rgb);

    // Voronoi Texture（4D, F1, ユークリッド, Scale 1, Randomness 1, W = Seed）
    float vd, vw, vr; float4 vc; float3 vp;
    bn_node_voronoi(4, 0, 0, m2, seed, 1.0, 0.0, 0.5, 2.0, 1.0, 0.5, 1.0, false, vd, vc, vp, vw, vr);

    // セルの中心からの位置
    float3 d = P - vp;

    // Voronoi のカラー → 値 → Map Range（0.1〜0.9 → 0〜2π）
    float angle = bn_map_range(0, bn_c2f(vc), 0.10000000149011612, 0.8999999761581421, 0.0, 6.2831854820251465, 4.0, false);

    // Math (1 - Hide Seams) → Mapping.001（Point, 位置 (0.5, 0.5, 0), 回転 (0, 0, angle)）
    float s = 1.0 - hideSeams;
    oVec = bn_mapping(0, d, float3(0.5, 0.5, 0.0), float3(0.0, 0.0, angle), float3(s, s, s));
    oCell = float4(vc.rgb, 1.0);
    oAngle = angle;
    oScale = scale * s;
}

// セルの境目で座標が飛ぶので、テクスチャのミップ選択には「連続な部分」の微分を使う
// （xy = ddx, zw = ddy。ピクセルシェーダーでのみ使える）
float4 bn_untiling_grad(float3 vec, float angle, float k)
{
    float sa, ca;
    sincos(angle, sa, ca);
    float2 dx = ddx(vec.xy) * k;
    float2 dy = ddy(vec.xy) * k;
    return float4(ca * dx.x - sa * dx.y, sa * dx.x + ca * dx.y, ca * dy.x - sa * dy.y, sa * dy.x + ca * dy.y);
}

// ---- アンタイリングマップ（回転なし） ------------------------------------------------
// セルごとにテクスチャをずらすだけで回転しない。モードは 2 つ:
//   ヘックスタイリング: 三角格子の 3 頂点ごとにずらした座標で読み、境目をなめらかに混ぜる
//     （Mikkelsen 2022 "Practical Real-Time Hex-Tiling" の方式。混ぜるのは画像テクスチャ側の bn_hex_blend）
//   目地合わせ: 四角いマス目ごとに「1 / 分割数」の倍数だけずらし、切れ目が目地の上に来るようにする

// 三角格子で p を囲む 3 頂点と重み
void bn_hex_grid(float2 p, out float3 w, out float2 v1, out float2 v2, out float2 v3)
{
    float2 sk = float2(p.x - 0.57735027 * p.y, 1.15470054 * p.y);
    float2 b = floor(sk);
    float3 t = float3(frac(sk), 0.0);
    t.z = 1.0 - t.x - t.y;
    float s = step(0.0, -t.z);
    float s2 = 2.0 * s - 1.0;
    w = float3(-t.z * s2, s - t.y * s2, s - t.x * s2);
    v1 = b + float2(s, s);
    v2 = b + float2(s, 1.0 - s);
    v3 = b + float2(1.0 - s, s);
}

// oUV12 = (座標1, 座標2), oUV3W = (座標3, -, -), oW = (重み1〜3, 混ぜ方の鋭さ)
void bn_untiling_hex(float3 vec, float scale, float cellSize, float edgeBlend, float seed,
                     out float3 oVec, out float4 oCell, out float4 oUV12, out float4 oUV3, out float4 oW)
{
    float2 P = vec.xy * scale;
    float3 w; float2 v1, v2, v3;
    bn_hex_grid(P / max(cellSize, 1e-4), w, v1, v2, v3);
    float3 h1 = bn_hash_f3_f3(float3(v1, seed));
    float3 h2 = bn_hash_f3_f3(float3(v2, seed));
    float3 h3 = bn_hash_f3_f3(float3(v3, seed));
    float2 uv1 = P + h1.xy, uv2 = P + h2.xy, uv3 = P + h3.xy;
    oUV12 = float4(uv1, uv2);
    oUV3 = float4(uv3, 0.0, 0.0);
    // エッジのブレンド 0 → 鋭い（指数 32）、1 → なめらか（指数 2）
    oW = float4(w, exp2(lerp(5.0, 1.0, saturate(edgeBlend))));

    // 画像テクスチャ以外につないだとき用: いちばん重みの大きい頂点の座標と色
    bool a = w.x >= w.y && w.x >= w.z;
    bool b = !a && w.y >= w.z;
    float2 uv = a ? uv1 : (b ? uv2 : uv3);
    float3 c = a ? h1 : (b ? h2 : h3);
    oVec = float3(uv, vec.z * scale);
    oCell = float4(c, 1.0);
}

// 3 つのサンプルを重みで混ぜる（明るいほうを優先してコントラストを保つ）
float4 bn_hex_blend(float4 c1, float4 c2, float4 c3, float4 w)
{
    const float3 L = float3(0.299, 0.587, 0.114);
    float3 lum = float3(dot(c1.rgb, L), dot(c2.rgb, L), dot(c3.rgb, L));
    float3 W = lerp(1.0, lum, 0.6) * pow(max(w.xyz, 0.0), w.w);
    W /= max(W.x + W.y + W.z, 1e-6);
    return W.x * c1 + W.y * c2 + W.z * c3;
}

void bn_untiling_grid(float3 vec, float scale, float cellSize, float divX, float divY, float seed,
                      out float3 oVec, out float4 oCell)
{
    float2 P = vec.xy * scale;
    float2 d = max(round(float2(divX, divY)), 1.0);
    // マス目の大きさも「1 / 分割数」の倍数にそろえて、マス目の境目も目地に乗せる
    float2 cs = max(round(cellSize * d), 1.0) / d;
    float2 id = floor(P / cs);
    float3 h = bn_hash_f3_f3(float3(id, seed));
    oVec = float3(P + floor(h.xy * d) / d, vec.z * scale);
    oCell = float4(h, 1.0);
}

// =============================================================================
//  レンガ倉庫街シーン用に追加したノード（ワールド向け）
// =============================================================================

// ---- 目・インスタンス -------------------------------------------------------------
uint bn_eye_index()
{
    #if defined(UNITY_STEREO_INSTANCING_ENABLED) || defined(UNITY_STEREO_MULTIVIEW_ENABLED) || defined(UNITY_SINGLE_PASS_STEREO)
    return unity_StereoEyeIndex;
    #else
    return 0;
    #endif
}

// ---- オブジェクト情報のランダム ---------------------------------------------------
// source: 0 オブジェクト原点のハッシュ（GPU インスタンシングでもインスタンスごとの原点なので安定） / 1 マテリアルのプロパティ
// _BN_ObjectRandom / _BN_ObjectIndex はインスタンスごとのプロパティ（MaterialPropertyBlock で配ればインスタンシングでも別々の値）
float _BN_ObjectSeed;
UNITY_INSTANCING_BUFFER_START(BNObjectProps)
    UNITY_DEFINE_INSTANCED_PROP(float, _BN_ObjectRandom)
    UNITY_DEFINE_INSTANCED_PROP(float, _BN_ObjectIndex)    // オブジェクト情報のオブジェクトインデックス（Blender の Pass Index の代わり）
UNITY_INSTANCING_BUFFER_END(BNObjectProps)
float bn_object_index() { return UNITY_ACCESS_INSTANCED_PROP(BNObjectProps, _BN_ObjectIndex); }
float bn_object_random(BNInput IN, int source)
{
    if (source == 1) return frac(UNITY_ACCESS_INSTANCED_PROP(BNObjectProps, _BN_ObjectRandom));
    return bn_hash_f4_f(float4(IN.objOrigin, _BN_ObjectSeed));
}

// ---- ライトパス -----------------------------------------------------------------
// ShadowCaster パスはカメラの深度テクスチャ（_CameraDepthTexture）を作るのにも使われる。
// そのときは影のバイアスが 0 なので、ライトの影と見分ける（バイアスを 0 にしたライトの影は深度テクスチャ扱いになる）
bool bn_is_camera_depth(BNLightCtx L)
{
    #if defined(SHADOWS_CUBE)
    return false;
    #else
    return L.passId == BN_PASSID_SHADOW && all(unity_LightShadowBias == 0.0);
    #endif
}
float bn_is_shadow_ray(BNLightCtx L) { return (L.passId == BN_PASSID_SHADOW && !bn_is_camera_depth(L)) ? 1.0 : 0.0; }
// 反射: ミラー（ビュー行列の行列式が正 = VRChat のミラーなど）か、_Udon_BN_IsReflectionPass を 1 にしたカメラで描画中
float bn_reflection_pass() { return (bn_view_flip() < 0.0 || _Udon_BN_IsReflectionPass > 0.5) ? 1.0 : 0.0; }
float bn_is_reflection_ray(BNLightCtx L) { return (L.passId == BN_PASSID_SHADOW || bn_is_meta(L)) ? 0.0 : bn_reflection_pass(); }
float bn_is_camera_ray(BNLightCtx L)
{
    if (bn_is_camera_depth(L)) return 1.0;   // 深度テクスチャはカメラから見たものとして描く
    return (L.passId == BN_PASSID_SHADOW || bn_is_meta(L)) ? 0.0 : 1.0 - bn_reflection_pass();
}

// ---- シーン深度（_CameraDepthTexture） ---------------------------------------------
#if defined(BN_FEATURE_SCENE_DEPTH)
UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
#endif
// scene: 画面のこのピクセルに見えている一番手前の不透明物までの深度 / surface: この面の深度（どちらもカメラからの距離, m）
void bn_scene_depth(BNInput IN, BNLightCtx L, float dist, out float scene, out float surface, out float thickness, out float fade)
{
    surface = -IN.camP.z;
    scene = surface + max(dist, 0.0);   // 影・Meta パス・頂点では深度テクスチャを読まない（不透明扱い）
    #if defined(BN_FEATURE_SCENE_DEPTH)
    if (L.passId != BN_PASSID_SHADOW && !bn_is_meta(L) && IN.screen.w > 0.0)
        scene = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE_PROJ(_CameraDepthTexture, UNITY_PROJ_COORD(IN.screen)));
    #endif
    thickness = max(scene - surface, 0.0);
    fade = saturate(thickness / max(dist, 1e-5));
}

// ---- 平面反射 -------------------------------------------------------------------
// 歪み: シェーディング法線と面の法線の差をビュー空間で画面のずれにする
// 反射テクスチャは目ごとのフルサイズなので、ステレオ変換前の画面座標（ComputeNonStereoScreenPos と同じ）を使う
float2 bn_planar_uv(BNInput IN, float3 N, float distortion)
{
    float4 sp = IN.screen;
    #if defined(UNITY_SINGLE_PASS_STEREO)
    float4 so = unity_StereoScaleOffset[unity_StereoEyeIndex];
    sp.xy = (sp.xy - so.zw * sp.w) / so.xy;
    #endif
    float2 uv = sp.xy / max(sp.w, 1e-6);
    float3 d = mul((float3x3)UNITY_MATRIX_V, bn_shading_normal(IN, N) - IN.Nu);
    return uv + d.xy * distortion;
}
#if defined(BN_FEATURE_PLANAR)
// Noodle Shader の平面反射（BNPlanarReflection や、ほかの仕組みで描いた RenderTexture を入れる）
Texture2D _BN_PlanarReflTex;  SamplerState sampler_BN_PlanarReflTex;
Texture2D _BN_PlanarReflTexR;
float _BN_PlanarReflStereo;   // 1: 右目は _BN_PlanarReflTexR
float _BN_PlanarReflFlipX;    // 1: 左右反転して描いたテクスチャ（鏡像ではなく回転したカメラで描いたとき）
float4 bn_planar_reflection(BNInput IN, BNLightCtx L, float3 N, float distortion, float blur)
{
    if (L.passId == BN_PASSID_SHADOW || bn_is_meta(L) || IN.screen.w <= 0.0) return float4(0, 0, 0, 1);
    float2 uv = bn_planar_uv(IN, N, distortion);
    if (_BN_PlanarReflFlipX > 0.5) uv.x = 1.0 - uv.x;
    float mip = max(blur, 0.0);
    float4 c = (_BN_PlanarReflStereo > 0.5 && bn_eye_index() == 1)
        ? _BN_PlanarReflTexR.SampleLevel(sampler_BN_PlanarReflTex, uv, mip)
        : _BN_PlanarReflTex.SampleLevel(sampler_BN_PlanarReflTex, uv, mip);
    return float4(c.rgb, 1.0);
}
#endif
#if defined(BN_FEATURE_VRCMIRROR)
// VRChat のミラー（VRC Mirror Reflection を同じオブジェクトに付けると渡される）
Texture2D _ReflectionTex0;  SamplerState sampler_ReflectionTex0;
Texture2D _ReflectionTex1;
float4 bn_vrc_mirror_reflection(BNInput IN, BNLightCtx L, float3 N, float distortion, float blur)
{
    if (L.passId == BN_PASSID_SHADOW || bn_is_meta(L) || IN.screen.w <= 0.0) return float4(0, 0, 0, 1);
    float2 uv = bn_planar_uv(IN, N, distortion);
    float mip = max(blur, 0.0);
    float4 c = (bn_eye_index() == 0) ? _ReflectionTex0.SampleLevel(sampler_ReflectionTex0, uv, mip)
                                     : _ReflectionTex1.SampleLevel(sampler_ReflectionTex0, uv, mip);
    return float4(c.rgb, 1.0);
}
#endif

// ---- 屈折（GrabPass） ------------------------------------------------------------
#if defined(BN_FEATURE_GRAB)
UNITY_DECLARE_SCREENSPACE_TEXTURE(_BNGrab);
// ComputeScreenPos の値から ComputeGrabScreenPos と同じ座標を作る
float2 bn_grab_uv(float4 screen)
{
    #if UNITY_UV_STARTS_AT_TOP
    float scale = -1.0;
    #else
    float scale = 1.0;
    #endif
    float w = max(screen.w, 1e-6);
    float y = 0.5 * ((2.0 * screen.y - screen.w) * _ProjectionParams.x * scale + screen.w);
    return float2(screen.x, y) / w;
}
float3 bn_grab_refraction(BNInput IN, float3 Nu, float ior)
{
    float3 d = mul((float3x3)UNITY_MATRIX_V, Nu - IN.Nu);
    float2 uv = bn_grab_uv(IN.screen) + d.xy * (1.0 - 1.0 / max(ior, 1.0)) * 0.5;
    return UNITY_SAMPLE_SCREENSPACE_TEXTURE(_BNGrab, uv).rgb;
}
#endif

// ---- ガラス BSDF / 屈折 BSDF -----------------------------------------------------
// 屈折そのものはせず、反射（フレネル）+ 色付きの透過として扱う。color は反射・透過の両方に掛かる（Cycles と同じ）
// reflection: false なら屈折 BSDF（反射なし、フレネルで透過を減らさない）
// screen: true なら透過の代わりに GrabPass の画面をゆがめて重ねる（BN_FEATURE_GRAB のときだけ）
// dist: 0 GGX（マルチスキャッターも同じ） / 1 Beckmann
BNClosure bn_bsdf_glass_dist(BNInput IN, BNLightCtx L, float4 color, float roughness, float ior, float3 N, bool reflection, bool screen, float dist)
{
    float3 col = max(color.rgb, 0.0);
    float3 Nb = bn_safe_normalize(N);
    float3 Nu = bn_shading_normal(IN, N);
    float eta = max(ior, 1e-5);
    eta = (IN.backfacing > 0.5) ? 1.0 / eta : eta;
    float f = (eta - 1.0) / (eta + 1.0);
    BNClosure c = bn_cl_zero();
    float F = 0.0;
    if (reflection)
    {
        BNSpecParams X = bn_spec_default();
        X.dist = dist;
        F = bn_fresnel_dielectric_cos(dot(IN.I, Nb), eta);
        c.color = col * bn_ggx_ex(IN, L, Nu, f * f, 1.0, roughness, true, X);
    }
    c.transp = col * (1.0 - F);
    #if defined(BN_FEATURE_GRAB)
    if (screen && L.passId != BN_PASSID_SHADOW && !bn_is_meta(L) && IN.screen.w > 0.0)
    {
        c.color += c.transp * bn_grab_refraction(IN, Nu, ior);
        c.transp = 0;
    }
    #endif
    return c;
}
BNClosure bn_bsdf_glass(BNInput IN, BNLightCtx L, float4 color, float roughness, float ior, float3 N, bool reflection, bool screen)
{
    return bn_bsdf_glass_dist(IN, L, color, roughness, ior, N, reflection, screen, 0.0);
}

// ---- ボリューム（面で近似） --------------------------------------------------------
// ボリュームのクロージャ: color = 散乱係数 σs、transp = 吸収係数 σa（ミックス・加算は係数を混ぜる / 足すのと同じ）
//   gsc  = 散乱の異方性 g × σs（Henyey-Greenstein。σs で割ると g。係数と同じく線形に混ざる）
//   emit = 単位長さあたりの放射（プリンシプルボリュームの放射・黒体。Cycles と同じく密度は掛けない）
BNClosure bn_volume_absorption(float4 color, float density)
{
    BNClosure c = bn_cl_zero(); c.transp = max(density, 0.0) * max(1.0 - color.rgb, 0.0); return c;
}
BNClosure bn_volume_scatter(float4 color, float density)
{
    BNClosure c = bn_cl_zero(); c.color = max(density, 0.0) * max(color.rgb, 0.0); return c;
}
BNClosure bn_volume_scatter_g(float4 color, float density, float anisotropy)
{
    BNClosure c = bn_volume_scatter(color, density);
    c.gsc = clamp(anisotropy, -0.99, 0.99) * c.color;
    return c;
}
BNClosure bn_volume_principled(float4 color, float density, float4 absorptionColor)
{
    float d = max(density, 0.0);
    BNClosure c = bn_cl_zero();
    c.color = d * max(color.rgb, 0.0);
    // Cycles と同じく吸収カラーは平方根を取ってから使う
    c.transp = d * max(1.0 - color.rgb, 0.0) * max(1.0 - sqrt(max(absorptionColor.rgb, 0.0)), 0.0);
    return c;
}
// 異方性・放射・黒体つき（Cycles の svm_node_principled_volume と同じ式）
BNClosure bn_volume_principled_ex(float4 color, float density, float4 absorptionColor, float anisotropy,
                                  float4 emissionColor, float emissionStrength, float blackbody, float4 blackbodyTint, float temperature)
{
    BNClosure c = bn_volume_principled(color, density, absorptionColor);
    c.gsc = clamp(anisotropy, -0.99, 0.99) * c.color;
    float3 em = 0;
    if (emissionStrength > 0.0) em += emissionStrength * emissionColor.rgb;
    if (blackbody > 0.0)
    {
        float T = max(temperature, 0.0);
        float T2 = T * T;
        float intensity = 5.670373e-8 * 1e-6 / UNITY_PI * lerp(1.0, T2 * T2, blackbody);   // Stefan-Boltzmann の法則
        em += blackbodyTint.rgb * intensity * bn_blackbody(T);
    }
    c.emit = max(em, 0.0);
    return c;
}
// 面の後ろに厚み thickness のボリュームがあるとして、透過 T = exp(-σt × 厚み)、散乱はライトの Henyey-Greenstein 散乱（g = 0 なら等方）+
// 環境光の等方散乱、放射は厚みの分を減衰しながら積分する（E × (1 - T) / σt）。環境光の散乱は異方性を使わない
BNClosure bn_apply_volume(BNInput IN, BNLightCtx L, BNClosure surface, BNClosure vol, float thickness)
{
    float t = max(thickness, 0.0);
    float3 sigmaT = vol.transp + vol.color;
    float3 T = exp(-sigmaT * t);
    float3 albedo = vol.color / max(sigmaT, 1e-6);
    // 位相関数。光の進む向き（-dirU）と、点からカメラへ向かう向き（Vu）のなす角の cos。g > 0 なら前方散乱（ライトを背にした側が明るい）
    float3 g = clamp(vol.gsc / max(vol.color, 1e-6), -0.99, 0.99);
    float cosT = -dot(L.dirU, IN.Vu);
    float3 hg = (1.0 - g * g) / pow(max(1.0 + g * g - 2.0 * g * cosT, 1e-4), 1.5);   // 4π × HG（等方なら 1）
    float3 light = L.color * 0.25 * hg;   // 等方位相関数（Unity のライトの色は π を掛けた値）
    if (L.isBase > 0.5) light += bn_ambient_diffuse(IN, L, IN.Nu);
    float3 emission = 0;
    if (L.passId != BN_PASSID_META_ALBEDO)
        emission = vol.emit * lerp(float3(t, t, t), (1.0 - T) / max(sigmaT, 1e-5), step(1e-5, sigmaT));
    BNClosure r = bn_cl_zero();
    r.color = surface.color + surface.transp * (albedo * (1.0 - T) * light + emission);
    r.transp = surface.transp * T;
    return r;
}

#endif // BN_EXTRA_INCLUDED
