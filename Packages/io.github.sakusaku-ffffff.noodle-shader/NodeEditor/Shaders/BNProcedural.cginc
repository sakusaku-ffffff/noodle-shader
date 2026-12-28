// =============================================================================
//  BNProcedural.cginc  (自動生成: tools/gen_procedural.py)
//  Noise Texture / Voronoi Texture の 1D-4D 実装（Cycles カーネルからの移植）
//  Cycles: Apache-2.0, Copyright 2011-2022 Blender Foundation
// =============================================================================
#ifndef BN_PROCEDURAL_INCLUDED
#define BN_PROCEDURAL_INCLUDED
#include "BNCore.cginc"

// noise_type: 0 FBM, 1 MULTIFRACTAL, 2 HYBRID_MULTIFRACTAL, 3 RIDGED_MULTIFRACTAL, 4 HETERO_TERRAIN


float bn_noise_fbm_1d(float p, float detail, float roughness, float lacunarity, bool normalize_out)
{
    float fscale = 1.0, amp = 1.0, maxamp = 0.0, sum = 0.0;
    int n = (int)detail;
    BN_LOOP for (int i = 0; i <= n; i++) {
        float t = bn_snoise_1d(fscale * p);
        sum += t * amp; maxamp += amp; amp *= roughness; fscale *= lacunarity;
    }
    float rmd = detail - floor(detail);
    if (rmd != 0.0) {
        float t = bn_snoise_1d(fscale * p);
        float sum2 = sum + t * amp;
        return normalize_out ? lerp(0.5 * sum / maxamp + 0.5, 0.5 * sum2 / (maxamp + amp) + 0.5, rmd) : lerp(sum, sum2, rmd);
    }
    return normalize_out ? 0.5 * sum / maxamp + 0.5 : sum;
}
float bn_noise_multi_fractal_1d(float p, float detail, float roughness, float lacunarity)
{
    float value = 1.0, pwr = 1.0;
    int n = (int)detail;
    BN_LOOP for (int i = 0; i <= n; i++) { value *= (pwr * bn_snoise_1d(p) + 1.0); pwr *= roughness; p *= lacunarity; }
    float rmd = detail - floor(detail);
    if (rmd != 0.0) value *= (rmd * pwr * bn_snoise_1d(p) + 1.0);
    return value;
}
float bn_noise_hetero_terrain_1d(float p, float detail, float roughness, float lacunarity, float offset)
{
    float pwr = roughness;
    float value = offset + bn_snoise_1d(p);
    p *= lacunarity;
    int n = (int)detail;
    BN_LOOP for (int i = 1; i <= n; i++) {
        float inc = (bn_snoise_1d(p) + offset) * pwr * value;
        value += inc; pwr *= roughness; p *= lacunarity;
    }
    float rmd = detail - floor(detail);
    if (rmd != 0.0) { float inc = (bn_snoise_1d(p) + offset) * pwr * value; value += rmd * inc; }
    return value;
}
float bn_noise_hybrid_multi_fractal_1d(float p, float detail, float roughness, float lacunarity, float offset, float gain)
{
    float pwr = 1.0, value = 0.0, weight = 1.0;
    int n = (int)detail;
    BN_LOOP for (int i = 0; (weight > 0.001) && (i <= n); i++) {
        if (weight > 1.0) weight = 1.0;
        float sig = (bn_snoise_1d(p) + offset) * pwr;
        pwr *= roughness; value += weight * sig; weight *= gain * sig; p *= lacunarity;
    }
    float rmd = detail - floor(detail);
    if ((rmd != 0.0) && (weight > 0.001)) {
        if (weight > 1.0) weight = 1.0;
        float sig = (bn_snoise_1d(p) + offset) * pwr;
        value += rmd * weight * sig;
    }
    return value;
}
float bn_noise_ridged_multi_fractal_1d(float p, float detail, float roughness, float lacunarity, float offset, float gain)
{
    float pwr = roughness;
    float sig = offset - abs(bn_snoise_1d(p));
    sig *= sig;
    float value = sig, weight = 1.0;
    int n = (int)detail;
    BN_LOOP for (int i = 1; i <= n; i++) {
        p *= lacunarity;
        weight = clamp(sig * gain, 0.0, 1.0);
        sig = offset - abs(bn_snoise_1d(p));
        sig *= sig; sig *= weight;
        value += sig * pwr; pwr *= roughness;
    }
    return value;
}
float bn_noise_select_1d(float p, float detail, float roughness, float lacunarity, float offset, float gain, int type, bool normalize_out)
{
    if (type == 1) return bn_noise_multi_fractal_1d(p, detail, roughness, lacunarity);
    if (type == 2) return bn_noise_hybrid_multi_fractal_1d(p, detail, roughness, lacunarity, offset, gain);
    if (type == 3) return bn_noise_ridged_multi_fractal_1d(p, detail, roughness, lacunarity, offset, gain);
    if (type == 4) return bn_noise_hetero_terrain_1d(p, detail, roughness, lacunarity, offset);
    return bn_noise_fbm_1d(p, detail, roughness, lacunarity, normalize_out);
}

float bn_noise_fbm_2d(float2 p, float detail, float roughness, float lacunarity, bool normalize_out)
{
    float fscale = 1.0, amp = 1.0, maxamp = 0.0, sum = 0.0;
    int n = (int)detail;
    BN_LOOP for (int i = 0; i <= n; i++) {
        float t = bn_snoise_2d(fscale * p);
        sum += t * amp; maxamp += amp; amp *= roughness; fscale *= lacunarity;
    }
    float rmd = detail - floor(detail);
    if (rmd != 0.0) {
        float t = bn_snoise_2d(fscale * p);
        float sum2 = sum + t * amp;
        return normalize_out ? lerp(0.5 * sum / maxamp + 0.5, 0.5 * sum2 / (maxamp + amp) + 0.5, rmd) : lerp(sum, sum2, rmd);
    }
    return normalize_out ? 0.5 * sum / maxamp + 0.5 : sum;
}
float bn_noise_multi_fractal_2d(float2 p, float detail, float roughness, float lacunarity)
{
    float value = 1.0, pwr = 1.0;
    int n = (int)detail;
    BN_LOOP for (int i = 0; i <= n; i++) { value *= (pwr * bn_snoise_2d(p) + 1.0); pwr *= roughness; p *= lacunarity; }
    float rmd = detail - floor(detail);
    if (rmd != 0.0) value *= (rmd * pwr * bn_snoise_2d(p) + 1.0);
    return value;
}
float bn_noise_hetero_terrain_2d(float2 p, float detail, float roughness, float lacunarity, float offset)
{
    float pwr = roughness;
    float value = offset + bn_snoise_2d(p);
    p *= lacunarity;
    int n = (int)detail;
    BN_LOOP for (int i = 1; i <= n; i++) {
        float inc = (bn_snoise_2d(p) + offset) * pwr * value;
        value += inc; pwr *= roughness; p *= lacunarity;
    }
    float rmd = detail - floor(detail);
    if (rmd != 0.0) { float inc = (bn_snoise_2d(p) + offset) * pwr * value; value += rmd * inc; }
    return value;
}
float bn_noise_hybrid_multi_fractal_2d(float2 p, float detail, float roughness, float lacunarity, float offset, float gain)
{
    float pwr = 1.0, value = 0.0, weight = 1.0;
    int n = (int)detail;
    BN_LOOP for (int i = 0; (weight > 0.001) && (i <= n); i++) {
        if (weight > 1.0) weight = 1.0;
        float sig = (bn_snoise_2d(p) + offset) * pwr;
        pwr *= roughness; value += weight * sig; weight *= gain * sig; p *= lacunarity;
    }
    float rmd = detail - floor(detail);
    if ((rmd != 0.0) && (weight > 0.001)) {
        if (weight > 1.0) weight = 1.0;
        float sig = (bn_snoise_2d(p) + offset) * pwr;
        value += rmd * weight * sig;
    }
    return value;
}
float bn_noise_ridged_multi_fractal_2d(float2 p, float detail, float roughness, float lacunarity, float offset, float gain)
{
    float pwr = roughness;
    float sig = offset - abs(bn_snoise_2d(p));
    sig *= sig;
    float value = sig, weight = 1.0;
    int n = (int)detail;
    BN_LOOP for (int i = 1; i <= n; i++) {
        p *= lacunarity;
        weight = clamp(sig * gain, 0.0, 1.0);
        sig = offset - abs(bn_snoise_2d(p));
        sig *= sig; sig *= weight;
        value += sig * pwr; pwr *= roughness;
    }
    return value;
}
float bn_noise_select_2d(float2 p, float detail, float roughness, float lacunarity, float offset, float gain, int type, bool normalize_out)
{
    if (type == 1) return bn_noise_multi_fractal_2d(p, detail, roughness, lacunarity);
    if (type == 2) return bn_noise_hybrid_multi_fractal_2d(p, detail, roughness, lacunarity, offset, gain);
    if (type == 3) return bn_noise_ridged_multi_fractal_2d(p, detail, roughness, lacunarity, offset, gain);
    if (type == 4) return bn_noise_hetero_terrain_2d(p, detail, roughness, lacunarity, offset);
    return bn_noise_fbm_2d(p, detail, roughness, lacunarity, normalize_out);
}

