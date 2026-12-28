// =============================================================================
//  BNCore.cginc  —  Noodle Shader : 共通関数（Blender 5.x のノード計算の HLSL 版）
//
//  Cycles カーネル (Apache-2.0, Copyright 2011-2022 Blender Foundation) の
//  util/hash.h, svm/noise.h, svm/math_util.h, svm/color_util.h などを移植。
//
//  座標系: ノードグラフ内のベクトルはすべて Blender と同じ Z-up（右手系）で扱う。
//  Unity 側（Y-up, 左手系）との変換は bn_u2b / bn_b2u。
// =============================================================================
#ifndef BN_CORE_INCLUDED
#define BN_CORE_INCLUDED

#define BN_PI      3.14159265358979323846
#define BN_TAU     6.28318530717958647692
#define BN_FLT_MAX 3.402823466e+38
#define BN_FLT_EPSILON 1.192092896e-07

#pragma warning (disable : 3557)   // loop only executes for 1 iteration
#pragma warning (disable : 3571)   // pow(f, e) will not work for negative f
#pragma warning (disable : 4008)   // division by zero (safe_divide で回避済み)

// オクターブ・Voronoi の外側のループ: 展開させない（展開するとコードが数十〜数百倍になり、コンパイルが何時間もかかることがある）
// BN_UNROLL_LOOPS を定義すると展開をコンパイラに任せる（実行時は少し速いがコンパイルが遅い）
#if defined(BN_UNROLL_LOOPS)
#define BN_LOOP
#else
#define BN_LOOP [loop]
#endif

// ---- 座標系変換 ---------------------------------------------------------------
// Unity (x, y, z)  ->  Blender (-x, -z, y)
float3 bn_u2b(float3 u) { return float3(-u.x, -u.z, u.y); }
// Blender (x, y, z) -> Unity (-x, z, -y)
float3 bn_b2u(float3 b) { return float3(-b.x, b.z, -b.y); }

// ---- 型変換（Blender の暗黙変換）-------------------------------------------------
float  bn_luma(float3 c) { return dot(c, float3(0.2126, 0.7152, 0.0722)); }
float  bn_c2f(float4 c) { return bn_luma(c.rgb); }
float  bn_v2f(float3 v) { return (v.x + v.y + v.z) * (1.0 / 3.0); }
float3 bn_f2v(float f)  { return float3(f, f, f); }
float4 bn_f2c(float f)  { return float4(f, f, f, 1.0); }
float4 bn_v2c(float3 v) { return float4(v, 1.0); }
float3 bn_c2v(float4 c) { return c.rgb; }

// sRGB <-> リニア（Blender の OCIO sRGB と同じ区分関数）
float3 bn_srgb_to_linear(float3 c)
{
    c = max(c, 0.0);
    return (c <= 0.04045) ? c / 12.92 : pow((c + 0.055) / 1.055, 2.4);
}
float3 bn_linear_to_srgb(float3 c)
{
    c = max(c, 0.0);
    return (c <= 0.0031308) ? c * 12.92 : 1.055 * pow(c, 1.0 / 2.4) - 0.055;
}

// ---- 安全な演算 (util/math.h) ------------------------------------------------------
// GPU の割り算は正しく丸められないので、商がちょうど整数になる場合だけ補正する
// （floor / trunc の結果が CPU の Cycles と 1 ずれるのを防ぐ）
float  bn_div(float a, float b)
{
    float q = a / b;
    float n = round(q);
    return (n != q && a - n * b == 0.0) ? n : q;
}
float  bn_safe_divide(float a, float b) { return (b != 0.0) ? a / b : 0.0; }
float3 bn_safe_divide3(float3 a, float3 b)
{
    return float3(bn_safe_divide(a.x, b.x), bn_safe_divide(a.y, b.y), bn_safe_divide(a.z, b.z));
}
float  bn_safe_modulo(float a, float b)
{
    if (b == 0.0) return 0.0;
    float q = bn_div(a, b);
    return a - b * ((q >= 0.0) ? floor(q) : ceil(q));
}
float  bn_safe_floored_modulo(float a, float b) { return (b != 0.0) ? a - floor(bn_div(a, b)) * b : 0.0; }
float  bn_snap(float a, float b) { return floor(bn_div(a, b)) * b; }
float  bn_safe_sqrt(float f) { return sqrt(max(f, 0.0)); }
float  bn_inv_sqrt(float f) { return (f > 0.0) ? 1.0 / sqrt(f) : 0.0; }
float  bn_safe_pow(float a, float b)
{
    // Cycles の safe_powf / compatible_powf と同じ（負の底は整数の指数のときだけ）
    if (a < 0.0 && b != (float)(int)b) return 0.0;
    if (b == 0.0) return 1.0;
    float r = pow(abs(a), b);
    return (a < 0.0 && (((int)b) & 1) != 0) ? -r : r;
}
float  bn_safe_log(float a, float b)
{
    if (a <= 0.0 || b <= 0.0) return 0.0;
    return bn_safe_divide(log(a), log(b));
}
float  bn_safe_asin(float a) { return asin(clamp(a, -1.0, 1.0)); }
float  bn_safe_acos(float a) { return acos(clamp(a, -1.0, 1.0)); }
float  bn_sign(float f) { return (f == 0.0) ? 0.0 : ((f > 0.0) ? 1.0 : -1.0); }
float  bn_fract(float a) { return a - floor(a); }
float  bn_wrap(float value, float vmax, float vmin)
{
    float range = vmax - vmin;
    return (range != 0.0) ? value - (range * floor(bn_div(value - vmin, range))) : vmin;
}
float  bn_pingpong(float a, float b)
{
    return (b != 0.0) ? abs(bn_fract(bn_div(a - b, b * 2.0)) * b * 2.0 - b) : 0.0;
}
float  bn_smoothmin(float a, float b, float k)
{
    if (k != 0.0) {
        float h = max(k - abs(a - b), 0.0) / k;
        return min(a, b) - h * h * h * k * (1.0 / 6.0);
    }
    return min(a, b);
}
float  bn_smoothstep(float e0, float e1, float x)
{
    if (x < e0) return 0.0;
    if (x >= e1) return 1.0;
    float t = (x - e0) / (e1 - e0);
    return (3.0 - 2.0 * t) * (t * t);
}
float  bn_smootherstep(float e0, float e1, float x)
{
    x = clamp(bn_safe_divide(x - e0, e1 - e0), 0.0, 1.0);
    return x * x * x * (x * (x * 6.0 - 15.0) + 10.0);
}
float3 bn_safe_normalize(float3 v)
{
    float l = length(v);
    return (l != 0.0) ? v / l : float3(0.0, 0.0, 0.0);
}

