// Noodle Shader — グラフビュー（接続・追加・削除・複製・ショートカット）
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Experimental.GraphView;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace NoodleShader.NodeEditor
{
    public class BNGraphView : GraphView
    {
        public readonly BNGraphWindow window;
        public BNGraph graph;
        public readonly Dictionary<string, BNNodeView> views = new Dictionary<string, BNNodeView>();
        public readonly Dictionary<string, BNFrameView> frameViews = new Dictionary<string, BNFrameView>();
        public readonly BNEdgeListener edgeListener;
        readonly BNSearchProvider search;
        Vector2 lastMouse;
        bool loading;
        int suppress;

        /// 読み込み中・プログラムからのフレーム操作中（フレームの中身の変更通知を無視する）
        public bool Suppressed => loading || suppress > 0;

        bool Ja => BNLang.Ja;

        public BNGraphView(BNGraphWindow w)
        {
            window = w;
            edgeListener = new BNEdgeListener(this);
            search = ScriptableObject.CreateInstance<BNSearchProvider>();
            search.hideFlags = HideFlags.HideAndDontSave;
            search.gv = this;

            name = "bn-graph";
            AddToClassList("bn-graph");
            SetupZoom(0.05f, 4f);
            this.AddManipulator(new ContentDragger());
            this.AddManipulator(new SelectionDragger());
            this.AddManipulator(new RectangleSelector());
            this.AddManipulator(new ClickSelector());
            this.AddManipulator(new BNLinkCutter(this));

            var grid = new GridBackground();
            Insert(0, grid);
            grid.StretchToParentSize();

            var ss = BNGraphWindow.LoadStyle();
            if (ss != null) styleSheets.Add(ss);

            nodeCreationRequest = ctx => OpenSearch(ctx.screenMousePosition, null);
            graphViewChanged = OnGraphViewChanged;
            serializeGraphElements = Serialize;
            canPasteSerializedData = CanPaste;
            unserializeAndPaste = Paste;
            viewTransformChanged = gv =>
            {
                if (graph == null || loading) return;
                graph.viewPosition = contentViewContainer.transform.position;
                graph.viewScale = contentViewContainer.transform.scale;
            };
            RegisterCallback<KeyDownEvent>(OnKeyDown, TrickleDown.TrickleDown);
            RegisterCallback<MouseMoveEvent>(e => lastMouse = e.mousePosition, TrickleDown.TrickleDown);
            RegisterCallback<MouseDownEvent>(e => lastMouse = e.mousePosition, TrickleDown.TrickleDown);
            RegisterCallback<DragUpdatedEvent>(OnDragUpdated);
            RegisterCallback<DragPerformEvent>(OnDragPerform);
        }

        public void Record(string what)
        {
            if (graph != null) Undo.RecordObject(graph, "Noodle Shader: " + what);
        }

        // ---- 読み込み ---------------------------------------------------------------
        public void Load(BNGraph g)
        {
            loading = true;
            graph = g;
            DeleteElements(graphElements.ToList());
            views.Clear();
            frameViews.Clear();
            if (g != null)
            {
                if (g.frames == null) g.frames = new List<BNFrameData>();
                foreach (var n in g.nodes) AddNodeView(n);
                foreach (var l in g.links) AddEdgeView(l);
                foreach (var f in g.frames) AddFrameView(f);
                foreach (var v in views.Values) v.RefreshLinkState();
                RefreshActiveOutputs();
                UpdateViewTransform(g.viewPosition, g.viewScale == Vector3.zero ? Vector3.one : g.viewScale);
            }
            loading = false;
        }

        public BNNodeView AddNodeView(BNNodeData n)
        {
            var v = new BNNodeView(n, this);
            AddElement(v);
            views[n.id] = v;
            if (n.collapsed) v.expanded = false;
            return v;
        }

        public BNFrameView AddFrameView(BNFrameData f)
        {
            var fv = new BNFrameView(f, this);
            AddElement(fv);
            frameViews[f.id] = fv;
            // 消えたノード・重複・ほかのフレームに入っているノードは外す（ノードが入れるフレームは 1 つだけ）
            var claimed = new HashSet<string>(graph.frames.Where(x => x != f && frameViews.ContainsKey(x.id)).SelectMany(x => x.nodes));
            f.nodes = f.nodes.Where(id => views.ContainsKey(id) && !claimed.Contains(id)).Distinct().ToList();
            suppress++;
            try
            {
                if (f.nodes.Count == 0) fv.SetPosition(f.rect.width > 0f ? f.rect : new Rect(f.rect.position, new Vector2(300f, 200f)));
                else fv.AddElements(f.nodes.Select(id => (GraphElement)views[id]).ToList());
            }
            finally { suppress--; }
            return fv;
        }

        public Edge AddEdgeView(BNLinkData l)
        {
            if (!views.TryGetValue(l.fromNode, out var a) || !views.TryGetValue(l.toNode, out var b)) return null;
            if (!a.outPorts.TryGetValue(l.fromSocket, out var po) || !b.inPorts.TryGetValue(l.toSocket, out var pi)) return null;
            var e = po.ConnectTo(pi);
            e.userData = l;
            AddElement(e);
            return e;
        }

        /// ノードを作り直した後に、そのノードの接続線を張り直す
        public void RefreshEdgesOf(BNNodeView v)
        {
            if (graph == null) return;
            var old = edges.ToList().Where(e => e.userData is BNLinkData l && (l.fromNode == v.data.id || l.toNode == v.data.id)).ToList();
            foreach (var e in old)
            {
                e.input?.Disconnect(e);
                e.output?.Disconnect(e);
                RemoveElement(e);
            }
            foreach (var l in graph.links.Where(l => l.fromNode == v.data.id || l.toNode == v.data.id)) AddEdgeView(l);
            foreach (var x in views.Values) x.RefreshLinkState();
            // リルートは型が変わるので下流も作り直す
            foreach (var l in graph.links.Where(l => l.fromNode == v.data.id).ToList())
                if (views.TryGetValue(l.toNode, out var down) && down.def?.special == "reroute" && down != v)
                {
                    down.Build();
                    RefreshEdgesOf(down);
                }
        }

        public void RefreshActiveOutputs()
        {
            foreach (var v in views.Values) v.RefreshActiveMarker();
        }

        public bool IsInputLinked(string nodeId, string socket)
        {
            if (graph == null) return false;
            foreach (var l in graph.links)
                if (l.toNode == nodeId && l.toSocket == socket && graph.Find(l.fromNode) != null) return true;
            return false;
        }

        public BNType OutputTypeOf(BNNodeData n, string socket)
        {
            var ctx = new BNCompileContext(graph, new BNCompileResult());
            return ctx.OutputType(n, socket, 0);
        }

        public string UniquePropertyName(string prefix)
        {
            var used = new HashSet<string>(graph.nodes.Select(n => n.propertyName));
            for (int i = 1; ; i++)
            {
                var s = prefix + i;
                if (!used.Contains(s)) return s;
            }
        }

        // ---- 接続の可否 -------------------------------------------------------------
        public static bool Compatible(BNPort output, BNPort input)
        {
            if (output == null || input == null) return false;
            if (output.owner == input.owner) return false;
            if (output.bnType == BNType.Shader && input.bnType != BNType.Shader && input.owner.def?.special != "reroute") return false;
            return true;
        }

        public override List<Port> GetCompatiblePorts(Port startPort, NodeAdapter nodeAdapter)
        {
            var sp = startPort as BNPort;
            var list = new List<Port>();
            foreach (var p in ports.ToList())
            {
                var bp = p as BNPort;
                if (bp == null || bp.direction == startPort.direction) continue;
                bool ok = startPort.direction == Direction.Output ? Compatible(sp, bp) : Compatible(bp, sp);
                if (ok) list.Add(p);
            }
            return list;
        }

        // ---- 変更の反映 -------------------------------------------------------------
        GraphViewChange OnGraphViewChanged(GraphViewChange c)
        {
            if (graph == null || loading) return c;
            bool structural = false;
            var touched = new HashSet<BNNodeView>();

            if (c.elementsToRemove != null && c.elementsToRemove.Count > 0)
            {
                Record("Delete");
                foreach (var el in c.elementsToRemove)
                {
                    if (el is Edge e && e.userData is BNLinkData l)
                    {
                        graph.links.Remove(l);
                        if (views.TryGetValue(l.toNode, out var tv)) touched.Add(tv);
                        if (views.TryGetValue(l.fromNode, out var fv)) touched.Add(fv);
                        structural = true;
                    }
                    else if (el is BNFrameView fv)
                    {
                        // フレームだけ消す（中のノードは残す。焼き込んだテクスチャのファイルも残す）
                        graph.frames.Remove(fv.data);
                        frameViews.Remove(fv.data.id);
                        fv.RemoveElementsWithoutNotification(fv.containedElements.ToList());
                        if (fv.data.bake) structural = true;
                        else window.MarkDirtyOnly();
                    }
                    else if (el is BNNodeView v)
                    {
                        var id = v.data.id;
                        foreach (var f in graph.frames) f.nodes.Remove(id);
                        foreach (var l2 in graph.links.Where(x => x.fromNode == id || x.toNode == id))
                        {
                            if (views.TryGetValue(l2.toNode, out var tv2) && tv2 != v) touched.Add(tv2);
                        }
                        graph.nodes.Remove(v.data);
                        graph.links.RemoveAll(x => x.fromNode == id || x.toNode == id);
                        views.Remove(id);
                        touched.Remove(v);
                        structural = true;
                        // つながっていた線も消す
                        var dangling = edges.ToList().Where(x => x.userData is BNLinkData ld && (ld.fromNode == id || ld.toNode == id)
                                                                 && !c.elementsToRemove.Contains(x)).ToList();
                        schedule.Execute(() =>
                        {
                            foreach (var de in dangling)
                            {
                                de.input?.Disconnect(de);
                                de.output?.Disconnect(de);
                                RemoveElement(de);
                            }
                        });
                    }
                }
            }

            if (c.edgesToCreate != null && c.edgesToCreate.Count > 0)
            {
                Record("Link");
                foreach (var e in c.edgesToCreate)
                {
                    var po = e.output as BNPort;
                    var pi = e.input as BNPort;
                    if (po == null || pi == null) continue;
                    graph.links.RemoveAll(x => x.toNode == pi.owner.data.id && x.toSocket == pi.socketId);
                    var l = new BNLinkData { fromNode = po.owner.data.id, fromSocket = po.socketId, toNode = pi.owner.data.id, toSocket = pi.socketId };
                    graph.links.Add(l);
                    e.userData = l;
                    touched.Add(pi.owner);
                    touched.Add(po.owner);
                    structural = true;
                }
            }

            if (c.movedElements != null && c.movedElements.Count > 0)
            {
                Record("Move");
                foreach (var el in c.movedElements)
                {
                    if (el is BNNodeView v) v.data.position = v.GetPosition().position;
                    else if (el is BNFrameView fv)
                    {
                        // フレームごと動かしたときは中のノードも動く
                        foreach (var nv in fv.containedElements.OfType<BNNodeView>()) nv.data.position = nv.GetPosition().position;
                    }
                }
                schedule.Execute(StoreFrameRects);
                window.MarkDirtyOnly();
            }

            if (structural)
            {
                schedule.Execute(() =>
                {
                    foreach (var v in touched)
                    {
                        v.RefreshLinkState();
                        if (v.def?.special == "reroute") { v.Build(); RefreshEdgesOf(v); }
                    }
                });
                window.StructureChanged();
            }
            return c;
        }

        // ---- 追加 ------------------------------------------------------------------
        public void OpenSearch(Vector2 screenPos, BNPort fromPort)
        {
            search.fromPort = fromPort;
            SearchWindow.Open(new SearchWindowContext(screenPos, 0, 0), search);
        }

        public Vector2 ScreenToGraph(Vector2 screen)
        {
            var local = screen - window.position.position;
            var world = window.rootVisualElement.LocalToWorld(local);
            return contentViewContainer.WorldToLocal(world);
        }

        public Vector2 MouseScreen() => window.position.position + lastMouse - window.rootVisualElement.LocalToWorld(Vector2.zero);

        public static BNNodeData NewNodeData(BNGraph g, BNNodeDef def, Vector2 pos)
        {
            var n = new BNNodeData { id = g.NewId(), type = def.type, position = pos };
            if (def.special == "ramp") BNEmitters.EnsureRamp(n);
            if (def.special == "curve") BNCurves.Ensure(n);
            if (def.type == "ShaderNodeOutputMaterial" && BNShaderGen.ActiveOutput(g) == null) n.SetProp("is_active_output", "1");
            return n;
        }

        public void CreateNode(BNNodeDef def, string socketId, BNPort fromPort, Vector2 screenPos)
        {
            if (graph == null) return;
            Record("Add Node");
            var pos = ScreenToGraph(screenPos);
            if (fromPort != null && fromPort.direction == Direction.Input) pos.x -= def.width;
            var n = NewNodeData(graph, def, pos);
            graph.nodes.Add(n);
            var v = AddNodeView(n);
            if (fromPort != null && socketId != null)
            {
                BNLinkData l;
                if (fromPort.direction == Direction.Output)
                    l = new BNLinkData { fromNode = fromPort.owner.data.id, fromSocket = fromPort.socketId, toNode = n.id, toSocket = socketId };
                else
                    l = new BNLinkData { fromNode = n.id, fromSocket = socketId, toNode = fromPort.owner.data.id, toSocket = fromPort.socketId };
                graph.links.RemoveAll(x => x.toNode == l.toNode && x.toSocket == l.toSocket);
                graph.links.Add(l);
                if (fromPort.direction == Direction.Input) RefreshEdgesOf(fromPort.owner);
                v.Build();
                RefreshEdgesOf(v);
            }
            ClearSelection();
            AddToSelection(v);
            window.StructureChanged();
        }

        // ---- フレーム ----------------------------------------------------------------
        /// 選んだノードを新しいフレームで囲む（何も選んでいなければ、空のフレームをマウスの位置に置く）
        public void CreateFrame(bool bake, Vector2 screenPos)
        {
            if (graph == null) return;
            var sel = selection.OfType<BNNodeView>().ToList();
            Record(bake ? "Add Bake Frame" : "Add Frame");
            var f = new BNFrameData { id = graph.NewFrameId(), bake = bake };
            if (sel.Count == 0) f.rect = new Rect(ScreenToGraph(screenPos), new Vector2(300f, 200f));
            suppress++;
            try
            {
                foreach (var v in sel)
                {
                    foreach (var other in frameViews.Values.Where(x => x.ContainsElement(v)).ToList()) other.RemoveElement(v);
                    foreach (var of in graph.frames) of.nodes.Remove(v.data.id);
                    f.nodes.Add(v.data.id);
                }
            }
            finally { suppress--; }
            graph.frames.Add(f);
            var fv = AddFrameView(f);
            schedule.Execute(StoreFrameRects);
            ClearSelection();
            AddToSelection(fv);
            if (bake) window.StructureChanged();
            else window.MarkDirtyOnly();
        }

        /// 選んだノードをフレームから出す（Blender の Alt+P）
        public void RemoveSelectionFromFrames()
        {
            if (graph == null) return;
            var sel = selection.OfType<BNNodeView>().ToList();
            var hit = sel.Where(v => graph.FrameOf(v.data.id) != null).ToList();
            if (hit.Count == 0) return;
            Record("Remove From Frame");
            bool bakeChanged = false;
            suppress++;
            try
            {
                foreach (var v in hit)
                {
                    foreach (var fv in frameViews.Values.Where(x => x.ContainsElement(v)).ToList()) fv.RemoveElement(v);
                    foreach (var f in graph.frames)
                        if (f.nodes.Remove(v.data.id) && f.bake) bakeChanged = true;
                }
            }
            finally { suppress--; }
            schedule.Execute(StoreFrameRects);
            if (bakeChanged) window.StructureChanged();
            else window.MarkDirtyOnly();
        }

        /// ドラッグでノードがフレームに出入りした
        public void FrameMembershipChanged(BNFrameData f)
        {
            schedule.Execute(StoreFrameRects);
            if (f.bake || graph.frames.Any(x => x.bake)) window.StructureChanged();
            else window.MarkDirtyOnly();
        }

        /// フレームの位置と大きさを保存する（中が空になったときの置き場所）
        void StoreFrameRects()
        {
            if (graph == null) return;
            foreach (var fv in frameViews.Values)
            {
                var r = fv.GetPosition();
                if (!float.IsNaN(r.width) && r.width > 0f) fv.data.rect = r;
            }
        }

        public void RefreshFrames()
        {
            foreach (var fv in frameViews.Values) fv.RefreshStatus();
        }

        public void BakeFrame(BNFrameView fv)
        {
            if (graph == null) return;
            var log = new List<string>();
            bool ok = BNFrameBake.Bake(graph, fv.data, log);
            fv.RefreshStatus();
            if (!ok)
            {
                EditorUtility.DisplayDialog("Noodle Shader", (Ja ? "焼き込めませんでした:\n" : "Bake failed:\n") + string.Join("\n", log.Take(12)), "OK");
                return;
            }
            window.StructureChanged();
            window.ShowNotification(new GUIContent(Ja ? "焼き込みました" : "Baked"));
            if (log.Count > 0) EditorUtility.DisplayDialog("Noodle Shader", string.Join("\n", log.Take(12)), "OK");
        }

        // ---- 画像のドラッグ＆ドロップ（画像テクスチャノードを追加）---------------------------
        static List<Texture2D> DraggedTextures() => DragAndDrop.objectReferences.OfType<Texture2D>().ToList();

        /// ノードの上（画像欄など）へのドロップはそちらに任せる
        static bool IsOnBackground(IEventHandler target)
        {
            for (var el = target as VisualElement; el != null; el = el.parent)
                if (el is GraphElement || el is ObjectField) return false;
            return true;
        }

        void OnDragUpdated(DragUpdatedEvent e)
        {
            if (graph == null || !IsOnBackground(e.target) || DraggedTextures().Count == 0) return;
            DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
            e.StopPropagation();
        }

        void OnDragPerform(DragPerformEvent e)
        {
            if (graph == null || !IsOnBackground(e.target)) return;
            var texs = DraggedTextures();
            var def = BNLibrary.Get("ShaderNodeTexImage");
            if (texs.Count == 0 || def == null) return;
            DragAndDrop.AcceptDrag();
            Record("Add Image");
            var pos = contentViewContainer.WorldToLocal(e.mousePosition);
            var added = new List<BNNodeView>();
            for (int i = 0; i < texs.Count; i++)
            {
                var n = NewNodeData(graph, def, pos + new Vector2(0f, 280f * i));
                n.texture = texs[i];
                // ノーマルマップ / 非カラーのテクスチャは色空間を合わせる
                var info = BNTexInfo.Of(n.texture);
                if (info.valid && (info.isNormalMap || !info.sRGB)) n.SetProp("colorspace", "Non-Color");
                graph.nodes.Add(n);
                added.Add(AddNodeView(n));
            }
            ClearSelection();
            foreach (var v in added) AddToSelection(v);
            window.StructureChanged();
            e.StopPropagation();
        }

        // ---- コピー / 貼り付け --------------------------------------------------------
        [Serializable]
        class Clip
        {
            public List<BNNodeData> nodes = new List<BNNodeData>();
            public List<BNLinkData> links = new List<BNLinkData>();
        }

        string Serialize(IEnumerable<GraphElement> elements)
        {
            var clip = new Clip();
            var ids = new HashSet<string>();
            foreach (var v in elements.OfType<BNNodeView>())
            {
                clip.nodes.Add(v.data.Clone());
                ids.Add(v.data.id);
            }
            foreach (var l in graph.links)
                if (ids.Contains(l.fromNode) && ids.Contains(l.toNode))
                    clip.links.Add(new BNLinkData { fromNode = l.fromNode, fromSocket = l.fromSocket, toNode = l.toNode, toSocket = l.toSocket });
            return "BNCLIP" + EditorJsonUtility.ToJson(clip);
        }

        bool CanPaste(string data) => data != null && data.StartsWith("BNCLIP");

        void Paste(string op, string data)
        {
            if (graph == null) return;
            var clip = new Clip();
            try { EditorJsonUtility.FromJsonOverwrite(data.Substring(6), clip); }
            catch { return; }
            if (clip.nodes.Count == 0) return;
            Record(op);
            var map = new Dictionary<string, string>();
            var min = new Vector2(clip.nodes.Min(n => n.position.x), clip.nodes.Min(n => n.position.y));
            var target = op == "Paste" ? ScreenToGraph(MouseScreen()) : min + new Vector2(30, 30);
            var added = new List<BNNodeView>();
            foreach (var n in clip.nodes)
            {
                var old = n.id;
                n.id = graph.NewId();
                map[old] = n.id;
                n.position = n.position - min + target;
                if (n.type == "ShaderNodeOutputMaterial") n.SetProp("is_active_output", "0");
                graph.nodes.Add(n);
            }
            foreach (var l in clip.links)
            {
                l.fromNode = map[l.fromNode];
                l.toNode = map[l.toNode];
                graph.links.Add(l);
            }
            foreach (var n in clip.nodes) added.Add(AddNodeView(n));
            foreach (var l in clip.links) AddEdgeView(l);
            foreach (var v in added) v.RefreshLinkState();
            ClearSelection();
            foreach (var v in added) AddToSelection(v);
            window.StructureChanged();
        }

        // ---- ショートカット（Blender 準拠）----------------------------------------------
        void OnKeyDown(KeyDownEvent e)
        {
            if (graph == null) return;
            // 入力欄の編集中は何もしない
            var t = e.target as VisualElement;
            if (t != null && !(t is GraphView) && !(t is GraphElement)) return;

            bool shift = e.shiftKey, ctrl = e.actionKey, alt = e.altKey;
            switch (e.keyCode)
            {
                case KeyCode.A when shift && !ctrl:
                    OpenSearch(MouseScreen(), null);
                    break;
                case KeyCode.A when alt:
                    ClearSelection();
                    break;
                case KeyCode.A when !shift && !ctrl:
                    ClearSelection();
                    foreach (var v in views.Values) AddToSelection(v);
                    break;
                case KeyCode.X when !ctrl:
                case KeyCode.Delete:
                    DeleteSelectionCallback(AskUser.DontAskUser);
                    break;
                case KeyCode.D when shift:
                    DuplicateSelectionCallback();
                    break;
                case KeyCode.H when !ctrl:
                    Record("Collapse");
                    foreach (var v in selection.OfType<BNNodeView>())
                    {
                        v.expanded = !v.expanded;
                        v.data.collapsed = !v.expanded;
                    }
                    window.MarkDirtyOnly();
                    break;
                case KeyCode.L when shift && !ctrl:
                    AutoArrange();
                    break;
                case KeyCode.J when ctrl && !shift:
                    CreateFrame(false, MouseScreen());
                    break;
                case KeyCode.P when alt:
                    RemoveSelectionFromFrames();
                    break;
                case KeyCode.Home:
                    FrameAll();
                    break;
                case KeyCode.KeypadPeriod:
                case KeyCode.F when !ctrl:
                    FrameSelection();
                    break;
                case KeyCode.F2:
                    var sel = selection.OfType<BNNodeView>().FirstOrDefault();
                    if (sel != null) RenameNode(sel);
                    break;
                default:
                    return;
            }
            e.StopImmediatePropagation();
        }

        public void RenameNode(BNNodeView v)
        {
            var tf = new TextField { value = string.IsNullOrEmpty(v.data.label) ? v.def.Label(Ja) : v.data.label };
            tf.style.position = Position.Absolute;
            tf.style.left = 0; tf.style.right = 0; tf.style.top = 0;
            v.titleContainer.Add(tf);
            tf.Focus();
            tf.SelectAll();
            bool done = false;
            Action commit = () =>
            {
                if (done) return;
                done = true;
                Record("Rename");
                var s = tf.value?.Trim() ?? "";
                v.data.label = s == v.def.Label(Ja) ? "" : s;
                v.title = string.IsNullOrEmpty(v.data.label) ? v.def.Label(Ja) : v.data.label;
                tf.RemoveFromHierarchy();
                if (v.data.exposed) window.StructureChanged(); else window.MarkDirtyOnly();
            };
            tf.RegisterCallback<FocusOutEvent>(_ => commit());
            tf.RegisterCallback<KeyDownEvent>(k =>
            {
                if (k.keyCode == KeyCode.Return || k.keyCode == KeyCode.KeypadEnter) commit();
                else if (k.keyCode == KeyCode.Escape) { done = true; tf.RemoveFromHierarchy(); }
                k.StopPropagation();
            });
        }

        // ---- 自動整列 -----------------------------------------------------------------
        const float ArrangeGapX = 60f, ArrangeGapY = 20f, ArrangeGapGroup = 80f;

        /// 出力側を右にして、つながりの深さで列に並べる（2 個以上選んでいれば選択中のノードだけ）
        public void AutoArrange()
        {
            if (graph == null) return;
            var sel = selection.OfType<BNNodeView>().ToList();
            var targets = sel.Count >= 2 ? sel : views.Values.ToList();
            if (targets.Count == 0) return;

            var byId = targets.ToDictionary(v => v.data.id);
            var down = targets.ToDictionary(v => v.data.id, v => new List<BNLinkData>());
            var parent = targets.ToDictionary(v => v.data.id, v => v.data.id);
            string Root(string id) { while (parent[id] != id) id = parent[id] = parent[parent[id]]; return id; }
            foreach (var l in graph.links)
            {
                if (l.fromNode == l.toNode || !byId.ContainsKey(l.fromNode) || !byId.ContainsKey(l.toNode)) continue;
                down[l.fromNode].Add(l);
                parent[Root(l.fromNode)] = Root(l.toNode);
            }

            // 列 = 出力側から何段目か（いちばん長い経路）
            var col = new Dictionary<string, int>();
            var visiting = new HashSet<string>();
            int Col(string id)
            {
                if (col.TryGetValue(id, out var c)) return c;
                if (!visiting.Add(id)) return 0;   // 循環
                c = 0;
                foreach (var l in down[id]) c = Math.Max(c, Col(l.toNode) + 1);
                visiting.Remove(id);
                col[id] = c;
                return c;
            }

            var old = new Rect(targets[0].GetPosition().position, Vector2.zero);
            foreach (var v in targets)
            {
                var p = v.GetPosition().position;
                old.xMin = Mathf.Min(old.xMin, p.x); old.yMin = Mathf.Min(old.yMin, p.y);
                old.xMax = Mathf.Max(old.xMax, p.x + SizeOf(v).x);
            }

            // つながっているまとまりごとに並べて、上から順に積む
            var groups = targets.GroupBy(v => Root(v.data.id))
                                .Select(g => g.ToList())
                                .OrderByDescending(g => g.Count > 1)
                                .ThenBy(g => g.Min(v => v.data.position.y))
                                .ToList();
            var result = new Dictionary<BNNodeView, Vector2>();
            float top = old.yMin;
            foreach (var g in groups)
            {
                var pos = ArrangeGroup(g, down, Col);
                float minY = pos.Values.Min(p => p.y), maxX = pos.Keys.Max(v => pos[v].x + SizeOf(v).x);
                float bottom = top;
                foreach (var kv in pos)
                {
                    var p = new Vector2(kv.Value.x - maxX + old.xMax, kv.Value.y - minY + top);
                    result[kv.Key] = p;
                    bottom = Mathf.Max(bottom, p.y + SizeOf(kv.Key).y);
                }
                top = bottom + ArrangeGapGroup;
            }

            Record("Auto Arrange");
            foreach (var kv in result)
            {
                kv.Key.data.position = kv.Value;
                kv.Key.SetPosition(new Rect(kv.Value, Vector2.zero));
            }
            window.MarkDirtyOnly();
        }

        /// 1 つのまとまりを並べる（座標は相対。右端の列が 0）
        Dictionary<BNNodeView, Vector2> ArrangeGroup(List<BNNodeView> nodes, Dictionary<string, List<BNLinkData>> down, Func<string, int> colOf)
        {
            var cols = nodes.GroupBy(v => colOf(v.data.id)).OrderBy(g => g.Key).Select(g => g.ToList()).ToList();
            var pos = new Dictionary<BNNodeView, Vector2>();
            float right = 0f;
            foreach (var list in cols)
            {
                float width = list.Max(v => SizeOf(v).x);
                // つながる先のソケットの高さに出力ソケットをそろえたい位置
                var want = new Dictionary<BNNodeView, float>();
                foreach (var v in list)
                {
                    float sum = 0f; int n = 0;
                    foreach (var l in down[v.data.id])
                    {
                        var to = views[l.toNode];
                        if (!pos.TryGetValue(to, out var tp)) continue;
                        sum += tp.y + PortY(to, l.toSocket, true) - PortY(v, l.fromSocket, false);
                        n++;
                    }
                    want[v] = n > 0 ? sum / n : v.data.position.y;
                }
                float y = float.MinValue;
                foreach (var v in list.OrderBy(v => want[v]).ThenBy(v => v.data.position.y))
                {
                    y = Mathf.Max(want[v], y);
                    pos[v] = new Vector2(right - SizeOf(v).x, y);   // 列の中は右ぞろえ
                    y += SizeOf(v).y + ArrangeGapY;
                }
                right -= width + ArrangeGapX;
            }
            return pos;
        }

        static Vector2 SizeOf(BNNodeView v)
        {
            var r = v.layout;
            float w = float.IsNaN(r.width) || r.width <= 0f ? (v.def?.width ?? 140f) : r.width;
            float h = float.IsNaN(r.height) || r.height <= 0f ? 100f : r.height;
            return new Vector2(w, h);
        }

        /// ノードの上端からソケットの中心までの高さ
        static float PortY(BNNodeView v, string socket, bool input)
        {
            var ports = input ? v.inPorts : v.outPorts;
            if (!ports.TryGetValue(socket, out var p) || float.IsNaN(p.layout.height)) return 0f;
            return p.ChangeCoordinatesTo(v, new Vector2(0f, p.layout.height * 0.5f)).y;
        }

        public override void BuildContextualMenu(ContextualMenuPopulateEvent evt)
        {
            if (evt.target is GraphView)
            {
                var screen = window.position.position + evt.mousePosition - window.rootVisualElement.LocalToWorld(Vector2.zero);
                evt.menu.AppendAction((Ja ? "ノードを追加" : "Add Node") + "\tShift+A", a => OpenSearch(screen, null));
                evt.menu.AppendAction(Ja ? "すべて表示" : "Frame All", a => FrameAll());
                evt.menu.AppendAction((Ja ? "自動整列" : "Auto Arrange") + "\tShift+L", a => AutoArrange());
                evt.menu.AppendAction((Ja ? "選んだノードをフレームで囲む" : "Join in New Frame") + "\tCtrl+J", a => CreateFrame(false, screen));
                evt.menu.AppendAction(Ja ? "選んだノードを焼き込みフレームで囲む" : "Join in New Bake Frame", a => CreateFrame(true, screen));
                evt.menu.AppendSeparator();
            }
            else if (evt.target is BNFrameView fv)
            {
                if (fv.data.bake)
                {
                    evt.menu.AppendAction(Ja ? "今すぐ焼く" : "Bake Now", a => BakeFrame(fv));
                    evt.menu.AppendAction(Ja ? "焼き込みをやめる（普通のフレームにする）" : "Stop Baking (Plain Frame)", a => fv.SetBake(false));
                }
                else evt.menu.AppendAction(Ja ? "結果を焼き込む（焼き込みフレームにする）" : "Bake Result (Make Bake Frame)", a => fv.SetBake(true));
                evt.menu.AppendSeparator();
            }
            else if (evt.target is BNNodeView && selection.OfType<BNNodeView>().Any(v => graph != null && graph.FrameOf(v.data.id) != null))
            {
                evt.menu.AppendAction((Ja ? "フレームから出す" : "Remove From Frame") + "\tAlt+P", a => RemoveSelectionFromFrames());
                evt.menu.AppendSeparator();
            }
            base.BuildContextualMenu(evt);
        }

        // ---- 接続線のカット（Ctrl + 右ドラッグ）------------------------------------------
        public void CutLinks(Vector2 a, Vector2 b)
        {
            var hit = new List<GraphElement>();
            foreach (var e in edges.ToList())
            {
                var cp = e.edgeControl.controlPoints;
                if (cp == null || cp.Length < 4) continue;
                var p = new Vector2[4];
                for (int i = 0; i < 4; i++) p[i] = this.WorldToLocal(e.edgeControl.LocalToWorld(cp[i]));
                Vector2 prev = p[0];
                for (int i = 1; i <= 24; i++)
                {
                    float t = i / 24f, u = 1f - t;
                    var q = u * u * u * p[0] + 3f * u * u * t * p[1] + 3f * u * t * t * p[2] + t * t * t * p[3];
                    if (SegmentsIntersect(a, b, prev, q)) { hit.Add(e); break; }
                    prev = q;
                }
            }
            if (hit.Count > 0) DeleteElements(hit);
        }

        static bool SegmentsIntersect(Vector2 p1, Vector2 p2, Vector2 p3, Vector2 p4)
        {
            float d = (p2.x - p1.x) * (p4.y - p3.y) - (p2.y - p1.y) * (p4.x - p3.x);
            if (Mathf.Abs(d) < 1e-6f) return false;
            float u = ((p3.x - p1.x) * (p4.y - p3.y) - (p3.y - p1.y) * (p4.x - p3.x)) / d;
            float v = ((p3.x - p1.x) * (p2.y - p1.y) - (p3.y - p1.y) * (p2.x - p1.x)) / d;
            return u >= 0f && u <= 1f && v >= 0f && v <= 1f;
        }
    }

    /// Ctrl + 右ドラッグで接続線を切る（Blender のナイフ）
    public class BNLinkCutter : MouseManipulator
    {
        readonly BNGraphView gv;
        bool active;
        Vector2 start, end;
        readonly VisualElement line;

        public BNLinkCutter(BNGraphView gv)
        {
            this.gv = gv;
            activators.Add(new ManipulatorActivationFilter { button = MouseButton.RightMouse, modifiers = EventModifiers.Control });
            activators.Add(new ManipulatorActivationFilter { button = MouseButton.RightMouse, modifiers = EventModifiers.Command });
            line = new VisualElement { pickingMode = PickingMode.Ignore };
            line.style.position = Position.Absolute;
            line.style.left = 0; line.style.top = 0; line.style.right = 0; line.style.bottom = 0;
            line.generateVisualContent += Draw;
        }

        protected override void RegisterCallbacksOnTarget()
        {
            target.RegisterCallback<MouseDownEvent>(OnDown, TrickleDown.TrickleDown);
            target.RegisterCallback<MouseMoveEvent>(OnMove, TrickleDown.TrickleDown);
            target.RegisterCallback<MouseUpEvent>(OnUp, TrickleDown.TrickleDown);
            target.RegisterCallback<ContextualMenuPopulateEvent>(OnMenu, TrickleDown.TrickleDown);
        }

        protected override void UnregisterCallbacksFromTarget()
        {
            target.UnregisterCallback<MouseDownEvent>(OnDown, TrickleDown.TrickleDown);
            target.UnregisterCallback<MouseMoveEvent>(OnMove, TrickleDown.TrickleDown);
            target.UnregisterCallback<MouseUpEvent>(OnUp, TrickleDown.TrickleDown);
            target.UnregisterCallback<ContextualMenuPopulateEvent>(OnMenu, TrickleDown.TrickleDown);
        }

        bool suppressMenu;

        void OnMenu(ContextualMenuPopulateEvent e)
        {
            if (active || suppressMenu) { e.StopImmediatePropagation(); e.PreventDefault(); suppressMenu = false; }
        }

        void OnDown(MouseDownEvent e)
        {
            if (!CanStartManipulation(e)) return;
            active = true;
            start = end = gv.WorldToLocal(e.mousePosition);
            gv.Add(line);
            target.CaptureMouse();
            e.StopImmediatePropagation();
        }

        void OnMove(MouseMoveEvent e)
        {
            if (!active) return;
            end = gv.WorldToLocal(e.mousePosition);
            line.MarkDirtyRepaint();
            e.StopPropagation();
        }

        void OnUp(MouseUpEvent e)
        {
            if (!active) return;
            active = false;
            suppressMenu = true;
            target.ReleaseMouse();
            line.RemoveFromHierarchy();
            if ((end - start).sqrMagnitude > 4f) gv.CutLinks(start, end);
            e.StopImmediatePropagation();
            e.PreventDefault();
        }

        void Draw(MeshGenerationContext mgc)
        {
            var dir = end - start;
            float len = dir.magnitude;
            if (len < 1f) return;
            var n = new Vector2(-dir.y, dir.x) / len;
            var mesh = mgc.Allocate(4, 6);
            var col = new Color(1f, 0.35f, 0.2f, 0.9f);
            mesh.SetNextVertex(new Vertex { position = start + n, tint = col });
            mesh.SetNextVertex(new Vertex { position = end + n, tint = col });
            mesh.SetNextVertex(new Vertex { position = end - n, tint = col });
            mesh.SetNextVertex(new Vertex { position = start - n, tint = col });
            mesh.SetNextIndex(0); mesh.SetNextIndex(1); mesh.SetNextIndex(2);
            mesh.SetNextIndex(0); mesh.SetNextIndex(2); mesh.SetNextIndex(3);
        }
    }

    /// 接続のドロップ処理（空いている所に落としたらノード検索を開く）
    public class BNEdgeListener : IEdgeConnectorListener
    {
        readonly BNGraphView gv;
        public BNEdgeListener(BNGraphView gv) { this.gv = gv; }

        public void OnDropOutsidePort(Edge edge, Vector2 position)
        {
            if (edge.userData != null) return;   // 既存の接続を外した場合は削除だけ（Blender と同じ）
            var port = (edge.output ?? edge.input) as BNPort;
            if (port == null) return;
            var screen = gv.window.position.position + position - gv.window.rootVisualElement.LocalToWorld(Vector2.zero);
            gv.OpenSearch(screen, port);
        }

        public void OnDrop(GraphView graphView, Edge edge)
        {
            var remove = new List<GraphElement>();
            if (edge.input != null && edge.input.capacity == Port.Capacity.Single)
                foreach (var e in edge.input.connections)
                    if (e != edge) remove.Add(e);
            if (remove.Count > 0) graphView.DeleteElements(remove);
            var created = new List<Edge> { edge };
            if (graphView.graphViewChanged != null)
                created = graphView.graphViewChanged(new GraphViewChange { edgesToCreate = created }).edgesToCreate;
            foreach (var e in created)
            {
                graphView.AddElement(e);
                e.input.Connect(e);
                e.output.Connect(e);
            }
        }
    }

    /// Shift+A のノード追加メニュー
    public class BNSearchProvider : ScriptableObject, ISearchWindowProvider
    {
        public BNGraphView gv;
        public BNPort fromPort;
        Texture2D indent;

        static readonly BNCategory[] Order = { BNCategory.Input, BNCategory.Shader, BNCategory.Texture, BNCategory.Color, BNCategory.Vector,
                                               BNCategory.Converter, BNCategory.Unity, BNCategory.LilToon, BNCategory.Output, BNCategory.Layout };

        public static string CategoryLabel(BNCategory c)
        {
            bool ja = BNLang.Ja;
            switch (c)
            {
                case BNCategory.Input: return ja ? "入力" : "Input";
                case BNCategory.Shader: return ja ? "シェーダー" : "Shader";
                case BNCategory.Texture: return ja ? "テクスチャ" : "Texture";
                case BNCategory.Color: return ja ? "カラー" : "Color";
                case BNCategory.Vector: return ja ? "ベクトル" : "Vector";
                case BNCategory.Converter: return ja ? "コンバーター" : "Converter";
                case BNCategory.Unity: return ja ? "Unity 拡張" : "Unity";
                case BNCategory.Output: return ja ? "出力" : "Output";
                case BNCategory.LilToon: return "lilToon";
                default: return ja ? "レイアウト" : "Layout";
            }
        }

        class Entry { public BNNodeDef def; public string socket; public bool frame; public bool bake; }

        public List<SearchTreeEntry> CreateSearchTree(SearchWindowContext context)
        {
            if (indent == null)
            {
                indent = new Texture2D(1, 1);
                indent.SetPixel(0, 0, new Color(0, 0, 0, 0));
                indent.Apply();
                indent.hideFlags = HideFlags.HideAndDontSave;
            }
            bool ja = BNLang.Ja;
            var list = new List<SearchTreeEntry> { new SearchTreeGroupEntry(new GUIContent(ja ? "ノードを追加" : "Add Node"), 0) };
            foreach (var cat in Order)
            {
                if (cat == BNCategory.LilToon && !BNLilToon.Installed) continue;   // lilToon がなければ追加しても使えない
                var group = new List<SearchTreeEntry>();
                foreach (var d in BNLibrary.All.Where(x => x.cat == cat && !x.hidden))
                {
                    if (fromPort == null)
                    {
                        group.Add(new SearchTreeEntry(new GUIContent(d.Label(ja), indent)) { level = 2, userData = new Entry { def = d } });
                        continue;
                    }
                    var tmp = new BNNodeData { type = d.type };
                    var sockets = fromPort.direction == Direction.Output ? d.inputs : d.outputs;
                    foreach (var s in sockets)
                    {
                        bool enabled = fromPort.direction == Direction.Output ? d.IsInputEnabled(tmp, s.id) : d.IsOutputEnabled(tmp, s.id);
                        if (!enabled) continue;
                        bool ok = fromPort.direction == Direction.Output
                            ? !(fromPort.bnType == BNType.Shader && s.type != BNType.Shader && d.special != "reroute")
                            : !(s.type == BNType.Shader && fromPort.bnType != BNType.Shader);
                        if (!ok) continue;
                        var sl = fromPort.direction == Direction.Output ? d.InputLabel(tmp, s, ja) : d.OutputLabel(tmp, s, ja);
                        group.Add(new SearchTreeEntry(new GUIContent(d.Label(ja) + " ▸ " + sl, indent)) { level = 2, userData = new Entry { def = d, socket = s.id } });
                    }
                }
                // フレーム: 選んだノードを囲む（ソケットから開いたメニューには出さない）
                if (fromPort == null && cat == BNCategory.Unity)
                    group.Add(new SearchTreeEntry(new GUIContent(ja ? "結果の焼き込み（選んだノードを囲む）" : "Bake Result (wrap selection)", indent))
                        { level = 2, userData = new Entry { frame = true, bake = true } });
                if (fromPort == null && cat == BNCategory.Layout)
                    group.Add(new SearchTreeEntry(new GUIContent((ja ? "フレーム（選んだノードを囲む）" : "Frame (wrap selection)") + "  Ctrl+J", indent))
                        { level = 2, userData = new Entry { frame = true } });
                if (group.Count == 0) continue;
                list.Add(new SearchTreeGroupEntry(new GUIContent(CategoryLabel(cat)), 1));
                list.AddRange(group);
            }
            return list;
        }

        public bool OnSelectEntry(SearchTreeEntry entry, SearchWindowContext context)
        {
            var e = entry.userData as Entry;
            if (e == null || gv == null) return false;
            if (e.frame)
            {
                gv.CreateFrame(e.bake, context.screenMousePosition);
                fromPort = null;
                return true;
            }
            gv.CreateNode(e.def, e.socket, fromPort, context.screenMousePosition);
            fromPort = null;
            return true;
        }
    }
}