float bn_noise_fbm_3d(float3 p, float detail, float roughness, float lacunarity, bool normalize_out)
{
    float fscale = 1.0, amp = 1.0, maxamp = 0.0, sum = 0.0;
    int n = (int)detail;
    BN_LOOP for (int i = 0; i <= n; i++) {
        float t = bn_snoise_3d(fscale * p);
        sum += t * amp; maxamp += amp; amp *= roughness; fscale *= lacunarity;
    }
    float rmd = detail - floor(detail);
    if (rmd != 0.0) {
        float t = bn_snoise_3d(fscale * p);
        float sum2 = sum + t * amp;
        return normalize_out ? lerp(0.5 * sum / maxamp + 0.5, 0.5 * sum2 / (maxamp + amp) + 0.5, rmd) : lerp(sum, sum2, rmd);
    }
    return normalize_out ? 0.5 * sum / maxamp + 0.5 : sum;
}
float bn_noise_multi_fractal_3d(float3 p, float detail, float roughness, float lacunarity)
{
    float value = 1.0, pwr = 1.0;
    int n = (int)detail;
    BN_LOOP for (int i = 0; i <= n; i++) { value *= (pwr * bn_snoise_3d(p) + 1.0); pwr *= roughness; p *= lacunarity; }
    float rmd = detail - floor(detail);
    if (rmd != 0.0) value *= (rmd * pwr * bn_snoise_3d(p) + 1.0);
    return value;
}
float bn_noise_hetero_terrain_3d(float3 p, float detail, float roughness, float lacunarity, float offset)
{
    float pwr = roughness;
    float value = offset + bn_snoise_3d(p);
    p *= lacunarity;
    int n = (int)detail;
    BN_LOOP for (int i = 1; i <= n; i++) {
        float inc = (bn_snoise_3d(p) + offset) * pwr * value;
        value += inc; pwr *= roughness; p *= lacunarity;
    }
    float rmd = detail - floor(detail);
    if (rmd != 0.0) { float inc = (bn_snoise_3d(p) + offset) * pwr * value; value += rmd * inc; }
    return value;
}
float bn_noise_hybrid_multi_fractal_3d(float3 p, float detail, float roughness, float lacunarity, float offset, float gain)
{
    float pwr = 1.0, value = 0.0, weight = 1.0;
    int n = (int)detail;
    BN_LOOP for (int i = 0; (weight > 0.001) && (i <= n); i++) {
        if (weight > 1.0) weight = 1.0;
        float sig = (bn_snoise_3d(p) + offset) * pwr;
        pwr *= roughness; value += weight * sig; weight *= gain * sig; p *= lacunarity;
    }
    float rmd = detail - floor(detail);
    if ((rmd != 0.0) && (weight > 0.001)) {
        if (weight > 1.0) weight = 1.0;
        float sig = (bn_snoise_3d(p) + offset) * pwr;
        value += rmd * weight * sig;
    }
    return value;
}
float bn_noise_ridged_multi_fractal_3d(float3 p, float detail, float roughness, float lacunarity, float offset, float gain)
{
    float pwr = roughness;
    float sig = offset - abs(bn_snoise_3d(p));
    sig *= sig;
    float value = sig, weight = 1.0;
    int n = (int)detail;
    BN_LOOP for (int i = 1; i <= n; i++) {
        p *= lacunarity;
        weight = clamp(sig * gain, 0.0, 1.0);
        sig = offset - abs(bn_snoise_3d(p));
        sig *= sig; sig *= weight;
        value += sig * pwr; pwr *= roughness;
    }
    return value;
}
float bn_noise_select_3d(float3 p, float detail, float roughness, float lacunarity, float offset, float gain, int type, bool normalize_out)
{
    if (type == 1) return bn_noise_multi_fractal_3d(p, detail, roughness, lacunarity);
    if (type == 2) return bn_noise_hybrid_multi_fractal_3d(p, detail, roughness, lacunarity, offset, gain);
    if (type == 3) return bn_noise_ridged_multi_fractal_3d(p, detail, roughness, lacunarity, offset, gain);
    if (type == 4) return bn_noise_hetero_terrain_3d(p, detail, roughness, lacunarity, offset);
    return bn_noise_fbm_3d(p, detail, roughness, lacunarity, normalize_out);
}

float bn_noise_fbm_4d(float4 p, float detail, float roughness, float lacunarity, bool normalize_out)
{
    float fscale = 1.0, amp = 1.0, maxamp = 0.0, sum = 0.0;
    int n = (int)detail;
    BN_LOOP for (int i = 0; i <= n; i++) {
        float t = bn_snoise_4d(fscale * p);
        sum += t * amp; maxamp += amp; amp *= roughness; fscale *= lacunarity;
    }
    float rmd = detail - floor(detail);
    if (rmd != 0.0) {
        float t = bn_snoise_4d(fscale * p);
        float sum2 = sum + t * amp;
        return normalize_out ? lerp(0.5 * sum / maxamp + 0.5, 0.5 * sum2 / (maxamp + amp) + 0.5, rmd) : lerp(sum, sum2, rmd);
    }
    return normalize_out ? 0.5 * sum / maxamp + 0.5 : sum;
}
float bn_noise_multi_fractal_4d(float4 p, float detail, float roughness, float lacunarity)
{
    float value = 1.0, pwr = 1.0;
    int n = (int)detail;
    BN_LOOP for (int i = 0; i <= n; i++) { value *= (pwr * bn_snoise_4d(p) + 1.0); pwr *= roughness; p *= lacunarity; }
    float rmd = detail - floor(detail);
    if (rmd != 0.0) value *= (rmd * pwr * bn_snoise_4d(p) + 1.0);
    return value;
}
float bn_noise_hetero_terrain_4d(float4 p, float detail, float roughness, float lacunarity, float offset)
{
    float pwr = roughness;
    float value = offset + bn_snoise_4d(p);
    p *= lacunarity;
    int n = (int)detail;
    BN_LOOP for (int i = 1; i <= n; i++) {
        float inc = (bn_snoise_4d(p) + offset) * pwr * value;
        value += inc; pwr *= roughness; p *= lacunarity;
    }
    float rmd = detail - floor(detail);
    if (rmd != 0.0) { float inc = (bn_snoise_4d(p) + offset) * pwr * value; value += rmd * inc; }
    return value;
}
float bn_noise_hybrid_multi_fractal_4d(float4 p, float detail, float roughness, float lacunarity, float offset, float gain)
{
    float pwr = 1.0, value = 0.0, weight = 1.0;
    int n = (int)detail;
    BN_LOOP for (int i = 0; (weight > 0.001) && (i <= n); i++) {
        if (weight > 1.0) weight = 1.0;
        float sig = (bn_snoise_4d(p) + offset) * pwr;
        pwr *= roughness; value += weight * sig; weight *= gain * sig; p *= lacunarity;
    }
    float rmd = detail - floor(detail);
    if ((rmd != 0.0) && (weight > 0.001)) {
        if (weight > 1.0) weight = 1.0;
        float sig = (bn_snoise_4d(p) + offset) * pwr;
        value += rmd * weight * sig;
    }
    return value;
}
float bn_noise_ridged_multi_fractal_4d(float4 p, float detail, float roughness, float lacunarity, float offset, float gain)
{
    float pwr = roughness;
    float sig = offset - abs(bn_snoise_4d(p));
    sig *= sig;
    float value = sig, weight = 1.0;
    int n = (int)detail;
    BN_LOOP for (int i = 1; i <= n; i++) {
        p *= lacunarity;
        weight = clamp(sig * gain, 0.0, 1.0);
        sig = offset - abs(bn_snoise_4d(p));
        sig *= sig; sig *= weight;
        value += sig * pwr; pwr *= roughness;
    }
    return value;
}
float bn_noise_select_4d(float4 p, float detail, float roughness, float lacunarity, float offset, float gain, int type, bool normalize_out)
{
    if (type == 1) return bn_noise_multi_fractal_4d(p, detail, roughness, lacunarity);
    if (type == 2) return bn_noise_hybrid_multi_fractal_4d(p, detail, roughness, lacunarity, offset, gain);
    if (type == 3) return bn_noise_ridged_multi_fractal_4d(p, detail, roughness, lacunarity, offset, gain);
    if (type == 4) return bn_noise_hetero_terrain_4d(p, detail, roughness, lacunarity, offset);
    return bn_noise_fbm_4d(p, detail, roughness, lacunarity, normalize_out);
}

