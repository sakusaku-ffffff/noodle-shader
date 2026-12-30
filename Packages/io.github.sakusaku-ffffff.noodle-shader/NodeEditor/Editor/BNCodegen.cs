// Noodle Shader — グラフ → HLSL コード生成
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEditor;

namespace NoodleShader.NodeEditor
{
    public enum BNBindKind { Float, Vector, Color, Texture }

    /// マテリアルプロパティとグラフ上の値の対応
    public class BNBinding
    {
        public string name;
        public BNBindKind kind;
        public string nodeId;
        public string key;        // ソケット ID / "#value" / "#color" / "#ramp{i}" / "#rampPos{i}" / "#image"
        public bool exposed;      // インスペクターに表示（マテリアル側の値を優先）
        public string label;
    }

    public class BNCompileResult
    {
        public string code;
        public List<BNBinding> bindings = new List<BNBinding>();
        public List<string> errors = new List<string>();
        public List<string> warnings = new List<string>();
        public bool hasOutline;
        public bool hasEmission;                        // 放射がある（ライトマッパーに BakedEmissive で渡す）
        public int renderQueue;                         // マテリアルに設定する描画順（GrabPass があれば Transparent 以降）
        public List<string> objectSpaceUsers = new List<string>();   // オブジェクト座標を使っているノード
    }

    /// 1 回のコード生成で共有する情報
    public class BNCompileContext
    {
        public BNGraph graph;
        public BNCompileResult result;
        public bool inlineConstants;
        readonly Dictionary<string, BNLinkData> linkByInput = new Dictionary<string, BNLinkData>();
        readonly HashSet<string> linkedOutputs = new HashSet<string>();
        readonly Dictionary<string, BNNodeData> nodeById = new Dictionary<string, BNNodeData>();
        public readonly StringBuilder uniforms = new StringBuilder();
        public readonly List<string> exposedProps = new List<string>();
        public readonly List<string> hiddenProps = new List<string>();
        readonly HashSet<string> declared = new HashSet<string>();
        public readonly HashSet<string> inlineSamplers = new HashSet<string>();
        /// 使っている機能（CGINCLUDE の先頭に #define BN_FEATURE_xxx 1 を出す。使わない機能の宣言・負荷をなくす）
        public readonly SortedSet<string> features = new SortedSet<string>();
        public bool HasFeature(string f) => features.Contains(f);
        public void Feature(string f) => features.Add(f);

        // ---- 結果の焼き込み（フレーム） ------------------------------------------------
        /// 焼き込んだフレームの出力をテクスチャに差し替えるか（焼き込み用のシェーダーを作るときは false）
        public bool useBaked = true;

        public class BakedSource
        {
            public BNFrameData frame;
            public BNBakedOutput output;
            public string tex;     // テクスチャのプロパティ名
        }

        Dictionary<string, BakedSource> bakedMap;

        /// ノードの出力が焼き込み済みならそのテクスチャ（なければ null）
        public BakedSource Baked(string nodeId, string socket)
        {
            if (!useBaked) return null;
            if (bakedMap == null) PrepareBaked();
            return bakedMap.TryGetValue(nodeId + "|" + socket, out var b) ? b : null;
        }

        /// 焼き込みフレームの状態を調べて、使える焼き込みを登録する（使えないものは警告を出して、焼き込まずに計算する）
        public void PrepareBaked()
        {
            if (bakedMap != null) return;
            bakedMap = new Dictionary<string, BakedSource>();
            if (!useBaked || graph.frames == null) return;
            bool ja = BNLang.Ja;
            foreach (var fr in graph.frames)
            {
                if (!fr.bake) continue;
                string name = string.IsNullOrEmpty(fr.label) ? (ja ? "結果の焼き込み" : "Bake Result") : fr.label;
                var state = BNFrameBake.GetState(graph, fr, out var detail);
                switch (state)
                {
                    case BNFrameBake.State.Ready:
                        foreach (var o in fr.baked)
                            bakedMap[o.node + "|" + o.socket] = new BakedSource
                            {
                                frame = fr,
                                output = o,
                                tex = "_BNBake_" + San(fr.id) + "_" + San(o.node) + "_" + San(o.socket),
                            };
                        break;
                    case BNFrameBake.State.Stale:
                        result.warnings.Add(ja ? $"「{name}」の中身か設定が焼いたときから変わったので、焼き込まずに計算しています（焼き直してください）"
                                               : $"\"{name}\" changed since it was baked; computed live (bake again)");
                        break;
                    case BNFrameBake.State.Invalid:
                        result.warnings.Add((ja ? $"「{name}」は焼き込めません（焼き込まずに計算しています）: " : $"\"{name}\" cannot be baked (computed live): ") + detail);
                        break;
                    default:
                        result.warnings.Add(ja ? $"「{name}」はまだ焼いていません（焼き込まずに計算しています）" : $"\"{name}\" is not baked yet (computed live)");
                        break;
                }
            }
        }

        /// オブジェクト座標（静的バッチングで壊れるもの）を使った
        public void UsesObjectSpace(string what)
        {
            if (!result.objectSpaceUsers.Contains(what)) result.objectSpaceUsers.Add(what);
        }

        /// 生成したコードがオブジェクト空間（静的バッチングで壊れるもの）を読んでいるか。
        /// ノードごとの申告に頼らず、コード本文から探す（未接続の「生成」座標などの漏れをなくす）
        public static readonly string[] ObjectSpaceSymbols = { "IN.objP", "IN.objN", "IN.objOrigin", "bn_generated(IN)", "bn_object_random(IN, 0)" };
        public static bool ReadsObjectSpace(string code) => ObjectSpaceSymbols.Any(code.Contains);

        /// ノードの上流（このノード自身を含む）に指定の種類のノードがあるか
        public bool UpstreamHas(BNNodeData n, string type, HashSet<string> seen = null)
        {
            if (n == null) return false;
            seen = seen ?? new HashSet<string>();
            if (!seen.Add(n.id)) return false;
            if (n.type == type) return true;
            foreach (var l in linkByInput.Values)
                if (l.toNode == n.id && UpstreamHas(Node(l.fromNode), type, seen)) return true;
            return false;
        }

        /// 入力ソケットの上流に指定の種類のノードがあるか
        public bool InputUpstreamHas(string nodeId, string socket, string type)
        {
            var l = LinkTo(nodeId, socket);
            return l != null && UpstreamHas(Node(l.fromNode), type);
        }

        public BNCompileContext(BNGraph g, BNCompileResult r)
        {
            graph = g;
            result = r;
            inlineConstants = g.settings.inlineConstants || g.settings.lockConstants;   // 定数ロック中は値も埋め込む
            foreach (var n in g.nodes) if (!string.IsNullOrEmpty(n.id)) nodeById[n.id] = n;
            foreach (var l in g.links)
            {
                if (!IsValid(l)) continue;
                linkByInput[l.toNode + "|" + l.toSocket] = l;
            }
            foreach (var l in linkByInput.Values) linkedOutputs.Add(l.fromNode + "|" + l.fromSocket);
        }

        public BNNodeData Node(string id) => id != null && nodeById.TryGetValue(id, out var n) ? n : null;

