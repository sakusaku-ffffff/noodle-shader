// Noodle Shader — 既存の lilToon マテリアルをノードマテリアルに変換する
//   メニュー: Tools > Noodle Shader > lilToonマテリアルを変換（Project のマテリアル・ヒエラルキーのオブジェクトの両方）
//             Project の右クリック > Noodle Shader > lilToonマテリアルを変換
//   元のマテリアルは変更しない。同じフォルダーに <名前>_Noodle の .asset / .shader / .mat を作る。
//   lil_common_frag.hlsl（lilToon 2.4.1）の計算の順番をノードで組み直す。使っていない機能のノードは作らない。
//   ノードで表せない機能は飛ばして、マテリアルごとに警告へ出す。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace NoodleShader.NodeEditor
{
    public static class BNLilConvert
    {
        public class Result
        {
            public Material source;
            public BNGraph graph;
            public string error;                                         // 変換できなかった理由（変換できたら null）
            public readonly List<string> warnings = new List<string>();  // 反映していない・近似の機能
            public Material Converted => graph != null ? graph.material : null;
        }

        static bool Ja => EditorPrefs.GetBool("NoodleShader.NodeEditor.Ja", true);
        static string T(string ja, string en) => Ja ? ja : en;

        // ---- 判定 ---------------------------------------------------------------------
        public static bool IsLilToon(Material m) =>
            m != null && m.shader != null && m.shader.name.IndexOf("lilToon", StringComparison.OrdinalIgnoreCase) >= 0
            && m.HasProperty("_MainTex") && m.HasProperty("_LightMinLimit");

        /// 変換の対象にできない種類（面を増やす・ほかのメッシュに重ねる専用のシェーダー）なら理由
        static string Unsupported(Material m)
        {
            var n = m.shader.name;
            int mode = n.Contains("Multi") && m.HasProperty("_TransparentMode") ? Mathf.RoundToInt(m.GetFloat("_TransparentMode")) : 0;
            string kind = n.Contains("FurOnly") ? "FurOnly" : n.Contains("FakeShadow") ? "FakeShadow" : n.Contains("OutlineOnly") ? "OutlineOnly"
                        : n.Contains("Overlay") ? "Overlay" : n.Contains("Gem") || mode == 6 ? "Gem" : null;
            return kind == null ? null : T($"{kind} は変換対象外", $"{kind} is not supported");
        }

        // ---- 変換 ---------------------------------------------------------------------
        /// 1 つ変換する。folder が null なら元のマテリアルと同じフォルダー（Assets の外なら Assets/NoodleShader）
        public static Result Convert(Material src, string folder = null)
        {
            var r = new Result { source = src };
            if (!IsLilToon(src)) { r.error = T("lilToon のマテリアルではありません", "Not a lilToon material"); return r; }
            if (!BNLilToon.Installed) { r.error = BNLilNodes.MissingMessage; return r; }
            r.error = Unsupported(src);
            if (r.error != null) return r;

            if (folder == null)
            {
                var p = AssetDatabase.GetAssetPath(src);
                folder = p.StartsWith("Assets/", StringComparison.Ordinal) ? Path.GetDirectoryName(p).Replace('\\', '/') : "Assets/NoodleShader";
            }
            if (!AssetDatabase.IsValidFolder(folder)) EnsureFolder(folder);

            var g = ScriptableObject.CreateInstance<BNGraph>();
            new Builder(src, g, r).Build();
            var name = string.Join("_", src.name.Split(Path.GetInvalidFileNameChars()));
            var path = UniquePath(folder + "/" + name + "_Noodle");
            AssetDatabase.CreateAsset(g, path);
            var st = BNBuild.Compile(g);
            r.graph = g;
            if (st.errors.Count > 0) { r.error = string.Join(" / ", st.errors.Take(3)); return r; }
            ApplyMaterial(src, g.material);
            EditorUtility.SetDirty(g);
            EditorUtility.SetDirty(g.material);
            return r;
        }

        /// .asset / .shader / .mat のどれとも重ならない名前（前に変換したものを上書きしない）
        static string UniquePath(string basePath)
        {
            string p = basePath;
            for (int i = 1; File.Exists(p + ".asset") || File.Exists(p + ".shader") || File.Exists(p + ".mat"); i++) p = basePath + " " + i;
            return AssetDatabase.GenerateUniqueAssetPath(p + ".asset");
        }

        static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;
            var parent = Path.GetDirectoryName(folder).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        /// ノードではなくマテリアル共通の設定で表すもの
        static void ApplyMaterial(Material src, Material dst)
        {
            void Set(string name, float v) { if (dst.HasProperty(name)) dst.SetFloat(name, v); }
            Set("_BN_LightMin", src.GetFloat("_LightMinLimit"));
            Set("_BN_LightMax", src.HasProperty("_LightMaxLimit") ? src.GetFloat("_LightMaxLimit") : 1f);
            Set("_BN_EnvMode", 0f);   // lilToon は暗いワールドでも環境キューブマップに切り替えない
            if (src.HasProperty("_BlendOpFA")) Set("_BN_AddLightMode", Mathf.RoundToInt(src.GetFloat("_BlendOpFA")) == 4 ? 4f : 0f);
            dst.enableInstancing = src.enableInstancing;
        }

        // ---- メニュー --------------------------------------------------------------------
        const string ToolsMenu = "Tools/Noodle Shader/lilToonマテリアルを変換";
        const string AssetsMenu = "Assets/Noodle Shader/lilToonマテリアルを変換";

        /// 選択中のマテリアル（Project）と、選択中のオブジェクト以下のレンダラー（シーン）
        static List<Material> SelectedMaterials(out List<Renderer> renderers)
        {
            var set = new HashSet<Material>();
            foreach (var m in Selection.GetFiltered<Material>(SelectionMode.Assets)) if (IsLilToon(m)) set.Add(m);
            renderers = new List<Renderer>();
            foreach (var go in Selection.gameObjects)
            {
                if (EditorUtility.IsPersistent(go)) continue;   // Project のプレハブは書き換えない
                foreach (var rd in go.GetComponentsInChildren<Renderer>(true))
                {
                    var lil = rd.sharedMaterials.Where(IsLilToon).ToList();
                    if (lil.Count == 0) continue;
                    if (!renderers.Contains(rd)) renderers.Add(rd);
                    set.UnionWith(lil);
                }
            }
            return set.ToList();
        }

        [MenuItem(AssetsMenu, priority = 82)]
        static void ConvertAssetsMenu() => ConvertMenu();

        [MenuItem(AssetsMenu, true)]
        static bool ConvertAssetsValidate() => Selection.GetFiltered<Material>(SelectionMode.Assets).Any(IsLilToon);

        [MenuItem(ToolsMenu)]
        static void ConvertMenu()
        {
            if (!BNLilToon.Installed) { EditorUtility.DisplayDialog("Noodle Shader", BNLilNodes.MissingMessage, "OK"); return; }
            var mats = SelectedMaterials(out var renderers);
            if (mats.Count == 0)
            {
                EditorUtility.DisplayDialog("Noodle Shader", T("lilToonマテリアルを選択して下さい", "Select lilToon materials or objects that use them"), "OK");
                return;
            }
            bool replace = false;
            if (renderers.Count > 0)
            {
                int a = EditorUtility.DisplayDialogComplex("Noodle Shader",
                    T($"lilToonマテリアル {mats.Count}個を変換\n元マテリアルは維持", $"Convert {mats.Count} lilToon material(s). The originals are kept."),
                    T("変換して差し替え", "Convert and Replace"), T("キャンセル", "Cancel"), T("変換のみ", "Convert Only"));
                if (a == 1) return;
                replace = a == 0;
            }
            else if (!EditorUtility.DisplayDialog("Noodle Shader",
                T($"lilToonマテリアル {mats.Count}個を変換\n元マテリアルは維持", $"Convert {mats.Count} lilToon material(s). The originals are kept."),
                T("変換", "Convert"), T("キャンセル", "Cancel"))) return;

            var results = ConvertAll(mats);
            if (replace) Replace(renderers, results);
            ShowResult(results);
        }

        public static List<Result> ConvertAll(IList<Material> mats)
        {
            var results = new List<Result>();
            try
            {
                for (int i = 0; i < mats.Count; i++)
                {
                    if (EditorUtility.DisplayCancelableProgressBar("Noodle Shader", T("変換中: ", "Converting: ") + mats[i].name, (float)i / mats.Count)) break;
                    try { results.Add(Convert(mats[i])); }
                    catch (Exception e)
                    {
                        Debug.LogException(e);
                        results.Add(new Result { source = mats[i], error = e.Message });
                    }
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                AssetDatabase.SaveAssets();
            }
            return results;
        }

        /// 変換できたマテリアルだけ、レンダラーの参照を差し替える（元に戻せる）
        static void Replace(List<Renderer> renderers, List<Result> results)
        {
            var map = results.Where(r => r.error == null && r.Converted != null).ToDictionary(r => r.source, r => r.Converted);
            foreach (var rd in renderers)
            {
                var ms = rd.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < ms.Length; i++)
                    if (ms[i] != null && map.TryGetValue(ms[i], out var m)) { ms[i] = m; changed = true; }
                if (!changed) continue;
                Undo.RecordObject(rd, "Noodle Shader: Replace lilToon Materials");
                rd.sharedMaterials = ms;
                PrefabUtility.RecordPrefabInstancePropertyModifications(rd);
            }
        }

        static void ShowResult(List<Result> results)
        {
            foreach (var r in results)
            {
                if (r.error != null) Debug.LogWarning($"[Noodle Shader] {r.source.name}: " + T("変換失敗: ", "failed: ") + r.error, r.source);
                else if (r.warnings.Count > 0)
                    Debug.LogWarning($"[Noodle Shader] {r.source.name}: " + T("変換しました。次の機能は元と異なります:\n  ", "converted; these features differ from the original:\n  ")
                                     + string.Join("\n  ", r.warnings), r.Converted);
                else Debug.Log($"[Noodle Shader] {r.source.name}: " + T("変換しました", "converted"), r.Converted);
            }
            int ok = results.Count(r => r.error == null), ng = results.Count - ok, diff = results.Count(r => r.error == null && r.warnings.Count > 0);
            var done = results.Where(r => r.Converted != null && r.error == null).Select(r => (UnityEngine.Object)r.Converted).ToArray();
            if (done.Length > 0 && Selection.gameObjects.Length == 0) Selection.objects = done;
            var msg = T($"変換完了 {ok}個", $"Converted: {ok}");
            if (ng > 0) msg += "\n" + T($"変換失敗 {ng}個", $"Failed: {ng}");
            if (diff > 0) msg += "\n" + T($"見た目の差異有り {diff}個", $"With differences: {diff}");
            if (ng > 0 || diff > 0) msg += "\n" + T("詳細はコンソールを確認して下さい", "See the Console for details");
            EditorUtility.DisplayDialog("Noodle Shader", msg, "OK");
        }

        // ---- グラフの組み立て ---------------------------------------------------------------
        /// ノードの出力か定数。定数はリニアの値（1 つ = 数値、3 つ = 色・ベクトル）
        class Src
        {
            public BNNodeData node;
            public string socket;
            public float[] c;
            public bool Const => node == null;
            public bool Is(float v) => Const && c.All(x => Mathf.Abs(x - v) < 1e-5f);
            public float At(int i) => c[c.Length == 1 ? 0 : i];
        }

        class Tex { public Src rgb, a; }

        class Section
        {
            public string ja, en;
            public readonly List<BNNodeData> nodes = new List<BNNodeData>();
        }

        class Builder
        {
            readonly Material m;
            readonly BNGraph g;
            readonly Result r;
            readonly bool lite;
            readonly List<Section> sections = new List<Section>();
            readonly Dictionary<string, Tex> texCache = new Dictionary<string, Tex>();
            readonly Dictionary<string, BNNodeData> shared = new Dictionary<string, BNNodeData>();
            Section cur;

            // lilFragData に当たるもの
            Src N, origN, V, L, light, indLight, attenuation, uvMain, albedo, col, alpha, shadowmix, backfacing;
            Src visible = C(1f);   // 半透明で _Cutoff に届かない画素は 0
            bool transparent, twoSided;

            public Builder(Material m, BNGraph g, Result r)
            {
                this.m = m;
                this.g = g;
                this.r = r;
                lite = m.shader.name.Contains("Lite");
            }

            // ---- マテリアルの値 --------------------------------------------------------
            bool Has(string p) => m.HasProperty(p);
            float F(string p, float def = 0f) => Has(p) ? m.GetFloat(p) : def;
            int I(string p, int def = 0) => Mathf.RoundToInt(F(p, def));
            bool On(string p, bool def = false) => F(p, def ? 1f : 0f) > 0.5f;
            Vector4 Vec(string p, Vector4 def) => Has(p) ? m.GetVector(p) : def;
            void Warn(string ja, string en) { var s = T(ja, en); if (!r.warnings.Contains(s)) r.warnings.Add(s); }

            /// シェーダーに渡るときの色。[HDR] の色はそのまま、それ以外はリニアに変換される（lilToon の lilOptimizer と同じ判定）
            Color Col(string p, Color def)
            {
                if (!Has(p)) return def;
                var c = m.GetColor(p);
                if (PlayerSettings.colorSpace != ColorSpace.Linear) return c;
                int i = m.shader.FindPropertyIndex(p);
                bool hdr = i >= 0 && (m.shader.GetPropertyFlags(i) & ShaderPropertyFlags.HDR) != 0;
                return hdr ? c : c.linear;
            }

            // ---- 値とノード ------------------------------------------------------------
            static Src C(float v) => new Src { c = new[] { v } };
            static Src C(float x, float y, float z) => new Src { c = new[] { x, y, z } };
            static Src Rgb(Color c) => C(c.r, c.g, c.b);
            static Src Out(BNNodeData n, string socket) => new Src { node = n, socket = socket };

            BNNodeData Node(string type, params string[] props)
            {
                var n = new BNNodeData { id = g.NewId(), type = type };
                for (int i = 0; i + 1 < props.Length; i += 2) n.SetProp(props[i], props[i + 1]);
                g.nodes.Add(n);
                cur.nodes.Add(n);
                return n;
            }

            BNNodeData Shared(string type, params string[] props)
            {
                var key = type + "|" + string.Join("|", props);
                return shared.TryGetValue(key, out var n) ? n : shared[key] = Node(type, props);
            }

            void Set(BNNodeData n, string socket, Src s)
            {
                if (!s.Const)
                {
                    g.links.Add(new BNLinkData { fromNode = s.node.id, fromSocket = s.socket, toNode = n.id, toSocket = socket });
                    return;
                }
                switch (BNLibrary.Get(n.type).Input(socket).type)
                {
                    case BNType.Float: n.SetInput(socket, BNFormat.F(s.At(0))); break;
                    case BNType.Color: n.SetInput(socket, BNFormat.Arr(s.At(0), s.At(1), s.At(2), 1f)); break;
                    default: n.SetInput(socket, BNFormat.Arr(s.At(0), s.At(1), s.At(2))); break;
                }
            }

            void Begin(string ja, string en) => sections.Add(cur = new Section { ja = ja, en = en });

            // 数値の計算（両方が定数なら、ノードを作らずに計算しておく）
            Src Math2(string op, Src a, Src b, Func<float, float, float> f, bool clamp = false)
            {
                if (a.Const && b.Const) { float v = f(a.At(0), b.At(0)); return C(clamp ? Mathf.Clamp01(v) : v); }
                var n = Node("ShaderNodeMath", "operation", op, "use_clamp", clamp ? "1" : "0");
                Set(n, "Value", a);
                Set(n, "Value_001", b);
                return Out(n, "Value");
            }
            Src Mul(Src a, Src b) => a.Is(1f) ? b : b.Is(1f) ? a : a.Is(0f) || b.Is(0f) ? C(0f) : Math2("MULTIPLY", a, b, (x, y) => x * y);
            Src Add(Src a, Src b, bool clamp = false) => !clamp && a.Is(0f) ? b : !clamp && b.Is(0f) ? a : Math2("ADD", a, b, (x, y) => x + y, clamp);
            Src Sub(Src a, Src b, bool clamp = false) => Math2("SUBTRACT", a, b, (x, y) => x - y, clamp);
            Src Div(Src a, Src b, bool clamp = false) => Math2("DIVIDE", a, b, (x, y) => y == 0f ? 0f : x / y, clamp);
            Src Pow(Src a, Src b) => b.Is(1f) ? a : Math2("POWER", a, b, (x, y) => (float)Math.Pow(Math.Max(x, 0f), y));
            /// a * k + b
            Src Mad(Src a, float k, float b, bool clamp = false)
            {
                if (a.Const) { float v = a.At(0) * k + b; return C(clamp ? Mathf.Clamp01(v) : v); }
                if (k == 1f && b == 0f && !clamp) return a;
                var n = Node("ShaderNodeMath", "operation", "MULTIPLY_ADD", "use_clamp", clamp ? "1" : "0");
                Set(n, "Value", a);
                Set(n, "Value_001", C(k));
                Set(n, "Value_002", C(b));
                return Out(n, "Value");
            }
            Src Lerp(Src a, Src b, Src t)
            {
                if (t.Is(0f)) return a;
                if (t.Is(1f)) return b;
                if (a.Const && b.Const && t.Const) return C(Mathf.Lerp(a.At(0), b.At(0), t.At(0)));
                var n = Node("ShaderNodeMix", "data_type", "FLOAT");
                Set(n, "Factor_Float", t);
                Set(n, "A_Float", a);
                Set(n, "B_Float", b);
                return Out(n, "Result_Float");
            }

            // 色・ベクトルの計算
            Src Vec2(string op, Src a, Src b, Func<float, float, float> f)
            {
                if (a.Const && b.Const) return C(f(a.At(0), b.At(0)), f(a.At(1), b.At(1)), f(a.At(2), b.At(2)));
                var n = Node("ShaderNodeVectorMath", "operation", op);
                Set(n, "Vector", a);
                Set(n, "Vector_001", b);
                return Out(n, "Vector");
            }
            Src MulV(Src a, Src b) => a.Is(1f) ? b : b.Is(1f) ? a : Vec2("MULTIPLY", a, b, (x, y) => x * y);
            Src AddV(Src a, Src b) => a.Is(0f) ? b : b.Is(0f) ? a : Vec2("ADD", a, b, (x, y) => x + y);
            Src SubV(Src a, Src b) => b.Is(0f) ? a : Vec2("SUBTRACT", a, b, (x, y) => x - y);
            Src MinV(Src a, Src b) => Vec2("MINIMUM", a, b, Math.Min);
            Src MaxV(Src a, Src b) => Vec2("MAXIMUM", a, b, Math.Max);
            Src Scale(Src a, Src k)
            {
                if (k.Is(1f)) return a;
                var n = Node("ShaderNodeVectorMath", "operation", "SCALE");
                Set(n, "Vector", a);
                Set(n, "Scale", k);
                return Out(n, "Vector");
            }
            Src Normalize(Src a)
            {
                var n = Node("ShaderNodeVectorMath", "operation", "NORMALIZE");
                Set(n, "Vector", a);
                return Out(n, "Vector");
            }
            Src Scalar(string op, Src a, Src b)
            {
                var n = Node("ShaderNodeVectorMath", "operation", op);
                Set(n, "Vector", a);
                Set(n, "Vector_001", b);
                return Out(n, "Value");
            }
            Src Dot(Src a, Src b) => Scalar("DOT_PRODUCT", a, b);

            /// t は数値。成分ごとの係数なら perChannel
            Src LerpV(Src a, Src b, Src t, bool perChannel = false, bool clamp = true)
            {
                if (t.Is(0f)) return a;
                if (t.Is(1f)) return b;
                var n = Node("ShaderNodeMix", "data_type", "VECTOR", "factor_mode", perChannel ? "NON_UNIFORM" : "UNIFORM", "clamp_factor", clamp ? "1" : "0");
                Set(n, perChannel ? "Factor_Vector" : "Factor_Float", t);
                Set(n, "A_Vector", a);
                Set(n, "B_Vector", b);
                return Out(n, "Result_Vector");
            }

            // lilToon の関数
            Src Blend(Src dst, Src src, Src a, int mode)
            {
                if (a.Is(0f)) return dst;
                if (mode == 0 && a.Is(1f)) return src;
                var n = Node("LilToonBlendColor", "blend_mode", BNFormat.I(Mathf.Clamp(mode, 0, 3)));
                Set(n, "Base", dst);
                Set(n, "Blend", src);
                Set(n, "Alpha", a);
                return Out(n, "Color");
            }
            Src BlendRgbMask(Src dst, Src src, Src a, Src mask, int mode) =>
                mask.Is(1f) ? Blend(dst, src, a, mode)
                : mode == 1 ? AddV(dst, MulV(src, Scale(mask, a)))   // 光沢は 1 を超えるので、加算は係数を切らずに足す
                : LerpV(dst, Blend(dst, src, C(1f), mode), Scale(mask, a), true, false);

            Src Tooning(Src v, Src border, Src blur, float range = 0f)
            {
                var n = Node("LilToonTooningScale");
                Set(n, "Value", v);
                Set(n, "Border", border);
                Set(n, "Blur", blur);
                Set(n, "Border Range", C(range));
                Set(n, "AA Strength", C(F("_AAStrength", 1f)));
                return Out(n, "Fac");
            }
            Src Tooning(Src v, string border, string blur) => Tooning(v, C(F(border)), C(F(blur)));

            Src Tone(Src c, string prop)
            {
                var v = Vec(prop, new Vector4(0f, 1f, 1f, 1f));
                if (v == new Vector4(0f, 1f, 1f, 1f)) return c;
                var n = Node("LilToonToneCorrection");
                Set(n, "Color", c);
                Set(n, "Hue", C(v.x));
                Set(n, "Saturation", C(v.y));
                Set(n, "Value", C(v.z));
                Set(n, "Gamma", C(v.w));
                return Out(n, "Color");
            }

            // ---- UV とテクスチャ -----------------------------------------------------------
            Src Uv(int k) => k == 0 ? Out(Shared("ShaderNodeTexCoord"), "UV") : Out(Shared("ShaderNodeUVMap", "uv_map", "UV" + k), "UV");

            Src Transform(Src uv, Vector2 s, Vector2 o, Vector4 sr)
            {
                if (sr == new Vector4(0f, 0f, 0f, 0f))
                {
                    if (s == Vector2.one && o == Vector2.zero) return uv;
                    var mp = Node("ShaderNodeMapping");
                    Set(mp, "Vector", uv);
                    Set(mp, "Scale", C(s.x, s.y, 1f));
                    Set(mp, "Location", C(o.x, o.y, 0f));
                    return Out(mp, "Vector");
                }
                var n = Node("LilToonCalcUV");
                Set(n, "UV", uv);
                Set(n, "Scale", C(s.x, s.y, 0f));
                Set(n, "Offset", C(o.x, o.y, 0f));
                Set(n, "Scroll", C(sr.x, sr.y, 0f));
                Set(n, "Angle", C(sr.z));
                Set(n, "Rotation Speed", C(sr.w));
                return Out(n, "UV");
            }

            /// prop の Tiling / Offset と _ScrollRotate を掛けた UV
            Src TexUv(string prop, Src uv, bool scroll) => !Has(prop) ? uv :
                Transform(uv, m.GetTextureScale(prop), m.GetTextureOffset(prop),
                          scroll ? Vec(prop + "_ScrollRotate", new Vector4(0f, 0f, 0f, 0f)) : new Vector4(0f, 0f, 0f, 0f));

            Texture Texture(string prop) => Has(prop) ? m.GetTexture(prop) : null;

            /// 画像テクスチャ。画像がなければ null（呼び出し側で初期値にする）
            Tex Sample(string prop, Src uv, string extension = "REPEAT", bool own = false)
            {
                var t = Texture(prop);
                if (t == null) return null;
                if (!(t is Texture2D)) { Warn($"{prop}: 2D画像以外は未対応", $"{prop}: only 2D textures are supported"); return null; }
                var key = AssetDatabase.GetAssetPath(t) + "|" + t.name + "|" + uv.node.id + "|" + uv.socket + "|" + extension;
                if (texCache.TryGetValue(key, out var hit)) return hit;
                var info = BNTexInfo.Of(t);
                var n = Node("ShaderNodeTexImage", "colorspace", info.isNormalMap || !info.sRGB ? "Non-Color" : "sRGB",
                             "alpha_mode", "CHANNEL_PACKED",   // lilToon は色にアルファを掛けない
                             "extension", extension);
                n.texture = t;
                if (prop == "_MainTex") n.propertyName = "_MainTex";   // VRChat のフォールバックでも使われる
                n.label = prop.TrimStart('_');
                // D3D11 で使えるサンプラーは 16 個まで。マスクなどは lilToon と同じく共用にする
                if (!own && extension == "REPEAT" && t.wrapMode == TextureWrapMode.Repeat && t.filterMode != FilterMode.Point) n.SetProp("shared_sampler", "1");
                Set(n, "Vector", uv);
                return texCache[key] = new Tex { rgb = Out(n, "Color"), a = Out(n, "Alpha") };
            }

            /// マスクの R（画像がなければ 1）
            Src Mask(string prop, Src uv, bool st = false)
            {
                var t = Texture(prop) != null ? Sample(prop, st ? TexUv(prop, uv, false) : uv) : null;
                return t == null ? C(1f) : Channel(t.rgb, 0);
            }

            readonly Dictionary<string, BNNodeData> separated = new Dictionary<string, BNNodeData>();
            Src Channel(Src rgb, int i)
            {
                if (rgb.Const) return C(rgb.At(i));
                var key = rgb.node.id + "|" + rgb.socket;
                if (!separated.TryGetValue(key, out var n))
                {
                    separated[key] = n = Node("ShaderNodeSeparateColor");
                    Set(n, "Color", rgb);
                }
                return Out(n, i == 0 ? "Red" : i == 1 ? "Green" : "Blue");
            }

            // ---- 面の向き --------------------------------------------------------------
            Src NormalLerp(string strength) => LerpV(origN, N, ReferenceEquals(N, origN) ? C(0f) : C(F(strength, 1f)));

            /// 裏面で k 倍（lilToon の BackfaceMask など）
            Src OnBackface(Src v, float k) => !twoSided || k == 1f ? v : Mul(v, Mad(backfacing, k - 1f, 1f));

            Src NormalMap(string prop, Src uv, Src strength)
            {
                var t = Sample(prop, TexUv(prop, uv, false));
                if (t == null) return null;
                var n = Node("ShaderNodeNormalMap");
                Set(n, "Color", t.rgb);
                Set(n, "Strength", strength);
                return FlipBack(Out(n, "Normal"));
            }

            /// Noodle Shader は裏面で法線を反転する。lilToon は「裏面の法線を反転」がオンのときだけなので、オフなら戻す
            Src FlipBack(Src n) => twoSided && !On("_FlipNormal") ? Scale(n, Mad(backfacing, -2f, 1f)) : n;

            // ---- 全体 -----------------------------------------------------------------
            public void Build()
            {
                Settings();
                WarnUnsupported();

                Begin("ライト・法線", "Lights and Normal");
                BuildInputs();
                Begin("メインカラー", "Main Color");
                BuildMain();
                if (lite && On("_UseMatCap")) { Begin("マットキャップ", "MatCap"); BuildMatCapLite(); }   // Lite は影より先に重ねる
                Begin("影", "Shadow");
                BuildLit();
                if (!lite) BuildRimShade();
                if (On("_UseBacklight")) { Begin("逆光ライト", "Backlight"); BuildBacklight(); }
                // lilToon の半透明は、ここまでの色にアルファを掛けてから反射・マットキャップ・リム・発光を重ねる
                if (transparent && !lite) col = Scale(col, alpha);
                if (On("_UseReflection")) { Begin("光沢・反射", "Reflection"); BuildReflection(); }
                if (!lite && On("_UseMatCap")) { Begin("マットキャップ", "MatCap"); BuildMatCap("_MatCap"); }
                if (On("_UseMatCap2nd")) { Begin("マットキャップ2nd", "MatCap 2nd"); BuildMatCap("_MatCap2nd"); }
                if (On("_UseRim")) { Begin("リムライト", "Rim Light"); BuildRim(); }
                if (On("_UseEmission")) { Begin("発光", "Emission"); BuildEmission("_Emission"); }
                if (On("_UseEmission2nd")) { Begin("発光2nd", "Emission 2nd"); BuildEmission("_Emission2nd"); }

                Begin("出力", "Output");
                BuildOutput();
                if (g.settings.outlineEnabled) { Begin("輪郭線", "Outline"); BuildOutline(); }
                RemoveUnused();
                Layout();
            }

            // ---- 設定 -----------------------------------------------------------------
            void Settings()
            {
                var s = g.settings;
                var name = m.shader.name;
                bool multi = name.Contains("Multi");
                int mode = multi ? I("_TransparentMode") : name.Contains("Cutout") ? 1 : name.Contains("Transparent") ? 2 : 0;
                bool fur = name.Contains("Fur") || mode == 4 || mode == 5;
                bool refraction = name.Contains("Refraction") || mode == 3;
                if (fur) Warn("ファー: 毛は未対応。地肌のみ変換", "Fur is not supported; only the base surface is converted");
                if (refraction) Warn("屈折: 未対応。半透明で代用", "Refraction is not supported; converted as transparent");
                transparent = mode == 2 || refraction;
                bool cutout = mode == 1 || mode == 5;
                s.renderMethod = transparent ? BNRenderMethod.Blended : cutout ? BNRenderMethod.AlphaClip : BNRenderMethod.Opaque;
                s.alphaClip = Mathf.Clamp01(F("_Cutoff", 0.5f));
                s.cull = (CullMode)Mathf.Clamp(I("_Cull", 2), 0, 2);
                twoSided = s.cull != CullMode.Back;
                s.zWriteWhenBlended = On("_ZWrite", true);
                s.discardInvisible = transparent;
                s.queueOffset = m.renderQueue - (transparent ? 3000 : cutout ? 2450 : 2000);
                s.zTest = (CompareFunction)Mathf.Clamp(I("_ZTest", 4), 0, 8);
                s.stencilRef = I("_StencilRef");
                s.stencilComp = (CompareFunction)Mathf.Clamp(I("_StencilComp", 8), 0, 8);
                s.stencilPass = (StencilOp)Mathf.Clamp(I("_StencilPass"), 0, 7);
                if (I("_StencilFail") != 0 || I("_StencilZFail") != 0 || I("_StencilReadMask", 255) != 255 || I("_StencilWriteMask", 255) != 255)
                    Warn("ステンシル: Fail・ZFail・マスクは未対応", "Stencil Fail / ZFail / masks are not supported");
                s.outlineEnabled = name.Contains("Outline") || (multi && On("_UseOutline"));
                var fb = m.GetTag("VRCFallback", false, "");
                if (!string.IsNullOrEmpty(fb)) s.vrcFallback = fb;
                if (name.Contains("TwoPass")) Warn("2パス半透明: 1パスで代用", "Two-pass transparency is converted to one pass");
                if (name.Contains("Tessellation")) Warn("テッセレーション: 未対応", "Tessellation is not supported");
            }

            void WarnUnsupported()
            {
                void U(string prop, string ja, string en) { if (On(prop)) Warn(ja + ": 未対応", en + " is not supported"); }
                U("_UseGlitter", "ラメ", "Glitter");
                U("_UseParallax", "視差マップ", "Parallax");
                U("_UseAudioLink", "AudioLink", "AudioLink");
                U("_UseAnisotropy", "異方性反射", "Anisotropy");
                U("_UseDither", "ディザー", "Dither");
                U("_ShiftBackfaceUV", "裏面UVずらし", "Backface UV shift");
                U("_Invisible", "非表示設定", "Invisible");
                U("_UDIMDiscardCompile", "UDIM Discard", "UDIM Discard");
                U("_IDMaskCompile", "IDマスク", "ID mask");
                foreach (var l in new[] { "Main2nd", "Main3rd" })
                    if (On("_Use" + l + "Tex")) U("_" + l + "TexIsMSDF", "MSDF", "MSDF");
                if (F("_MainGradationStrength") > 0f && Texture("_MainGradationTex") != null) Warn("グラデーションマップ: 未対応", "Gradation map is not supported");
                if (Vec("_DissolveParams", new Vector4(0f, 0f, 0f, 0f)).x > 0.5f) Warn("Dissolve: 未対応", "Dissolve is not supported");
                if (F("_VertexLightStrength") > 0f) Warn("頂点ライト: 未対応", "Vertex lights are not supported");
            }

            // ---- ライト・法線・UV ----------------------------------------------------------
            void BuildInputs()
            {
                var geo = Shared("ShaderNodeNewGeometry");
                V = Out(geo, "Incoming");
                backfacing = Out(geo, "Backfacing");
                uvMain = TexUv("_MainTex", Uv(0), true);

                origN = N = FlipBack(Out(geo, "Normal"));
                Src n1 = On("_UseBumpMap") ? NormalMap("_BumpMap", uvMain, C(F("_BumpScale", 1f))) : null;
                Src n2 = null;
                if (On("_UseBump2ndMap") && Texture("_Bump2ndMap") != null)
                    n2 = NormalMap("_Bump2ndMap", Uv(Mathf.Clamp(I("_Bump2ndMap_UVMode"), 0, 3)), Mul(C(F("_Bump2ndScale", 1f)), Mask("_Bump2ndScaleMask", uvMain, true)));
                if (n1 != null && n2 != null)
                {
                    // 接線空間の合成（xy を足して z を掛ける）を、ワールド空間の差分の足し算で近似する
                    N = Normalize(SubV(AddV(n1, n2), origN));
                }
                else N = n1 ?? n2 ?? origN;

                var lc = Node("LilToonLightColor");
                light = MinV(MaxV(Out(lc, "Color"), C(F("_LightMinLimit", 0.05f))), C(F("_LightMaxLimit", 1f)));
                indLight = Out(lc, "Indirect");
                float mono = F("_MonochromeLighting");
                if (mono > 0f)
                {
                    var gr = Node("LilToonGray");
                    Set(gr, "Color", light);
                    light = LerpV(light, Out(gr, "Value"), C(mono));
                }
                light = LerpV(light, C(1f, 1f, 1f), C(F("_AsUnlit")));

                var ov = Vec("_LightDirectionOverride", new Vector4(0.001f, 0.002f, 0.001f, 0f));
                var ld = Node("LilToonLightDirection", "object_space", ov.w > 0.5f ? "1" : "0");
                Set(ld, "Override", UnityDir(ov.x, ov.y, ov.z));
                L = Out(ld, "Direction");
            }

            /// Unity の座標の向き → Blender の座標（bn_u2b と同じ）
            static Src UnityDir(float x, float y, float z) => C(-x, -z, y);

            // ---- メインカラー ------------------------------------------------------------
            void BuildMain()
            {
                var tex = Sample("_MainTex", uvMain, own: true);
                col = tex != null ? tex.rgb : C(1f, 1f, 1f);
                alpha = tex != null ? tex.a : C(1f);
                var toned = Tone(col, "_MainTexHSVG");
                if (!ReferenceEquals(toned, col)) col = LerpV(col, toned, Mask("_MainColorAdjustMask", uvMain));
                var c = Col("_Color", Color.white);
                col = MulV(col, Rgb(c));
                alpha = Mul(alpha, C(c.a));

                bool opaque = g.settings.renderMethod == BNRenderMethod.Opaque;
                foreach (var l in layers) if (On("_Use" + l.name + "Tex")) BuildLayer(l, opaque);

                int mode = I("_AlphaMaskMode");
                if (!opaque && mode != 0)
                {
                    var mask = Mad(Mask("_AlphaMask", uvMain, true), F("_AlphaMaskScale", 1f), F("_AlphaMaskValue"), true);
                    alpha = CombineAlpha(alpha, mask, mode);
                }
                if (opaque) alpha = C(1f);
                float cut = F("_Cutoff");
                if (transparent && cut > 0.002f)
                {
                    visible = Math2("GREATER_THAN", alpha, C(cut), (x, y) => x > y ? 1f : 0f);
                    alpha = Mul(alpha, visible);
                }
                albedo = col;
            }

            Src CombineAlpha(Src a, Src b, int mode) =>
                mode == 1 ? b : mode == 2 ? Mul(a, b) : mode == 3 ? Add(a, b, true) : mode == 4 ? Sub(a, b, true) : a;

            class Layer
            {
                public string name, color;
                public Src rgb, a;   // ライトを掛けたあとに重ねる分（EnableLighting が 1 未満）
            }
            readonly Layer[] layers = { new Layer { name = "Main2nd", color = "_Color2nd" }, new Layer { name = "Main3rd", color = "_Color3rd" } };

            void BuildLayer(Layer l, bool opaque)
            {
                string p = "_" + l.name, t = p + "Tex";
                var c = Col(l.color, Color.white);
                Src rgb = Rgb(c), a = C(c.a);
                if (On(t + "IsMSDF")) Warn($"{l.name}: MSDF は未対応", $"{l.name}: MSDF is not supported");
                if (On(t + "IsLeftOnly") || On(t + "IsRightOnly") || On(t + "ShouldCopy") || On(t + "ShouldFlipMirror") || On(t + "ShouldFlipCopy"))
                    Warn($"{l.name}: 左右ミラー設定は未対応", $"{l.name}: mirror options are not supported");
                var anim = Vec(t + "DecalAnimation", new Vector4(1f, 1f, 1f, 30f));
                if (anim.x * anim.y > 1.5f) Warn($"{l.name}: アトラスアニメは未対応", $"{l.name}: atlas animation is not supported");
                if (Vec(p + "DissolveParams", new Vector4(0f, 0f, 0f, 0f)).x > 0.5f) Warn($"{l.name}: Dissolve は未対応", $"{l.name}: Dissolve is not supported");
                if (Vec(p + "DistanceFade", new Vector4(0f, 0f, 0f, 0f)).z > 0f) Warn($"{l.name}: 距離フェードは未対応", $"{l.name}: distance fade is not supported");

                int uvMode = I(t + "_UVMode");
                Src uv = uvMode == 4 ? Out(Shared("LilToonMatCapUV"), "UV") : Uv(Mathf.Clamp(uvMode, 0, 3));
                if (Texture(t) != null)
                {
                    // lilCalcDecalUV: 回転は Tiling / Offset の前に掛かる
                    var sr = Vec(t + "_ScrollRotate", new Vector4(0f, 0f, 0f, 0f));
                    uv = Transform(uv, Vector2.one, Vector2.zero, new Vector4(0f, 0f, F(t + "Angle"), sr.w));
                    uv = Transform(uv, m.GetTextureScale(t), m.GetTextureOffset(t), new Vector4(sr.x, sr.y, 0f, 0f));
                    var s = Sample(t, uv, On(t + "IsDecal") ? "CLIP" : "REPEAT", true);
                    if (s != null) { rgb = MulV(s.rgb, rgb); a = Mul(s.a, a); }
                }
                a = Mul(a, Mask(p + "BlendMask", uvMain));
                int cull = I(t + "_Cull");
                if (cull == 1 && twoSided) a = Mul(a, backfacing);
                else if (cull == 1) a = C(0f);
                else if (cull == 2) a = OnBackface(a, 0f);
                int am = I(t + "AlphaMode");
                if (!opaque && am != 0)
                {
                    alpha = CombineAlpha(alpha, a, am);
                    a = C(1f);
                }
                float lit = F(p + "EnableLighting", 1f);
                col = Blend(col, rgb, Mul(a, C(lit)), I(t + "BlendMode"));
                if (lit < 1f) { l.rgb = rgb; l.a = Mul(a, C(1f - lit)); }
            }

            // ---- 影 -------------------------------------------------------------------
            Src CalculatedShadow()
            {
                if (attenuation != null) return attenuation;
                // saturate(attenuation + distance(L, origL)): 環境光で向きが変わっているほど影を薄くする
                var li = Shared("BNLightInfo");
                return attenuation = Add(Out(li, "Shadow"), Scalar("DISTANCE", L, Out(li, "Direction")), true);
            }
            Src Receive(Src v, float k) => k <= 0f ? v : Mul(v, Lerp(C(1f), CalculatedShadow(), C(k)));

            void BuildLit()
            {
                shadowmix = C(1f);
                col = On("_UseShadow") ? BuildShadow() : MulV(albedo, light);
                foreach (var l in layers) if (l.rgb != null) col = Blend(col, l.rgb, l.a, I("_" + l.name + "TexBlendMode"));
            }

            Src HalfLambert(Src n) => Mad(Dot(L, n), 0.5f, 0.5f, true);

            Src BuildShadow()
            {
                int type = I("_ShadowMaskType");
                if (type == 2) Warn("影: SDFマスクは未対応。通常の影で代用", "Shadow SDF mask is not supported; uses regular shading");
                if (I("_ShadowColorType") == 1) Warn("影: LUTは未対応", "Shadow LUT is not supported");
                Src mask = type == 2 ? C(1f) : Mask("_ShadowStrengthMask", uvMain);
                var blurTex = Texture("_ShadowBlurMask") != null ? Sample("_ShadowBlurMask", uvMain) : null;
                var aoTex = Texture("_ShadowBorderMask") != null ? Sample("_ShadowBorderMask", uvMain) : null;
                var ao1 = Vec("_ShadowAOShift", new Vector4(1f, 0f, 1f, 0f));
                var ao2 = Vec("_ShadowAOShift2", new Vector4(1f, 0f, 1f, 0f));
                bool post = On("_ShadowPostAO");
                Src flat = null;
                if (type == 1)
                {
                    // 顔の正面の向きだけで決まる影（マスクの黒いところ）
                    var vt = Node("ShaderNodeVectorTransform", "vector_type", "VECTOR", "convert_from", "OBJECT", "convert_to", "WORLD");
                    Set(vt, "Vector", UnityDir(0f, 0.25f, 1f));
                    flat = Div(Add(Dot(Normalize(Out(vt, "Vector")), L), C(F("_ShadowFlatBorder", 1f))), C(F("_ShadowFlatBlur", 1f)), true);
                    flat = Receive(flat, F("_ShadowReceive"));
                }

                Src Raw(string normal, string receive, int ch)
                {
                    var v = Receive(HalfLambert(NormalLerp(normal)), F(receive));
                    return aoTex != null && !post ? Mul(v, Ao(ch)) : v;
                }
                Src Ao(int ch) => Mad(Channel(aoTex.rgb, ch), ch == 0 ? ao1.x : ch == 1 ? ao1.z : ao2.x, ch == 0 ? ao1.y : ch == 1 ? ao1.w : ao2.y, true);
                Src Toon(Src raw, string border, string blur, int ch, float range = 0f)
                {
                    Src b = C(F(blur, 0.1f));
                    if (blurTex != null) b = Mul(b, Channel(blurTex.rgb, ch));
                    var v = Tooning(raw, C(F(border, 0.5f)), b, range);
                    if (aoTex != null && post) v = Mul(v, Ao(ch));
                    v = OnBackface(v, 1f - F("_BackfaceForceShadow"));
                    return flat != null ? Lerp(flat, v, mask) : v;
                }

                var raw1 = Raw("_ShadowNormalStrength", "_ShadowReceive", 0);
                var ln1 = Toon(raw1, "_ShadowBorder", "_ShadowBlur", 0);
                shadowmix = ln1;
                var strength = C(F("_ShadowStrength", 1f));
                if (type != 1) strength = Mul(strength, mask);
                var factor = Lerp(C(1f), ln1, strength);

                // 影の色
                Src ShadowColor(string texProp, string colProp, out Color c, out Tex t)
                {
                    c = Col(colProp, Color.white);
                    t = I("_ShadowColorType") == 0 ? Sample(texProp, uvMain) : null;
                    var baseCol = t != null ? LerpV(albedo, t.rgb, t.a) : albedo;
                    return MulV(baseCol, Rgb(c));
                }
                var ind = ShadowColor("_ShadowColorTex", "_ShadowColor", out _, out _);
                if (lite)
                {
                    var t2 = Sample("_Shadow2ndColorTex", uvMain);
                    if (t2 != null)
                    {
                        var ln2 = Toon(Raw("_Shadow2ndNormalStrength", "_Shadow2ndReceive", 1), "_Shadow2ndBorder", "_Shadow2ndBlur", 1);
                        ind = LerpV(ind, t2.rgb, Mul(Mad(ln2, -1f, 1f), t2.a));
                    }
                }
                else
                    foreach (var k in new[] { "2nd", "3rd" })
                    {
                        if (Col("_Shadow" + k + "Color", Color.clear).a <= 0f) continue;
                        int ch = k == "2nd" ? 1 : 2;
                        var ln = Toon(Raw("_Shadow" + k + "NormalStrength", "_Shadow" + k + "Receive", ch), "_Shadow" + k + "Border", "_Shadow" + k + "Blur", ch);
                        var c2 = ShadowColor("_Shadow" + k + "ColorTex", "_Shadow" + k + "Color", out var c, out _);
                        ind = LerpV(ind, c2, Mad(ln, -c.a, c.a));
                    }
                ind = LerpV(ind, MulV(ind, albedo), C(F("_ShadowMainStrength")));

                // ライト
                var direct = MulV(albedo, light);
                ind = MulV(ind, light);
                float env = F("_ShadowEnvStrength");
                if (env > 0f) ind = LerpV(ind, albedo, Scale(indLight, C(env)), true);
                ind = MinV(ind, direct);
                var bc = Col("_ShadowBorderColor", Color.black);
                if (bc.r > 0f || bc.g > 0f || bc.b > 0f)
                {
                    var lnB = Toon(raw1, "_ShadowBorder", "_ShadowBlur", 0, F("_ShadowBorderRange", 0.08f));
                    ind = LerpV(ind, direct, Scale(Rgb(bc), lnB), true);
                }
                return LerpV(ind, direct, factor);
            }

            Src Fresnel(Src n, Src power) => Pow(Mad(Abs(Dot(n, V)), -1f, 1f, true), power);
            Src Abs(Src v)
            {
                var n = Node("ShaderNodeMath", "operation", "ABSOLUTE");
                Set(n, "Value", v);
                return Out(n, "Value");
            }

            void BuildRimShade()
            {
                if (!On("_UseRimShade")) return;
                Begin("リムシェード", "Rim Shade");
                var c = Col("_RimShadeColor", new Color(0.5f, 0.5f, 0.5f, 1f));
                var rim = Tooning(Fresnel(NormalLerp("_RimShadeNormalStrength"), C(F("_RimShadeFresnelPower", 1f))), "_RimShadeBorder", "_RimShadeBlur");
                rim = Mul(Mul(rim, C(c.a)), Mask("_RimShadeMask", uvMain));
                col = LerpV(col, MulV(col, Rgb(c)), rim);
            }

            void BuildBacklight()
            {
                var c = Col("_BacklightColor", Color.white);
                Src rgb = Rgb(c), a = C(c.a);
                var t = Texture("_BacklightColorTex") != null ? Sample("_BacklightColorTex", TexUv("_BacklightColorTex", uvMain, false)) : null;
                if (t != null) { rgb = MulV(t.rgb, rgb); a = Mul(t.a, a); }
                var factor = Pow(Mad(Dot(V, L), -0.5f, 0.5f, true), C(F("_BacklightDirectivity", 5f)));
                var dir = Normalize(SubV(L, Scale(V, C(F("_BacklightViewStrength", 1f)))));
                var ln = Mad(Dot(dir, NormalLerp("_BacklightNormalStrength")), 0.5f, 0.5f);
                if (On("_BacklightReceiveShadow", true)) ln = Mul(ln, CalculatedShadow());
                var back = Mul(factor, Tooning(ln, "_BacklightBorder", "_BacklightBlur"));
                if (On("_BacklightBackfaceMask", true)) back = OnBackface(back, 0f);
                rgb = LerpV(rgb, MulV(rgb, albedo), C(F("_BacklightMainStrength")));
                col = AddV(col, Scale(MulV(rgb, light), Mul(back, a)));
            }

            // ---- 光沢・反射 --------------------------------------------------------------
            void BuildReflection()
            {
                var smooth = Mul(C(F("_Smoothness", 1f)), Mask("_SmoothnessTex", uvMain, true));
                var pr = Mad(smooth, -1f, 1f);
                var rough = Mul(pr, pr);
                var metallic = Mul(C(F("_Metallic")), Mask("_MetallicGlossMap", uvMain, true));
                col = LerpV(col, C(0f, 0f, 0f), metallic);
                float f0 = F("_Reflectance", 0.04f);
                var spec = LerpV(C(f0, f0, f0), albedo, metallic);
                var c = Col("_ReflectionColor", Color.white);
                Src rgb = Rgb(c), a = C(c.a);
                var t = Texture("_ReflectionColorTex") != null ? Sample("_ReflectionColorTex", TexUv("_ReflectionColorTex", uvMain, false)) : null;
                if (t != null) { rgb = MulV(t.rgb, rgb); a = Mul(t.a, a); }
                a = Fade(a, "_ReflectionApplyTransparency");
                int mode = I("_ReflectionBlendMode", 1);
                if (F("_GSAAStrength") > 0f) Warn("光沢: GSAAは未対応", "Specular GSAA is not supported");

                bool env = On("_ApplyReflection"), specular = On("_ApplySpecular", true), toon = On("_SpecularToon", true);
                if (specular && (toon || !env))
                {
                    var n = NormalLerp("_SpecularNormalStrength");
                    var h = Normalize(AddV(V, L));
                    var nh = Mad(Dot(n, h), 1f, 0f, true);
                    if (toon) col = Blend(col, MulV(rgb, light), Mul(Tooning(Pow(nh, Div(C(1f), Max(rough, 1e-4f))), "_SpecularBorder", "_SpecularBlur"), a), mode);
                    else col = BlendRgbMask(col, MulV(rgb, light), a, Ggx(n, h, nh, rough, spec), mode);
                }
                if (env)
                {
                    // 環境の反射はメタリック BSDF（反射プローブ + メインライトのハイライト）で近似する
                    Warn("環境反射: 近似で変換", "Environment reflection is approximated");
                    if (Texture("_ReflectionCubeTex") != null) Warn("反射キューブマップ: 未対応", "Reflection cubemap is not supported");
                    var b = Node("ShaderNodeBsdfMetallic", "fresnel_type", "F82");
                    Set(b, "Base Color", spec);
                    Set(b, "Edge Tint", C(1f, 1f, 1f));
                    Set(b, "Roughness", pr);
                    Set(b, "Normal", NormalLerp("_ReflectionNormalStrength"));
                    var s2r = Node("ShaderNodeShaderToRGB");
                    Set(s2r, "Shader", Out(b, "BSDF"));
                    col = BlendRgbMask(col, rgb, a, Out(s2r, "Color"), mode);
                }
            }

            Src Max(Src a, float b) => Math2("MAXIMUM", a, C(b), Math.Max);

            /// lilCalcSpecular の GGX（異方性なし）
            Src Ggx(Src n, Src h, Src nh, Src rough, Src spec)
            {
                Src Sat(Src v) => Mad(v, 1f, 0f, true);
                Src nv = Sat(Dot(n, V)), nl = Sat(Dot(n, L)), lh = Sat(Dot(L, h));
                var r = Max(rough, 0.002f);
                var lv = Mul(nl, Lerp(nv, C(1f), r));
                var ll = Mul(nv, Lerp(nl, C(1f), r));
                var r2 = Mul(r, r);
                var d = Add(Mul(Sub(Mul(nh, r2), nh), nh), C(1f));
                var ggx = Div(r2, Add(Mul(d, d), C(1e-7f)));
                var vis = Div(C(0.5f), Add(Add(lv, ll), C(1e-5f)));
                var term = Mul(Mul(Mul(vis, ggx), nl), shadowmix);
                return Scale(LerpV(spec, C(1f, 1f, 1f), Pow(Mad(lh, -1f, 1f), C(5f))), term);
            }

            // ---- マットキャップ -------------------------------------------------------------
            Src MatCapUv(string p, Src n)
            {
                var uv = Node("LilToonMatCapUV", "z_rot_cancel", On(p + "ZRotCancel", true) ? "1" : "0", "perspective", On(p + "Perspective", true) ? "1" : "0");
                Set(uv, "Normal", n);
                var s = m.GetTextureScale(p + "Tex");
                var o = m.GetTextureOffset(p + "Tex");
                Set(uv, "Scale", C(s.x, s.y, 0f));
                Set(uv, "Offset", C(o.x, o.y, 0f));
                var b = Vec(p + "BlendUV1", new Vector4(0f, 0f, 0f, 0f));
                Set(uv, "Blend UV1", C(b.x, b.y, 0f));
                Set(uv, "VR Parallax", C(F(p + "VRParallaxStrength", 1f)));
                return Out(uv, "UV");
            }

            void BuildMatCap(string p)
            {
                var n = NormalLerp(p + "NormalStrength");
                if (On(p + "CustomNormal")) n = NormalMap(p + "BumpMap", uvMain, C(F(p + "BumpScale", 1f))) ?? n;
                var c = Col(p + "Color", Color.white);
                Src rgb = Rgb(c), a = C(c.a);
                if (Texture(p + "Tex") != null)
                {
                    var t = Sample(p + "Tex", MatCapUv(p, n));
                    if (t != null) { rgb = MulV(t.rgb, rgb); a = Mul(t.a, a); }
                }
                if (F(p + "Lod") > 0f) Warn("マットキャップ: ぼかしは未対応", "MatCap blur is not supported");
                rgb = LerpV(rgb, MulV(rgb, light), C(F(p + "EnableLighting", 1f)));
                a = Lerp(a, Mul(a, shadowmix), C(F(p + "ShadowMask")));
                if (On(p + "BackfaceMask")) a = OnBackface(a, 0f);
                rgb = LerpV(rgb, MulV(rgb, albedo), C(F(p + "MainStrength")));
                a = Fade(a, p + "ApplyTransparency");
                var mask = Texture(p + "BlendMask") != null ? Sample(p + "BlendMask", TexUv(p + "BlendMask", uvMain, false)) : null;
                col = BlendRgbMask(col, rgb, Mul(a, C(F(p + "Blend", 1f))), mask != null ? mask.rgb : C(1f), I(p + "BlendMode", 1));
            }

            void BuildMatCapLite()
            {
                var t = Texture("_MatCapTex") != null ? Sample("_MatCapTex", MatCapUv("_MatCap", N)) : null;
                var rgb = t != null ? t.rgb : C(1f, 1f, 1f);
                albedo = LerpV(albedo, On("_MatCapMul") ? MulV(albedo, rgb) : AddV(albedo, rgb), TriMask(0));
            }

            Src TriMask(int ch)
            {
                var t = Texture("_TriMask") != null ? Sample("_TriMask", uvMain) : null;
                return t == null ? C(1f) : Channel(t.rgb, ch);
            }

            /// 半透明のとき、重ねる強さにアルファを掛ける（prop は「透明度を適用」の設定。null なら常に掛ける）
            Src Fade(Src a, string prop = null) => !transparent ? a : prop == null || On(prop, true) ? Mul(a, alpha) : Mul(a, visible);

            // ---- リムライト ---------------------------------------------------------------
            void BuildRim()
            {
                var c = Col("_RimColor", Color.white);
                var ci = Col("_RimIndirColor", Color.white);
                Src rgb = Rgb(c), a = C(c.a), irgb = Rgb(ci), ia = C(ci.a);
                var t = Texture("_RimColorTex") != null ? Sample("_RimColorTex", TexUv("_RimColorTex", uvMain, false)) : null;
                if (t != null) { irgb = MulV(t.rgb, irgb); ia = Mul(t.a, ia); rgb = MulV(t.rgb, rgb); a = Mul(t.a, a); }
                rgb = LerpV(rgb, MulV(rgb, albedo), C(F("_RimMainStrength")));
                var n = NormalLerp("_RimNormalStrength");
                var rim = Fresnel(n, C(F("_RimFresnelPower", 3.5f)));
                if (On("_RimBackfaceMask")) rim = OnBackface(rim, 0f);

                float ds = F("_RimDirStrength");
                Src dir = rim, ind = null;
                if (ds > 0f)
                {
                    var ln = Mad(Dot(L, n), 0.5f, 0.5f);
                    float rd = F("_RimDirRange"), ri = F("_RimIndirRange");
                    // saturate((ln + range) / (1 + range))。range = -1 は 0 除算になるので避ける
                    Src Range(Src v, float range) { float k = 1f / Mathf.Max(1f + range, 1e-4f); return Mad(v, k, range * k, true); }
                    dir = Lerp(rim, Mul(rim, Range(ln, rd)), C(ds));
                    if (ci.a > 0f) ind = Mul(Mul(rim, Range(Mad(ln, -1f, 1f), ri)), C(ds));
                }
                Src Shade(Src v)
                {
                    v = Lerp(v, Mul(v, shadowmix), C(F("_RimShadowMask")));
                    return lite ? v : Fade(v, "_RimApplyTransparency");
                }
                dir = Shade(Tooning(dir, "_RimBorder", "_RimBlur"));
                var mul = LerpV(C(1f, 1f, 1f), light, C(lite ? 1f : F("_RimEnableLighting", 1f)));
                int mode = I("_RimBlendMode", 1);
                if (lite) dir = Mul(dir, TriMask(1));
                col = Blend(col, MulV(rgb, mul), lite ? dir : Mul(dir, a), mode);
                if (ind != null) col = Blend(col, MulV(irgb, mul), Mul(Shade(Tooning(ind, "_RimIndirBorder", "_RimIndirBlur")), ia), mode);
            }

            // ---- 発光 -------------------------------------------------------------------
            void BuildEmission(string p)
            {
                var c = Col(p + "Color", Color.white);
                Src rgb = Rgb(c), a = C(c.a);
                string map = p + "Map";
                if (Texture(map) != null)
                {
                    int k = I(map + "_UVMode");
                    Src uv;
                    if (k == 4)
                    {
                        var x = Node("ShaderNodeCombineXYZ");
                        var nv = Abs(Dot(N, V));
                        Set(x, "X", nv);
                        Set(x, "Y", nv);
                        uv = Out(x, "Vector");
                    }
                    else uv = Uv(Mathf.Clamp(k, 0, 3));
                    var t = Sample(map, TexUv(map, uv, true), "REPEAT", true);
                    if (t != null) { rgb = MulV(t.rgb, rgb); a = Mul(t.a, a); }
                }
                string mk = p + "BlendMask";
                if (Texture(mk) != null)
                {
                    var t = Sample(mk, TexUv(mk, Uv(0), true));
                    if (t != null) { rgb = MulV(rgb, t.rgb); a = Mul(a, t.a); }
                }
                if (On(p + "UseGrad")) Warn("発光: グラデーションは未対応", "Emission gradation is not supported");
                if (F(p + "ParallaxDepth") != 0f) Warn("発光: 視差は未対応", "Emission parallax is not supported");
                float fl = F(p + "Fluorescence");
                if (fl > 0f)
                {
                    // invLighting = saturate((1 - light) * sqrt(light))
                    var inv = MulV(SubV(C(1f, 1f, 1f), light), Vec2("POWER", light, C(0.5f), (x, y) => (float)Math.Sqrt(Math.Max(x, 0f))));
                    rgb = LerpV(rgb, MulV(rgb, MaxV(inv, C(0f, 0f, 0f))), C(fl));
                }
                rgb = LerpV(rgb, MulV(rgb, albedo), C(F(p + "MainStrength")));
                var fac = lite ? C(1f) : Mul(a, C(F(p + "Blend", 1f)));   // Lite はテクスチャのアルファを使わない
                var bl = Vec(p + "Blink", new Vector4(0f, 0f, 3.141593f, 0f));
                if (bl.x > 0f)
                {
                    var b = Node("LilToonBlink", "mode", bl.y > 0.5f ? "1" : "0");
                    Set(b, "Strength", C(bl.x));
                    Set(b, "Speed", C(bl.z));
                    Set(b, "Offset", C(bl.w));
                    fac = Mul(fac, Out(b, "Fac"));
                }
                if (lite) fac = Mul(fac, TriMask(2));
                fac = Fade(fac);
                col = Blend(col, rgb, fac, lite ? 1 : I(p + "BlendMode", 1));
            }

            // ---- 出力 -------------------------------------------------------------------
            void BuildOutput()
            {
                var bf = Col("_BackfaceColor", Color.clear);
                if (twoSided && bf.a > 0f) col = LerpV(col, MulV(Rgb(bf), light), Mul(backfacing, C(bf.a)));
                var df = Vec("_DistanceFade", new Vector4(0f, 0f, 0f, 0f));
                if (df.z > 0f && df.x != df.y)
                {
                    if (I("_DistanceFadeMode") != 0) Warn("距離フェード: 距離の基準は頂点", "Distance fade uses the vertex distance");
                    var c = Col("_DistanceFadeColor", Color.black);
                    float k = 1f / (df.y - df.x);
                    var fade = Mul(Mad(Out(Shared("ShaderNodeCameraData"), "View Distance"), k, -df.x * k, true), C(df.z));
                    col = LerpV(col, transparent ? Scale(Rgb(c), C(c.a)) : Rgb(c), fade);
                    if (transparent) alpha = Lerp(alpha, Mul(alpha, C(c.a)), fade);
                }
                if (transparent && lite) col = Scale(col, alpha);
                var em = Node("ShaderNodeEmission");
                Set(em, "Color", col);
                Set(em, "Strength", C(1f));
                var surface = Out(em, "Emission");
                if (transparent)
                {
                    // 色にはもうアルファが入っているので、そのまま足して、後ろの透ける量だけ 1 - アルファにする
                    var tr = Node("ShaderNodeBsdfTransparent");
                    Set(tr, "Color", Scale(C(1f, 1f, 1f), Mad(alpha, -1f, 1f)));
                    var add = Node("ShaderNodeAddShader");
                    Set(add, "Shader", Out(tr, "BSDF"));
                    Set(add, "Shader_001", surface);
                    surface = Out(add, "Shader");
                }
                else if (g.settings.renderMethod != BNRenderMethod.Opaque)
                {
                    var tr = Node("ShaderNodeBsdfTransparent");
                    var mix = Node("ShaderNodeMixShader");
                    Set(mix, "Fac", alpha);
                    Set(mix, "Shader", Out(tr, "BSDF"));
                    Set(mix, "Shader_001", surface);
                    surface = Out(mix, "Shader");
                }
                var o = Node("ShaderNodeOutputMaterial", "is_active_output", "1");
                Set(o, "Surface", surface);
            }

            // ---- 輪郭線 ------------------------------------------------------------------
            void BuildOutline()
            {
                Src rgb = C(1f, 1f, 1f);
                if (Texture("_OutlineTex") != null)
                {
                    var t = Sample("_OutlineTex", TexUv("_OutlineTex", Uv(0), true));
                    if (t != null) rgb = Tone(t.rgb, "_OutlineTexHSVG");
                }
                rgb = MulV(rgb, Rgb(Col("_OutlineColor", Color.black)));
                rgb = LerpV(rgb, MulV(rgb, light), C(F("_OutlineEnableLighting", 1f)));
                if (Col("_OutlineLitColor", Color.clear).a > 0f) Warn("輪郭線: ライト色は未対応", "Outline lit color is not supported");

                Src width = C(F("_OutlineWidth", 0.08f));
                width = Mul(width, Mask("_OutlineWidthMask", uvMain));
                int vc = I("_OutlineVertexR2Width");
                if (vc != 0)
                {
                    var ca = Node("ShaderNodeVertexColor", "color_space", "RAW");
                    width = Mul(width, vc == 1 ? Channel(Out(ca, "Color"), 0) : Out(ca, "Alpha"));
                    if (vc == 2) Warn("輪郭線: 頂点カラーの法線は未対応", "Outline normals from vertex colors are not supported");
                }
                float fix = F("_OutlineFixWidth", 0.5f);
                if (fix > 0f) width = Mul(width, Lerp(C(1f), Mad(Out(Shared("ShaderNodeCameraData"), "View Distance"), 1f, 0f, true), C(fix)));
                if (Texture("_OutlineVectorTex") != null) Warn("輪郭線: ベクトルマップは未対応", "Outline vector map is not supported");
                if (F("_OutlineZBias") != 0f) Warn("輪郭線: Zバイアスは未対応", "Outline Z bias is not supported");
                if (I("_OutlineCull", 1) != 1) Warn("輪郭線: 描画面の設定は未対応", "Outline culling is not supported");
                if (g.settings.renderMethod != BNRenderMethod.Opaque) Warn("輪郭線: 透明部分にも表示", "The outline is also drawn on transparent areas");
                var o = Node("BNOutlineOutput");
                Set(o, "Color", rgb);
                Set(o, "Width", width);
            }

            // ---- 仕上げ ------------------------------------------------------------------
            /// 出力につながらないノードを消す（使わなかった側の計算など）
            void RemoveUnused()
            {
                var used = new HashSet<string>();
                var stack = new Stack<string>(g.nodes.Where(n => n.type == "ShaderNodeOutputMaterial" || n.type == "BNOutlineOutput").Select(n => n.id));
                var into = g.links.ToLookup(l => l.toNode);
                while (stack.Count > 0)
                {
                    var id = stack.Pop();
                    if (!used.Add(id)) continue;
                    foreach (var l in into[id]) stack.Push(l.fromNode);
                }
                g.nodes.RemoveAll(n => !used.Contains(n.id));
                g.links.RemoveAll(l => !used.Contains(l.toNode));
                foreach (var s in sections) s.nodes.RemoveAll(n => !used.Contains(n.id));
                sections.RemoveAll(s => s.nodes.Count == 0);
            }

            /// 機能ごとにフレームで囲み、左から計算の順に並べる。フレームの中は、出力に近いノードほど右
            void Layout()
            {
                const float ColumnW = 270f, Gap = 160f;
                float x = 0f;
                foreach (var s in sections)
                {
                    var inside = new HashSet<string>(s.nodes.Select(n => n.id));
                    var next = g.links.Where(l => inside.Contains(l.fromNode) && inside.Contains(l.toNode)).ToLookup(l => l.fromNode, l => l.toNode);
                    var depth = new Dictionary<string, int>();
                    int Depth(string id)
                    {
                        if (depth.TryGetValue(id, out var d)) return d;
                        d = 0;
                        foreach (var to in next[id]) d = Math.Max(d, Depth(to) + 1);
                        return depth[id] = d;
                    }
                    int max = s.nodes.Max(n => Depth(n.id));
                    var y = new Dictionary<int, float>();
                    foreach (var n in s.nodes)
                    {
                        int k = max - depth[n.id];
                        y.TryGetValue(k, out var top);
                        n.position = new Vector2(x + k * ColumnW, top);
                        y[k] = top + Height(n);
                    }
                    g.frames.Add(new BNFrameData { id = g.NewFrameId(), label = T(s.ja, s.en), nodes = s.nodes.Select(n => n.id).ToList() });
                    x += (max + 1) * ColumnW + Gap;
                }
            }

            float Height(BNNodeData n)
            {
                var d = BNLibrary.Get(n.type);
                float h = 70f;
                foreach (var s in d.outputs) if (d.IsOutputEnabled(n, s.id)) h += 24f;
                foreach (var p in d.props) if (d.IsPropVisible(n, p.id)) h += 24f;
                var linked = new HashSet<string>(g.links.Where(l => l.toNode == n.id).Select(l => l.toSocket));
                foreach (var s in d.inputs) if (d.IsInputEnabled(n, s.id)) h += s.type == BNType.Vector && !s.HideValue && !linked.Contains(s.id) ? 92f : 24f;
                return n.type == "ShaderNodeTexImage" ? h + 120f : h;
            }
        }
    }
}
