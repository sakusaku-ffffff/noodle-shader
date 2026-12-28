// Noodle Shader — RGB カーブ / ベクトルカーブ / フロートカーブ（Blender の CurveMapping と同じ計算でテーブルを作る）
using System;
using System.Collections.Generic;
using System.Linq;

namespace NoodleShader.NodeEditor
{
    public static class BNCurves
    {
        public const int TableSize = 256;   // Cycles の RAMP_TABLE_SIZE
        const int Resol = 32;               // CM_RESOL
        const int CmTable = 256;            // CM_TABLE

        /// カーブの本数と範囲（RGB: C,R,G,B / ベクトル: X,Y,Z / フロート: 1 本）
        public static int CurveCount(string type) => type == "ShaderNodeRGBCurve" ? 4 : type == "ShaderNodeVectorCurve" ? 3 : 1;
        public static float RangeMin(string type) => type == "ShaderNodeVectorCurve" ? -1f : 0f;
        public static float RangeMax(string type) => 1f;
        public static string[] CurveNames(string type) =>
            type == "ShaderNodeRGBCurve" ? new[] { "C", "R", "G", "B" } : type == "ShaderNodeVectorCurve" ? new[] { "X", "Y", "Z" } : new[] { "" };

        /// 既定のカーブ（左下 → 右上の直線）
        public static void Ensure(BNNodeData n)
        {
            if (n.curves == null) n.curves = new List<BNCurve>();
            int cnt = CurveCount(n.type);
            float lo = RangeMin(n.type), hi = RangeMax(n.type);
            while (n.curves.Count < cnt) n.curves.Add(DefaultCurve(lo, hi));
            foreach (var c in n.curves) if (c.points.Count < 2) { c.points.Clear(); c.points.AddRange(DefaultCurve(lo, hi).points); }
        }

        public static BNCurve DefaultCurve(float lo, float hi) => new BNCurve
        {
            points = new List<BNCurvePoint> { new BNCurvePoint { x = lo, y = lo }, new BNCurvePoint { x = hi, y = hi } }
        };

        // ---- CurveMap の評価（BKE colortools.cc と同じ） ---------------------------------
        public class Evaluated
        {
            public float mintable, maxtable;
            public float[] tx = new float[CmTable + 1], ty = new float[CmTable + 1];
            public float extInX, extInY, extOutX, extOutY;
            public bool extrapolate;
            public List<float[]> allpoints = new List<float[]>();   // 描画用
        }

        struct Bez { public float[] h1, p, h2; public int t1, t2; }
        const int HD_AUTO = 1, HD_VECT = 2, HD_AUTO_ANIM = 4;

        static float Len(float x, float y) => (float)Math.Sqrt(x * x + y * y);