// =============================================================================
//  Hash (util/hash.h)
// =============================================================================
uint bn_rot(uint x, uint k) { return (x << k) | (x >> (32u - k)); }

void bn_jmix(inout uint a, inout uint b, inout uint c)
{
    a -= c; a ^= bn_rot(c, 4u);  c += b;
    b -= a; b ^= bn_rot(a, 6u);  a += c;
    c -= b; c ^= bn_rot(b, 8u);  b += a;
    a -= c; a ^= bn_rot(c, 16u); c += b;
    b -= a; b ^= bn_rot(a, 19u); a += c;
    c -= b; c ^= bn_rot(b, 4u);  b += a;
}
void bn_jfinal(inout uint a, inout uint b, inout uint c)
{
    c ^= b; c -= bn_rot(b, 14u);
    a ^= c; a -= bn_rot(c, 11u);
    b ^= a; b -= bn_rot(a, 25u);
    c ^= b; c -= bn_rot(b, 16u);
    a ^= c; a -= bn_rot(c, 4u);
    b ^= a; b -= bn_rot(a, 14u);
    c ^= b; c -= bn_rot(b, 24u);
}
uint bn_hash_uint(uint kx)
{
    uint a = 0xdeadbeefu + (1u << 2u) + 13u; uint b = a; uint c = a;
    a += kx; bn_jfinal(a, b, c); return c;
}
uint bn_hash_uint2(uint kx, uint ky)
{
    uint a = 0xdeadbeefu + (2u << 2u) + 13u; uint b = a; uint c = a;
    b += ky; a += kx; bn_jfinal(a, b, c); return c;
}
uint bn_hash_uint3(uint kx, uint ky, uint kz)
{
    uint a = 0xdeadbeefu + (3u << 2u) + 13u; uint b = a; uint c = a;
    c += kz; b += ky; a += kx; bn_jfinal(a, b, c); return c;
}
uint bn_hash_uint4(uint kx, uint ky, uint kz, uint kw)
{
    uint a = 0xdeadbeefu + (4u << 2u) + 13u; uint b = a; uint c = a;
    a += kx; b += ky; c += kz; bn_jmix(a, b, c);
    a += kw; bn_jfinal(a, b, c); return c;
}
float bn_u2f(uint n) { return float(n) * 2.3283064365386963e-10; }   // (float)n / (float)0xFFFFFFFF

float bn_hash_f_f(float k)   { return bn_u2f(bn_hash_uint(asuint(k))); }
float bn_hash_f2_f(float2 k) { return bn_u2f(bn_hash_uint2(asuint(k.x), asuint(k.y))); }
float bn_hash_f3_f(float3 k) { return bn_u2f(bn_hash_uint3(asuint(k.x), asuint(k.y), asuint(k.z))); }
float bn_hash_f4_f(float4 k) { return bn_u2f(bn_hash_uint4(asuint(k.x), asuint(k.y), asuint(k.z), asuint(k.w))); }

float3 bn_hash_f_f3(float k)  { return float3(bn_hash_f_f(k), bn_hash_f2_f(float2(k, 1.0)), bn_hash_f2_f(float2(k, 2.0))); }
float3 bn_hash_f2_f3(float2 k){ return float3(bn_hash_f2_f(k), bn_hash_f3_f(float3(k, 1.0)), bn_hash_f3_f(float3(k, 2.0))); }
float3 bn_hash_f3_f3(float3 k){ return float3(bn_hash_f3_f(k), bn_hash_f4_f(float4(k, 1.0)), bn_hash_f4_f(float4(k, 2.0))); }
float3 bn_hash_f4_f3(float4 k){ return float3(bn_hash_f4_f(k), bn_hash_f4_f(k.zxwy), bn_hash_f4_f(k.wzyx)); }
float2 bn_hash_f2_f2(float2 k){ return float2(bn_hash_f2_f(k), bn_hash_f3_f(float3(k, 1.0))); }
float3 bn_hash_f3_f3b(float3 k){ return bn_hash_f3_f3(k); }
float4 bn_hash_f4_f4(float4 k)
{
    return float4(bn_hash_f4_f(k), bn_hash_f4_f(k.wxyz), bn_hash_f4_f(k.zwxy), bn_hash_f4_f(k.yzwx));
}

// PCG（Voronoi のセル乱数）
int2 bn_pcg2d(int2 v)
{
    v = v * 1664525 + 1013904223;
    v.x += v.y * 1664525; v.y += v.x * 1664525;
    v = v ^ (v >> 16);
    v.x += v.y * 1664525; v.y += v.x * 1664525;
    return v & 0x7FFFFFFF;
}
int3 bn_pcg3d(int3 v)
{
    v = v * 1664525 + 1013904223;
    v.x += v.y * v.z; v.y += v.z * v.x; v.z += v.x * v.y;
    v = v ^ (v >> 16);
    v.x += v.y * v.z; v.y += v.z * v.x; v.z += v.x * v.y;
    return v & 0x7FFFFFFF;
}
int4 bn_pcg4d(int4 v)
{
    v = v * 1664525 + 1013904223;
    v.x += v.y * v.w; v.y += v.z * v.x; v.z += v.x * v.y; v.w += v.y * v.z;
    v = v ^ (v >> 16);
    v.x += v.y * v.w; v.y += v.z * v.x; v.z += v.x * v.y; v.w += v.y * v.z;
    return v & 0x7FFFFFFF;
}
#define BN_PCG_SCALE 4.656612873077393e-10
float2 bn_hash_i2_f2(int2 k) { return float2(bn_pcg2d(k)) * BN_PCG_SCALE; }
float3 bn_hash_i3_f3(int3 k) { return float3(bn_pcg3d(k)) * BN_PCG_SCALE; }
float4 bn_hash_i4_f4(int4 k) { return float4(bn_pcg4d(k)) * BN_PCG_SCALE; }
float3 bn_hash_i2_f3(int2 k) { return bn_hash_i3_f3(int3(k, 0)); }
float3 bn_hash_i4_f3(int4 k) { return bn_hash_i4_f4(k).xyz; }