        /// Blender と同じく、使えないソケット同士のリンクは無視する
        public bool IsValid(BNLinkData l)
        {
            var a = Node(l.fromNode);
            var b = Node(l.toNode);
            if (a == null || b == null || a == b) return false;
            var da = BNLibrary.Get(a.type);
            var db = BNLibrary.Get(b.type);
            if (da == null || db == null) return false;
            var so = da.Output(l.fromSocket);
            var si = db.Input(l.toSocket);
            if (so == null || si == null) return false;
            if (!da.IsOutputEnabled(a, l.fromSocket) || !db.IsInputEnabled(b, l.toSocket)) return false;
            // シェーダー → シェーダー以外 は不可
            var ot = OutputType(a, l.fromSocket, 0);
            if (ot == BNType.Shader && si.type != BNType.Shader && db.special != "reroute") return false;
            return true;
        }

        public BNLinkData LinkTo(string nodeId, string socket)
        {
            return linkByInput.TryGetValue(nodeId + "|" + socket, out var l) ? l : null;
        }

        public bool OutputLinked(string nodeId, string socket) => linkedOutputs.Contains(nodeId + "|" + socket);

        /// 出力ソケットの型（リルートは上流の型）
        public BNType OutputType(BNNodeData n, string socket, int depth)
        {
            var d = BNLibrary.Get(n.type);
            if (d == null) return BNType.Float;
            if (d.special == "reroute")
            {
                if (depth > 64) return BNType.Color;
                BNLinkData l = null;
                foreach (var x in graph.links) if (x.toNode == n.id && x.toSocket == "Input") l = x;
                var src = l != null ? Node(l.fromNode) : null;
                return src != null ? OutputType(src, l.fromSocket, depth + 1) : BNType.Color;
            }
            var s = d.Output(socket);
            return s != null ? s.type : BNType.Float;
        }

        // ---- 宣言 ------------------------------------------------------------
        public bool Declare(string name, string hlsl)
        {
            if (!declared.Add(name)) return false;
            uniforms.AppendLine(hlsl);
            return true;
        }

        public bool IsDeclared(string name) => declared.Contains(name);

        /// インスペクターに出すプロパティ（同じ名前は 1 回だけ）
        readonly HashSet<string> addedProps = new HashSet<string>();
        public void AddProperty(string name, string line)
        {
            if (addedProps.Add(name)) exposedProps.Add(line);
        }

        public void AddBinding(BNBinding b)
        {
            if (result.bindings.Any(x => x.name == b.name)) return;
            result.bindings.Add(b);
        }

        public static string San(string s)
        {
            var sb = new StringBuilder();
            foreach (var c in s) sb.Append(char.IsLetterOrDigit(c) && c < 128 ? c : '_');
            return sb.ToString();
        }

        public static string PropLabel(string s) => (s ?? "").Replace("\"", "'");
    }

    /// 1 つの HLSL 関数の本体を組み立てる（ノードを依存順に展開）
    public class BNFunc
    {
        public readonly BNCompileContext ctx;
        public readonly bool vertex;
        readonly StringBuilder sb = new StringBuilder();
        readonly Dictionary<string, string> vars = new Dictionary<string, string>();
        readonly Dictionary<string, BNType> varTypes = new Dictionary<string, BNType>();
        readonly HashSet<string> done = new HashSet<string>();
        readonly HashSet<string> active = new HashSet<string>();
        int tmp;

        public BNNodeData N;
        public BNNodeDef D;

        public BNFunc(BNCompileContext ctx, bool vertex)
        {
            this.ctx = ctx;
            this.vertex = vertex;
        }

        public string Body => sb.ToString();
        public string Id => BNCompileContext.San(N.id);
        public string Label => string.IsNullOrEmpty(N.label) ? D.Label(BNLang.Ja) : N.label;

        public static string HType(BNType t)
        {
            switch (t)
            {
                case BNType.Vector: return "float3";
                case BNType.Color: return "float4";
                case BNType.Shader: return "BNClosure";
                default: return "float";
            }
        }

        public static string Zero(BNType t)
        {
            switch (t)
            {
                case BNType.Vector: return "float3(0.0, 0.0, 0.0)";
                case BNType.Color: return "float4(0.0, 0.0, 0.0, 1.0)";
                case BNType.Shader: return "bn_cl_zero()";
                default: return "0.0";
            }
        }

        /// 型変換（Blender の暗黙変換と同じ）。変換できなければ null
        public static string Convert(string e, BNType from, BNType to)
        {
            if (from == to) return e;
            switch (to)
            {
                case BNType.Float:
                    if (from == BNType.Vector) return $"bn_v2f({e})";
                    if (from == BNType.Color) return $"bn_c2f({e})";
                    return null;
                case BNType.Vector:
                    if (from == BNType.Float) return $"bn_f2v({e})";
                    if (from == BNType.Color) return $"({e}).rgb";
                    return null;
                case BNType.Color:
                    if (from == BNType.Float) return $"bn_f2c({e})";
                    if (from == BNType.Vector) return $"bn_v2c({e})";
                    return null;
                case BNType.Shader:
                    if (from == BNType.Float) return $"bn_color_to_closure(L, bn_f2v({e}))";
                    if (from == BNType.Vector) return $"bn_color_to_closure(L, {e})";
                    if (from == BNType.Color) return $"bn_color_to_closure(L, ({e}).rgb)";
                    return null;
            }
            return null;
        }

        public void Line(string code) { sb.Append("    ").AppendLine(code); }
        public void Warn(string msg) { if (!ctx.result.warnings.Contains(msg)) ctx.result.warnings.Add(msg); }
        public void Error(string msg) { if (!ctx.result.errors.Contains(msg)) ctx.result.errors.Add(msg); }

        // ---- グラフの評価 -------------------------------------------------------
        /// 指定ノードの出力を want 型の式として得る
        public string Eval(BNNodeData n, string socket, BNType want)
        {
            var bk = ctx.Baked(n.id, socket);
            if (bk != null) return Convert(BakedSample(bk), bk.output.type, want);
            if (!Ensure(n)) return null;
            var key = n.id + "|" + socket;
            if (!vars.TryGetValue(key, out var v)) return null;
            return Convert(v, varTypes[key], want);
        }

        /// 焼き込んだテクスチャを UV0 で読む（同じ関数の中では 1 回だけ）
        string BakedSample(BNCompileContext.BakedSource b)
        {
            var key = "#bake|" + b.tex;
            if (vars.TryGetValue(key, out var cached)) return cached;
            if (ctx.Declare(b.tex, $"Texture2D {b.tex}; SamplerState sampler{b.tex};"))
            {
                var label = BNCompileContext.PropLabel((BNLang.Ja ? "焼き込み " : "Baked ") + b.frame.id + " " + b.output.node + "." + b.output.socket);
                ctx.hiddenProps.Add($"[HideInInspector][NoScaleOffset] {b.tex} (\"{label}\", 2D) = \"white\" {{}}");
                ctx.AddBinding(new BNBinding { name = b.tex, kind = BNBindKind.Texture, nodeId = b.frame.id, key = BNFrameBake.BindingKey(b.output), label = label });
            }
            var name = "bk" + b.tex;
            var s = vertex ? $"{b.tex}.SampleLevel(sampler{b.tex}, IN.uv0, 0.0)" : $"{b.tex}.Sample(sampler{b.tex}, IN.uv0)";
            Line($"// {(BNLang.Ja ? "焼き込み" : "Baked")} ({b.frame.id}: {b.output.node}.{b.output.socket})");
            Line($"float4 {name} = {s};");
            var e = b.output.type == BNType.Float ? name + ".r" : name;
            vars[key] = e;
            return e;
        }

