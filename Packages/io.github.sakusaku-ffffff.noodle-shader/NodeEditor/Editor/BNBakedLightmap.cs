// Noodle Shader — ライトマップをマテリアルのテクスチャから読むモード（BN_BAKED_LM_TEX）の設定
//   区間ごとに別のシーンでベイクしたライトマップを、レンダラーごとのマテリアル（Material Variant）に持たせる。
//   VRChat の Udon からは LightmapSettings.lightmaps / Renderer.lightmapIndex を書き換えられないので、
//   実行時のスクリプトなしでライトマップを表示するための仕組み。
//   メニュー: Tools > Noodle Shader > 選択したレンダラーのライトマップをマテリアルへ移す
//   スクリプト: BNBakedLightmap.Apply / MoveToMaterials（利用側の結合処理から呼ぶ）
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace NoodleShader.NodeEditor
{
    public static class BNBakedLightmap
    {
        public const string KeywordTex = "BN_BAKED_LM_TEX";
        public const string KeywordDir = "BN_BAKED_LM_DIR";
        const string PropTex = "_BN_BakedLMTex";
        const string PropLightmap = "_BN_BakedLM";
        const string PropDirOn = "_BN_BakedLMDirOn";
        const string PropDir = "_BN_BakedLMDir";
        const string PropDirect = "_BN_BakedLMDirect";

        static bool Ja => EditorPrefs.GetBool("NoodleShader.NodeEditor.Ja", true);

        /// このマテリアルのシェーダーがテクスチャのライトマップに対応しているか（ワールド用 = ライトマップ対応のノードシェーダー）
        public static bool Supports(Material m) => m != null && m.shader != null && m.HasProperty(PropLightmap) && m.HasProperty(PropTex);

        /// マテリアルにライトマップを設定する。トグルのプロパティとキーワードを両方そろえる
        /// （キーワードだけを有効にすると、インスペクターで触ったときにプロパティの値で上書きされる）
        /// scaleOffset: Renderer.lightmapScaleOffset。dir: 指向性ライトマップ（なければ null）
        /// sunInLightmap: ライトマップに太陽の直接光が入っているか（null なら今の値のまま）
        public static void Apply(Material m, Texture2D lightmap, Texture2D dir, Vector4 scaleOffset, bool? sunInLightmap = null)
        {
            if (!Supports(m)) return;
            Undo.RecordObject(m, "Set Baked Lightmap");
            m.SetTexture(PropLightmap, lightmap);
            m.SetTextureScale(PropLightmap, new Vector2(scaleOffset.x, scaleOffset.y));
            m.SetTextureOffset(PropLightmap, new Vector2(scaleOffset.z, scaleOffset.w));
            m.SetFloat(PropTex, 1f);
            m.EnableKeyword(KeywordTex);
            bool useDir = dir != null;
            m.SetTexture(PropDir, dir);
            m.SetFloat(PropDirOn, useDir ? 1f : 0f);
            if (useDir) m.EnableKeyword(KeywordDir); else m.DisableKeyword(KeywordDir);
            if (sunInLightmap.HasValue && m.HasProperty(PropDirect)) m.SetFloat(PropDirect, sunInLightmap.Value ? 0f : 1f);
            EditorUtility.SetDirty(m);
        }

        /// テクスチャのライトマップをやめる（Unity のライトマップ / ライトプローブに戻る）
        public static void Clear(Material m)
        {
            if (!Supports(m)) return;
            Undo.RecordObject(m, "Clear Baked Lightmap");
            m.SetFloat(PropTex, 0f);
            m.SetFloat(PropDirOn, 0f);
            m.DisableKeyword(KeywordTex);
            m.DisableKeyword(KeywordDir);
            EditorUtility.SetDirty(m);
        }

        /// 1 回の実行（複数のレンダラー）で共有する情報
        public class Session
        {
            internal readonly HashSet<Material> claimed = new HashSet<Material>();   // この実行で書き換えた Variant
            Dictionary<Material, HashSet<Renderer>> users;                           // 開いているシーンでそのマテリアルを使っているレンダラー

            /// r 以外のレンダラーもこのマテリアルを使っているか（共有している Variant は書き換えず、新しく作る）
            internal bool UsedByOthers(Material m, Renderer r)
            {
                if (users == null)
                {
                    users = new Dictionary<Material, HashSet<Renderer>>();
                    foreach (var x in Object.FindObjectsOfType<Renderer>(true))
                        foreach (var sm in x.sharedMaterials)
                        {
                            if (sm == null) continue;
                            if (!users.TryGetValue(sm, out var set)) users[sm] = set = new HashSet<Renderer>();
                            set.Add(x);
                        }
                }
                return users.TryGetValue(m, out var s) && s.Any(x => x != r);
            }

            /// レンダラーのマテリアルを差し替えたことを覚える（差し替える前のマテリアルの利用者から外す）
            internal void Reassigned(Renderer r, Material[] before, Material[] after)
            {
                if (users == null) return;
                foreach (var m in before)
                    if (m != null && !after.Contains(m) && users.TryGetValue(m, out var set)) set.Remove(r);
                foreach (var m in after)
                {
                    if (m == null) continue;
                    if (!users.TryGetValue(m, out var set)) users[m] = set = new HashSet<Renderer>();
                    set.Add(r);
                }
            }
        }

        /// ライトマップに太陽の直接光が入っているか（今のシーンのベイク設定から判断する）。判断できなければ null
        ///   メインのディレクショナルライト（RenderSettings.sun、なければいちばん明るいもの）が
        ///   Baked → 含む / Realtime → 含まない / Mixed → Subtractive なら含む、Baked Indirect・Shadowmask なら含まない
        public static bool? SunInLightmap()
        {
            var sun = RenderSettings.sun;
            if (sun == null || sun.type != LightType.Directional)
                sun = Object.FindObjectsOfType<Light>().Where(l => l.type == LightType.Directional && l.isActiveAndEnabled)
                            .OrderByDescending(l => l.intensity).FirstOrDefault();
            if (sun == null) return null;
            switch (sun.lightmapBakeType)
            {
                case LightmapBakeType.Baked: return true;
                case LightmapBakeType.Realtime: return false;
            }
            try
            {
                return Lightmapping.lightingSettings.mixedBakeMode == MixedLightingMode.Subtractive;
            }
            catch (System.Exception)
            {
                return null;   // Lighting Settings のアセットがないシーン
            }
        }

        /// レンダラーの今のライトマップ（今のシーンの LightmapSettings）を、マテリアルの枠ごとの Material Variant に移す。
        /// 親はレンダラーが今使っているマテリアル。このフォルダーに作った Variant で、ほかのレンダラーと共有していなければ、その Variant をそのまま書き換える。
        /// 親のマテリアル（グラフのマテリアル）を再構築すると、Variant は上書きしたライトマップ以外を引き継ぐ。
        /// sunInLightmap: ライトマップに太陽の直接光が入っているか（null なら SunInLightmap() で判断する）
        /// session: 複数のレンダラーをまとめて処理するときは同じものを渡す（共有している Variant を書き換えないため）
        /// 戻り値: 割り当てたマテリアルの数。ライトマップのないレンダラー / 対応していないマテリアルの枠は飛ばす
        public static int MoveToMaterials(Renderer r, string folder, List<string> log = null, bool? sunInLightmap = null, Session session = null)
        {
            if (r == null) return 0;
            session = session ?? new Session();
            var lightmaps = LightmapSettings.lightmaps;
            int idx = r.lightmapIndex;
            if (idx < 0 || idx >= lightmaps.Length || lightmaps[idx].lightmapColor == null)
            {
                log?.Add((Ja ? "ライトマップがありません: " : "No lightmap: ") + r.name);
                return 0;
            }
            var data = lightmaps[idx];
            var dir = LightmapSettings.lightmapsMode == LightmapsMode.CombinedDirectional ? data.lightmapDir : null;
            var st = r.lightmapScaleOffset;
            var sun = sunInLightmap ?? SunInLightmap();

            if (!AssetDatabase.IsValidFolder(folder)) CreateFolder(folder);
            var mats = r.sharedMaterials;
            int count = 0;
            for (int i = 0; i < mats.Length; i++)
            {
                var src = mats[i];
                if (!Supports(src))
                {
                    if (src != null) log?.Add((Ja ? "対応していないマテリアル（ワールド用のノードマテリアルではない）: " : "Unsupported material: ") + r.name + " / " + src.name);
                    continue;
                }
                Material m;
                if (OwnVariant(src, folder) && !session.UsedByOthers(src, r) && session.claimed.Add(src)) m = src;
                else
                {
                    var parent = OwnVariant(src, folder) ? BaseOf(src) : src;   // Variant の Variant にはしない
                    m = FindOrCreateVariant(parent, folder, r.name + "_" + i + "_" + parent.name, r, session);
                }
                Apply(m, data.lightmapColor, dir, st, sun);
                mats[i] = m;
                count++;
            }
            if (count > 0)
            {
                session.Reassigned(r, r.sharedMaterials, mats);
                Undo.RecordObject(r, "Move Lightmap To Material");
                r.sharedMaterials = mats;
                EditorUtility.SetDirty(r);
            }
            return count;
        }

        /// このフォルダーに作った、親のある Variant か
        static bool OwnVariant(Material m, string folder)
        {
#if UNITY_2022_1_OR_NEWER
            if (m.parent == null) return false;
#endif
            var path = AssetDatabase.GetAssetPath(m);
            return !string.IsNullOrEmpty(path) && path.StartsWith(folder.TrimEnd('/') + "/");
        }

        static Material BaseOf(Material m)
        {
#if UNITY_2022_1_OR_NEWER
            if (m.parent != null) return m.parent;
#endif
            return m;
        }

        /// 同じ名前の Variant が残っていて（Undo で割り当てだけ戻った場合など）、同じ親で誰も使っていなければ使い回す。なければ新しく作る
        /// （アセットの作成は Undo で確実には消せないので、残ったものを使い回して増えないようにする）
        static Material FindOrCreateVariant(Material parent, string folder, string name, Renderer r, Session session)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            var basePath = folder.TrimEnd('/') + "/" + name + ".mat";
            var left = AssetDatabase.LoadAssetAtPath<Material>(basePath);
            if (left != null && BaseOf(left) == parent && left != parent && !session.UsedByOthers(left, r) && session.claimed.Add(left))
                return left;

            var v = new Material(parent);
#if UNITY_2022_1_OR_NEWER
            v.parent = parent;   // Material Variant: 上書きしたプロパティ以外は親に追従する
#endif
            var path = AssetDatabase.GenerateUniqueAssetPath(basePath);
            v.name = Path.GetFileNameWithoutExtension(path);
            AssetDatabase.CreateAsset(v, path);
            session.claimed.Add(v);
            return v;
        }

        static void CreateFolder(string folder)
        {
            var parts = folder.TrimEnd('/').Split('/');
            var cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                var next = cur + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(cur, parts[i]);
                cur = next;
            }
        }

        // ---- メニュー -----------------------------------------------------------------
        [MenuItem("Tools/Noodle Shader/選択したレンダラーのライトマップをマテリアルへ移す (Move Lightmap To Material)")]
        static void MoveSelectedMenu()
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (string.IsNullOrEmpty(scene.path))
            {
                EditorUtility.DisplayDialog("Noodle Shader", Ja ? "先にシーンを保存してください（マテリアルをシーンの隣のフォルダーに作ります）" : "Save the scene first", "OK");
                return;
            }
            var renderers = new List<Renderer>();
            foreach (var go in Selection.gameObjects)
                foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                    if (!renderers.Contains(r)) renderers.Add(r);
            if (renderers.Count == 0)
            {
                EditorUtility.DisplayDialog("Noodle Shader", Ja ? "レンダラーを選択してください" : "Select renderers", "OK");
                return;
            }
            var folder = Path.GetDirectoryName(scene.path).Replace('\\', '/') + "/" + Path.GetFileNameWithoutExtension(scene.path) + "_BakedLM";
            var log = new List<string>();
            int total = 0;
            var sun = SunInLightmap();
            if (sun == null) log.Add(Ja ? "太陽の直接光がライトマップに入っているか判断できないので、「ライトマップの太陽」は今の値のままにしました"
                                        : "Could not tell whether the sun is in the lightmap; kept the current Lightmap Sun setting");
            // 複数のレンダラー・マテリアルの変更を Undo 1 回で戻せるようにまとめる
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Move Lightmap To Material");
            var session = new Session();
            foreach (var r in renderers) total += MoveToMaterials(r, folder, log, sun, session);
            Undo.CollapseUndoOperations(group);
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(scene);
            foreach (var l in log) Debug.LogWarning("[Noodle Shader] " + l);
            EditorUtility.DisplayDialog("Noodle Shader",
                (Ja ? $"{total} 個のマテリアルにライトマップを設定しました: {folder}" : $"Set lightmaps on {total} material(s): {folder}")
                + (log.Count > 0 ? (Ja ? $"\n飛ばしたもの {log.Count} 件（コンソールを見てください）" : $"\nSkipped {log.Count} (see Console)") : ""), "OK");
        }
    }
}
