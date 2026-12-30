// lilToon 関数ラップノードの検証。Unity 2022.3 の検証用プロジェクトで Assets/Editor に置き、-executeMethod で実行する。
//   NoodleShader.NodeEditor.BNLilToonTests.Run        lilToon を入れたプロジェクト用
//   NoodleShader.NodeEditor.BNLilToonTests.RunNoLil   lilToon を入れていないプロジェクト用
//   結果は -lilOut <ファイル>（既定は Logs/BNLilToonTests.txt）に書き、失敗があれば終了コード 1
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace NoodleShader.NodeEditor
{
    public static class BNLilToonTests
    {
        const string Folder = "Assets/BNLilToonTests";
        static readonly StringBuilder log = new StringBuilder();
        static int failures;
        static string outPath = "Logs/BNLilToonTests.txt";

        static void W(string s) { log.AppendLine(s); Directory.CreateDirectory(Path.GetDirectoryName(outPath)); File.WriteAllText(outPath, log.ToString()); }
        static void Check(bool ok, string what) { if (!ok) failures++; W((ok ? "OK   " : "FAIL ") + what); }

        static void Begin()
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++) if (args[i] == "-lilOut") outPath = args[i + 1];
            BNLang.Ja = true;
            PlayerSettings.colorSpace = ColorSpace.Linear;
            if (AssetDatabase.IsValidFolder(Folder)) AssetDatabase.DeleteAsset(Folder);
            AssetDatabase.CreateFolder("Assets", "BNLilToonTests");
        }

        static void End()
        {
            W(failures == 0 ? "ALL OK" : $"{failures} FAILURE(S)");
            if (Application.isBatchMode) EditorApplication.Exit(failures == 0 ? 0 : 1);
        }

        public static void Run()
        {
            Begin();
            try
            {
                ScannerTests();
                ScanReport();
                ManifestTests();
                GraphTests();
                GenericTests();
                BakeTests();
                RenderTests();
                ConvertTests();
            }
            catch (Exception e) { Check(false, "例外 " + e); }
            End();
        }

        public static void RunNoLil()
        {
            Begin();
            try
            {
                Check(!BNLilToon.Installed, "lilToon が見つからない");
                Check(BNLilToon.Report().Contains("lilToon が見つかりません"), "報告の文言: " + BNLilToon.Report());
                var g = NewGraph("NoLil");
                var gray = AddNode(g, "LilToonGray");
                var emi = AddNode(g, "ShaderNodeEmission");
                var output = AddNode(g, "ShaderNodeOutputMaterial");
                Link(g, gray, "Value", emi, "Color");
                Link(g, emi, "Emission", output, "Surface");
                // 前に生成したシェーダーの代わり（作り直しでエラーになっても上書きされないこと）
                var shaderPath = Folder + "/NoLil.shader";
                const string Previous = "Shader \"Hidden/BNLilToonTests/Previous\" { SubShader { Pass { } } }\n";
                File.WriteAllText(shaderPath, Previous);
                AssetDatabase.ImportAsset(shaderPath, ImportAssetOptions.ForceSynchronousImport);
                var st = BNBuild.Compile(g);
                Check(st.errors.Any(e => e.Contains("lilToon 2.x 未検出")), "コード生成がエラーになる: " + string.Join(" / ", st.errors));
                Check(File.ReadAllText(shaderPath) == Previous, ".shader を書き換えない");
                Check(g.nodes.Count == 3 && g.links.Count == 2, "ノードとつながりが残る");
                Check(BNLibrary.Get("LilToonGray") != null && BNLibrary.Get("LilToonMatCapUV") != null, "lilToon がなくてもノードの定義がある");
                // lilToon のノードを使わないグラフは今まで通り
                var plain = NewGraph("Plain");
                var e2 = AddNode(plain, "ShaderNodeEmission");
                var o2 = AddNode(plain, "ShaderNodeOutputMaterial");
                Link(plain, e2, "Emission", o2, "Surface");
                var st2 = BNBuild.Compile(plain);
                Check(st2.errors.Count == 0, "lilToon を使わないグラフはコンパイルできる: " + string.Join(" / ", st2.errors));
            }
            catch (Exception e) { Check(false, "例外 " + e); }
            End();
        }

        // ---- 解析 ------------------------------------------------------------------------
        const string Snippet = @"