// Noise Texture ノード（出力: Fac, Color）。vector/w は scale 適用前
void bn_node_noise(int dims, float3 vec, float wv, float scale, float detail, float roughness, float lacunarity,
                   float offset, float gain, float distortion, int type, bool normalize_out, int channels,
                   out float fac, out float4 color)
{
    // channels: 1 = Fac のみ, 3 = Color も（色の G/B は Cycles と同じくオフセットした位置のノイズ）
    // コンパイル時間を抑えるため、3 回分の評価はループ 1 つにまとめる
    // G / B のオフセットは定数なので、ループの外で求める（ループの中だと c に依存して毎ピクセル計算される）
    detail = clamp(detail, 0.0, 15.0);
    roughness = max(roughness, 0.0);
    vec *= scale; wv *= scale;
    float3 r = float3(0.0, 0.0, 0.0);
    if (dims == 1) {
        float p = wv;
        if (distortion != 0.0) p += bn_snoise_1d(p + bn_random_f_offset(0.0)) * distortion;
        float o1 = bn_random_f_offset(1.0), o2 = bn_random_f_offset(2.0);
        [loop] for (int c = 0; c < channels; c++) {
            float q = p + ((c == 0) ? 0.0 : ((c == 1) ? o1 : o2));
            float v = bn_noise_select_1d(q, detail, roughness, lacunarity, offset, gain, type, normalize_out);
            if (c == 0) r.x = v; else if (c == 1) r.y = v; else r.z = v;
        }
    }
    else if (dims == 2) {
        float2 p = vec.xy;
        if (distortion != 0.0)
            p += float2(bn_snoise_2d(p + bn_random_f2_offset(0.0)) * distortion, bn_snoise_2d(p + bn_random_f2_offset(1.0)) * distortion);
        float2 o1 = bn_random_f2_offset(2.0), o2 = bn_random_f2_offset(3.0);
        [loop] for (int c = 0; c < channels; c++) {
            float2 q = p + ((c == 0) ? float2(0.0, 0.0) : ((c == 1) ? o1 : o2));
            float v = bn_noise_select_2d(q, detail, roughness, lacunarity, offset, gain, type, normalize_out);
            if (c == 0) r.x = v; else if (c == 1) r.y = v; else r.z = v;
        }
    }
    else if (dims == 3) {
        float3 p = vec;
        if (distortion != 0.0)
            p += float3(bn_snoise_3d(p + bn_random_f3_offset(0.0)) * distortion, bn_snoise_3d(p + bn_random_f3_offset(1.0)) * distortion,
                        bn_snoise_3d(p + bn_random_f3_offset(2.0)) * distortion);
        float3 o1 = bn_random_f3_offset(3.0), o2 = bn_random_f3_offset(4.0);
        [loop] for (int c = 0; c < channels; c++) {
            float3 q = p + ((c == 0) ? float3(0.0, 0.0, 0.0) : ((c == 1) ? o1 : o2));
            float v = bn_noise_select_3d(q, detail, roughness, lacunarity, offset, gain, type, normalize_out);
            if (c == 0) r.x = v; else if (c == 1) r.y = v; else r.z = v;
        }
    }
    else {
        float4 p = float4(vec, wv);
        if (distortion != 0.0)
            p += float4(bn_snoise_4d(p + bn_random_f4_offset(0.0)) * distortion, bn_snoise_4d(p + bn_random_f4_offset(1.0)) * distortion,
                        bn_snoise_4d(p + bn_random_f4_offset(2.0)) * distortion, bn_snoise_4d(p + bn_random_f4_offset(3.0)) * distortion);
        float4 o1 = bn_random_f4_offset(4.0), o2 = bn_random_f4_offset(5.0);
        [loop] for (int c = 0; c < channels; c++) {
            float4 q = p + ((c == 0) ? float4(0.0, 0.0, 0.0, 0.0) : ((c == 1) ? o1 : o2));
            float v = bn_noise_select_4d(q, detail, roughness, lacunarity, offset, gain, type, normalize_out);
            if (c == 0) r.x = v; else if (c == 1) r.y = v; else r.z = v;
        }
    }
    fac = r.x;
    color = float4(r, 1.0);
}


// ------------------------------------------------------------------ Voronoi
// metric: 0 EUCLIDEAN, 1 MANHATTAN, 2 CHEBYCHEV, 3 MINKOWSKI
// feature: 0 F1, 1 F2, 2 SMOOTH_F1, 3 DISTANCE_TO_EDGE, 4 N_SPHERE_RADIUS
struct BNVoronoiParams { float scale, detail, roughness, lacunarity, smoothness, exponent, randomness, max_distance; bool normalize_out; int feature, metric; };
struct BNVoronoiOut { float dist; float3 color; float4 position; };

float bn_vdist1(float a, float b, BNVoronoiParams P) { return abs(b - a); }

float bn_vdist2(float2 a, float2 b, BNVoronoiParams P)
{
    float2 e = a - b;
    if (P.metric == 1) return abs(e.x) + abs(e.y);
    if (P.metric == 2) return max(abs(e.x), abs(e.y));
    if (P.metric == 3) return pow(pow(abs(e.x), P.exponent) + pow(abs(e.y), P.exponent), 1.0 / P.exponent);
    return length(e);
}
float bn_vbound2(float2 a, float2 b, BNVoronoiParams P)
{
    float2 e = a - b;
    if (P.metric == 1) return abs(e.x) + abs(e.y);
    if (P.metric == 2) return max(abs(e.x), abs(e.y));
    if (P.metric == 3) return pow(abs(e.x), P.exponent) + pow(abs(e.y), P.exponent);
    return dot(e, e);
}
float bn_vdist3(float3 a, float3 b, BNVoronoiParams P)
{
    float3 e = a - b;
    if (P.metric == 1) return abs(e.x) + abs(e.y) + abs(e.z);
    if (P.metric == 2) return max(max(abs(e.x), abs(e.y)), abs(e.z));
    if (P.metric == 3) return pow(pow(abs(e.x), P.exponent) + pow(abs(e.y), P.exponent) + pow(abs(e.z), P.exponent), 1.0 / P.exponent);
    return length(e);
}
float bn_vbound3(float3 a, float3 b, BNVoronoiParams P)
{
    float3 e = a - b;
    if (P.metric == 1) return abs(e.x) + abs(e.y) + abs(e.z);
    if (P.metric == 2) return max(max(abs(e.x), abs(e.y)), abs(e.z));
    if (P.metric == 3) return pow(abs(e.x), P.exponent) + pow(abs(e.y), P.exponent) + pow(abs(e.z), P.exponent);
    return dot(e, e);
}
float bn_vdist4(float4 a, float4 b, BNVoronoiParams P)
{
    float4 e = a - b;
    if (P.metric == 1) return abs(e.x) + abs(e.y) + abs(e.z) + abs(e.w);
    if (P.metric == 2) return max(max(max(abs(e.x), abs(e.y)), abs(e.z)), abs(e.w));
    if (P.metric == 3) return pow(pow(abs(e.x), P.exponent) + pow(abs(e.y), P.exponent) + pow(abs(e.z), P.exponent) + pow(abs(e.w), P.exponent), 1.0 / P.exponent);
    return length(e);
}
float bn_vbound4(float4 a, float4 b, BNVoronoiParams P)
{
    float4 e = a - b;
    if (P.metric == 1) return abs(e.x) + abs(e.y) + abs(e.z) + abs(e.w);
    if (P.metric == 2) return max(max(max(abs(e.x), abs(e.y)), abs(e.z)), abs(e.w));
    if (P.metric == 3) return pow(abs(e.x), P.exponent) + pow(abs(e.y), P.exponent) + pow(abs(e.z), P.exponent) + pow(abs(e.w), P.exponent);
    return dot(e, e);
}

BNVoronoiOut bn_voronoi_f1_1d(BNVoronoiParams P, float coord)
{
    float cellPosition_f = floor(coord);
    float localPosition = coord - cellPosition_f;
    float cellPosition = (float)cellPosition_f;
    float minDistance = BN_FLT_MAX;
    float targetOffset = (float)0;
    float targetPosition = 0.0;
    for (int i = -1; i <= 1; i++) {
        float cellOffset = float(i);
        float pointPosition = (float)cellOffset + bn_hash_f_f(cellPosition + cellOffset) * P.randomness;
        float distanceToPoint = bn_vdist1(pointPosition, localPosition, P);
        if (distanceToPoint < minDistance) { targetOffset = cellOffset; minDistance = distanceToPoint; targetPosition = pointPosition; }
    }
    BNVoronoiOut o;
    o.dist = bn_vdist1(targetPosition, localPosition, P);
    o.color = bn_hash_f_f3(cellPosition + targetOffset);
    o.position = float4(0.0, 0.0, 0.0, targetPosition + cellPosition_f);
    return o;
}

BNVoronoiOut bn_voronoi_smooth_f1_1d(BNVoronoiParams P, float coord)
{
    float cellPosition_f = floor(coord);
    float localPosition = coord - cellPosition_f;
    float cellPosition = (float)cellPosition_f;
    float smoothDistance = 0.0;
    float3 smoothColor = float3(0, 0, 0);
    float smoothPosition = 0.0;
    float h = -1.0;
    for (int i = -2; i <= 2; i++) {
        float cellOffset = float(i);
        float pointPosition = (float)cellOffset + bn_hash_f_f(cellPosition + cellOffset) * P.randomness;
        float distanceToPoint = bn_vdist1(pointPosition, localPosition, P);
        h = (h == -1.0) ? 1.0 : smoothstep(0.0, 1.0, 0.5 + 0.5 * (smoothDistance - distanceToPoint) / P.smoothness);
        float correctionFactor = P.smoothness * h * (1.0 - h);
        smoothDistance = lerp(smoothDistance, distanceToPoint, h) - correctionFactor;
        correctionFactor /= 1.0 + 3.0 * P.smoothness;
        float3 cellColor = bn_hash_f_f3(cellPosition + cellOffset);
        smoothColor = lerp(smoothColor, cellColor, h) - correctionFactor;
        smoothPosition = lerp(smoothPosition, pointPosition, h) - correctionFactor;
    }
    BNVoronoiOut o;
    o.dist = smoothDistance;
    o.color = smoothColor;
    o.position = float4(0.0, 0.0, 0.0, cellPosition_f + smoothPosition);
    return o;
}

BNVoronoiOut bn_voronoi_f2_1d(BNVoronoiParams P, float coord)
{
    float cellPosition_f = floor(coord);
    float localPosition = coord - cellPosition_f;
    float cellPosition = (float)cellPosition_f;
    float distanceF1 = BN_FLT_MAX, distanceF2 = BN_FLT_MAX;
    float offsetF1 = (float)0, offsetF2 = (float)0;
    float positionF1 = 0.0, positionF2 = 0.0;
    for (int i = -1; i <= 1; i++) {
        float cellOffset = float(i);
        float pointPosition = (float)cellOffset + bn_hash_f_f(cellPosition + cellOffset) * P.randomness;
        float distanceToPoint = bn_vdist1(pointPosition, localPosition, P);
        if (distanceToPoint < distanceF1) {
            distanceF2 = distanceF1; distanceF1 = distanceToPoint;
            offsetF2 = offsetF1; offsetF1 = cellOffset;
            positionF2 = positionF1; positionF1 = pointPosition;
        }
        else if (distanceToPoint < distanceF2) {
            distanceF2 = distanceToPoint; offsetF2 = cellOffset; positionF2 = pointPosition;
        }
    }
    BNVoronoiOut o;
    o.dist = bn_vdist1(positionF2, localPosition, P);
    o.color = bn_hash_f_f3(cellPosition + offsetF2);
    o.position = float4(0.0, 0.0, 0.0, positionF2 + cellPosition_f);
    return o;
}