// =============================================================================
//  Perlin noise (svm/noise.h)
// =============================================================================
float bn_fade(float t) { return t * t * t * (t * (t * 6.0 - 15.0) + 10.0); }
float bn_negate_if(float v, uint c) { return (c != 0u) ? -v : v; }

float bn_grad1(uint hash, float x)
{
    uint h = hash & 15u;
    float g = 1.0 + (float)(h & 7u);
    return bn_negate_if(g, h & 8u) * x;
}
float bn_grad2(uint hash, float x, float y)
{
    uint h = hash & 7u;
    float u = (h < 4u) ? x : y;
    float v = 2.0 * ((h < 4u) ? y : x);
    return bn_negate_if(u, h & 1u) + bn_negate_if(v, h & 2u);
}
float bn_grad3(uint hash, float x, float y, float z)
{
    uint h = hash & 15u;
    float u = (h < 8u) ? x : y;
    float vt = ((h == 12u) || (h == 14u)) ? x : z;
    float v = (h < 4u) ? y : vt;
    return bn_negate_if(u, h & 1u) + bn_negate_if(v, h & 2u);
}
float bn_grad4(uint hash, float x, float y, float z, float w)
{
    uint h = hash & 31u;
    float u = (h < 24u) ? x : y;
    float v = (h < 16u) ? y : z;
    float s = (h < 8u) ? z : w;
    return bn_negate_if(u, h & 1u) + bn_negate_if(v, h & 2u) + bn_negate_if(s, h & 4u);
}
float bn_bi_mix(float v0, float v1, float v2, float v3, float x, float y)
{
    float x1 = 1.0 - x;
    return (1.0 - y) * (v0 * x1 + v1 * x) + y * (v2 * x1 + v3 * x);
}
float bn_tri_mix(float v0, float v1, float v2, float v3, float v4, float v5, float v6, float v7,
                 float x, float y, float z)
{
    float x1 = 1.0 - x, y1 = 1.0 - y, z1 = 1.0 - z;
    return z1 * (y1 * (v0 * x1 + v1 * x) + y * (v2 * x1 + v3 * x)) +
           z * (y1 * (v4 * x1 + v5 * x) + y * (v6 * x1 + v7 * x));
}

float bn_perlin_1d(float x)
{
    float xf = floor(x); int X = (int)xf; float fx = x - xf;
    float u = bn_fade(fx);
    return lerp(bn_grad1(bn_hash_uint(uint(X)), fx), bn_grad1(bn_hash_uint(uint(X + 1)), fx - 1.0), u);
}
float bn_perlin_2d(float x, float y)
{
    float xf = floor(x), yf = floor(y);
    int X = (int)xf, Y = (int)yf;
    float fx = x - xf, fy = y - yf;
    float u = bn_fade(fx), v = bn_fade(fy);
    return bn_bi_mix(bn_grad2(bn_hash_uint2(uint(X), uint(Y)), fx, fy),
                     bn_grad2(bn_hash_uint2(uint(X + 1), uint(Y)), fx - 1.0, fy),
                     bn_grad2(bn_hash_uint2(uint(X), uint(Y + 1)), fx, fy - 1.0),
                     bn_grad2(bn_hash_uint2(uint(X + 1), uint(Y + 1)), fx - 1.0, fy - 1.0), u, v);
}
float bn_perlin_3d(float x, float y, float z)
{
    float xf = floor(x), yf = floor(y), zf = floor(z);
    int X = (int)xf, Y = (int)yf, Z = (int)zf;
    float fx = x - xf, fy = y - yf, fz = z - zf;
    float u = bn_fade(fx), v = bn_fade(fy), w = bn_fade(fz);
    return bn_tri_mix(bn_grad3(bn_hash_uint3(uint(X), uint(Y), uint(Z)), fx, fy, fz),
                      bn_grad3(bn_hash_uint3(uint(X + 1), uint(Y), uint(Z)), fx - 1.0, fy, fz),
                      bn_grad3(bn_hash_uint3(uint(X), uint(Y + 1), uint(Z)), fx, fy - 1.0, fz),
                      bn_grad3(bn_hash_uint3(uint(X + 1), uint(Y + 1), uint(Z)), fx - 1.0, fy - 1.0, fz),
                      bn_grad3(bn_hash_uint3(uint(X), uint(Y), uint(Z + 1)), fx, fy, fz - 1.0),
                      bn_grad3(bn_hash_uint3(uint(X + 1), uint(Y), uint(Z + 1)), fx - 1.0, fy, fz - 1.0),
                      bn_grad3(bn_hash_uint3(uint(X), uint(Y + 1), uint(Z + 1)), fx, fy - 1.0, fz - 1.0),
                      bn_grad3(bn_hash_uint3(uint(X + 1), uint(Y + 1), uint(Z + 1)), fx - 1.0, fy - 1.0, fz - 1.0),
                      u, v, w);
}
float bn_perlin_4d(float x, float y, float z, float w)
{
    float xf = floor(x), yf = floor(y), zf = floor(z), wf = floor(w);
    int X = (int)xf, Y = (int)yf, Z = (int)zf, W = (int)wf;
    float fx = x - xf, fy = y - yf, fz = z - zf, fw = w - wf;
    float u = bn_fade(fx), v = bn_fade(fy), t = bn_fade(fz), s = bn_fade(fw);
    float a = bn_tri_mix(
        bn_grad4(bn_hash_uint4(uint(X), uint(Y), uint(Z), uint(W)), fx, fy, fz, fw),
        bn_grad4(bn_hash_uint4(uint(X + 1), uint(Y), uint(Z), uint(W)), fx - 1.0, fy, fz, fw),
        bn_grad4(bn_hash_uint4(uint(X), uint(Y + 1), uint(Z), uint(W)), fx, fy - 1.0, fz, fw),
        bn_grad4(bn_hash_uint4(uint(X + 1), uint(Y + 1), uint(Z), uint(W)), fx - 1.0, fy - 1.0, fz, fw),
        bn_grad4(bn_hash_uint4(uint(X), uint(Y), uint(Z + 1), uint(W)), fx, fy, fz - 1.0, fw),
        bn_grad4(bn_hash_uint4(uint(X + 1), uint(Y), uint(Z + 1), uint(W)), fx - 1.0, fy, fz - 1.0, fw),
        bn_grad4(bn_hash_uint4(uint(X), uint(Y + 1), uint(Z + 1), uint(W)), fx, fy - 1.0, fz - 1.0, fw),
        bn_grad4(bn_hash_uint4(uint(X + 1), uint(Y + 1), uint(Z + 1), uint(W)), fx - 1.0, fy - 1.0, fz - 1.0, fw),
        u, v, t);
    float b = bn_tri_mix(
        bn_grad4(bn_hash_uint4(uint(X), uint(Y), uint(Z), uint(W + 1)), fx, fy, fz, fw - 1.0),
        bn_grad4(bn_hash_uint4(uint(X + 1), uint(Y), uint(Z), uint(W + 1)), fx - 1.0, fy, fz, fw - 1.0),
        bn_grad4(bn_hash_uint4(uint(X), uint(Y + 1), uint(Z), uint(W + 1)), fx, fy - 1.0, fz, fw - 1.0),
        bn_grad4(bn_hash_uint4(uint(X + 1), uint(Y + 1), uint(Z), uint(W + 1)), fx - 1.0, fy - 1.0, fz, fw - 1.0),
        bn_grad4(bn_hash_uint4(uint(X), uint(Y), uint(Z + 1), uint(W + 1)), fx, fy, fz - 1.0, fw - 1.0),
        bn_grad4(bn_hash_uint4(uint(X + 1), uint(Y), uint(Z + 1), uint(W + 1)), fx - 1.0, fy, fz - 1.0, fw - 1.0),
        bn_grad4(bn_hash_uint4(uint(X), uint(Y + 1), uint(Z + 1), uint(W + 1)), fx, fy - 1.0, fz - 1.0, fw - 1.0),
        bn_grad4(bn_hash_uint4(uint(X + 1), uint(Y + 1), uint(Z + 1), uint(W + 1)), fx - 1.0, fy - 1.0, fz - 1.0, fw - 1.0),
        u, v, t);
    return lerp(a, b, s);
}