        static void CalcHandle(ref Bez b, Bez? prev, Bez? next)
        {
            float[] p2 = b.p;
            float[] p1, p3;
            if (prev == null) { p3 = next.Value.p; p1 = new[] { 2f * p2[0] - p3[0], 2f * p2[1] - p3[1] }; }
            else p1 = prev.Value.p;
            if (next == null) { p1 = prev.Value.p; p3 = new[] { 2f * p2[0] - p1[0], 2f * p2[1] - p1[1] }; }
            else p3 = next.Value.p;
            float dax = p2[0] - p1[0], day = p2[1] - p1[1];
            float dbx = p3[0] - p2[0], dby = p3[1] - p2[1];
            float la = Len(dax, day), lb = Len(dbx, dby);
            if (la == 0f) la = 1f;
            if (lb == 0f) lb = 1f;
            bool auto1 = b.t1 == HD_AUTO || b.t1 == HD_AUTO_ANIM, auto2 = b.t2 == HD_AUTO || b.t2 == HD_AUTO_ANIM;
            if (auto1 || auto2)
            {
                float tx = dbx / lb + dax / la, ty = dby / lb + day / la;
                float len = Len(tx, ty) * 2.5614f;
                if (len != 0f)
                {
                    if (auto1)
                    {
                        la /= len;
                        b.h1[0] = p2[0] - tx * la; b.h1[1] = p2[1] - ty * la;
                        if (b.t1 == HD_AUTO_ANIM && next != null && prev != null)
                        {
                            float yd1 = prev.Value.p[1] - b.p[1], yd2 = next.Value.p[1] - b.p[1];
                            if ((yd1 <= 0f && yd2 <= 0f) || (yd1 >= 0f && yd2 >= 0f)) b.h1[1] = b.p[1];
                            else if (yd1 <= 0f) { if (prev.Value.p[1] > b.h1[1]) b.h1[1] = prev.Value.p[1]; }
                            else { if (prev.Value.p[1] < b.h1[1]) b.h1[1] = prev.Value.p[1]; }
                        }
                    }
                    if (auto2)
                    {
                        lb /= len;
                        b.h2[0] = p2[0] + tx * lb; b.h2[1] = p2[1] + ty * lb;
                        if (b.t2 == HD_AUTO_ANIM && next != null && prev != null)
                        {
                            float yd1 = prev.Value.p[1] - b.p[1], yd2 = next.Value.p[1] - b.p[1];
                            if ((yd1 <= 0f && yd2 <= 0f) || (yd1 >= 0f && yd2 >= 0f)) b.h2[1] = b.p[1];
                            else if (yd1 <= 0f) { if (next.Value.p[1] < b.h2[1]) b.h2[1] = next.Value.p[1]; }
                            else { if (next.Value.p[1] > b.h2[1]) b.h2[1] = next.Value.p[1]; }
                        }
                    }
                }
            }
            if (b.t1 == HD_VECT) { b.h1[0] = p2[0] - dax / 3f; b.h1[1] = p2[1] - day / 3f; }
            if (b.t2 == HD_VECT) { b.h2[0] = p2[0] + dbx / 3f; b.h2[1] = p2[1] + dby / 3f; }
        }

        static void CorrectBezpart(float[] v1, float[] v2, float[] v3, float[] v4)
        {
            float h1x = v1[0] - v2[0], h1y = v1[1] - v2[1];
            float h2x = v4[0] - v3[0], h2y = v4[1] - v3[1];
            float len = v4[0] - v1[0], len1 = Math.Abs(h1x), len2 = Math.Abs(h2x);
            if (len1 + len2 == 0f) return;
            if (len1 + len2 > len)
            {
                float fac = len / (len1 + len2);
                v2[0] = v1[0] - fac * h1x; v2[1] = v1[1] - fac * h1y;
                v3[0] = v4[0] - fac * h2x; v3[1] = v4[1] - fac * h2y;
            }
        }

        static void ForwardDiff(float q0, float q1, float q2, float q3, float[] outp, int offset, int it)
        {
            float f = it;
            float rt0 = q0, rt1 = 3f * (q1 - q0) / f;
            f *= f;
            float rt2 = 3f * (q0 - 2f * q1 + q2) / f;
            f *= it;
            float rt3 = (q3 - q0 + 3f * (q1 - q2)) / f;
            q0 = rt0; q1 = rt1 + rt2 + rt3; q2 = 2f * rt2 + 6f * rt3; q3 = 6f * rt3;
            for (int a = 0; a <= it; a++)
            {
                outp[offset + a] = q0;
                q0 += q1; q1 += q2; q2 += q3;
            }
        }

        static float CalcExtend(Evaluated e, float x, float fx, float fy, float lx, float ly)
        {
            if (x <= fx)
            {
                if (!e.extrapolate) return fy;
                if (e.extInX == 0f) return fy + e.extInY * 10000f;
                return fy + e.extInY * (x - fx) / e.extInX;
            }
            if (x >= lx)
            {
                if (!e.extrapolate) return ly;
                if (e.extOutX == 0f) return ly - e.extOutY * 10000f;
                return ly + e.extOutY * (x - lx) / e.extOutX;
            }
            return 0f;
        }