float bn_voronoi_distance_to_edge_1d(BNVoronoiParams P, float coord)
{
    float cellPosition_f = floor(coord);
    float localPosition = coord - cellPosition_f;
    float cellPosition = cellPosition_f;
    float midPointPosition = bn_hash_f_f(cellPosition) * P.randomness;
    float leftPointPosition = -1.0 + bn_hash_f_f(cellPosition - 1.0) * P.randomness;
    float rightPointPosition = 1.0 + bn_hash_f_f(cellPosition + 1.0) * P.randomness;
    float distanceToMidLeft = abs((midPointPosition + leftPointPosition) / 2.0 - localPosition);
    float distanceToMidRight = abs((midPointPosition + rightPointPosition) / 2.0 - localPosition);
    return min(distanceToMidLeft, distanceToMidRight);
}

float bn_voronoi_n_sphere_radius_1d(BNVoronoiParams P, float coord)
{
    float cellPosition = floor(coord);
    float localPosition = coord - cellPosition;
    float closestPoint = 0.0, closestPointOffset = 0.0, minDistance = BN_FLT_MAX;
    for (int i = -1; i <= 1; i++) {
        float cellOffset = float(i);
        float pointPosition = cellOffset + bn_hash_f_f(cellPosition + cellOffset) * P.randomness;
        float distanceToPoint = abs(pointPosition - localPosition);
        if (distanceToPoint < minDistance) { minDistance = distanceToPoint; closestPoint = pointPosition; closestPointOffset = cellOffset; }
    }
    minDistance = BN_FLT_MAX;
    float closestPointToClosestPoint = 0.0;
    for (int j = -1; j <= 1; j++) {
        if (j == 0) continue;
        float cellOffset = float(j) + closestPointOffset;
        float pointPosition = cellOffset + bn_hash_f_f(cellPosition + cellOffset) * P.randomness;
        float distanceToPoint = abs(closestPoint - pointPosition);
        if (distanceToPoint < minDistance) { minDistance = distanceToPoint; closestPointToClosestPoint = pointPosition; }
    }
    return abs(closestPointToClosestPoint - closestPoint) / 2.0;
}

BNVoronoiOut bn_voronoi_octave_1d(BNVoronoiParams P, float coord)
{
    if (P.feature == 1) return bn_voronoi_f2_1d(P, coord);
    if (P.feature == 2 && P.smoothness != 0.0) return bn_voronoi_smooth_f1_1d(P, coord);
    return bn_voronoi_f1_1d(P, coord);
}
BNVoronoiOut bn_fractal_voronoi_x_fx_1d(BNVoronoiParams P, float coord)
{
    float amplitude = 1.0, max_amplitude = 0.0, scl = 1.0;
    BNVoronoiOut outp; outp.dist = 0.0; outp.color = float3(0, 0, 0); outp.position = float4(0, 0, 0, 0);
    bool zero_input = (P.detail == 0.0 || P.roughness == 0.0);
    int n = (int)ceil(P.detail);
    BN_LOOP for (int i = 0; i <= n; ++i) {
        BNVoronoiOut octave = bn_voronoi_octave_1d(P, coord * scl);
        if (zero_input) { max_amplitude = 1.0; outp = octave; break; }
        if ((float)i <= P.detail) {
            max_amplitude += amplitude;
            outp.dist += octave.dist * amplitude;
            outp.color += octave.color * amplitude;
            outp.position = lerp(outp.position, octave.position / scl, amplitude);
            scl *= P.lacunarity; amplitude *= P.roughness;
        }
        else {
            float remainder = P.detail - floor(P.detail);
            if (remainder != 0.0) {
                max_amplitude = lerp(max_amplitude, max_amplitude + amplitude, remainder);
                outp.dist = lerp(outp.dist, outp.dist + octave.dist * amplitude, remainder);
                outp.color = lerp(outp.color, outp.color + octave.color * amplitude, remainder);
                outp.position = lerp(outp.position, lerp(outp.position, octave.position / scl, amplitude), remainder);
            }
        }
    }
    if (P.normalize_out) { outp.dist /= max_amplitude * P.max_distance; outp.color /= max_amplitude; }
    outp.position = (P.scale != 0.0) ? outp.position / P.scale : float4(0, 0, 0, 0);
    return outp;
}
float bn_fractal_voronoi_distance_to_edge_1d(BNVoronoiParams P, float coord)
{
    float amplitude = 1.0, max_amplitude = P.max_distance, scl = 1.0, dist = 8.0;
    bool zero_input = (P.detail == 0.0 || P.roughness == 0.0);
    int n = (int)ceil(P.detail);
    BN_LOOP for (int i = 0; i <= n; ++i) {
        float octave_distance = bn_voronoi_distance_to_edge_1d(P, coord * scl);
        if (zero_input) { dist = octave_distance; break; }
        if ((float)i <= P.detail) {
            max_amplitude = lerp(max_amplitude, P.max_distance / scl, amplitude);
            dist = lerp(dist, min(dist, octave_distance / scl), amplitude);
            scl *= P.lacunarity; amplitude *= P.roughness;
        }
        else {
            float remainder = P.detail - floor(P.detail);
            if (remainder != 0.0) {
                float lerp_amplitude = lerp(max_amplitude, P.max_distance / scl, amplitude);
                max_amplitude = lerp(max_amplitude, lerp_amplitude, remainder);
                float lerp_distance = lerp(dist, min(dist, octave_distance / scl), amplitude);
                dist = lerp(dist, min(dist, lerp_distance), remainder);
            }
        }
    }
    if (P.normalize_out) dist /= max_amplitude;
    return dist;
}

BNVoronoiOut bn_voronoi_f1_2d(BNVoronoiParams P, float2 coord)
{
    float2 cellPosition_f = floor(coord);
    float2 localPosition = coord - cellPosition_f;
    int2 cellPosition = (int2)cellPosition_f;
    float minDistance = BN_FLT_MAX;
    int2 targetOffset = (int2)0;
    float2 targetPosition = (float2)0;
    BN_LOOP for (int j = -1; j <= 1; j++) {
        for (int i = -1; i <= 1; i++) {
            int2 cellOffset = int2(i, j);
            float2 pointPosition = (float2)cellOffset + bn_hash_i2_f2(cellPosition + cellOffset) * P.randomness;
            float distanceToPoint = bn_vbound2(pointPosition, localPosition, P);
            if (distanceToPoint < minDistance) { targetOffset = cellOffset; minDistance = distanceToPoint; targetPosition = pointPosition; }
        }
    }
    BNVoronoiOut o;
    o.dist = bn_vdist2(targetPosition, localPosition, P);
    o.color = bn_hash_i2_f3(cellPosition + targetOffset);
    o.position = float4((targetPosition + cellPosition_f).x, (targetPosition + cellPosition_f).y, 0.0, 0.0);
    return o;
}

BNVoronoiOut bn_voronoi_smooth_f1_2d(BNVoronoiParams P, float2 coord)
{
    float2 cellPosition_f = floor(coord);
    float2 localPosition = coord - cellPosition_f;
    int2 cellPosition = (int2)cellPosition_f;
    float smoothDistance = 0.0;
    float3 smoothColor = float3(0, 0, 0);
    float2 smoothPosition = (float2)0;
    float h = -1.0;
    BN_LOOP for (int j = -2; j <= 2; j++) {
        for (int i = -2; i <= 2; i++) {
            int2 cellOffset = int2(i, j);
            float2 pointPosition = (float2)cellOffset + bn_hash_i2_f2(cellPosition + cellOffset) * P.randomness;
            float distanceToPoint = bn_vdist2(pointPosition, localPosition, P);
            h = (h == -1.0) ? 1.0 : smoothstep(0.0, 1.0, 0.5 + 0.5 * (smoothDistance - distanceToPoint) / P.smoothness);
            float correctionFactor = P.smoothness * h * (1.0 - h);
            smoothDistance = lerp(smoothDistance, distanceToPoint, h) - correctionFactor;
            correctionFactor /= 1.0 + 3.0 * P.smoothness;
            float3 cellColor = bn_hash_i2_f3(cellPosition + cellOffset);
            smoothColor = lerp(smoothColor, cellColor, h) - correctionFactor;
            smoothPosition = lerp(smoothPosition, pointPosition, h) - correctionFactor;
        }
    }
    BNVoronoiOut o;
    o.dist = smoothDistance;
    o.color = smoothColor;
    o.position = float4((cellPosition_f + smoothPosition).x, (cellPosition_f + smoothPosition).y, 0.0, 0.0);
    return o;
}