        bool Ensure(BNNodeData n)
        {
            if (done.Contains(n.id)) return true;
            if (active.Contains(n.id))
            {
                Error(BNLang.Ja ? "ノードの接続が循環しています" : "Node links form a cycle");
                return false;
            }
            var d = BNLibrary.Get(n.type);
            if (d == null || d.emit == null)
            {
                Error((BNLang.Ja ? "未対応のノード: " : "Unsupported node: ") + n.type);
                return false;
            }
            active.Add(n.id);
            var saveN = N; var saveD = D;
            N = n; D = d;
            sb.Append("    // ").Append(d.en).Append(" (").Append(n.id).AppendLine(")");
            d.emit(this, n);
            N = saveN; D = saveD;
            active.Remove(n.id);
            done.Add(n.id);
            return true;
        }

        /// 任意のノードの入力ソケットを評価（出力ノード用）
        public string EvalInput(BNNodeData n, string socket, BNType want)
        {
            var saveN = N; var saveD = D;
            N = n; D = BNLibrary.Get(n.type);
            var e = InAs(socket, want);
            N = saveN; D = saveD;
            return e;
        }

        // ---- エミッター用の入力 ------------------------------------------------
        public bool Linked(string socket) => ctx.LinkTo(N.id, socket) != null;
        public bool OutLinked(string socket) => ctx.OutputLinked(N.id, socket);
        public bool Enabled(string socket) => D.IsInputEnabled(N, socket);

        public string In(string socket)
        {
            var s = D.Input(socket);
            if (s == null) throw new ArgumentException(D.type + " has no input " + socket);
            return InAs(socket, s.type);
        }
        public string InF(string socket) => InAs(socket, BNType.Float);
        public string InV(string socket) => InAs(socket, BNType.Vector);
        public string InC(string socket) => InAs(socket, BNType.Color);
        public string InS(string socket) => InAs(socket, BNType.Shader);
        /// 無効なソケットは fallback を使う
        public string InOr(string socket, BNType t, string fallback) => Enabled(socket) ? InAs(socket, t) : fallback;

        /// 未接続で、値が定数として埋め込まれるソケットが 0 なら 0、1 なら 1（ベクトルは全成分）。それ以外は -1。
        /// Mix 系で使わない側を評価しない（上流のノードごと出力しない）のに使う。接続されたもの・マテリアルのプロパティは対象外
        public int InlineConst01(string socket)
        {
            if (!ctx.inlineConstants || Linked(socket) || !Enabled(socket)) return -1;
            var s = D.Input(socket);
            if (s == null || s.implicitDefault != null || s.type == BNType.Shader) return -1;
            var v = BNFormat.ParseArr(N.GetInput(s.id), s.def.Length, s.def);
            if (v.All(x => x == 0f)) return 0;
            if (v.All(x => x == 1f)) return 1;
            return -1;
        }

        public string InAs(string socket, BNType want)
        {
            var s = D.Input(socket);
            var l = ctx.LinkTo(N.id, socket);
            if (l != null)
            {
                var src = ctx.Node(l.fromNode);
                var saveN = N; var saveD = D;
                var e = Eval(src, l.fromSocket, want);
                N = saveN; D = saveD;
                if (e != null && want == BNType.Shader && ctx.OutputType(src, l.fromSocket, 0) != BNType.Shader)
                {
                    // 色 → シェーダーは放射。ただしシェーダーをRGBに を経由した色（トゥーンなど）は照明済みの色なので、
                    // Meta ではアルベドとして渡し、ライトマッパーの放射にはしない
                    if (ctx.UpstreamHas(src, "ShaderNodeShaderToRGB")) e = e.Replace("bn_color_to_closure(L, ", "bn_lit_color_to_closure(L, ");
                    else ctx.result.hasEmission = true;
                }
                if (e != null) return e;
            }
            return Unlinked(s, want);
        }

        string Unlinked(BNSocketDef s, BNType want)
        {
            if (s.type == BNType.Shader) return Convert(Zero(BNType.Shader), BNType.Shader, want) ?? Zero(want);
            if (s.implicitDefault != null)
            {
                string e; BNType t = BNType.Vector;
                switch (s.implicitDefault)
                {
                    case "N": e = "IN.N"; break;
                    case "T": e = "IN.T"; break;
                    case "P": e = "IN.P"; break;
                    case "UV": e = "float3(IN.uv0, 0.0)"; break;
                    case "GEN": e = "bn_generated(IN)"; ctx.UsesObjectSpace(Label + (BNLang.Ja ? "（未接続の生成座標）" : " (implicit Generated)")); break;
                    default: e = Zero(s.type); t = s.type; break;
                }
                return Convert(e, t, want) ?? Zero(want);
            }
            var v = SocketValue(N, s);
            return Convert(v, s.type, want) ?? Zero(want);
        }

        /// 未接続ソケットの値（定数 or 非表示のマテリアルプロパティ）
        string SocketValue(BNNodeData n, BNSocketDef s)
        {
            var vals = BNFormat.ParseArr(n.GetInput(s.id), s.def.Length, s.def);
            if (ctx.inlineConstants) return Literal(s.type, vals);
            var name = "_" + Id + "_" + BNCompileContext.San(s.id);
            DeclareVectorUniform(name, s.type, vals, n.id, s.id);
            if (s.type == BNType.Vector) return name + ".xyz";
            return name;
        }

        public void DeclareVectorUniform(string name, BNType type, float[] vals, string nodeId, string key)
        {
            if (type == BNType.Float)
            {
                if (ctx.Declare(name, $"float {name};"))
                {
                    ctx.hiddenProps.Add($"[HideInInspector] {name} (\"{nodeId} {BNCompileContext.PropLabel(key)}\", Float) = {BNFormat.H(vals[0])}");
                    ctx.AddBinding(new BNBinding { name = name, kind = BNBindKind.Float, nodeId = nodeId, key = key });
                }
            }
            else
            {
                if (ctx.Declare(name, $"float4 {name};"))
                {
                    float w = vals.Length > 3 ? vals[3] : (type == BNType.Color ? 1f : 0f);
                    ctx.hiddenProps.Add($"[HideInInspector] {name} (\"{nodeId} {BNCompileContext.PropLabel(key)}\", Vector) = ({BNFormat.H(vals[0])}, {BNFormat.H(vals[1])}, {BNFormat.H(vals[2])}, {BNFormat.H(w)})");
                    ctx.AddBinding(new BNBinding { name = name, kind = BNBindKind.Vector, nodeId = nodeId, key = key });
                }
            }
        }