// 符号付きノイズ（100000 ごとに繰り返し、Blender と同じ精度対策）
float bn_pc(float p) { return (abs(p) >= 1000000.0) ? 0.5 : 0.0; }
float bn_snoise_1d(float p)  { p = fmod(p, 100000.0) + bn_pc(p); return 0.2500 * bn_perlin_1d(p); }
float bn_snoise_2d(float2 p)
{
    float2 q = float2(fmod(p.x, 100000.0) + bn_pc(p.x), fmod(p.y, 100000.0) + bn_pc(p.y));
    return 0.6616 * bn_perlin_2d(q.x, q.y);
}
float bn_snoise_3d(float3 p)
{
    float3 q = float3(fmod(p.x, 100000.0) + bn_pc(p.x), fmod(p.y, 100000.0) + bn_pc(p.y), fmod(p.z, 100000.0) + bn_pc(p.z));
    return 0.9820 * bn_perlin_3d(q.x, q.y, q.z);
}
float bn_snoise_4d(float4 p)
{
    float4 q = float4(fmod(p.x, 100000.0) + bn_pc(p.x), fmod(p.y, 100000.0) + bn_pc(p.y),
                      fmod(p.z, 100000.0) + bn_pc(p.z), fmod(p.w, 100000.0) + bn_pc(p.w));
    return 0.8344 * bn_perlin_4d(q.x, q.y, q.z, q.w);
}

float  bn_random_f_offset(float seed)  { return 100.0 + bn_hash_f_f(seed) * 100.0; }
float2 bn_random_f2_offset(float seed)
{
    return float2(100.0 + bn_hash_f2_f(float2(seed, 0.0)) * 100.0,
                  100.0 + bn_hash_f2_f(float2(seed, 1.0)) * 100.0);
}
float3 bn_random_f3_offset(float seed)
{
    return float3(100.0 + bn_hash_f2_f(float2(seed, 0.0)) * 100.0,
                  100.0 + bn_hash_f2_f(float2(seed, 1.0)) * 100.0,
                  100.0 + bn_hash_f2_f(float2(seed, 2.0)) * 100.0);
}
float4 bn_random_f4_offset(float seed)
{
    return float4(100.0 + bn_hash_f2_f(float2(seed, 0.0)) * 100.0,
                  100.0 + bn_hash_f2_f(float2(seed, 1.0)) * 100.0,
                  100.0 + bn_hash_f2_f(float2(seed, 2.0)) * 100.0,
                  100.0 + bn_hash_f2_f(float2(seed, 3.0)) * 100.0);
}

// =============================================================================
//  色 (svm/color_util.h)
// =============================================================================
float3 bn_rgb_to_hsv(float3 rgb)
{
    float cmax = max(rgb.x, max(rgb.y, rgb.z));
    float cmin = min(rgb.x, min(rgb.y, rgb.z));
    float delta = cmax - cmin;
    float h = 0.0, s = 0.0, v = cmax;
    if (cmax != 0.0) s = delta / cmax;
    if (s != 0.0) {
        float3 c = (float3(cmax, cmax, cmax) - rgb) / delta;
        if (rgb.x == cmax) h = c.z - c.y;
        else if (rgb.y == cmax) h = 2.0 + c.x - c.z;
        else h = 4.0 + c.y - c.x;
        h /= 6.0;
        if (h < 0.0) h += 1.0;
    }
    return float3(h, s, v);
}
float3 bn_hsv_to_rgb(float3 hsv)
{
    float h = hsv.x, s = hsv.y, v = hsv.z;
    if (s == 0.0) return float3(v, v, v);
    if (h == 1.0) h = 0.0;
    h *= 6.0;
    float i = floor(h);
    float f = h - i;
    float p = v * (1.0 - s), q = v * (1.0 - (s * f)), t = v * (1.0 - (s * (1.0 - f)));
    if (i == 0.0) return float3(v, t, p);
    if (i == 1.0) return float3(q, v, p);
    if (i == 2.0) return float3(p, v, t);
    if (i == 3.0) return float3(p, q, v);
    if (i == 4.0) return float3(t, p, v);
    return float3(v, p, q);
}
float3 bn_rgb_to_hsl(float3 rgb)
{
    float cmax = max(rgb.x, max(rgb.y, rgb.z));
    float cmin = min(rgb.x, min(rgb.y, rgb.z));
    float h = 0.0, s = 0.0, l = min(1.0, (cmax + cmin) / 2.0);
    if (cmax != cmin) {
        float d = cmax - cmin;
        s = (l > 0.5) ? d / (2.0 - cmax - cmin) : d / (cmax + cmin);
        if (cmax == rgb.x) h = (rgb.y - rgb.z) / d + (rgb.y < rgb.z ? 6.0 : 0.0);
        else if (cmax == rgb.y) h = (rgb.z - rgb.x) / d + 2.0;
        else h = (rgb.x - rgb.y) / d + 4.0;
        h /= 6.0;
    }
    return float3(h, s, l);
}
float bn_hue2rgb(float p, float q, float t)
{
    if (t < 0.0) t += 1.0;
    if (t > 1.0) t -= 1.0;
    if (t < 1.0 / 6.0) return p + (q - p) * 6.0 * t;
    if (t < 1.0 / 2.0) return q;
    if (t < 2.0 / 3.0) return p + (q - p) * (2.0 / 3.0 - t) * 6.0;
    return p;
}
float3 bn_hsl_to_rgb(float3 hsl)
{
    float h = hsl.x, s = hsl.y, l = hsl.z;
    if (s == 0.0) return float3(l, l, l);
    float q = (l < 0.5) ? l * (1.0 + s) : l + s - l * s;
    float p = 2.0 * l - q;
    return float3(bn_hue2rgb(p, q, h + 1.0 / 3.0), bn_hue2rgb(p, q, h), bn_hue2rgb(p, q, h - 1.0 / 3.0));
}