BNVoronoiOut bn_voronoi_f2_2d(BNVoronoiParams P, float2 coord)
{
    float2 cellPosition_f = floor(coord);
    float2 localPosition = coord - cellPosition_f;
    int2 cellPosition = (int2)cellPosition_f;
    float distanceF1 = BN_FLT_MAX, distanceF2 = BN_FLT_MAX;
    int2 offsetF1 = (int2)0, offsetF2 = (int2)0;
    float2 positionF1 = (float2)0, positionF2 = (float2)0;
    BN_LOOP for (int j = -1; j <= 1; j++) {
        for (int i = -1; i <= 1; i++) {
            int2 cellOffset = int2(i, j);
            float2 pointPosition = (float2)cellOffset + bn_hash_i2_f2(cellPosition + cellOffset) * P.randomness;
            float distanceToPoint = bn_vbound2(pointPosition, localPosition, P);
            if (distanceToPoint < distanceF1) {
                distanceF2 = distanceF1; distanceF1 = distanceToPoint;
                offsetF2 = offsetF1; offsetF1 = cellOffset;
                positionF2 = positionF1; positionF1 = pointPosition;
            }
            else if (distanceToPoint < distanceF2) {
                distanceF2 = distanceToPoint; offsetF2 = cellOffset; positionF2 = pointPosition;
            }
        }
    }
    BNVoronoiOut o;
    o.dist = bn_vdist2(positionF2, localPosition, P);
    o.color = bn_hash_i2_f3(cellPosition + offsetF2);
    o.position = float4((positionF2 + cellPosition_f).x, (positionF2 + cellPosition_f).y, 0.0, 0.0);
    return o;
}

float bn_voronoi_distance_to_edge_2d(BNVoronoiParams P, float2 coord)
{
    float2 cellPosition_f = floor(coord);
    float2 localPosition = coord - cellPosition_f;
    int2 cellPosition = (int2)cellPosition_f;
    float2 vectorToClosest = (float2)0;
    float minDistance = BN_FLT_MAX;
    BN_LOOP for (int j = -1; j <= 1; j++) {
        for (int i = -1; i <= 1; i++) {
            int2 cellOffset = int2(i, j);
            float2 vectorToPoint = (float2)cellOffset + bn_hash_i2_f2(cellPosition + cellOffset) * P.randomness - localPosition;
            float distanceToPoint = dot(vectorToPoint, vectorToPoint);
            if (distanceToPoint < minDistance) { minDistance = distanceToPoint; vectorToClosest = vectorToPoint; }
        }
    }
    minDistance = BN_FLT_MAX;
    BN_LOOP for (int j2 = -1; j2 <= 1; j2++) {
        for (int i2 = -1; i2 <= 1; i2++) {
            int2 cellOffset = int2(i2, j2);
            float2 vectorToPoint = (float2)cellOffset + bn_hash_i2_f2(cellPosition + cellOffset) * P.randomness - localPosition;
            float2 perpendicularToEdge = vectorToPoint - vectorToClosest;
            if (dot(perpendicularToEdge, perpendicularToEdge) > 0.0001) {
                float distanceToEdge = dot((vectorToClosest + vectorToPoint) / 2.0, normalize(perpendicularToEdge));
                minDistance = min(minDistance, distanceToEdge);
            }
        }
    }
    return minDistance;
}

float bn_voronoi_n_sphere_radius_2d(BNVoronoiParams P, float2 coord)
{
    float2 cellPosition_f = floor(coord);
    float2 localPosition = coord - cellPosition_f;
    int2 cellPosition = (int2)cellPosition_f;
    float2 closestPoint = (float2)0;
    int2 closestPointOffset = (int2)0;
    float minDistance = BN_FLT_MAX;
    BN_LOOP for (int j = -1; j <= 1; j++) {
        for (int i = -1; i <= 1; i++) {
            int2 cellOffset = int2(i, j);
            float2 pointPosition = (float2)cellOffset + bn_hash_i2_f2(cellPosition + cellOffset) * P.randomness;
            float distanceToPoint = distance(pointPosition, localPosition);
            if (distanceToPoint < minDistance) { minDistance = distanceToPoint; closestPoint = pointPosition; closestPointOffset = cellOffset; }
        }
    }
    minDistance = BN_FLT_MAX;
    float2 closestPointToClosestPoint = (float2)0;
    BN_LOOP for (int j2 = -1; j2 <= 1; j2++) {
        for (int i2 = -1; i2 <= 1; i2++) {
            if (i2 == 0 && j2 == 0) continue;
            int2 cellOffset = int2(i2, j2) + closestPointOffset;
            float2 pointPosition = (float2)cellOffset + bn_hash_i2_f2(cellPosition + cellOffset) * P.randomness;
            float distanceToPoint = distance(closestPoint, pointPosition);
            if (distanceToPoint < minDistance) { minDistance = distanceToPoint; closestPointToClosestPoint = pointPosition; }
        }
    }
    return distance(closestPointToClosestPoint, closestPoint) / 2.0;
}

BNVoronoiOut bn_voronoi_octave_2d(BNVoronoiParams P, float2 coord)
{
    if (P.feature == 1) return bn_voronoi_f2_2d(P, coord);
    if (P.feature == 2 && P.smoothness != 0.0) return bn_voronoi_smooth_f1_2d(P, coord);
    return bn_voronoi_f1_2d(P, coord);
}
BNVoronoiOut bn_fractal_voronoi_x_fx_2d(BNVoronoiParams P, float2 coord)
{
    float amplitude = 1.0, max_amplitude = 0.0, scl = 1.0;
    BNVoronoiOut outp; outp.dist = 0.0; outp.color = float3(0, 0, 0); outp.position = float4(0, 0, 0, 0);
    bool zero_input = (P.detail == 0.0 || P.roughness == 0.0);
    int n = (int)ceil(P.detail);
    BN_LOOP for (int i = 0; i <= n; ++i) {
        BNVoronoiOut octave = bn_voronoi_octave_2d(P, coord * scl);
        if (zero_input) { max_amplitude = 1.0; outp = octave; break; }
        if ((float)i <= P.detail) {
            max_amplitude += amplitude;
            outp.dist += octave.dist * amplitude;
            outp.color += octave.color * amplitude;
            outp.position = lerp(outp.position, octave.position / scl, amplitude);
            scl *= P.lacunarity; amplitude *= P.roughness;
        }
        else {
            float remainder = P.detail - floor(P.detail);
            if (remainder != 0.0) {
                max_amplitude = lerp(max_amplitude, max_amplitude + amplitude, remainder);
                outp.dist = lerp(outp.dist, outp.dist + octave.dist * amplitude, remainder);
                outp.color = lerp(outp.color, outp.color + octave.color * amplitude, remainder);
                outp.position = lerp(outp.position, lerp(outp.position, octave.position / scl, amplitude), remainder);
            }
        }
    }
    if (P.normalize_out) { outp.dist /= max_amplitude * P.max_distance; outp.color /= max_amplitude; }
    outp.position = (P.scale != 0.0) ? outp.position / P.scale : float4(0, 0, 0, 0);
    return outp;
}
float bn_fractal_voronoi_distance_to_edge_2d(BNVoronoiParams P, float2 coord)
{
    float amplitude = 1.0, max_amplitude = P.max_distance, scl = 1.0, dist = 8.0;
    bool zero_input = (P.detail == 0.0 || P.roughness == 0.0);
    int n = (int)ceil(P.detail);
    BN_LOOP for (int i = 0; i <= n; ++i) {
        float octave_distance = bn_voronoi_distance_to_edge_2d(P, coord * scl);
        if (zero_input) { dist = octave_distance; break; }
        if ((float)i <= P.detail) {
            max_amplitude = lerp(max_amplitude, P.max_distance / scl, amplitude);
            dist = lerp(dist, min(dist, octave_distance / scl), amplitude);
            scl *= P.lacunarity; amplitude *= P.roughness;
        }
        else {
            float remainder = P.detail - floor(P.detail);
            if (remainder != 0.0) {
                float lerp_amplitude = lerp(max_amplitude, P.max_distance / scl, amplitude);
                max_amplitude = lerp(max_amplitude, lerp_amplitude, remainder);
                float lerp_distance = lerp(dist, min(dist, octave_distance / scl), amplitude);
                dist = lerp(dist, min(dist, lerp_distance), remainder);
            }
        }
    }
    if (P.normalize_out) dist /= max_amplitude;
    return dist;
}

BNVoronoiOut bn_voronoi_f1_3d(BNVoronoiParams P, float3 coord)
{
    float3 cellPosition_f = floor(coord);
    float3 localPosition = coord - cellPosition_f;
    int3 cellPosition = (int3)cellPosition_f;
    float minDistance = BN_FLT_MAX;
    int3 targetOffset = (int3)0;
    float3 targetPosition = (float3)0;
    BN_LOOP for (int k = -1; k <= 1; k++) {
        BN_LOOP for (int j = -1; j <= 1; j++) {
            for (int i = -1; i <= 1; i++) {
                int3 cellOffset = int3(i, j, k);
                float3 pointPosition = (float3)cellOffset + bn_hash_i3_f3(cellPosition + cellOffset) * P.randomness;
                float distanceToPoint = bn_vbound3(pointPosition, localPosition, P);
                if (distanceToPoint < minDistance) { targetOffset = cellOffset; minDistance = distanceToPoint; targetPosition = pointPosition; }
            }
        }
    }
    BNVoronoiOut o;
    o.dist = bn_vdist3(targetPosition, localPosition, P);
    o.color = bn_hash_i3_f3(cellPosition + targetOffset);
    o.position = float4(targetPosition + cellPosition_f, 0.0);
    return o;
}

