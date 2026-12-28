// Noodle Shader — 名前の変更や複製で飛んだシェーダー / マテリアルの参照を直す
//   メニュー: Tools > Noodle Shader > ノードマテリアルの参照を修復
//   直すもの: 複数のグラフが同じシェーダー・マテリアルを指している（名前を変えたあとに同じ名前で作った、Ctrl+D で複製した）
//             グラフのシェーダー・マテリアルの参照が切れている / マテリアルのシェーダーがグラフのものと違う
//   自動: Ctrl+D で複製したグラフは、取り込まれた時点でコンパイルして専用のシェーダー・マテリアルに分ける
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace NoodleShader.NodeEditor
{
    public static class BNRepair
    {
        static bool Ja => EditorPrefs.GetBool("NoodleShader.NodeEditor.Ja", true);

        [MenuItem("Tools/Noodle Shader/ノードマテリアルの参照を修復 (Repair Node Material References)")]
        static void RepairMenu()
        {
            var graphs = BNRebuild.FindAllGraphs();
            var problems = new List<string>();
            var targets = FindBroken(graphs, problems);
            var lost = FindLostShaderMaterials(graphs);
            foreach (var m in lost)
                problems.Add((Ja ? "シェーダーが見つからないノードマテリアル（手動でシェーダーを選んでください）: " : "Node material without shader (set it manually): ")
                             + AssetDatabase.GetAssetPath(m));
            if (problems.Count == 0)
            {
                EditorUtility.DisplayDialog("Noodle Shader", Ja ? "参照の飛んだノードマテリアルは見つかりませんでした" : "No broken references found", "OK");
                return;
            }
            var report = (Ja ? "見つかった問題:\n" : "Problems found:\n") + string.Join("\n", problems);
            Debug.Log("[Noodle Shader] " + report);
            if (targets.Count == 0)
            {
                EditorUtility.DisplayDialog("Noodle Shader", Shorten(report), "OK");
                return;
            }
            var msg = Shorten(report) + "\n\n" + (Ja
                ? $"{targets.Count} 個のグラフを作り直して、それぞれ専用のシェーダー・マテリアルに分けます。\n共有していたものはパスの名前で持ち主を決め、持ち主でない側には新しいファイルを作ります。"
                : $"Rebuild {targets.Count} graph(s) so each one has its own shader and material.");
            if (!EditorUtility.DisplayDialog("Noodle Shader", msg, Ja ? "修復" : "Repair", Ja ? "キャンセル" : "Cancel")) return;
            BNRebuild.ShowResult(BNRebuild.Rebuild(targets, new List<Shader>()));
        }

        /// 参照がおかしいグラフ（problems に理由を足す）
        public static List<BNGraph> FindBroken(List<BNGraph> graphs, List<string> problems)
        {
            var set = new HashSet<BNGraph>();
            foreach (var grp in graphs.Where(g => g.shader != null).GroupBy(g => g.shader).Where(x => x.Count() > 1))
                foreach (var g in grp)
                    Add(set, problems, g, (Ja ? "ほかのグラフとシェーダーを共有 " : "shares shader ") + AssetDatabase.GetAssetPath(grp.Key));
            foreach (var grp in graphs.Where(g => g.material != null).GroupBy(g => g.material).Where(x => x.Count() > 1))
                foreach (var g in grp)
                    Add(set, problems, g, (Ja ? "ほかのグラフとマテリアルを共有 " : "shares material ") + AssetDatabase.GetAssetPath(grp.Key));
            foreach (var g in graphs)
            {
                if (g.shader == null) Add(set, problems, g, Ja ? "シェーダーの参照が切れている" : "shader reference is missing");
                else if (BNBuild.ShaderOwner(g.shader, g, graphs) != g)
                    Add(set, problems, g, (Ja ? "ほかのグラフのシェーダーを指している " : "points to another graph's shader ") + AssetDatabase.GetAssetPath(g.shader));
                if (g.material == null) Add(set, problems, g, Ja ? "マテリアルの参照が切れている" : "material reference is missing");
                else if (g.shader != null && g.material.shader != g.shader)
                    Add(set, problems, g, (Ja ? "マテリアルのシェーダーがグラフのものと違う " : "material uses a different shader ") + AssetDatabase.GetAssetPath(g.material));
            }
            return set.ToList();
        }

        static void Add(HashSet<BNGraph> set, List<string> problems, BNGraph g, string why)
        {
            set.Add(g);
            problems.Add(AssetDatabase.GetAssetPath(g) + ": " + why);
        }

        /// シェーダーが消えたノードマテリアル（グラフが指していないもの。どのグラフのものか決められないので報告だけ）
        static List<Material> FindLostShaderMaterials(List<BNGraph> graphs)
        {
            var owned = new HashSet<Material>(graphs.Where(g => g.material != null).Select(g => g.material));
            var r = new List<Material>();
            foreach (var guid in AssetDatabase.FindAssets("t:Material"))
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                if (m == null || owned.Contains(m)) continue;
                if (m.shader != null && m.shader.name != "Hidden/InternalErrorShader") continue;
                if (HasSavedProperty(m, "_BN_EnvMode")) r.Add(m);
            }
            return r;
        }

        /// マテリアルに保存されているプロパティ（シェーダーがなくても残っている）
        static bool HasSavedProperty(Material m, string name)
        {
            var floats = new SerializedObject(m).FindProperty("m_SavedProperties.m_Floats");
            if (floats == null) return false;
            for (int i = 0; i < floats.arraySize; i++)
                if (floats.GetArrayElementAtIndex(i).FindPropertyRelative("first")?.stringValue == name) return true;
            return false;
        }

        // ---- 複製したグラフの自動分離 ----------------------------------------------------
        // Ctrl+D で複製したグラフは、複製元と同じシェーダー・マテリアルを指している。
        // 開いてコンパイルするまでそのままだと、複製元をコンパイルしたときに複製を使っているものの見た目も変わるので、
        // 取り込まれた時点でコンパイルして専用のシェーダー・マテリアルに分ける（複製元のファイルと値は変えない）

        static readonly HashSet<string> pendingDuplicates = new HashSet<string>();

        /// 取り込まれたアセットのうち、複製したグラフを次のエディター更新で分ける
        internal static void QueueSeparateDuplicates(IEnumerable<string> assetPaths)
        {
            // バッチモードでは動かさない（コマンドラインでは RebuildAllBatch / 参照の修復で分ける）
            if (Application.isBatchMode) return;
            bool queued = pendingDuplicates.Count > 0;
            foreach (var p in assetPaths) pendingDuplicates.Add(p);
            // インポートの処理中にアセットを作らない
            if (!queued && pendingDuplicates.Count > 0) EditorApplication.delayCall += SeparateDuplicates;
        }

        static void SeparateDuplicates()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += SeparateDuplicates;
                return;
            }
            var paths = pendingDuplicates.ToList();
            pendingDuplicates.Clear();
            var candidates = paths.Where(p => AssetDatabase.GetMainAssetTypeAtPath(p) == typeof(BNGraph))
                                  .Select(p => AssetDatabase.LoadAssetAtPath<BNGraph>(p))
                                  .Where(g => g != null && g.shader != null)
                                  .ToList();
            var copies = candidates.Where(IsCopyOfAnotherGraph).ToList();
            if (copies.Count == 0) return;

            var separated = new List<string>();
            var failed = new List<string>();
            try
            {
                foreach (var g in copies)
                {
                    var path = AssetDatabase.GetAssetPath(g);
                    // 再構築と同じ手順: 対応表を作ってからコンパイルする（共有していたマテリアルの値は引き継ぐ）
                    BNBuild.PrimeBindings(g);
                    var st = BNBuild.Compile(g);
                    if (st.errors.Count > 0) failed.Add(path + ": " + string.Join(" / ", st.errors.Take(3)));
                    else separated.Add(path);
                    EditorUtility.SetDirty(g);
                    if (g.material != null) EditorUtility.SetDirty(g.material);
                }
            }
            finally
            {
                AssetDatabase.SaveAssets();
            }
            SceneView.RepaintAll();
            if (separated.Count > 0)
                Debug.Log("[Noodle Shader] " + (Ja
                    ? "複製したグラフを、複製元と別のシェーダー・マテリアルに分けました:\n"
                    : "Gave duplicated graph(s) their own shader and material:\n") + string.Join("\n", separated));
            if (failed.Count > 0)
                Debug.LogWarning("[Noodle Shader] " + (Ja
                    ? "複製したグラフにエラーがあり、複製元とシェーダー・マテリアルを共有したままです。エラーを直してコンパイルするか、Tools > Noodle Shader > ノードマテリアルの参照を修復 を実行してください:\n"
                    : "Duplicated graph(s) have errors and still share the shader and material with the original. Fix the errors and compile, or run Tools > Noodle Shader > Repair Node Material References:\n")
                    + string.Join("\n", failed));
        }

        /// ほかのグラフのシェーダーを指しているか（シェーダーの先頭の GUID が別のグラフで、そのグラフも同じシェーダーを使っている）。
        /// GUID のない古いシェーダーは持ち主を確実に決められないので対象にしない（開いてコンパイルしたとき・参照の修復で分ける）
        static bool IsCopyOfAnotherGraph(BNGraph g)
        {
            BNBuild.ReadHeader(AssetDatabase.GetAssetPath(g.shader), out var guid, out _, out _);
            if (string.IsNullOrEmpty(guid) || guid == BNBuild.GraphGuid(g)) return false;
            var owner = AssetDatabase.LoadAssetAtPath<BNGraph>(AssetDatabase.GUIDToAssetPath(guid));
            return owner != null && owner != g && owner.shader == g.shader;
        }

        static string Shorten(string s)
        {
            var lines = s.Split('\n');
            return string.Join("\n", lines.Take(10)) + (lines.Length > 10 ? (Ja ? "\n…（続きはコンソール）" : "\n… (see Console)") : "");
        }
    }
}
