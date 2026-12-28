// Noodle Shader — Blender から書き出したノードツリー（BlenderExport/bn_export.py の JSON）を読み込んでグラフを作る
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace NoodleShader.NodeEditor
{
    public static class BNBlenderImport
    {
        // ---- JSON の形（bn_export.py と同じ） ----
        [Serializable] class JKV { public string key; public string value; }
        [Serializable] class JVec2 { public float x, y; }
        [Serializable] class JImage { public string name; public string file; public string path; public string colorspace; }
        [Serializable] class JStop { public float pos; public float[] color; }
        [Serializable] class JPoint { public float x, y; public int handle; }
        [Serializable] class JCurve { public List<JPoint> points; }
        [Serializable] class JNode
        {
            public string name, type, label;
            public JVec2 location;
            public List<JKV> props, inputs;
            public JImage image;
            public List<JStop> ramp;
            public List<JCurve> curves;
        }
        [Serializable] class JLink { public string fromNode, fromSocket, toNode, toSocket; }
        [Serializable] class JMaterial
        {
            public string name, render_method, blend_method;
            public bool backface_culling;
            public List<JNode> nodes;
            public List<JLink> links;
        }
        [Serializable] class JDoc { public string format; public int version; public string blender; public List<JMaterial> materials; }

        /// Blender のバージョンで名前が変わったノード
        static readonly Dictionary<string, string> Alias = new Dictionary<string, string>
        {
            { "ShaderNodeBsdfAnisotropic", "ShaderNodeBsdfGlossy" },   // Blender 4 以降の光沢BSDF
        };

        public class Options
        {
            public bool lightmapSupport;      // ワールド用（ライトマップ・Meta パス）
            public bool overwrite = true;     // 同じ名前のグラフがあれば作り直す
            public bool skipOptimizations;    // テスト用: シェーダーの最適化を切る（巨大なグラフのコンパイルが速い）
            public bool additionalLights = true;  // false: 追加ライトのパス（ForwardAdd）を出さない（ポイントライトなどがないワールド向け）
            public string textureFolder;      // 同名画像を探すときに優先する Assets 内のフォルダ
            internal bool interactiveTextures;
        }

        public class Result
        {
            public List<BNGraph> graphs = new List<BNGraph>();
            public List<string> warnings = new List<string>();
        }

        [MenuItem("Tools/Noodle Shader/Blender から読み込む (Import from Blender JSON)...")]
        static void ImportMenu()
        {
            var json = EditorUtility.OpenFilePanel("Blender のノード（bn_export.py の JSON）", "", "json");
            if (string.IsNullOrEmpty(json)) return;
            var folder = EditorUtility.SaveFolderPanel("グラフを保存するフォルダ（Assets の中）", "Assets", "");
            if (string.IsNullOrEmpty(folder)) return;
            var rel = ToAssetPath(folder);
            if (rel == null) { EditorUtility.DisplayDialog("Noodle Shader", "Assets の中のフォルダを選んでください", "OK"); return; }
            bool world = EditorUtility.DisplayDialog("Noodle Shader", "ワールド用に読み込みますか？（ライトマップ対応をオン）", "ワールド用", "アバター用");
            var r = ImportFile(json, rel, new Options { lightmapSupport = world, interactiveTextures = true });
            foreach (var w in r.warnings) Debug.LogWarning("[Noodle Shader] " + w);
            EditorUtility.DisplayDialog("Noodle Shader", $"{r.graphs.Count} 個のマテリアルを読み込みました（警告 {r.warnings.Count} 件はコンソール）", "OK");
        }

        /// -executeMethod NoodleShader.NodeEditor.BNBlenderImport.ImportBatch -bnJson <json> -bnFolder Assets/... [-bnTextureFolder Assets/...] [-bnWorld]
        public static void ImportBatch()
        {
            var args = Environment.GetCommandLineArgs();
            string Arg(string k) { int i = Array.IndexOf(args, k); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
            var json = Arg("-bnJson");
            var folder = Arg("-bnFolder") ?? "Assets/NoodleShader";
            var r = ImportFile(json, folder, new Options
            {
                lightmapSupport = args.Contains("-bnWorld"),
                skipOptimizations = args.Contains("-bnSkipOpt"),
                additionalLights = !args.Contains("-bnNoAddLights"),
                textureFolder = Arg("-bnTextureFolder"),
            });
            foreach (var w in r.warnings) Debug.LogWarning("[Noodle Shader] " + w);
            Debug.Log($"[Noodle Shader] imported {r.graphs.Count} graphs into {folder}");
        }

        public static Result ImportFile(string jsonPath, string folder, Options opt)
        {
            var res = new Result();
            var doc = JsonUtility.FromJson<JDoc>(File.ReadAllText(jsonPath));
            if (doc == null || doc.format != "blenderport-nodes" || doc.materials == null)
                throw new ArgumentException("bn_export.py の JSON ではありません: " + jsonPath);
            folder = ToAssetPath(folder);
            if (folder == null) throw new ArgumentException("保存先は Assets 内のフォルダを指定してください。", nameof(folder));
            EnsureFolder(folder);
            var textures = new TextureLookup(folder, opt);
            var targets = new List<(JMaterial material, string path, BNGraph existing)>();
            var materials = doc.materials.Where(m => m != null && !string.IsNullOrEmpty(m.name));
            if (materials.Count() != doc.materials.Count) res.warnings.Add("名前のないマテリアルをスキップしました");
            foreach (var group in materials.GroupBy(m => $"{folder}/{Sanitize(m.name)}.asset", StringComparer.OrdinalIgnoreCase))
            {
                var path = group.Key;
                if (group.Count() > 1)
                {
                    res.warnings.Add($"{path}: 出力名が重複するためスキップしました（{string.Join(", ", group.Select(m => m.name))}）");
                    continue;
                }
                var existing = AssetDatabase.LoadMainAssetAtPath(path) as BNGraph;
                if (existing == null && IsOccupied(path))
                {
                    res.warnings.Add($"{path}: 既存のアセットまたはフォルダと衝突するためスキップしました");
                    continue;
                }
                targets.Add((group.First(), path, existing));
            }
            foreach (var target in targets)
            {
                try { res.graphs.Add(ImportMaterial(target.material, target.path, target.existing, opt, textures, res.warnings)); }
                catch (Exception e) { res.warnings.Add($"{target.material.name}: 読み込めませんでした: {e.Message}"); }
            }
            AssetDatabase.SaveAssets();
            foreach (var g in res.graphs)
            {
                try
                {
                    var st = BNBuild.Compile(g, forceImport: true, pullFromMaterial: !opt.overwrite);
                    foreach (var e in st.errors) res.warnings.Add($"{g.name}: コンパイルエラー: {e}");
                    foreach (var w in st.warnings) res.warnings.Add($"{g.name}: {w}");
                }
                catch (Exception e) { res.warnings.Add($"{g.name}: コンパイルエラー: {e.Message}"); }
            }
            AssetDatabase.SaveAssets();
            return res;
        }

        static bool IsOccupied(string path) =>
            !string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(path, AssetPathToGUIDOptions.OnlyExistingAssets)) ||
            File.Exists(path) || File.Exists(path + ".meta") || Directory.Exists(path);

        static BNGraph ImportMaterial(JMaterial m, string path, BNGraph existing, Options opt, TextureLookup textures, List<string> warn)
        {
            if (existing != null && !opt.overwrite) return existing;
            var g = existing != null ? UnityEngine.Object.Instantiate(existing) : ScriptableObject.CreateInstance<BNGraph>();
            try
            {
                ConvertMaterial(m, g, opt, textures, warn);
                g.name = Path.GetFileNameWithoutExtension(path);
                if (existing != null)
                {
                    // エクスポーターは出力からたどれるノードだけを書き出す。
                    // 未対応ノードなどで配線が欠けても未接続のままコード生成できるため、先に検査する。
                    if (BNShaderGen.ActiveOutput(g) == null)
                        throw new InvalidOperationException("マテリアル出力がないため既存グラフを維持しました");
                    if (g.links.Count != m.links.Count)
                        throw new InvalidOperationException($"接続を {m.links.Count - g.links.Count} 件変換できなかったため既存グラフを維持しました");
                    // 循環参照などでコード生成できない場合は、保存済みのグラフを維持する。
                    var validation = BNShaderGen.Generate(g, g.name, BNBuild.IncludeDir());
                    if (validation.errors.Count > 0) throw new InvalidOperationException(string.Join(" / ", validation.errors));
                    EditorUtility.CopySerialized(g, existing);
                    EditorUtility.SetDirty(existing);
                    return existing;
                }
                if (IsOccupied(path)) throw new IOException($"出力先が使用されています: {path}");
                AssetDatabase.CreateAsset(g, path);
                if (!AssetDatabase.Contains(g)) throw new IOException($"アセットを作成できませんでした: {path}");
                return g;
            }
            finally
            {
                if (!AssetDatabase.Contains(g)) UnityEngine.Object.DestroyImmediate(g);
            }
        }

        static void ConvertMaterial(JMaterial m, BNGraph g, Options opt, TextureLookup textures, List<string> warn)
        {
            if (m.nodes == null || m.links == null) throw new ArgumentException("ノードまたは接続の一覧がありません");
            g.nodes.Clear();
            g.links.Clear();
            g.frames?.Clear();
            g.nextId = 1;

            // 設定
            g.settings.lightmapSupport = opt.lightmapSupport;
            g.settings.skipOptimizations = opt.skipOptimizations;
            g.settings.additionalLights = opt.additionalLights;
            g.settings.cull = m.backface_culling ? UnityEngine.Rendering.CullMode.Back : UnityEngine.Rendering.CullMode.Off;
            var idOf = new Dictionary<string, string>();
            var defOf = new Dictionary<string, BNNodeDef>();
            foreach (var jn in m.nodes)
            {
                var type = Alias.TryGetValue(jn.type, out var a) ? a : jn.type;
                var def = BNLibrary.Get(type);
                if (def == null) { warn.Add($"{m.name}: 未対応のノード {jn.type}（{jn.name}）を飛ばしました"); continue; }
                var n = new BNNodeData
                {
                    id = g.NewId(),
                    type = type,
                    label = jn.label ?? "",
                    // Blender は上が +Y、ノードエディタは下が +Y
                    position = jn.location != null ? new Vector2(jn.location.x, -jn.location.y) : Vector2.zero,
                };
                if (jn.props != null)
                    foreach (var kv in jn.props)
                    {
                        var prop = def.Prop(kv.key);
                        if (prop == null &&
                            !(type == "ShaderNodeValue" && kv.key == "value") &&
                            !(type == "ShaderNodeRGB" && kv.key == "color") &&
                            !(type == "ShaderNodeOutputMaterial" && kv.key == "is_active_output")) continue;
                        if (prop?.kind == BNPropKind.Int)
                        {
                            if (BNFormat.TryParseI(kv.value, out var value)) n.SetProp(kv.key, BNFormat.I(value));
                            else warn.Add($"{m.name}: {jn.name}.{kv.key} の値 '{kv.value}' を整数として読めないため既定値 {prop.def} を使います");
                        }
                        else n.SetProp(kv.key, kv.value);
                    }
                var inIds = new HashSet<string>(def.inputs.Select(s => s.id));
                if (jn.inputs != null)
                    foreach (var kv in jn.inputs)
                        if (inIds.Contains(kv.key)) n.SetInput(kv.key, kv.value);
                if (jn.ramp != null && jn.ramp.Count > 0)
                    foreach (var s in jn.ramp)
                    {
                        var c = s.color != null && s.color.Length >= 4 ? new Color(s.color[0], s.color[1], s.color[2], s.color[3]) : Color.white;
                        n.ramp.Add(new BNRampStop { pos = s.pos, color = c });
                    }
                if (jn.curves != null)
                    foreach (var jc in jn.curves)
                    {
                        var cv = new BNCurve();
                        if (jc.points != null)
                            foreach (var p in jc.points) cv.points.Add(new BNCurvePoint { x = p.x, y = p.y, handle = p.handle });
                        n.curves.Add(cv);
                    }
                // JsonUtility は無いフィールドも空のオブジェクトで作るので、ファイル名で判定する
                if (jn.image != null && (!string.IsNullOrEmpty(jn.image.file) || !string.IsNullOrEmpty(jn.image.name)))
                    n.texture = textures.Find(jn.image, $"{m.name}/{jn.name}", warn);
                g.nodes.Add(n);
                idOf[jn.name] = n.id;
                defOf[n.id] = def;
            }

            foreach (var l in m.links)
            {
                if (!idOf.TryGetValue(l.fromNode, out var f) || !idOf.TryGetValue(l.toNode, out var t)) continue;
                var fd = defOf[f]; var td = defOf[t];
                if (!fd.outputs.Any(s => s.id == l.fromSocket)) { warn.Add($"{m.name}: 出力 {l.fromNode}.{l.fromSocket} がありません"); continue; }
                if (!td.inputs.Any(s => s.id == l.toSocket)) { warn.Add($"{m.name}: 入力 {l.toNode}.{l.toSocket} がありません"); continue; }
                g.links.Add(new BNLinkData { fromNode = f, fromSocket = l.fromSocket, toNode = t, toSocket = l.toSocket });
            }

            if (m.render_method == "BLENDED") g.settings.renderMethod = BNRenderMethod.Blended;
            else if (m.render_method == "DITHERED" && HasPrincipledAlpha(g, defOf))
                g.settings.renderMethod = BNRenderMethod.Dithered;
            else if (g.nodes.Any(n => n.type == "ShaderNodeBsdfTransparent" || n.type == "ShaderNodeBsdfGlass" ||
                                      n.type == "ShaderNodeBsdfRefraction"))
                g.settings.renderMethod = BNRenderMethod.Blended;
            else g.settings.renderMethod = BNRenderMethod.Opaque;
        }

        static bool HasPrincipledAlpha(BNGraph g, Dictionary<string, BNNodeDef> defs)
        {
            var output = BNShaderGen.ActiveOutput(g);
            if (output == null) return false;
            var links = g.links.GroupBy(l => (l.toNode, l.toSocket)).ToDictionary(group => group.Key, group => group.Last());
            if (!links.TryGetValue((output.id, "Surface"), out var surface)) return false;
            var nodes = g.nodes.ToDictionary(n => n.id);
            var seen = new HashSet<string>();
            var pending = new Stack<BNLinkData>();
            pending.Push(surface);
            while (pending.Count != 0)
            {
                var link = pending.Pop();
                var def = defs[link.fromNode];
                if (def.Output(link.fromSocket).type != BNType.Shader || !seen.Add(link.fromNode)) continue;
                var node = nodes[link.fromNode];
                if (node.type == "ShaderNodeBsdfPrincipled" &&
                    (links.ContainsKey((node.id, "Alpha")) || BNFormat.ParseF(node.GetInput("Alpha"), 1f) < 1f)) return true;
                foreach (var input in def.inputs)
                    if (input.type == BNType.Shader && links.TryGetValue((node.id, input.id), out var source)) pending.Push(source);
            }
            return false;
        }

        sealed class TextureLookup
        {
            readonly string outputFolder;
            readonly string searchFolder;
            readonly bool interactive;
            readonly Dictionary<(string path, bool srgb), Texture> copies = new Dictionary<(string, bool), Texture>();
            ILookup<string, string> pathsByFile;

            public TextureLookup(string outputFolder, Options options)
            {
                this.outputFolder = outputFolder;
                searchFolder = ToAssetPath(options.textureFolder);
                interactive = options.interactiveTextures && !Application.isBatchMode;
            }

            public Texture Find(JImage image, string context, List<string> warn)
            {
                var file = string.IsNullOrEmpty(image.file) ? image.name : image.file;
                string path = null;
                var source = ToProjectPath(image.path);
                if (source != null && (source.StartsWith("Assets/") || source.StartsWith("Packages/")) &&
                    AssetDatabase.LoadAssetAtPath<Texture>(source) != null) path = source;
                if (path == null)
                {
                    if (pathsByFile == null)
                        pathsByFile = AssetDatabase.FindAssets("t:Texture").Select(AssetDatabase.GUIDToAssetPath)
                            .Distinct().ToLookup(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase);
                    var candidates = pathsByFile[file].OrderBy(p => p, StringComparer.Ordinal).ToList();
                    if (searchFolder != null)
                    {
                        var preferred = candidates.Where(p => p.StartsWith(searchFolder + "/", StringComparison.OrdinalIgnoreCase)).ToList();
                        if (preferred.Count > 0) candidates = preferred;
                    }
                    if (candidates.Count == 0)
                    {
                        warn.Add($"{context}: 画像 {file} がプロジェクトに見つかりません");
                        return null;
                    }
                    if (candidates.Count == 1) path = candidates[0];
                    else
                    {
                        var message = $"{context}: 画像 {file} の候補が複数あります。\n{string.Join("\n", candidates)}";
                        if (interactive && EditorUtility.DisplayDialog("Noodle Shader", message, "画像を選択", "割り当てない"))
                        {
                            var selected = EditorUtility.OpenFilePanel(file, searchFolder ?? outputFolder, Path.GetExtension(file).TrimStart('.'));
                            var relative = ToProjectPath(selected);
                            path = candidates.FirstOrDefault(p => string.Equals(p, relative, StringComparison.OrdinalIgnoreCase));
                        }
                        if (path == null)
                        {
                            warn.Add(message);
                            return null;
                        }
                    }
                }

                var texture = AssetDatabase.LoadAssetAtPath<Texture>(path);
                if (texture == null || !(AssetImporter.GetAtPath(path) is TextureImporter importer) ||
                    string.IsNullOrEmpty(image.colorspace)) return texture;
                bool srgb = image.colorspace != "Non-Color";
                if (importer.sRGBTexture == srgb) return texture;
                if (copies.TryGetValue((path, srgb), out var copy)) return copy;

                var mismatch = $"{context}: {path} の sRGB 設定が Blender の {image.colorspace} と異なります。";
                if (interactive)
                {
                    int choice = EditorUtility.DisplayDialogComplex("Noodle Shader", mismatch,
                        "別コピーを作成", "設定を維持", "元の画像の設定を変更");
                    if (choice == 2)
                    {
                        importer.sRGBTexture = srgb;
                        importer.SaveAndReimport();
                        return AssetDatabase.LoadAssetAtPath<Texture>(path);
                    }
                    if (choice == 0)
                    {
                        var name = $"{Path.GetFileNameWithoutExtension(path)}_{(srgb ? "sRGB" : "Linear")}{Path.GetExtension(path)}";
                        var copyPath = AssetDatabase.GenerateUniqueAssetPath($"{outputFolder}/{name}");
                        if (AssetDatabase.CopyAsset(path, copyPath))
                        {
                            try
                            {
                                var copyImporter = AssetImporter.GetAtPath(copyPath) as TextureImporter
                                    ?? throw new IOException($"画像の設定を読み込めませんでした: {copyPath}");
                                copyImporter.sRGBTexture = srgb;
                                copyImporter.SaveAndReimport();
                                copy = AssetDatabase.LoadAssetAtPath<Texture>(copyPath)
                                    ?? throw new IOException($"画像を読み込めませんでした: {copyPath}");
                                copies.Add((path, srgb), copy);
                                return copy;
                            }
                            catch
                            {
                                AssetDatabase.DeleteAsset(copyPath);
                                throw;
                            }
                        }
                        warn.Add($"{context}: 画像をコピーできませんでした: {copyPath}");
                    }
                }
                warn.Add(mismatch + " 既存の設定で割り当てました。");
                return texture;
            }
        }

        static string Sanitize(string s)
        {
            const string invalid = "<>:\"/\\|?*";
            return new string(s.Select(c => char.IsControl(c) || invalid.Contains(c) ? '_' : c).ToArray());
        }

        static string ToAssetPath(string abs)
        {
            var rel = ToProjectPath(abs);
            return rel == "Assets" || rel?.StartsWith("Assets/", StringComparison.Ordinal) == true ? rel : null;
        }

        static string ToProjectPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            var root = Path.GetDirectoryName(Application.dataPath).Replace('\\', '/') + "/";
            var full = Path.GetFullPath(Path.Combine(root, path.Replace('\\', '/'))).Replace('\\', '/');
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full.Substring(root.Length) : null;
        }

        static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;
            if (IsOccupied(folder)) throw new IOException($"保存フォルダを作成できません: {folder}");
            var parent = Path.GetDirectoryName(folder).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
            if (!AssetDatabase.IsValidFolder(folder)) throw new IOException($"保存フォルダを作成できません: {folder}");
        }
    }
}