BNVoronoiOut bn_voronoi_smooth_f1_3d(BNVoronoiParams P, float3 coord)
{
    float3 cellPosition_f = floor(coord);
    float3 localPosition = coord - cellPosition_f;
    int3 cellPosition = (int3)cellPosition_f;
    float smoothDistance = 0.0;
    float3 smoothColor = float3(0, 0, 0);
    float3 smoothPosition = (float3)0;
    float h = -1.0;
    BN_LOOP for (int k = -2; k <= 2; k++) {
        BN_LOOP for (int j = -2; j <= 2; j++) {
            for (int i = -2; i <= 2; i++) {
                int3 cellOffset = int3(i, j, k);
                float3 pointPosition = (float3)cellOffset + bn_hash_i3_f3(cellPosition + cellOffset) * P.randomness;
                float distanceToPoint = bn_vdist3(pointPosition, localPosition, P);
                h = (h == -1.0) ? 1.0 : smoothstep(0.0, 1.0, 0.5 + 0.5 * (smoothDistance - distanceToPoint) / P.smoothness);
                float correctionFactor = P.smoothness * h * (1.0 - h);
                smoothDistance = lerp(smoothDistance, distanceToPoint, h) - correctionFactor;
                correctionFactor /= 1.0 + 3.0 * P.smoothness;
                float3 cellColor = bn_hash_i3_f3(cellPosition + cellOffset);
                smoothColor = lerp(smoothColor, cellColor, h) - correctionFactor;
                smoothPosition = lerp(smoothPosition, pointPosition, h) - correctionFactor;
            }
        }
    }
    BNVoronoiOut o;
    o.dist = smoothDistance;
    o.color = smoothColor;
    o.position = float4(cellPosition_f + smoothPosition, 0.0);
    return o;
}

BNVoronoiOut bn_voronoi_f2_3d(BNVoronoiParams P, float3 coord)
{
    float3 cellPosition_f = floor(coord);
    float3 localPosition = coord - cellPosition_f;
    int3 cellPosition = (int3)cellPosition_f;
    float distanceF1 = BN_FLT_MAX, distanceF2 = BN_FLT_MAX;
    int3 offsetF1 = (int3)0, offsetF2 = (int3)0;
    float3 positionF1 = (float3)0, positionF2 = (float3)0;
    BN_LOOP for (int k = -1; k <= 1; k++) {
        BN_LOOP for (int j = -1; j <= 1; j++) {
            for (int i = -1; i <= 1; i++) {
                int3 cellOffset = int3(i, j, k);
                float3 pointPosition = (float3)cellOffset + bn_hash_i3_f3(cellPosition + cellOffset) * P.randomness;
                float distanceToPoint = bn_vbound3(pointPosition, localPosition, P);
                if (distanceToPoint < distanceF1) {
                    distanceF2 = distanceF1; distanceF1 = distanceToPoint;
                    offsetF2 = offsetF1; offsetF1 = cellOffset;
                    positionF2 = positionF1; positionF1 = pointPosition;
                }
                else if (distanceToPoint < distanceF2) {
                    distanceF2 = distanceToPoint; offsetF2 = cellOffset; positionF2 = pointPosition;
                }
            }
        }
    }
    BNVoronoiOut o;
    o.dist = bn_vdist3(positionF2, localPosition, P);
    o.color = bn_hash_i3_f3(cellPosition + offsetF2);
    o.position = float4(positionF2 + cellPosition_f, 0.0);
    return o;
}

float bn_voronoi_distance_to_edge_3d(BNVoronoiParams P, float3 coord)
{
    float3 cellPosition_f = floor(coord);
    float3 localPosition = coord - cellPosition_f;
    int3 cellPosition = (int3)cellPosition_f;
    float3 vectorToClosest = (float3)0;
    float minDistance = BN_FLT_MAX;
    BN_LOOP for (int k = -1; k <= 1; k++) {
        BN_LOOP for (int j = -1; j <= 1; j++) {
            for (int i = -1; i <= 1; i++) {
                int3 cellOffset = int3(i, j, k);
                float3 vectorToPoint = (float3)cellOffset + bn_hash_i3_f3(cellPosition + cellOffset) * P.randomness - localPosition;
                float distanceToPoint = dot(vectorToPoint, vectorToPoint);
                if (distanceToPoint < minDistance) { minDistance = distanceToPoint; vectorToClosest = vectorToPoint; }
            }
        }
    }
    minDistance = BN_FLT_MAX;
    BN_LOOP for (int k2 = -1; k2 <= 1; k2++) {
        BN_LOOP for (int j2 = -1; j2 <= 1; j2++) {
            for (int i2 = -1; i2 <= 1; i2++) {
                int3 cellOffset = int3(i2, j2, k2);
                float3 vectorToPoint = (float3)cellOffset + bn_hash_i3_f3(cellPosition + cellOffset) * P.randomness - localPosition;
                float3 perpendicularToEdge = vectorToPoint - vectorToClosest;
                if (dot(perpendicularToEdge, perpendicularToEdge) > 0.0001) {
                    float distanceToEdge = dot((vectorToClosest + vectorToPoint) / 2.0, normalize(perpendicularToEdge));
                    minDistance = min(minDistance, distanceToEdge);
                }
            }
        }
    }
    return minDistance;
}

float bn_voronoi_n_sphere_radius_3d(BNVoronoiParams P, float3 coord)
{
    float3 cellPosition_f = floor(coord);
    float3 localPosition = coord - cellPosition_f;
    int3 cellPosition = (int3)cellPosition_f;
    float3 closestPoint = (float3)0;
    int3 closestPointOffset = (int3)0;
    float minDistance = BN_FLT_MAX;
    BN_LOOP for (int k = -1; k <= 1; k++) {
        BN_LOOP for (int j = -1; j <= 1; j++) {
            for (int i = -1; i <= 1; i++) {
                int3 cellOffset = int3(i, j, k);
                float3 pointPosition = (float3)cellOffset + bn_hash_i3_f3(cellPosition + cellOffset) * P.randomness;
                float distanceToPoint = distance(pointPosition, localPosition);
                if (distanceToPoint < minDistance) { minDistance = distanceToPoint; closestPoint = pointPosition; closestPointOffset = cellOffset; }
            }
        }
    }
    minDistance = BN_FLT_MAX;
    float3 closestPointToClosestPoint = (float3)0;
    BN_LOOP for (int k2 = -1; k2 <= 1; k2++) {
        BN_LOOP for (int j2 = -1; j2 <= 1; j2++) {
            for (int i2 = -1; i2 <= 1; i2++) {
                if (i2 == 0 && j2 == 0 && k2 == 0) continue;
                int3 cellOffset = int3(i2, j2, k2) + closestPointOffset;
                float3 pointPosition = (float3)cellOffset + bn_hash_i3_f3(cellPosition + cellOffset) * P.randomness;
                float distanceToPoint = distance(closestPoint, pointPosition);
                if (distanceToPoint < minDistance) { minDistance = distanceToPoint; closestPointToClosestPoint = pointPosition; }
            }
        }
    }
    return distance(closestPointToClosestPoint, closestPoint) / 2.0;
}

BNVoronoiOut bn_voronoi_octave_3d(BNVoronoiParams P, float3 coord)
{
    if (P.feature == 1) return bn_voronoi_f2_3d(P, coord);
    if (P.feature == 2 && P.smoothness != 0.0) return bn_voronoi_smooth_f1_3d(P, coord);
    return bn_voronoi_f1_3d(P, coord);
}
BNVoronoiOut bn_fractal_voronoi_x_fx_3d(BNVoronoiParams P, float3 coord)
{
    float amplitude = 1.0, max_amplitude = 0.0, scl = 1.0;
    BNVoronoiOut outp; outp.dist = 0.0; outp.color = float3(0, 0, 0); outp.position = float4(0, 0, 0, 0);
    bool zero_input = (P.detail == 0.0 || P.roughness == 0.0);
    int n = (int)ceil(P.detail);
    BN_LOOP for (int i = 0; i <= n; ++i) {
        BNVoronoiOut octave = bn_voronoi_octave_3d(P, coord * scl);
        if (zero_input) { max_amplitude = 1.0; outp = octave; break; }
        if ((float)i <= P.detail) {
            max_amplitude += amplitude;
            outp.dist += octave.dist * amplitude;
            outp.color += octave.color * amplitude;
            outp.position = lerp(outp.position, octave.position / scl, amplitude);
            scl *= P.lacunarity; amplitude *= P.roughness;
        }
        else {
            float remainder = P.detail - floor(P.detail);
            if (remainder != 0.0) {
                max_amplitude = lerp(max_amplitude, max_amplitude + amplitude, remainder);
                outp.dist = lerp(outp.dist, outp.dist + octave.dist * amplitude, remainder);
                outp.color = lerp(outp.color, outp.color + octave.color * amplitude, remainder);
                outp.position = lerp(outp.position, lerp(outp.position, octave.position / scl, amplitude), remainder);
            }
        }
    }
    if (P.normalize_out) { outp.dist /= max_amplitude * P.max_distance; outp.color /= max_amplitude; }
    outp.position = (P.scale != 0.0) ? outp.position / P.scale : float4(0, 0, 0, 0);
    return outp;
}
float bn_fractal_voronoi_distance_to_edge_3d(BNVoronoiParams P, float3 coord)
{
    float amplitude = 1.0, max_amplitude = P.max_distance, scl = 1.0, dist = 8.0;
    bool zero_input = (P.detail == 0.0 || P.roughness == 0.0);
    int n = (int)ceil(P.detail);
    BN_LOOP for (int i = 0; i <= n; ++i) {
        float octave_distance = bn_voronoi_distance_to_edge_3d(P, coord * scl);
        if (zero_input) { dist = octave_distance; break; }
        if ((float)i <= P.detail) {
            max_amplitude = lerp(max_amplitude, P.max_distance / scl, amplitude);
            dist = lerp(dist, min(dist, octave_distance / scl), amplitude);
            scl *= P.lacunarity; amplitude *= P.roughness;
        }
        else {
            float remainder = P.detail - floor(P.detail);
            if (remainder != 0.0) {
                float lerp_amplitude = lerp(max_amplitude, P.max_distance / scl, amplitude);
                max_amplitude = lerp(max_amplitude, lerp_amplitude, remainder);
                float lerp_distance = lerp(dist, min(dist, octave_distance / scl), amplitude);
                dist = lerp(dist, min(dist, lerp_distance), remainder);
            }
        }
    }
    if (P.normalize_out) dist /= max_amplitude;
    return dist;
}

