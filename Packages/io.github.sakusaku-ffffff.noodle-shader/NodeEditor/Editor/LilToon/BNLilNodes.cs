// Noodle Shader — lilToon の関数を呼ぶノード（対応表・登録・共通のエミッター・汎用ノード・作り直し）
//   対応表（Manifest）に書くのは関数名・引数名・自分で書いた説明だけで、lilToon のコードは含まない。
//   ノードは「どの形の関数を呼んでいたか」を props（lil_fn / lil_sig / lil_ver）に覚え、
//   lilToon が変わったときは名前と引数名で付け直す。付け直せないときはエラーにして、前に生成したシェーダーを残す。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace NoodleShader.NodeEditor
{
    public static class BNLilNodes
    {
        public const string Prefix = "LilToon";
        public const string GenericType = "LilToonGeneric";
        /// 生成した .shader の先頭に書く行（lilToon の版とハッシュ。作り直しの判定に使う）
        public const string Header = "// LilToon: ";
        const string GenericPrefKey = "NoodleShader.NodeEditor.LilGeneric";

        public static bool IsLil(string type) => type != null && type.StartsWith(Prefix, StringComparison.Ordinal);
        static bool Ja => BNLang.Ja;

        /// lilToon が見つからないときの文言
        public static string MissingMessage => Ja ? "lilToon 2.x 未検出。導入して下さい" : "lilToon not found (2.x required)";

        // ---- 対応表 -------------------------------------------------------------------
        class Output
        {
            public string socket;
            public BNType type;
            public string expr;      // {r} = 戻り値、{o:引数名} = out 引数
            public string add;       // ForwardAdd での値（ライトのノード）
            public string none;      // 影・Meta・アウトラインの幅での値（ライトのノード）
        }

        class Entry
        {
            public string type, fn, en, ja, ret, sig;
            public Func<string> bake;   // 焼き込めない理由（null なら焼ける）。言語を切り替えても合うように、使うときに作る
            public string call;      // 関数を直接呼ばず、受け口（BNLilToon.ReceiverCode）の関数を通すときの呼び出し
            public bool basePass;    // ForwardBase（とアウトラインの色）だけで関数を呼び、ほかのパスは L の値を使う
            public BNNodeDef def;
            public readonly Dictionary<string, string> args = new Dictionary<string, string>();       // 引数名 → 式のひな形
            public readonly Dictionary<string, string> implicitU = new Dictionary<string, string>();  // ソケット → 未接続のときの値（Unity 座標）
            public readonly List<Output> outs = new List<Output>();

            public List<(string type, string name)> SigParams =>
                sig.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(s =>
                {
                    var t = s.Trim().Split(' ');
                    return (t[t.Length - 2], t[t.Length - 1]);
                }).ToList();
        }

        static readonly List<Entry> manifest = new List<Entry>();
        static readonly Dictionary<string, Entry> byType = new Dictionary<string, Entry>();

        static Entry Add(string type, string fn, string en, string ja, string ret, string sig, float width = 160f)
        {
            var e = new Entry { type = type, fn = fn, en = en, ja = ja, ret = ret, sig = sig };
            e.def = new BNNodeDef { type = type, en = en, ja = ja, cat = BNCategory.LilToon, width = width };
            manifest.Add(e);
            byType[type] = e;
            return e;
        }

        static void Out(Entry e, string socket, BNType t, string en, string ja, string expr, string add = null, string none = null)
        {
            e.def.Out(socket, t, en, ja);
            e.outs.Add(new Output { socket = socket, type = t, expr = expr, add = add, none = none });
        }

        static float[] F(float v) => new[] { v };
        static float[] V(float x, float y, float z) => new[] { x, y, z };
        static float[] C(float r, float g, float b, float a = 1f) => new[] { r, g, b, a };
        static BNEnumItem E(string id, string en, string ja) => new BNEnumItem(id, en, ja);

        /// 初版の 10 個。どれも lilToon 2.4.1 で引数の形を確かめた
        static void BuildManifest()
        {
            manifest.Clear();
            byType.Clear();
            const string Hidden = "LIL";   // 値欄を出さない（未接続のときは implicitU の値）

            // 影の境界
            var e = Add("LilToonTooningScale", "lilTooningScale", "Shadow Border", "影境界", "float",
                        "float aascale,float value,float border,float blur,float borderRange");
            e.def.In("Value", BNType.Float, F(0.5f), "Value", "値", 0, 1, true)
                 .In("Border", BNType.Float, F(0.5f), "Border", "境界", 0, 1, true)
                 .In("Blur", BNType.Float, F(0.1f), "Blur", "ぼかし", 0, 1, true)
                 .In("Border Range", BNType.Float, F(0f), "Border Range", "範囲", 0, 1, true)
                 .In("AA Strength", BNType.Float, F(1f), "Antialiasing", "アンチエイリアス", 0, 1, true);
            e.args["aascale"] = "{f:AA Strength}";
            e.args["value"] = "{f:Value}";
            e.args["border"] = "{f:Border}";
            e.args["blur"] = "{f:Blur}";
            e.args["borderRange"] = "{f:Border Range}";
            Out(e, "Fac", BNType.Float, "Factor", "係数", "{r}");

            // 色の合成
            e = Add("LilToonBlendColor", "lilBlendColor", "Blend Color", "色合成", "float3",
                    "float3 dstCol,float3 srcCol,float srcA,uint blendMode");
            e.def.props.Add(new BNPropDef { id = "blend_mode", en = "Mode", ja = "モード", kind = BNPropKind.Enum, def = "0",
                items = { E("0", "Normal", "通常"), E("1", "Add", "加算"), E("2", "Screen", "スクリーン"), E("3", "Multiply", "乗算") } });
            e.def.In("Base", BNType.Color, C(0.5f, 0.5f, 0.5f), "Base", "下層色")
                 .In("Blend", BNType.Color, C(1f, 1f, 1f), "Blend", "上層色")
                 .In("Alpha", BNType.Float, F(1f), "Opacity", "不透明度", 0, 1, true);
            e.args["dstCol"] = "({c:Base}).rgb";
            e.args["srcCol"] = "({c:Blend}).rgb";
            e.args["srcA"] = "{f:Alpha}";
            e.args["blendMode"] = "{p:blend_mode}";
            Out(e, "Color", BNType.Color, "Color", "カラー", "float4({r}, ({c:Base}).a)");

            // 色調補正
            e = Add("LilToonToneCorrection", "lilToneCorrection", "Tone Correction", "色調補正", "float3", "float3 c,float4 hsvg");
            e.def.In("Color", BNType.Color, C(1f, 1f, 1f), "Color", "カラー")
                 .In("Hue", BNType.Float, F(0f), "Hue", "色相", -0.5f, 0.5f)
                 .In("Saturation", BNType.Float, F(1f), "Saturation", "彩度", 0, 2)
                 .In("Value", BNType.Float, F(1f), "Value", "明度", 0, 2)
                 .In("Gamma", BNType.Float, F(1f), "Gamma", "ガンマ", 0.01f, 2);
            e.args["c"] = "({c:Color}).rgb";
            e.args["hsvg"] = "float4({f:Hue}, {f:Saturation}, {f:Value}, {f:Gamma})";
            Out(e, "Color", BNType.Color, "Color", "カラー", "float4({r}, ({c:Color}).a)");

            // グレー
            e = Add("LilToonGray", "lilGray", "Gray", "グレー", "float", "float3 rgb", 140f);
            e.def.In("Color", BNType.Color, C(1f, 1f, 1f), "Color", "カラー");
            e.args["rgb"] = "({c:Color}).rgb";
            Out(e, "Value", BNType.Float, "Value", "値", "{r}");

            // マットキャップUV
            e = Add("LilToonMatCapUV", "lilCalcMatCapUV", "MatCap UV", "マットキャップUV", "float2",
                    "float2 uv1,float3 normalWS,float3 viewDirection,float3 headDirection,float4 matcap_ST,float2 matcapBlendUV1,bool zRotCancel,bool matcapPerspective,float matcapVRParallaxStrength",
                    190f);
            e.bake = () => Ja ? "視線依存。焼き込み不可" : "depends on the view direction, which cannot be baked";
            e.def.Bool("z_rot_cancel", "Cancel Z Rotation", true).Bool("perspective", "Perspective", true);
            e.def.Prop("z_rot_cancel").ja = "Z回転打ち消し";
            e.def.Prop("perspective").ja = "透視投影対応";
            e.def.In("Normal", BNType.Vector, null, "Normal", "ノーマル", implicitDefault: Hidden)
                 .In("UV1", BNType.Vector, null, "UV1", "UV1", implicitDefault: Hidden)
                 .In("Blend UV1", BNType.Vector, V(0f, 0f, 0f), "Blend UV1", "UV1混合", 0, 1)
                 .In("Scale", BNType.Vector, V(1f, 1f, 0f), "Scale", "拡大")
                 .In("Offset", BNType.Vector, V(0f, 0f, 0f), "Offset", "位置")
                 .In("VR Parallax", BNType.Float, F(1f), "VR Parallax", "VR視差", 0, 1, true)
                 .In("View", BNType.Vector, null, "View Vector", "視線", implicitDefault: Hidden)
                 .In("Head", BNType.Vector, null, "Head Direction", "頭部方向", implicitDefault: Hidden);
            e.implicitU["Normal"] = "IN.Nu";
            e.implicitU["UV1"] = "IN.uv1";
            e.implicitU["View"] = "IN.Vu";
            e.implicitU["Head"] = "normalize(lilHeadDirection(IN.Pu))";   // lilToon 本体と同じく正規化する（fd.headV）
            e.args["uv1"] = "{uv:UV1}";
            e.args["normalWS"] = "{wn:Normal}";
            e.args["viewDirection"] = "{wn:View}";
            e.args["headDirection"] = "{wn:Head}";
            e.args["matcap_ST"] = "float4(({v:Scale}).xy, ({v:Offset}).xy)";
            e.args["matcapBlendUV1"] = "({v:Blend UV1}).xy";
            e.args["zRotCancel"] = "{b:z_rot_cancel}";
            e.args["matcapPerspective"] = "{b:perspective}";
            e.args["matcapVRParallaxStrength"] = "{f:VR Parallax}";
            Out(e, "UV", BNType.Vector, "UV", "UV", "float3({r}, 0.0)");

            // ライトの色
            e = Add("LilToonLightColor", "lilGetLightColorDouble", "Light Color", "ライト色", "void",
                    "out float3 lightColor,out float3 indLightColor");
            e.call = "bn_lil_light_color(IN.Pu, {o:lightColor}, {o:indLightColor})";
            e.basePass = true;
            e.bake = () => Ja ? "ライト依存。焼き込み不可" : "depends on lights, which cannot be baked";
            Out(e, "Color", BNType.Color, "Color", "ライト色", "float4({o:lightColor}, 1.0)", "float4(L.color, 1.0)", "float4(0.0, 0.0, 0.0, 1.0)");
            Out(e, "Indirect", BNType.Color, "Indirect", "間接光色", "float4({o:indLightColor}, 1.0)", "float4(0.0, 0.0, 0.0, 1.0)", "float4(0.0, 0.0, 0.0, 1.0)");

            // ライトの向き
            e = Add("LilToonLightDirection", "lilGetLightDirection", "Light Direction", "ライト方向", "float3", "float4 lightDirectionOverride");
            e.basePass = true;
            e.bake = () => Ja ? "ライト依存。焼き込み不可" : "depends on lights, which cannot be baked";
            e.def.Bool("object_space", "Object Space", false);
            e.def.Prop("object_space").ja = "オブジェクト空間";
            // lilToon の初期値 (0.001, 0.002, 0.001) を Blender の座標で
            e.def.In("Override", BNType.Vector, V(-0.001f, -0.001f, 0.002f), "Override", "方向上書き");
            e.args["lightDirectionOverride"] = "float4(bn_b2u({v:Override}), {p:object_space})";
            e.call = "bn_lil_light_dir(float4(bn_b2u({v:Override}), {p:object_space}), IN.Pu)";
            Out(e, "Direction", BNType.Vector, "Direction", "方向", "bn_u2b({r})", "bn_u2b(L.dirU)", "float3(0.0, 0.0, 1.0)");

            // 環境光（SH）
            e = Add("LilToonShadeSH9", "lilShadeSH9", "Ambient (SH)", "SH環境光", "float3", "float3 normalWS");
            e.basePass = true;
            e.bake = () => Ja ? "ライト依存。焼き込み不可" : "depends on lights, which cannot be baked";
            e.def.In("Normal", BNType.Vector, null, "Normal", "ノーマル", implicitDefault: Hidden);
            e.implicitU["Normal"] = "IN.Nu";
            e.args["normalWS"] = "{wn:Normal}";
            Out(e, "Color", BNType.Color, "Color", "カラー", "float4({r}, 1.0)", "float4(0.0, 0.0, 0.0, 1.0)", "float4(0.0, 0.0, 0.0, 1.0)");

            // UVの変形
            e = Add("LilToonCalcUV", "lilCalcUV", "UV Transform", "UV変形", "float2", "float2 uv,float4 uv_st,float4 uv_sr", 170f);
            e.bake = () => Ja ? "時間依存。焼き込み不可" : "changes over time, which cannot be baked";
            e.def.In("UV", BNType.Vector, null, "UV", "UV", implicitDefault: Hidden)
                 .In("Scale", BNType.Vector, V(1f, 1f, 0f), "Scale", "拡大")
                 .In("Offset", BNType.Vector, V(0f, 0f, 0f), "Offset", "位置")
                 .In("Scroll", BNType.Vector, V(0f, 0f, 0f), "Scroll", "スクロール")
                 .In("Angle", BNType.Float, F(0f), "Angle", "角度")
                 .In("Rotation Speed", BNType.Float, F(0f), "Rotation Speed", "回転速度");
            e.implicitU["UV"] = "IN.uv0";
            e.args["uv"] = "{uv:UV}";
            e.args["uv_st"] = "float4(({v:Scale}).xy, ({v:Offset}).xy)";
            e.args["uv_sr"] = "float4(({v:Scroll}).xy, {f:Angle}, {f:Rotation Speed})";
            Out(e, "UV", BNType.Vector, "UV", "UV", "float3({r}, 0.0)");

            // 点滅
            e = Add("LilToonBlink", "lilCalcBlink", "Blink", "点滅", "float", "float4 blink", 150f);
            e.bake = () => Ja ? "時間依存。焼き込み不可" : "changes over time, which cannot be baked";
            e.def.props.Add(new BNPropDef { id = "mode", en = "Type", ja = "種類", kind = BNPropKind.Enum, def = "0",
                items = { E("0", "Smooth", "滑らか"), E("1", "On / Off", "オンオフ") } });
            e.def.In("Strength", BNType.Float, F(1f), "Strength", "強さ", 0, 1, true)
                 .In("Speed", BNType.Float, F(3.141593f), "Speed", "速度")
                 .In("Offset", BNType.Float, F(0f), "Offset", "位相");
            e.args["blink"] = "float4({f:Strength}, {p:mode}, {f:Speed}, {f:Offset})";
            Out(e, "Fac", BNType.Float, "Factor", "係数", "{r}");

            foreach (var x in manifest) x.def.emit = (f, n) => Emit(x, f, n);
        }

        // ---- 登録 ---------------------------------------------------------------------
        /// BNLibrary.Ensure の最後に呼ばれる
        internal static void Register()
        {
            BuildManifest();
            foreach (var e in manifest) BNLibrary.RegisterExternal(e.def);
            BNLibrary.RegisterExternal(BuildGeneric());
        }

        // ---- コード生成 -------------------------------------------------------------------
        static readonly Regex Tok = new Regex(@"\{(\w+):([^}]+)\}|\{r\}");

        static string Expand(string tpl, BNFunc f, Entry e, string r, Dictionary<string, string> outVars)
        {
            return Tok.Replace(tpl, m =>
            {
                if (m.Value == "{r}") return r ?? "0.0";
                string kind = m.Groups[1].Value, id = m.Groups[2].Value;
                switch (kind)
                {
                    case "f": return f.InF(id);
                    case "v": return f.InV(id);
                    case "c": return f.InC(id);
                    case "p": return f.Prop(id);
                    case "b": return f.Prop(id) == "1" ? "true" : "false";
                    case "o": return outVars != null && outVars.TryGetValue(id, out var o) ? o : $"({e.SigParams.First(x => x.name == id).type})0";
                    case "uv": return f.Linked(id) ? $"({f.InV(id)}).xy" : e.implicitU[id];
                    case "w": return f.Linked(id) ? $"bn_b2u({f.InV(id)})" : e.implicitU[id];
                    case "wn": return f.Linked(id) ? $"bn_safe_normalize(bn_b2u({f.InV(id)}))" : e.implicitU[id];
                }
                return m.Value;
            });
        }

        static void Zero(BNFunc f, IEnumerable<(string, BNType)> outs)
        {
            foreach (var (s, t) in outs) f.Register(s, t, BNFunc.Zero(t));
        }

        /// 名前と引数名で、いまの lilToon の関数を選ぶ（保存した形 → 対応表の形 → 名前の一致が多いもの）
        static BNLilFunc Resolve(string fn, string ret, string stored, string manifestSig, List<(string type, string name)> want)
        {
            BNLilFunc best = null;
            int bestScore = 0;
            foreach (var c in BNLilToon.Overloads(fn))
            {
                if (!c.supported || c.ret != ret) continue;   // 戻り値の型が違うと、出力の式が合わない
                int s;
                if (!string.IsNullOrEmpty(stored) && c.Sig == stored) s = 100000;
                else if (c.Sig == manifestSig) s = 90000;
                else
                {
                    s = 0;
                    foreach (var w in want)
                    {
                        var p = c.ps.FirstOrDefault(x => x.name == w.name);
                        if (p != null) s += p.type == w.type ? 10 : 4;
                    }
                    s -= 3 * c.ps.Count(p => want.All(w => w.name != p.name));
                }
                if (s > bestScore) { bestScore = s; best = c; }
            }
            return best;
        }

        /// 保存した形（lil_fn / lil_sig / lil_ver）を書き換える。変わったときだけ
        static void Stamp(BNFunc f, BNNodeData n, BNLilFunc fn)
        {
            if (n.GetProp("lil_fn", "") == fn.name && n.GetProp("lil_sig", "") == fn.Sig && n.GetProp("lil_ver", "") == BNLilToon.Version) return;
            n.SetProp("lil_fn", fn.name);
            n.SetProp("lil_sig", fn.Sig);
            n.SetProp("lil_ver", BNLilToon.Version);
            if (f.ctx.graph != null) EditorUtility.SetDirty(f.ctx.graph);
        }

        static void Emit(Entry e, BNFunc f, BNNodeData n)
        {
            var label = f.Label;
            var outs = e.outs.Select(o => (o.socket, o.type)).ToList();
            if (!BNLilToon.Installed)
            {
                f.Error($"{label} ({n.id}): {MissingMessage}");
                Zero(f, outs);
                return;
            }
            var stored = n.GetProp("lil_sig", "");
            var fn = Resolve(e.fn, e.ret, stored, e.sig, e.SigParams);
            if (fn == null)
            {
                f.Error(Ja ? $"{label} ({n.id}): lilToon {BNLilToon.Version} に {e.fn} 無し"
                           : $"{label} ({n.id}): lilToon {BNLilToon.Version} has no {e.fn}");
                Zero(f, outs);
                return;
            }
            if (!fn.ok)
            {
                f.Error(Ja ? $"{label} ({n.id}): {fn.name} 試験コンパイル失敗: {fn.error}"
                           : $"{label} ({n.id}): {fn.name} failed the trial compile ({fn.error})");
                Zero(f, outs);
                return;
            }
            if (f.vertex && fn.pixelOnly && !e.basePass)
            {
                f.Error(Ja ? $"{label} ({n.id}): アウトライン幅に使用不可"
                           : $"{label} ({n.id}): this lilToon node cannot be used for the outline width");
                Zero(f, outs);
                return;
            }
            // 付け直し: 前に覚えた形と違えば、増えた・消えた引数を知らせる
            var before = !string.IsNullOrEmpty(stored) ? ParseSig(stored) : e.SigParams;
            foreach (var gone in before.Where(b => fn.ps.All(p => p.name != b.name)))
                f.Warn(Ja ? $"{label} ({n.id}): {fn.name} の引数 {gone.name} 削除済"
                          : $"{label} ({n.id}): {fn.name} in lilToon {BNLilToon.Version} no longer has {gone.name}");
            Stamp(f, n, fn);
            f.ctx.Feature("LIL");

            var manifestTypes = e.SigParams.ToDictionary(x => x.name, x => x.type);
            var outVars = new Dictionary<string, string>();
            var args = new List<string>();
            // 外側のパスではライトの関数を呼ばない（頂点で評価するアウトラインの幅も）
            bool call = !(e.basePass && f.vertex);
            for (int i = 0; i < fn.ps.Count && call; i++)
            {
                var p = fn.ps[i];
                string expr = null;
                if (e.args.TryGetValue(p.name, out var tpl) && p.IsIn)
                {
                    expr = Expand(tpl, f, e, null, null);
                    if (manifestTypes.TryGetValue(p.name, out var mt) && mt != p.type) expr = $"({p.type})({expr})";
                }
                else if (p.IsIn)
                {
                    f.Warn(Ja ? $"{label} ({n.id}): {fn.name} の新引数 {p.name} に 0 を代入"
                              : $"{label} ({n.id}): {fn.name} argument {p.name} is not in the table; passing 0");
                    expr = $"({p.type})0";
                }
                if (p.IsOut)
                {
                    var v = $"t{f.Id}_{BNCompileContext.San(p.name)}";
                    f.Line($"{p.type} {v} = {(expr ?? $"({p.type})0")};");
                    outVars[p.name] = v;
                    args.Add(v);
                }
                else args.Add(expr);
            }
            string callExpr = e.call != null && call ? Expand(e.call, f, e, null, outVars) : $"{fn.name}({string.Join(", ", args)})";

            if (!e.basePass)
            {
                string r = null;
                if (fn.ret == "void") f.Line(callExpr + ";");
                else r = f.Tmp(fn.ret, callExpr);
                foreach (var o in e.outs) f.OutT(o.socket, o.type, Expand(o.expr, f, e, r, outVars));
                return;
            }
            if (!call)
            {
                foreach (var o in e.outs) f.OutT(o.socket, o.type, o.none);
                return;
            }
            // ライト: ForwardBase とアウトラインの色だけで lilToon の関数を呼ぶ（メインライト + SH）。
            // ForwardAdd ではライト 1 つずつの L を使い、SH を二重に足さない。影・Meta では 0
            var names = new Dictionary<Output, string>();
            foreach (var o in e.outs)
            {
                var vn = f.VarName(o.socket);
                f.Line($"{BNFunc.HType(o.type)} {vn};");
                f.Register(o.socket, o.type, vn);
                names[o] = vn;
            }
            f.Line("if (L.passId == BN_PASSID_BASE || L.passId == BN_PASSID_OUTLINE)");
            f.Line("{");
            string rv = null;
            if (fn.ret == "void") f.Line("    " + callExpr + ";");
            else { rv = $"t{f.Id}_r"; f.Line($"    {fn.ret} {rv} = {callExpr};"); }
            foreach (var o in e.outs) f.Line($"    {names[o]} = {Expand(o.expr, f, e, rv, outVars)};");
            f.Line("}");
            f.Line("else if (L.passId == BN_PASSID_ADD)");
            f.Line("{");
            foreach (var o in e.outs) f.Line($"    {names[o]} = {o.add};");
            f.Line("}");
            f.Line("else");
            f.Line("{");
            foreach (var o in e.outs) f.Line($"    {names[o]} = {o.none};");
            f.Line("}");
        }

        static List<(string type, string name)> ParseSig(string sig) =>
            sig.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(s =>
            {
                var t = s.Trim().Split(' ');
                return (t[t.Length - 2], t[t.Length - 1]);
            }).ToList();

        // ---- 汎用ノード -------------------------------------------------------------------
        // 対応表にない関数も、試験コンパイルに通れば呼べる。ソケットは引数名のままで、座標系は変換しない（すべて Unity の値）。
        // ソケットは型ごとの枠（値 8 / ベクトル 6 / カラー 4）を用意しておき、選んだ関数の引数の数だけ見せる
        const int NF = 8, NV = 6, NC = 4, NOF = 4, NOV = 4, NOC = 2;
        const string PickProp = "lil_pick";   // "戻り値の型 関数名|lil_sig"
        static BNNodeDef generic;

        public static bool GenericEnabled => EditorPrefs.GetBool(GenericPrefKey, false);

        [MenuItem("Tools/Noodle Shader/lilToon汎用関数ノードを使用")]
        static void ToggleGeneric()
        {
            EditorPrefs.SetBool(GenericPrefKey, !GenericEnabled);
            RefreshGeneric();
        }

        [MenuItem("Tools/Noodle Shader/lilToon汎用関数ノードを使用", true)]
        static bool ToggleGenericValidate()
        {
            Menu.SetChecked("Tools/Noodle Shader/lilToon汎用関数ノードを使用", GenericEnabled);
            return true;
        }

        static BNNodeDef BuildGeneric()
        {
            var d = new BNNodeDef { type = GenericType, en = "lilToon Function (Generic)", ja = "lilToon汎用関数", cat = BNCategory.LilToon, width = 230f };
            d.props.Add(new BNPropDef { id = PickProp, en = "Function", ja = "関数", kind = BNPropKind.Enum, def = "" });
            for (int i = 0; i < NF; i++) d.In("f" + i, BNType.Float, F(0f), "f" + i, "f" + i);
            for (int i = 0; i < NV; i++) d.In("v" + i, BNType.Vector, V(0f, 0f, 0f), "v" + i, "v" + i);
            for (int i = 0; i < NC; i++) d.In("c" + i, BNType.Color, C(0f, 0f, 0f, 1f), "c" + i, "c" + i);
            d.Out("Result_f", BNType.Float, "Result", "結果").Out("Result_v", BNType.Vector, "Result", "結果").Out("Result_c", BNType.Color, "Result", "結果");
            for (int i = 0; i < NOF; i++) d.Out("of" + i, BNType.Float, "of" + i, "of" + i);
            for (int i = 0; i < NOV; i++) d.Out("ov" + i, BNType.Vector, "ov" + i, "ov" + i);
            for (int i = 0; i < NOC; i++) d.Out("oc" + i, BNType.Color, "oc" + i, "oc" + i);
            d.inputEnabled = (n, id) => GenericMap(n).inputs.ContainsKey(id);
            d.outputEnabled = (n, id) => GenericMap(n).outputs.ContainsKey(id);
            d.inputLabel = (n, id) => GenericMap(n).inputs.TryGetValue(id, out var p) ? p : null;
            d.outputLabel = (n, id) => GenericMap(n).outputs.TryGetValue(id, out var p) ? p : null;
            d.emit = EmitGeneric;
            generic = d;
            RefreshGeneric();
            return d;
        }

        /// 汎用ノードの関数の一覧と、追加メニューに出すかを今の状態に合わせる
        internal static void RefreshGeneric()
        {
            if (generic == null) return;
            generic.hidden = !GenericEnabled;
            var pick = generic.Prop(PickProp);
            pick.items.Clear();
            if (GenericEnabled && BNLilToon.Installed)
                foreach (var f in BNLilToon.Functions.Where(x => x.ok).OrderBy(x => x.name))
                    pick.items.Add(new BNEnumItem(f.ret + " " + f.Key, f.Display, f.Display));
            if (pick.items.Count == 0)
                pick.items.Add(new BNEnumItem("", Ja ? "lilToon関数無し" : "No lilToon functions", "lilToon関数無し"));
            pick.def = pick.items[0].id;
        }

        class GMap
        {
            public string ret, name, sig;
            public readonly List<BNLilParam> ps = new List<BNLilParam>();
            public readonly Dictionary<string, string> inputs = new Dictionary<string, string>();    // ソケット → 引数名
            public readonly Dictionary<string, string> outputs = new Dictionary<string, string>();   // ソケット → 引数名 / 結果
            public readonly Dictionary<string, string> inSocket = new Dictionary<string, string>();  // 引数名 → ソケット
            public readonly Dictionary<string, string> outSocket = new Dictionary<string, string>(); // 引数名 → ソケット
            public string resultSocket;
            public string error;
        }

        static readonly Dictionary<string, GMap> mapCache = new Dictionary<string, GMap>();

        static string PickOf(BNNodeData n)
        {
            var v = n.GetProp(PickProp, "");
            if (!string.IsNullOrEmpty(v)) return v;
            // 選び直していないノードは、前に呼んだ関数を使う（一覧の先頭は lilToon の版で変わるので、初期値より優先する）
            if (n.GetProp("lil_fn", "") != "")
                return n.GetProp("lil_ret", "float") + " " + n.GetProp("lil_fn", "") + "|" + n.GetProp("lil_sig", "");
            return generic?.Prop(PickProp)?.def ?? "";
        }

        static GMap GenericMap(BNNodeData n)
        {
            var key = PickOf(n);
            if (mapCache.TryGetValue(key, out var m)) return m;
            m = new GMap();
            mapCache[key] = m;
            int bar = key.IndexOf('|'), sp = key.IndexOf(' ');
            if (bar < 0 || sp < 0 || sp > bar) { m.error = "?"; return m; }
            m.ret = key.Substring(0, sp);
            m.name = key.Substring(sp + 1, bar - sp - 1);
            m.sig = key.Substring(bar + 1);
            foreach (var s in m.sig.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var t = s.Trim().Split(' ');
                var p = new BNLilParam { type = t[t.Length - 2], name = t[t.Length - 1], mod = t.Length > 2 ? t[0] : "" };
                m.ps.Add(p);
            }
            int fi = 0, vi = 0, ci = 0, ofi = 0, ovi = 0, oci = 0;
            foreach (var p in m.ps)
            {
                char k = Kind(p.type);
                if (p.IsIn)
                {
                    string s = k == 'v' ? (vi < NV ? "v" + vi++ : null) : k == 'c' ? (ci < NC ? "c" + ci++ : null) : (fi < NF ? "f" + fi++ : null);
                    if (s == null) { m.error = Ja ? "引数過多" : "too many arguments"; continue; }
                    m.inputs[s] = p.name;
                    m.inSocket[p.name] = s;
                }
                if (p.IsOut)
                {
                    string s = k == 'v' ? (ovi < NOV ? "ov" + ovi++ : null) : k == 'c' ? (oci < NOC ? "oc" + oci++ : null) : (ofi < NOF ? "of" + ofi++ : null);
                    if (s == null) { m.error = Ja ? "出力過多" : "too many outputs"; continue; }
                    m.outputs[s] = p.name;
                    m.outSocket[p.name] = s;
                }
            }
            if (m.ret != "void")
            {
                m.resultSocket = "Result_" + Kind(m.ret);
                m.outputs[m.resultSocket] = Ja ? "結果" : "Result";
            }
            return m;
        }

        /// 型 → ソケットの種類（f 値 / v ベクトル / c カラー）
        static char Kind(string t) => t == "float2" || t == "float3" ? 'v' : t == "float4" ? 'c' : 'f';

        static BNType KindType(char k) => k == 'v' ? BNType.Vector : k == 'c' ? BNType.Color : BNType.Float;

        static string ToParam(string e, string type)
        {
            switch (type)
            {
                case "float2": return $"({e}).xy";
                case "bool": return $"(({e}) > 0.5)";
                case "uint": return $"(uint)max({e}, 0.0)";
                case "int": return $"(int)({e})";
                default: return e;
            }
        }

        static string FromParam(string e, string type)
        {
            switch (type)
            {
                case "float2": return $"float3({e}, 0.0)";
                case "bool": case "uint": case "int": return $"(float)({e})";
                default: return e;
            }
        }

        static void EmitGeneric(BNFunc f, BNNodeData n)
        {
            var label = f.Label;
            var m = GenericMap(n);
            var outs = generic.outputs.Select(o => (o.id, o.type)).ToList();
            if (!BNLilToon.Installed) { f.Error($"{label} ({n.id}): {MissingMessage}"); Zero(f, outs); return; }
            if (m.name == null) { f.Error(Ja ? $"{label} ({n.id}): 関数を選択して下さい" : $"{label} ({n.id}): choose a function"); Zero(f, outs); return; }
            if (m.error != null) { f.Error($"{label} ({n.id}): {m.error}"); Zero(f, outs); return; }
            var fn = BNLilToon.Overloads(m.name).FirstOrDefault(x => x.Sig == m.sig && x.ret == m.ret);
            if (fn == null || !fn.ok)
            {
                f.Error(Ja ? $"{label} ({n.id}): {m.name} 使用不可。関数を選び直して下さい"
                           : $"{label} ({n.id}): {m.name}({m.sig}) is not available in lilToon {BNLilToon.Version}");
                Zero(f, outs);
                return;
            }
            if (f.vertex && fn.pixelOnly)
            {
                f.Error(Ja ? $"{label} ({n.id}): アウトライン幅に使用不可" : $"{label} ({n.id}): this lilToon node cannot be used for the outline width");
                Zero(f, outs);
                return;
            }
            Stamp(f, n, fn);
            if (n.GetProp("lil_ret", "") != fn.ret) n.SetProp("lil_ret", fn.ret);
            f.ctx.Feature("LIL");
            var args = new List<string>();
            var outVars = new Dictionary<string, string>();
            foreach (var p in fn.ps)
            {
                string expr = null;
                if (p.IsIn) expr = ToParam(f.InAs(m.inSocket[p.name], KindType(Kind(p.type))), p.type);
                if (p.IsOut)
                {
                    var v = $"t{f.Id}_{BNCompileContext.San(p.name)}";
                    f.Line($"{p.type} {v} = {(expr ?? $"({p.type})0")};");
                    outVars[p.name] = v;
                    args.Add(v);
                }
                else args.Add(expr);
            }
            var call = $"{fn.name}({string.Join(", ", args)})";
            var done = new HashSet<string>();
            if (fn.ret == "void") f.Line(call + ";");
            else
            {
                var r = f.Tmp(fn.ret, call);
                f.OutT(m.resultSocket, KindType(Kind(fn.ret)), FromParam(r, fn.ret));
                done.Add(m.resultSocket);
            }
            foreach (var kv in outVars)
            {
                var s = m.outSocket[kv.Key];
                var p = fn.ps.First(x => x.name == kv.Key);
                f.OutT(s, KindType(Kind(p.type)), FromParam(kv.Value, p.type));
                done.Add(s);
            }
            foreach (var (s, t) in outs) if (!done.Contains(s)) f.Register(s, t, BNFunc.Zero(t));
        }

        // ---- 焼き込み・見た目 -------------------------------------------------------------
        /// 焼き込みフレームに入れられない理由（入れられるなら null）
        public static string BakeBlocker(BNNodeData n)
        {
            if (n.type == GenericType) return Ja ? "汎用ノード焼き込み不可" : "the generic lilToon node cannot be baked";
            if (!byType.TryGetValue(n.type, out var e)) return null;
            if (e.bake != null) return e.bake();
            if (BNLilToon.Installed && BNLilToon.Overloads(e.fn).Any(x => x.time))
                return Ja ? "時間依存。焼き込み不可" : "changes over time, which cannot be baked";
            return null;
        }

        /// lilToon がないときはノードの見出しを赤くする
        public static void Decorate(BNNodeView v)
        {
            if (v.def == null || !IsLil(v.def.type) || BNLilToon.Installed) return;
            v.titleContainer.style.backgroundColor = (Color)new Color32(0xA0, 0x20, 0x20, 0xFF);
            v.tooltip = MissingMessage;
        }

        // ---- 作り直し ---------------------------------------------------------------------
        public static bool UsesLil(BNGraph g) => g != null && g.nodes.Any(n => IsLil(n.type));

        /// 生成した .shader の先頭の // LilToon: の行（なければ null）
        public static string ReadStamp(Shader s)
        {
            if (s == null) return null;
            var path = AssetDatabase.GetAssetPath(s);
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            using (var r = new StreamReader(path))
            {
                for (int i = 0; i < 8; i++)
                {
                    var line = r.ReadLine();
                    if (line == null) break;
                    if (line.StartsWith(Header)) return line.Substring(Header.Length).Trim();
                }
            }
            return null;
        }
    }

    /// lilToon の版が変わったら（削除も）、lilToon のノードを使っているグラフだけを作り直す。起動時も同じ判定をする
    static class BNLilRebuild
    {
        const string DoneKey = "NoodleShader.NodeEditor.LilRebuildDone";
        static bool scheduled;
        static bool Ja => EditorPrefs.GetBool("NoodleShader.NodeEditor.Ja", true);

        [InitializeOnLoadMethod]
        static void Init()
        {
            if (Application.isBatchMode) return;
            Schedule();
        }

        public static void Schedule()
        {
            if (scheduled) return;
            scheduled = true;
            EditorApplication.delayCall += Run;
        }

        static void Run()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorApplication.delayCall += Run;
                return;
            }
            scheduled = false;
            BNLilNodes.RefreshGeneric();
            var all = BNRebuild.FindAllGraphs();
            var stamp = BNLilToon.Stamp;
            // このセッションで同じ状態に対して作り直したグラフは繰り返さない（作り直せないときも）
            var done = new HashSet<string>(SessionState.GetString(DoneKey, "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
            var targets = all.Where(g => BNLilNodes.UsesLil(g) && g.shader != null && BNLilNodes.ReadStamp(g.shader) != stamp
                                         && BNBuild.ShaderOwner(g.shader, g, all) == g && !done.Contains(stamp + "/" + BNBuild.GraphGuid(g))).ToList();
            if (targets.Count == 0) return;
            int ok = 0;
            var failed = new List<string>();
            try
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    var g = targets[i];
                    var path = AssetDatabase.GetAssetPath(g);
                    done.Add(stamp + "/" + BNBuild.GraphGuid(g));
                    EditorUtility.DisplayProgressBar("Noodle Shader", (Ja ? "lilToon変更に伴う再構築: " : "Rebuilding for lilToon change: ") + path, (float)i / targets.Count);
                    BNBuild.PrimeBindings(g);
                    var st = BNBuild.Compile(g, true);
                    if (st.errors.Count > 0) failed.Add((g.material != null ? AssetDatabase.GetAssetPath(g.material) : path) + ": " + string.Join(" / ", st.errors.Take(2)));
                    else ok++;
                    EditorUtility.SetDirty(g);
                    if (g.material != null) EditorUtility.SetDirty(g.material);
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                AssetDatabase.SaveAssets();
                SessionState.SetString(DoneKey, string.Join(";", done));
            }
            if (ok > 0)
                Debug.Log("[Noodle Shader] " + (Ja ? $"lilToon（{stamp}）に合わせて、lilToon のノードを使うシェーダー {ok} 個を作り直しました"
                                                   : $"Rebuilt {ok} shader(s) using lilToon nodes for lilToon {stamp}"));
            if (failed.Count > 0)
                Debug.LogWarning("[Noodle Shader] " + (Ja
                    ? "lilToon のノードを使うシェーダーを作り直せませんでした。前に生成したシェーダーを残しています（lilToon がないとピンクになります）。影響するマテリアル:\n"
                    : "Could not rebuild shaders that use lilToon nodes; the previous shaders are kept (they turn pink without lilToon). Affected materials:\n")
                    + string.Join("\n", failed));
        }
    }
}
