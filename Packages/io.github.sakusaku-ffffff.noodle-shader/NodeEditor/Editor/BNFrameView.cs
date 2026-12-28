// Noodle Shader — フレーム（ノードを囲む箱）と「結果の焼き込み」の表示
//   Ctrl+J: 選んだノードを新しいフレームで囲む / Alt+P: 選んだノードをフレームから出す
//   ノード追加メニューの レイアウト > フレーム、Unity 拡張 > 結果の焼き込み からも作れる
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Experimental.GraphView;
using UnityEngine;
using UnityEngine.UIElements;

namespace NoodleShader.NodeEditor
{
    /// GraphView の Group は消すと中のノードも一緒に消す（ICollectibleElement）。
    /// Blender のフレームと同じく、フレームを消しても中のノードは残すように、集めるものを空にする（コピーもフレームだけになる）
    public class BNFrameView : Group, ICollectibleElement
    {
        public readonly BNFrameData data;
        readonly BNGraphView gv;
        readonly VisualElement bakeBar;
        Label statusLabel;

        static bool Ja => BNLang.Ja;
        public static readonly int[] Resolutions = { 256, 512, 1024, 2048, 4096 };

        public BNFrameView(BNFrameData d, BNGraphView gv)
        {
            data = d;
            this.gv = gv;
            AddToClassList("bn-frame");
            title = DisplayTitle();
            headerContainer.style.flexDirection = FlexDirection.Column;
            bakeBar = new VisualElement();
            bakeBar.AddToClassList("bn-frame-bake");
            headerContainer.Add(bakeBar);
            BuildBakeBar();
        }

        public string DefaultTitle() => data.bake ? (Ja ? "結果の焼き込み" : "Bake Result") : (Ja ? "フレーム" : "Frame");
        public string DisplayTitle() => string.IsNullOrEmpty(data.label) ? DefaultTitle() : data.label;

        /// 焼き込みの設定欄（解像度・形式・今すぐ焼く・状態）
        public void BuildBakeBar()
        {
            bakeBar.Clear();
            EnableInClassList("bn-frame--bake", data.bake);
            bakeBar.style.display = data.bake ? DisplayStyle.Flex : DisplayStyle.None;
            if (!data.bake) return;

            var row = new VisualElement();
            row.AddToClassList("bn-frame-bake-row");
            bakeBar.Add(row);

            var labels = Resolutions.Select(r => r + " px").ToList();
            int idx = System.Array.IndexOf(Resolutions, data.bakeResolution);
            var res = new DropdownField(labels, idx < 0 ? 2 : idx) { tooltip = Ja ? "焼き込むテクスチャの解像度" : "Baked texture resolution" };
            res.AddToClassList("bn-frame-res");
            res.RegisterValueChangedCallback(e =>
            {
                int i = labels.IndexOf(e.newValue);
                if (i < 0) return;
                gv.Record("Bake Resolution");
                data.bakeResolution = Resolutions[i];
                gv.window.StructureChanged();   // 解像度が変わると焼き直しが必要になる
                RefreshStatus();
            });
            row.Add(res);

            var hdr = new Toggle(Ja ? "16bit (EXR)" : "16-bit (EXR)")
            {
                value = data.bakeHDR,
                tooltip = Ja ? "オン: 0〜1 の外の値も保つ（圧縮しないのでメモリが 4〜8 倍）。オフ: 8bit の PNG（0〜1 に切り詰める）"
                             : "On: keeps values outside 0-1 (uncompressed, 4-8x memory). Off: 8-bit PNG (clamped to 0-1)",
            };
            hdr.RegisterValueChangedCallback(e =>
            {
                gv.Record("Bake Format");
                data.bakeHDR = e.newValue;
                gv.window.StructureChanged();
                RefreshStatus();
            });
            row.Add(hdr);

            var bake = new Button(() => gv.BakeFrame(this)) { text = Ja ? "今すぐ焼く" : "Bake Now" };
            bake.AddToClassList("bn-frame-bake-button");
            row.Add(bake);

            statusLabel = new Label();
            statusLabel.AddToClassList("bn-frame-status");
            bakeBar.Add(statusLabel);
            RefreshStatus();
        }

        public void RefreshStatus()
        {
            if (statusLabel == null || !data.bake || gv.graph == null) return;
            var state = BNFrameBake.GetState(gv.graph, data, out var detail);
            string text;
            switch (state)
            {
                case BNFrameBake.State.Ready:
                    text = (Ja ? "焼き込み済み: " : "Baked: ") + detail;
                    break;
                case BNFrameBake.State.Stale:
                    text = Ja ? "中身か設定が焼いたときから変わりました。焼き直すまでは焼き込まずに計算します" : "Contents or settings changed. Computed live until baked again";
                    break;
                case BNFrameBake.State.Invalid:
                    text = (Ja ? "焼き込めません: " : "Cannot bake: ") + detail;
                    break;
                default:
                    text = Ja ? "まだ焼いていません（焼くまでは焼き込まずに計算します）" : "Not baked yet (computed live)";
                    break;
            }
            statusLabel.text = text;
            statusLabel.EnableInClassList("bn-frame-status--ok", state == BNFrameBake.State.Ready);
            statusLabel.EnableInClassList("bn-frame-status--error", state == BNFrameBake.State.Invalid);
        }

        public void SetBake(bool on)
        {
            gv.Record(on ? "Bake Frame" : "Unbake Frame");
            data.bake = on;
            title = DisplayTitle();
            BuildBakeBar();
            gv.window.StructureChanged();
        }

        public new void CollectElements(HashSet<GraphElement> collectedElementSet, System.Func<GraphElement, bool> conditionFunc) { }

        // ---- GraphView からの通知 -----------------------------------------------------
        public override bool AcceptsElement(GraphElement element, ref string reasonWhyNotAccepted)
        {
            if (element is BNNodeView) return true;
            reasonWhyNotAccepted = Ja ? "フレームに入れられるのはノードだけです" : "Only nodes can be added to a frame";
            return false;
        }

        protected override void OnElementsAdded(IEnumerable<GraphElement> elements)
        {
            base.OnElementsAdded(elements);
            var ids = elements.OfType<BNNodeView>().Select(v => v.data.id).ToList();
            if (gv.Suppressed || gv.graph == null || ids.Count == 0) return;
            if (ids.All(data.nodes.Contains)) return;
            gv.Record("Add To Frame");
            foreach (var id in ids)
            {
                foreach (var f in gv.graph.frames) if (f != data) f.nodes.Remove(id);
                if (!data.nodes.Contains(id)) data.nodes.Add(id);
            }
            gv.FrameMembershipChanged(data);
        }

        protected override void OnElementsRemoved(IEnumerable<GraphElement> elements)
        {
            base.OnElementsRemoved(elements);
            var ids = elements.OfType<BNNodeView>().Select(v => v.data.id).ToList();
            if (gv.Suppressed || gv.graph == null || ids.Count == 0) return;
            if (!ids.Any(data.nodes.Contains)) return;
            gv.Record("Remove From Frame");
            foreach (var id in ids) data.nodes.Remove(id);
            gv.FrameMembershipChanged(data);
        }

        protected override void OnGroupRenamed(string oldName, string newName)
        {
            base.OnGroupRenamed(oldName, newName);
            if (gv.Suppressed || gv.graph == null) return;
            var s = (newName ?? "").Trim();
            if (s == DefaultTitle()) s = "";
            if (s == data.label) return;
            gv.Record("Rename Frame");
            data.label = s;
            gv.window.MarkDirtyOnly();
        }
    }
}