BNVoronoiOut bn_voronoi_f1_4d(BNVoronoiParams P, float4 coord)
{
    float4 cellPosition_f = floor(coord);
    float4 localPosition = coord - cellPosition_f;
    int4 cellPosition = (int4)cellPosition_f;
    float minDistance = BN_FLT_MAX;
    int4 targetOffset = (int4)0;
    float4 targetPosition = (float4)0;
    BN_LOOP for (int u = -1; u <= 1; u++) {
        BN_LOOP for (int k = -1; k <= 1; k++) {
            BN_LOOP for (int j = -1; j <= 1; j++) {
                for (int i = -1; i <= 1; i++) {
                    int4 cellOffset = int4(i, j, k, u);
                    float4 pointPosition = (float4)cellOffset + bn_hash_i4_f4(cellPosition + cellOffset) * P.randomness;
                    float distanceToPoint = bn_vbound4(pointPosition, localPosition, P);
                    if (distanceToPoint < minDistance) { targetOffset = cellOffset; minDistance = distanceToPoint; targetPosition = pointPosition; }
                }
            }
        }
    }
    BNVoronoiOut o;
    o.dist = bn_vdist4(targetPosition, localPosition, P);
    o.color = bn_hash_i4_f3(cellPosition + targetOffset);
    o.position = targetPosition + cellPosition_f;
    return o;
}

BNVoronoiOut bn_voronoi_smooth_f1_4d(BNVoronoiParams P, float4 coord)
{
    float4 cellPosition_f = floor(coord);
    float4 localPosition = coord - cellPosition_f;
    int4 cellPosition = (int4)cellPosition_f;
    float smoothDistance = 0.0;
    float3 smoothColor = float3(0, 0, 0);
    float4 smoothPosition = (float4)0;
    float h = -1.0;
    BN_LOOP for (int u = -2; u <= 2; u++) {
        BN_LOOP for (int k = -2; k <= 2; k++) {
            BN_LOOP for (int j = -2; j <= 2; j++) {
                for (int i = -2; i <= 2; i++) {
                    int4 cellOffset = int4(i, j, k, u);
                    float4 pointPosition = (float4)cellOffset + bn_hash_i4_f4(cellPosition + cellOffset) * P.randomness;
                    float distanceToPoint = bn_vdist4(pointPosition, localPosition, P);
                    h = (h == -1.0) ? 1.0 : smoothstep(0.0, 1.0, 0.5 + 0.5 * (smoothDistance - distanceToPoint) / P.smoothness);
                    float correctionFactor = P.smoothness * h * (1.0 - h);
                    smoothDistance = lerp(smoothDistance, distanceToPoint, h) - correctionFactor;
                    correctionFactor /= 1.0 + 3.0 * P.smoothness;
                    float3 cellColor = bn_hash_i4_f3(cellPosition + cellOffset);
                    smoothColor = lerp(smoothColor, cellColor, h) - correctionFactor;
                    smoothPosition = lerp(smoothPosition, pointPosition, h) - correctionFactor;
                }
            }
        }
    }
    BNVoronoiOut o;
    o.dist = smoothDistance;
    o.color = smoothColor;
    o.position = cellPosition_f + smoothPosition;
    return o;
}

BNVoronoiOut bn_voronoi_f2_4d(BNVoronoiParams P, float4 coord)
{
    float4 cellPosition_f = floor(coord);
    float4 localPosition = coord - cellPosition_f;
    int4 cellPosition = (int4)cellPosition_f;
    float distanceF1 = BN_FLT_MAX, distanceF2 = BN_FLT_MAX;
    int4 offsetF1 = (int4)0, offsetF2 = (int4)0;
    float4 positionF1 = (float4)0, positionF2 = (float4)0;
    BN_LOOP for (int u = -1; u <= 1; u++) {
        BN_LOOP for (int k = -1; k <= 1; k++) {
            BN_LOOP for (int j = -1; j <= 1; j++) {
                for (int i = -1; i <= 1; i++) {
                    int4 cellOffset = int4(i, j, k, u);
                    float4 pointPosition = (float4)cellOffset + bn_hash_i4_f4(cellPosition + cellOffset) * P.randomness;
                    float distanceToPoint = bn_vbound4(pointPosition, localPosition, P);
                    if (distanceToPoint < distanceF1) {
                        distanceF2 = distanceF1; distanceF1 = distanceToPoint;
                        offsetF2 = offsetF1; offsetF1 = cellOffset;
                        positionF2 = positionF1; positionF1 = pointPosition;
                    }
                    else if (distanceToPoint < distanceF2) {
                        distanceF2 = distanceToPoint; offsetF2 = cellOffset; positionF2 = pointPosition;
                    }
                }
            }
        }
    }
    BNVoronoiOut o;
    o.dist = bn_vdist4(positionF2, localPosition, P);
    o.color = bn_hash_i4_f3(cellPosition + offsetF2);
    o.position = positionF2 + cellPosition_f;
    return o;
}

float bn_voronoi_distance_to_edge_4d(BNVoronoiParams P, float4 coord)
{
    float4 cellPosition_f = floor(coord);
    float4 localPosition = coord - cellPosition_f;
    int4 cellPosition = (int4)cellPosition_f;
    float4 vectorToClosest = (float4)0;
    float minDistance = BN_FLT_MAX;
    BN_LOOP for (int u = -1; u <= 1; u++) {
        BN_LOOP for (int k = -1; k <= 1; k++) {
            BN_LOOP for (int j = -1; j <= 1; j++) {
                for (int i = -1; i <= 1; i++) {
                    int4 cellOffset = int4(i, j, k, u);
                    float4 vectorToPoint = (float4)cellOffset + bn_hash_i4_f4(cellPosition + cellOffset) * P.randomness - localPosition;
                    float distanceToPoint = dot(vectorToPoint, vectorToPoint);
                    if (distanceToPoint < minDistance) { minDistance = distanceToPoint; vectorToClosest = vectorToPoint; }
                }
            }
        }
    }
    minDistance = BN_FLT_MAX;
    BN_LOOP for (int u2 = -1; u2 <= 1; u2++) {
        BN_LOOP for (int k2 = -1; k2 <= 1; k2++) {
            BN_LOOP for (int j2 = -1; j2 <= 1; j2++) {
                for (int i2 = -1; i2 <= 1; i2++) {
                    int4 cellOffset = int4(i2, j2, k2, u2);
                    float4 vectorToPoint = (float4)cellOffset + bn_hash_i4_f4(cellPosition + cellOffset) * P.randomness - localPosition;
                    float4 perpendicularToEdge = vectorToPoint - vectorToClosest;
                    if (dot(perpendicularToEdge, perpendicularToEdge) > 0.0001) {
                        float distanceToEdge = dot((vectorToClosest + vectorToPoint) / 2.0, normalize(perpendicularToEdge));
                        minDistance = min(minDistance, distanceToEdge);
                    }
                }
            }
        }
    }
    return minDistance;
}

float bn_voronoi_n_sphere_radius_4d(BNVoronoiParams P, float4 coord)
{
    float4 cellPosition_f = floor(coord);
    float4 localPosition = coord - cellPosition_f;
    int4 cellPosition = (int4)cellPosition_f;
    float4 closestPoint = (float4)0;
    int4 closestPointOffset = (int4)0;
    float minDistance = BN_FLT_MAX;
    BN_LOOP for (int u = -1; u <= 1; u++) {
        BN_LOOP for (int k = -1; k <= 1; k++) {
            BN_LOOP for (int j = -1; j <= 1; j++) {
                for (int i = -1; i <= 1; i++) {
                    int4 cellOffset = int4(i, j, k, u);
                    float4 pointPosition = (float4)cellOffset + bn_hash_i4_f4(cellPosition + cellOffset) * P.randomness;
                    float distanceToPoint = distance(pointPosition, localPosition);
                    if (distanceToPoint < minDistance) { minDistance = distanceToPoint; closestPoint = pointPosition; closestPointOffset = cellOffset; }
                }
            }
        }
    }
    minDistance = BN_FLT_MAX;
    float4 closestPointToClosestPoint = (float4)0;
    BN_LOOP for (int u2 = -1; u2 <= 1; u2++) {
        BN_LOOP for (int k2 = -1; k2 <= 1; k2++) {
            BN_LOOP for (int j2 = -1; j2 <= 1; j2++) {
                for (int i2 = -1; i2 <= 1; i2++) {
                    if (i2 == 0 && j2 == 0 && k2 == 0 && u2 == 0) continue;
                    int4 cellOffset = int4(i2, j2, k2, u2) + closestPointOffset;
                    float4 pointPosition = (float4)cellOffset + bn_hash_i4_f4(cellPosition + cellOffset) * P.randomness;
                    float distanceToPoint = distance(closestPoint, pointPosition);
                    if (distanceToPoint < minDistance) { minDistance = distanceToPoint; closestPointToClosestPoint = pointPosition; }
                }
            }
        }
    }
    return distance(closestPointToClosestPoint, closestPoint) / 2.0;
}

