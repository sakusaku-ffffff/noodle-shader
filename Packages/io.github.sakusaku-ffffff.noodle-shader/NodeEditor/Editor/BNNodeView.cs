// Noodle Shader — ノードの見た目（Blender と同じく 出力 → プロパティ → 入力 の順に縦に並べる）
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
    public static class BNColors
    {
        public static Color Socket(BNType t)
        {
            switch (t)
            {
                case BNType.Vector: return new Color32(0x63, 0x63, 0xC7, 0xFF);
                case BNType.Color: return new Color32(0xC7, 0xC7, 0x29, 0xFF);
                case BNType.Shader: return new Color32(0x63, 0xC7, 0x63, 0xFF);
                default: return new Color32(0xA1, 0xA1, 0xA1, 0xFF);
            }
        }

        public static Color Header(BNCategory c)
        {
            switch (c)
            {
                case BNCategory.Input: return new Color32(0x83, 0x31, 0x4A, 0xFF);
                case BNCategory.Shader: return new Color32(0x2B, 0x65, 0x2B, 0xFF);
                case BNCategory.Texture: return new Color32(0x79, 0x46, 0x1D, 0xFF);
                case BNCategory.Color: return new Color32(0x6E, 0x6E, 0x1D, 0xFF);
                case BNCategory.Vector: return new Color32(0x3C, 0x3C, 0x83, 0xFF);
                case BNCategory.Converter: return new Color32(0x24, 0x62, 0x83, 0xFF);
                case BNCategory.Output: return new Color32(0x4D, 0x00, 0x17, 0xFF);
                case BNCategory.Unity: return new Color32(0x5A, 0x3C, 0x83, 0xFF);
                case BNCategory.LilToon: return new Color32(0x8A, 0x3C, 0x6A, 0xFF);
                default: return new Color32(0x4A, 0x4A, 0x4A, 0xFF);
            }
        }

        public static Type PortType(BNType t)
        {
            switch (t)
            {
                case BNType.Vector: return typeof(Vector3);
                case BNType.Color: return typeof(Color);
                case BNType.Shader: return typeof(BNClosureTag);
                default: return typeof(float);
            }
        }
    }

    public sealed class BNClosureTag { }

    /// ドラッグで空いている所に落としたときに検索を開くためのポート
    public class BNPort : Port
    {
        public string socketId;
        public BNType bnType;
        public BNNodeView owner;

        public BNPort(Direction dir, Capacity cap, BNType t, IEdgeConnectorListener listener)
            : base(Orientation.Horizontal, dir, cap, BNColors.PortType(t))
        {
            bnType = t;
            m_EdgeConnector = new EdgeConnector<Edge>(listener);
            this.AddManipulator(m_EdgeConnector);
            portColor = BNColors.Socket(t);
        }

        public void SetType(BNType t)
        {
            bnType = t;
            portType = BNColors.PortType(t);
            portColor = BNColors.Socket(t);
        }
    }

    /// 日本語入力（IME）がオンのときに数値欄へ入る全角文字（１．－ など）を半角に変える。
    /// Unity の数値欄は半角の数字・記号しか受け付けないため、IME がオンだと 1 文字ずつの入力が無視される
    /// （貼り付け・削除はできる）。
    public static class BNHalfWidth
    {
        public static char Convert(char c)
        {
            if (c >= '\uFF01' && c <= '\uFF5E') return (char)(c - 0xFEE0);   // 全角英数字・記号
            if (c == '\u3002') return '.';                                       // 。
            if (c == '\u30FC' || c == '\u2212' || c == '\u2010') return '-';   // ー − ‐
            return c;
        }

        /// UI Toolkit の数値欄（子の入力欄にも効く）
        public static void Register(VisualElement field)
        {
            field.RegisterCallback<KeyDownEvent>(e =>
            {
                char c = Convert(e.character);
                if (c == e.character || !(e.target is VisualElement target)) return;
                e.StopImmediatePropagation();
                e.PreventDefault();
                e.imguiEvent?.Use();
                // 半角に置き換えたイベントを入力欄へ送り直す
                KeyDownEvent ev;
                if (e.imguiEvent != null) ev = KeyDownEvent.GetPooled(new Event(e.imguiEvent) { type = EventType.KeyDown, character = c });
                else ev = KeyDownEvent.GetPooled(c, KeyCode.None, e.modifiers);
                using (ev) target.SendEvent(ev);
            }, TrickleDown.TrickleDown);
        }

        /// IMGUI の数値欄（OnGUI の先頭で呼ぶ。自由入力のテキスト欄がある所では使わない）
        public static void ConvertCurrentEvent()
        {
            var e = Event.current;
            if (e == null || e.type != EventType.KeyDown) return;
            char c = Convert(e.character);
            if (c != e.character) e.character = c;
        }
    }

    public partial class BNNodeView : Node
    {
        public BNNodeData data;
        public BNNodeDef def;
        public readonly BNGraphView gv;
        public readonly Dictionary<string, BNPort> inPorts = new Dictionary<string, BNPort>();
        public readonly Dictionary<string, BNPort> outPorts = new Dictionary<string, BNPort>();
        readonly Dictionary<string, VisualElement> inFields = new Dictionary<string, VisualElement>();
        VisualElement propsBox;

        bool Ja => BNLang.Ja;

        public BNNodeView(BNNodeData d, BNGraphView gv)
        {
            data = d;
            this.gv = gv;
            def = BNLibrary.Get(d.type);
            AddToClassList("bn-node");
            viewDataKey = d.id;
            SetPosition(new Rect(d.position, Vector2.zero));

            topContainer.style.flexDirection = FlexDirection.Column;
            topContainer.Insert(0, outputContainer);
            propsBox = new VisualElement { name = "bn-props" };
            propsBox.AddToClassList("bn-props");
            topContainer.Insert(1, propsBox);

            Build();
        }

        public override void SetPosition(Rect newPos)
        {
            base.SetPosition(newPos);
        }

        // ---- 組み立て --------------------------------------------------------------
        public void Build()
        {
            inputContainer.Clear();
            outputContainer.Clear();
            propsBox.Clear();
            inPorts.Clear();
            outPorts.Clear();
            inFields.Clear();

            if (def == null)
            {
                title = "? " + data.type;
                return;
            }
            title = string.IsNullOrEmpty(data.label) ? def.Label(Ja) : data.label;
            titleContainer.style.backgroundColor = BNColors.Header(def.cat);
            BNLilNodes.Decorate(this);   // lilToon がないときは赤くする
            style.width = def.width;
            if (def.special == "reroute") AddToClassList("bn-reroute");

            // 出力
            foreach (var s in def.outputs)
            {
                if (!def.IsOutputEnabled(data, s.id)) continue;
                var t = s.type;
                if (def.special == "reroute") t = gv.OutputTypeOf(data, s.id);
                var p = new BNPort(Direction.Output, Port.Capacity.Multi, t, gv.edgeListener) { socketId = s.id, owner = this };
                p.portName = def.special == "reroute" ? "" : def.OutputLabel(data, s, Ja);
                outPorts[s.id] = p;
                outputContainer.Add(p);
            }

            BuildSpecial();
            BuildProps();

            // 入力（パネルごとにまとめる）
            var panels = new Dictionary<string, VisualElement>();
            foreach (var s in def.inputs)
            {
                if (!def.IsInputEnabled(data, s.id)) continue;
                VisualElement parent = inputContainer;
                if (s.panel != null)
                {
                    if (!panels.TryGetValue(s.panel, out parent))
                    {
                        var fo = new Foldout { text = Ja ? BNLabels.Ja(s.panel) : s.panel, value = data.openPanels.Contains(s.panel) };
                        fo.AddToClassList("bn-panel");
                        var panelName = s.panel;
                        fo.RegisterValueChangedCallback(e =>
                        {
                            if (e.target != fo) return;
                            gv.Record("Panel");
                            if (e.newValue) { if (!data.openPanels.Contains(panelName)) data.openPanels.Add(panelName); }
                            else data.openPanels.Remove(panelName);
                            gv.window.MarkDirtyOnly();
                            schedule.Execute(() => gv.RefreshEdgesOf(this));
                        });
                        inputContainer.Add(fo);
                        panels[s.panel] = fo;
                        parent = fo;
                    }
                }
                var t = s.type;
                var p = new BNPort(Direction.Input, Port.Capacity.Single, t, gv.edgeListener) { socketId = s.id, owner = this };
                p.portName = def.InputLabel(data, s, Ja);
                inPorts[s.id] = p;
                if (!s.HideValue && def.special != "reroute")
                {
                    var f = CreateField(s);
                    if (f != null)
                    {
                        f.AddToClassList("bn-field");
                        StopDrag(f);
                        if (s.type != BNType.Color) BNHalfWidth.Register(f);
                        p.Add(f);
                        if (s.type == BNType.Vector)
                        {
                            p.style.height = StyleKeyword.Auto;
                            p.style.alignItems = Align.FlexStart;
                        }
                        inFields[s.id] = f;
                    }
                }
                parent.Add(p);
            }

            RefreshLinkState();
            RefreshExpandedState();
            RefreshPorts();
        }

        static void StopDrag(VisualElement f)
        {
            f.RegisterCallback<MouseDownEvent>(e => e.StopPropagation());
            f.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
        }

        /// 接続されている入力は値欄を隠してソケット名だけにする（Blender と同じ）
        public void RefreshLinkState()
        {
            foreach (var kv in inPorts)
            {
                var p = kv.Value;
                bool linked = gv.IsInputLinked(data.id, kv.Key);
                var label = p.Q<Label>("type");
                if (inFields.TryGetValue(kv.Key, out var f))
                {
                    f.style.display = linked ? DisplayStyle.None : DisplayStyle.Flex;
                    if (label != null) label.style.display = linked ? DisplayStyle.Flex : DisplayStyle.None;
                }
            }
        }

        // ---- 値の欄 ----------------------------------------------------------------
        VisualElement CreateField(BNSocketDef s)
        {
            string label = def.InputLabel(data, s, Ja);
            var vals = BNFormat.ParseArr(data.GetInput(s.id), s.def.Length, s.def);
            switch (s.type)
            {
                case BNType.Float:
                {
                    var f = new FloatField(label) { value = vals[0] };
                    CompactLabel(f);
                    f.RegisterValueChangedCallback(e =>
                    {
                        float v = Mathf.Clamp(e.newValue, s.min, s.max);
                        if (v != e.newValue) f.SetValueWithoutNotify(v);
                        gv.Record("Value");
                        data.SetInput(s.id, BNFormat.F(v));
                        gv.window.ValueChanged(data);
                    });
                    return f;
                }
                case BNType.Vector:
                {
                    var box = new VisualElement();
                    box.AddToClassList("bn-vector");
                    box.Add(new Label(label) { name = "bn-vector-label" });
                    string[] axes = { "X", "Y", "Z" };
                    for (int i = 0; i < 3; i++)
                    {
                        int k = i;
                        var f = new FloatField(axes[i]) { value = vals[i] };
                        CompactLabel(f, 14);
                        f.RegisterValueChangedCallback(e =>
                        {
                            gv.Record("Value");
                            var cur = BNFormat.ParseArr(data.GetInput(s.id), 3, s.def);
                            cur[k] = e.newValue;
                            data.SetInput(s.id, BNFormat.Arr(cur));
                            gv.window.ValueChanged(data);
                        });
                        box.Add(f);
                    }
                    return box;
                }
                case BNType.Color:
                {
                    var f = new ColorField(label) { showAlpha = false, hdr = true, value = new Color(vals[0], vals[1], vals[2], vals[3]) };
                    CompactLabel(f);
                    f.RegisterValueChangedCallback(e =>
                    {
                        gv.Record("Color");
                        var c = e.newValue;
                        data.SetInput(s.id, BNFormat.Arr(c.r, c.g, c.b, 1f));
                        gv.window.ValueChanged(data);
                    });
                    return f;
                }
            }
            return null;
        }

        static void CompactLabel<T>(BaseField<T> f, float width = -1)
        {
            f.labelElement.style.minWidth = 0;
            if (width > 0) f.labelElement.style.width = width;
            else f.labelElement.style.width = new Length(48, LengthUnit.Percent);
            f.labelElement.style.overflow = Overflow.Hidden;
            f.labelElement.style.textOverflow = TextOverflow.Ellipsis;
        }

        /// ドロップダウンをノードの幅に収める。
        /// UI Toolkit のラベルは既定で最小幅が 120px ほどあり、幅の狭いノードでは選択欄が右にはみ出して見切れる。
        /// まずラベルを縮めて横並びにし、レイアウトのあとでラベルの文字が収まっていなければ、
        /// ラベルを上の行に出して選択欄を全幅にする。選択欄の文字は収まらなければ「…」で省略する
        void FitDropdown(DropdownField dd, string label)
        {
            var input = dd.Q(className: BaseField<string>.inputUssClassName);
            if (input != null)
            {
                input.style.minWidth = 0;
                input.style.flexShrink = 1;
                input.style.overflow = Overflow.Hidden;
            }
            var text = dd.Q<TextElement>(className: PopupField<string>.textUssClassName);
            if (text != null)
            {
                text.style.flexShrink = 1;
                text.style.minWidth = 0;
                text.style.overflow = Overflow.Hidden;
                text.style.textOverflow = TextOverflow.Ellipsis;
            }
            if (label == null) return;

            CompactLabel(dd);
            var lab = dd.labelElement;
            EventCallback<GeometryChangedEvent> check = null;
            check = e =>
            {
                // 実際のフォント・UI スケールで文字の幅を測る（ノードの幅は変わらないので、判定は一度だけ）
                float need = lab.MeasureTextSize(label, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined).x
                             + lab.resolvedStyle.paddingLeft + lab.resolvedStyle.paddingRight;
                if (float.IsNaN(need) || lab.contentRect.width <= 0) return;   // まだレイアウトされていない
                dd.UnregisterCallback(check);
                if (need <= lab.layout.width + 0.5f) return;
                dd.style.flexDirection = FlexDirection.Column;
                dd.style.alignItems = Align.Stretch;
                lab.style.width = StyleKeyword.Auto;
                lab.style.whiteSpace = WhiteSpace.Normal;
                lab.style.paddingBottom = 1;
                if (input != null)
                {
                    input.style.marginLeft = 0;
                    input.style.marginRight = 0;
                }
            };
            dd.RegisterCallback(check);
        }

        // ---- プロパティ ------------------------------------------------------------
        void BuildProps()
        {
            foreach (var p in def.props)
            {
                if (!def.IsPropVisible(data, p.id)) continue;
                var pd = p;
                string label = Ja ? p.ja : p.en;
                string cur = data.GetProp(p.id, p.def);
                VisualElement el = null;
                switch (p.kind)
                {
                    case BNPropKind.Enum:
                    {
                        var labels = p.items.Select(i => Ja ? i.ja : i.en).ToList();
                        int idx = Math.Max(0, p.items.FindIndex(i => i.id == cur));
                        // Blender と同じく、演算などはラベルなしのドロップダウンだけ
                        bool noLabel = p.id == "operation" || p.id == "blend_type" || p.id == "data_type" || p.id == "interpolation"
                                       || p.id == "noise_dimensions" || p.id == "voronoi_dimensions" || p.id == "noise_type" || p.id == "feature"
                                       || p.id == "distance" || p.id == "space" || p.id == "vector_type" || p.id == "rotation_type"
                                       || p.id == "gradient_type" || p.id == "wave_type" || p.id == "bands_direction" || p.id == "rings_direction"
                                       || p.id == "wave_profile" || p.id == "clamp_type" || p.id == "mode" || p.id == "projection" || p.id == "extension"
                                       || p.id == "distribution" || p.id == "subsurface_method" || p.id == "interpolation_type" || p.id == "fresnel_type"
                                       || p.id == "convert_from" || p.id == "convert_to" || p.id == "factor_mode" || p.id == "target" || p.id == "uv_map"
                                       || p.id == "colorspace" || p.id == "alpha_mode" || p.id == "convention"
                                       || p.id == "component" || p.id == "model" || p.id == "parametrization";
                        var dd = new DropdownField(noLabel ? null : label, labels, idx);
                        dd.tooltip = label;
                        FitDropdown(dd, noLabel ? null : label);
                        dd.RegisterValueChangedCallback(e =>
                        {
                            int i = labels.IndexOf(e.newValue);
                            if (i < 0) return;
                            gv.Record("Property");
                            data.SetProp(pd.id, pd.items[i].id);
                            gv.window.StructureChanged();
                            schedule.Execute(() => { Build(); gv.RefreshEdgesOf(this); });
                        });
                        el = dd;
                        break;
                    }
                    case BNPropKind.Bool:
                    {
                        var t = new Toggle { text = label, value = cur == "1" };   // Blender と同じくチェックボックスが左
                        t.RegisterValueChangedCallback(e =>
                        {
                            gv.Record("Property");
                            data.SetProp(pd.id, e.newValue ? "1" : "0");
                            gv.window.StructureChanged();
                        });
                        el = t;
                        break;
                    }
                    case BNPropKind.Int:
                    {
                        if (!BNFormat.TryParseI(cur, out var iv)) BNFormat.TryParseI(pd.def, out iv);
                        var f = new IntegerField(label) { value = iv };
                        CompactLabel(f);
                        f.RegisterValueChangedCallback(e =>
                        {
                            int v = Mathf.Clamp(e.newValue, (int)pd.min, (int)pd.max);
                            if (v != e.newValue) f.SetValueWithoutNotify(v);
                            gv.Record("Property");
                            data.SetProp(pd.id, BNFormat.I(v));
                            gv.window.StructureChanged();
                        });
                        el = f;
                        break;
                    }
                    case BNPropKind.String:
                    {
                        var f = new TextField(label) { value = cur, isDelayed = true };
                        CompactLabel(f);
                        f.RegisterValueChangedCallback(e =>
                        {
                            gv.Record("Property");
                            data.SetProp(pd.id, e.newValue ?? "");
                            gv.window.StructureChanged();
                        });
                        el = f;
                        break;
                    }
                    case BNPropKind.Float:
                    {
                        var f = new FloatField(label) { value = BNFormat.ParseF(cur) };
                        CompactLabel(f);
                        f.RegisterValueChangedCallback(e =>
                        {
                            float v = Mathf.Clamp(e.newValue, pd.min, pd.max);
                            if (v != e.newValue) f.SetValueWithoutNotify(v);
                            gv.Record("Property");
                            data.SetProp(pd.id, BNFormat.F(v));
                            gv.window.StructureChanged();
                        });
                        el = f;
                        break;
                    }
                }
                if (el != null)
                {
                    el.AddToClassList("bn-prop");
                    StopDrag(el);
                    if (pd.kind == BNPropKind.Int || pd.kind == BNPropKind.Float) BNHalfWidth.Register(el);
                    propsBox.Add(el);
                }
            }
        }

        // ---- 特殊なノード ------------------------------------------------------------
        void BuildSpecial()
        {
            switch (def.special)
            {
                case "value": BuildValue(); break;
                case "rgb": BuildRGB(); break;
                case "image": BuildImage(); break;
                case "ramp": BuildRamp(); break;
                case "curve": BuildCurve(); break;
                case "normal": BuildNormal(); break;
            }
        }

        void BuildExposeUI(string defaultPrefix)
        {
            var t = new Toggle { text = Ja ? "マテリアルのプロパティにする" : "Expose as material property", value = data.exposed };
            t.AddToClassList("bn-prop");
            StopDrag(t);
            t.RegisterValueChangedCallback(e =>
            {
                gv.Record("Expose");
                data.exposed = e.newValue;
                if (data.exposed && string.IsNullOrEmpty(data.propertyName))
                    data.propertyName = gv.UniquePropertyName(defaultPrefix);
                gv.window.StructureChanged();
                schedule.Execute(Build);
            });
            propsBox.Add(t);
            if (!data.exposed) return;
            var pn = new TextField(Ja ? "プロパティ名" : "Property") { value = data.propertyName, isDelayed = true };
            CompactLabel(pn);
            StopDrag(pn);
            pn.AddToClassList("bn-prop");
            pn.RegisterValueChangedCallback(e =>
            {
                gv.Record("Property Name");
                var v = BNCompileContext.San(e.newValue ?? "");
                if (!v.StartsWith("_")) v = "_" + v;
                data.propertyName = v;
                pn.SetValueWithoutNotify(v);
                gv.window.StructureChanged();
            });
            propsBox.Add(pn);
            var lb = new TextField(Ja ? "表示名" : "Label") { value = data.label, isDelayed = true };
            CompactLabel(lb);
            StopDrag(lb);
            lb.AddToClassList("bn-prop");
            lb.RegisterValueChangedCallback(e =>
            {
                gv.Record("Label");
                data.label = e.newValue;
                title = string.IsNullOrEmpty(data.label) ? def.Label(Ja) : data.label;
                gv.window.StructureChanged();
            });
            propsBox.Add(lb);
        }

        void BuildValue()
        {
            var f = new FloatField { value = BNFormat.ParseF(data.GetProp("value", "0.5"), 0.5f) };
            f.AddToClassList("bn-prop");
            StopDrag(f);
            BNHalfWidth.Register(f);
            f.RegisterValueChangedCallback(e =>
            {
                gv.Record("Value");
                data.SetProp("value", BNFormat.F(e.newValue));
                gv.window.ValueChanged(data);
            });
            propsBox.Add(f);
            BuildExposeUI("_Value");
        }

        void BuildRGB()
        {
            var c = BNFormat.ParseArr(data.GetProp("color", "0.5,0.5,0.5,1"), 4, new[] { 0.5f, 0.5f, 0.5f, 1f });
            var f = new ColorField { showAlpha = true, hdr = true, value = new Color(c[0], c[1], c[2], c[3]) };
            f.style.height = 40;
            f.AddToClassList("bn-prop");
            StopDrag(f);
            f.RegisterValueChangedCallback(e =>
            {
                gv.Record("Color");
                var v = e.newValue;
                data.SetProp("color", BNFormat.Arr(v.r, v.g, v.b, v.a));
                gv.window.ValueChanged(data);
            });
            propsBox.Add(f);
            BuildExposeUI("_Color");
        }

        void BuildNormal()
        {
            var d = BNFormat.ParseArr(data.GetProp("direction", "0,0,1"), 3, new[] { 0f, 0f, 1f });
            var f = new Vector3Field { value = new Vector3(d[0], d[1], d[2]) };
            f.AddToClassList("bn-prop");
            StopDrag(f);
            BNHalfWidth.Register(f);
            f.RegisterValueChangedCallback(e =>
            {
                gv.Record("Normal");
                data.SetProp("direction", BNFormat.Arr(e.newValue.x, e.newValue.y, e.newValue.z));
                gv.window.ValueChanged(data);
            });
            propsBox.Add(f);
        }

        void BuildImage()
        {
            var of = new ObjectField { objectType = typeof(Texture2D), allowSceneObjects = false, value = data.texture };
            of.AddToClassList("bn-prop");
            StopDrag(of);
            of.RegisterValueChangedCallback(e =>
            {
                gv.Record("Image");
                data.texture = e.newValue as Texture;
                // ノーマルマップ / 非カラーのテクスチャは色空間を合わせる
                var info = BNTexInfo.Of(data.texture);
                if (info.valid && (info.isNormalMap || !info.sRGB)) data.SetProp("colorspace", "Non-Color");
                else if (info.valid) data.SetProp("colorspace", "sRGB");
                gv.window.TextureChanged(data);
                schedule.Execute(Build);
            });
            propsBox.Add(of);
            var pn = new TextField(Ja ? "プロパティ名" : "Property") { value = data.propertyName, isDelayed = true };
            CompactLabel(pn);
            StopDrag(pn);
            pn.AddToClassList("bn-prop");
            pn.tooltip = Ja ? "空欄なら自動（_ノードID_Image）" : "Empty = automatic";
            pn.RegisterValueChangedCallback(e =>
            {
                gv.Record("Property Name");
                var v = BNCompileContext.San(e.newValue ?? "");
                if (v.Length > 0 && !v.StartsWith("_")) v = "_" + v;
                data.propertyName = v;
                pn.SetValueWithoutNotify(v);
                gv.window.StructureChanged();
            });
            propsBox.Add(pn);
        }

        // ---- カラーランプ ------------------------------------------------------------
        int rampSel;

        void BuildRamp()
        {
            BNEmitters.EnsureRamp(data);
            var box = new IMGUIContainer(DrawRamp);
            box.AddToClassList("bn-ramp");
            StopDrag(box);
            propsBox.Add(box);
        }

        void DrawRamp()
        {
            BNHalfWidth.ConvertCurrentEvent();
            var stops = data.ramp;
            if (stops.Count == 0) BNEmitters.EnsureRamp(data);
            rampSel = Mathf.Clamp(rampSel, 0, stops.Count - 1);
            var e = Event.current;

            // ボタン列
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("+", EditorStyles.miniButtonLeft, GUILayout.Width(22)))
                {
                    gv.Record("Ramp Add");
                    var cur = stops[rampSel];
                    float pos = rampSel + 1 < stops.Count ? (cur.pos + stops[rampSel + 1].pos) * 0.5f : (rampSel > 0 ? (cur.pos + stops[rampSel - 1].pos) * 0.5f : 0.5f);
                    var col = EvalRamp(pos);
                    stops.Add(new BNRampStop { pos = pos, color = col });
                    SortRamp(stops.Count - 1);
                    gv.window.StructureChanged();
                }
                using (new EditorGUI.DisabledScope(stops.Count <= 1))
                    if (GUILayout.Button("-", EditorStyles.miniButtonRight, GUILayout.Width(22)))
                    {
                        gv.Record("Ramp Remove");
                        stops.RemoveAt(rampSel);
                        rampSel = Mathf.Max(0, rampSel - 1);
                        gv.window.StructureChanged();
                    }
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(Ja ? "反転" : "Flip", EditorStyles.miniButton, GUILayout.Width(40)))
                {
                    gv.Record("Ramp Flip");
                    foreach (var s in stops) s.pos = 1f - s.pos;
                    SortRamp(rampSel);
                    rampSel = stops.Count - 1 - rampSel;
                    gv.window.ValueChanged(data);
                }
            }

            // グラデーション
            var r = GUILayoutUtility.GetRect(10, 22, GUILayout.ExpandWidth(true));
            if (e.type == EventType.Repaint)
            {
                int steps = Mathf.Max(2, (int)r.width / 2);
                for (int i = 0; i < steps; i++)
                {
                    float t0 = i / (float)steps;
                    var c = EvalRamp(t0 + 0.5f / steps).gamma;
                    c.a = 1f;
                    EditorGUI.DrawRect(new Rect(r.x + r.width * t0, r.y, r.width / steps + 1, r.height), c);
                }
            }
            var mr = new Rect(r.x, r.yMax, r.width, 10);
            GUILayoutUtility.GetRect(10, 10);
            for (int i = 0; i < stops.Count; i++)
            {
                float x = r.x + stops[i].pos * r.width;
                var mk = new Rect(x - 4, mr.y, 8, 10);
                if (e.type == EventType.Repaint)
                {
                    EditorGUI.DrawRect(mk, i == rampSel ? Color.white : new Color(0.1f, 0.1f, 0.1f));
                    EditorGUI.DrawRect(new Rect(mk.x + 1, mk.y + 1, mk.width - 2, mk.height - 2), stops[i].color.gamma);
                }
            }
            int id = GUIUtility.GetControlID(FocusType.Passive);
            var hit = new Rect(r.x - 4, r.y, r.width + 8, r.height + 10);
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown:
                    if (hit.Contains(e.mousePosition) && e.button == 0)
                    {
                        int best = -1; float bd = 8f;
                        for (int i = 0; i < stops.Count; i++)
                        {
                            float d = Mathf.Abs(r.x + stops[i].pos * r.width - e.mousePosition.x);
                            if (d < bd) { bd = d; best = i; }
                        }
                        if (best >= 0) rampSel = best;
                        else if (e.mousePosition.y >= mr.y)
                        {
                            gv.Record("Ramp Add");
                            float pos = Mathf.Clamp01((e.mousePosition.x - r.x) / r.width);
                            stops.Add(new BNRampStop { pos = pos, color = EvalRamp(pos) });
                            SortRamp(stops.Count - 1);
                            gv.window.StructureChanged();
                        }
                        GUIUtility.hotControl = id;
                        gv.Record("Ramp Move");
                        e.Use();
                    }
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl == id)
                    {
                        stops[rampSel].pos = Mathf.Clamp01((e.mousePosition.x - r.x) / r.width);
                        SortRamp(rampSel);
                        gv.window.ValueChanged(data);
                        e.Use();
                    }
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl == id) { GUIUtility.hotControl = 0; e.Use(); }
                    break;
            }

            // 選択中のストップ
            var st = stops[rampSel];
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginChangeCheck();
                EditorGUIUtility.labelWidth = 34;
                float np = EditorGUILayout.FloatField(Ja ? "位置" : "Pos", st.pos, GUILayout.MinWidth(60));
                var nc = EditorGUILayout.ColorField(GUIContent.none, st.color, true, true, true, GUILayout.MinWidth(50));
                EditorGUIUtility.labelWidth = 0;
                if (EditorGUI.EndChangeCheck())
                {
                    gv.Record("Ramp Stop");
                    st.pos = Mathf.Clamp01(np);
                    st.color = nc;
                    SortRamp(rampSel);
                    gv.window.ValueChanged(data);
                }
            }
        }

        void SortRamp(int selected)
        {
            var sel = data.ramp[Mathf.Clamp(selected, 0, data.ramp.Count - 1)];
            data.ramp.Sort((a, b) => a.pos.CompareTo(b.pos));
            rampSel = data.ramp.IndexOf(sel);
        }

        /// UI 表示用のカラーランプ評価（リニア。BKE_colorband_evaluate と同じ）
        Color EvalRamp(float t)
        {
            var s = data.ramp;
            if (s.Count == 0) return Color.black;
            if (s.Count == 1) return s[0].color;
            var interp = data.GetProp("interpolation", "LINEAR");
            t = Mathf.Clamp01(t);
            bool spline = interp == "B_SPLINE" || interp == "CARDINAL";
            if (!spline && t <= s[0].pos) return s[0].color;
            int a = 0;
            while (a < s.Count && s[a].pos <= t) a++;
            if (!spline && a == s.Count) return s[s.Count - 1].color;
            if (interp == "CONSTANT") return s[a - 1].color;
            Color c1, c2; float p1, p2;
            if (a == s.Count) { c2 = s[a - 1].color; p2 = s[a - 1].pos; c1 = c2; p1 = 1f; }
            else if (a == 0) { c1 = s[0].color; p1 = s[0].pos; c2 = c1; p2 = 0f; }
            else { c1 = s[a].color; p1 = s[a].pos; c2 = s[a - 1].color; p2 = s[a - 1].pos; }
            float fac = p2 != p1 ? (t - p1) / (p2 - p1) : (a != s.Count ? 0f : 1f);
            if (spline)
            {
                var c0 = a >= s.Count - 1 ? c1 : s[a + 1].color;
                var c3 = a < 2 ? c2 : s[a - 2].color;
                fac = Mathf.Clamp01(fac);
                float t2 = fac * fac, t3 = t2 * fac;
                float w0, w1, w2, w3;
                if (interp == "CARDINAL")
                {
                    const float fc = 0.71f;
                    w0 = -fc * t3 + 2f * fc * t2 - fc * fac;
                    w1 = (2f - fc) * t3 + (fc - 3f) * t2 + 1f;
                    w2 = (fc - 2f) * t3 + (3f - 2f * fc) * t2 + fc * fac;
                    w3 = fc * t3 - fc * t2;
                }
                else
                {
                    w0 = -t3 / 6f + 0.5f * t2 - 0.5f * fac + 1f / 6f;
                    w1 = 0.5f * t3 - t2 + 2f / 3f;
                    w2 = -0.5f * t3 + 0.5f * t2 + 0.5f * fac + 1f / 6f;
                    w3 = t3 / 6f;
                }
                var r = w3 * c3 + w2 * c2 + w1 * c1 + w0 * c0;
                return new Color(Mathf.Clamp01(r.r), Mathf.Clamp01(r.g), Mathf.Clamp01(r.b), Mathf.Clamp01(r.a));
            }
            if (interp == "EASE") fac = fac * fac * (3f - 2f * fac);
            return (1f - fac) * c1 + fac * c2;
        }

        // ---- 右クリックメニュー --------------------------------------------------------------
        public override void BuildContextualMenu(ContextualMenuPopulateEvent evt)
        {
            if (def != null && def.type == "ShaderNodeOutputMaterial")
            {
                evt.menu.AppendAction(Ja ? "アクティブな出力にする" : "Make Active Output", a =>
                {
                    gv.Record("Active Output");
                    foreach (var n in gv.graph.nodes.Where(x => x.type == "ShaderNodeOutputMaterial")) n.SetProp("is_active_output", "0");
                    data.SetProp("is_active_output", "1");
                    gv.RefreshActiveOutputs();
                    gv.window.StructureChanged();
                });
            }
            if (def != null && (def.special == "value" || def.special == "rgb"))
            {
                evt.menu.AppendAction((Ja ? "マテリアルのプロパティにする" : "Expose as material property"), a =>
                {
                    gv.Record("Expose");
                    data.exposed = !data.exposed;
                    if (data.exposed && string.IsNullOrEmpty(data.propertyName))
                        data.propertyName = gv.UniquePropertyName(def.special == "value" ? "_Value" : "_Color");
                    gv.window.StructureChanged();
                    Build();
                }, data.exposed ? DropdownMenuAction.Status.Checked : DropdownMenuAction.Status.Normal);
            }
            evt.menu.AppendAction(Ja ? "ノードの名前を変更..." : "Rename Node...", a => gv.RenameNode(this));
            evt.menu.AppendSeparator();
            base.BuildContextualMenu(evt);
        }

        public void RefreshActiveMarker()
        {
            bool active = def != null && def.type == "ShaderNodeOutputMaterial" && BNShaderGen.ActiveOutput(gv.graph) == data;
            EnableInClassList("bn-active-output", active);
        }
    }
}