// Mix (Color) の 19 種のブレンド (svm_mix)
#define BN_MIX_BLEND 0
#define BN_MIX_ADD 1
#define BN_MIX_MUL 2
#define BN_MIX_SUB 3
#define BN_MIX_SCREEN 4
#define BN_MIX_DIV 5
#define BN_MIX_DIFF 6
#define BN_MIX_DARK 7
#define BN_MIX_LIGHT 8
#define BN_MIX_OVERLAY 9
#define BN_MIX_DODGE 10
#define BN_MIX_BURN 11
#define BN_MIX_HUE 12
#define BN_MIX_SAT 13
#define BN_MIX_VAL 14
#define BN_MIX_COLOR 15
#define BN_MIX_SOFT 16
#define BN_MIX_LINEAR 17
#define BN_MIX_EXCLUSION 18

float3 bn_mix_color(int type, float t, float3 c1, float3 c2)
{
    float tm = 1.0 - t;
    float3 o = c1;
    if (type == BN_MIX_BLEND) return lerp(c1, c2, t);
    if (type == BN_MIX_ADD) return c1 + t * c2;
    if (type == BN_MIX_MUL) return lerp(c1, c1 * c2, t);
    if (type == BN_MIX_SUB) return c1 - t * c2;
    if (type == BN_MIX_SCREEN) return 1.0 - (tm + t * (1.0 - c2)) * (1.0 - c1);
    if (type == BN_MIX_DIV) {
        o.x = (c2.x != 0.0) ? tm * c1.x + t * c1.x / c2.x : c1.x;
        o.y = (c2.y != 0.0) ? tm * c1.y + t * c1.y / c2.y : c1.y;
        o.z = (c2.z != 0.0) ? tm * c1.z + t * c1.z / c2.z : c1.z;
        return o;
    }
    if (type == BN_MIX_DIFF) return lerp(c1, abs(c1 - c2), t);
    if (type == BN_MIX_EXCLUSION) return max(lerp(c1, c1 + c2 - 2.0 * c1 * c2, t), 0.0);
    if (type == BN_MIX_DARK) return lerp(c1, min(c1, c2), t);
    if (type == BN_MIX_LIGHT) return lerp(c1, max(c1, c2), t);
    if (type == BN_MIX_OVERLAY) {
        [unroll] for (int i = 0; i < 3; i++)
            o[i] = (c1[i] < 0.5) ? c1[i] * (tm + 2.0 * t * c2[i]) : 1.0 - (tm + 2.0 * t * (1.0 - c2[i])) * (1.0 - c1[i]);
        return o;
    }
    if (type == BN_MIX_DODGE) {
        [unroll] for (int i = 0; i < 3; i++) {
            if (o[i] != 0.0) {
                float tmp = 1.0 - t * c2[i];
                if (tmp <= 0.0) o[i] = 1.0;
                else { tmp = o[i] / tmp; o[i] = (tmp > 1.0) ? 1.0 : tmp; }
            }
        }
        return o;
    }
    if (type == BN_MIX_BURN) {
        [unroll] for (int i = 0; i < 3; i++) {
            float tmp = tm + t * c2[i];
            if (tmp <= 0.0) o[i] = 0.0;
            else { tmp = 1.0 - (1.0 - o[i]) / tmp; o[i] = (tmp < 0.0) ? 0.0 : ((tmp > 1.0) ? 1.0 : tmp); }
        }
        return o;
    }
    if (type == BN_MIX_HUE) {
        float3 hsv2 = bn_rgb_to_hsv(c2);
        if (hsv2.y != 0.0) { float3 hsv = bn_rgb_to_hsv(o); hsv.x = hsv2.x; o = lerp(o, bn_hsv_to_rgb(hsv), t); }
        return o;
    }
    if (type == BN_MIX_SAT) {
        float3 hsv = bn_rgb_to_hsv(o);
        if (hsv.y != 0.0) { float3 hsv2 = bn_rgb_to_hsv(c2); hsv.y = tm * hsv.y + t * hsv2.y; o = bn_hsv_to_rgb(hsv); }
        return o;
    }
    if (type == BN_MIX_VAL) {
        float3 hsv = bn_rgb_to_hsv(c1); float3 hsv2 = bn_rgb_to_hsv(c2);
        hsv.z = tm * hsv.z + t * hsv2.z;
        return bn_hsv_to_rgb(hsv);
    }
    if (type == BN_MIX_COLOR) {
        float3 hsv2 = bn_rgb_to_hsv(c2);
        if (hsv2.y != 0.0) { float3 hsv = bn_rgb_to_hsv(o); hsv.x = hsv2.x; hsv.y = hsv2.y; o = lerp(o, bn_hsv_to_rgb(hsv), t); }
        return o;
    }
    if (type == BN_MIX_SOFT) {
        float3 scr = 1.0 - (1.0 - c2) * (1.0 - c1);
        return tm * c1 + t * ((1.0 - c1) * c2 * c1 + c1 * scr);
    }
    if (type == BN_MIX_LINEAR) return c1 + t * (2.0 * c2 - 1.0);
    return o;
}

