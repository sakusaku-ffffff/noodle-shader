// Noodle Shader — シェーダー / マテリアルの書き出しと値の同期
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace NoodleShader.NodeEditor
{
    public static class BNBuild
    {
        public class Status
        {
            public List<string> errors = new List<string>();
            public List<string> warnings = new List<string>();
            public DateTime time;
        }

        static readonly Dictionary<BNGraph, List<BNBinding>> lastBindings = new Dictionary<BNGraph, List<BNBinding>>();
        static readonly Dictionary<BNGraph, Dictionary<string, Texture>> lastTextures = new Dictionary<BNGraph, Dictionary<string, Texture>>();
        public static readonly Dictionary<BNGraph, Status> lastStatus = new Dictionary<BNGraph, Status>();
        /// 同じシェーダーを使うグラフ以外のマテリアル（複製したマテリアルなど）
        static readonly Dictionary<BNGraph, List<Material>> siblingMaterials = new Dictionary<BNGraph, List<Material>>();

        internal static void InvalidateSiblingMaterials() => siblingMaterials.Clear();

        /// 非表示の値（未接続ソケット・公開していない値 / RGB）はグラフの値そのものなので、同じシェーダーのマテリアル全部にそろえる。
        /// フレームのベイク画像もグラフの計算結果として共有する。
        static bool IsSharedValue(BNBinding b) => !b.exposed &&
            (b.kind == BNBindKind.Float || b.kind == BNBindKind.Vector ||
             (b.kind == BNBindKind.Texture && BNFrameBake.IsBindingKey(b.key)));

        static List<Material> SiblingMaterials(BNGraph g)
        {
            if (siblingMaterials.TryGetValue(g, out var list)) return list;
            list = new List<Material>();
            var shaderPath = g.shader != null ? AssetDatabase.GetAssetPath(g.shader) : null;
            if (!string.IsNullOrEmpty(shaderPath))
            {
                var paths = new HashSet<string>(AssetDatabase.FindAssets("t:Material").Select(AssetDatabase.GUIDToAssetPath));
                foreach (var p in paths)
                {
                    // バリアントは親を参照する。全テクスチャやシェーダーの依存を再帰的にたどらず候補を絞る。
                    if (!AssetDatabase.IsMainAssetAtPathLoaded(p) &&
                        !AssetDatabase.GetDependencies(p, false).Any(d => d == shaderPath || paths.Contains(d))) continue;
                    foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(p))
                        if (asset is Material m && m != g.material && m.shader == g.shader) list.Add(m);
                }
            }
            siblingMaterials[g] = list;
            return list;
        }

        /// 非表示の値を、グラフのマテリアル以外で同じシェーダーを使うマテリアルへ書く
        static void ApplySharedToSiblings(BNGraph g, IEnumerable<BNBinding> bindings)
        {
            var shared = bindings.Where(IsSharedValue).ToList();
            if (shared.Count == 0) return;
            foreach (var m in SiblingMaterials(g))
            {
                if (m == null || m.shader != g.shader) continue;
                bool written = false;
                foreach (var b in shared)
                {
#if UNITY_2022_1_OR_NEWER
                    // 継承中の値は親で更新する。子に新しいオーバーライドを作らない。
                    if (m.parent != null && !m.IsPropertyOverriden(b.name)) continue;
#endif
                    ApplyBinding(g, m, b);
                    written = true;
                }
                if (written) EditorUtility.SetDirty(m);
            }
        }

        /// BNLighting.cginc があるフォルダ（Assets からのパス）
        public const string PackageIncludeDir = "Packages/io.github.sakusaku-ffffff.noodle-shader/NodeEditor/Shaders";

        public static string IncludeDir()
        {
            // パッケージとして入っていればその場所を使う（旧版の Assets/BlenderPort が残っていても優先する）
            if (AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(PackageIncludeDir + "/BNLighting.cginc") != null) return PackageIncludeDir;
            foreach (var guid in AssetDatabase.FindAssets("BNLighting"))
            {
                var p = AssetDatabase.GUIDToAssetPath(guid);
                if (p.EndsWith("/BNLighting.cginc")) return p.Substring(0, p.Length - "/BNLighting.cginc".Length);
            }
            return PackageIncludeDir;
        }

        public const string ShaderNamePrefix = "NoodleShader/Nodes/";

        /// シェーダーの内部名（Shader.Find や文字列での参照に使われる）
        /// 自分のシェーダーがあればその名前をそのまま使い、グラフやマテリアルの名前を変えても変わらない
        public static string ShaderName(BNGraph g)
        {
            if (g.shader != null && ShaderOwner(g.shader, g) == g)
            {
                var kept = ReadShaderName(AssetDatabase.GetAssetPath(g.shader));
                if (!string.IsNullOrEmpty(kept)) return kept;
            }
            return UniqueShaderName(g, ShaderNamePrefix + g.name);
        }

        /// 新しく付ける内部名が、ほかのシェーダーと被らないようにする
        static string UniqueShaderName(BNGraph g, string name)
        {
            string own = BasePath(g) + ".shader";
            string candidate = name;
            for (int i = 2; i < 1000; i++)
            {
                var other = Shader.Find(candidate);
                if (other == null || AssetDatabase.GetAssetPath(other) == own) return candidate;
                candidate = name + " (" + i + ")";
            }
            return candidate;
        }

        /// シェーダーファイルの先頭にある内部名（Shader "..."）
        static string ReadShaderName(string shaderPath)
        {
            if (string.IsNullOrEmpty(shaderPath) || !File.Exists(shaderPath)) return null;
            using (var r = new StreamReader(shaderPath))
            {
                for (int i = 0; i < 6; i++)
                {
                    var line = r.ReadLine();
                    if (line == null) break;
                    if (!line.StartsWith("Shader")) continue;
                    int a = line.IndexOf('"'), b = line.LastIndexOf('"');
                    return a >= 0 && b > a ? line.Substring(a + 1, b - a - 1) : null;
                }
            }
            return null;
        }

        static string BasePath(BNGraph g)
        {
            var p = AssetDatabase.GetAssetPath(g);
            return Path.Combine(Path.GetDirectoryName(p), Path.GetFileNameWithoutExtension(p)).Replace('\\', '/');
        }

        /// グラフをコンパイルしてシェーダーとマテリアルを更新する
        /// forceImport: コードが変わらなくてもシェーダーを再インポートする（.cginc だけ更新されたときなど）
        public static Status Compile(BNGraph g, bool forceImport = false) => Compile(g, forceImport, true);

        internal static Status Compile(BNGraph g, bool forceImport, bool pullFromMaterial)
        {
            var st = new Status { time = DateTime.Now };
            lastStatus[g] = st;
            if (g == null || string.IsNullOrEmpty(AssetDatabase.GetAssetPath(g)))
            {
                st.errors.Add("グラフがアセットとして保存されていません");
                return st;
            }
            if (PlayerSettings.colorSpace != ColorSpace.Linear)
                st.warnings.Add(BNLang.Ja ? "プロジェクトの色空間が Linear ではありません（Blender と色が合いません）" : "Project color space is not Linear");

            if (pullFromMaterial) PullFromMaterial(g);
            var res = BNShaderGen.Generate(g, ShaderName(g), IncludeDir());
            st.errors.AddRange(res.errors);
            st.warnings.AddRange(res.warnings);
            if (res.errors.Count > 0) return st;

            // シェーダー（ほかのグラフのものは上書きせず、自分用に新しく作る）
            var prevShader = g.shader;
            bool ownsPrev = prevShader != null && ShaderOwner(prevShader, g) == g;
            string shaderPath = ownsPrev ? AssetDatabase.GetAssetPath(prevShader) : OwnShaderPath(g);
            if (prevShader != null && !ownsPrev)
                st.warnings.Add((BNLang.Ja ? "ほかのグラフと共有していたシェーダーを分けました: " : "Separated a shader shared with another graph: ") + shaderPath);
            string old = File.Exists(shaderPath) ? File.ReadAllText(shaderPath) : null;
            if (old != res.code)
            {
                File.WriteAllText(shaderPath, res.code, new System.Text.UTF8Encoding(false));
                AssetDatabase.ImportAsset(shaderPath, ImportAssetOptions.ForceSynchronousImport);
            }
            else if (forceImport && old != null)
                AssetDatabase.ImportAsset(shaderPath, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
            if (shader == null)
            {
                st.errors.Add("シェーダーの読み込みに失敗しました: " + shaderPath);
                return st;
            }
            bool dirty = g.shader != shader;
            g.shader = shader;

            // マテリアル（ほかのグラフのものなら値ごと複製し、見失っていたら同じシェーダーのものを探す）
            if (g.material != null && !OwnsMaterial(g, g.material, prevShader, ownsPrev))
            {
                var src = g.material;
                var matPath = AssetDatabase.GenerateUniqueAssetPath(BasePath(g) + ".mat");
                var m = new Material(src) { name = Path.GetFileNameWithoutExtension(matPath) };
                AssetDatabase.CreateAsset(m, matPath);
                g.material = m;
                dirty = true;
                st.warnings.Add((BNLang.Ja ? "ほかのグラフと共有していたマテリアルを分けました: " : "Separated a material shared with another graph: ") + matPath);
            }
            if (g.material == null && old != null)
            {
                g.material = FindLostMaterial(g, shader);
                if (g.material != null) dirty = true;
            }
            if (g.material == null)
            {
                var matPath = AssetDatabase.GenerateUniqueAssetPath(BasePath(g) + ".mat");
                var m = new Material(shader) { name = Path.GetFileNameWithoutExtension(matPath) };
                AssetDatabase.CreateAsset(m, matPath);
                g.material = m;
                dirty = true;
            }
            if (g.material.shader != shader) g.material.shader = shader;
            lastBindings[g] = res.bindings;
            lastTextures[g] = new Dictionary<string, Texture>();
            ApplySettingsToMaterial(g, res.renderQueue);
            // 放射があればライトマッパーに渡す（Meta パスがあるときだけ意味がある）
            var gi = g.settings.lightmapSupport && res.hasEmission ? MaterialGlobalIlluminationFlags.BakedEmissive : MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            if (g.material.globalIlluminationFlags != gi) g.material.globalIlluminationFlags = gi;
            ApplyBindings(g, res.bindings, false);
            siblingMaterials.Remove(g);
            ApplySharedToSiblings(g, res.bindings);
            if (dirty) EditorUtility.SetDirty(g);
            CollectShaderMessages(g, st);
            return st;
        }

        public static void CollectShaderMessages(BNGraph g, Status st)
        {
            if (g.shader == null) return;
            foreach (var m in ShaderUtil.GetShaderMessages(g.shader))
            {
                var s = $"{m.message} (line {m.line}, {m.platform})";
                if (m.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error) { if (!st.errors.Contains(s)) st.errors.Add(s); }
                else if (!st.warnings.Contains(s)) st.warnings.Add(s);
            }
        }

        static void ApplySettingsToMaterial(BNGraph g, int renderQueue)
        {
            var m = g.material;
            var s = g.settings;
            if (m.HasProperty("_Cutoff")) m.SetFloat("_Cutoff", s.alphaClip);
            m.renderQueue = renderQueue;
            // VRChat のフォールバック用に _MainTex を設定（最初の sRGB 画像）。ノードが _MainTex を使っているならそのまま
            bool nodeMainTex = lastBindings.TryGetValue(g, out var bl) && bl.Any(b => b.name == "_MainTex");
            if (!nodeMainTex && m.HasProperty("_MainTex"))
            {
                var img = g.nodes.FirstOrDefault(n => n.type == "ShaderNodeTexImage" && n.texture != null && n.GetProp("colorspace", "sRGB") == "sRGB"
                                                      && !BNTexInfo.Of(n.texture).isNormalMap);
                m.SetTexture("_MainTex", img != null ? img.texture : null);
            }
        }

        // ---- 値の同期 -------------------------------------------------------------
        /// バインディングの現在値をグラフから読んでマテリアルへ書く
        public static void ApplyBindings(BNGraph g, List<BNBinding> bindings, bool includeExposed)
        {
            var m = g.material;
            if (m == null) return;
            foreach (var b in bindings)
            {
                if (b.exposed && !includeExposed) continue;
                ApplyBinding(g, m, b);
            }
        }

        public static void ApplyBinding(BNGraph g, Material m, BNBinding b)
        {
            // 焼き込んだテクスチャ（nodeId はフレームの ID）
            if (b.kind == BNBindKind.Texture && BNFrameBake.IsBindingKey(b.key))
            {
                var bt = BNFrameBake.BakedTexture(g, b.nodeId, b.key);
                if (m.GetTexture(b.name) != bt) m.SetTexture(b.name, bt);
                return;
            }
            var n = g.Find(b.nodeId);
            if (n == null) return;
            switch (b.kind)
            {
                case BNBindKind.Texture:
                    if (m.GetTexture(b.name) != n.texture) m.SetTexture(b.name, n.texture);
                    // ベイク用の一時マテリアルは同期の基準にしない
                    if (m == g.material) RememberTexture(g, n);
                    break;
                case BNBindKind.Float:
                    m.SetFloat(b.name, ReadValue(n, b.key)[0]);
                    break;
                case BNBindKind.Vector:
                {
                    var v = ReadValue(n, b.key);
                    m.SetVector(b.name, new Vector4(v[0], v.Length > 1 ? v[1] : 0f, v.Length > 2 ? v[2] : 0f, v.Length > 3 ? v[3] : 0f));
                    break;
                }
                case BNBindKind.Color:
                {
                    var v = ReadValue(n, b.key);
                    // Color プロパティは sRGB として保存・変換されるのでガンマ空間の値を書く
                    m.SetColor(b.name, new Color(v[0], v[1], v[2], v.Length > 3 ? v[3] : 1f).gamma);
                    break;
                }
            }
        }

        /// ノードの値（リニア）
        public static float[] ReadValue(BNNodeData n, string key)
        {
            var def = BNLibrary.Get(n.type);
            if (key == "#value") return new[] { BNFormat.ParseF(n.GetProp("value", "0.5"), 0.5f) };
            if (key == "#color") return BNFormat.ParseArr(n.GetProp("color", "0.5,0.5,0.5,1"), 4, new[] { 0.5f, 0.5f, 0.5f, 1f });
            if (key == "#direction")
            {
                var d = BNFormat.ParseArr(n.GetProp("direction", "0,0,1"), 3, new[] { 0f, 0f, 1f });
                var l = Mathf.Sqrt(d[0] * d[0] + d[1] * d[1] + d[2] * d[2]);
                if (l > 1e-6f) for (int i = 0; i < 3; i++) d[i] /= l;
                return new[] { d[0], d[1], d[2], 0f };
            }
            if (key.StartsWith("#rampPos") || key.StartsWith("#ramp"))
            {
                bool pos = key.StartsWith("#rampPos");
                int i = int.Parse(key.Substring(pos ? 8 : 5));
                var stops = n.ramp.OrderBy(s => s.pos).ToList();
                if (i >= stops.Count) return new[] { 0f, 0f, 0f, 1f };
                if (pos) return new[] { stops[i].pos };
                var c = stops[i].color;
                return new[] { c.r, c.g, c.b, c.a };
            }
            var s = def?.Input(key);
            if (s == null) return new[] { 0f, 0f, 0f, 0f };
            var v = BNFormat.ParseArr(n.GetInput(key), s.def.Length, s.def);
            return v;
        }

        /// 値だけの変更をマテリアルへ即時反映（再コンパイル不要なら true）
        public static bool TryApplyValue(BNGraph g, BNNodeData n)
        {
            if (g.material == null) return false;
            if (!lastBindings.TryGetValue(g, out var bindings)) return false;
            bool constants = g.settings.inlineConstants || g.settings.lockConstants;
            bool any = false;
            var mine = new List<BNBinding>();
            foreach (var b in bindings)
            {
                if (b.nodeId != n.id) continue;
                // 公開値は定数化中も先に反映し、コンパイル時に古い値が戻るのを防ぐ
                if (constants && !b.exposed) continue;
                ApplyBinding(g, g.material, b);
                mine.Add(b);
                any = true;
            }
            if (any)
            {
                EditorUtility.SetDirty(g.material);
                // 複製したマテリアルにも非表示の値をそろえる（そろえないと、配線や再構築をしたときしか見た目に出ない）
                ApplySharedToSiblings(g, mine);
            }
            return any && !constants;
        }

        // null も同期済みの値として記録する（画像の解除と未記録を区別）
        static void RememberTexture(BNGraph g, BNNodeData n)
        {
            if (!lastTextures.TryGetValue(g, out var textures))
                lastTextures[g] = textures = new Dictionary<string, Texture>();
            textures[n.id] = n.texture;
        }

        /// マテリアル側で変更された公開プロパティ・テクスチャをノードへ取り込む
        public static void PullFromMaterial(BNGraph g)
        {
            var m = g.material;
            if (m == null || m.shader == null || !lastBindings.TryGetValue(g, out var bindings)) return;
            foreach (var b in bindings)
            {
                var n = g.Find(b.nodeId);
                if (n == null || !m.HasProperty(b.name)) continue;
                if (b.kind == BNBindKind.Texture)
                {
                    if (BNFrameBake.IsBindingKey(b.key)) continue;
                    // 前回の同期後にノードで編集した画像は、古いマテリアル値で戻さない
                    Texture previous = null;
                    bool hasBaseline = lastTextures.TryGetValue(g, out var textures) && textures.TryGetValue(n.id, out previous);
                    if (hasBaseline && n.texture != previous) continue;
                    var t = m.GetTexture(b.name);
                    // 基準がないとき（エディター再起動直後など）は、空のマテリアルでノードの画像を消さない
                    if (t != n.texture && (t != null || hasBaseline))
                    {
                        n.texture = t;
                        // Inspector からの差し替えもノード側と同じ色空間に合わせる
                        var info = BNTexInfo.Of(t);
                        if (info.valid) n.SetProp("colorspace", info.isNormalMap || !info.sRGB ? "Non-Color" : "sRGB");
                        EditorUtility.SetDirty(g);
                    }
                    // ノードとマテリアルが一致しているときだけ基準にする
                    if (n.texture == t) RememberTexture(g, n);
                }
                else if (b.exposed && b.kind == BNBindKind.Float && b.key == "#value")
                    n.SetProp("value", BNFormat.F(m.GetFloat(b.name)));
                else if (b.exposed && b.kind == BNBindKind.Color && b.key == "#color")
                {
                    var c = m.GetColor(b.name).linear;
                    n.SetProp("color", BNFormat.Arr(c.r, c.g, c.b, m.GetColor(b.name).a));
                }
            }
        }

        public static bool HasBindings(BNGraph g) => lastBindings.ContainsKey(g);

        /// まだ対応表がなければ、ファイルを書かずに作っておく（コンパイル前にマテリアル側の変更を取り込めるように）
        public static void PrimeBindings(BNGraph g)
        {
            if (g == null || g.material == null || HasBindings(g)) return;
            var res = BNShaderGen.Generate(g, ShaderName(g), IncludeDir());
            if (res.errors.Count == 0) lastBindings[g] = res.bindings;
        }

        // ---- 持ち主の判定 ----------------------------------------------------------
        // 名前を変えたグラフのシェーダーは古い名前のまま残るので、同じ名前のグラフを新しく作ると
        // そのシェーダーを上書きしてしまう（Ctrl+D で複製したグラフも同じシェーダー / マテリアルを指す）。
        // シェーダーの先頭にグラフの GUID を書いておき、それで持ち主を決める

        public const string PathHeader = "// グラフ: ";
        public const string GuidHeader = "// GraphGUID: ";
        public const string LibVersionHeader = "// BNLibVersion: ";

        public static string GraphGuid(BNGraph g) => AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(g));

        /// シェーダーファイルの先頭のコメント（グラフの GUID、最後に書き出したときのグラフのパス、シェーダーライブラリの版数）。
        /// 先頭のコメント行（// で始まる行）をすべて読む。版数のない古いものは 1
        public static void ReadHeader(string shaderPath, out string guid, out string graphPath, out int libVersion)
        {
            guid = null;
            graphPath = null;
            libVersion = 1;
            if (string.IsNullOrEmpty(shaderPath) || !File.Exists(shaderPath)) return;
            using (var r = new StreamReader(shaderPath))
            {
                string line;
                while ((line = r.ReadLine()) != null && line.StartsWith("//"))
                {
                    if (line.StartsWith(GuidHeader)) guid = line.Substring(GuidHeader.Length).Trim();
                    else if (line.StartsWith(PathHeader)) graphPath = line.Substring(PathHeader.Length).Trim();
                    else if (line.StartsWith(LibVersionHeader) && int.TryParse(line.Substring(LibVersionHeader.Length).Trim(), out var v)) libVersion = v;
                }
            }
        }

        /// シェーダーの持ち主のグラフ（わからなければ null）
        /// claimant: 使おうとしているグラフ。どのグラフも指していない古いシェーダーは、最後に書き出したのがこのグラフなら持ち主にする
        public static BNGraph ShaderOwner(Shader s, BNGraph claimant = null, List<BNGraph> allGraphs = null)
        {
            var path = AssetDatabase.GetAssetPath(s);
            if (string.IsNullOrEmpty(path)) return null;
            ReadHeader(path, out var guid, out var graphPath, out _);
            if (!string.IsNullOrEmpty(guid))
            {
                var owner = AssetDatabase.LoadAssetAtPath<BNGraph>(AssetDatabase.GUIDToAssetPath(guid));
                if (owner != null && (owner.shader == s || owner.shader == null)) return owner;
            }
            // GUID のない古いシェーダー: 最後に書き出したグラフ → ファイル名が同じグラフ → パス順で最初のグラフ
            var refs = (allGraphs ?? BNRebuild.FindAllGraphs()).Where(x => x.shader == s).ToList();
            if (refs.Count == 0)
                return claimant != null && AssetDatabase.GetAssetPath(claimant) == graphPath ? claimant : null;
            var baseName = Path.GetFileNameWithoutExtension(path);
            return refs.FirstOrDefault(x => AssetDatabase.GetAssetPath(x) == graphPath)
                   ?? refs.FirstOrDefault(x => x.name == baseName)
                   ?? refs.OrderBy(x => AssetDatabase.GetAssetPath(x), StringComparer.Ordinal).First();
        }

        /// 自分のシェーダーがないときの書き出し先（同じ名前のファイルがほかのグラフのものなら別の名前にする）
        static string OwnShaderPath(BNGraph g)
        {
            var p = BasePath(g) + ".shader";
            if (!File.Exists(p)) return p;
            var s = AssetDatabase.LoadAssetAtPath<Shader>(p);
            return s != null && ShaderOwner(s, g) == g ? p : AssetDatabase.GenerateUniqueAssetPath(p);
        }

        /// マテリアルがこのグラフのものか（ほかのグラフも同じマテリアルを指していたら、シェーダーの持ち主のもの）
        static bool OwnsMaterial(BNGraph g, Material m, Shader prevShader, bool ownsPrevShader)
        {
            if (ownsPrevShader && m.shader == prevShader) return true;
            var all = BNRebuild.FindAllGraphs();
            var users = all.Where(x => x.material == m).ToList();
            if (!users.Contains(g)) users.Add(g);
            if (users.Count == 1) return true;
            var owner = m.shader != null ? ShaderOwner(m.shader, null, all) : null;
            if (owner != null && users.Contains(owner)) return owner == g;
            return (users.FirstOrDefault(x => x.name == m.name)
                    ?? users.OrderBy(x => AssetDatabase.GetAssetPath(x), StringComparer.Ordinal).First()) == g;
        }

        /// 参照を見失ったグラフのマテリアルを、同じシェーダーを使っているマテリアルから探す
        static Material FindLostMaterial(BNGraph g, Shader shader)
        {
            var used = new HashSet<Material>(BNRebuild.FindAllGraphs().Where(x => x != g && x.material != null).Select(x => x.material));
            var cands = AssetDatabase.FindAssets("t:Material")
                .Select(guid => AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid)))
                .Where(m => m != null && m.shader == shader && !used.Contains(m))
#if UNITY_2022_1_OR_NEWER
                .Where(m => m.parent == null)   // Material Variant（ライトマップを持たせた建物ごとのマテリアルなど）はグラフのマテリアルにしない
#endif
                .ToList();
            var basePath = BasePath(g) + ".mat";
            return cands.FirstOrDefault(m => AssetDatabase.GetAssetPath(m) == basePath)
                   ?? (cands.Count == 1 ? cands[0] : null);
        }

        // ---- アセット ------------------------------------------------------------
        public static BNGraph CreateDefaultGraph()
        {
            var g = ScriptableObject.CreateInstance<BNGraph>();
            var bsdf = new BNNodeData { id = g.NewId(), type = "ShaderNodeBsdfPrincipled", position = new Vector2(-300, -120) };
            var output = new BNNodeData { id = g.NewId(), type = "ShaderNodeOutputMaterial", position = new Vector2(40, -60) };
            output.SetProp("is_active_output", "1");
            g.nodes.Add(bsdf);
            g.nodes.Add(output);
            g.links.Add(new BNLinkData { fromNode = bsdf.id, fromSocket = "BSDF", toNode = output.id, toSocket = "Surface" });
            return g;
        }
    }
}
