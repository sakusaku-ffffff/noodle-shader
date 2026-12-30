// Noodle Shader — lilToon の関数をノードにする（検出・解析・試験コンパイル）
//   プロジェクトに入っている lilToon の lil_common_functions.hlsl を読み、引数で値を受け取る関数を一覧にする。
//   lilToon のコードは同梱しない。生成するシェーダーは lilToon の include を参照するだけ（受け口: ReceiverCode）。
//   試験コンパイルの結果は Library/NoodleShader/LilProbe_<版>_<ハッシュ>.json に残し、同じ版では読むだけにする。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace NoodleShader.NodeEditor
{
    [Serializable]
    public class BNLilParam
    {
        public string mod = "";    // "" / "out" / "inout"
        public string type;        // float float2 float3 float4 bool uint int（それ以外は登録しない）
        public string name;
        public bool IsOut => mod == "out" || mod == "inout";
        public bool IsIn => mod != "out";
    }

    [Serializable]
    public class BNLilFunc
    {
        public string name;
        public string ret;
        public List<BNLilParam> ps = new List<BNLilParam>();
        public string file;          // 宣言のあるファイル名
        public int line;             // 宣言の行（1 から）
        public int endLine;
        public bool pixelOnly;       // ddx ddy fwidth、LOD なしのサンプル（頂点では使えない）
        public bool time;            // _Time を読む（焼き込めない）
        public bool supported;       // 引数と戻り値の型がノードで扱える
        public bool ok;              // 試験コンパイルに通った
        public string error = "";

        /// lil_sig: 引数の型と名前を並べた文字列（例 "float2 uv1,float3 normalWS"）。out / inout は先頭に付ける
        public string Sig => string.Join(",", ps.Select(p => (p.mod.Length > 0 ? p.mod + " " : "") + p.type + " " + p.name));
        public string Key => name + "|" + Sig;
        public string Display => $"{ret} {name}({string.Join(", ", ps.Select(p => (p.mod.Length > 0 ? p.mod + " " : "") + p.type + " " + p.name))})";
    }

    [Serializable]
    class BNLilCache
    {
        public int scannerVersion;
        public string version;
        public string hash;
        public List<BNLilFunc> funcs = new List<BNLilFunc>();
    }

    /// lilToon の検出・解析・試験コンパイル
    public static class BNLilToon
    {
        /// 解析や試験コンパイルのやり方を変えたら上げる（Library の結果を作り直す）
        const int ScannerVersion = 3;
        public const string RequiredVersion = "2.x";
        public const string VerifiedVersion = "2.4.1";
        const string FunctionsFile = "lil_common_functions.hlsl";
        const string MacroFile = "lil_common_macro.hlsl";
        const string PipelineFile = "lil_pipeline_brp.hlsl";
        const string ThirdPartyFile = "lil_common_functions_thirdparty.hlsl";
        const string OpenLitFile = "openlit_core.hlsl";

        static bool detected;
        static string includeDir;       // Assets / Packages からのパス
        static string version;
        static string hash;
        static List<BNLilFunc> funcs;   // 解析と試験コンパイルの結果（Ensure で作る）
        static readonly List<string> messages = new List<string>();

        static bool Ja => BNLang.Ja;

        /// lilToon の include フォルダ（見つからなければ null）
        public static string IncludeDir { get { Detect(); return includeDir; } }
        public static bool Installed => IncludeDir != null;
        /// package.json の版（読めなければ "?"）
        public static string Version { get { Detect(); return version ?? "?"; } }
        /// lil_common_functions.hlsl などの中身のハッシュ（先頭 8 文字）
        public static string Hash { get { Detect(); return hash ?? ""; } }
        /// 生成した .shader の先頭に書く行の中身（lilToon がなければ "none"）
        public static string Stamp => Installed ? Version + " " + Hash : "none";
        public static bool IsSupportedVersion => Version.StartsWith("2.");
        public static IReadOnlyList<string> Messages => messages;

        /// lilToon が更新・削除されたときに呼ぶ（次に使うときに調べ直す）
        public static void Invalidate()
        {
            detected = false;
            includeDir = version = hash = null;
            funcs = null;
            messages.Clear();
        }

        // ---- 検出 -------------------------------------------------------------------
        static void Detect()
        {
            if (detected) return;
            detected = true;
            includeDir = FindIncludeDir();
            if (includeDir == null) return;
            version = ReadVersion(includeDir);
            hash = ComputeHash(includeDir);
        }

        /// VPM 版（Packages/jp.lilxyzw.liltoon）と unitypackage 版（Assets/lilToon）の両方をファイル名で探す
        static string FindIncludeDir()
        {
            var found = new List<string>();
            foreach (var guid in AssetDatabase.FindAssets(Path.GetFileNameWithoutExtension(FunctionsFile)))
            {
                var p = AssetDatabase.GUIDToAssetPath(guid);
                if (p.EndsWith("/" + FunctionsFile, StringComparison.Ordinal)) found.Add(p.Substring(0, p.Length - FunctionsFile.Length - 1));
            }
            foreach (var p in new[] { "Packages/jp.lilxyzw.liltoon/Shader/Includes", "Assets/lilToon/Shader/Includes" })
                if (!found.Contains(p) && File.Exists(Full(p + "/" + FunctionsFile))) found.Add(p);
            // 必要なファイルがそろっているもの。複数あれば VPM 版を優先する
            return found.Where(d => File.Exists(Full(d + "/" + MacroFile)) && File.Exists(Full(d + "/" + PipelineFile)))
                        .OrderBy(d => d.StartsWith("Packages/") ? 0 : 1).FirstOrDefault();
        }

        /// Packages/... のパスも実際の場所に直す（PackageCache に入っているときなど）
        static string Full(string assetPath) => Path.GetFullPath(assetPath);

        static string ReadVersion(string dir)
        {
            // include フォルダから上へ package.json を探す（jp.lilxyzw.liltoon のもの）
            var d = Full(dir);
            for (int i = 0; i < 4 && !string.IsNullOrEmpty(d); i++)
            {
                d = Path.GetDirectoryName(d);
                if (string.IsNullOrEmpty(d)) break;
                var pj = Path.Combine(d, "package.json");
                if (!File.Exists(pj)) continue;
                var text = File.ReadAllText(pj);
                if (!text.Contains("liltoon")) continue;
                var m = Regex.Match(text, "\"version\"\\s*:\\s*\"([^\"]+)\"");
                if (m.Success) return m.Groups[1].Value;
            }
            return null;
        }

        static string ComputeHash(string dir)
        {
            using (var sha = SHA1.Create())
            {
                var sb = new StringBuilder();
                foreach (var f in new[] { PipelineFile, MacroFile, FunctionsFile, ThirdPartyFile, OpenLitFile })
                {
                    var p = Full(dir + "/" + f);
                    sb.Append(f).Append('\n');
                    if (File.Exists(p)) sb.Append(File.ReadAllText(p).Replace("\r\n", "\n"));
                }
                var h = sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
                return BitConverter.ToString(h).Replace("-", "").Substring(0, 8).ToLowerInvariant();
            }
        }

        /// 生成するシェーダーの CGINCLUDE に入れる受け口（Noodle Shader の include の後ろ）。
        /// lil_common_input.hlsl はマテリアルの変数（_MainTex _Color _Cutoff など）を宣言していて名前がぶつかるので読まず、
        /// そこから借りている lilBool とサンプラーだけをここで宣言する
        public static string ReceiverCode(string dir, string indent)
        {
            var sb = new StringBuilder();
            void L(string s) => sb.Append(indent).Append(s).Append('\n');
            L($"// lilToon {Version} ({dir})");
            L($"#include \"{dir}/{PipelineFile}\"");
            L($"#include \"{dir}/{MacroFile}\"");
            L("#if !defined(lilBool)");
            L("    #define lilBool uint");
            L("#endif");
            L("SAMPLER(lil_sampler_trilinear_repeat);");
            L("SAMPLER(lil_sampler_linear_clamp);");
            L("#define lil_sampler_trilinear_clamp lil_sampler_linear_clamp");
            L("#define lil_sampler_linear_repeat lil_sampler_trilinear_repeat");
            L($"#include \"{dir}/{FunctionsFile}\"");
            // メインライト + SH。Built-in RP の lilToon は lil_common_functions.hlsl の lilGetLightColorDouble ではなく
            // OpenLit の ComputeLights で色と向きを決めている（LIL_CALC_MAINLIGHT）。2 つは式が違うので、本体と同じほうを呼ぶ
            L("void bn_lil_lights(float4 ov, float3 Pu, out float3 dir, out float3 col, out float3 ind)");
            L("{");
            int openLit = OpenLitKind(dir);
            if (openLit > 0) L($"    ComputeLights(dir, col, ind, ov{(openLit == 2 ? ", Pu" : "")});");
            else
            {
                L("    lilGetLightColorDouble(col, ind);");
                L("    dir = lilGetLightDirection(ov);");
            }
            L("}");
            L("void bn_lil_light_color(float3 Pu, out float3 col, out float3 ind) { float3 dir; bn_lil_lights(float4(0.001, 0.002, 0.001, 0.0), Pu, dir, col, ind); }");
            L("float3 bn_lil_light_dir(float4 ov, float3 Pu) { float3 dir, col, ind; bn_lil_lights(ov, Pu, dir, col, ind); return dir; }");
            return sb.ToString();
        }

        /// lilToon の include に入っている OpenLit の ComputeLights の形。0 = 無い、1 = 位置を取らない、2 = 位置を取る
        static int OpenLitKind(string dir)
        {
            var p = Full(dir + "/" + OpenLitFile);
            if (!File.Exists(p) || !File.ReadAllText(Full(dir + "/" + PipelineFile)).Contains(OpenLitFile)) return 0;
            const string head = @"void\s+ComputeLights\(\s*out float3 \w+,\s*out float3 \w+,\s*out float3 \w+,\s*float4 \w+";
            var text = File.ReadAllText(p);
            return Regex.IsMatch(text, head + @",\s*float3 \w+\s*\)") ? 2 : Regex.IsMatch(text, head + @"\s*\)") ? 1 : 0;
        }

        // ---- 一覧（解析 + 試験コンパイル。版ごとに 1 回） ---------------------------------------
        /// 解析と試験コンパイルの結果。lilToon がなければ空
        public static IReadOnlyList<BNLilFunc> Functions { get { EnsureFunctions(); return funcs; } }

        public static IEnumerable<BNLilFunc> Overloads(string name) => Functions.Where(f => f.name == name);

        static string CachePath => $"Library/NoodleShader/LilProbe_{San(Version)}_{Hash}.json";
        static string San(string s) => Regex.Replace(s ?? "", "[^0-9A-Za-z.]", "_");

        static void EnsureFunctions()
        {
            if (funcs != null) return;
            funcs = new List<BNLilFunc>();
            if (!Installed) return;
            if (!IsSupportedVersion)
                messages.Add(Ja ? $"lilToon {Version} は確かめていない版です（{RequiredVersion} 向け）。試験コンパイルに通った関数だけ使えます"
                                : $"lilToon {Version} is not a verified version ({RequiredVersion}); only functions that pass the trial compile are used");
            try
            {
                if (File.Exists(CachePath))
                {
                    var c = JsonUtility.FromJson<BNLilCache>(File.ReadAllText(CachePath));
                    if (c != null && c.scannerVersion == ScannerVersion && c.version == Version && c.hash == Hash)
                    {
                        funcs = c.funcs ?? new List<BNLilFunc>();
                        return;
                    }
                }
            }
            catch (Exception e) { Debug.LogWarning("[Noodle Shader] lilToon: " + e.Message); }

            try
            {
                EditorUtility.DisplayProgressBar("Noodle Shader", Ja ? "lilToon関数を解析中" : "Scanning lilToon functions", 0.1f);
                funcs = ScanAll(includeDir);
                EditorUtility.DisplayProgressBar("Noodle Shader", Ja ? "lilToon関数を試験コンパイル中" : "Trial-compiling lilToon functions", 0.4f);
                // 試験コンパイルができなかった結果は残さない（残すと、直ったあとも使えないままになる）
                if (!Probe(includeDir, funcs)) return;
                Directory.CreateDirectory(Path.GetDirectoryName(CachePath));
                File.WriteAllText(CachePath, JsonUtility.ToJson(new BNLilCache { scannerVersion = ScannerVersion, version = Version, hash = Hash, funcs = funcs }, true));
            }
            catch (Exception e)
            {
                messages.Add((Ja ? "lilToon の関数を調べられませんでした: " : "Failed to scan lilToon functions: ") + e.Message);
                Debug.LogException(e);
            }
            finally { EditorUtility.ClearProgressBar(); }
        }

        static List<BNLilFunc> ScanAll(string dir)
        {
            // 呼び出し先の印（ピクセルだけ・時間）をたどるために、マクロと他社コードの関数も読む。ノードにするのは lil_common_functions.hlsl の関数だけ
            var all = new List<BNLilFunc>();
            var bodies = new Dictionary<BNLilFunc, string>();
            foreach (var f in new[] { MacroFile, ThirdPartyFile, FunctionsFile })
            {
                var p = Full(dir + "/" + f);
                if (!File.Exists(p)) continue;
                foreach (var (fn, body) in BNLilScanner.Scan(File.ReadAllText(p), f))
                {
                    all.Add(fn);
                    bodies[fn] = body;
                }
            }
            BNLilScanner.PropagateFlags(all, bodies);
            return BNLilScanner.Merge(all.Where(x => x.file == FunctionsFile));
        }

        // ---- 試験コンパイル ---------------------------------------------------------------
        /// 解析した関数を全部呼ぶ小さなシェーダーをメモリ上で作ってコンパイルし、エラーになった関数を外す。
        /// 関数ごとの合否が分かったら true（Library に残してよい結果）
        static bool Probe(string dir, List<BNLilFunc> list)
        {
            var cands = list.Where(f => f.supported).ToList();
            foreach (var f in cands) f.ok = true;
            // 関数を呼ばずに include だけ通るか
            var baseErrs = CompileProbe(ProbeSource(dir, new List<BNLilFunc>(), out _), out bool skipped);
            if (skipped)
            {
                messages.Add(Ja ? "この環境では試験コンパイルができないので、解析の結果だけで登録しました" : "Trial compile unavailable; registered from the scan only");
                return false;
            }
            if (baseErrs.Count > 0)
            {
                var msg = string.Join(" / ", baseErrs.Take(3).Select(e => e.Item2));
                foreach (var f in cands) { f.ok = false; f.error = msg; }
                messages.Add((Ja ? "lilToon の include をコンパイルできませんでした: " : "lilToon includes failed to compile: ") + msg);
                return false;
            }
            foreach (var f in FindBad(dir, cands, 0)) f.ok = false;
            return true;
        }

        /// エラーになる関数を探す。エラーの行で分かればそれを外し、分からなければ半分に分けて調べる
        static HashSet<BNLilFunc> FindBad(string dir, List<BNLilFunc> cands, int depth)
        {
            var bad = new HashSet<BNLilFunc>();
            if (cands.Count == 0) return bad;
            var errs = CompileProbe(ProbeSource(dir, cands, out var ranges), out _);
            if (errs.Count == 0) return bad;
            foreach (var (line, msg) in errs)
            {
                var hit = ranges.FirstOrDefault(r => line >= r.Item2 && line <= r.Item3);
                if (hit.Item1 == null) continue;
                bad.Add(hit.Item1);
                if (hit.Item1.error.Length == 0) hit.Item1.error = msg;
            }
            if (bad.Count > 0)
            {
                bad.UnionWith(FindBad(dir, cands.Where(f => !bad.Contains(f)).ToList(), depth + 1));
                return bad;
            }
            if (cands.Count == 1 || depth > 24)
            {
                var msg = string.Join(" / ", errs.Take(2).Select(e => e.Item2));
                foreach (var f in cands) { bad.Add(f); f.error = msg; }
                return bad;
            }
            int half = cands.Count / 2;
            bad.UnionWith(FindBad(dir, cands.Take(half).ToList(), depth + 1));
            bad.UnionWith(FindBad(dir, cands.Skip(half).ToList(), depth + 1));
            return bad;
        }

        /// (関数, 開始行, 終了行) の範囲を返す（行は 1 から）
        static string ProbeSource(string dir, List<BNLilFunc> cands, out List<(BNLilFunc, int, int)> ranges)
        {
            ranges = new List<(BNLilFunc, int, int)>();
            var lines = new List<string>
            {
                "Shader \"Hidden/NoodleShader/LilProbe\" { SubShader { Pass {",
                "CGPROGRAM",
                "#pragma target 5.0",
                "#pragma vertex lilprobe_vert",
                "#pragma fragment lilprobe_frag",
                "#include \"UnityCG.cginc\"",
                "#include \"AutoLight.cginc\"",
                "#include \"Lighting.cginc\"",
            };
            var bn = BNBuild.IncludeDir();
            foreach (var f in new[] { "BNLighting.cginc", "BNProcedural.cginc", "BNExtra.cginc" }) lines.Add($"#include \"{bn}/{f}\"");
            lines.AddRange(ReceiverCode(dir, "").TrimEnd('\n').Split('\n'));
            foreach (var t in new[] { "float", "float2", "float3", "float4", "uint", "int", "bool" })
                lines.Add($"float lilprobe_v({t} x) {{ return (float)(x{(t == "float2" || t == "float3" || t == "float4" ? ".x" : "")}); }}");
            lines.Add("float4 lilprobe_vert(float4 v : POSITION) : SV_POSITION { return UnityObjectToClipPos(v); }");
            // 引数は定数にしない（0 の定数を渡すと、関数の中の割り算などが畳み込まれてエラーになる）
            lines.Add("float4 lilprobe_in;");
            for (int i = 0; i < cands.Count; i++)
            {
                var f = cands[i];
                int start = lines.Count + 1;
                lines.Add($"float lilprobe_{i}()");
                lines.Add("{");
                var args = new List<string>();
                for (int k = 0; k < f.ps.Count; k++)
                {
                    lines.Add($"    {f.ps[k].type} a{k} = {ProbeValue(f.ps[k].type)};");
                    args.Add("a" + k);
                }
                var call = $"{f.name}({string.Join(", ", args)})";
                if (f.ret == "void") { lines.Add($"    {call};"); lines.Add($"    return {(args.Count > 0 ? "lilprobe_v(a0)" : "0.0")};"); }
                else lines.Add($"    return lilprobe_v({call});");
                lines.Add("}");
                ranges.Add((f, start, lines.Count));
            }
            lines.Add("float4 lilprobe_frag() : SV_Target");
            lines.Add("{");
            lines.Add("    float s = 0.0;");
            for (int i = 0; i < cands.Count; i++) lines.Add($"    s += lilprobe_{i}();");
            lines.Add("    return s;");
            lines.Add("}");
            lines.Add("ENDCG");
            lines.Add("} } }");
            return string.Join("\n", lines) + "\n";
        }

        static string ProbeValue(string t)
        {
            switch (t)
            {
                case "float": return "lilprobe_in.x";
                case "float2": return "lilprobe_in.xy";
                case "float3": return "lilprobe_in.xyz";
                case "float4": return "lilprobe_in";
                case "bool": return "(lilprobe_in.x > 0.5)";
                case "uint": return "(uint)lilprobe_in.x";
                default: return "(int)lilprobe_in.x";
            }
        }

        static bool IsInclude(string file) => !string.IsNullOrEmpty(file) &&
            (file.EndsWith(".hlsl", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".cginc", StringComparison.OrdinalIgnoreCase));

        /// エラーの (行, 文) の一覧。include の中のエラーは行を -1 にする（試験用シェーダーの行ではない）。skipped: この環境ではコンパイルできない
        static List<(int, string)> CompileProbe(string src, out bool skipped)
        {
            skipped = false;
            var errs = new List<(int, string)>();
            Shader sh = null;
            try
            {
                sh = ShaderUtil.CreateShaderAsset(src, false);
                var data = ShaderUtil.GetShaderData(sh);
                var pass = data.GetSerializedSubshader(0).GetPass(0);
                var info = pass.CompileVariant(ShaderType.Fragment, new string[0], ShaderCompilerPlatform.D3D, BuildTarget.StandaloneWindows64);
                foreach (var m in info.Messages)
                    if (m.severity == ShaderCompilerMessageSeverity.Error) errs.Add((IsInclude(m.file) ? -1 : m.line, m.message));
                if (!info.Success && errs.Count == 0) errs.Add((-1, "compile failed"));
            }
            catch (Exception e)
            {
                skipped = true;
                Debug.LogWarning("[Noodle Shader] lilToon probe: " + e.Message);
            }
            finally { if (sh != null) UnityEngine.Object.DestroyImmediate(sh); }
            return errs;
        }

        // ---- メニュー ------------------------------------------------------------------
        [MenuItem("Tools/Noodle Shader/lilToon関数を解析")]
        static void ScanMenu() => Debug.Log(Rescan());

        /// 試験コンパイルの結果を捨てて調べ直し、結果の文を返す（メニューとテスト用）
        public static string Rescan()
        {
            Invalidate();
            if (Installed && File.Exists(CachePath)) File.Delete(CachePath);
            BNLilNodes.RefreshGeneric();
            return Report();
        }

        /// 調べた結果（コンソール用）
        public static string Report()
        {
            var sb = new StringBuilder();
            if (!Installed)
            {
                sb.Append(Ja ? "[Noodle Shader] lilToon が見つかりません（2.x が必要）" : "[Noodle Shader] lilToon not found (2.x required)");
                return sb.ToString();
            }
            var list = Functions;
            sb.AppendLine($"[Noodle Shader] lilToon {Version} ({Hash}) {IncludeDir}");
            foreach (var m in messages) sb.AppendLine("  ! " + m);
            int ok = list.Count(f => f.ok), unsup = list.Count(f => !f.supported), fail = list.Count(f => f.supported && !f.ok);
            sb.AppendLine(Ja ? $"  関数 {list.Count} 個: 使える {ok} / 型が未対応 {unsup} / コンパイルに失敗 {fail}"
                             : $"  {list.Count} functions: usable {ok} / unsupported types {unsup} / failed {fail}");
            foreach (var f in list.OrderBy(f => f.name))
            {
                string mark = f.ok ? "o" : f.supported ? "x" : "-";
                var flags = (f.pixelOnly ? " [pixel]" : "") + (f.time ? " [time]" : "");
                sb.AppendLine($"  {mark} {f.Display}{flags}{(f.error.Length > 0 ? "  // " + f.error : "")}");
            }
            return sb.ToString();
        }
    }

    /// lilToon が更新・削除されたら調べ直して、lilToon のノードを使っているグラフを作り直す
    class BNLilPostprocessor : AssetPostprocessor
    {
        static readonly string[] Watched = { "lil_common_functions.hlsl", "lil_common_macro.hlsl", "lil_pipeline_brp.hlsl", "lil_common_functions_thirdparty.hlsl" };

        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            bool hit = imported.Concat(deleted).Concat(moved).Concat(movedFrom).Any(p => Watched.Any(w => p.EndsWith("/" + w, StringComparison.Ordinal)));
            if (!hit) return;
            BNLilToon.Invalidate();
            BNLilRebuild.Schedule();
        }
    }
}