BNVoronoiOut bn_voronoi_octave_4d(BNVoronoiParams P, float4 coord)
{
    if (P.feature == 1) return bn_voronoi_f2_4d(P, coord);
    if (P.feature == 2 && P.smoothness != 0.0) return bn_voronoi_smooth_f1_4d(P, coord);
    return bn_voronoi_f1_4d(P, coord);
}
BNVoronoiOut bn_fractal_voronoi_x_fx_4d(BNVoronoiParams P, float4 coord)
{
    float amplitude = 1.0, max_amplitude = 0.0, scl = 1.0;
    BNVoronoiOut outp; outp.dist = 0.0; outp.color = float3(0, 0, 0); outp.position = float4(0, 0, 0, 0);
    bool zero_input = (P.detail == 0.0 || P.roughness == 0.0);
    int n = (int)ceil(P.detail);
    BN_LOOP for (int i = 0; i <= n; ++i) {
        BNVoronoiOut octave = bn_voronoi_octave_4d(P, coord * scl);
        if (zero_input) { max_amplitude = 1.0; outp = octave; break; }
        if ((float)i <= P.detail) {
            max_amplitude += amplitude;
            outp.dist += octave.dist * amplitude;
            outp.color += octave.color * amplitude;
            outp.position = lerp(outp.position, octave.position / scl, amplitude);
            scl *= P.lacunarity; amplitude *= P.roughness;
        }
        else {
            float remainder = P.detail - floor(P.detail);
            if (remainder != 0.0) {
                max_amplitude = lerp(max_amplitude, max_amplitude + amplitude, remainder);
                outp.dist = lerp(outp.dist, outp.dist + octave.dist * amplitude, remainder);
                outp.color = lerp(outp.color, outp.color + octave.color * amplitude, remainder);
                outp.position = lerp(outp.position, lerp(outp.position, octave.position / scl, amplitude), remainder);
            }
        }
    }
    if (P.normalize_out) { outp.dist /= max_amplitude * P.max_distance; outp.color /= max_amplitude; }
    outp.position = (P.scale != 0.0) ? outp.position / P.scale : float4(0, 0, 0, 0);
    return outp;
}
float bn_fractal_voronoi_distance_to_edge_4d(BNVoronoiParams P, float4 coord)
{
    float amplitude = 1.0, max_amplitude = P.max_distance, scl = 1.0, dist = 8.0;
    bool zero_input = (P.detail == 0.0 || P.roughness == 0.0);
    int n = (int)ceil(P.detail);
    BN_LOOP for (int i = 0; i <= n; ++i) {
        float octave_distance = bn_voronoi_distance_to_edge_4d(P, coord * scl);
        if (zero_input) { dist = octave_distance; break; }
        if ((float)i <= P.detail) {
            max_amplitude = lerp(max_amplitude, P.max_distance / scl, amplitude);
            dist = lerp(dist, min(dist, octave_distance / scl), amplitude);
            scl *= P.lacunarity; amplitude *= P.roughness;
        }
        else {
            float remainder = P.detail - floor(P.detail);
            if (remainder != 0.0) {
                float lerp_amplitude = lerp(max_amplitude, P.max_distance / scl, amplitude);
                max_amplitude = lerp(max_amplitude, lerp_amplitude, remainder);
                float lerp_distance = lerp(dist, min(dist, octave_distance / scl), amplitude);
                dist = lerp(dist, min(dist, lerp_distance), remainder);
            }
        }
    }
    if (P.normalize_out) dist /= max_amplitude;
    return dist;
}

// Voronoi Texture ノード（出力: Distance, Color, Position, W, Radius）
void bn_node_voronoi(int dims, int feature, int metric, float3 vec, float wv, float scale, float detail, float roughness,
                     float lacunarity, float smoothness, float exponent, float randomness, bool normalize_out,
                     out float oDist, out float4 oColor, out float3 oPos, out float oW, out float oRadius)
{
    BNVoronoiParams P;
    P.feature = feature; P.metric = metric;
    P.scale = scale;
    P.detail = clamp(detail, 0.0, 15.0);
    P.roughness = clamp(roughness, 0.0, 1.0);
    P.lacunarity = lacunarity;
    P.smoothness = clamp(smoothness / 2.0, 0.0, 0.5);
    P.exponent = exponent;
    P.randomness = clamp(randomness, 0.0, 1.0);
    P.max_distance = 0.0;
    P.normalize_out = normalize_out;
    vec *= scale; wv *= scale;
    oDist = 0.0; oColor = float4(0, 0, 0, 1); oPos = float3(0, 0, 0); oW = 0.0; oRadius = 0.0;
    float m = 0.5 + 0.5 * P.randomness;
    if (feature == 3) {   // DISTANCE_TO_EDGE
        P.max_distance = m;
        if (dims == 1) oDist = bn_fractal_voronoi_distance_to_edge_1d(P, wv);
        else if (dims == 2) oDist = bn_fractal_voronoi_distance_to_edge_2d(P, vec.xy);
        else if (dims == 3) oDist = bn_fractal_voronoi_distance_to_edge_3d(P, vec);
        else oDist = bn_fractal_voronoi_distance_to_edge_4d(P, float4(vec, wv));
        return;
    }
    if (feature == 4) {   // N_SPHERE_RADIUS
        if (dims == 1) oRadius = bn_voronoi_n_sphere_radius_1d(P, wv);
        else if (dims == 2) oRadius = bn_voronoi_n_sphere_radius_2d(P, vec.xy);
        else if (dims == 3) oRadius = bn_voronoi_n_sphere_radius_3d(P, vec);
        else oRadius = bn_voronoi_n_sphere_radius_4d(P, float4(vec, wv));
        return;
    }
    float f2 = (feature == 1) ? 2.0 : 1.0;
    BNVoronoiOut o;
    if (dims == 1) {
        P.max_distance = m * f2;
        o = bn_fractal_voronoi_x_fx_1d(P, wv);
    }
    else if (dims == 2) {
        P.max_distance = bn_vdist2(float2(0, 0), float2(m, m), P) * f2;
        o = bn_fractal_voronoi_x_fx_2d(P, vec.xy);
    }
    else if (dims == 3) {
        P.max_distance = bn_vdist3(float3(0, 0, 0), float3(m, m, m), P) * f2;
        o = bn_fractal_voronoi_x_fx_3d(P, vec);
    }
    else {
        P.max_distance = bn_vdist4(float4(0, 0, 0, 0), float4(m, m, m, m), P) * f2;
        o = bn_fractal_voronoi_x_fx_4d(P, float4(vec, wv));
    }
    oDist = o.dist;
    oColor = float4(o.color, 1.0);
    oPos = o.position.xyz;
    oW = o.position.w;
}

// Wave texture (svm_wave)。type 0 BANDS / 1 RINGS, dir 0 X,1 Y,2 Z,3 DIAGONAL(bands)/SPHERICAL(rings), profile 0 SIN,1 SAW,2 TRI
float bn_wave(int type, int dir, int profile, float3 p, float distortion, float detail, float dscale, float droughness, float phase)
{
    p = (p + 0.000001) * 0.999999;
    float n;
    if (type == 0) {
        if (dir == 0) n = p.x * 20.0;
        else if (dir == 1) n = p.y * 20.0;
        else if (dir == 2) n = p.z * 20.0;
        else n = (p.x + p.y + p.z) * 10.0;
    }
    else {
        float3 rp = p;
        if (dir == 0) rp *= float3(0.0, 1.0, 1.0);
        else if (dir == 1) rp *= float3(1.0, 0.0, 1.0);
        else if (dir == 2) rp *= float3(1.0, 1.0, 0.0);
        n = length(rp) * 20.0;
    }
    n += phase;
    if (distortion != 0.0) n += distortion * (bn_noise_fbm_3d(p * dscale, detail, droughness, 2.0, true) * 2.0 - 1.0);
    if (profile == 0) return 0.5 + 0.5 * sin(n - BN_PI * 0.5);
    if (profile == 1) { n /= BN_TAU; return n - floor(n); }
    n /= BN_TAU;
    return abs(n - floor(n + 0.5)) * 2.0;
}

// Brick texture (svm_brick)
float bn_brick_noise(uint n)
{
    n = (n + 1013u) & 0x7fffffffu;
    n = (n >> 13u) ^ n;
    uint nn = (n * (n * n * 60493u + 19990303u) + 1376312589u) & 0x7fffffffu;
    return 0.5 * ((float)nn / 1073741824.0);
}
float2 bn_brick(float3 p, float mortar_size, float mortar_smooth, float bias, float brick_width, float row_height,
                float offset_amount, int offset_frequency, float squash_amount, int squash_frequency)
{
    float offset = 0.0;
    int rownum = (int)floor(p.y / row_height);
    if (offset_frequency != 0 && squash_frequency != 0) {
        // 余りが 0 かどうかだけを見るので、符号なしで計算してよい（整数の % は遅いので uint で）
        brick_width *= (((uint)abs(rownum) % (uint)squash_frequency) != 0u) ? 1.0 : squash_amount;
        offset = (((uint)abs(rownum) % (uint)offset_frequency) != 0u) ? 0.0 : (brick_width * offset_amount);
    }
    int bricknum = (int)floor((p.x + offset) / brick_width);
    float x = (p.x + offset) - brick_width * bricknum;
    float y = p.y - row_height * rownum;
    float tint = saturate(bn_brick_noise((uint)((rownum << 16) + (bricknum & 0xFFFF))) + bias);
    float min_dist = min(min(x, y), min(brick_width - x, row_height - y));
    float mortar;
    if (min_dist >= mortar_size) mortar = 0.0;
    else if (mortar_smooth == 0.0) mortar = 1.0;
    else {
        min_dist = 1.0 - min_dist / mortar_size;
        float t = min_dist / mortar_smooth;
        mortar = (min_dist < mortar_smooth) ? t * t * (3.0 - 2.0 * t) : 1.0;
    }
    return float2(tint, mortar);
}

#endif // BN_PROCEDURAL_INCLUDED