        /// curvemap_make_table
        public static Evaluated Make(BNCurve c, float clipMin, float clipMax, bool extrapolate)
        {
            var e = new Evaluated { extrapolate = extrapolate, mintable = clipMin, maxtable = clipMax };
            var pts = c.points.OrderBy(p => p.x).ToList();
            if (pts.Count < 2) pts = DefaultCurve(clipMin, clipMax).points;
            int n = pts.Count;
            var bz = new Bez[n];
            for (int a = 0; a < n; a++)
            {
                e.mintable = Math.Min(e.mintable, pts[a].x);
                e.maxtable = Math.Max(e.maxtable, pts[a].x);
                int t = pts[a].handle == 2 ? HD_VECT : pts[a].handle == 1 ? HD_AUTO_ANIM : HD_AUTO;
                bz[a] = new Bez { p = new[] { pts[a].x, pts[a].y }, h1 = new[] { pts[a].x, pts[a].y }, h2 = new[] { pts[a].x, pts[a].y }, t1 = t, t2 = t };
            }
            for (int a = 0; a < n; a++)
                CalcHandle(ref bz[a], a > 0 ? bz[a - 1] : (Bez?)null, a < n - 1 ? bz[a + 1] : (Bez?)null);
            // 最初と最後のハンドルは、隣の点の中心ではなく近い方のハンドルへ向ける
            if (n > 2)
            {
                if (bz[0].t2 == HD_AUTO)
                {
                    float hlen = Len(bz[0].h2[0] - bz[0].p[0], bz[0].h2[1] - bz[0].p[1]);
                    float vx = bz[1].h1[0], vy = bz[1].h1[1];
                    if (vx < bz[0].p[0]) vx = bz[0].p[0];
                    vx -= bz[0].p[0]; vy -= bz[0].p[1];
                    float nlen = Len(vx, vy);
                    if (nlen > 1.192092896e-07f)
                    {
                        vx *= hlen / nlen; vy *= hlen / nlen;
                        bz[0].h2[0] = vx + bz[0].p[0]; bz[0].h2[1] = vy + bz[0].p[1];
                        bz[0].h1[0] = bz[0].p[0] - vx; bz[0].h1[1] = bz[0].p[1] - vy;
                    }
                }
                int l = n - 1;
                if (bz[l].t2 == HD_AUTO)
                {
                    float hlen = Len(bz[l].h1[0] - bz[l].p[0], bz[l].h1[1] - bz[l].p[1]);
                    float vx = bz[l - 1].h2[0], vy = bz[l - 1].h2[1];
                    if (vx > bz[l].p[0]) vx = bz[l].p[0];
                    vx -= bz[l].p[0]; vy -= bz[l].p[1];
                    float nlen = Len(vx, vy);
                    if (nlen > 1.192092896e-07f)
                    {
                        vx *= hlen / nlen; vy *= hlen / nlen;
                        bz[l].h1[0] = vx + bz[l].p[0]; bz[l].h1[1] = vy + bz[l].p[1];
                        bz[l].h2[0] = bz[l].p[0] - vx; bz[l].h2[1] = bz[l].p[1] - vy;
                    }
                }
            }
            // ベジェ曲線を折れ線にする
            int total = (Resol - 1) * (n - 1) + 1;
            var xs = new float[total + Resol];
            var ys = new float[total + Resol];
            for (int a = 0; a < n - 1; a++)
            {
                CorrectBezpart(bz[a].p, bz[a].h2, bz[a + 1].h1, bz[a + 1].p);
                ForwardDiff(bz[a].p[0], bz[a].h2[0], bz[a + 1].h1[0], bz[a + 1].p[0], xs, a * (Resol - 1), Resol - 1);
                ForwardDiff(bz[a].p[1], bz[a].h2[1], bz[a + 1].h1[1], bz[a + 1].p[1], ys, a * (Resol - 1), Resol - 1);
            }
            // 外挿用（単位長さ）
            e.extInX = bz[0].h1[0] - bz[0].p[0]; e.extInY = bz[0].h1[1] - bz[0].p[1];
            float li = Len(e.extInX, e.extInY);
            if (li > 0f) { e.extInX /= li; e.extInY /= li; } else { e.extInX = 1f; e.extInY = 0f; }
            e.extOutX = bz[n - 1].p[0] - bz[n - 1].h2[0]; e.extOutY = bz[n - 1].p[1] - bz[n - 1].h2[1];
            float lo = Len(e.extOutX, e.extOutY);
            if (lo > 0f) { e.extOutX /= lo; e.extOutY /= lo; } else { e.extOutX = 1f; e.extOutY = 0f; }
            for (int i = 0; i < total; i++) e.allpoints.Add(new[] { xs[i], ys[i] });

            // x を等間隔にしたテーブル
            float range = CmTable / (e.maxtable - e.mintable);
            int pi = 0, last = total - 1;
            for (int a = 0; a <= CmTable; a++)
            {
                float cx = e.mintable + a / range;
                while (pi != last && cx >= xs[pi]) pi++;
                e.tx[a] = cx;
                if (pi == 0 || (pi == last && cx >= xs[pi]))
                    e.ty[a] = CalcExtend(e, cx, xs[0], ys[0], xs[last], ys[last]);
                else
                {
                    float fac1 = xs[pi] - xs[pi - 1], fac2 = xs[pi] - cx;
                    fac1 = fac1 > 1.192092896e-07f ? fac2 / fac1 : 0f;
                    e.ty[a] = fac1 * ys[pi - 1] + (1f - fac1) * ys[pi];
                }
            }
            return e;
        }

