// Noodle Shader — エディタウィンドウ（ツールバー・設定・自動コンパイル）
using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace NoodleShader.NodeEditor
{
    public class BNGraphWindow : EditorWindow
    {
        [SerializeField] BNGraph graph;
        BNGraphView view;
        Label statusLabel;
        ObjectField graphField;
        VisualElement settingsPanel;
        Toggle autoToggle;
        double compileAt = -1;
        double pollUntil = -1;
        double nextPoll;
        bool Ja => BNLang.Ja;

        [MenuItem("Window/Noodle Shader/ノードエディタ (Node Editor)")]
        public static void OpenEmpty() => Open(null);

        public static BNGraphWindow Open(BNGraph g)
        {
            BNGraphWindow w = null;
            if (g != null) w = Resources.FindObjectsOfTypeAll<BNGraphWindow>().FirstOrDefault(x => x.graph == g);
            if (w == null) w = CreateWindow<BNGraphWindow>();
            w.titleContent = new GUIContent(g != null ? g.name : "Noodle Shader Nodes");
            w.SetGraph(g);
            w.Show();
            w.Focus();
            return w;
        }

        [OnOpenAsset(0)]
        public static bool OnOpen(int instanceId, int line)
        {
            var g = EditorUtility.InstanceIDToObject(instanceId) as BNGraph;
            if (g == null) return false;
            Open(g);
            return true;
        }

        public static StyleSheet LoadStyle()
        {
            foreach (var guid in AssetDatabase.FindAssets("BNGraph t:StyleSheet"))
            {
                var ss = AssetDatabase.LoadAssetAtPath<StyleSheet>(AssetDatabase.GUIDToAssetPath(guid));
                if (ss != null) return ss;
            }
            return null;
        }

        void OnEnable()
        {
            BNLang.Ja = EditorPrefs.GetBool("NoodleShader.NodeEditor.Ja", true);
            BuildUI();
            Undo.undoRedoPerformed += OnUndoRedo;
            if (graph != null) SetGraph(graph);
        }

        void OnDisable()
        {
            Undo.undoRedoPerformed -= OnUndoRedo;
            if (compileAt >= 0) DoCompile();
        }

        void OnUndoRedo()
        {
            if (graph == null || view == null) return;
            view.Load(graph);
            StructureChanged();
        }

        public void FrameAllNodes() => view?.FrameAll();

        public void SetGraph(BNGraph g)
        {
            // 予約を保存したグラフに反映してから表示対象を切り替える。
            if (graph != g)
            {
                if (compileAt >= 0) DoCompile();
                pollUntil = -1;
            }
            graph = g;
            graphField?.SetValueWithoutNotify(g);
            titleContent = new GUIContent(g != null ? g.name : "Noodle Shader Nodes");
            if (g != null && !BNBuild.HasBindings(g) && g.material != null)
            {
                // 初回: 既存のシェーダーから対応表を作る（公開プロパティの値を取り込むため）
                BNBuild.Compile(g);
            }
            else if (g != null) BNBuild.PullFromMaterial(g);
            view?.Load(g);
            RefreshSettings();
            UpdateStatus();
        }

        // ---- UI ------------------------------------------------------------------
        void BuildUI()
        {
            var root = rootVisualElement;
            root.Clear();
            var ss = LoadStyle();
            if (ss != null) root.styleSheets.Add(ss);

            var bar = new Toolbar();
            graphField = new ObjectField { objectType = typeof(BNGraph), allowSceneObjects = false, value = graph };
            graphField.style.width = 220;
            graphField.RegisterValueChangedCallback(e => SetGraph(e.newValue as BNGraph));
            bar.Add(graphField);
            bar.Add(new ToolbarButton(() => { if (graph != null) DoCompile(); }) { text = Ja ? "コンパイル" : "Compile" });
            autoToggle = new ToolbarToggle { text = Ja ? "自動" : "Auto", value = graph == null || graph.autoCompile };
            autoToggle.RegisterValueChangedCallback(e =>
            {
                if (graph == null) return;
                graph.autoCompile = e.newValue;
                EditorUtility.SetDirty(graph);
            });
            bar.Add(autoToggle);
            bar.Add(new ToolbarButton(() => view?.AutoArrange())
            {
                text = Ja ? "整列" : "Arrange",
                tooltip = Ja ? "ノードを自動で並べます（Shift+L）。2 個以上選んでいるときは選択中のノードだけ" : "Auto-arrange nodes (Shift+L). Only the selected nodes when 2 or more are selected"
            });
            bar.Add(new ToolbarButton(() =>
            {
                if (graph?.material != null) { Selection.activeObject = graph.material; EditorGUIUtility.PingObject(graph.material); }
            }) { text = Ja ? "マテリアル" : "Material" });
            bar.Add(new ToolbarButton(() =>
            {
                if (graph?.material == null) return;
                int count = 0;
                foreach (var go in Selection.gameObjects)
                {
                    var r = go.GetComponent<Renderer>();
                    if (r == null) continue;
                    Undo.RecordObject(r, "Assign Material");
                    var mats = r.sharedMaterials;
                    if (mats.Length == 0) mats = new Material[1];
                    mats[0] = graph.material;
                    r.sharedMaterials = mats;
                    count++;
                }
                ShowNotification(new GUIContent(Ja ? $"{count} 個のオブジェクトに割り当てました（スロット 0）" : $"Assigned to {count} object(s) (slot 0)"));
            }) { text = Ja ? "選択物に割り当て" : "Assign to Selection", tooltip = Ja ? "選択中のオブジェクトの 1 番目のマテリアルスロットに割り当てます" : "" });
            bar.Add(new ToolbarSpacer { flex = true });
            var settingsBtn = new ToolbarToggle { text = Ja ? "設定" : "Settings" };
            settingsBtn.RegisterValueChangedCallback(e => settingsPanel.style.display = e.newValue ? DisplayStyle.Flex : DisplayStyle.None);
            bar.Add(settingsBtn);
            var langBtn = new ToolbarToggle { text = "日本語", value = BNLang.Ja };
            langBtn.RegisterValueChangedCallback(e =>
            {
                BNLang.Ja = e.newValue;
                EditorPrefs.SetBool("NoodleShader.NodeEditor.Ja", e.newValue);
                BuildUI();
                if (graph != null) SetGraph(graph);
            });
            bar.Add(langBtn);
            root.Add(bar);

            var body = new VisualElement { name = "bn-body" };
            body.style.flexGrow = 1;
            body.style.flexDirection = FlexDirection.Row;
            root.Add(body);

            view = new BNGraphView(this);
            view.style.flexGrow = 1;
            body.Add(view);

            settingsPanel = new ScrollView { name = "bn-settings" };
            settingsPanel.AddToClassList("bn-settings");
            settingsPanel.style.width = 290;
            settingsPanel.style.display = DisplayStyle.None;
            settingsPanel.Add(new IMGUIContainer(DrawSettings));
            body.Add(settingsPanel);

            statusLabel = new Label { name = "bn-status" };
            statusLabel.AddToClassList("bn-status");
            root.Add(statusLabel);
        }

        void RefreshSettings()
        {
            if (autoToggle != null && graph != null) autoToggle.SetValueWithoutNotify(graph.autoCompile);
        }

        void DrawSettings()
        {
            if (graph == null) { EditorGUILayout.HelpBox(Ja ? "グラフがありません" : "No graph", MessageType.Info); return; }
            BNHalfWidth.ConvertCurrentEvent();   // 設定パネルは数値欄だけなので全角を半角にする
            var s = graph.settings;
            EditorGUIUtility.labelWidth = 130;
            EditorGUILayout.LabelField(Ja ? "マテリアル設定（Blender の設定に相当）" : "Material Settings", EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            var rm = (BNRenderMethod)EditorGUILayout.Popup(Ja ? "レンダーメソッド" : "Render Method", (int)s.renderMethod,
                Ja ? new[] { "不透明 (Opaque)", "アルファクリップ", "ディザー (Dithered)", "ブレンド (Blended)" } : new[] { "Opaque", "Alpha Clip", "Dithered", "Blended" });
            float clip = s.alphaClip;
            if (rm == BNRenderMethod.AlphaClip) clip = EditorGUILayout.Slider(Ja ? "クリップのしきい値" : "Clip Threshold", s.alphaClip, 0f, 1f);
            bool back = EditorGUILayout.Toggle(Ja ? "裏面を非表示" : "Backface Culling", s.cull == UnityEngine.Rendering.CullMode.Back);
            bool zw = s.zWriteWhenBlended;
            if (rm == BNRenderMethod.Blended) zw = EditorGUILayout.Toggle(Ja ? "深度を書き込む" : "Depth Write", s.zWriteWhenBlended);
            bool dis = s.discardInvisible;
            if (rm == BNRenderMethod.Blended) dis = EditorGUILayout.Toggle(Ja ? "透明部分を破棄" : "Discard Invisible", s.discardInvisible);
            int qo = EditorGUILayout.IntField(Ja ? "描画順のオフセット" : "Queue Offset", s.queueOffset);
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Unity / VRChat", EditorStyles.boldLabel);
            bool add = EditorGUILayout.Toggle(Ja ? "追加ライト（ポイント等）" : "Additional Lights", s.additionalLights);
            bool ol = EditorGUILayout.Toggle(Ja ? "アウトラインを使う" : "Outline", s.outlineEnabled);
            bool olns = s.outlineNoShadows;
            if (ol) olns = EditorGUILayout.Toggle(new GUIContent(Ja ? "アウトラインは影を受けない" : "Outline Ignores Shadows",
                Ja ? "軽量化: アウトラインのパスで影の取得と頂点ライト（重要度の低いポイントライト）を省きます。影の中でもアウトラインが暗くならなくなります"
                   : "Faster: skips shadows and vertex lights in the outline pass. Outlines no longer darken in shadow"), s.outlineNoShadows);
            bool inl = EditorGUILayout.Toggle(new GUIContent(Ja ? "値を定数として埋め込む" : "Inline Constants",
                Ja ? "オン: 少し速いが、値を変えるたびに再コンパイル / オフ: 値はマテリアルのプロパティ（即時反映・アニメーション可）" : ""), s.inlineConstants);
            bool cast = EditorGUILayout.Toggle(Ja ? "影を落とす" : "Cast Shadows", s.castShadows);
            bool recv = EditorGUILayout.Toggle(Ja ? "影を受ける" : "Receive Shadows", s.receiveShadows);
            EditorGUILayout.Space();
            EditorGUILayout.LabelField(Ja ? "ワールド（ライトマップ・バッチング）" : "World (Lightmaps / Batching)", EditorStyles.boldLabel);
            bool lms = EditorGUILayout.Toggle(new GUIContent(Ja ? "ライトマップ対応" : "Lightmap Support",
                Ja ? "ワールド用: ライトマップ・指向性ライトマップ・シャドウマスク・Meta パス（ライトマッパーに色と放射を渡す）を出力します。アバター用はオフのまま" : "For worlds: lightmaps, directional lightmaps, shadowmask and Meta pass"), s.lightmapSupport);
            var batch = (BNBatching)EditorGUILayout.Popup(new GUIContent(Ja ? "バッチングの無効化" : "Disable Batching",
                Ja ? "静的バッチングされるとオブジェクト座標・生成座標・オブジェクト情報がずれます。自動: それらを使っているときだけ無効にします" : "Static batching breaks object space. Auto: disable only when object space is used"),
                (int)s.disableBatching, Ja ? new[] { "自動", "オフ", "オン (True)", "LOD のフェード中だけ (LODFading)" } : new[] { "Auto", "Off", "True", "LODFading" });
            bool lodf = EditorGUILayout.Toggle(Ja ? "LOD のクロスフェード" : "LOD Cross Fade", s.lodCrossFade);
            string fb = EditorGUILayout.DelayedTextField(new GUIContent(Ja ? "Fallback シェーダー" : "Fallback Shader",
                Ja ? "空欄ならなし。例: Legacy Shaders/Diffuse" : "Empty = none"), s.fallback ?? "");
            bool skipOpt = EditorGUILayout.Toggle(new GUIContent(Ja ? "最適化を切る（テスト用）" : "Skip Optimizations (Testing)",
                Ja ? "シェーダーコンパイラーの最適化を切ります。巨大なグラフのコンパイルがずっと速くなる代わりに、実行時は重くなります。アップロード前にオフにしてください"
                   : "Skips shader compiler optimizations: much faster compiles for huge graphs, slower at runtime. Turn off before uploading"), s.skipOptimizations);
            bool unroll = EditorGUILayout.Toggle(new GUIContent(Ja ? "ループを展開する" : "Unroll Loops",
                Ja ? "ノイズのオクターブ・Voronoi のループを展開します。実行時は少し速くなりますが、ノイズ・Voronoi を多く使うグラフはコンパイル（初回のアップロード）が非常に遅くなります"
                   : "Unrolls noise octave / Voronoi loops: slightly faster at runtime, but graphs with many procedural nodes compile very slowly"), s.unrollLoops);
            EditorGUILayout.Space();
            EditorGUILayout.LabelField(Ja ? "ステンシル・深度" : "Stencil / Depth", EditorStyles.boldLabel);
            int sref = EditorGUILayout.IntSlider(Ja ? "ステンシル値" : "Stencil Ref", s.stencilRef, 0, 255);
            var scomp = (UnityEngine.Rendering.CompareFunction)EditorGUILayout.EnumPopup(Ja ? "ステンシル比較" : "Stencil Comp", s.stencilComp);
            var spass = (UnityEngine.Rendering.StencilOp)EditorGUILayout.EnumPopup(Ja ? "ステンシル合格時" : "Stencil Pass", s.stencilPass);
            var zt = (UnityEngine.Rendering.CompareFunction)EditorGUILayout.EnumPopup(Ja ? "深度テスト" : "ZTest", s.zTest);
            string[] fbs = { "Auto", "Toon", "ToonCutout", "ToonTransparent", "Unlit", "UnlitCutout", "UnlitTransparent", "VertexLit", "toonstandard", "Hidden" };
            int fi = Mathf.Max(0, Array.IndexOf(fbs, s.vrcFallback));
            fi = EditorGUILayout.Popup(Ja ? "VRChat フォールバック" : "VRChat Fallback", fi, fbs);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(graph, "Noodle Shader: Settings");
                s.renderMethod = rm; s.alphaClip = clip;
                s.cull = back ? UnityEngine.Rendering.CullMode.Back : UnityEngine.Rendering.CullMode.Off;
                s.zWriteWhenBlended = zw; s.discardInvisible = dis; s.queueOffset = qo; s.additionalLights = add; s.outlineEnabled = ol; s.outlineNoShadows = olns;
                s.inlineConstants = inl; s.vrcFallback = fbs[fi];
                s.castShadows = cast; s.receiveShadows = recv; s.lightmapSupport = lms; s.disableBatching = batch; s.lodCrossFade = lodf; s.fallback = fb; s.skipOptimizations = skipOpt; s.unrollLoops = unroll;
                s.stencilRef = sref; s.stencilComp = scomp; s.stencilPass = spass; s.zTest = zt;
                StructureChanged();
            }
            if (s.vrcFallback == "Auto")
                EditorGUILayout.LabelField(" ", "→ " + BNShaderGen.FallbackTag(s), EditorStyles.miniLabel);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField(Ja ? "生成 (Generated) 座標" : "Generated Coordinates", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(Ja ? "Blender の「生成」座標はメッシュの大きさで 0〜1 に正規化されます。シーンでメッシュを選んでボタンを押すと、その範囲をマテリアルに設定します。"
                                        : "Select a mesh in the scene and press the button to set the bounds used for Generated coordinates.", MessageType.None);
            using (new EditorGUI.DisabledScope(graph.material == null))
            {
                if (GUILayout.Button(Ja ? "選択中のメッシュから範囲を設定" : "Set Bounds From Selected Mesh")) SetBoundsFromSelection();
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField(Ja ? "VRChat へのアップロード" : "VRChat Upload", EditorStyles.boldLabel);
            if (s.lockConstants)
            {
                EditorGUILayout.HelpBox(Ja ? "定数ロック中: 未接続のソケットの値と、環境光・追加ライトの合成などの設定が定数になっています（アニメーションでは変えられません。値を変えると再コンパイルします）"
                                           : "Constants locked: unconnected socket values and settings such as Environment / Additional Lights are constants (cannot be animated; changing a value recompiles)", MessageType.Info);
                if (GUILayout.Button(Ja ? "定数ロックを解除" : "Unlock Constants")) SetConstantLock(false);
            }
            else if (GUILayout.Button(new GUIContent(Ja ? "VRChat 用に書き出し（定数ロック）" : "Export for VRChat (Lock Constants)",
                Ja ? "アップロード用です。未接続のソケットの値（「値を定数として埋め込む」と同じ）と、マテリアルの 環境光・追加ライトの合成・反射の上限・鏡面オクルージョン などの分岐を決める設定を、今の値のまま定数にして書き出します。使わない計算がコンパイル時に消えて軽くなります。ロックした値はアニメーションで動かせなくなります（マテリアルのプロパティにした値とテクスチャは対象外で、今まで通り変えられます）"
                   : "For upload. Writes unconnected socket values (same as Inline Constants) and branch-deciding material settings (Environment, Additional Lights, reflection limit, specular occlusion) as constants with their current values. Locked values cannot be animated (exposed values and textures are not locked)")))
                SetConstantLock(true);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField(Ja ? "書き出し先" : "Output", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.ObjectField("Shader", graph.shader, typeof(Shader), false);
                EditorGUILayout.ObjectField("Material", graph.material, typeof(Material), false);
            }
            if (GUILayout.Button(Ja ? "生成されたシェーダーコードを開く" : "Open Generated Shader") && graph.shader != null)
                AssetDatabase.OpenAsset(graph.shader);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField(Ja ? "操作（Blender と同じ）" : "Controls", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(Ja
                ? "Shift+A: ノード追加 / X, Delete: 削除 / Shift+D: 複製\nA: すべて選択 / Alt+A: 選択解除 / H: 折りたたみ\nHome: 全体表示 / F: 選択を表示 / F2: 名前変更\nCtrl+右ドラッグ: 接続を切る / 中ボタン: 視点移動\nソケットから空いている所へドラッグ: ノードを検索して接続"
                : "Shift+A add / X delete / Shift+D duplicate\nA select all / Alt+A deselect / H collapse\nHome frame all / F frame selected / F2 rename\nCtrl+RMB drag: cut links / MMB: pan\nDrag socket to empty space: search & connect",
                EditorStyles.wordWrappedMiniLabel);
            EditorGUIUtility.labelWidth = 0;
        }

        /// 定数ロック書き出しの切り替え（自動コンパイルがオフでも、GUI の外ですぐに書き出す）
        void SetConstantLock(bool on)
        {
            Undo.RecordObject(graph, "Noodle Shader: Lock Constants");
            graph.settings.lockConstants = on;
            EditorUtility.SetDirty(graph);
            compileAt = EditorApplication.timeSinceStartup;
        }

        void SetBoundsFromSelection()
        {
            var go = Selection.activeGameObject;
            Mesh mesh = null;
            if (go != null)
            {
                var smr = go.GetComponent<SkinnedMeshRenderer>();
                if (smr != null) mesh = smr.sharedMesh;
                var mf = go.GetComponent<MeshFilter>();
                if (mesh == null && mf != null) mesh = mf.sharedMesh;
            }
            if (mesh == null) { ShowNotification(new GUIContent(Ja ? "メッシュを選択してください" : "Select a mesh")); return; }
            var b = mesh.bounds;
            // Unity のオブジェクト座標 → Blender 座標 (x, y, z) = (-x, -z, y)
            var mn = new Vector4(-b.max.x, -b.max.z, b.min.y, 0);
            var mx = new Vector4(-b.min.x, -b.min.z, b.max.y, 0);
            Undo.RecordObject(graph.material, "Noodle Shader: Bounds");
            graph.material.SetVector("_BN_BoundsMin", mn);
            graph.material.SetVector("_BN_BoundsMax", mx);
            ShowNotification(new GUIContent(mesh.name));
        }

        // ---- 変更通知 -----------------------------------------------------------------
        public void MarkDirtyOnly()
        {
            if (graph != null) EditorUtility.SetDirty(graph);
        }

        /// 接続や列挙の変更（再コンパイルが必要）
        public void StructureChanged()
        {
            if (graph == null) return;
            EditorUtility.SetDirty(graph);
            if (graph.autoCompile) compileAt = EditorApplication.timeSinceStartup + 0.35;
            else UpdateStatus(Ja ? "変更あり（コンパイルしてください）" : "Modified (compile to apply)");
        }

        /// 値だけの変更（マテリアルのプロパティへ直接書く）
        public void ValueChanged(BNNodeData n)
        {
            if (graph == null) return;
            EditorUtility.SetDirty(graph);
            bool applied = BNBuild.TryApplyValue(graph, n);
            // マテリアルへ直接書いた値は、コンパイルが要るときも含めて SceneView を描き直す（自動コンパイルが切れていても見た目に出る）
            SceneView.RepaintAll();
            if (!applied) StructureChanged();
        }

        public void TextureChanged(BNNodeData n)
        {
            if (graph == null) return;
            EditorUtility.SetDirty(graph);
            StructureChanged();   // 色空間・ノーマルマップの判定が変わるので作り直す
        }

        void Update()
        {
            if (graph == null) return;
            double now = EditorApplication.timeSinceStartup;
            if (compileAt >= 0 && now >= compileAt && GUIUtility.hotControl == 0) DoCompile();
            // シェーダーのエラーは描画時に遅れて出るので、しばらく確認する
            if (pollUntil > 0 && now >= nextPoll)
            {
                nextPoll = now + 0.5;
                if (BNBuild.lastStatus.TryGetValue(graph, out var st))
                {
                    int n = st.errors.Count;
                    BNBuild.CollectShaderMessages(graph, st);
                    if (st.errors.Count != n) UpdateStatus();
                }
                if (now > pollUntil) pollUntil = -1;
            }
        }

        void DoCompile()
        {
            compileAt = -1;
            if (graph == null) return;
            BNBuild.Compile(graph);
            pollUntil = EditorApplication.timeSinceStartup + 6;
            UpdateStatus();
            view?.RefreshFrames();
            if (graph.material != null) SceneView.RepaintAll();
        }

        void UpdateStatus(string msg = null)
        {
            if (statusLabel == null) return;
            if (msg != null) { statusLabel.text = msg; statusLabel.EnableInClassList("bn-error", false); return; }
            if (graph == null) { statusLabel.text = Ja ? "グラフを選ぶか、Project で 作成 > Noodle Shader > ノードマテリアル を実行してください" : "Select a graph"; return; }
            if (!BNBuild.lastStatus.TryGetValue(graph, out var st)) { statusLabel.text = ""; return; }
            if (st.errors.Count > 0)
            {
                statusLabel.text = (Ja ? "エラー: " : "Error: ") + string.Join(" / ", st.errors.Take(3));
                statusLabel.EnableInClassList("bn-error", true);
            }
            else
            {
                statusLabel.text = (Ja ? "コンパイル完了 " : "Compiled ") + st.time.ToString("HH:mm:ss")
                                   + (st.warnings.Count > 0 ? "  ⚠ " + string.Join(" / ", st.warnings.Take(3)) : "");
                statusLabel.EnableInClassList("bn-error", false);
            }
        }
    }

    public static class BNMenu
    {
        [MenuItem("Assets/Create/Noodle Shader/ノードマテリアル (Node Material)", priority = 80)]
        static void CreateGraph()
        {
            var folder = "Assets";
            var obj = Selection.activeObject;
            if (obj != null)
            {
                var p = AssetDatabase.GetAssetPath(obj);
                if (!string.IsNullOrEmpty(p)) folder = AssetDatabase.IsValidFolder(p) ? p : System.IO.Path.GetDirectoryName(p).Replace('\\', '/');
            }
            var path = AssetDatabase.GenerateUniqueAssetPath(folder + "/NodeMaterial.asset");
            var g = BNBuild.CreateDefaultGraph();
            AssetDatabase.CreateAsset(g, path);
            AssetDatabase.SaveAssets();
            BNBuild.Compile(g);
            AssetDatabase.SaveAssets();
            Selection.activeObject = g;
            BNGraphWindow.Open(g);
        }
    }

    /// 生成されたマテリアルのインスペクター
    public class BNMaterialGUI : ShaderGUI
    {
        public override void OnGUI(MaterialEditor materialEditor, MaterialProperty[] properties)
        {
            var mat = materialEditor.target as Material;
            bool ja = EditorPrefs.GetBool("NoodleShader.NodeEditor.Ja", true);
            if (GUILayout.Button(ja ? "ノードエディタで開く" : "Open Node Editor", GUILayout.Height(24)))
            {
                var g = FindGraph(mat);
                if (g != null) BNGraphWindow.Open(g);
                else EditorUtility.DisplayDialog("Noodle Shader", ja ? "このマテリアルのグラフが見つかりません" : "Graph not found", "OK");
            }
            EditorGUILayout.Space();
            base.OnGUI(materialEditor, properties);
        }

        public static BNGraph FindGraph(Material m)
        {
            if (m == null) return null;
            // マテリアルが一致するものを優先し、なければシェーダーの持ち主（複製したマテリアルなど）
            var graphs = BNRebuild.FindAllGraphs();
            return graphs.FirstOrDefault(g => g.material == m)
                   ?? (m.shader != null && graphs.Any(g => g.shader == m.shader) ? BNBuild.ShaderOwner(m.shader, null, graphs) : null);
        }
    }
}
