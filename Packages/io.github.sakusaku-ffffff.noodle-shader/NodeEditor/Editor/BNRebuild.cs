// Noodle Shader — 既存のノードシェーダーをまとめて作り直す
//   メニュー: Tools > Noodle Shader > すべてのノードシェーダーを再構築
//             Project の右クリック > Noodle Shader > 選択したノードマテリアルを再構築
//   コマンドライン: -executeMethod NoodleShader.NodeEditor.BNRebuild.RebuildAllBatch
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace NoodleShader.NodeEditor
{
    public static class BNRebuild
    {
        public class Result
        {
            public int rebuilt;
            public int reimported;
            public readonly List<string> renamed = new List<string>();
            public readonly List<string> failed = new List<string>();
            public readonly List<string> warnings = new List<string>();
        }

        static bool Ja => EditorPrefs.GetBool("NoodleShader.NodeEditor.Ja", true);

        [MenuItem("Tools/Noodle Shader/すべてのノードシェーダーを再構築 (Rebuild All Node Shaders)")]
        static void RebuildAllMenu()
        {
            var graphs = FindAllGraphs();
            var orphans = FindOrphanShaders(graphs);
            if (graphs.Count == 0 && orphans.Count == 0)
            {
                EditorUtility.DisplayDialog("Noodle Shader", Ja ? "ノードマテリアルが見つかりません" : "No node materials found", "OK");
                return;
            }
            string msg = Ja
                ? $"ノードマテリアル {graphs.Count} 個のシェーダーを作り直します。"
                  + (orphans.Count > 0 ? $"\nグラフのないノードシェーダー {orphans.Count} 個は再インポートだけ行います。" : "")
                : $"Rebuild shaders of {graphs.Count} node material(s)."
                  + (orphans.Count > 0 ? $"\n{orphans.Count} node shader(s) without a graph will only be reimported." : "");
            if (!EditorUtility.DisplayDialog("Noodle Shader", msg, Ja ? "再構築" : "Rebuild", Ja ? "キャンセル" : "Cancel")) return;
            ShowResult(Rebuild(graphs, orphans));
        }

        [MenuItem("Assets/Noodle Shader/選択したノードマテリアルを再構築 (Rebuild Selected)", priority = 81)]
        static void RebuildSelectedMenu()
        {
            ShowResult(Rebuild(SelectedGraphs(), new List<Shader>()));
        }

        [MenuItem("Assets/Noodle Shader/選択したノードマテリアルを再構築 (Rebuild Selected)", true)]
        static bool RebuildSelectedValidate() => SelectedGraphs().Count > 0;

        /// コマンドライン（バッチモード）用。失敗があれば終了コード 1
        public static void RebuildAllBatch()
        {
            var graphs = FindAllGraphs();
            var r = Rebuild(graphs, FindOrphanShaders(graphs));
            Debug.Log(Summary(r));
            if (Application.isBatchMode) EditorApplication.Exit(r.failed.Count > 0 ? 1 : 0);
        }

        public static Result Rebuild(List<BNGraph> graphs, List<Shader> orphans)
        {
            var r = new Result();
            int total = graphs.Count + orphans.Count;
            var allGraphs = FindAllGraphs();   // 一部だけ再構築するときも、マテリアルの共有は全グラフで調べる
            try
            {
                for (int i = 0; i < graphs.Count; i++)
                {
                    var g = graphs[i];
                    var path = AssetDatabase.GetAssetPath(g);
                    if (EditorUtility.DisplayCancelableProgressBar("Noodle Shader", path, (float)i / total)) break;
                    // 名前の基準はマテリアル: グラフ・シェーダーのファイル名と場所を .mat に合わせる
                    foreach (var msg in BNFollowMaterial.SyncToMaterial(g, allGraphs))
                    {
                        if (msg.StartsWith("!")) r.warnings.Add(path + ": " + msg.Substring(1));
                        else r.renamed.Add(msg);
                    }
                    path = AssetDatabase.GetAssetPath(g);
                    // 先に対応表を作り、マテリアル側で変えた値・テクスチャをノードへ取り込んでから書き出す
                    BNBuild.PrimeBindings(g);
                    var st = BNBuild.Compile(g, true);
                    if (st.errors.Count > 0) r.failed.Add(path + ": " + string.Join(" / ", st.errors.Take(3)));
                    else
                    {
                        r.rebuilt++;
                        if (st.warnings.Count > 0) r.warnings.Add(path + ": " + string.Join(" / ", st.warnings.Take(3)));
                    }
                    EditorUtility.SetDirty(g);
                    if (g.material != null) EditorUtility.SetDirty(g.material);
                }
                for (int i = 0; i < orphans.Count; i++)
                {
                    var path = AssetDatabase.GetAssetPath(orphans[i]);
                    if (EditorUtility.DisplayCancelableProgressBar("Noodle Shader", path, (float)(graphs.Count + i) / total)) break;
                    // 古い生成コードならコンパイルできるように直す（直したときは中で再インポートする）
                    if (!BNStaleShaderUpdater.PatchInPlace(path))
                        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                    r.reimported++;
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                AssetDatabase.SaveAssets();
            }
            SceneView.RepaintAll();
            return r;
        }

        public static List<BNGraph> FindAllGraphs()
        {
            return AssetDatabase.FindAssets("t:BNGraph")
                .Select(guid => AssetDatabase.LoadAssetAtPath<BNGraph>(AssetDatabase.GUIDToAssetPath(guid)))
                .Where(g => g != null)
                .ToList();
        }

        static List<BNGraph> SelectedGraphs()
        {
            var set = new HashSet<BNGraph>();
            foreach (var o in Selection.objects)
            {
                if (o is BNGraph g) set.Add(g);
                else if (o is Material m) { var mg = BNMaterialGUI.FindGraph(m); if (mg != null) set.Add(mg); }
                else if (o is Shader s) { var sg = FindAllGraphs().FirstOrDefault(x => x.shader == s); if (sg != null) set.Add(sg); }
                else
                {
                    // フォルダなら中のグラフをすべて
                    var p = AssetDatabase.GetAssetPath(o);
                    if (string.IsNullOrEmpty(p) || !AssetDatabase.IsValidFolder(p)) continue;
                    foreach (var guid in AssetDatabase.FindAssets("t:BNGraph", new[] { p }))
                    {
                        var fg = AssetDatabase.LoadAssetAtPath<BNGraph>(AssetDatabase.GUIDToAssetPath(guid));
                        if (fg != null) set.Add(fg);
                    }
                }
            }
            return set.ToList();
        }

        /// グラフが残っていないノードシェーダー（.shader と .mat だけ配布されたものなど）
        internal static List<Shader> FindOrphanShaders(List<BNGraph> graphs)
        {
            var owned = new HashSet<Shader>(graphs.Where(g => g.shader != null).Select(g => g.shader));
            return AssetDatabase.FindAssets("t:Shader")
                .Select(guid => AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(guid)))
                .Where(s => s != null && s.name.StartsWith("NoodleShader/Nodes/") && !owned.Contains(s))
                .ToList();
        }

        static string Summary(Result r)
        {
            var sb = new StringBuilder();
            sb.AppendLine(Ja ? $"再構築: {r.rebuilt} 個 / 再インポートのみ: {r.reimported} 個 / 失敗: {r.failed.Count} 個"
                             : $"Rebuilt: {r.rebuilt} / Reimported only: {r.reimported} / Failed: {r.failed.Count}");
            if (r.renamed.Count > 0)
            {
                sb.AppendLine(Ja ? $"マテリアルの名前に合わせて移動: {r.renamed.Count} 個" : $"Moved to match material names: {r.renamed.Count}");
                foreach (var x in r.renamed) sb.AppendLine("  " + x);
            }
            foreach (var f in r.failed) sb.AppendLine((Ja ? "エラー " : "Error ") + f);
            foreach (var w in r.warnings) sb.AppendLine((Ja ? "警告 " : "Warning ") + w);
            return sb.ToString();
        }

        internal static void ShowResult(Result r)
        {
            var s = Summary(r);
            if (r.failed.Count > 0) Debug.LogWarning("[Noodle Shader] " + s); else Debug.Log("[Noodle Shader] " + s);
            var lines = s.Split('\n');
            var shortMsg = string.Join("\n", lines.Take(8)) + (lines.Length > 8 ? (Ja ? "\n…（続きはコンソール）" : "\n… (see Console)") : "");
            EditorUtility.DisplayDialog("Noodle Shader", shortMsg, "OK");
        }
    }

    /// 古いシェーダーライブラリで生成したノードシェーダーを、エディターの起動時（スクリプトの再読み込み時）と
    /// プレイモードを抜けたときに作り直す。
    /// .cginc の構造体にフィールドが増えると、増える前に生成した .shader は
    /// 「variable 'pN1' used without having been completely initialized」のようなエラーでコンパイルできなくなるため。
    /// 生成した .shader の先頭の版数（BNShaderGen.LibraryVersion）が古いものだけを対象にする。
    /// バッチモードでは動かさない（コマンドラインでビルドするときは先に BNRebuild.RebuildAllBatch を呼ぶ）
    [InitializeOnLoad]
    static class BNStaleShaderUpdater
    {
        const string FailedKey = "NoodleShader.NodeEditor.StaleFailedGraphs";
        const string OrphansCheckedKey = "NoodleShader.NodeEditor.StaleOrphansChecked";

        static BNStaleShaderUpdater()
        {
            if (Application.isBatchMode) return;
            EditorApplication.delayCall += Run;
            // Enter Play Mode Options でドメインの再読み込みを切っていると、プレイモードを抜けても上は走らない
            EditorApplication.playModeStateChanged += s => { if (s == PlayModeStateChange.EnteredEditMode) EditorApplication.delayCall += Run; };
        }

        static bool Ja => EditorPrefs.GetBool("NoodleShader.NodeEditor.Ja", true);

        /// 生成したノードシェーダーで、版数が古い（または版数がない）もの。
        /// GraphGUID の行は 2026-10-27 より前に生成したものにはないので、それだけでは判定しない
        /// （先頭の「自動生成: Noodle Shader」の行かグラフのパスの行があれば生成したものとみなす）
        static bool IsStale(Shader s)
        {
            if (s == null) return false;
            var path = AssetDatabase.GetAssetPath(s);
            return IsGenerated(path) && LibVersion(path) < BNShaderGen.LibraryVersion;
        }

        static int LibVersion(string path)
        {
            BNBuild.ReadHeader(path, out _, out _, out var ver);
            return ver;
        }

        static bool IsGenerated(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            BNBuild.ReadHeader(path, out var guid, out var graphPath, out _);
            if (!string.IsNullOrEmpty(guid) || !string.IsNullOrEmpty(graphPath)) return true;
            using (var r = new StreamReader(path))
            {
                var first = r.ReadLine();
                // 旧名「BlenderPort Node Editor」で生成したものも対象にする
                return first != null && first.StartsWith("//") && (first.Contains("Noodle Shader") || first.Contains("BlenderPort Node Editor"));
            }
        }

        // ---- 作り直せないシェーダーの書き換え -------------------------------------------
        // グラフがない（.shader と .mat だけ配布された）・グラフにエラーがあって作り直せないシェーダーは、
        // 古い生成コードのままだとコンパイルできないので、ファイルを直接直す。
        //   版数 1 → 2: 「BNPrincipled pN1;」を「BNPrincipled pN1 = (BNPrincipled)0;」にする
        //   版数 2 → 3: 旧名 BlenderPort（Assets/BlenderPort に置いていた版）からの移行。
        //               インクルードのパスをパッケージの場所へ、CustomEditor を新しい名前空間へ書き換える
        const int PatchTargetVersion = 3;
        static readonly Regex PrincipledDecl = new Regex(@"\bBNPrincipled\s+(\w+)\s*;");
        static readonly Regex LegacyInclude = new Regex(@"#include\s+""[^""]*/NodeEditor/Shaders/(BN\w+\.cginc)""");
        const string LegacyCustomEditor = "CustomEditor \"BlenderPort.NodeEditor.BNMaterialGUI\"";

        /// 直したら true
        internal static bool PatchInPlace(string path)
        {
            if (!IsGenerated(path) || LibVersion(path) >= PatchTargetVersion) return false;
            var text = File.ReadAllText(path);
            var nl = text.Contains("\r\n") ? "\r\n" : "\n";
            text = PrincipledDecl.Replace(text, "BNPrincipled $1 = (BNPrincipled)0;");
            var includeDir = BNBuild.IncludeDir();
            text = LegacyInclude.Replace(text, m => "#include \"" + includeDir + "/" + m.Groups[1].Value + "\"");
            text = text.Replace(LegacyCustomEditor, "CustomEditor \"NoodleShader.NodeEditor.BNMaterialGUI\"");
            var verLine = BNBuild.LibVersionHeader + PatchTargetVersion;
            var lines = text.Split(new[] { nl }, System.StringSplitOptions.None).ToList();
            int idx = lines.FindIndex(l => l.StartsWith(BNBuild.LibVersionHeader));
            if (idx >= 0) lines[idx] = verLine;
            else
            {
                // 先頭のコメント行の最後に足す
                int at = 0;
                while (at < lines.Count && lines[at].StartsWith("//")) at++;
                lines.Insert(at, verLine);
            }
            File.WriteAllText(path, string.Join(nl, lines), new UTF8Encoding(false));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            return true;
        }

        static List<string> PatchAll(IEnumerable<string> paths)
        {
            var patched = new List<string>();
            foreach (var p in paths.Distinct())
            {
                try { if (PatchInPlace(p)) patched.Add(p); }
                catch (System.Exception e) { Debug.LogWarning($"[Noodle Shader] {p}: {e.Message}"); }
            }
            return patched;
        }

        static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;   // プレイモードを抜けたとき（EnteredEditMode）に行う
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += Run;
                return;
            }

            // 対象はグラフが今使っているシェーダーだけ（プロジェクトのシェーダーを全部開かない）。
            // このセッションで作り直しに失敗したグラフは、再読み込みのたびに繰り返さない
            var failedGuids = new HashSet<string>(SessionState.GetString(FailedKey, "").Split(new[] { ';' }, System.StringSplitOptions.RemoveEmptyEntries));
            var graphs = BNRebuild.FindAllGraphs();
            var stale = graphs.Where(g => IsStale(g.shader) && BNBuild.ShaderOwner(g.shader, g, graphs) == g
                                          && !failedGuids.Contains(BNBuild.GraphGuid(g))).ToList();

            if (stale.Count > 0)
            {
                int ok = 0;
                var failed = new List<string>();
                try
                {
                    for (int i = 0; i < stale.Count; i++)
                    {
                        var g = stale[i];
                        var path = AssetDatabase.GetAssetPath(g);
                        EditorUtility.DisplayProgressBar("Noodle Shader", (Ja ? "古いノードシェーダーを更新: " : "Updating old node shader: ") + path, (float)i / stale.Count);
                        BNBuild.PrimeBindings(g);
                        var st = BNBuild.Compile(g, true);
                        if (st.errors.Count > 0)
                        {
                            failed.Add(path + ": " + string.Join(" / ", st.errors.Take(3)));
                            failedGuids.Add(BNBuild.GraphGuid(g));
                        }
                        else ok++;
                        EditorUtility.SetDirty(g);
                        if (g.material != null) EditorUtility.SetDirty(g.material);
                    }
                }
                finally
                {
                    EditorUtility.ClearProgressBar();
                    AssetDatabase.SaveAssets();
                }
                SessionState.SetString(FailedKey, string.Join(";", failedGuids));
                if (ok > 0)
                    Debug.Log("[Noodle Shader] " + (Ja
                        ? $"シェーダーライブラリの更新に合わせて、古いノードシェーダー {ok} 個を作り直しました"
                        : $"Rebuilt {ok} node shader(s) generated with an older shader library"));
                if (failed.Count > 0)
                    Debug.LogWarning("[Noodle Shader] " + (Ja
                        ? "古いノードシェーダーを作り直せませんでした（グラフのエラーを直してから再構築してください）:\n"
                        : "Failed to rebuild old node shader(s) (fix the graph errors, then rebuild):\n") + string.Join("\n", failed));
            }

            // 作り直せなかった（グラフのエラーなど）グラフのシェーダーは、ファイルを直接直す
            var leftover = graphs.Where(g => IsStale(g.shader)).Select(g => AssetDatabase.GetAssetPath(g.shader)).ToList();
            var patched = PatchAll(leftover);

            // グラフのないシェーダーは作り直せないので、ファイルを直接直す。シェーダーを読み込んで調べるので、セッションで一度だけ
            if (!SessionState.GetBool(OrphansCheckedKey, false))
            {
                SessionState.SetBool(OrphansCheckedKey, true);
                var orphans = BNRebuild.FindOrphanShaders(graphs).Where(IsStale).Select(AssetDatabase.GetAssetPath).ToList();
                patched.AddRange(PatchAll(orphans));
                var rest = orphans.Where(p => !patched.Contains(p) && IsStale(AssetDatabase.LoadAssetAtPath<Shader>(p))).ToList();
                if (rest.Count > 0)
                {
                    Debug.LogWarning("[Noodle Shader] " + (Ja
                        ? "グラフ（.asset）が見つからないため作り直せない、古いノードシェーダーがあります。コンパイルエラーになる場合は、グラフから書き出し直してください:\n"
                        : "Old node shader(s) without a graph (.asset) cannot be rebuilt. If they fail to compile, re-export them from their graph:\n")
                        + string.Join("\n", rest));
                }
            }
            if (patched.Count > 0)
            {
                Debug.Log("[Noodle Shader] " + (Ja
                    ? $"作り直せない古いノードシェーダー {patched.Count} 個を、新しいシェーダーライブラリでコンパイルできるように書き換えました:\n"
                    : $"Patched {patched.Count} old node shader(s) that could not be rebuilt so they compile with the current shader library:\n")
                    + string.Join("\n", patched));
            }
        }
    }
}