        /// BKE_curvemap_evaluateF
        public static float Evaluate(Evaluated e, float v)
        {
            float range = CmTable / (e.maxtable - e.mintable);
            float fi = (v - e.mintable) * range;
            int i = (int)fi;
            if (fi < 0f || fi > CmTable) return CalcExtend(e, v, e.tx[0], e.ty[0], e.tx[CmTable], e.ty[CmTable]);
            if (i < 0) return e.ty[0];
            if (i >= CmTable) return e.ty[CmTable];
            fi -= i;
            return (1f - fi) * e.ty[i] + fi * e.ty[i + 1];
        }

        /// シェーダーに埋め込むテーブル（Cycles と同じ: 点の x の範囲を 256 等分）
        /// RGB: (R(C(t)), G(C(t)), B(C(t))) / ベクトル: (X(t), Y(t), Z(t)) / フロート: (F(t))
        public static float[][] Table(BNNodeData n, out float minX, out float maxX)
        {
            Ensure(n);
            bool ext = n.GetProp("extend", "EXTRAPOLATED") == "EXTRAPOLATED";
            int cnt = CurveCount(n.type);
            float lo = RangeMin(n.type), hi = RangeMax(n.type);
            var ev = new Evaluated[cnt];
            for (int i = 0; i < cnt; i++) ev[i] = Make(n.curves[i], lo, hi, ext);
            minX = float.MaxValue; maxX = float.MinValue;
            for (int i = 0; i < cnt; i++)
            {
                var pts = n.curves[i].points;
                minX = Math.Min(minX, pts.Min(p => p.x));
                maxX = Math.Max(maxX, pts.Max(p => p.x));
            }
            if (!(maxX > minX)) { minX = lo; maxX = hi; }
            var tbl = new float[TableSize][];
            for (int k = 0; k < TableSize; k++)
            {
                float t = minX + k / (float)(TableSize - 1) * (maxX - minX);
                if (n.type == "ShaderNodeRGBCurve")
                {
                    float c = Evaluate(ev[0], t);
                    tbl[k] = new[] { Evaluate(ev[1], c), Evaluate(ev[2], c), Evaluate(ev[3], c) };
                }
                else if (n.type == "ShaderNodeVectorCurve") tbl[k] = new[] { Evaluate(ev[0], t), Evaluate(ev[1], t), Evaluate(ev[2], t) };
                else tbl[k] = new[] { Evaluate(ev[0], t) };
            }
            return tbl;
        }
    }
}