        public static string Literal(BNType t, float[] v)
        {
            switch (t)
            {
                case BNType.Vector: return $"float3({BNFormat.H(v[0])}, {BNFormat.H(v[1])}, {BNFormat.H(v[2])})";
                case BNType.Color: return $"float4({BNFormat.H(v[0])}, {BNFormat.H(v[1])}, {BNFormat.H(v[2])}, {BNFormat.H(v.Length > 3 ? v[3] : 1f)})";
                case BNType.Shader: return "bn_cl_zero()";
                default: return BNFormat.H(v[0]);
            }
        }

        // ---- エミッター用の出力 ------------------------------------------------
        public string VarName(string socket) => "n" + Id + "_" + BNCompileContext.San(socket);

        public void Out(string socket, string expr)
        {
            var s = D.Output(socket);
            OutT(socket, s != null ? s.type : BNType.Float, expr);
        }

        public void OutT(string socket, BNType t, string expr)
        {
            var name = VarName(socket);
            Line($"{HType(t)} {name} = {expr};");
            Register(socket, t, name);
        }

        /// out 引数などで使う未初期化の変数を宣言
        public string Decl(string socket)
        {
            var s = D.Output(socket);
            var t = s != null ? s.type : BNType.Float;
            var name = VarName(socket);
            Line($"{HType(t)} {name};");
            Register(socket, t, name);
            return name;
        }

        public void Register(string socket, BNType t, string expr)
        {
            vars[N.id + "|" + socket] = expr;
            varTypes[N.id + "|" + socket] = t;
        }

        public string Tmp(string hlslType, string expr)
        {
            var name = "t" + Id + "_" + (tmp++);
            Line($"{hlslType} {name} = {expr};");
            return name;
        }

        // ---- プロパティ --------------------------------------------------------
        public string Prop(string key)
        {
            var p = D.Prop(key);
            return N.GetProp(key, p != null ? p.def : "");
        }
        public bool PropBool(string key) => Prop(key) == "1";
        public int PropInt(string key)
        {
            var raw = Prop(key);
            if (BNFormat.TryParseI(raw, out var value)) return value;
            BNFormat.TryParseI(D.Prop(key)?.def, out var fallback);
            Warn($"{D.en} ({N.id}): {key} = '{raw}' → {fallback}");
            return fallback;
        }
        public float PropFloat(string key) => BNFormat.ParseF(Prop(key));
        public int PropIndex(string key, params string[] table)
        {
            int i = Array.IndexOf(table, Prop(key));
            return i < 0 ? 0 : i;
        }
        public string B(bool b) => b ? "true" : "false";
    }

    /// シェーダーファイル全体の組み立て
    public static class BNShaderGen
    {
        /// シェーダーライブラリ（Shaders/*.cginc）と生成コードの組み合わせの版数。生成した .shader の先頭に書く。
        /// .cginc の構造体のフィールドや関数の引数を変えて、古い生成コードがそのままではコンパイルできなくなるときに上げる。
        /// 起動時にこれより古い（または版数のない）ノードシェーダーは自動で作り直す（BNStaleShaderUpdater）
        ///   1: 版数なし（BNPrincipled に Subsurface・薄膜・拡散の粗さなどが増える前の生成コードを含む）
        ///   2: BNPrincipled をゼロで初期化してから値を入れる
        ///   3: 旧名 BlenderPort から Noodle Shader（VPM パッケージ）へ。インクルードのパスと CustomEditor の名前空間が変わる
        public const int LibraryVersion = 3;

        public static string ExposedName(BNNodeData n, string fallback)
        {
            var s = n.propertyName;
            if (string.IsNullOrEmpty(s)) return fallback;
            s = BNCompileContext.San(s);
            if (!s.StartsWith("_")) s = "_" + s;
            return s;
        }

        /// EEVEE で使われるマテリアル出力（アクティブ優先）
        public static BNNodeData ActiveOutput(BNGraph g)
        {
            var outs = g.nodes.Where(n => n.type == "ShaderNodeOutputMaterial" && n.GetProp("target", "ALL") != "CYCLES").ToList();
            return outs.FirstOrDefault(n => n.GetProp("is_active_output", "0") == "1") ?? outs.FirstOrDefault();
        }

        public static BNNodeData OutlineOutput(BNGraph g) => g.nodes.FirstOrDefault(n => n.type == "BNOutlineOutput");
        public static BNNodeData AOOutput(BNGraph g) => g.nodes.FirstOrDefault(n => n.type == "BNAOOutput");

        public static string FallbackTag(BNSettings st)
        {
            if (!string.IsNullOrEmpty(st.vrcFallback) && st.vrcFallback != "Auto") return st.vrcFallback;
            string t = "Toon";
            if (st.renderMethod == BNRenderMethod.AlphaClip || st.renderMethod == BNRenderMethod.Dithered) t += "Cutout";
            else if (st.renderMethod == BNRenderMethod.Blended) t += "Transparent";
            if (st.cull == UnityEngine.Rendering.CullMode.Off) t += "DoubleSided";
            return t;
        }