// Hue/Saturation/Value (svm_node_hsv)
float3 bn_hsv_node(float3 color, float hue, float sat, float val, float fac)
{
    float3 hsv = bn_rgb_to_hsv(color);
    hsv.x = bn_fract(hsv.x + hue + 0.5);
    hsv.y = saturate(hsv.y * sat);
    hsv.z *= val;
    float3 o = bn_hsv_to_rgb(hsv);
    o = fac * o + (1.0 - fac) * color;
    return max(o, 0.0);
}
float3 bn_bright_contrast(float3 c, float bright, float contrast)
{
    float a = 1.0 + contrast;
    float b = bright - contrast * 0.5;
    return max(a * c + b, 0.0);
}
float3 bn_gamma(float3 c, float g)
{
    return float3(c.x > 0.0 ? pow(c.x, g) : c.x, c.y > 0.0 ? pow(c.y, g) : c.y, c.z > 0.0 ? pow(c.z, g) : c.z);
}
float3 bn_invert(float3 c, float fac) { return lerp(c, 1.0 - c, fac); }

// Blackbody (Blender 5.1 の Cycles 出力から区間ごとの係数を復元。形は Cycles と同じ a/t + b*t + c と 3 次式)
float3 bn_blackbody(float t)
{
    if (t >= 12000.0) return float3(0.826424658, 0.994484186, 1.56593144);
    if (t < 800.0) return float3(5.41415453, 0, 0);
    int i = (t >= 6365.0) ? 6 : (t >= 3315.0) ? 5 : (t >= 1902.0) ? 4 : (t >= 1449.0) ? 3 : (t >= 1167.0) ? 2 : (t >= 965.0) ? 1 : 0;
    const float3 r[7] = {float3(1619.44535, -0.00205043847, 5.03076351), float3(2488.85083, -0.00111348557, 3.22672683), float3(3341.95313, -0.000486635613, 1.76516456), float3(4095.25956, -0.000127470086, 0.725857017), float3(4671.02155, 2.91298918e-05, 0.126724499), float3(4595.82756, 2.87541927e-05, 0.150365944), float3(3787.78039, 9.36054364e-06, 0.399137035) };
    const float3 g[7] = {float3(-755.97655, 0.00031672294, 0.478294312), float3(-755.97655, 0.00031672294, 0.478294312), float3(-1023.61573, 0.000120220925, 0.936639714), float3(-1265.68396, 4.87317858e-06, 1.27051552), float3(-1425.26036, -4.01141846e-05, 1.43969425), float3(-1175.51955, -2.16373121e-05, 1.30404924), float3(-500.786461, -4.5982228e-06, 1.09096163) };
    const float4 b[7] = {float4(0, 0, 0, 0), float4(0, 0, 0, 0), float4(0, 0, 0, 0), float4(0, 0, 0, 0), float4(-1.9702851e-11, 1.75317296e-07, -0.000250482818, -0.0222726604), float4(-1.61952631e-13, -1.6417756e-08, 0.000386123982, -0.737900713), float4(6.72488136e-13, -2.73013027e-08, 0.000423996182, -0.752154198) };
    float ti = 1.0 / t;
    float3 c = float3(r[i].x * ti + r[i].y * t + r[i].z, g[i].x * ti + g[i].y * t + g[i].z, ((b[i].x * t + b[i].y) * t + b[i].z) * t + b[i].w);
    return max(c, 0.0);
}

// カラーランプ: イーズ、B スプライン / カーディナルの重み (key_curve_position_weights)
float bn_ease(float x) { return x * x * (3.0 - 2.0 * x); }
float4 bn_ramp_weights(float t, int cardinal)
{
    float t2 = t * t, t3 = t2 * t;
    if (cardinal != 0) {
        const float fc = 0.71;
        return float4(-fc * t3 + 2.0 * fc * t2 - fc * t,
                      (2.0 - fc) * t3 + (fc - 3.0) * t2 + 1.0,
                      (fc - 2.0) * t3 + (3.0 - 2.0 * fc) * t2 + fc * t,
                      fc * t3 - fc * t2);
    }
    return float4(-t3 / 6.0 + 0.5 * t2 - 0.5 * t + 1.0 / 6.0,
                  0.5 * t3 - t2 + 2.0 / 3.0,
                  -0.5 * t3 + 0.5 * t2 + 0.5 * t + 1.0 / 6.0,
                  t3 / 6.0);
}

// =============================================================================
//  Math ノード (svm/math_util.h)
// =============================================================================
float bn_math(int op, float a, float b, float c)
{
    switch (op) {
        case 0:  return a + b;                              // ADD
        case 1:  return a - b;                              // SUBTRACT
        case 2:  return a * b;                              // MULTIPLY
        case 3:  return bn_safe_divide(a, b);               // DIVIDE
        case 4:  return a * b + c;                          // MULTIPLY_ADD
        case 5:  return bn_safe_pow(a, b);                  // POWER
        case 6:  return bn_safe_log(a, b);                  // LOGARITHM
        case 7:  return bn_safe_sqrt(a);                    // SQRT
        case 8:  return bn_inv_sqrt(a);                     // INVERSE_SQRT
        case 9:  return abs(a);                             // ABSOLUTE
        case 10: return exp(a);                             // EXPONENT
        case 11: return min(a, b);                          // MINIMUM
        case 12: return max(a, b);                          // MAXIMUM
        case 13: return (a < b) ? 1.0 : 0.0;                // LESS_THAN
        case 14: return (a > b) ? 1.0 : 0.0;                // GREATER_THAN
        case 15: return bn_sign(a);                         // SIGN
        case 16: return ((a == b) || (abs(a - b) <= max(c, BN_FLT_EPSILON))) ? 1.0 : 0.0; // COMPARE
        case 17: return bn_smoothmin(a, b, c);              // SMOOTH_MIN
        case 18: return -bn_smoothmin(-a, -b, c);           // SMOOTH_MAX
        case 19: return floor(a + 0.5);                     // ROUND
        case 20: return floor(a);                           // FLOOR
        case 21: return ceil(a);                            // CEIL
        case 22: return (a >= 0.0) ? floor(a) : ceil(a);    // TRUNC
        case 23: return a - floor(a);                       // FRACT
        case 24: return bn_safe_modulo(a, b);               // MODULO
        case 25: return bn_safe_floored_modulo(a, b);       // FLOORED_MODULO
        case 26: return bn_wrap(a, b, c);                   // WRAP
        case 27: return (b != 0.0) ? bn_snap(a, b) : 0.0;  // SNAP
        case 28: return bn_pingpong(a, b);                  // PINGPONG
        case 29: return sin(a);                             // SINE
        case 30: return cos(a);                             // COSINE
        case 31: return tan(a);                             // TANGENT
        case 32: return bn_safe_asin(a);                    // ARCSINE
        case 33: return bn_safe_acos(a);                    // ARCCOSINE
        case 34: return atan(a);                            // ARCTANGENT
        case 35: return atan2(a, b);                        // ARCTAN2
        case 36: return sinh(a);                            // SINH
        case 37: return cosh(a);                            // COSH
        case 38: return tanh(a);                            // TANH
        case 39: return a * (BN_PI / 180.0);                // RADIANS
        case 40: return a * (180.0 / BN_PI);                // DEGREES
    }
    return 0.0;
}