#define X 1
// comment {
#if LIL_ANTIALIAS_MODE == 0
    float lilA(float a, float b) { return step(a, b); }
#else
    float lilA(float a, float b)
    {
        return a / fwidth(b);
    }
#endif
float lilB(float a) { return lilA(a, 1.0); }
void lilC(out float3 x, inout float y, lilBool z) { x = 0; }
float3 lilD(float3 c, TEXTURE2D(tex), float s LIL_SAMP_IN_FUNC(samp)) { return c; }
float lilE(float4x4 m) { return 0; }
float lilT() { return LIL_TIME; }
float lilU() { return lilT() * 2.0; }
struct S { float a; };
#define LIL_MULTI(a) \
    float lilNotAFunction(float x) { return x; }
float2 lilF(float2 uv,
            float4 st) /* multi { */ { if (uv.x > 0) { uv = st.xy; } return uv; }
";

        static void ScannerTests()
        {
            var scanned = BNLilScanner.Scan(Snippet, "t.hlsl");
            var all = scanned.Select(x => x.Item1).ToList();
            BNLilScanner.PropagateFlags(all, scanned.ToDictionary(x => x.Item1, x => x.Item2));
            var list = BNLilScanner.Merge(all);
            BNLilFunc Get(string n) => list.FirstOrDefault(f => f.name == n);
            Check(list.Count(f => f.name == "lilA") == 1, "#if の枝の同じ宣言を 1 つにまとめる");
            Check(Get("lilA")?.pixelOnly == true, "fwidth を使う関数にピクセルだけの印");
            Check(Get("lilB")?.pixelOnly == true, "呼び出し先の印を伝える");
            var c = Get("lilC");
            Check(c != null && c.supported && c.Sig == "out float3 x,inout float y,uint z", "out / inout / lilBool: " + c?.Sig);
            var d = Get("lilD");
            Check(d != null && !d.supported && d.ps.Count == 4, "テクスチャとサンプラーの引数（マクロを展開）: " + d?.Sig);
            Check(Get("lilE")?.supported == false, "float4x4 は登録しない");
            Check(Get("lilT")?.time == true && Get("lilU")?.time == true, "時間の印");
            Check(Get("lilNotAFunction") == null, "#define の中は読まない");
            var f2 = Get("lilF");
            Check(f2 != null && f2.Sig == "float2 uv,float4 st" && f2.line == 21, "複数行の宣言: " + f2?.Sig + " line " + f2?.line);
            Check(list.Count == 8, "関数の数: " + string.Join(", ", list.Select(x => x.name)));
        }

        static void ScanReport()
        {
            Check(BNLilToon.Installed, "lilToon が見つかる: " + BNLilToon.IncludeDir);
            W(BNLilToon.Rescan());
            var cache = Directory.GetFiles("Library/NoodleShader", "LilProbe_*.json");
            Check(cache.Length > 0, "試験コンパイルの結果を Library に残す");
            var funcs = BNLilToon.Functions;
            Check(funcs.Count(f => f.ok) >= 40, $"使える関数の数 {funcs.Count(f => f.ok)}");
            // APV（URP のプローブボリューム）用の関数は #if の中にあって BRP では宣言されないので、試験コンパイルで外れるのが正しい
            var failed = funcs.Where(f => f.supported && !f.ok).ToList();
            Check(failed.All(f => f.name.EndsWith("APV")) && failed.Count > 0, "試験コンパイルで外れるのは BRP にない APV 用の関数だけ: "
                  + string.Join(", ", failed.Select(f => f.name + " " + f.error)));
            Check(funcs.Any(f => f.name == "lilTooningScale" && f.pixelOnly), "lilTooningScale はピクセルだけ");
            Check(funcs.Any(f => f.name == "lilCalcBlink" && f.time), "lilCalcBlink は時間で変わる");
            // 2 回目は Library から読む
            var t = System.Diagnostics.Stopwatch.StartNew();
            BNLilToon.Invalidate();
            var again = BNLilToon.Functions;
            Check(again.Count == funcs.Count && t.ElapsedMilliseconds < 2000, $"2 回目は Library から読む（{t.ElapsedMilliseconds} ms）");
        }

        static readonly string[] Manifest = { "LilToonTooningScale", "LilToonBlendColor", "LilToonToneCorrection", "LilToonGray", "LilToonMatCapUV",
                                              "LilToonLightColor", "LilToonLightDirection", "LilToonShadeSH9", "LilToonCalcUV", "LilToonBlink" };

        static void ManifestTests()
        {
            foreach (var t in Manifest)
            {
                var d = BNLibrary.Get(t);
                Check(d != null && d.cat == BNCategory.LilToon && d.emit != null && !d.hidden, "ノードを登録: " + t);
            }
            var gen = BNLibrary.Get(BNLilNodes.GenericType);
            Check(gen != null && gen.hidden == !BNLilNodes.GenericEnabled, "汎用ノードは設定で出す");
        }

        // ---- グラフ ------------------------------------------------------------------------
        static BNGraph NewGraph(string name)
        {
            var g = ScriptableObject.CreateInstance<BNGraph>();
            g.name = name;
            AssetDatabase.CreateAsset(g, $"{Folder}/{name}.asset");
            return g;
        }

        static BNNodeData AddNode(BNGraph g, string type)
        {
            var n = new BNNodeData { id = g.NewId(), type = type, position = new Vector2(g.nodes.Count * 200, 0) };
            g.nodes.Add(n);
            return n;
        }

        static void Link(BNGraph g, BNNodeData a, string ao, BNNodeData b, string bi)
            => g.links.Add(new BNLinkData { fromNode = a.id, fromSocket = ao, toNode = b.id, toSocket = bi });

        static BNNodeData Add(BNGraph g, BNNodeData a, string ao, BNNodeData b, string bo)
        {
            var vm = AddNode(g, "ShaderNodeVectorMath");
            Link(g, a, ao, vm, "Vector");
            Link(g, b, bo, vm, "Vector_001");
            return vm;
        }

        static readonly Dictionary<string, string[]> PassKeywords = new Dictionary<string, string[]>
        {
            { "FORWARD", new[] { "DIRECTIONAL", "LIGHTPROBE_SH", "SHADOWS_SCREEN" } },
            { "FORWARD_DELTA", new[] { "POINT", "SHADOWS_CUBE" } },
            { "OUTLINE", new[] { "DIRECTIONAL", "LIGHTPROBE_SH" } },
            { "SHADOWCASTER", new[] { "SHADOWS_DEPTH" } },
            { "META", new string[0] },
        };

        /// 生成したシェーダーの全パスを D3D でコンパイルする
        static List<string> CompilePasses(Shader sh)
        {
            var errs = new List<string>();
            var sub = ShaderUtil.GetShaderData(sh).GetSerializedSubshader(0);
            for (int i = 0; i < sub.PassCount; i++)
            {
                var pass = sub.GetPass(i);
                if (!PassKeywords.TryGetValue(pass.Name, out var kw)) continue;
                foreach (var stype in new[] { ShaderType.Vertex, ShaderType.Fragment })
                {
                    var info = pass.CompileVariant(stype, kw, ShaderCompilerPlatform.D3D, BuildTarget.StandaloneWindows64);
                    if (!info.Success) errs.Add($"{pass.Name}.{stype}: " + string.Join(" / ", info.Messages.Select(m => $"{m.message} L{m.line}")));
                }
            }
            return errs;
        }

        static void GraphTests()
        {
            // 10 個のノードを全部使うグラフ
            var g = NewGraph("LilAll");
            g.settings.lightmapSupport = true;   // Meta パスも確かめる
            var ts = AddNode(g, "LilToonTooningScale");
            var bc = AddNode(g, "LilToonBlendColor");
            bc.SetProp("blend_mode", "2");
            var tc = AddNode(g, "LilToonToneCorrection");
            var gr = AddNode(g, "LilToonGray");
            var mc = AddNode(g, "LilToonMatCapUV");
            var lc = AddNode(g, "LilToonLightColor");
            var ld = AddNode(g, "LilToonLightDirection");
            var sh = AddNode(g, "LilToonShadeSH9");
            var uv = AddNode(g, "LilToonCalcUV");
            var bl = AddNode(g, "LilToonBlink");
            var geo = AddNode(g, "ShaderNodeNewGeometry");
            Link(g, ts, "Fac", bc, "Alpha");
            Link(g, bc, "Color", tc, "Color");
            Link(g, tc, "Color", gr, "Color");
            Link(g, mc, "UV", uv, "UV");
            Link(g, geo, "Normal", sh, "Normal");   // つながった法線は Blender → Unity の座標に直して渡す
            var sum = Add(g, mc, "UV", uv, "UV");
            sum = Add(g, sum, "Vector", ld, "Direction");
            sum = Add(g, sum, "Vector", sh, "Color");
            sum = Add(g, sum, "Vector", lc, "Color");
            sum = Add(g, sum, "Vector", lc, "Indirect");
            var m = AddNode(g, "ShaderNodeMath");
            Link(g, gr, "Value", m, "Value");
            Link(g, bl, "Fac", m, "Value_001");
            sum = Add(g, sum, "Vector", m, "Value");
            var emi = AddNode(g, "ShaderNodeEmission");
            Link(g, sum, "Vector", emi, "Color");
            var output = AddNode(g, "ShaderNodeOutputMaterial");
            Link(g, emi, "Emission", output, "Surface");
            var outline = AddNode(g, "BNOutlineOutput");
            Link(g, lc, "Color", outline, "Color");   // アウトラインの色（ForwardBase のライト）
            var lcw = AddNode(g, "LilToonLightColor");
            Link(g, lcw, "Color", outline, "Width");  // ライトのノードは頂点では 0 になる
            EditorUtility.SetDirty(g);

            var st = BNBuild.Compile(g);
            Check(st.errors.Count == 0, "10 個のノードのグラフをコード生成: " + string.Join(" / ", st.errors));
            Check(g.shader != null, "シェーダーができる");
            if (g.shader != null)
            {
                var code = File.ReadAllText(AssetDatabase.GetAssetPath(g.shader));
                Check(code.Contains(BNLilNodes.Header + BNLilToon.Stamp), "先頭に // LilToon: 版 ハッシュ");
                Check(code.Contains("lil_common_functions.hlsl") && !code.Contains("lil_common_input.hlsl"), "受け口は functions を読み、input は読まない");
                Check(code.Contains("BN_PASSID_ADD") && code.Contains("bn_lil_light_color("), "ライトはパスで分ける");
                Check(code.Contains("bn_b2u("), "つながったベクトルは Unity の座標に直す");
                foreach (var t in Manifest) Check(g.nodes.First(n => n.type == t).GetProp("lil_sig", "") != "", "lil_sig を覚える: " + t);
                var errs = CompilePasses(g.shader);
                Check(errs.Count == 0, "全パスがコンパイルできる: " + string.Join(" | ", errs));
                foreach (var w in st.warnings) W("  warning: " + w);
            }

            // ピクセルだけの関数をアウトラインの幅につなぐとエラー
            var g2 = NewGraph("LilOutlineWidth");
            var ts2 = AddNode(g2, "LilToonTooningScale");
            var e2 = AddNode(g2, "ShaderNodeEmission");
            var o2 = AddNode(g2, "ShaderNodeOutputMaterial");
            var ol2 = AddNode(g2, "BNOutlineOutput");
            Link(g2, e2, "Emission", o2, "Surface");
            Link(g2, ts2, "Fac", ol2, "Width");
            var st2 = BNBuild.Compile(g2);
            Check(st2.errors.Any(e => e.Contains("アウトライン幅に使用不可")), "アウトラインの幅ではエラー: " + string.Join(" / ", st2.errors));

            // 付け直し: 保存した形が古い（引数がなくなった）とき、警告を出して今の形に付け直す
            var g3 = NewGraph("LilRebind");
            var gr3 = AddNode(g3, "LilToonGray");
            gr3.SetProp("lil_fn", "lilGray");
            gr3.SetProp("lil_sig", "float3 rgb,float weight");
            gr3.SetProp("lil_ver", "2.0.0");
            var e3 = AddNode(g3, "ShaderNodeEmission");
            var o3 = AddNode(g3, "ShaderNodeOutputMaterial");
            Link(g3, gr3, "Value", e3, "Strength");
            Link(g3, e3, "Emission", o3, "Surface");
            var st3 = BNBuild.Compile(g3);
            Check(st3.errors.Count == 0 && st3.warnings.Any(w => w.Contains("weight")), "付け直しの警告: " + string.Join(" / ", st3.warnings));
            Check(gr3.GetProp("lil_sig", "") == "float3 rgb" && gr3.GetProp("lil_ver", "") == BNLilToon.Version, "付け直した形を覚える");

            // 焼き込み: 時間・ライト・見る向きで変わるノードは焼き込めない
            Check(BNLilNodes.BakeBlocker(mc) != null && BNLilNodes.BakeBlocker(lc) != null && BNLilNodes.BakeBlocker(bl) != null, "焼き込めないノード");
            Check(BNLilNodes.BakeBlocker(gr) == null && BNLilNodes.BakeBlocker(bc) == null, "焼き込めるノード");

            // lilToon のノードを使わないグラフ: 受け口も // LilToon: の行も出さない
            var g4 = NewGraph("Plain");
            var e4 = AddNode(g4, "ShaderNodeEmission");
            var o4 = AddNode(g4, "ShaderNodeOutputMaterial");
            Link(g4, e4, "Emission", o4, "Surface");
            var code4 = BNShaderGen.Generate(g4, "Test/Plain", BNBuild.IncludeDir()).code;
            Check(!code4.Contains("lil") && !code4.Contains(BNLilNodes.Header), "lilToon を使わないグラフには何も足さない");

            // つながっていない lilToon のノードがあるだけでも // LilToon: の行を書く（無いと起動のたびに作り直してしまう）
            AddNode(g4, "LilToonGray");
            var code5 = BNShaderGen.Generate(g4, "Test/Unlinked", BNBuild.IncludeDir()).code;
            Check(code5.Contains(BNLilNodes.Header + BNLilToon.Stamp), "つながっていないノードがあるグラフにも // LilToon: の行");
            AssetDatabase.SaveAssets();
        }

        /// lilToon のノードが入ったフレームを焼き込む
        static void BakeTests()
        {
            var g = NewGraph("LilBake");
            var tex = AddNode(g, "ShaderNodeTexCoord");
            var bc = AddNode(g, "LilToonBlendColor");
            var emi = AddNode(g, "ShaderNodeEmission");
            var output = AddNode(g, "ShaderNodeOutputMaterial");
            Link(g, tex, "UV", bc, "Base");
            Link(g, bc, "Color", emi, "Color");
            Link(g, emi, "Emission", output, "Surface");
            var frame = new BNFrameData { id = g.NewId(), label = "Bake", bake = true, bakeResolution = 64, nodes = new List<string> { tex.id, bc.id } };
            g.frames.Add(frame);
            BNBuild.Compile(g);
            var messages = new List<string>();
            Check(BNFrameBake.Bake(g, frame, messages), "lilToon のノードを焼き込む: " + string.Join(" / ", messages));
            Check(BNFrameBake.GetState(g, frame, out var detail) == BNFrameBake.State.Ready, "焼き込みが最新になる: " + detail);
            BNBuild.Compile(g);
            Check(File.ReadAllText(AssetDatabase.GetAssetPath(g.shader)).Contains(BNLilNodes.Header + BNLilToon.Stamp), "焼き込んだグラフにも // LilToon: の行");
        }

        /// 既存の lilToon マテリアルを変換して、元のマテリアルと同じ絵になるか比べる
        static void ConvertTests()
        {
            UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene);
            var cam = new GameObject("Cam").AddComponent<Camera>();
            cam.transform.position = new Vector3(0.3f, 0.4f, -2.6f);
            cam.transform.LookAt(Vector3.zero);
            cam.fieldOfView = 40f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.clear;
            cam.renderingPath = RenderingPath.Forward;
            cam.allowHDR = true;
            var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            sun.intensity = 0.6f;

            var tex = new Texture2D(64, 64, TextureFormat.RGBA32, false);
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                    tex.SetPixel(x, y, new Color(0.5f + 0.4f * Mathf.Sin(x * 0.2f), 0.5f + 0.4f * Mathf.Sin(y * 0.15f), 0.6f, 0.5f + 0.5f * Mathf.Sin((x + y) * 0.1f)));
            tex.Apply();
            AssetDatabase.CreateAsset(tex, Folder + "/ConvertTex.asset");

            void Case(string name, string shader, Action<Material> setup)
            {
                var sh = Shader.Find(shader);
                Check(sh != null, "lilToon のシェーダーがある: " + shader);
                if (sh == null) return;
                var src = new Material(sh) { name = name };
                src.SetTexture("_MainTex", tex);
                setup(src);
                AssetDatabase.CreateAsset(src, $"{Folder}/{name}.mat");
                Check(BNLilConvert.IsLilToon(src), name + ": lilToon と判定する");
                var before = EditorJsonUtility.ToJson(src);
                var r = BNLilConvert.Convert(src);
                Check(r.error == null && r.Converted != null, $"{name}: 変換できる {r.error}");
                Check(EditorJsonUtility.ToJson(src) == before, name + ": 元のマテリアルを変えない");
                foreach (var w in r.warnings) W("  warning: " + w);
                if (r.Converted == null) return;
                var errs = CompilePasses(r.Converted.shader);
                Check(errs.Count == 0, name + ": 全パスがコンパイルできる " + string.Join(" | ", errs));
                var (d, cov) = Diff(Render(cam, src, sphere), Render(cam, r.Converted, sphere));
                Check(cov > Size * Size / 20 && d < 0.03f, $"{name}: 元のマテリアルと同じ絵 差 {d}, 画素 {cov}");
            }

            Case("ConvDefault", "lilToon", m => { });
            Case("ConvShadow", "lilToon", m =>
            {
                m.SetFloat("_UseShadow", 1f);
                m.SetFloat("_ShadowEnvStrength", 0.3f);
                m.SetColor("_Color", new Color(0.9f, 0.7f, 0.6f, 1f));
            });
            Case("ConvEffects", "lilToon", m =>
            {
                m.SetFloat("_UseShadow", 1f);
                m.SetFloat("_UseReflection", 1f);
                m.SetFloat("_UseMatCap", 1f);
                m.SetTexture("_MatCapTex", tex);
                m.SetFloat("_UseRim", 1f);
                m.SetFloat("_UseEmission", 1f);
                m.SetColor("_EmissionColor", new Color(0.4f, 0.2f, 0.1f, 1f));
            });
            Case("ConvTransparent", "Hidden/lilToonTransparent", m =>
            {
                m.SetFloat("_Cutoff", 0.001f);
                m.SetFloat("_UseRim", 1f);
            });
        }

        static void GenericTests()
        {
            bool was = BNLilNodes.GenericEnabled;
            EditorPrefs.SetBool("NoodleShader.NodeEditor.LilGeneric", true);
            BNLilNodes.RefreshGeneric();
            try
            {
                var d = BNLibrary.Get(BNLilNodes.GenericType);
                Check(!d.hidden && d.Prop("lil_pick").items.Count > 10, "汎用ノードの関数の一覧: " + d.Prop("lil_pick").items.Count);
                var pick = d.Prop("lil_pick").items.FirstOrDefault(i => i.id.StartsWith("void lilGetLightColorDouble|"));
                Check(pick != null, "汎用ノードで out 引数の関数を選べる");
                var g = NewGraph("LilGeneric");
                var n = AddNode(g, BNLilNodes.GenericType);
                n.SetProp("lil_pick", pick?.id ?? "");
                var rot = AddNode(g, BNLilNodes.GenericType);
                rot.SetProp("lil_pick", "float2 lilRotateUV|float2 uv,float angle");
                Check(d.IsInputEnabled(rot, "v0") && d.IsInputEnabled(rot, "f0") && !d.IsInputEnabled(rot, "f1") && d.InputLabel(rot, d.Input("f0"), true) == "angle",
                      "選んだ関数の引数だけソケットを出す");
                var e = AddNode(g, "ShaderNodeEmission");
                var o = AddNode(g, "ShaderNodeOutputMaterial");
                var vm = Add(g, n, "ov0", rot, "Result_v");
                Link(g, vm, "Vector", e, "Color");
                Link(g, e, "Emission", o, "Surface");
                var st = BNBuild.Compile(g);
                Check(st.errors.Count == 0, "汎用ノードのグラフ: " + string.Join(" / ", st.errors));
                if (g.shader != null) Check(CompilePasses(g.shader).Count == 0, "汎用ノードのシェーダーがコンパイルできる: " + string.Join(" | ", CompilePasses(g.shader)));
            }
            finally
            {
                EditorPrefs.SetBool("NoodleShader.NodeEditor.LilGeneric", was);
                BNLilNodes.RefreshGeneric();
            }
        }

        // ---- 描画して値を比べる ------------------------------------------------------------
        const int Size = 96;

        static Texture2D Render(Camera cam, Material m, GameObject sphere)
        {
            sphere.GetComponent<MeshRenderer>().sharedMaterial = m;
            var rt = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            cam.targetTexture = rt;
            cam.Render();
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var t = new Texture2D(Size, Size, TextureFormat.RGBAFloat, false, true);
            t.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
            t.Apply();
            RenderTexture.active = prev;
            cam.targetTexture = null;
            UnityEngine.Object.DestroyImmediate(rt);
            return t;
        }

        /// 2 枚の画像の RGB の差の最大と、球に当たった画素の数
        static (float, int) Diff(Texture2D a, Texture2D b)
        {
            var pa = a.GetPixels(); var pb = b.GetPixels();
            float max = 0; int covered = 0;
            for (int i = 0; i < pa.Length; i++)
            {
                if (pa[i].a > 0.5f || pa[i].r != 0 || pa[i].g != 0 || pa[i].b != 0) covered++;
                max = Mathf.Max(max, Mathf.Abs(pa[i].r - pb[i].r), Mathf.Abs(pa[i].g - pb[i].g), Mathf.Abs(pa[i].b - pb[i].b));
            }
            return (max, covered);
        }

        /// lilToon 本体の lil_common_frag.hlsl と同じ引数でマットキャップの UV を出す（比べる相手）
        static string RefShader(string dir) => $@"Shader ""Hidden/BNLilToonTests/MatCapRef""
{{
    SubShader
    {{
        Pass
        {{
            Tags {{ ""LightMode""=""ForwardBase"" }}
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include ""UnityCG.cginc""
{BNLilToon.ReceiverCode(dir, "            ")}
            struct v2f {{ float4 pos : SV_POSITION; float3 nws : TEXCOORD0; float3 pws : TEXCOORD1; float2 uv1 : TEXCOORD2; }};
            v2f vert(appdata_full v)
            {{
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.nws = UnityObjectToWorldNormal(v.normal);
                o.pws = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.uv1 = v.texcoord1.xy;
                return o;
            }}
            float4 frag(v2f i) : SV_Target
            {{
                float3 N = normalize(i.nws);
                float3 V = normalize(lilViewDirection(i.pws));
                float3 headV = normalize(lilHeadDirection(i.pws));
                float2 uv = lilCalcMatCapUV(i.uv1, N, V, headV, float4(0.8, 0.9, 0.05, -0.1), float2(0.0, 0.0), true, true, 1.0);
                return float4(uv, 0.0, 1.0);
            }}
            ENDCG
        }}
    }}
}}
";

        static BNGraph EmissionGraph(string name, Func<BNGraph, (BNNodeData, string)> source)
        {
            var g = NewGraph(name);
            g.settings.outlineEnabled = false;
            var (n, socket) = source(g);
            var e = AddNode(g, "ShaderNodeEmission");
            var o = AddNode(g, "ShaderNodeOutputMaterial");
            Link(g, n, socket, e, "Color");
            Link(g, e, "Emission", o, "Surface");
            var st = BNBuild.Compile(g);
            Check(st.errors.Count == 0, $"{name} をコンパイル: " + string.Join(" / ", st.errors));
            return g;
        }

        static void RenderTests()
        {
            ShaderUtil.allowAsyncCompilation = false;
            EditorSettings.asyncShaderCompilation = false;
            UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene);
            var camGo = new GameObject("Cam");
            var cam = camGo.AddComponent<Camera>();
            cam.transform.position = new Vector3(0.3f, 0.4f, -2.6f);
            cam.transform.LookAt(Vector3.zero);
            cam.fieldOfView = 40f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.clear;
            cam.renderingPath = RenderingPath.Forward;
            cam.allowHDR = true;
            var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere.transform.rotation = Quaternion.Euler(10f, 35f, 0f);
            var lightGo = new GameObject("Sun");
            var sun = lightGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            sun.intensity = 1f;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            var sh = new SphericalHarmonicsL2();
            sh.AddAmbientLight(new Color(0.2f, 0.25f, 0.3f));
            sh.AddDirectionalLight(new Vector3(0.3f, 1f, 0.2f).normalized, new Color(0.6f, 0.5f, 0.4f), 1f);
            RenderSettings.ambientProbe = sh;

            // マットキャップUV: lilToon 本体と同じ呼び方の参照シェーダーと比べる
            var refPath = Folder + "/MatCapRef.shader";
            File.WriteAllText(refPath, RefShader(BNLilToon.IncludeDir));
            AssetDatabase.ImportAsset(refPath, ImportAssetOptions.ForceSynchronousImport);
            var refMat = new Material(AssetDatabase.LoadAssetAtPath<Shader>(refPath));
            BNNodeData Mat(BNGraph g)
            {
                var mc = AddNode(g, "LilToonMatCapUV");
                mc.SetInput("Scale", "0.8,0.9,0");
                mc.SetInput("Offset", "0.05,-0.1,0");
                return mc;
            }
            var gUnlinked = EmissionGraph("RenderMatCap", g => (Mat(g), "UV"));
            var gLinked = EmissionGraph("RenderMatCapLinked", g =>
            {
                var mc = Mat(g);
                var geo = AddNode(g, "ShaderNodeNewGeometry");
                Link(g, geo, "Normal", mc, "Normal");
                Link(g, geo, "Incoming", mc, "View");
                return (mc, "UV");
            });
            var tRef = Render(cam, refMat, sphere);
            var tUn = Render(cam, gUnlinked.material, sphere);
            var tLn = Render(cam, gLinked.material, sphere);
            var (d1, cov) = Diff(tRef, tUn);
            Check(cov > Size * Size / 10 && d1 < 2e-3f, $"マットキャップUV（未接続）が lilToon と同じ値: 差 {d1}, 画素 {cov}");
            var (d2, _) = Diff(tRef, tLn);
            Check(d2 < 2e-3f, $"マットキャップUV（ジオメトリの法線・入射をつなぐ）が lilToon と同じ値: 差 {d2}");

            // 環境光（SH）: ポイントライトを足しても値が変わらない（ForwardAdd で SH を二重に足さない）
            var gSH = EmissionGraph("RenderSH", g => (AddNode(g, "LilToonShadeSH9"), "Color"));
            var a = Render(cam, gSH.material, sphere);
            var pointGo = new GameObject("Point");
            var point = pointGo.AddComponent<Light>();
            point.type = LightType.Point;
            point.renderMode = LightRenderMode.ForcePixel;
            point.range = 6f;
            point.intensity = 3f;
            pointGo.transform.position = new Vector3(0.8f, 0.6f, -1.2f);
            var b = Render(cam, gSH.material, sphere);
            var (d3, cov3) = Diff(a, b);
            Check(cov3 > Size * Size / 10 && d3 < 1e-4f, $"ポイントライトで環境光（SH）が二重にならない: 差 {d3}, 画素 {cov3}");
            // 比べ方が効いているか: ライトの色のノードはポイントライトで変わる（ForwardAdd では L.color）
            var gLC = EmissionGraph("RenderLightColor", g => (AddNode(g, "LilToonLightColor"), "Color"));
            gLC.material.SetFloat("_BN_AddLightMode", 0f);   // 追加ライトを加算で合成（Max だとメインライトの方が明るくて変わらない）
            point.enabled = false;
            var c0 = Render(cam, gLC.material, sphere);
            point.enabled = true;
            var c1 = Render(cam, gLC.material, sphere);
            var (d4, _) = Diff(c0, c1);
            Check(d4 > 1e-2f, $"ライトの色のノードには ForwardAdd のライトが入る: 差 {d4}");
            UnityEngine.Object.DestroyImmediate(pointGo);
        }
    }
}