        public static BNCompileResult Generate(BNGraph g, string shaderName, string includeDir)
        {
            var r = new BNCompileResult();
            var ctx = new BNCompileContext(g, r);
            ctx.PrepareBaked();
            var st = g.settings;
            bool ja = BNLang.Ja;

            // ---- サーフェス
            var surf = new BNFunc(ctx, false);
            string surfExpr = "bn_cl_zero()";
            var outNode = ActiveOutput(g);

            // AO 出力: 間接光・反射に掛ける値を、クロージャの計算より前に L に入れておく
            var aoNode = AOOutput(g);
            if (aoNode != null)
            {
                var ao = surf.EvalInput(aoNode, "AO", BNType.Float);
                var direct = surf.EvalInput(aoNode, "Direct Light", BNType.Float);
                surf.Line($"L.ao = saturate({ao});");
                int mode = Math.Max(0, Array.IndexOf(new[] { "AUTO", "SAME", "OFF" }, aoNode.GetProp("specular_mode", "AUTO")));
                surf.Line($"L.specAOMode = {mode}.0;");
                if (ctx.LinkTo(aoNode.id, "Bent Normal") != null)
                    surf.Line($"L.bentN = bn_shading_normal(IN, {surf.EvalInput(aoNode, "Bent Normal", BNType.Vector)});");
                surf.Line($"L.color *= lerp(1.0, L.ao, saturate({direct}));");
            }

            if (outNode == null) r.warnings.Add(ja ? "マテリアル出力ノードがありません（黒になります）" : "No Material Output node (renders black)");
            else
            {
                bool hasSurface = ctx.LinkTo(outNode.id, "Surface") != null;
                bool hasVolume = ctx.LinkTo(outNode.id, "Volume") != null;
                surfExpr = surf.EvalInput(outNode, "Surface", BNType.Shader);
                if (hasVolume)
                {
                    // ボリューム: 面で近似（色 = 散乱係数、透過 = 吸収係数のクロージャ）。厚みはマテリアル出力の「厚み」（未接続なら 1）
                    var vol = surf.EvalInput(outNode, "Volume", BNType.Shader);
                    var thick = ctx.LinkTo(outNode.id, "Thickness") != null ? surf.EvalInput(outNode, "Thickness", BNType.Float) : "1.0";
                    if (!hasSurface) surfExpr = "bn_cl_transparent(float3(1.0, 1.0, 1.0))";
                    surfExpr = $"bn_apply_volume(IN, L, {surfExpr}, {vol}, {thick})";
                    if (st.renderMethod != BNRenderMethod.Blended)
                        r.warnings.Add(ja ? "ボリュームは透けて見えるので、レンダーメソッドを「ブレンド」にしてください" : "Volume needs the Blended render method");
                }
                if (ctx.LinkTo(outNode.id, "Displacement") != null) r.warnings.Add(ja ? "ディスプレイスメントには対応していません（無視されます）" : "Displacement is not supported (ignored)");
            }

            // ---- アウトライン
            var outline = OutlineOutput(g);
            bool hasOutline = outline != null && st.outlineEnabled;
            r.hasOutline = hasOutline;
            BNFunc ow = null, oc = null;
            string owExpr = "0.0", ocExpr = "float4(0.0, 0.0, 0.0, 1.0)";
            if (hasOutline)
            {
                ow = new BNFunc(ctx, true);
                owExpr = ow.EvalInput(outline, "Width", BNType.Float);
                oc = new BNFunc(ctx, false);
                ocExpr = oc.EvalInput(outline, "Color", BNType.Color);
            }

            // ---- 本文
            var sb = new StringBuilder();
            var graphPath = AssetDatabase.GetAssetPath(g);
            sb.AppendLine("// 自動生成: Noodle Shader — このファイルは直接編集しないでください");
            sb.AppendLine(BNBuild.PathHeader + graphPath);
            sb.AppendLine(BNBuild.GuidHeader + AssetDatabase.AssetPathToGUID(graphPath));
            sb.AppendLine(BNBuild.LibVersionHeader + LibraryVersion);
            bool lil = ctx.HasFeature("LIL");
            // 出力につながっていない・焼き込み済みで関数を呼ばないときも書く（書かないと BNLilRebuild が起動のたびに作り直す）
            if (lil || BNLilNodes.UsesLil(g)) sb.AppendLine(BNLilNodes.Header + BNLilToon.Stamp);
            sb.AppendLine($"Shader \"{shaderName}\"");
            sb.AppendLine("{");
            sb.AppendLine("    Properties");
            sb.AppendLine("    {");
            foreach (var p in ctx.exposedProps) sb.AppendLine("        " + p);
            sb.AppendLine();
            sb.AppendLine("        [Header(Blender Port)]");
            if (st.renderMethod == BNRenderMethod.AlphaClip)
                sb.AppendLine($"        _Cutoff (\"{(ja ? "クリップのしきい値" : "Clip Threshold")}\", Range(0, 1)) = {BNFormat.H(st.alphaClip)}");
            else
                sb.AppendLine($"        [HideInInspector] _Cutoff (\"Clip Threshold\", Range(0, 1)) = {BNFormat.H(st.alphaClip)}");
            if (hasOutline)
                sb.AppendLine($"        _BN_OutlineScale (\"{(ja ? "アウトライン幅の倍率" : "Outline Width Scale")}\", Float) = 1");
            else
                sb.AppendLine("        [HideInInspector] _BN_OutlineScale (\"Outline Width Scale\", Float) = 1");
            // 定数ロック中は、定数にした設定（LockedGlobals）をインスペクターに出さない（値はマテリアルに残るので解除すると戻る）
            string lk = st.lockConstants ? "[HideInInspector] " : "";
            sb.AppendLine($"        {lk}[Enum(World,0,Auto,1,Cubemap,2)] _BN_EnvMode (\"{(ja ? "環境光 (World / 暗いときキューブマップ / キューブマップ)" : "Environment (World / Auto / Cubemap)")}\", Float) = 1");
            sb.AppendLine($"        [NoScaleOffset] _BN_EnvCube (\"{(ja ? "環境キューブマップ（Blender のワールドの代わり）" : "Environment Cubemap")}\", Cube) = \"\" {{}}");
            sb.AppendLine($"        _BN_EnvIntensity (\"{(ja ? "キューブマップの強さ" : "Cubemap Intensity")}\", Float) = 1");
            sb.AppendLine($"        _BN_EnvRotation (\"{(ja ? "キューブマップの回転" : "Cubemap Rotation")}\", Range(0, 360)) = 0");
            sb.AppendLine($"        _BN_EnvAutoThreshold (\"{(ja ? "Auto: 暗いワールドとみなす明るさ" : "Auto: Dark World Threshold")}\", Range(0.001, 0.5)) = 0.05");
            sb.AppendLine($"        _BN_LightMin (\"{(ja ? "ライトの明るさの下限" : "Light Min")}\", Range(0, 1)) = 0.05");
            sb.AppendLine($"        _BN_LightMax (\"{(ja ? "ライトの明るさの上限（受ける光の合計）" : "Light Max (total received)")}\", Range(0, 10)) = 1");
            sb.AppendLine($"        {lk}[ToggleUI] _BN_LimitReflection (\"{(ja ? "反射にも明るさの上限をかける" : "Limit Reflections Too")}\", Float) = 1");
            if (st.additionalLights && st.renderMethod != BNRenderMethod.Blended)
                sb.AppendLine($"        {lk}[Enum(Add,0,Max,4)] _BN_AddLightMode (\"{(ja ? "追加ライトの合成 (Add 加算 / Max 明るい方)" : "Additional Lights (Add / Max)")}\", Float) = 4");
            else
                sb.AppendLine("        [HideInInspector] _BN_AddLightMode (\"Additional Lights\", Float) = 0");
            if (st.lightmapSupport)
            {
                sb.AppendLine($"        _BN_LightmapIntensity (\"{(ja ? "ライトマップの強さ" : "Lightmap Intensity")}\", Range(0, 4)) = 1");
                sb.AppendLine($"        {lk}[ToggleUI] _BN_LightmapBypassClamp (\"{(ja ? "ライトマップには明るさの上限をかけない" : "Lightmap Bypasses Light Max")}\", Float) = 1");
                sb.AppendLine($"        {lk}_BN_LightmapSpecular (\"{(ja ? "指向性ライトマップのハイライト" : "Directional Lightmap Specular")}\", Range(0, 1)) = 0");
                sb.AppendLine($"        {lk}_BN_SpecOcclusion (\"{(ja ? "鏡面オクルージョン（地平線・ライトマップ）" : "Specular Occlusion")}\", Range(0, 1)) = 1");
                // ライトマップをマテリアルのテクスチャから読む（区間ごとにベイクしたライトマップをマテリアルに持たせる。BNBakedLightmap で設定できる）
                sb.AppendLine($"        [Toggle(BN_BAKED_LM_TEX)] _BN_BakedLMTex (\"{(ja ? "ライトマップをテクスチャから読む" : "Lightmap From Texture")}\", Float) = 0");
                sb.AppendLine($"        _BN_BakedLM (\"{(ja ? "ライトマップ（Tiling / Offset = Renderer.lightmapScaleOffset）" : "Lightmap (Tiling / Offset = lightmapScaleOffset)")}\", 2D) = \"black\" {{}}");
                sb.AppendLine($"        [Toggle(BN_BAKED_LM_DIR)] _BN_BakedLMDirOn (\"{(ja ? "指向性ライトマップを使う" : "Use Directional Lightmap")}\", Float) = 0");
                sb.AppendLine($"        [NoScaleOffset] _BN_BakedLMDir (\"{(ja ? "指向性ライトマップ" : "Directional Lightmap")}\", 2D) = \"gray\" {{}}");
                sb.AppendLine($"        [Enum(IncludesDirect,0,IndirectOnly,1)] _BN_BakedLMDirect (\"{(ja ? "ライトマップの太陽（直接光を含む / 間接光だけ）" : "Lightmap Sun (Includes Direct / Indirect Only)")}\", Float) = 0");
            }
            else
            {
                sb.AppendLine("        [HideInInspector] _BN_LightmapIntensity (\"Lightmap Intensity\", Float) = 1");
                sb.AppendLine("        [HideInInspector] _BN_LightmapBypassClamp (\"Lightmap Bypasses Light Max\", Float) = 1");
                sb.AppendLine("        [HideInInspector] _BN_LightmapSpecular (\"Directional Lightmap Specular\", Float) = 0");
                sb.AppendLine($"        {lk}_BN_SpecOcclusion (\"{(ja ? "鏡面オクルージョン（地平線）" : "Specular Occlusion")}\", Range(0, 1)) = 0");
            }
            sb.AppendLine($"        _BN_BoundsMin (\"{(ja ? "生成座標の範囲（最小, Blender 座標）" : "Generated Bounds Min (Blender)")}\", Vector) = (-1, -1, -1, 0)");
            sb.AppendLine($"        _BN_BoundsMax (\"{(ja ? "生成座標の範囲（最大, Blender 座標）" : "Generated Bounds Max (Blender)")}\", Vector) = (1, 1, 1, 0)");
            // VRChat のフォールバック用（ノード側で同じ名前を使っていなければ）
            if (!ctx.IsDeclared("_MainTex")) sb.AppendLine("        [HideInInspector] _MainTex (\"Fallback Texture\", 2D) = \"white\" {}");
            if (!ctx.IsDeclared("_Color")) sb.AppendLine("        [HideInInspector] _Color (\"Fallback Color\", Color) = (1, 1, 1, 1)");
            foreach (var p in ctx.hiddenProps) sb.AppendLine("        " + p);
            sb.AppendLine("    }");
            sb.AppendLine();

            string queue, rtype;
            switch (st.renderMethod)
            {
                case BNRenderMethod.AlphaClip:
                case BNRenderMethod.Dithered: queue = "AlphaTest"; rtype = "TransparentCutout"; break;
                case BNRenderMethod.Blended: queue = "Transparent"; rtype = "Transparent"; break;
                default: queue = "Geometry"; rtype = "Opaque"; break;
            }
            int queueBase = st.renderMethod == BNRenderMethod.Blended ? 3000 : st.renderMethod == BNRenderMethod.Opaque ? 2000 : 2450;
            if (ctx.HasFeature("GRAB") && st.renderMethod != BNRenderMethod.Blended)
            {
                // GrabPass はスカイボックス（2500）より後に描かないと、背景がまだ描かれていない画面をコピーしてしまう
                queue = "Transparent"; queueBase = 3000;
                r.warnings.Add(ja ? "画面の屈折（GrabPass）を使っているので、描画順を Transparent にしました" : "Screen refraction (GrabPass) uses the Transparent queue");
            }
            if (st.queueOffset != 0) queue += (st.queueOffset > 0 ? "+" : "") + st.queueOffset;
            r.renderQueue = queueBase + st.queueOffset;
            string renderDef = st.renderMethod == BNRenderMethod.AlphaClip ? "BN_RENDER_CLIP"
                : st.renderMethod == BNRenderMethod.Dithered ? "BN_RENDER_DITHER"
                : st.renderMethod == BNRenderMethod.Blended ? "BN_RENDER_BLEND" : "BN_RENDER_OPAQUE";
            string cull = st.cull == UnityEngine.Rendering.CullMode.Off ? "Off" : st.cull == UnityEngine.Rendering.CullMode.Front ? "Front" : "Back";
            bool blended = st.renderMethod == BNRenderMethod.Blended;
            var locked = st.lockConstants ? LockedGlobals(g, blended) : null;

            // 静的バッチングされると unity_ObjectToWorld が単位行列になり、オブジェクト座標がずれる
            if (r.objectSpaceUsers.Count == 0 && (BNCompileContext.ReadsObjectSpace(surf.Body + surfExpr)
                || (ow != null && BNCompileContext.ReadsObjectSpace(ow.Body + owExpr)) || (oc != null && BNCompileContext.ReadsObjectSpace(oc.Body + ocExpr))))
                r.objectSpaceUsers.Add(ja ? "オブジェクト座標" : "object space");
            string batching = null;
            switch (st.disableBatching)
            {
                case BNBatching.On: batching = "True"; break;
                case BNBatching.LODFading: batching = "LODFading"; break;
                case BNBatching.Auto:
                    if (r.objectSpaceUsers.Count > 0)
                    {
                        batching = "True";
                        r.warnings.Add((ja ? "オブジェクト座標を使っているのでバッチングを無効にしました（ドローコールが増えます）: "
                                           : "Batching disabled because object space is used: ") + string.Join(", ", r.objectSpaceUsers));
                    }
                    break;
            }
            var tags = new StringBuilder();
            tags.Append($"\"RenderType\"=\"{rtype}\" \"Queue\"=\"{queue}\" \"VRCFallback\"=\"{FallbackTag(st)}\"");
            if (blended) tags.Append(" \"IgnoreProjector\"=\"True\"");
            if (batching != null) tags.Append($" \"DisableBatching\"=\"{batching}\"");
            if (!st.castShadows) tags.Append(" \"ForceNoShadowCasting\"=\"True\"");

            sb.AppendLine("    SubShader");
            sb.AppendLine("    {");
            sb.AppendLine($"        Tags {{ {tags} }}");
            sb.AppendLine();
            sb.AppendLine("        CGINCLUDE");
            sb.AppendLine($"        #define {renderDef} 1");
            if (blended && st.discardInvisible) sb.AppendLine("        #define BN_DISCARD_INVISIBLE 1");
            if (locked != null)
                foreach (var name in LockedGlobalNames) sb.AppendLine($"        #define {name} ({BNFormat.H(locked[name])})");
            foreach (var f in ctx.features) sb.AppendLine($"        #define BN_FEATURE_{f} 1");
            if (st.unrollLoops) sb.AppendLine("        #define BN_UNROLL_LOOPS 1");
            sb.AppendLine("        #include \"UnityCG.cginc\"");
            sb.AppendLine("        #include \"AutoLight.cginc\"");
            sb.AppendLine("        #include \"Lighting.cginc\"");
            sb.AppendLine($"        #include \"{includeDir}/BNLighting.cginc\"");
            sb.AppendLine($"        #include \"{includeDir}/BNProcedural.cginc\"");
            sb.AppendLine($"        #include \"{includeDir}/BNExtra.cginc\"");
            sb.AppendLine();
            foreach (var line in ctx.uniforms.ToString().Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
                sb.AppendLine("        " + line.TrimEnd('\r'));
            sb.AppendLine();
            // lilToon のノードを使ったときだけ、lilToon の include の受け口を足す。
            // ノードの変数の後ろに置き、lilToon 側の変数で $Globals の並びがずれないようにする（使わないグラフの出力は変わらない）
            if (lil)
            {
                sb.Append(BNLilToon.ReceiverCode(BNLilToon.IncludeDir, "        "));
                sb.AppendLine();
            }
            sb.AppendLine("        float4 BN_EvalSurface(BNInput IN, BNLightCtx L)");
            sb.AppendLine("        {");
            AppendBody(sb, surf.Body);
            sb.AppendLine($"            BNClosure bn_surface = {surfExpr};");
            sb.AppendLine("            return bn_shader_to_rgb(bn_surface);");
            sb.AppendLine("        }");
            sb.AppendLine();
            sb.AppendLine("        float BN_EvalOutlineWidth(BNInput IN)");
            sb.AppendLine("        {");
            if (ow != null)
            {
                sb.AppendLine("            BNLightCtx L = bn_light_none(BN_PASSID_OUTLINE);");
                AppendBody(sb, ow.Body);
            }
            sb.AppendLine($"            return max({owExpr}, 0.0);");
            sb.AppendLine("        }");
            sb.AppendLine();
            sb.AppendLine("        float4 BN_EvalOutlineColor(BNInput IN, BNLightCtx L)");
            sb.AppendLine("        {");
            if (oc != null) AppendBody(sb, oc.Body);
            sb.AppendLine($"            return {ocExpr};");
            sb.AppendLine("        }");
            sb.AppendLine("        ENDCG");

            // パスごとの pragma（設定と使っている機能で変える）
            string passPragmas(string pass)
            {
                var p = new StringBuilder();
                string vert = "bn_vert", frag = "bn_frag", mc;
                switch (pass)
                {
                    case "SHADOW": vert = "bn_vert_shadow"; frag = "bn_frag_shadow"; mc = "multi_compile_shadowcaster"; break;
                    case "META": vert = "bn_vert_meta"; frag = "bn_frag_meta"; mc = "shader_feature EDITOR_VISUALIZATION"; break;
                    case "ADD": mc = "multi_compile_fwdadd_fullshadows"; break;
                    default: mc = "multi_compile_fwdbase"; break;
                }
                p.Append("            #pragma target 5.0\n");
                p.Append($"            #pragma vertex {vert}\n");
                p.Append($"            #pragma fragment {frag}\n");
                p.Append($"            #pragma {mc}\n");
                if (st.skipOptimizations) p.Append("            #pragma skip_optimizations d3d11 vulkan\n");
                if (pass == "META") return p.ToString();
                if (pass != "SHADOW") p.Append("            #pragma multi_compile_fog\n");
                p.Append("            #pragma multi_compile_instancing\n");
                if (st.lodCrossFade)
                {
                    p.Append("            #pragma multi_compile _ LOD_FADE_CROSSFADE\n");
                    p.Append("            #pragma instancing_options lodfade\n");   // インスタンスごとのフェード値
                }
                var skip = new List<string>();
                // ライトマップ: 対応するときは FORWARD だけ（DYNAMICLIGHTMAP_ON = Enlighten は使わない）
                // ForwardAdd もシャドウマスクを読む（Mixed のポイント / スポットライトのベイクした影。AutoLight が uv1 から読む）
                // ライトマップをマテリアルのテクスチャから読む（FORWARD だけ。使ったマテリアルの分だけバリアントができる）
                if (st.lightmapSupport && pass == "BASE")
                {
                    p.Append("            #pragma shader_feature_local _ BN_BAKED_LM_TEX\n");
                    p.Append("            #pragma shader_feature_local _ BN_BAKED_LM_DIR\n");
                }
                if (st.lightmapSupport && pass == "BASE") skip.Add("DYNAMICLIGHTMAP_ON");
                else if (st.lightmapSupport && pass == "ADD") skip.AddRange(new[] { "LIGHTMAP_ON", "DYNAMICLIGHTMAP_ON", "DIRLIGHTMAP_COMBINED" });
                else skip.AddRange(new[] { "LIGHTMAP_ON", "DYNAMICLIGHTMAP_ON", "DIRLIGHTMAP_COMBINED", "LIGHTMAP_SHADOW_MIXING", "SHADOWS_SHADOWMASK" });
                if (!st.receiveShadows && pass != "SHADOW") skip.AddRange(new[] { "SHADOWS_SCREEN", "SHADOWS_DEPTH", "SHADOWS_CUBE", "SHADOWS_SOFT" });
                // アウトラインは影を受けない: 影の取得と頂点ライトを省く（BN_OUTLINE_NO_SHADOWS で減衰も 1 にする）
                if (st.outlineNoShadows && pass == "OUTLINE") skip.AddRange(new[] { "SHADOWS_SCREEN", "VERTEXLIGHT_ON" });
                p.Append("            #pragma skip_variants " + string.Join(" ", skip.Distinct()) + "\n");
                return p.ToString();
            }

            string stencil = null;
            if (st.stencilComp != UnityEngine.Rendering.CompareFunction.Always || st.stencilPass != UnityEngine.Rendering.StencilOp.Keep)
                stencil = $"            Stencil {{ Ref {Mathf.Clamp(st.stencilRef, 0, 255)} Comp {ZTestName(st.stencilComp)} Pass {StencilOpName(st.stencilPass)} }}";
            string ztest = st.zTest == UnityEngine.Rendering.CompareFunction.LessEqual ? null : $"            ZTest {ZTestName(st.zTest)}";

            // 屈折（画面のコピー）
            if (ctx.HasFeature("GRAB"))
            {
                sb.AppendLine();
                sb.AppendLine("        GrabPass { \"_BNGrab\" }");
            }

            // ForwardBase
            sb.AppendLine();
            sb.AppendLine("        Pass");
            sb.AppendLine("        {");
            sb.AppendLine("            Name \"FORWARD\"");
            sb.AppendLine("            Tags { \"LightMode\"=\"ForwardBase\" }");
            sb.AppendLine($"            Cull {cull}");
            if (stencil != null) sb.AppendLine(stencil);
            if (ztest != null) sb.AppendLine(ztest);
            if (blended)
            {
                sb.AppendLine("            Blend One OneMinusSrcAlpha");
                sb.AppendLine($"            ZWrite {(st.zWriteWhenBlended ? "On" : "Off")}");
            }
            sb.AppendLine("            CGPROGRAM");
            sb.Append(passPragmas("BASE"));
            sb.AppendLine("            #define BN_PASS_BASE 1");
            sb.AppendLine($"            #include \"{includeDir}/BNPass.cginc\"");
            sb.AppendLine("            ENDCG");
            sb.AppendLine("        }");

            // ForwardAdd
            if (st.additionalLights)
            {
                sb.AppendLine();
                sb.AppendLine("        Pass");
                sb.AppendLine("        {");
                sb.AppendLine("            Name \"FORWARD_DELTA\"");
                sb.AppendLine("            Tags { \"LightMode\"=\"ForwardAdd\" }");
                sb.AppendLine($"            Cull {cull}");
                sb.AppendLine("            Blend One One");
                // 定数ロック中はシェーダー内の判定（_BN_AddLightMode > 0.5）と同じ値で固定する
                string addOp = blended ? "Add" : locked != null ? (locked["_BN_AddLightMode"] > 0.5f ? "Max" : "Add") : "[_BN_AddLightMode]";
                sb.AppendLine($"            BlendOp {addOp}");
                sb.AppendLine("            ZWrite Off");
                if (stencil != null) sb.AppendLine(stencil);
                if (ztest != null) sb.AppendLine(ztest);
                sb.AppendLine("            CGPROGRAM");
                sb.Append(passPragmas("ADD"));
                sb.AppendLine("            #define BN_PASS_ADD 1");
                sb.AppendLine($"            #include \"{includeDir}/BNPass.cginc\"");
                sb.AppendLine("            ENDCG");
                sb.AppendLine("        }");
            }

            // アウトライン
            if (hasOutline)
            {
                sb.AppendLine();
                sb.AppendLine("        Pass");
                sb.AppendLine("        {");
                sb.AppendLine("            Name \"OUTLINE\"");
                sb.AppendLine("            Tags { \"LightMode\"=\"ForwardBase\" }");
                sb.AppendLine("            Cull Front");
                if (stencil != null) sb.AppendLine(stencil);
                sb.AppendLine("            CGPROGRAM");
                sb.Append(passPragmas("OUTLINE"));
                sb.AppendLine("            #define BN_PASS_OUTLINE 1");
                if (st.outlineNoShadows) sb.AppendLine("            #define BN_OUTLINE_NO_SHADOWS 1");
                sb.AppendLine($"            #include \"{includeDir}/BNPass.cginc\"");
                sb.AppendLine("            ENDCG");
                sb.AppendLine("        }");
            }

            // ShadowCaster（深度テクスチャにも使われるので常に出力する）
            sb.AppendLine();
            sb.AppendLine("        Pass");
            sb.AppendLine("        {");
            sb.AppendLine("            Name \"SHADOWCASTER\"");
            sb.AppendLine("            Tags { \"LightMode\"=\"ShadowCaster\" }");
            sb.AppendLine($"            Cull {cull}");
            sb.AppendLine("            CGPROGRAM");
            sb.Append(passPragmas("SHADOW"));
            sb.AppendLine("            #define BN_PASS_SHADOW 1");
            sb.AppendLine($"            #include \"{includeDir}/BNPass.cginc\"");
            sb.AppendLine("            ENDCG");
            sb.AppendLine("        }");

            // Meta（ライトマッパーに色と放射を渡す）
            if (st.lightmapSupport)
            {
                sb.AppendLine();
                sb.AppendLine("        Pass");
                sb.AppendLine("        {");
                sb.AppendLine("            Name \"META\"");
                sb.AppendLine("            Tags { \"LightMode\"=\"Meta\" }");
                sb.AppendLine("            Cull Off");
                sb.AppendLine("            CGPROGRAM");
                sb.Append(passPragmas("META"));
                sb.AppendLine("            #define BN_PASS_META 1");
                sb.AppendLine($"            #include \"{includeDir}/BNPass.cginc\"");
                sb.AppendLine("            ENDCG");
                sb.AppendLine("        }");
            }
            sb.AppendLine("    }");
            if (!string.IsNullOrWhiteSpace(st.fallback)) sb.AppendLine($"    Fallback \"{BNCompileContext.PropLabel(st.fallback.Trim())}\"");
            sb.AppendLine("    CustomEditor \"NoodleShader.NodeEditor.BNMaterialGUI\"");
            sb.AppendLine("}");

            r.code = sb.ToString().Replace("\r\n", "\n");
            return r;
        }

        /// 定数ロック書き出しで #define にするマテリアル共通の設定（分岐を決めるものだけ。強さ・回転・明るさの上限などはマテリアルで変えられるまま）
        static readonly string[] LockedGlobalNames = { "_BN_EnvMode", "_BN_AddLightMode", "_BN_LimitReflection", "_BN_LightmapBypassClamp", "_BN_LightmapSpecular", "_BN_SpecOcclusion" };

        /// 定数にする値: グラフのマテリアルの今の値（プロパティがなければ初期値）
        static Dictionary<string, float> LockedGlobals(BNGraph g, bool blended)
        {
            var st = g.settings;
            var def = new Dictionary<string, float>
            {
                { "_BN_EnvMode", 1f },
                { "_BN_AddLightMode", st.additionalLights && !blended ? 4f : 0f },
                { "_BN_LimitReflection", 1f },
                { "_BN_LightmapBypassClamp", 1f },
                { "_BN_LightmapSpecular", 0f },
                { "_BN_SpecOcclusion", st.lightmapSupport ? 1f : 0f },
            };
            var m = g.material;
            var r = new Dictionary<string, float>();
            foreach (var name in LockedGlobalNames)
                r[name] = m != null && m.HasProperty(name) ? m.GetFloat(name) : def[name];
            // 追加ライトの合成は BlendOp と同じ 2 択にそろえる（0 加算 / 4 明るい方）
            r["_BN_AddLightMode"] = r["_BN_AddLightMode"] > 0.5f ? 4f : 0f;
            return r;
        }

        static string StencilOpName(UnityEngine.Rendering.StencilOp o)
        {
            switch (o)
            {
                case UnityEngine.Rendering.StencilOp.Zero: return "Zero";
                case UnityEngine.Rendering.StencilOp.Replace: return "Replace";
                case UnityEngine.Rendering.StencilOp.IncrementSaturate: return "IncrSat";
                case UnityEngine.Rendering.StencilOp.DecrementSaturate: return "DecrSat";
                case UnityEngine.Rendering.StencilOp.Invert: return "Invert";
                case UnityEngine.Rendering.StencilOp.IncrementWrap: return "IncrWrap";
                case UnityEngine.Rendering.StencilOp.DecrementWrap: return "DecrWrap";
                default: return "Keep";
            }
        }

        static string ZTestName(UnityEngine.Rendering.CompareFunction f)
        {
            switch (f)
            {
                case UnityEngine.Rendering.CompareFunction.Disabled:
                case UnityEngine.Rendering.CompareFunction.Always: return "Always";
                case UnityEngine.Rendering.CompareFunction.Less: return "Less";
                case UnityEngine.Rendering.CompareFunction.Equal: return "Equal";
                case UnityEngine.Rendering.CompareFunction.Greater: return "Greater";
                case UnityEngine.Rendering.CompareFunction.NotEqual: return "NotEqual";
                case UnityEngine.Rendering.CompareFunction.GreaterEqual: return "GEqual";
                case UnityEngine.Rendering.CompareFunction.Never: return "Never";
                default: return "LEqual";
            }
        }

        static void AppendBody(StringBuilder sb, string body)
        {
            foreach (var line in body.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
                sb.Append("        ").AppendLine(line.TrimEnd('\r'));
        }
    }
}
