// Noodle Shader — 結果の焼き込み（フレームの中のノードの結果を UV 空間のテクスチャに焼く）
//   フレームの外へつながる出力 1 つにつき 1 枚のテクスチャを作り、生成するシェーダーではそのテクスチャを UV0 で読む。
//   焼けるもの: UV0 だけで決まる色・数値（手続きテクスチャ・画像・数式・カラー・コンバーターなど）
//   焼けないもの: 位置・法線・カメラ・ライト・時間・頂点カラーで変わるもの、生成 / オブジェクト座標、シェーダー・ベクトルの出力
//   中身が焼いたときから変わったら（ハッシュが違えば）、焼き直すまでは焼き込まずに計算する
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace NoodleShader.NodeEditor
{
    public static class BNFrameBake
    {
        public enum State { Off, NotBaked, Ready, Stale, Invalid }

        static bool Ja => BNLang.Ja;

        public class Output
        {
            public BNNodeData node;
            public string socket;
            public BNType type;
        }

        public class Analysis
        {
            public readonly List<Output> outputs = new List<Output>();
            public readonly List<BNNodeData> used = new List<BNNodeData>();   // 出力の上流にある（焼き込む）ノード
            public readonly List<string> errors = new List<string>();
            public readonly List<string> warnings = new List<string>();
        }

        // ---- マテリアルとの対応 ---------------------------------------------------------
        const string KeyPrefix = "#bake:";
        public static string BindingKey(BNBakedOutput o) => KeyPrefix + o.node + "|" + o.socket;
        public static bool IsBindingKey(string key) => key != null && key.StartsWith(KeyPrefix, StringComparison.Ordinal);

        public static Texture2D BakedTexture(BNGraph g, string frameId, string key)
        {
            var f = g.FindFrame(frameId);
            if (GetState(g, f, out _) != State.Ready) return null;
            foreach (var o in f.baked) if (BindingKey(o) == key) return o.texture;
            return null;
        }

        static string Label(BNNodeData n)
        {
            var d = BNLibrary.Get(n.type);
            return !string.IsNullOrEmpty(n.label) ? n.label : d != null ? d.Label(Ja) : n.type;
        }

        static string SocketLabel(BNNodeData n, string socket)
        {
            var d = BNLibrary.Get(n.type);
            if (d == null) return socket;
            var si = d.Input(socket);
            if (si != null) return d.InputLabel(n, si, Ja);
            var so = d.Output(socket);
            return so != null ? d.OutputLabel(n, so, Ja) : socket;
        }

        // ---- 焼き込めるかの判定 ---------------------------------------------------------
        /// 入力のノードで焼けるもの（UV と定数だけ）
        static readonly HashSet<string> AllowedInputs = new HashSet<string> { "ShaderNodeTexCoord", "ShaderNodeUVMap", "ShaderNodeValue", "ShaderNodeRGB" };
        /// 法線や座標変換を使うもの
        static readonly HashSet<string> Denied = new HashSet<string> { "ShaderNodeNormalMap", "ShaderNodeBump", "ShaderNodeVectorTransform" };

        public static Analysis Analyze(BNGraph g, BNFrameData f)
        {
            var a = new Analysis();
            bool ja = Ja;
            var ctx = new BNCompileContext(g, new BNCompileResult()) { useBaked = false };
            var inside = new HashSet<string>(f.nodes.Where(id => g.Find(id) != null));
            if (inside.Count == 0)
            {
                a.errors.Add(ja ? "フレームにノードがありません" : "The frame has no nodes");
                return a;
            }

            // フレームの外へつながる出力
            var seenOut = new HashSet<string>();
            foreach (var l in g.links)
            {
                if (ctx.LinkTo(l.toNode, l.toSocket) != l) continue;   // 無効・上書きされたリンク
                if (!inside.Contains(l.fromNode) || inside.Contains(l.toNode)) continue;
                if (!seenOut.Add(l.fromNode + "|" + l.fromSocket)) continue;
                var n = g.Find(l.fromNode);
                var t = ctx.OutputType(n, l.fromSocket, 0);
                string where = $"{Label(n)}「{SocketLabel(n, l.fromSocket)}」";
                if (t == BNType.Shader)
                    a.errors.Add(ja ? where + ": シェーダーの出力は焼き込めません（焼き込めるのは色と数値だけです）"
                                    : where + ": shader outputs cannot be baked (only colors and values)");
                else if (t == BNType.Vector)
                    a.errors.Add(ja ? where + ": ベクトルの出力は焼き込めません（焼き込めるのは色と数値だけです）"
                                    : where + ": vector outputs cannot be baked (only colors and values)");
                else a.outputs.Add(new Output { node = n, socket = l.fromSocket, type = t });
            }
            a.outputs.Sort((x, y) =>
            {
                int c = string.CompareOrdinal(x.node.id, y.node.id);
                return c != 0 ? c : string.CompareOrdinal(x.socket, y.socket);
            });
            if (a.outputs.Count == 0 && a.errors.Count == 0)
                a.errors.Add(ja ? "フレームの外へつながっている色・数値の出力がありません" : "No color / value output leaves the frame");

            // 出力の上流をたどる（フレームの中だけで完結していること）
            var visited = new HashSet<string>();
            var stack = new Stack<string>(a.outputs.Select(o => o.node.id));
            while (stack.Count > 0)
            {
                var id = stack.Pop();
                if (!visited.Add(id)) continue;
                var n = g.Find(id);
                var d = n != null ? BNLibrary.Get(n.type) : null;
                if (d == null) continue;
                a.used.Add(n);
                CheckNode(ctx, n, d, a);
                foreach (var s in d.inputs)
                {
                    if (!d.IsInputEnabled(n, s.id)) continue;
                    var l = ctx.LinkTo(id, s.id);
                    string where = $"{Label(n)}「{SocketLabel(n, s.id)}」";
                    if (l != null)
                    {
                        if (inside.Contains(l.fromNode)) stack.Push(l.fromNode);
                        else
                        {
                            var src = g.Find(l.fromNode);
                            a.errors.Add(ja ? $"{where} に、フレームの外から線が入っています（{(src != null ? Label(src) : l.fromNode)}）。つながっているノードもフレームに入れてください"
                                            : $"{where} is linked from outside the frame ({(src != null ? Label(src) : l.fromNode)}). Put that node in the frame too");
                        }
                        continue;
                    }
                    switch (s.implicitDefault)
                    {
                        case "GEN":
                            a.errors.Add(ja ? $"{where} が未接続です（未接続のときは生成座標になり、UV では焼けません）。テクスチャ座標ノードの UV をつないでください"
                                            : $"{where} is unlinked (uses Generated coordinates, which cannot be baked). Link the UV of a Texture Coordinate node");
                            break;
                        case "N":
                        case "T":
                        case "P":
                            a.errors.Add(ja ? $"{where} が未接続です（法線・タンジェント・位置を使うので焼き込めません）"
                                            : $"{where} is unlinked (uses the normal / tangent / position, which cannot be baked)");
                            break;
                    }
                }
            }
            a.used.Sort((x, y) => string.CompareOrdinal(x.id, y.id));
            return a;
        }

        static void CheckNode(BNCompileContext ctx, BNNodeData n, BNNodeDef d, Analysis a)
        {
            bool ja = Ja;
            string label = Label(n);
            if (d.cat == BNCategory.Shader || d.cat == BNCategory.Output || d.cat == BNCategory.Unity)
                a.errors.Add(ja ? $"{label}: シェーダー・出力・Unity 拡張のノードは焼き込めません" : $"{label}: shader / output / Unity nodes cannot be baked");
            else if (d.cat == BNCategory.Input && !AllowedInputs.Contains(n.type))
                a.errors.Add(ja ? $"{label}: 見る向き・位置・ライト・頂点などで変わるので焼き込めません（入力で焼けるのはテクスチャ座標の UV・UVマップ・値・カラーです）"
                                : $"{label}: depends on view / position / lights / vertices (only UV, UV Map, Value and Color inputs can be baked)");
            else if (Denied.Contains(n.type))
                a.errors.Add(ja ? $"{label}: 法線や座標の変換を使うので焼き込めません" : $"{label}: uses normals or space transforms, which cannot be baked");
            else if (BNLilNodes.IsLil(n.type) && BNLilNodes.BakeBlocker(n) is string lilWhy)
                a.errors.Add($"{label}: {lilWhy}");

            switch (n.type)
            {
                case "ShaderNodeTexCoord":
                    foreach (var o in d.outputs)
                        if (o.id != "UV" && ctx.OutputLinked(n.id, o.id))
                            a.errors.Add(ja ? $"{label}: 焼き込めるのは「UV」の出力だけです（「{d.OutputLabel(n, o, true)}」がつながっています）"
                                            : $"{label}: only the UV output can be baked ({o.id} is linked)");
                    break;
                case "ShaderNodeUVMap":
                    if (n.GetProp("uv_map", "UV0") != "UV0")
                        a.errors.Add(ja ? $"{label}: 焼き込めるのは UV0 だけです" : $"{label}: only UV0 can be baked");
                    break;
                case "ShaderNodeTexImage":
                    if (n.GetProp("projection", "FLAT") != "FLAT")
                        a.errors.Add(ja ? $"{label}: 投影が「フラット」のときだけ焼き込めます" : $"{label}: only the Flat projection can be baked");
                    break;
            }
            if (n.exposed)
                a.warnings.Add(ja ? $"{label}: マテリアルのプロパティにした値は、焼き込むとマテリアルやアニメーションで変えられなくなります（変えたら焼き直してください）"
                                  : $"{label}: exposed values are fixed once baked (bake again after changing them)");
        }

        // ---- 状態 ----------------------------------------------------------------------
        /// 焼いたときの中身と所有者のハッシュ。ノードの位置や名前は含めない
        public static string Hash(BNGraph g, BNFrameData f, Analysis a)
        {
            var ctx = new BNCompileContext(g, new BNCompileResult()) { useBaked = false };
            var sb = new StringBuilder();
            sb.Append("bake2|").Append(BNBuild.GraphGuid(g)).Append('|').Append(f.bakeResolution).Append('|').Append(f.bakeHDR ? 1 : 0).Append('\n');
            foreach (var o in a.outputs) sb.Append("out|").Append(o.node.id).Append('|').Append(o.socket).Append('|').Append((int)o.type).Append('\n');
            var ids = new HashSet<string>();
            foreach (var n in a.used)
            {
                ids.Add(n.id);
                var c = n.Clone();
                c.position = Vector2.zero;
                c.label = "";
                c.collapsed = false;
                c.openPanels.Clear();
                c.texture = null;
                sb.Append(JsonUtility.ToJson(c)).Append('\n');
                if (n.texture != null)
                {
                    var p = AssetDatabase.GetAssetPath(n.texture);
                    sb.Append("tex|").Append(AssetDatabase.AssetPathToGUID(p)).Append('|').Append(AssetDatabase.GetAssetDependencyHash(p).ToString()).Append('\n');
                }
            }
            var links = g.links.Where(l => ids.Contains(l.toNode) && ctx.LinkTo(l.toNode, l.toSocket) == l)
                               .Select(l => l.fromNode + "|" + l.fromSocket + "|" + l.toNode + "|" + l.toSocket)
                               .OrderBy(x => x, StringComparer.Ordinal);
            foreach (var l in links) sb.Append("link|").Append(l).Append('\n');
            return Hash128.Compute(sb.ToString()).ToString();
        }

        public static State GetState(BNGraph g, BNFrameData f, out string detail)
        {
            detail = "";
            if (f == null || !f.bake) return State.Off;
            var a = Analyze(g, f);
            if (a.errors.Count > 0)
            {
                detail = a.errors[0] + (a.errors.Count > 1 ? (Ja ? $"（ほか {a.errors.Count - 1} 件）" : $" (+{a.errors.Count - 1})") : "");
                return State.Invalid;
            }
            if (f.baked == null || f.baked.Count == 0 || string.IsNullOrEmpty(f.bakedHash) || f.baked.Any(o => o.texture == null))
                return State.NotBaked;
            // 複製や所有者不明の旧データは、他グラフの画像を使わずに計算する
            if (string.IsNullOrEmpty(f.bakedOwnerGuid) || f.bakedOwnerGuid != BNBuild.GraphGuid(g)) return State.NotBaked;
            if (Hash(g, f, a) != f.bakedHash) return State.Stale;
            detail = Ja ? $"{f.baked.Count} 枚・{f.bakeResolution}px・{(f.bakeHDR ? "16bit EXR" : "8bit PNG")}"
                        : $"{f.baked.Count} texture(s), {f.bakeResolution}px, {(f.bakeHDR ? "16-bit EXR" : "8-bit PNG")}";
            return State.Ready;
        }

        // ---- 焼き込み ------------------------------------------------------------------
        /// 焼いたテクスチャを置くフォルダー（グラフの隣の「<グラフ名>_Bake/<所有者 GUID>」）
        public static string BakeFolder(BNGraph g)
        {
            var path = AssetDatabase.GetAssetPath(g);
            var dir = Path.GetDirectoryName(path).Replace('\\', '/');
            return dir + "/" + g.name + "_Bake/" + BNBuild.GraphGuid(g);
        }

        static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;
            var parent = Path.GetDirectoryName(folder).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        /// 他グラフの保存済み依存関係と、未保存の編集も含めた画像参照は消さない
        static HashSet<string> ReferencedTextures(BNGraph g, BNFrameData f)
        {
            var paths = new HashSet<string>(StringComparer.Ordinal);
            var ownerGuid = BNBuild.GraphGuid(g);
            foreach (var guid in AssetDatabase.FindAssets("t:BNGraph"))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (guid != ownerGuid) paths.UnionWith(AssetDatabase.GetDependencies(path));
                var other = AssetDatabase.LoadAssetAtPath<BNGraph>(path);
                if (other == null) continue;
                if (other != g && other.material != null)
                    foreach (var name in other.material.GetTexturePropertyNames())
                        if (other.material.GetTexture(name) != null) paths.Add(AssetDatabase.GetAssetPath(other.material.GetTexture(name)));
                foreach (var n in other.nodes)
                    if (n.texture != null) paths.Add(AssetDatabase.GetAssetPath(n.texture));
                if (other.frames == null) continue;
                foreach (var frame in other.frames)
                {
                    if ((other == g && frame == f) || frame.baked == null) continue;
                    foreach (var o in frame.baked)
                        if (o.texture != null) paths.Add(AssetDatabase.GetAssetPath(o.texture));
                }
            }
            return paths;
        }

        /// 焼き込み用のシェーダーで読んではいけないもの（UV0 以外の頂点の情報・ライト・時間・カメラ・画面）
        static readonly Regex Forbidden = new Regex(
            @"\bIN\b(?!\.uv0\b)|\bL\b|_Time\b|unity_\w+|_WorldSpace\w*|UNITY_MATRIX_\w+|_ScreenParams|_ProjectionParams|_LightColor0|_BNGrab|_CameraDepthTexture",
            RegexOptions.Compiled);
        static readonly Regex NodeComment = new Regex(@"^\s*// .* \(([^()]+)\)\s*$", RegexOptions.Compiled);

        /// 生成したコードから、焼けないものを読んでいるノードを探す（ノードごとの判定の取りこぼしを防ぐ）
        static List<string> ScanForbidden(BNGraph g, string body, string expr)
        {
            var errors = new List<string>();
            string current = null;
            foreach (var raw in (body + "\n" + expr).Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                var mc = NodeComment.Match(line);
                if (mc.Success) { current = mc.Groups[1].Value; continue; }
                if (line.TrimStart().StartsWith("//")) continue;
                var m = Forbidden.Match(line);
                if (!m.Success) continue;
                var n = current != null ? g.Find(current) : null;
                var label = n != null ? Label(n) : "?";
                var msg = Ja ? $"{label}: 位置・法線・カメラ・ライト・時間などを使っているので焼き込めません（{m.Value}）"
                             : $"{label}: uses position / normal / camera / light / time, which cannot be baked ({m.Value})";
                if (!errors.Contains(msg)) errors.Add(msg);
            }
            return errors;
        }

        /// 今すぐ焼く。成功したら true（log には警告）。失敗したら false（log にエラー）
        public static bool Bake(BNGraph g, BNFrameData f, List<string> log)
        {
            bool ja = Ja;
            if (g == null || f == null) return false;
            var ownerGuid = BNBuild.GraphGuid(g);
            if (string.IsNullOrEmpty(ownerGuid))
            {
                log.Add(ja ? "グラフがアセットとして保存されていません" : "The graph is not saved as an asset");
                return false;
            }
            var a = Analyze(g, f);
            if (a.errors.Count > 0) { log.AddRange(a.errors); return false; }
            int res = Array.IndexOf(BNFrameView.Resolutions, f.bakeResolution) >= 0 ? f.bakeResolution : 1024;

            // ---- 焼き込み用のシェーダー（出力ごとに 1 パス）
            var r = new BNCompileResult();
            var ctx = new BNCompileContext(g, r) { useBaked = false };
            ctx.inlineConstants = true;
            var bodies = new List<string>();
            var exprs = new List<string>();
            foreach (var o in a.outputs)
            {
                var fn = new BNFunc(ctx, false);
                var e = fn.Eval(o.node, o.socket, o.type);
                if (e == null)
                {
                    log.Add((ja ? "出力を計算できませんでした: " : "Failed to evaluate: ") + Label(o.node) + "." + o.socket);
                    return false;
                }
                log.AddRange(ScanForbidden(g, fn.Body, e));
                bodies.Add(fn.Body);
                exprs.Add(o.type == BNType.Float ? $"float4(({e}).xxx, 1.0)" : e);
            }
            if (r.errors.Count > 0) log.AddRange(r.errors);
            if (log.Count > 0) return false;

            var inc = BNBuild.IncludeDir();
            var sb = new StringBuilder();
            sb.AppendLine("// 一時ファイル: Noodle Shader の結果の焼き込み（焼き終わると消えます）");
            sb.AppendLine("Shader \"Hidden/Noodle Shader/FrameBake\"");
            sb.AppendLine("{");
            sb.AppendLine("    Properties");
            sb.AppendLine("    {");
            foreach (var p in ctx.exposedProps) sb.AppendLine("        " + p);
            foreach (var p in ctx.hiddenProps) sb.AppendLine("        " + p);
            sb.AppendLine("    }");
            sb.AppendLine("    SubShader");
            sb.AppendLine("    {");
            sb.AppendLine("        Cull Off ZWrite Off ZTest Always");
            sb.AppendLine("        CGINCLUDE");
            sb.AppendLine("        #define BN_RENDER_OPAQUE 1");
            foreach (var feat in ctx.features) sb.AppendLine($"        #define BN_FEATURE_{feat} 1");
            sb.AppendLine("        #include \"UnityCG.cginc\"");
            sb.AppendLine("        #include \"AutoLight.cginc\"");
            sb.AppendLine("        #include \"Lighting.cginc\"");
            sb.AppendLine($"        #include \"{inc}/BNLighting.cginc\"");
            sb.AppendLine($"        #include \"{inc}/BNProcedural.cginc\"");
            sb.AppendLine($"        #include \"{inc}/BNExtra.cginc\"");
            sb.AppendLine();
            foreach (var line in ctx.uniforms.ToString().Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
                sb.AppendLine("        " + line.TrimEnd('\r'));
            sb.AppendLine();
            // lilToon の関数を呼ぶノードを焼くとき（BNShaderGen.Generate と同じ受け口）
            if (ctx.HasFeature("LIL")) sb.AppendLine(BNLilToon.ReceiverCode(BNLilToon.IncludeDir, "        "));
            sb.AppendLine("        struct bn_bake_v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };");
            sb.AppendLine("        bn_bake_v2f bn_bake_vert(float4 vertex : POSITION, float2 uv : TEXCOORD0)");
            sb.AppendLine("        {");
            sb.AppendLine("            bn_bake_v2f o;");
            sb.AppendLine("            o.pos = UnityObjectToClipPos(vertex);");
            sb.AppendLine("            o.uv = uv;");
            sb.AppendLine("            return o;");
            sb.AppendLine("        }");
            sb.AppendLine("        BNInput bn_bake_input(float2 uv)");
            sb.AppendLine("        {");
            sb.AppendLine("            BNInput IN = (BNInput)0;");
            sb.AppendLine("            IN.uv0 = uv;");
            sb.AppendLine("            IN.N = float3(0.0, 0.0, 1.0); IN.Ng = IN.N; IN.I = IN.N; IN.Nu = float3(0.0, 1.0, 0.0); IN.Vu = IN.Nu;");
            sb.AppendLine("            IN.T = float3(1.0, 0.0, 0.0); IN.Tsign = 1.0; IN.vcol = float4(1.0, 1.0, 1.0, 1.0);");
            sb.AppendLine("            return IN;");
            sb.AppendLine("        }");
            for (int i = 0; i < bodies.Count; i++)
            {
                sb.AppendLine($"        float4 bn_bake_frag{i}(bn_bake_v2f bn_v) : SV_Target");
                sb.AppendLine("        {");
                sb.AppendLine("            BNInput IN = bn_bake_input(bn_v.uv);");
                sb.AppendLine("            BNLightCtx L = bn_light_none(BN_PASSID_OUTLINE);");
                foreach (var line in bodies[i].Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    sb.Append("        ").AppendLine(line.TrimEnd('\r'));
                sb.AppendLine($"            return {exprs[i]};");
                sb.AppendLine("        }");
            }
            sb.AppendLine("        ENDCG");
            for (int i = 0; i < bodies.Count; i++)
            {
                sb.AppendLine("        Pass");
                sb.AppendLine("        {");
                sb.AppendLine("            CGPROGRAM");
                sb.AppendLine("            #pragma target 5.0");
                sb.AppendLine("            #pragma vertex bn_bake_vert");
                sb.AppendLine($"            #pragma fragment bn_bake_frag{i}");
                sb.AppendLine("            ENDCG");
                sb.AppendLine("        }");
            }
            sb.AppendLine("    }");
            sb.AppendLine("}");

            var folder = BakeFolder(g);
            EnsureFolder(folder);
            var tmpPath = folder + "/__BNFrameBake_tmp.shader";
            Material mat = null;
            bool prevAsync = ShaderUtil.allowAsyncCompilation;
            var prevRT = RenderTexture.active;
            var newBaked = new List<BNBakedOutput>();
            try
            {
                File.WriteAllText(tmpPath, sb.ToString().Replace("\r\n", "\n"), new UTF8Encoding(false));
                AssetDatabase.ImportAsset(tmpPath, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                var shader = AssetDatabase.LoadAssetAtPath<Shader>(tmpPath);
                if (shader == null)
                {
                    log.Add(ja ? "焼き込み用のシェーダーを読み込めませんでした" : "Failed to load the bake shader");
                    return false;
                }
                if (ShaderErrors(shader, log)) return false;

                mat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                foreach (var b in r.bindings) BNBuild.ApplyBinding(g, mat, b);

                // 非同期コンパイル中の仮のシェーダー（水色）で焼かないように、同期でコンパイルさせる
                ShaderUtil.allowAsyncCompilation = false;
                for (int i = 0; i < a.outputs.Count; i++)
                {
                    var o = a.outputs[i];
                    EditorUtility.DisplayProgressBar("Noodle Shader", (ja ? "焼き込み中: " : "Baking: ") + Label(o.node), (float)i / a.outputs.Count);
                    var desc = new RenderTextureDescriptor(res, res, RenderTextureFormat.ARGBFloat, 0) { sRGB = false };
                    var rt = RenderTexture.GetTemporary(desc);
                    Graphics.Blit(null, rt, mat, i);
                    if (ShaderErrors(shader, log)) { RenderTexture.ReleaseTemporary(rt); return false; }
                    RenderTexture.active = rt;
                    var tex = new Texture2D(res, res, TextureFormat.RGBAFloat, false, true);
                    tex.ReadPixels(new Rect(0, 0, res, res), 0, 0, false);
                    tex.Apply(false);
                    RenderTexture.active = prevRT;
                    RenderTexture.ReleaseTemporary(rt);
                    try
                    {
                        var saved = Save(tex, o, f, folder, log);
                        if (saved == null) return false;
                        newBaked.Add(new BNBakedOutput { node = o.node.id, socket = o.socket, type = o.type, texture = saved });
                    }
                    finally { UnityEngine.Object.DestroyImmediate(tex); }
                }
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = prevAsync;
                RenderTexture.active = prevRT;
                EditorUtility.ClearProgressBar();
                if (mat != null) UnityEngine.Object.DestroyImmediate(mat);
                if (File.Exists(tmpPath) || AssetDatabase.LoadMainAssetAtPath(tmpPath) != null) AssetDatabase.DeleteAsset(tmpPath);
            }

            // 自分が焼いた不要な画像だけを消す。複製先がまだ参照している画像・旧データは残す
            if (f.bakedOwnerGuid == ownerGuid && f.baked != null)
            {
                var keep = ReferencedTextures(g, f);
                keep.UnionWith(newBaked.Select(o => AssetDatabase.GetAssetPath(o.texture)));
                foreach (var old in f.baked)
                {
                    if (old.texture == null) continue;
                    var p = AssetDatabase.GetAssetPath(old.texture);
                    if (!keep.Contains(p) && p.StartsWith(folder + "/", StringComparison.Ordinal)) AssetDatabase.DeleteAsset(p);
                }
            }

            Undo.RecordObject(g, "Noodle Shader: Bake");
            f.baked = newBaked;
            f.bakedOwnerGuid = ownerGuid;
            f.bakedHash = Hash(g, f, a);
            EditorUtility.SetDirty(g);
            log.AddRange(a.warnings);
            return true;
        }

        static bool ShaderErrors(Shader shader, List<string> log)
        {
            bool any = false;
            foreach (var m in ShaderUtil.GetShaderMessages(shader))
            {
                if (m.severity != UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error) continue;
                log.Add($"{m.message} (line {m.line}, {m.platform})");
                any = true;
            }
            return any;
        }

        static float LinearToSRGB(float c)
        {
            c = Mathf.Clamp01(c);
            return c <= 0.0031308f ? c * 12.92f : 1.055f * (float)Math.Pow(c, 1.0 / 2.4) - 0.055f;
        }

        static byte ToByte(float v) => (byte)Mathf.RoundToInt(Mathf.Clamp01(v) * 255f);

        /// 読み戻した値を PNG / EXR に保存して、テクスチャの設定をする
        static Texture2D Save(Texture2D tex, Output o, BNFrameData f, string folder, List<string> log)
        {
            bool ja = Ja;
            int res = tex.width;
            var data = tex.GetRawTextureData<float>();   // RGBA の順の float（リニア）
            int count = res * res;
            bool outOfRange = false, hasAlpha = false;
            const float eps = 1e-4f;
            for (int k = 0; k < data.Length; k++)
            {
                float v = data[k];
                if (float.IsNaN(v) || float.IsInfinity(v)) data[k] = v = 0f;
                if (v < -eps || v > 1f + eps) outOfRange = true;
                if ((k & 3) == 3 && o.type == BNType.Color && v < 1f - 0.5f / 255f) hasAlpha = true;
            }

            string ext = f.bakeHDR ? "exr" : "png";
            var path = $"{folder}/{BNCompileContext.San(f.id)}_{BNCompileContext.San(o.node.id)}_{BNCompileContext.San(o.socket)}.{ext}";
            byte[] bytes;
            if (f.bakeHDR) bytes = tex.EncodeToEXR(Texture2D.EXRFlags.CompressZIP);
            else
            {
                var px = new Color32[count];
                for (int k = 0; k < count; k++)
                {
                    int i = k * 4;
                    if (o.type == BNType.Float)
                    {
                        byte b = ToByte(data[i]);
                        px[k] = new Color32(b, b, b, 255);
                    }
                    else px[k] = new Color32(ToByte(LinearToSRGB(data[i])), ToByte(LinearToSRGB(data[i + 1])), ToByte(LinearToSRGB(data[i + 2])), ToByte(data[i + 3]));
                }
                var t8 = new Texture2D(res, res, TextureFormat.RGBA32, false, false);
                try
                {
                    t8.SetPixels32(px);
                    bytes = t8.EncodeToPNG();
                }
                finally { UnityEngine.Object.DestroyImmediate(t8); }
                if (outOfRange)
                    log.Add(ja ? $"{Label(o.node)}「{SocketLabel(o.node, o.socket)}」: 0〜1 の外の値を切り詰めました（16bit (EXR) にすると保てます）"
                               : $"{Label(o.node)} {o.socket}: values outside 0-1 were clamped (use 16-bit EXR to keep them)");
            }
            if (bytes == null || bytes.Length == 0)
            {
                log.Add((ja ? "画像に変換できませんでした: " : "Failed to encode: ") + path);
                return null;
            }
            File.WriteAllBytes(path, bytes);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);

            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti != null)
            {
                var ts = new TextureImporterSettings();
                ti.ReadTextureSettings(ts);
                if (o.type == BNType.Float)
                {
                    ts.textureType = TextureImporterType.SingleChannel;
                    ts.singleChannelComponent = TextureImporterSingleChannelComponent.Red;
                    ts.alphaSource = TextureImporterAlphaSource.None;
                    ts.sRGBTexture = false;
                }
                else
                {
                    ts.textureType = TextureImporterType.Default;
                    ts.sRGBTexture = !f.bakeHDR;   // PNG は sRGB で保存、EXR はリニア
                    ts.alphaSource = hasAlpha ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
                    ts.alphaIsTransparency = false;
                }
                ts.mipmapEnabled = true;
                ts.wrapMode = TextureWrapMode.Repeat;
                ti.SetTextureSettings(ts);
                ti.maxTextureSize = Math.Max(res, 32);
                ti.textureCompression = f.bakeHDR ? TextureImporterCompression.Uncompressed : TextureImporterCompression.CompressedHQ;
                // EXR は半精度のまま使う（自動の形式だと 8bit や BC6H（アルファなし）になることがある）
                var pc = ti.GetPlatformTextureSettings("Standalone");
                pc.overridden = f.bakeHDR;
                pc.maxTextureSize = Math.Max(res, 32);
                if (f.bakeHDR) pc.format = o.type == BNType.Float ? TextureImporterFormat.RHalf : TextureImporterFormat.RGBAHalf;
                ti.SetPlatformTextureSettings(pc);
                ti.SaveAndReimport();
            }
            var t = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (t == null) log.Add((ja ? "焼いたテクスチャを読み込めませんでした: " : "Failed to load the baked texture: ") + path);
            return t;
        }
    }
}