// Vector Math。value を返す演算は out value に入る
float3 bn_vmath(int op, float3 a, float3 b, float3 c, float s, out float value)
{
    value = 0.0;
    switch (op) {
        case 0:  return a + b;                                          // ADD
        case 1:  return a - b;                                          // SUBTRACT
        case 2:  return a * b;                                          // MULTIPLY
        case 3:  return bn_safe_divide3(a, b);                          // DIVIDE
        case 4:  return a * b + c;                                      // MULTIPLY_ADD
        case 5:  return cross(a, b);                                    // CROSS_PRODUCT
        case 6: { float l = dot(b, b); return (l != 0.0) ? (dot(a, b) / l) * b : float3(0, 0, 0); } // PROJECT
        case 7: { float3 n = bn_safe_normalize(b); return a - 2.0 * dot(n, a) * n; }               // REFLECT
        case 8: {                                                                                  // REFRACT
            float3 n = bn_safe_normalize(b); float eta = s;
            float d = dot(n, a); float k = 1.0 - eta * eta * (1.0 - d * d);
            return (k < 0.0) ? float3(0, 0, 0) : eta * a - (eta * d + sqrt(k)) * n;
        }
        case 9:  return (dot(c, b) < 0.0) ? a : -a;                     // FACEFORWARD
        case 10: value = dot(a, b); return float3(0, 0, 0);              // DOT_PRODUCT
        case 11: value = distance(a, b); return float3(0, 0, 0);         // DISTANCE
        case 12: value = length(a); return float3(0, 0, 0);              // LENGTH
        case 13: return a * s;                                          // SCALE
        case 14: return bn_safe_normalize(a);                           // NORMALIZE
        case 15: return float3((b.x != 0.0) ? bn_snap(a.x, b.x) : 0.0, (b.y != 0.0) ? bn_snap(a.y, b.y) : 0.0, (b.z != 0.0) ? bn_snap(a.z, b.z) : 0.0); // SNAP
        case 16: return floor(a);                                       // FLOOR
        case 17: return ceil(a);                                        // CEIL
        case 18: return float3(bn_safe_modulo(a.x, b.x), bn_safe_modulo(a.y, b.y), bn_safe_modulo(a.z, b.z)); // MODULO
        case 19: return a - floor(a);                                   // FRACTION
        case 20: return abs(a);                                         // ABSOLUTE
        case 21: return min(a, b);                                      // MINIMUM
        case 22: return max(a, b);                                      // MAXIMUM
        case 23: return float3(bn_wrap(a.x, b.x, c.x), bn_wrap(a.y, b.y, c.y), bn_wrap(a.z, b.z, c.z)); // WRAP
        case 24: return sin(a);                                         // SINE
        case 25: return cos(a);                                         // COSINE
        case 26: return tan(a);                                         // TANGENT
        case 27: return float3(bn_safe_pow(a.x, b.x), bn_safe_pow(a.y, b.y), bn_safe_pow(a.z, b.z)); // POWER
        case 28: return float3(bn_sign(a.x), bn_sign(a.y), bn_sign(a.z)); // SIGN
        case 29: return sign(a) * floor(abs(a) + 0.5);                  // ROUND (roundf)
    }
    return float3(0, 0, 0);
}

// Map Range (Float / Vector)
float bn_map_range(int interp, float v, float fmin, float fmax, float tmin, float tmax, float steps, bool clampRes)
{
    if (fmax == fmin) return 0.0;
    float factor = v;
    if (interp == 0) factor = (v - fmin) / (fmax - fmin);                                  // LINEAR
    else if (interp == 1) {                                                                // STEPPED
        factor = (v - fmin) / (fmax - fmin);
        factor = (steps > 0.0) ? floor(factor * (steps + 1.0)) / steps : 0.0;
    }
    else if (interp == 2) factor = (fmin > fmax) ? 1.0 - bn_smoothstep(fmax, fmin, v) : bn_smoothstep(fmin, fmax, v);      // SMOOTHSTEP
    else factor = (fmin > fmax) ? 1.0 - bn_smootherstep(fmax, fmin, v) : bn_smootherstep(fmin, fmax, v);                  // SMOOTHERSTEP
    float r = tmin + factor * (tmax - tmin);
    if (clampRes && interp <= 1) r = (tmin > tmax) ? clamp(r, tmax, tmin) : clamp(r, tmin, tmax);
    return r;
}
float3 bn_map_range3(int interp, float3 v, float3 fmin, float3 fmax, float3 tmin, float3 tmax, float3 steps, bool clampRes)
{
    return float3(bn_map_range(interp, v.x, fmin.x, fmax.x, tmin.x, tmax.x, steps.x, clampRes),
                  bn_map_range(interp, v.y, fmin.y, fmax.y, tmin.y, tmax.y, steps.y, clampRes),
                  bn_map_range(interp, v.z, fmin.z, fmax.z, tmin.z, tmax.z, steps.z, clampRes));
}
float bn_clamp_node(int type, float v, float mn, float mx)
{
    if (type == 1 && mn > mx) return clamp(v, mx, mn);   // RANGE
    return clamp(v, mn, mx);                             // MINMAX
}

