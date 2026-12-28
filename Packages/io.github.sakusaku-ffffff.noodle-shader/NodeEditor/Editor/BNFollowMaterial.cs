// Noodle Shader — マテリアル（.mat）の名前・場所を真として、グラフ（.asset）とシェーダー（.shader）を追従させる
//   Project でノードマテリアルの .mat の名前を変える / 別のフォルダへ移すと、同じ名前・場所へグラフとシェーダーも移す
//   シェーダーの内部名（Shader.Find などで使う名前）は変えないので、文字列での参照は切れない
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace NoodleShader.NodeEditor
{
    public class BNFollowMaterial : AssetPostprocessor
    {
        static bool Ja => EditorPrefs.GetBool("NoodleShader.NodeEditor.Ja", true);

        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            // 複製や再インポートで、同じシェーダーを使うマテリアル（サブアセットを含む）が増減する。
            // インポート中は一覧を破棄するだけにし、次に非公開の値を書き込むときに探し直す。
            BNBuild.InvalidateSiblingMaterials();

            // Ctrl+D で複製したグラフは、複製元のシェーダー・マテリアルを指したままなので、すぐに専用のものへ分ける
            List<string> assets = null;
            foreach (var p in imported)
                if (p.EndsWith(".asset", System.StringComparison.OrdinalIgnoreCase))
                    (assets ?? (assets = new List<string>())).Add(p);
            if (assets != null) BNRepair.QueueSeparateDuplicates(assets);

            List<string> mats = null;
            foreach (var p in moved)
                if (p.EndsWith(".mat", System.StringComparison.OrdinalIgnoreCase))
                    (mats ?? (mats = new List<string>())).Add(p);
            if (mats == null) return;
            // 移動中のインポート処理の中でファイルを動かさない
            EditorApplication.delayCall += () => Follow(mats);
        }

        static void Follow(List<string> matPaths)
        {
            var graphs = BNRebuild.FindAllGraphs();
            foreach (var matPath in matPaths)
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                if (m == null) continue;
                var users = graphs.Where(g => g.material == m).ToList();
                if (users.Count != 1) continue;   // 共有していたら誰に合わせるか決められないので何もしない
                foreach (var msg in SyncToMaterial(users[0], graphs))
                    if (msg.StartsWith("!")) Debug.LogWarning("[Noodle Shader] " + msg.Substring(1));
            }
        }

        /// グラフ（.asset）と自分のシェーダー（.shader）を、マテリアル（.mat）の名前・場所に合わせる
        /// 戻り値: 移したものの一覧（失敗は先頭に ! が付く）。マテリアルがない / ほかのグラフと共有しているときは何もしない
        public static List<string> SyncToMaterial(BNGraph g, List<BNGraph> graphs)
        {
            var result = new List<string>();
            var m = g != null ? g.material : null;
            var matPath = m != null ? AssetDatabase.GetAssetPath(m) : null;
            if (string.IsNullOrEmpty(matPath) || graphs.Count(x => x.material == m) != 1) return result;
            var dir = System.IO.Path.GetDirectoryName(matPath).Replace('\\', '/');
            var name = System.IO.Path.GetFileNameWithoutExtension(matPath);

            Move(AssetDatabase.GetAssetPath(g), dir, name, ".asset", result);
            if (g.shader != null && BNBuild.ShaderOwner(g.shader, g, graphs) == g)
                Move(AssetDatabase.GetAssetPath(g.shader), dir, name, ".shader", result);
            return result;
        }

        static void Move(string from, string dir, string name, string ext, List<string> result)
        {
            if (string.IsNullOrEmpty(from)) return;
            var to = dir + "/" + name + ext;
            if (from == to) return;
            var err = AssetDatabase.MoveAsset(from, to);
            result.Add(string.IsNullOrEmpty(err)
                ? from + " → " + to
                : "!" + (Ja ? "マテリアルに合わせて移せませんでした: " : "Could not follow material: ") + from + " → " + to + "\n" + err);
        }
    }
}