// =============================================================================
//  Mapping / Vector Rotate / Normal / Fresnel / Layer Weight
// =============================================================================
float3x3 bn_euler_to_mat(float3 e)
{
    float cx = cos(e.x), cy = cos(e.y), cz = cos(e.z);
    float sx = sin(e.x), sy = sin(e.y), sz = sin(e.z);
    return float3x3(cy * cz, sy * sx * cz - cx * sz, sy * cx * cz + sx * sz,
                    cy * sz, sy * sx * sz + cx * cz, sy * cx * sz - sx * cz,
                    -sy,     cy * sx,                cy * cx);
}
// type: 0 POINT, 1 TEXTURE, 2 VECTOR, 3 NORMAL
float3 bn_mapping(int type, float3 v, float3 loc, float3 rot, float3 scl)
{
    float3x3 R = bn_euler_to_mat(rot);
    if (type == 0) return mul(R, v * scl) + loc;
    if (type == 1) return bn_safe_divide3(mul(transpose(R), v - loc), scl);
    if (type == 2) return mul(R, v * scl);
    return bn_safe_normalize(mul(R, bn_safe_divide3(v, scl)));
}
float3 bn_rotate_axis(float3 p, float3 axis, float angle)
{
    float3 a = bn_safe_normalize(axis);
    float s = sin(angle), c = cos(angle), t = 1.0 - c;
    float3x3 R = float3x3(t * a.x * a.x + c,       t * a.x * a.y - s * a.z, t * a.x * a.z + s * a.y,
                          t * a.x * a.y + s * a.z, t * a.y * a.y + c,       t * a.y * a.z - s * a.x,
                          t * a.x * a.z - s * a.y, t * a.y * a.z + s * a.x, t * a.z * a.z + c);
    return mul(R, p);
}
// type: 0 AXIS_ANGLE, 1 X, 2 Y, 3 Z, 4 EULER_XYZ
float3 bn_vector_rotate(int type, float3 v, float3 center, float3 axis, float angle, float3 rot, bool invert)
{
    float3 p = v - center;
    if (type == 4) {
        float3x3 R = bn_euler_to_mat(rot);
        return (invert ? mul(transpose(R), p) : mul(R, p)) + center;
    }
    float3 ax = (type == 1) ? float3(1, 0, 0) : (type == 2) ? float3(0, 1, 0) : (type == 3) ? float3(0, 0, 1) : axis;
    if (type == 0 && dot(ax, ax) == 0.0) return v;
    return bn_rotate_axis(p, ax, invert ? -angle : angle) + center;
}

float bn_fresnel_dielectric_cos(float cosi, float eta)
{
    float c = abs(cosi);
    float g = eta * eta - 1.0 + c * c;
    if (g > 0.0) {
        g = sqrt(g);
        float A = (g - c) / (g + c);
        float B = (c * (g + c) - 1.0) / (c * (g - c) + 1.0);
        return 0.5 * A * A * (1.0 + B * B);
    }
    return 1.0;
}
float bn_fresnel_node(float ior, float3 I, float3 N, bool backfacing)
{
    float eta = max(ior, 1e-5);
    eta = backfacing ? 1.0 / eta : eta;
    return bn_fresnel_dielectric_cos(dot(I, N), eta);
}
void bn_layer_weight(float blend, float3 I, float3 N, bool backfacing, out float fresnel, out float facing)
{
    float eta = max(1.0 - blend, 1e-5);
    eta = backfacing ? eta : 1.0 / eta;
    fresnel = bn_fresnel_dielectric_cos(dot(I, N), eta);
    float f = abs(dot(I, N));
    if (blend != 0.5) {
        float b = clamp(blend, 0.0, 1.0 - 1e-5);
        b = (b < 0.5) ? 2.0 * b : 0.5 / (1.0 - b);
        f = pow(f, b);
    }
    facing = 1.0 - f;
}

// =============================================================================
//  テクスチャ: Gradient / Checker / White Noise / Wave / Magic / Brick
// =============================================================================
// type: 0 LINEAR, 1 QUADRATIC, 2 EASING, 3 DIAGONAL, 4 SPHERICAL, 5 QUADRATIC_SPHERE, 6 RADIAL
float bn_gradient(int type, float3 p)
{
    float x = p.x, y = p.y, z = p.z;
    if (type == 0) return x;
    if (type == 1) { float r = max(x, 0.0); return r * r; }
    if (type == 2) { float r = min(max(x, 0.0), 1.0); float t = r * r; return (3.0 * t - 2.0 * t * r); }
    if (type == 3) return (x + y) * 0.5;
    if (type == 6) return atan2(y, x) / BN_TAU + 0.5;
    float r = max(0.999999 - sqrt(x * x + y * y + z * z), 0.0);
    if (type == 5) return r * r;
    return r;
}
float bn_checker(float3 p)
{
    p = (p + 0.000001) * 0.999999;
    int xi = abs((int)floor(p.x)), yi = abs((int)floor(p.y)), zi = abs((int)floor(p.z));
    return ((((xi & 1) == (yi & 1)) == ((zi & 1) != 0))) ? 1.0 : 0.0;
}
// Magic texture (svm_magic)
float3 bn_magic(float3 p, float scale, float distortion, int depth)
{
    p *= scale;
    float x = sin((p.x + p.y + p.z) * 5.0);
    float y = cos((-p.x + p.y - p.z) * 5.0);
    float z = -cos((-p.x - p.y + p.z) * 5.0);
    if (depth > 0) {
        x *= distortion; y *= distortion; z *= distortion;
        y = -cos(x - y + z); y *= distortion;
        if (depth > 1) {
            x = cos(x - y - z); x *= distortion;
            if (depth > 2) {
                z = sin(-x - y - z); z *= distortion;
                if (depth > 3) {
                    x = -cos(-x + y - z); x *= distortion;
                    if (depth > 4) {
                        y = -sin(-x + y + z); y *= distortion;
                        if (depth > 5) {
                            y = -cos(-x + y + z); y *= distortion;
                            if (depth > 6) {
                                x = cos(x + y + z); x *= distortion;
                                if (depth > 7) {
                                    z = sin(x + y - z); z *= distortion;
                                    if (depth > 8) {
                                        x = -cos(-x - y + z); x *= distortion;
                                        if (depth > 9) { y = -sin(x - y + z); y *= distortion; }
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
    }
    if (distortion != 0.0) { distortion *= 2.0; x /= distortion; y /= distortion; z /= distortion; }
    return float3(0.5 - x, 0.5 - y, 0.5 - z);
}

#endif // BN_CORE_INCLUDED
