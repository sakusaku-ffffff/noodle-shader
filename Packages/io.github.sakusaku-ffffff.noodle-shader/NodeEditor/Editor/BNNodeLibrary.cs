// Noodle Shader — ノード定義（Blender 5.x のシェーダーノードに合わせたソケット・初期値・列挙）
using System;
using System.Collections.Generic;
using System.Linq;

namespace NoodleShader.NodeEditor
{
    public enum BNType { Float, Vector, Color, Shader }
    public enum BNCategory { Input, Shader, Texture, Color, Vector, Converter, Output, Layout, Unity, LilToon }
    public enum BNPropKind { Enum, Bool, Int, Float, String }

    public class BNSocketDef
    {
        public string id, en, ja;
        public BNType type;
        public float[] def;
        public float min = -10000f, max = 10000f;
        public bool factor;              // 0-1 のスライダー
        public string implicitDefault;   // 値欄なし（未接続時は UV / 法線などを使う）
        public string panel;             // 折りたたみパネル名（Principled など）
        public bool HideValue => implicitDefault != null || type == BNType.Shader;
    }

    public class BNEnumItem
    {
        public string id, en, ja;
        public BNEnumItem(string id, string en, string ja) { this.id = id; this.en = en; this.ja = ja; }
    }

    public class BNPropDef
    {
        public string id, en, ja;
        public BNPropKind kind;
        public List<BNEnumItem> items = new List<BNEnumItem>();
        public string def;
        public float min = -10000f, max = 10000f;
    }

    public class BNNodeDef
    {
        public string type, en, ja;
        public BNCategory cat;
        public float width = 150f;
        public List<BNSocketDef> inputs = new List<BNSocketDef>();
        public List<BNSocketDef> outputs = new List<BNSocketDef>();
        public List<BNPropDef> props = new List<BNPropDef>();
        public Func<BNNodeData, string, bool> inputEnabled;
        public Func<BNNodeData, string, bool> outputEnabled;
        public Func<BNNodeData, string, bool> propVisible;
        public Func<BNNodeData, string, string> inputLabel;    // 英語名の差し替え（null なら既定）
        public Func<BNNodeData, string, string> outputLabel;
        public Action<BNFunc, BNNodeData> emit;
        public string special;       // "value" "rgb" "image" "ramp" "normal" "reroute"
        public bool hidden;          // 追加メニューに出さない

        public BNNodeDef In(string id, BNType t, float[] def = null, string en = null, string ja = null,
                            float min = -10000f, float max = 10000f, bool factor = false, string implicitDefault = null, string panel = null)
        {
            inputs.Add(new BNSocketDef { id = id, en = en ?? id, ja = ja ?? BNLabels.Ja(en ?? id), type = t, def = def ?? DefaultFor(t),
                min = min, max = max, factor = factor, implicitDefault = implicitDefault, panel = panel });
            return this;
        }
        public BNNodeDef Out(string id, BNType t, string en = null, string ja = null)
        {
            outputs.Add(new BNSocketDef { id = id, en = en ?? id, ja = ja ?? BNLabels.Ja(en ?? id), type = t, def = DefaultFor(t) });
            return this;
        }
        public BNNodeDef Enum(string id, string en, string def, params BNEnumItem[] items)
        {
            props.Add(new BNPropDef { id = id, en = en, ja = BNLabels.Ja(en), kind = BNPropKind.Enum, def = def, items = items.ToList() });
            return this;
        }
        public BNNodeDef Bool(string id, string en, bool def)
        {
            props.Add(new BNPropDef { id = id, en = en, ja = BNLabels.Ja(en), kind = BNPropKind.Bool, def = def ? "1" : "0" });
            return this;
        }
        public BNNodeDef Int(string id, string en, int def, int min, int max)
        {
            props.Add(new BNPropDef { id = id, en = en, ja = BNLabels.Ja(en), kind = BNPropKind.Int, def = BNFormat.I(def), min = min, max = max });
            return this;
        }
        public BNNodeDef Float(string id, string en, float def, float min, float max)
        {
            props.Add(new BNPropDef { id = id, en = en, ja = BNLabels.Ja(en), kind = BNPropKind.Float, def = BNFormat.F(def), min = min, max = max });
            return this;
        }

        public BNNodeDef Str(string id, string en, string ja, string def)
        {
            props.Add(new BNPropDef { id = id, en = en, ja = ja, kind = BNPropKind.String, def = def });
            return this;
        }

        public BNSocketDef Input(string id) => inputs.FirstOrDefault(s => s.id == id);
        public BNSocketDef Output(string id) => outputs.FirstOrDefault(s => s.id == id);
        public BNPropDef Prop(string id) => props.FirstOrDefault(p => p.id == id);

        public bool IsInputEnabled(BNNodeData n, string id) => inputEnabled == null || inputEnabled(n, id);
        public bool IsOutputEnabled(BNNodeData n, string id) => outputEnabled == null || outputEnabled(n, id);
        public bool IsPropVisible(BNNodeData n, string id) => propVisible == null || propVisible(n, id);

        public string Label(bool ja) => ja ? this.ja : en;

        public string InputLabel(BNNodeData n, BNSocketDef s, bool ja)
        {
            var en = inputLabel?.Invoke(n, s.id);
            if (en == null) return ja ? s.ja : s.en;
            return ja ? BNLabels.Ja(en) : en;
        }
        public string OutputLabel(BNNodeData n, BNSocketDef s, bool ja)
        {
            var en = outputLabel?.Invoke(n, s.id);
            if (en == null) return ja ? s.ja : s.en;
            return ja ? BNLabels.Ja(en) : en;
        }

        public static float[] DefaultFor(BNType t)
        {
            switch (t)
            {
                case BNType.Vector: return new[] { 0f, 0f, 0f };
                case BNType.Color: return new[] { 0f, 0f, 0f, 1f };
                default: return new[] { 0f };
            }
        }
    }

    public static class BNLang
    {
        public static bool Ja = true;
    }

    /// 英語 → 日本語（Blender 5.x の日本語 UI に合わせる）
    public static class BNLabels
    {
        static readonly Dictionary<string, string> map = new Dictionary<string, string>
        {
            // ソケット・共通
            {"Value","値"},{"Vector","ベクトル"},{"Color","カラー"},{"Fac","係数"},{"Factor","係数"},{"Alpha","アルファ"},
            {"Normal","ノーマル"},{"Tangent","タンジェント"},{"Strength","強さ"},{"Scale","スケール"},{"Roughness","粗さ"},
            {"Shader","シェーダー"},{"BSDF","BSDF"},{"Emission","放射"},{"Result","結果"},{"Distance","距離"},
            {"Base Color","ベースカラー"},{"Metallic","メタリック"},{"IOR","IOR"},{"Weight","ウェイト"},
            {"Diffuse Roughness","ディフューズ粗さ"},{"Subsurface Weight","ウェイト"},{"Subsurface Radius","半径"},
            {"Subsurface Scale","スケール"},{"Subsurface IOR","IOR"},{"Subsurface Anisotropy","異方性"},
            {"Specular IOR Level","IORレベル"},{"Specular Tint","色合い"},{"Anisotropic","異方性"},
            {"Anisotropic Rotation","異方性の回転"},{"Transmission Weight","ウェイト"},{"Coat Weight","ウェイト"},
            {"Coat Roughness","粗さ"},{"Coat IOR","IOR"},{"Coat Tint","色合い"},{"Coat Normal","ノーマル"},
            {"Sheen Weight","ウェイト"},{"Sheen Roughness","粗さ"},{"Sheen Tint","色合い"},{"Emission Color","カラー"},
            {"Emission Strength","強さ"},{"Thin Film Thickness","厚み"},{"Thin Film IOR","IOR"},
            {"Subsurface","サブサーフェス"},{"Specular","スペキュラー"},{"Transmission","伝播"},{"Coat","コート"},
            {"Sheen","シーン"},{"Thin Film","薄膜"},
            {"Edge Tint","エッジの色合い"},{"Extinction","消衰"},{"Anisotropy","異方性"},{"Rotation","回転"},
            {"Generated","生成"},{"UV","UV"},{"Object","オブジェクト"},{"Camera","カメラ"},{"Window","ウィンドウ"},
            {"Reflection","反射"},{"Position","位置"},{"Incoming","入射"},
            
            {"Blend","ブレンド"},{"Fresnel","フレネル"},{"View Vector","ビューベクトル"},
            {"Location","位置"},{"Object Index","オブジェクトインデックス"},
            {"Material Index","マテリアルインデックス"},{"Random","ランダム"},{"W","W"},
            {"Lacunarity","空隙性"},{"Offset","オフセット"},{"Gain","ゲイン"},{"Distortion","歪み"},{"Smoothness","スムーズさ"},
            {"Exponent","指数"},{"Randomness","ランダムさ"},{"Radius","半径"},{"Color1","カラー1"},{"Color2","カラー2"},
            {"Detail Scale","細部のスケール"},{"Detail Roughness","細部の粗さ"},{"Phase Offset","位相オフセット"},
            {"Mortar","モルタル"},{"Mortar Size","モルタルサイズ"},{"Bias","バイアス"},
            {"A","A"},{"B","B"},{"Hue","色相"},{"Saturation","彩度"},
            {"Contrast","コントラスト"},{"Gamma","ガンマ"},{"Height","高さ"},{"Filter Width","フィルター幅"},
            {"Center","中心"},{"Angle","角度"},{"Dot","内積"},
            {"Min","最小"},{"Max","最大"},
            {"X","X"},{"Y","Y"},{"Z","Z"},{"Red","赤"},{"Green","緑"},{"Blue","青"},{"Lightness","明度"},
            {"Val","値"},{"Temperature","温度"},{"Surface","サーフェス"},{"Volume","ボリューム"},{"Displacement","ディスプレイスメント"},
            {"Width","幅"},{"Input","入力"},{"Output","出力"},{"Base","底"},{"Multiplier","乗数"},
            {"Addend","加数"},{"Threshold","しきい値"},{"Epsilon","イプシロン"},{"Increment","増分"},{"Degrees","度"},
            {"Radians","ラジアン"},{"Incident","入射"},{"Reference","参照"},{"Seconds","秒"},{"Sine","サイン"},{"Cosine","コサイン"},
            {"Direction","方向"},{"Shadow","影"},{"Ambient","環境光"},
            {"Density","密度"},{"Absorption Color","吸収カラー"},{"Blackbody Intensity","黒体の強度"},{"Blackbody Tint","黒体の色合い"},
            {"AO","AO"},{"Samples","サンプル数"},{"Inside","内側"},{"Only Local","ローカルのみ"},
            {"Is Camera Ray","カメラのレイか"},{"Is Shadow Ray","影のレイか"},{"Is Diffuse Ray","ディフューズのレイか"},
            {"Is Glossy Ray","光沢のレイか"},{"Is Singular Ray","特異レイか"},{"Is Reflection Ray","反射のレイか"},
            {"Is Transmission Ray","伝播のレイか"},{"Is Volume Scatter Ray","ボリューム散乱のレイか"},{"Ray Length","レイの長さ"},
            {"Ray Depth","レイの深度"},{"Diffuse Depth","ディフューズの深度"},{"Glossy Depth","光沢の深度"},
            {"Transparent Depth","透過の深度"},{"Transmission Depth","伝播の深度"},
            {"Edge Wobble","エッジの揺らぎ"},{"Edge Blend","エッジのブレンド"},{"Blend Scale","ブレンドのスケール"},
            {"Hide Seams","継ぎ目を隠す"},{"Seed","シード"},{"Colour Per Cell","セルごとの色"},
            {"Cell Size","セルの大きさ"},{"Divisions X","分割数 X"},{"Divisions Y","分割数 Y"},
            // プロパティ
            {"Factor Mode","係数モード"},{"Blending Mode","ブレンドモード"},
            {"Clamp Factor","係数を制限"},{"Clamp Result","結果を制限"},{"Interpolation","補間"},{"Projection","投影"},
            {"Type","タイプ"},{"Normalize","正規化"},
            {"Space","空間"},{"Invert","反転"},{"Mode","モード"},{"Distribution","分布"},
            {"Wave Type","波のタイプ"},
            {"Rings Direction","リングの方向"},
            {"Squash","押しつぶし"},{"UV Map","UVマップ"},{"Convert From","変換元"},
            {"Convert To","変換先"},{"Fresnel Type","フレネルタイプ"},{"Color Space","カラースペース"},
            {"Specular AO","鏡面 AO"},{"Extend","延長"},{"Source","入力元"},{"Name","名前"},
            
        };
        public static string Ja(string en)
        {
            if (en == null) return null;
            if (map.TryGetValue(en, out var j)) return j;
            if (BNSpecData.Words.TryGetValue(en, out j)) return j;
            return en;
        }
        public static string JaItem(string en)
        {
            if (en == null) return null;
            if (BNSpecData.ItemWords.TryGetValue(en, out var j)) return j;
            return Ja(en);
        }
    }

    public static class BNLibrary
    {
        static Dictionary<string, BNNodeDef> defs;
        public static IEnumerable<BNNodeDef> All { get { Ensure(); return defs.Values; } }
        public static BNNodeDef Get(string type) { Ensure(); return defs.TryGetValue(type, out var d) ? d : null; }

        static float[] F(float v) => new[] { v };
        static float[] V(float x, float y, float z) => new[] { x, y, z };
        static float[] C(float r, float g, float b, float a = 1f) => new[] { r, g, b, a };
        static BNEnumItem E(string id, string en, string ja) => new BNEnumItem(id, en, ja);

        public static readonly string[] MathOps = {
            "ADD","SUBTRACT","MULTIPLY","DIVIDE","MULTIPLY_ADD","POWER","LOGARITHM","SQRT","INVERSE_SQRT","ABSOLUTE","EXPONENT",
            "MINIMUM","MAXIMUM","LESS_THAN","GREATER_THAN","SIGN","COMPARE","SMOOTH_MIN","SMOOTH_MAX","ROUND","FLOOR","CEIL","TRUNC",
            "FRACT","MODULO","FLOORED_MODULO","WRAP","SNAP","PINGPONG","SINE","COSINE","TANGENT","ARCSINE","ARCCOSINE","ARCTANGENT",
            "ARCTAN2","SINH","COSH","TANH","RADIANS","DEGREES" };
        public static readonly string[] VMathOps = {
            "ADD","SUBTRACT","MULTIPLY","DIVIDE","MULTIPLY_ADD","CROSS_PRODUCT","PROJECT","REFLECT","REFRACT","FACEFORWARD","DOT_PRODUCT",
            "DISTANCE","LENGTH","SCALE","NORMALIZE","SNAP","FLOOR","CEIL","MODULO","FRACTION","ABSOLUTE","MINIMUM","MAXIMUM","WRAP",
            "SINE","COSINE","TANGENT","POWER","SIGN","ROUND" };
        public static readonly string[] BlendModes = {
            "MIX","ADD","MULTIPLY","SUBTRACT","SCREEN","DIVIDE","DIFFERENCE","DARKEN","LIGHTEN","OVERLAY","DODGE","BURN","HUE",
            "SATURATION","VALUE","COLOR","SOFT_LIGHT","LINEAR_LIGHT","EXCLUSION" };

        static readonly HashSet<string> MathUnary = new HashSet<string> { "SQRT","INVERSE_SQRT","ABSOLUTE","EXPONENT","SIGN","ROUND","FLOOR",
            "CEIL","TRUNC","FRACT","SINE","COSINE","TANGENT","ARCSINE","ARCCOSINE","ARCTANGENT","SINH","COSH","TANH","RADIANS","DEGREES" };
        static readonly HashSet<string> MathTernary = new HashSet<string> { "MULTIPLY_ADD","COMPARE","SMOOTH_MIN","SMOOTH_MAX","WRAP" };
        static readonly HashSet<string> VMathUnary = new HashSet<string> { "NORMALIZE","LENGTH","FLOOR","CEIL","FRACTION","ABSOLUTE","SINE",
            "COSINE","TANGENT","SIGN","SCALE","ROUND" };
        static readonly HashSet<string> VMathTernary = new HashSet<string> { "MULTIPLY_ADD","FACEFORWARD","WRAP" };
        static readonly HashSet<string> VMathValue = new HashSet<string> { "DOT_PRODUCT","DISTANCE","LENGTH" };

        static BNNodeDef Def(string type, string en, string ja, BNCategory cat, float width = 150f)
        {
            var d = new BNNodeDef { type = type, en = en, ja = ja, cat = cat, width = width };
            defs[type] = d;
            return d;
        }

        static void Ensure()
        {
            if (defs != null) return;
            defs = new Dictionary<string, BNNodeDef>();
            BuildInput();
            BuildShader();
            BuildBExtras();
            BuildTexture();
            BuildColor();
            BuildVector();
            BuildConverter();
            BuildOutput();
            ApplySpec();
            BNEmitters.Attach(defs);
            BNLilNodes.Register();   // lilToon の関数を呼ぶノード（LilToon/BNLilNodes.cs）
        }

        /// ほかのファイルで作ったノード定義を登録する（lilToon のノードなど）
        internal static void RegisterExternal(BNNodeDef d) => defs[d.type] = d;

        // Blender から抽出した表示名・日本語訳・列挙の並びを反映する
        static void ApplySpec()
        {
            foreach (var d in defs.Values)
            {
                if (BNSpecData.Nodes.TryGetValue(d.type, out var nn)) { d.en = nn[0]; d.ja = nn[1]; }
                foreach (var s in d.inputs)
                    if (BNSpecData.Sockets.TryGetValue(d.type + "|in|" + s.id, out var sn)) { s.en = sn[0]; s.ja = sn[1]; }
                foreach (var s in d.outputs)
                    if (BNSpecData.Sockets.TryGetValue(d.type + "|out|" + s.id, out var sn)) { s.en = sn[0]; s.ja = sn[1]; }
                foreach (var p in d.props)
                {
                    if (BNSpecData.Props.TryGetValue(d.type + "|" + p.id, out var pn)) { p.en = pn[0]; p.ja = pn[1]; }
                    foreach (var it in p.items)
                        if (BNSpecData.Items.TryGetValue(d.type + "|" + p.id + "|" + it.id, out var inn)) { it.en = inn[0]; it.ja = inn[1]; }
                    if (BNSpecData.Order.TryGetValue(d.type + "|" + p.id, out var order))
                    {
                        var sorted = new List<BNEnumItem>();
                        foreach (var id in order) { var it = p.items.FirstOrDefault(x => x.id == id); if (it != null) sorted.Add(it); }
                        foreach (var it in p.items) if (!sorted.Contains(it)) sorted.Add(it);
                        p.items = sorted;
                    }
                }
            }
        }

        // ------------------------------------------------------------------ 入力
        static void BuildInput()
        {
            Def("ShaderNodeTexCoord", "Texture Coordinate", "テクスチャ座標", BNCategory.Input)
                .Out("Generated", BNType.Vector).Out("Normal", BNType.Vector).Out("UV", BNType.Vector).Out("Object", BNType.Vector)
                .Out("Camera", BNType.Vector).Out("Window", BNType.Vector).Out("Reflection", BNType.Vector);

            Def("ShaderNodeUVMap", "UV Map", "UVマップ", BNCategory.Input)
                .Enum("uv_map", "UV Map", "UV0", E("UV0", "UV0 (UVMap)", "UV0 (UVMap)"), E("UV1", "UV1", "UV1"), E("UV2", "UV2", "UV2"), E("UV3", "UV3", "UV3"))
                .Out("UV", BNType.Vector);

            // color_space は Unity 拡張: 頂点カラーに塗った・ベイクしたマスクをそのままの値で使う
            var vc = Def("ShaderNodeVertexColor", "Color Attribute", "カラー属性", BNCategory.Input)
                .Out("Color", BNType.Color).Out("Alpha", BNType.Float);
            vc.props.Add(new BNPropDef { id = "color_space", en = "Color Space", ja = "色空間", kind = BNPropKind.Enum, def = "SRGB",
                items = { E("SRGB", "sRGB → Linear", "sRGB → リニア"), E("RAW", "Raw (as stored)", "そのまま (RAW)") } });

            // pointiness_* は Unity 拡張: Blender で曲率をカラー属性 / UV にベイクしておいて読む
            var geo = Def("ShaderNodeNewGeometry", "Geometry", "ジオメトリ", BNCategory.Input)
                .Out("Position", BNType.Vector).Out("Normal", BNType.Vector).Out("Tangent", BNType.Vector).Out("True Normal", BNType.Vector)
                .Out("Incoming", BNType.Vector).Out("Parametric", BNType.Vector).Out("Backfacing", BNType.Float)
                .Out("Pointiness", BNType.Float).Out("Random Per Island", BNType.Float);
            geo.props.Add(new BNPropDef { id = "pointiness_source", en = "Pointiness Source", ja = "凸部分の入力元", kind = BNPropKind.Enum, def = "CONSTANT",
                items = { E("CONSTANT", "Constant 0.5", "0.5 固定"), E("VCOL_R", "Color Attribute R", "カラー属性 R"), E("VCOL_G", "Color Attribute G", "カラー属性 G"),
                          E("VCOL_B", "Color Attribute B", "カラー属性 B"), E("VCOL_A", "Color Attribute A", "カラー属性 A"),
                          E("UV2_X", "UV2 X", "UV2 X"), E("UV2_Y", "UV2 Y", "UV2 Y"), E("UV3_X", "UV3 X", "UV3 X"), E("UV3_Y", "UV3 Y", "UV3 Y") } });
            geo.props.Add(new BNPropDef { id = "pointiness_scale", en = "Pointiness Scale", ja = "凸部分のスケール", kind = BNPropKind.Float, def = "1", min = -100, max = 100 });
            geo.props.Add(new BNPropDef { id = "pointiness_bias", en = "Pointiness Bias", ja = "凸部分のバイアス", kind = BNPropKind.Float, def = "0", min = -1, max = 1 });
            geo.propVisible = (n, id) => !id.StartsWith("pointiness_") || id == "pointiness_source" || n.GetProp("pointiness_source", "CONSTANT") != "CONSTANT";

            var attr = Def("ShaderNodeAttribute", "Attribute", "属性", BNCategory.Input)
                .Enum("attribute_type", "Type", "GEOMETRY", E("GEOMETRY", "Geometry", "ジオメトリ"), E("OBJECT", "Object", "オブジェクト"),
                      E("INSTANCER", "Instancer", "インスタンサー"), E("VIEW_LAYER", "View Layer", "ビューレイヤー"))
                .Str("attribute_name", "Name", "名前", "")
                .Out("Color", BNType.Color).Out("Vector", BNType.Vector).Out("Fac", BNType.Float).Out("Alpha", BNType.Float);
            attr.width = 170f;

            Def("ShaderNodeLightPath", "Light Path", "ライトパス", BNCategory.Input)
                .Out("Is Camera Ray", BNType.Float).Out("Is Shadow Ray", BNType.Float).Out("Is Diffuse Ray", BNType.Float)
                .Out("Is Glossy Ray", BNType.Float).Out("Is Singular Ray", BNType.Float).Out("Is Reflection Ray", BNType.Float)
                .Out("Is Transmission Ray", BNType.Float).Out("Is Volume Scatter Ray", BNType.Float).Out("Ray Length", BNType.Float)
                .Out("Ray Depth", BNType.Float).Out("Diffuse Depth", BNType.Float).Out("Glossy Depth", BNType.Float)
                .Out("Transparent Depth", BNType.Float).Out("Transmission Depth", BNType.Float);

            Def("ShaderNodeAmbientOcclusion", "Ambient Occlusion", "アンビエントオクルージョン", BNCategory.Input)
                .Int("samples", "Samples", 16, 1, 128).Bool("inside", "Inside", false).Bool("only_local", "Only Local", false)
                .In("Color", BNType.Color, C(1f, 1f, 1f))
                .In("Distance", BNType.Float, F(1f), min: 0, max: 1000)
                .In("Normal", BNType.Vector, implicitDefault: "N")
                .Out("Color", BNType.Color).Out("AO", BNType.Float);

            Def("ShaderNodeBevel", "Bevel", "ベベル", BNCategory.Input)
                .Int("samples", "Samples", 4, 2, 128)
                .In("Radius", BNType.Float, F(0.05f), min: 0, max: 1000)
                .In("Normal", BNType.Vector, implicitDefault: "N")
                .Out("Normal", BNType.Vector);

            Def("ShaderNodeLayerWeight", "Layer Weight", "レイヤーウェイト", BNCategory.Input)
                .In("Blend", BNType.Float, F(0.5f), min: 0, max: 1, factor: true)
                .In("Normal", BNType.Vector, implicitDefault: "N")
                .Out("Fresnel", BNType.Float).Out("Facing", BNType.Float);

            Def("ShaderNodeFresnel", "Fresnel", "フレネル", BNCategory.Input)
                .In("IOR", BNType.Float, F(1.5f), min: 0, max: 1000)
                .In("Normal", BNType.Vector, implicitDefault: "N")
                .Out("Fac", BNType.Float);

            Def("ShaderNodeCameraData", "Camera Data", "カメラデータ", BNCategory.Input)
                .Out("View Vector", BNType.Vector).Out("View Z Depth", BNType.Float).Out("View Distance", BNType.Float);

            // random_source は Unity 拡張（Blender のオブジェクト名のハッシュの代わり）
            var oi = Def("ShaderNodeObjectInfo", "Object Info", "オブジェクト情報", BNCategory.Input)
                .Out("Location", BNType.Vector).Out("Color", BNType.Color).Out("Alpha", BNType.Float)
                .Out("Object Index", BNType.Float).Out("Material Index", BNType.Float).Out("Random", BNType.Float);
            oi.props.Add(new BNPropDef { id = "random_source", en = "Random Source", ja = "ランダムの元", kind = BNPropKind.Enum, def = "ORIGIN",
                items = { E("ORIGIN", "Object Origin Hash", "オブジェクト原点のハッシュ"), E("PROPERTY", "Material Property", "マテリアルのプロパティ") } });

            var v = Def("ShaderNodeValue", "Value", "値", BNCategory.Input, 140f).Out("Value", BNType.Float);
            v.special = "value";
            var rgb = Def("ShaderNodeRGB", "Color", "カラー", BNCategory.Input, 160f).Out("Color", BNType.Color);
            rgb.special = "rgb";

            // Unity 拡張
            Def("BNSceneDepth", "Scene Depth", "シーン深度", BNCategory.Unity, 160f)
                .In("Distance", BNType.Float, F(1f), en: "Fade Distance", ja: "フェードの距離", min: 0, max: 10000)
                .Out("Scene Depth", BNType.Float, ja: "シーンの深度").Out("Surface Depth", BNType.Float, ja: "表面の深度")
                .Out("Thickness", BNType.Float, ja: "厚み").Out("Depth Fade", BNType.Float, ja: "深度フェード");
            Def("BNPlanarReflection", "Planar Reflection", "平面反射", BNCategory.Unity, 180f)
                .Enum("source", "Source", "BLENDERPORT", E("BLENDERPORT", "Noodle Shader (_BN_PlanarReflTex)", "Noodle Shader (_BN_PlanarReflTex)"),
                      E("VRC_MIRROR", "VRChat Mirror (_ReflectionTex0/1)", "VRChat ミラー (_ReflectionTex0/1)"))
                .In("Normal", BNType.Vector, implicitDefault: "N")
                .In("Distortion", BNType.Float, F(0.05f), ja: "歪み", min: 0, max: 10)
                .In("Blur", BNType.Float, F(0f), ja: "ぼかし（ミップ）", min: 0, max: 12)
                .Out("Color", BNType.Color);
            Def("BNTime", "Time", "時間", BNCategory.Unity)
                .Out("Seconds", BNType.Float).Out("Sine", BNType.Float).Out("Cosine", BNType.Float);
            Def("BNLightInfo", "Light Info", "ライト情報", BNCategory.Unity)
                .Out("Direction", BNType.Vector).Out("Color", BNType.Color).Out("Shadow", BNType.Float).Out("Ambient", BNType.Color);
        }

        // ------------------------------------------------------------------ シェーダー
        static void BuildShader()
        {
            var p = Def("ShaderNodeBsdfPrincipled", "Principled BSDF", "プリンシプルBSDF", BNCategory.Shader, 240f)
                .Enum("distribution", "Distribution", "MULTI_GGX", E("GGX", "GGX", "GGX"), E("MULTI_GGX", "Multiscatter GGX", "マルチスキャッターGGX"))
                .Enum("subsurface_method", "Subsurface Method", "RANDOM_WALK", E("BURLEY", "Christensen-Burley", "Christensen-Burley"),
                      E("RANDOM_WALK", "Random Walk", "ランダムウォーク"), E("RANDOM_WALK_SKIN", "Random Walk (Skin)", "ランダムウォーク（肌）"))
                .In("Base Color", BNType.Color, C(0.8f, 0.8f, 0.8f))
                .In("Metallic", BNType.Float, F(0f), min: 0, max: 1, factor: true)
                .In("Roughness", BNType.Float, F(0.5f), min: 0, max: 1, factor: true)
                .In("IOR", BNType.Float, F(1.5f), min: 1, max: 1000)
                .In("Alpha", BNType.Float, F(1f), min: 0, max: 1, factor: true)
                .In("Normal", BNType.Vector, implicitDefault: "N")
                .In("Diffuse Roughness", BNType.Float, F(0f), min: 0, max: 1, factor: true, panel: "Diffuse")
                .In("Subsurface Weight", BNType.Float, F(0f), min: 0, max: 1, factor: true, panel: "Subsurface")
                .In("Subsurface Radius", BNType.Vector, V(1f, 0.2f, 0.1f), panel: "Subsurface")
                .In("Subsurface Scale", BNType.Float, F(0.05f), min: 0, panel: "Subsurface")
                .In("Subsurface IOR", BNType.Float, F(1.4f), min: 1.01f, max: 3.8f, panel: "Subsurface")
                .In("Subsurface Anisotropy", BNType.Float, F(0f), min: 0, max: 1, factor: true, panel: "Subsurface")
                .In("Specular IOR Level", BNType.Float, F(0.5f), min: 0, max: 1, factor: true, panel: "Specular")
                .In("Specular Tint", BNType.Color, C(1f, 1f, 1f), panel: "Specular")
                .In("Anisotropic", BNType.Float, F(0f), min: 0, max: 1, factor: true, panel: "Specular")
                .In("Anisotropic Rotation", BNType.Float, F(0f), min: 0, max: 1, factor: true, panel: "Specular")
                .In("Tangent", BNType.Vector, implicitDefault: "T", panel: "Specular")
                .In("Transmission Weight", BNType.Float, F(0f), min: 0, max: 1, factor: true, panel: "Transmission")
                .In("Coat Weight", BNType.Float, F(0f), min: 0, max: 1, factor: true, panel: "Coat")
                .In("Coat Roughness", BNType.Float, F(0.03f), min: 0, max: 1, factor: true, panel: "Coat")
                .In("Coat IOR", BNType.Float, F(1.5f), min: 1, max: 4, panel: "Coat")
                .In("Coat Tint", BNType.Color, C(1f, 1f, 1f), panel: "Coat")
                .In("Coat Normal", BNType.Vector, implicitDefault: "N", panel: "Coat")
                .In("Sheen Weight", BNType.Float, F(0f), min: 0, max: 1, factor: true, panel: "Sheen")
                .In("Sheen Roughness", BNType.Float, F(0.5f), min: 0, max: 1, factor: true, panel: "Sheen")
                .In("Sheen Tint", BNType.Color, C(1f, 1f, 1f), panel: "Sheen")
                .In("Emission Color", BNType.Color, C(1f, 1f, 1f), panel: "Emission")
                .In("Emission Strength", BNType.Float, F(0f), min: 0, max: 1000000, panel: "Emission")
                .In("Thin Film Thickness", BNType.Float, F(0f), min: 0, max: 100000, panel: "Thin Film")
                .In("Thin Film IOR", BNType.Float, F(1.33f), min: 1, max: 1000, panel: "Thin Film")
                .Out("BSDF", BNType.Shader);
            p.inputEnabled = (n, id) => id != "Subsurface IOR" || n.GetProp("subsurface_method", "RANDOM_WALK") == "RANDOM_WALK_SKIN";

            Def("ShaderNodeBsdfDiffuse", "Diffuse BSDF", "ディフューズBSDF", BNCategory.Shader)
                .In("Color", BNType.Color, C(0.8f, 0.8f, 0.8f))
                .In("Roughness", BNType.Float, F(0f), min: 0, max: 1, factor: true)
                .In("Normal", BNType.Vector, implicitDefault: "N")
                .Out("BSDF", BNType.Shader);

            Def("ShaderNodeBsdfGlossy", "Glossy BSDF", "光沢BSDF", BNCategory.Shader)
                .Enum("distribution", "Distribution", "MULTI_GGX", E("BECKMANN", "Beckmann", "Beckmann"), E("GGX", "GGX", "GGX"),
                      E("ASHIKHMIN_SHIRLEY", "Ashikhmin-Shirley", "Ashikhmin-Shirley"), E("MULTI_GGX", "Multiscatter GGX", "マルチスキャッターGGX"))
                .In("Color", BNType.Color, C(0.8f, 0.8f, 0.8f))
                .In("Roughness", BNType.Float, F(0.5f), min: 0, max: 1, factor: true)
                .In("Anisotropy", BNType.Float, F(0f), min: -1, max: 1, factor: true)
                .In("Rotation", BNType.Float, F(0f), min: 0, max: 1, factor: true)
                .In("Normal", BNType.Vector, implicitDefault: "N")
                .In("Tangent", BNType.Vector, implicitDefault: "T")
                .Out("BSDF", BNType.Shader);

            var met = Def("ShaderNodeBsdfMetallic", "Metallic BSDF", "メタリックBSDF", BNCategory.Shader)
                .Enum("distribution", "Distribution", "MULTI_GGX", E("BECKMANN", "Beckmann", "Beckmann"), E("GGX", "GGX", "GGX"), E("MULTI_GGX", "Multiscatter GGX", "マルチスキャッターGGX"))
                .Enum("fresnel_type", "Fresnel Type", "F82", E("PHYSICAL_CONDUCTOR", "Physical Conductor", "物理的な導体"), E("F82", "F82 Tint", "F82 色合い"))
                .In("Base Color", BNType.Color, C(0.617f, 0.577f, 0.540f))
                .In("Edge Tint", BNType.Color, C(0.695f, 0.726f, 0.770f))
                .In("IOR", BNType.Vector, V(2.757f, 2.513f, 2.231f))
                .In("Extinction", BNType.Vector, V(3.867f, 3.404f, 3.009f))
                .In("Roughness", BNType.Float, F(0.5f), min: 0, max: 1, factor: true)
                .In("Anisotropy", BNType.Float, F(0f), min: -1, max: 1, factor: true)
                .In("Rotation", BNType.Float, F(0f), min: 0, max: 1, factor: true)
                .In("Normal", BNType.Vector, implicitDefault: "N")
                .In("Tangent", BNType.Vector, implicitDefault: "T")
                .In("Thin Film Thickness", BNType.Float, F(0f), min: 0, max: 100000)
                .In("Thin Film IOR", BNType.Float, F(1.33f), min: 1, max: 1000)
                .Out("BSDF", BNType.Shader);
            met.inputEnabled = (n, id) =>
            {
                bool phys = n.GetProp("fresnel_type", "F82") == "PHYSICAL_CONDUCTOR";
                if (id == "IOR" || id == "Extinction") return phys;
                if (id == "Base Color" || id == "Edge Tint") return !phys;
                return true;
            };

            Def("ShaderNodeEmission", "Emission", "放射", BNCategory.Shader)
                .In("Color", BNType.Color, C(1f, 1f, 1f))
                .In("Strength", BNType.Float, F(1f), min: 0, max: 1000000)
                .Out("Emission", BNType.Shader);

            // screen_refraction は Unity 拡張（GrabPass で画面をゆがめて重ねる。重いので必要なときだけ）
            var glass = Def("ShaderNodeBsdfGlass", "Glass BSDF", "グラスBSDF", BNCategory.Shader)
                .Enum("distribution", "Distribution", "MULTI_GGX", E("BECKMANN", "Beckmann", "Beckmann"), E("GGX", "GGX", "GGX"), E("MULTI_GGX", "Multiscatter GGX", "マルチスキャッターGGX"))
                .Bool("screen_refraction", "Screen Refraction (GrabPass)", false)
                .In("Color", BNType.Color, C(1f, 1f, 1f))
                .In("Roughness", BNType.Float, F(0f), min: 0, max: 1, factor: true)
                .In("IOR", BNType.Float, F(1.5f), min: 0, max: 1000)
                .In("Normal", BNType.Vector, implicitDefault: "N")
                .Out("BSDF", BNType.Shader);
            glass.Prop("screen_refraction").ja = "画面の屈折（GrabPass）";
            var refr = Def("ShaderNodeBsdfRefraction", "Refraction BSDF", "屈折BSDF", BNCategory.Shader)
                .Enum("distribution", "Distribution", "GGX", E("BECKMANN", "Beckmann", "Beckmann"), E("GGX", "GGX", "GGX"))
                .Bool("screen_refraction", "Screen Refraction (GrabPass)", false)
                .In("Color", BNType.Color, C(1f, 1f, 1f))
                .In("Roughness", BNType.Float, F(0f), min: 0, max: 1, factor: true)
                .In("IOR", BNType.Float, F(1.45f), min: 0, max: 1000)
                .In("Normal", BNType.Vector, implicitDefault: "N")
                .Out("BSDF", BNType.Shader);
            refr.Prop("screen_refraction").ja = "画面の屈折（GrabPass）";

            Def("ShaderNodeVolumeAbsorption", "Volume Absorption", "ボリューム吸収", BNCategory.Shader)
                .In("Color", BNType.Color, C(0.8f, 0.8f, 0.8f))
                .In("Density", BNType.Float, F(1f), min: 0, max: 1000000)
                .Out("Volume", BNType.Shader);
            Def("ShaderNodeVolumeScatter", "Volume Scatter", "ボリューム散乱", BNCategory.Shader)
                .In("Color", BNType.Color, C(0.8f, 0.8f, 0.8f))
                .In("Density", BNType.Float, F(1f), min: 0, max: 1000000)
                .In("Anisotropy", BNType.Float, F(0f), min: -1, max: 1, factor: true)
                .Out("Volume", BNType.Shader);
            Def("ShaderNodeVolumePrincipled", "Principled Volume", "プリンシプルボリューム", BNCategory.Shader, 200f)
                .In("Color", BNType.Color, C(0.5f, 0.5f, 0.5f))
                .In("Density", BNType.Float, F(1f), min: 0, max: 1000000)
                .In("Anisotropy", BNType.Float, F(0f), min: -1, max: 1, factor: true)
                .In("Absorption Color", BNType.Color, C(0f, 0f, 0f))
                .In("Emission Strength", BNType.Float, F(0f), min: 0, max: 1000000)
                .In("Emission Color", BNType.Color, C(1f, 1f, 1f))
                .In("Blackbody Intensity", BNType.Float, F(0f), min: 0, max: 1, factor: true)
                .In("Blackbody Tint", BNType.Color, C(1f, 1f, 1f))
                .In("Temperature", BNType.Float, F(1000f), min: 0, max: 6500)
                .Out("Volume", BNType.Shader);

            Def("ShaderNodeBsdfTransparent", "Transparent BSDF", "透過BSDF", BNCategory.Shader)
                .In("Color", BNType.Color, C(1f, 1f, 1f))
                .Out("BSDF", BNType.Shader);

            Def("ShaderNodeMixShader", "Mix Shader", "シェーダーミックス", BNCategory.Shader)
                .In("Fac", BNType.Float, F(0.5f), min: 0, max: 1, factor: true)
                .In("Shader", BNType.Shader).In("Shader_001", BNType.Shader, en: "Shader")
                .Out("Shader", BNType.Shader);

            Def("ShaderNodeAddShader", "Add Shader", "シェーダー加算", BNCategory.Shader)
                .In("Shader", BNType.Shader).In("Shader_001", BNType.Shader, en: "Shader")
                .Out("Shader", BNType.Shader);

            Def("ShaderNodeShaderToRGB", "Shader to RGB", "シェーダーをRGBに", BNCategory.Shader)
                .In("Shader", BNType.Shader)
                .Out("Color", BNType.Color).Out("Alpha", BNType.Float);

            BuildHairC();   // Hair BSDF / Principled Hair BSDF（C担当。定義は下の BuildHairC）
        }

        // ------------------------------------------------------------------ Blender 互換ノードの追加（Translucent / Toon / Sheen / SSS / Tangent / Wireframe / Light Falloff）
        static void BuildBExtras()
        {
            Def("ShaderNodeBsdfTranslucent", "Translucent BSDF", "半透明BSDF", BNCategory.Shader)
                .In("Color", BNType.Color, C(0.8f, 0.8f, 0.8f))
                .In("Normal", BNType.Vector, implicitDefault: "N")
                .Out("BSDF", BNType.Shader);

            var toon = Def("ShaderNodeBsdfToon", "Toon BSDF", "トゥーンBSDF", BNCategory.Shader)
                .Enum("component", "Component", "DIFFUSE", E("DIFFUSE", "Diffuse", "ディフューズ"), E("GLOSSY", "Glossy", "光沢"))
                .In("Color", BNType.Color, C(0.8f, 0.8f, 0.8f))
                .In("Size", BNType.Float, F(0.5f), ja: "サイズ", min: 0, max: 1, factor: true)
                .In("Smooth", BNType.Float, F(0f), ja: "スムーズ", min: 0, max: 1, factor: true)
                .In("Normal", BNType.Vector, implicitDefault: "N")
                .Out("BSDF", BNType.Shader);
            toon.Prop("component").ja = "コンポーネント";

            var sheen = Def("ShaderNodeBsdfSheen", "Sheen BSDF", "シーンBSDF", BNCategory.Shader)
                .Enum("distribution", "Distribution", "MICROFIBER", E("ASHIKHMIN", "Ashikhmin", "Ashikhmin"), E("MICROFIBER", "Microfiber", "マイクロファイバー"))
                .In("Color", BNType.Color, C(0.8f, 0.8f, 0.8f))
                .In("Roughness", BNType.Float, F(0.5f), min: 0, max: 1, factor: true)
                .In("Normal", BNType.Vector, implicitDefault: "N")
                .Out("BSDF", BNType.Shader);
            sheen.Prop("distribution").ja = "分布";

            // リアルタイム近似（ラップ拡散 + 半径による色付きの回り込み + 薄い部分の透過）。Cycles の拡散プロファイルではない
            var sss = Def("ShaderNodeSubsurfaceScattering", "Subsurface Scattering", "サブサーフェススキャタリング", BNCategory.Shader, 170f)
                .Enum("falloff", "Falloff", "RANDOM_WALK", E("BURLEY", "Christensen-Burley", "Christensen-Burley"),
                      E("RANDOM_WALK", "Random Walk", "ランダムウォーク"), E("RANDOM_WALK_SKIN", "Random Walk (Skin)", "ランダムウォーク（肌）"))
                .In("Color", BNType.Color, C(0.8f, 0.8f, 0.8f))
                .In("Scale", BNType.Float, F(1f), ja: "スケール", min: 0, max: 1000000)
                .In("Radius", BNType.Vector, V(1f, 0.2f, 0.1f), ja: "半径", min: 0, max: 100)
                .In("IOR", BNType.Float, F(1.4f), min: 1.01f, max: 3.8f)
                .In("Anisotropy", BNType.Float, F(0f), ja: "異方性", min: 0, max: 1, factor: true)
                .In("Normal", BNType.Vector, implicitDefault: "N")
                .Out("BSDF", BNType.Shader);
            sss.Prop("falloff").ja = "フォールオフ";
            sss.inputEnabled = (n, id) => id != "IOR" || n.GetProp("falloff", "RANDOM_WALK") == "RANDOM_WALK_SKIN";

            var tan = Def("ShaderNodeTangent", "Tangent", "タンジェント", BNCategory.Input)
                .Enum("direction_type", "Direction Type", "RADIAL", E("RADIAL", "Radial", "放射状"), E("UV_MAP", "UV Map", "UVマップ"))
                .Enum("axis", "Axis", "Z", E("X", "X", "X"), E("Y", "Y", "Y"), E("Z", "Z", "Z"))
                .Enum("uv_map", "UV Map", "UV0", E("UV0", "UV0 (UVMap)", "UV0 (UVMap)"), E("UV1", "UV1", "UV1"), E("UV2", "UV2", "UV2"), E("UV3", "UV3", "UV3"))
                .Out("Tangent", BNType.Vector);
            tan.Prop("direction_type").ja = "方向のタイプ";
            tan.Prop("axis").ja = "軸";
            tan.Prop("uv_map").ja = "UVマップ";
            tan.propVisible = (n, id) =>
            {
                bool radial = n.GetProp("direction_type", "RADIAL") == "RADIAL";
                if (id == "axis") return radial;
                if (id == "uv_map") return !radial;
                return true;
            };

            // 画面空間の微分による近似（折れ目だけ）。重心座標がないので Cycles のような辺までの距離ではない
            var wire = Def("ShaderNodeWireframe", "Wireframe", "ワイヤーフレーム", BNCategory.Input)
                .Bool("use_pixel_size", "Pixel Size", false)
                .In("Size", BNType.Float, F(0.01f), ja: "サイズ", min: 0, max: 100)
                .Out("Fac", BNType.Float);
            wire.Prop("use_pixel_size").ja = "ピクセルサイズ";

            Def("ShaderNodeLightFalloff", "Light Falloff", "ライトフォールオフ", BNCategory.Input)
                .In("Strength", BNType.Float, F(100f), min: 0, max: 1000000)
                .In("Smooth", BNType.Float, F(0f), ja: "スムーズ", min: 0, max: 1000)
                .Out("Quadratic", BNType.Float, ja: "二次").Out("Linear", BNType.Float, ja: "リニア").Out("Constant", BNType.Float, ja: "定数");
        }

        // ------------------------------------------------------------------ テクスチャ
        static void BuildTexture()
        {
            var img = Def("ShaderNodeTexImage", "Image Texture", "画像テクスチャ", BNCategory.Texture, 220f)
                .Enum("interpolation", "Interpolation", "Linear", E("Linear", "Linear", "リニア"), E("Closest", "Closest", "最近傍"),
                      E("Cubic", "Cubic", "キュービック"), E("Smart", "Smart", "スマート"))
                .Enum("projection", "Projection", "FLAT", E("FLAT", "Flat", "フラット"), E("BOX", "Box", "ボックス"), E("SPHERE", "Sphere", "球状"), E("TUBE", "Tube", "チューブ"))
                .Float("projection_blend", "Projection Blend", 0f, 0f, 1f)
                .Enum("extension", "Extension", "REPEAT", E("REPEAT", "Repeat", "リピート"), E("EXTEND", "Extend", "拡張"),
                      E("CLIP", "Clip", "クリップ"), E("MIRROR", "Mirror", "ミラー"))
                .Enum("colorspace", "Color Space", "sRGB", E("sRGB", "sRGB", "sRGB"), E("Non-Color", "Non-Color", "非カラー"))
                .Enum("alpha_mode", "Alpha", "STRAIGHT", E("STRAIGHT", "Straight", "ストレート"), E("CHANNEL_PACKED", "Channel Packed", "チャンネルパックト"))
                .In("Vector", BNType.Vector, implicitDefault: "UV")
                .Out("Color", BNType.Color).Out("Alpha", BNType.Float);
            img.special = "image";
            img.propVisible = (n, id) => id != "projection_blend" || n.GetProp("projection", "FLAT") == "BOX";

            var noise = Def("ShaderNodeTexNoise", "Noise Texture", "ノイズテクスチャ", BNCategory.Texture)
                .Enum("noise_dimensions", "Dimensions", "3D", E("1D", "1D", "1D"), E("2D", "2D", "2D"), E("3D", "3D", "3D"), E("4D", "4D", "4D"))
                .Enum("noise_type", "Type", "FBM", E("MULTIFRACTAL", "Multifractal", "マルチフラクタル"), E("RIDGED_MULTIFRACTAL", "Ridged Multifractal", "リッジマルチフラクタル"),
                      E("HYBRID_MULTIFRACTAL", "Hybrid Multifractal", "ハイブリッドマルチフラクタル"), E("FBM", "fBM", "fBM"), E("HETERO_TERRAIN", "Hetero Terrain", "異種地形"))
                .Bool("normalize", "Normalize", true)
                .In("Vector", BNType.Vector, implicitDefault: "GEN")
                .In("W", BNType.Float, F(0f), min: -1000, max: 1000)
                .In("Scale", BNType.Float, F(5f), min: -1000, max: 1000)
                .In("Detail", BNType.Float, F(2f), min: 0, max: 15)
                .In("Roughness", BNType.Float, F(0.5f), min: 0, max: 1, factor: true)
                .In("Lacunarity", BNType.Float, F(2f), min: 0, max: 1000)
                .In("Offset", BNType.Float, F(0f), min: -1000, max: 1000)
                .In("Gain", BNType.Float, F(1f), min: 0, max: 1000)
                .In("Distortion", BNType.Float, F(0f), min: -1000, max: 1000)
                .Out("Fac", BNType.Float).Out("Color", BNType.Color);
            noise.inputEnabled = (n, id) =>
            {
                var dim = n.GetProp("noise_dimensions", "3D");
                var t = n.GetProp("noise_type", "FBM");
                if (id == "W") return dim == "1D" || dim == "4D";
                if (id == "Vector") return dim != "1D";
                if (id == "Offset") return t == "RIDGED_MULTIFRACTAL" || t == "HYBRID_MULTIFRACTAL" || t == "HETERO_TERRAIN";
                if (id == "Gain") return t == "RIDGED_MULTIFRACTAL" || t == "HYBRID_MULTIFRACTAL";
                return true;
            };
            noise.propVisible = (n, id) => id != "normalize" || n.GetProp("noise_type", "FBM") == "FBM";

            var vor = Def("ShaderNodeTexVoronoi", "Voronoi Texture", "ボロノイテクスチャ", BNCategory.Texture)
                .Enum("voronoi_dimensions", "Dimensions", "3D", E("1D", "1D", "1D"), E("2D", "2D", "2D"), E("3D", "3D", "3D"), E("4D", "4D", "4D"))
                .Enum("feature", "Feature", "F1", E("F1", "F1", "F1"), E("F2", "F2", "F2"), E("SMOOTH_F1", "Smooth F1", "スムーズF1"),
                      E("DISTANCE_TO_EDGE", "Distance to Edge", "エッジまでの距離"), E("N_SPHERE_RADIUS", "N-Sphere Radius", "N球半径"))
                .Enum("distance", "Distance Metric", "EUCLIDEAN", E("EUCLIDEAN", "Euclidean", "ユークリッド"), E("MANHATTAN", "Manhattan", "マンハッタン"),
                      E("CHEBYCHEV", "Chebychev", "チェビシェフ"), E("MINKOWSKI", "Minkowski", "ミンコフスキー"))
                .Bool("normalize", "Normalize", false)
                .In("Vector", BNType.Vector, implicitDefault: "GEN")
                .In("W", BNType.Float, F(0f), min: -1000, max: 1000)
                .In("Scale", BNType.Float, F(5f), min: -1000, max: 1000)
                .In("Detail", BNType.Float, F(0f), min: 0, max: 15)
                .In("Roughness", BNType.Float, F(0.5f), min: 0, max: 1, factor: true)
                .In("Lacunarity", BNType.Float, F(2f), min: 0, max: 1000)
                .In("Smoothness", BNType.Float, F(1f), min: 0, max: 1, factor: true)
                .In("Exponent", BNType.Float, F(0.5f), min: 0, max: 32)
                .In("Randomness", BNType.Float, F(1f), min: 0, max: 1, factor: true)
                .Out("Distance", BNType.Float).Out("Color", BNType.Color).Out("Position", BNType.Vector).Out("W", BNType.Float).Out("Radius", BNType.Float);
            vor.inputEnabled = (n, id) =>
            {
                var dim = n.GetProp("voronoi_dimensions", "3D");
                var f = n.GetProp("feature", "F1");
                var m = n.GetProp("distance", "EUCLIDEAN");
                if (id == "W") return dim == "1D" || dim == "4D";
                if (id == "Vector") return dim != "1D";
                if (id == "Smoothness") return f == "SMOOTH_F1";
                if (id == "Exponent") return m == "MINKOWSKI" && dim != "1D" && f != "DISTANCE_TO_EDGE" && f != "N_SPHERE_RADIUS";
                if (id == "Detail" || id == "Roughness" || id == "Lacunarity") return f != "N_SPHERE_RADIUS";
                return true;
            };
            vor.outputEnabled = (n, id) =>
            {
                var dim = n.GetProp("voronoi_dimensions", "3D");
                var f = n.GetProp("feature", "F1");
                bool pos = f == "F1" || f == "F2" || f == "SMOOTH_F1";
                if (id == "Distance") return f != "N_SPHERE_RADIUS";
                if (id == "Color") return pos;
                if (id == "Position") return pos && dim != "1D";
                if (id == "W") return pos && (dim == "1D" || dim == "4D");
                if (id == "Radius") return f == "N_SPHERE_RADIUS";
                return true;
            };
            vor.propVisible = (n, id) =>
            {
                var f = n.GetProp("feature", "F1");
                if (id == "distance") return n.GetProp("voronoi_dimensions", "3D") != "1D" && f != "DISTANCE_TO_EDGE" && f != "N_SPHERE_RADIUS";
                if (id == "normalize") return f != "N_SPHERE_RADIUS";
                return true;
            };

            Def("ShaderNodeTexGradient", "Gradient Texture", "グラデーションテクスチャ", BNCategory.Texture)
                .Enum("gradient_type", "Type", "LINEAR", E("LINEAR", "Linear", "リニア"), E("QUADRATIC", "Quadratic", "二次"),
                      E("EASING", "Easing", "イージング"), E("DIAGONAL", "Diagonal", "対角"), E("SPHERICAL", "Spherical", "球状"),
                      E("QUADRATIC_SPHERE", "Quadratic Sphere", "二次球状"), E("RADIAL", "Radial", "放射状"))
                .In("Vector", BNType.Vector, implicitDefault: "GEN")
                .Out("Color", BNType.Color).Out("Fac", BNType.Float);

            Def("ShaderNodeTexChecker", "Checker Texture", "チェッカーテクスチャ", BNCategory.Texture)
                .In("Vector", BNType.Vector, implicitDefault: "GEN")
                .In("Color1", BNType.Color, C(0.8f, 0.8f, 0.8f))
                .In("Color2", BNType.Color, C(0.2f, 0.2f, 0.2f))
                .In("Scale", BNType.Float, F(5f), min: -10000, max: 10000)
                .Out("Color", BNType.Color).Out("Fac", BNType.Float);

            var wn = Def("ShaderNodeTexWhiteNoise", "White Noise Texture", "ホワイトノイズテクスチャ", BNCategory.Texture)
                .Enum("noise_dimensions", "Dimensions", "3D", E("1D", "1D", "1D"), E("2D", "2D", "2D"), E("3D", "3D", "3D"), E("4D", "4D", "4D"))
                .In("Vector", BNType.Vector, implicitDefault: "GEN")
                .In("W", BNType.Float, F(0f), min: -10000, max: 10000)
                .Out("Value", BNType.Float).Out("Color", BNType.Color);
            wn.inputEnabled = (n, id) =>
            {
                var dim = n.GetProp("noise_dimensions", "3D");
                if (id == "W") return dim == "1D" || dim == "4D";
                if (id == "Vector") return dim != "1D";
                return true;
            };

            var wave = Def("ShaderNodeTexWave", "Wave Texture", "波テクスチャ", BNCategory.Texture)
                .Enum("wave_type", "Wave Type", "BANDS", E("BANDS", "Bands", "帯"), E("RINGS", "Rings", "リング"))
                .Enum("bands_direction", "Bands Direction", "X", E("X", "X", "X"), E("Y", "Y", "Y"), E("Z", "Z", "Z"), E("DIAGONAL", "Diagonal", "対角"))
                .Enum("rings_direction", "Rings Direction", "X", E("X", "X", "X"), E("Y", "Y", "Y"), E("Z", "Z", "Z"), E("SPHERICAL", "Spherical", "球状"))
                .Enum("wave_profile", "Wave Profile", "SIN", E("SIN", "Sine", "サイン"), E("SAW", "Saw", "のこぎり"), E("TRI", "Triangle", "三角"))
                .In("Vector", BNType.Vector, implicitDefault: "GEN")
                .In("Scale", BNType.Float, F(5f), min: -1000, max: 1000)
                .In("Distortion", BNType.Float, F(0f), min: -1000, max: 1000)
                .In("Detail", BNType.Float, F(2f), min: 0, max: 15)
                .In("Detail Scale", BNType.Float, F(1f), min: -1000, max: 1000)
                .In("Detail Roughness", BNType.Float, F(0.5f), min: 0, max: 1, factor: true)
                .In("Phase Offset", BNType.Float, F(0f), min: -1000, max: 1000)
                .Out("Color", BNType.Color).Out("Fac", BNType.Float);
            wave.propVisible = (n, id) =>
            {
                var t = n.GetProp("wave_type", "BANDS");
                if (id == "bands_direction") return t == "BANDS";
                if (id == "rings_direction") return t == "RINGS";
                return true;
            };

            Def("ShaderNodeTexMagic", "Magic Texture", "マジックテクスチャ", BNCategory.Texture)
                .Int("turbulence_depth", "Depth", 2, 0, 10)
                .In("Vector", BNType.Vector, implicitDefault: "GEN")
                .In("Scale", BNType.Float, F(5f), min: -1000, max: 1000)
                .In("Distortion", BNType.Float, F(1f), min: -1000, max: 1000)
                .Out("Color", BNType.Color).Out("Fac", BNType.Float);

            Def("ShaderNodeTexBrick", "Brick Texture", "レンガテクスチャ", BNCategory.Texture)
                .Float("offset", "Offset", 0.5f, 0f, 1f).Int("offset_frequency", "Offset Frequency", 2, 1, 99)
                .Float("squash", "Squash", 1f, 0f, 99f).Int("squash_frequency", "Squash Frequency", 2, 1, 99)
                .In("Vector", BNType.Vector, implicitDefault: "GEN")
                .In("Color1", BNType.Color, C(0.8f, 0.8f, 0.8f))
                .In("Color2", BNType.Color, C(0.2f, 0.2f, 0.2f))
                .In("Mortar", BNType.Color, C(0f, 0f, 0f))
                .In("Scale", BNType.Float, F(5f), min: -1000, max: 1000)
                .In("Mortar Size", BNType.Float, F(0.02f), min: 0, max: 0.125f)
                .In("Mortar Smooth", BNType.Float, F(0.1f), min: 0, max: 1)
                .In("Bias", BNType.Float, F(0f), min: -1, max: 1)
                .In("Brick Width", BNType.Float, F(0.5f), min: 0.01f, max: 100)
                .In("Row Height", BNType.Float, F(0.25f), min: 0.01f, max: 100)
                .Out("Color", BNType.Color).Out("Fac", BNType.Float);
        }

        // ------------------------------------------------------------------ カラー
        static void BuildColor()
        {
            var modes = BlendModes.Select(b => E(b, BlendLabel(b), BNLabels.Ja(BlendLabel(b)))).ToArray();
            var mix = Def("ShaderNodeMix", "Mix", "ミックス", BNCategory.Color)
                .Enum("data_type", "Data Type", "RGBA", E("FLOAT", "Float", "浮動小数点"), E("VECTOR", "Vector", "ベクトル"), E("RGBA", "Color", "カラー"))
                .Enum("factor_mode", "Factor Mode", "UNIFORM", E("UNIFORM", "Uniform", "均一"), E("NON_UNIFORM", "Non-Uniform", "非均一"))
                .Enum("blend_type", "Blending Mode", "MIX", modes)
                .Bool("clamp_factor", "Clamp Factor", true)
                .Bool("clamp_result", "Clamp Result", false)
                .In("Factor_Float", BNType.Float, F(0.5f), en: "Factor", min: 0, max: 1, factor: true)
                .In("Factor_Vector", BNType.Vector, V(0.5f, 0.5f, 0.5f), en: "Factor")
                .In("A_Float", BNType.Float, F(0f), en: "A").In("B_Float", BNType.Float, F(0f), en: "B")
                .In("A_Vector", BNType.Vector, V(0f, 0f, 0f), en: "A").In("B_Vector", BNType.Vector, V(0f, 0f, 0f), en: "B")
                .In("A_Color", BNType.Color, C(0.5f, 0.5f, 0.5f), en: "A").In("B_Color", BNType.Color, C(0.5f, 0.5f, 0.5f), en: "B")
                .Out("Result_Float", BNType.Float, en: "Result").Out("Result_Vector", BNType.Vector, en: "Result").Out("Result_Color", BNType.Color, en: "Result");
            mix.inputEnabled = (n, id) =>
            {
                var dt = n.GetProp("data_type", "RGBA");
                var fm = n.GetProp("factor_mode", "UNIFORM");
                if (id == "Factor_Float") return !(dt == "VECTOR" && fm == "NON_UNIFORM");
                if (id == "Factor_Vector") return dt == "VECTOR" && fm == "NON_UNIFORM";
                if (id.EndsWith("_Float")) return dt == "FLOAT";
                if (id.EndsWith("_Vector")) return dt == "VECTOR";
                if (id.EndsWith("_Color")) return dt == "RGBA";
                return true;
            };
            mix.outputEnabled = (n, id) =>
            {
                var dt = n.GetProp("data_type", "RGBA");
                return (id == "Result_Float" && dt == "FLOAT") || (id == "Result_Vector" && dt == "VECTOR") || (id == "Result_Color" && dt == "RGBA");
            };
            mix.propVisible = (n, id) =>
            {
                var dt = n.GetProp("data_type", "RGBA");
                if (id == "factor_mode") return dt == "VECTOR";
                if (id == "blend_type" || id == "clamp_result") return dt == "RGBA";
                return true;
            };

            var rc = Def("ShaderNodeRGBCurve", "RGB Curves", "RGBカーブ", BNCategory.Color, 240f)
                .Enum("extend", "Extend", "EXTRAPOLATED", E("HORIZONTAL", "Extend Horizontal", "水平に延長"), E("EXTRAPOLATED", "Extend Extrapolated", "外挿で延長"))
                .In("Fac", BNType.Float, F(1f), min: 0, max: 1, factor: true)
                .In("Color", BNType.Color, C(1f, 1f, 1f))
                .Out("Color", BNType.Color);
            rc.special = "curve";

            Def("ShaderNodeHueSaturation", "Hue/Saturation/Value", "色相/彩度/明度", BNCategory.Color)
                .In("Hue", BNType.Float, F(0.5f), min: 0, max: 1, factor: true)
                .In("Saturation", BNType.Float, F(1f), min: 0, max: 2)
                .In("Value", BNType.Float, F(1f), min: 0, max: 2)
                .In("Fac", BNType.Float, F(1f), min: 0, max: 1, factor: true)
                .In("Color", BNType.Color, C(0.8f, 0.8f, 0.8f))
                .Out("Color", BNType.Color);

            Def("ShaderNodeInvert", "Invert Color", "色反転", BNCategory.Color)
                .In("Fac", BNType.Float, F(1f), min: 0, max: 1, factor: true)
                .In("Color", BNType.Color, C(0f, 0f, 0f))
                .Out("Color", BNType.Color);

            Def("ShaderNodeBrightContrast", "Brightness/Contrast", "明るさ/コントラスト", BNCategory.Color)
                .In("Color", BNType.Color, C(1f, 1f, 1f))
                .In("Bright", BNType.Float, F(0f), min: -100, max: 100)
                .In("Contrast", BNType.Float, F(0f), min: -100, max: 100)
                .Out("Color", BNType.Color);

            Def("ShaderNodeGamma", "Gamma", "ガンマ", BNCategory.Color)
                .In("Color", BNType.Color, C(1f, 1f, 1f))
                .In("Gamma", BNType.Float, F(1f), min: 0, max: 10)
                .Out("Color", BNType.Color);
        }

        public static string BlendLabel(string id)
        {
            switch (id)
            {
                case "MIX": return "Mix";
                case "SOFT_LIGHT": return "Soft Light";
                case "LINEAR_LIGHT": return "Linear Light";
                default: return id.Substring(0, 1) + id.Substring(1).ToLowerInvariant();
            }
        }

        // ------------------------------------------------------------------ ベクトル
        static void BuildVector()
        {
            var map = Def("ShaderNodeMapping", "Mapping", "マッピング", BNCategory.Vector)
                .Enum("vector_type", "Type", "POINT", E("POINT", "Point", "ポイント"), E("TEXTURE", "Texture", "テクスチャ"),
                      E("VECTOR", "Vector", "ベクトル"), E("NORMAL", "Normal", "ノーマル"))
                .In("Vector", BNType.Vector, V(0f, 0f, 0f))
                .In("Location", BNType.Vector, V(0f, 0f, 0f))
                .In("Rotation", BNType.Vector, V(0f, 0f, 0f))
                .In("Scale", BNType.Vector, V(1f, 1f, 1f))
                .Out("Vector", BNType.Vector);
            map.inputEnabled = (n, id) =>
            {
                var t = n.GetProp("vector_type", "POINT");
                return id != "Location" || (t == "POINT" || t == "TEXTURE");
            };

            // Untiling 系ノードグループの代わり。セルごとに回転・ずらした座標でタイル感を消す
            Def("BNUntilingMap", "Untiling Map", "アンタイリングマップ", BNCategory.Vector, 190f)
                .In("Vector", BNType.Vector, implicitDefault: "UV")
                .In("Scale", BNType.Float, F(10f), min: 0, max: 100000)
                .In("Edge Wobble", BNType.Float, F(0.2f), min: 0, max: 1, factor: true)
                .In("Edge Blend", BNType.Float, F(0.2f), min: 0, max: 1, factor: true)
                .In("Blend Scale", BNType.Float, F(1f), min: 0, max: 10)
                .In("Hide Seams", BNType.Float, F(0.5f), min: 0, max: 1, factor: true)
                .In("Seed", BNType.Float, F(0f))
                .Out("Vector", BNType.Vector).Out("Colour Per Cell", BNType.Color);

            // 回転させずにずらすだけの版（木目・レンガ・タイルなど向きのある模様向け）
            var unr = Def("BNUntilingMapNoRotate", "Untiling Map (No Rotation)", "アンタイリングマップ（回転なし）", BNCategory.Vector, 190f)
                .Enum("mode", "Mode", "HEX", E("HEX", "Hex Tiling", "ヘックスタイリング"), E("GRID", "Align to Grout", "目地合わせ"))
                .In("Vector", BNType.Vector, implicitDefault: "UV")
                .In("Scale", BNType.Float, F(10f), min: 0, max: 100000)
                .In("Cell Size", BNType.Float, F(1f), min: 0.01f, max: 100)
                .In("Edge Blend", BNType.Float, F(0.5f), min: 0, max: 1, factor: true)
                .In("Divisions X", BNType.Float, F(4f), min: 1, max: 64)
                .In("Divisions Y", BNType.Float, F(4f), min: 1, max: 64)
                .In("Seed", BNType.Float, F(0f))
                .Out("Vector", BNType.Vector).Out("Colour Per Cell", BNType.Color);
            unr.inputEnabled = (n, id) =>
            {
                bool hex = n.GetProp("mode", "HEX") == "HEX";
                if (id == "Edge Blend") return hex;
                if (id == "Divisions X" || id == "Divisions Y") return !hex;
                return true;
            };

            var vcurve = Def("ShaderNodeVectorCurve", "Vector Curves", "ベクトルカーブ", BNCategory.Vector, 240f)
                .Enum("extend", "Extend", "EXTRAPOLATED", E("HORIZONTAL", "Extend Horizontal", "水平に延長"), E("EXTRAPOLATED", "Extend Extrapolated", "外挿で延長"))
                .In("Fac", BNType.Float, F(1f), min: 0, max: 1, factor: true)
                .In("Vector", BNType.Vector, V(0f, 0f, 0f))
                .Out("Vector", BNType.Vector);
            vcurve.special = "curve";

            Def("ShaderNodeNormalMap", "Normal Map", "ノーマルマップ", BNCategory.Vector)
                .Enum("space", "Space", "TANGENT", E("TANGENT", "Tangent Space", "タンジェント空間"), E("OBJECT", "Object Space", "オブジェクト空間"),
                      E("WORLD", "World Space", "ワールド空間"), E("BLENDER_OBJECT", "Blender Object Space", "Blenderオブジェクト空間"),
                      E("BLENDER_WORLD", "Blender World Space", "Blenderワールド空間"))
                .Enum("convention", "Mode", "OPENGL", E("OPENGL", "OpenGL", "OpenGL"), E("DIRECTX", "DirectX", "DirectX"))
                .In("Strength", BNType.Float, F(1f), min: 0, max: 10)
                .In("Color", BNType.Color, C(0.5f, 0.5f, 1f))
                .Out("Normal", BNType.Vector);

            Def("ShaderNodeBump", "Bump", "バンプ", BNCategory.Vector)
                .Bool("invert", "Invert", false)
                .In("Strength", BNType.Float, F(1f), min: 0, max: 1, factor: true)
                .In("Distance", BNType.Float, F(0.001f), min: 0, max: 1000)
                .In("Filter Width", BNType.Float, F(0.1f), min: 0, max: 10)
                .In("Height", BNType.Float, F(1f), min: -1000, max: 1000)
                .In("Normal", BNType.Vector, implicitDefault: "N")
                .Out("Normal", BNType.Vector);

            var ops = VMathOps.Select(o => E(o, OpLabel(o), BNLabels.Ja(OpLabel(o)))).ToArray();
            var vm = Def("ShaderNodeVectorMath", "Vector Math", "ベクトル演算", BNCategory.Vector)
                .Enum("operation", "Operation", "ADD", ops)
                .In("Vector", BNType.Vector, V(0f, 0f, 0f))
                .In("Vector_001", BNType.Vector, V(0f, 0f, 0f), en: "Vector")
                .In("Vector_002", BNType.Vector, V(0f, 0f, 0f), en: "Vector")
                .In("Scale", BNType.Float, F(1f))
                .Out("Vector", BNType.Vector).Out("Value", BNType.Float);
            vm.inputEnabled = (n, id) =>
            {
                var op = n.GetProp("operation", "ADD");
                if (id == "Vector_001") return !VMathUnary.Contains(op);
                if (id == "Vector_002") return VMathTernary.Contains(op);
                if (id == "Scale") return op == "SCALE" || op == "REFRACT";
                return true;
            };
            vm.outputEnabled = (n, id) =>
            {
                var op = n.GetProp("operation", "ADD");
                return id == "Value" ? VMathValue.Contains(op) : !VMathValue.Contains(op);
            };
            vm.inputLabel = (n, id) =>
            {
                var op = n.GetProp("operation", "ADD");
                if (op == "MULTIPLY_ADD") return id == "Vector_001" ? "Multiplier" : id == "Vector_002" ? "Addend" : null;
                if (op == "FACEFORWARD") return id == "Vector_001" ? "Incident" : id == "Vector_002" ? "Reference" : null;
                if (op == "WRAP") return id == "Vector_001" ? "Max" : id == "Vector_002" ? "Min" : null;
                if (op == "SNAP") return id == "Vector_001" ? "Increment" : null;
                if (op == "REFRACT") return id == "Scale" ? "IOR" : null;
                return null;
            };

            var rot = Def("ShaderNodeVectorRotate", "Vector Rotate", "ベクトル回転", BNCategory.Vector)
                .Enum("rotation_type", "Type", "AXIS_ANGLE", E("AXIS_ANGLE", "Axis Angle", "軸と角度"), E("X_AXIS", "X Axis", "X軸"),
                      E("Y_AXIS", "Y Axis", "Y軸"), E("Z_AXIS", "Z Axis", "Z軸"), E("EULER_XYZ", "Euler", "オイラー"))
                .Bool("invert", "Invert", false)
                .In("Vector", BNType.Vector, V(0f, 0f, 0f), implicitDefault: "ZERO")
                .In("Center", BNType.Vector, V(0f, 0f, 0f))
                .In("Axis", BNType.Vector, V(0f, 0f, 1f))
                .In("Angle", BNType.Float, F(0f))
                .In("Rotation", BNType.Vector, V(0f, 0f, 0f))
                .Out("Vector", BNType.Vector);
            rot.inputEnabled = (n, id) =>
            {
                var t = n.GetProp("rotation_type", "AXIS_ANGLE");
                if (id == "Axis") return t == "AXIS_ANGLE";
                if (id == "Angle") return t != "EULER_XYZ";
                if (id == "Rotation") return t == "EULER_XYZ";
                return true;
            };

            Def("ShaderNodeVectorTransform", "Vector Transform", "ベクトル変換", BNCategory.Vector)
                .Enum("vector_type", "Type", "VECTOR", E("POINT", "Point", "ポイント"), E("VECTOR", "Vector", "ベクトル"), E("NORMAL", "Normal", "ノーマル"))
                .Enum("convert_from", "Convert From", "WORLD", E("WORLD", "World", "ワールド"), E("OBJECT", "Object", "オブジェクト"), E("CAMERA", "Camera", "カメラ"))
                .Enum("convert_to", "Convert To", "OBJECT", E("WORLD", "World", "ワールド"), E("OBJECT", "Object", "オブジェクト"), E("CAMERA", "Camera", "カメラ"))
                .In("Vector", BNType.Vector, V(0.5f, 0.5f, 0.5f))
                .Out("Vector", BNType.Vector);

            var nrm = Def("ShaderNodeNormal", "Normal", "ノーマル", BNCategory.Vector)
                .In("Normal", BNType.Vector, V(0f, 0f, 1f))
                .Out("Normal", BNType.Vector).Out("Dot", BNType.Float);
            nrm.special = "normal";
        }

        public static string OpLabel(string op)
        {
            switch (op)
            {
                case "MULTIPLY_ADD": return "Multiply Add";
                case "INVERSE_SQRT": return "Inverse Square Root";
                case "SQRT": return "Square Root";
                case "LESS_THAN": return "Less Than";
                case "GREATER_THAN": return "Greater Than";
                case "SMOOTH_MIN": return "Smooth Minimum";
                case "SMOOTH_MAX": return "Smooth Maximum";
                case "FLOORED_MODULO": return "Floored Modulo";
                case "MODULO": return "Truncated Modulo";
                case "FRACT": return "Fraction";
                case "TRUNC": return "Truncate";
                case "PINGPONG": return "Ping-Pong";
                case "ARCTAN2": return "Arctan2";
                case "SINH": return "Hyperbolic Sine";
                case "COSH": return "Hyperbolic Cosine";
                case "TANH": return "Hyperbolic Tangent";
                case "RADIANS": return "To Radians";
                case "DEGREES": return "To Degrees";
                case "CROSS_PRODUCT": return "Cross Product";
                case "DOT_PRODUCT": return "Dot Product";
                case "MINIMUM": return "Minimum";
                case "MAXIMUM": return "Maximum";
                case "ABSOLUTE": return "Absolute";
                case "EXPONENT": return "Exponent";
                case "LOGARITHM": return "Logarithm";
                case "FACEFORWARD": return "Faceforward";
                default: return op.Substring(0, 1) + op.Substring(1).ToLowerInvariant().Replace('_', ' ');
            }
        }

        // ------------------------------------------------------------------ コンバーター
        static void BuildConverter()
        {
            var ops = MathOps.Select(o => E(o, OpLabel(o), BNLabels.Ja(OpLabel(o)))).ToArray();
            var math = Def("ShaderNodeMath", "Math", "数式", BNCategory.Converter)
                .Enum("operation", "Operation", "ADD", ops)
                .Bool("use_clamp", "Clamp", false)
                .In("Value", BNType.Float, F(0.5f))
                .In("Value_001", BNType.Float, F(0.5f), en: "Value")
                .In("Value_002", BNType.Float, F(0.5f), en: "Value")
                .Out("Value", BNType.Float);
            math.inputEnabled = (n, id) =>
            {
                var op = n.GetProp("operation", "ADD");
                if (id == "Value_001") return !MathUnary.Contains(op);
                if (id == "Value_002") return MathTernary.Contains(op);
                return true;
            };
            math.inputLabel = (n, id) =>
            {
                var op = n.GetProp("operation", "ADD");
                switch (op)
                {
                    case "POWER": return id == "Value" ? "Base" : id == "Value_001" ? "Exponent" : null;
                    case "LOGARITHM": return id == "Value_001" ? "Base" : null;
                    case "MULTIPLY_ADD": return id == "Value_001" ? "Multiplier" : id == "Value_002" ? "Addend" : null;
                    case "LESS_THAN":
                    case "GREATER_THAN": return id == "Value_001" ? "Threshold" : null;
                    case "COMPARE": return id == "Value_002" ? "Epsilon" : null;
                    case "SMOOTH_MIN":
                    case "SMOOTH_MAX": return id == "Value_002" ? "Distance" : null;
                    case "WRAP": return id == "Value_001" ? "Max" : id == "Value_002" ? "Min" : null;
                    case "SNAP": return id == "Value_001" ? "Increment" : null;
                    case "PINGPONG": return id == "Value_001" ? "Scale" : null;
                    case "RADIANS": return id == "Value" ? "Degrees" : null;
                    case "DEGREES": return id == "Value" ? "Radians" : null;
                }
                return null;
            };

            var mr = Def("ShaderNodeMapRange", "Map Range", "範囲マッピング", BNCategory.Converter)
                .Enum("data_type", "Data Type", "FLOAT", E("FLOAT", "Float", "浮動小数点"), E("FLOAT_VECTOR", "Vector", "ベクトル"))
                .Enum("interpolation_type", "Interpolation", "LINEAR", E("LINEAR", "Linear", "リニア"), E("STEPPED", "Stepped Linear", "ステップ付きリニア"),
                      E("SMOOTHSTEP", "Smooth Step", "スムーズステップ"), E("SMOOTHERSTEP", "Smoother Step", "スムーザーステップ"))
                .Bool("clamp", "Clamp", true)
                .In("Value", BNType.Float, F(1f))
                .In("From Min", BNType.Float, F(0f)).In("From Max", BNType.Float, F(1f))
                .In("To Min", BNType.Float, F(0f)).In("To Max", BNType.Float, F(1f))
                .In("Steps", BNType.Float, F(4f), min: 0)
                .In("Vector", BNType.Vector, V(0f, 0f, 0f))
                .In("From_Min_FLOAT3", BNType.Vector, V(0f, 0f, 0f), en: "From Min")
                .In("From_Max_FLOAT3", BNType.Vector, V(1f, 1f, 1f), en: "From Max")
                .In("To_Min_FLOAT3", BNType.Vector, V(0f, 0f, 0f), en: "To Min")
                .In("To_Max_FLOAT3", BNType.Vector, V(1f, 1f, 1f), en: "To Max")
                .In("Steps_FLOAT3", BNType.Vector, V(4f, 4f, 4f), en: "Steps")
                .Out("Result", BNType.Float).Out("Vector", BNType.Vector);
            mr.inputEnabled = (n, id) =>
            {
                bool vec = n.GetProp("data_type", "FLOAT") == "FLOAT_VECTOR";
                bool stepped = n.GetProp("interpolation_type", "LINEAR") == "STEPPED";
                if (id == "Steps") return !vec && stepped;
                if (id == "Steps_FLOAT3") return vec && stepped;
                bool isVecSock = id == "Vector" || id.EndsWith("_FLOAT3");
                return vec ? isVecSock : !isVecSock;
            };
            mr.outputEnabled = (n, id) => (n.GetProp("data_type", "FLOAT") == "FLOAT_VECTOR") == (id == "Vector");
            mr.propVisible = (n, id) =>
            {
                if (id != "clamp") return true;
                var it = n.GetProp("interpolation_type", "LINEAR");
                return it == "LINEAR" || it == "STEPPED";
            };

            Def("ShaderNodeClamp", "Clamp", "クランプ", BNCategory.Converter)
                .Enum("clamp_type", "Clamp Type", "MINMAX", E("MINMAX", "Min Max", "最小・最大"), E("RANGE", "Range", "範囲"))
                .In("Value", BNType.Float, F(1f)).In("Min", BNType.Float, F(0f)).In("Max", BNType.Float, F(1f))
                .Out("Result", BNType.Float);

            var ramp = Def("ShaderNodeValToRGB", "Color Ramp", "カラーランプ", BNCategory.Converter, 240f)
                .Enum("interpolation", "Interpolation", "LINEAR", E("EASE", "Ease", "イーズ"), E("CARDINAL", "Cardinal", "カーディナル"),
                      E("LINEAR", "Linear", "リニア"), E("B_SPLINE", "B-Spline", "Bスプライン"), E("CONSTANT", "Constant", "一定"))
                .In("Fac", BNType.Float, F(0.5f), min: 0, max: 1, factor: true)
                .Out("Color", BNType.Color).Out("Alpha", BNType.Float);
            ramp.special = "ramp";

            var fcurve = Def("ShaderNodeFloatCurve", "Float Curve", "Floatカーブ", BNCategory.Converter, 240f)
                .Enum("extend", "Extend", "EXTRAPOLATED", E("HORIZONTAL", "Extend Horizontal", "水平に延長"), E("EXTRAPOLATED", "Extend Extrapolated", "外挿で延長"))
                .In("Factor", BNType.Float, F(1f), min: 0, max: 1, factor: true)
                .In("Value", BNType.Float, F(1f))
                .Out("Value", BNType.Float);
            fcurve.special = "curve";

            Def("ShaderNodeCombineXYZ", "Combine XYZ", "XYZ合成", BNCategory.Converter)
                .In("X", BNType.Float, F(0f)).In("Y", BNType.Float, F(0f)).In("Z", BNType.Float, F(0f))
                .Out("Vector", BNType.Vector);
            Def("ShaderNodeSeparateXYZ", "Separate XYZ", "XYZ分離", BNCategory.Converter)
                .In("Vector", BNType.Vector, V(0f, 0f, 0f))
                .Out("X", BNType.Float).Out("Y", BNType.Float).Out("Z", BNType.Float);

            var colorModes = new[] { E("RGB", "RGB", "RGB"), E("HSV", "HSV", "HSV"), E("HSL", "HSL", "HSL") };
            Func<BNNodeData, string, string> colLabel = (n, id) =>
            {
                var m = n.GetProp("mode", "RGB");
                if (m == "RGB") return null;
                if (id == "Red") return "Hue";
                if (id == "Green") return "Saturation";
                if (id == "Blue") return m == "HSV" ? "Value" : "Lightness";
                return null;
            };
            var cc = Def("ShaderNodeCombineColor", "Combine Color", "カラー合成", BNCategory.Converter)
                .Enum("mode", "Mode", "RGB", colorModes)
                .In("Red", BNType.Float, F(0f), min: 0, max: 1, factor: true)
                .In("Green", BNType.Float, F(0f), min: 0, max: 1, factor: true)
                .In("Blue", BNType.Float, F(0f), min: 0, max: 1, factor: true)
                .Out("Color", BNType.Color);
            cc.inputLabel = colLabel;
            var sc = Def("ShaderNodeSeparateColor", "Separate Color", "カラー分離", BNCategory.Converter)
                .Enum("mode", "Mode", "RGB", colorModes)
                .In("Color", BNType.Color, C(0.8f, 0.8f, 0.8f))
                .Out("Red", BNType.Float).Out("Green", BNType.Float).Out("Blue", BNType.Float);
            sc.outputLabel = colLabel;

            Def("ShaderNodeRGBToBW", "RGB to BW", "RGBをBWに", BNCategory.Converter)
                .In("Color", BNType.Color, C(0.5f, 0.5f, 0.5f))
                .Out("Val", BNType.Float);

            Def("ShaderNodeBlackbody", "Blackbody", "黒体", BNCategory.Converter)
                .In("Temperature", BNType.Float, F(6500f), min: 800, max: 12000)
                .Out("Color", BNType.Color);
        }

        // ------------------------------------------------------------------ 出力・レイアウト
        static void BuildOutput()
        {
            Def("ShaderNodeOutputMaterial", "Material Output", "マテリアル出力", BNCategory.Output)
                .Enum("target", "Target", "ALL", E("ALL", "All", "すべて"), E("EEVEE", "EEVEE", "EEVEE"), E("CYCLES", "Cycles", "Cycles"))
                .In("Surface", BNType.Shader).In("Volume", BNType.Shader)
                .In("Displacement", BNType.Vector, implicitDefault: "ZERO")
                .In("Thickness", BNType.Float, F(0f), min: 0, max: 100000, implicitDefault: "ZERO");

            // AO 出力: ベイクした AO を間接光と反射だけに掛ける（直接光は「直接光への影響」の分だけ）
            Def("BNAOOutput", "AO Output", "AO出力", BNCategory.Output, 190f)
                .Enum("specular_mode", "Specular AO", "AUTO", E("AUTO", "Auto (Lagarde)", "自動（Lagarde）"), E("SAME", "Same as AO", "AO と同じ"), E("OFF", "Off", "オフ"))
                .In("AO", BNType.Float, F(1f), min: 0, max: 1, factor: true)
                .In("Direct Light", BNType.Float, F(0f), ja: "直接光への影響", min: 0, max: 1, factor: true)
                .In("Bent Normal", BNType.Vector, ja: "ベントノーマル", implicitDefault: "N");

            Def("BNOutlineOutput", "Outline Output", "アウトライン出力", BNCategory.Output, 170f)
                .In("Color", BNType.Color, C(0f, 0f, 0f))
                .In("Width", BNType.Float, F(0.1f), min: 0, max: 10);

            var rr = Def("NodeReroute", "Reroute", "リルート", BNCategory.Layout, 40f)
                .In("Input", BNType.Color, C(0f, 0f, 0f), implicitDefault: "ZERO")
                .Out("Output", BNType.Color);
            rr.special = "reroute";
        }

        // ------------------------------------------------------------------ Hair BSDF (C担当)
        static void BuildHairC()
        {
            // tangent_from は Unity 拡張: Tangent が未接続のときの毛の向き（メッシュのタンジェント = UV の U 方向 / 従法線 = V 方向）
            var hairTangentItems = new[]
            {
                E("TANGENT", "Tangent (UV U)", "タンジェント（UV の U）"),
                E("BITANGENT", "Bitangent (UV V)", "従法線（UV の V）"),
            };

            var hair = Def("ShaderNodeBsdfHair", "Hair BSDF", "ヘアBSDF", BNCategory.Shader)
                .Enum("component", "Component", "REFLECTION", E("REFLECTION", "Reflection", "反射"), E("TRANSMISSION", "Transmission", "透過"))
                .Enum("tangent_from", "Tangent From", "TANGENT", hairTangentItems)
                .In("Color", BNType.Color, C(0.8f, 0.8f, 0.8f))
                .In("Offset", BNType.Float, F(0f), min: -1.5707964f, max: 1.5707964f)
                .In("RoughnessU", BNType.Float, F(0.1f), ja: "粗さU", min: 0, max: 1, factor: true)
                .In("RoughnessV", BNType.Float, F(1f), ja: "粗さV", min: 0, max: 1, factor: true)
                .In("Tangent", BNType.Vector, implicitDefault: "T")
                .Out("BSDF", BNType.Shader);
            hair.Prop("component").ja = "コンポーネント";
            hair.Prop("tangent_from").ja = "毛の向き（タンジェント未接続時）";

            var hp = Def("ShaderNodeBsdfHairPrincipled", "Principled Hair BSDF", "プリンシプルヘアBSDF", BNCategory.Shader, 240f)
                .Enum("model", "Model", "CHIANG", E("CHIANG", "Chiang", "Chiang"), E("HUANG", "Huang", "Huang"))
                .Enum("parametrization", "Color Parametrization", "COLOR", E("ABSORPTION", "Absorption Coefficient", "吸収係数"),
                      E("MELANIN", "Melanin Concentration", "メラニン濃度"), E("COLOR", "Direct Coloring", "直接カラー"))
                .Enum("tangent_from", "Tangent From", "TANGENT", hairTangentItems)
                .In("Color", BNType.Color, C(0.017513f, 0.005763f, 0.002059f))
                .In("Melanin", BNType.Float, F(0.8f), ja: "メラニン", min: 0, max: 1, factor: true)
                .In("Melanin Redness", BNType.Float, F(1f), ja: "メラニンの赤み", min: 0, max: 1, factor: true)
                .In("Tint", BNType.Color, C(1f, 1f, 1f), ja: "色合い")
                .In("Absorption Coefficient", BNType.Vector, V(0.245531f, 0.52f, 1.365f), ja: "吸収係数", min: 0)
                .In("Aspect Ratio", BNType.Float, F(0.85f), ja: "アスペクト比", min: 0.1f, max: 1, factor: true)
                .In("Roughness", BNType.Float, F(0.3f), min: 0, max: 1, factor: true)
                .In("Radial Roughness", BNType.Float, F(0.3f), ja: "放射方向の粗さ", min: 0, max: 1, factor: true)
                .In("Coat", BNType.Float, F(0f), min: 0, max: 1, factor: true)
                .In("IOR", BNType.Float, F(1.55f), min: 0, max: 1000)
                .In("Offset", BNType.Float, F(0.034906585f), min: -1.5707964f, max: 1.5707964f)
                .In("Random Color", BNType.Float, F(0f), ja: "ランダムカラー", min: 0, max: 1, factor: true)
                .In("Random Roughness", BNType.Float, F(0f), ja: "ランダム粗さ", min: 0, max: 1, factor: true)
                .In("Random", BNType.Float, implicitDefault: "ZERO")
                .In("Reflection", BNType.Float, F(1f), min: 0, max: 1, factor: true)
                .In("Transmission", BNType.Float, F(1f), min: 0, max: 1, factor: true)
                .In("Secondary Reflection", BNType.Float, F(1f), ja: "二次反射", min: 0, max: 1, factor: true)
                .In("Tangent", BNType.Vector, implicitDefault: "T")
                .Out("BSDF", BNType.Shader);
            hp.Prop("model").ja = "モデル";
            hp.Prop("parametrization").ja = "カラーのパラメータ化";
            hp.Prop("tangent_from").ja = "毛の向き（タンジェント未接続時）";
            hp.inputEnabled = (n, id) =>
            {
                bool huang = n.GetProp("model", "CHIANG") == "HUANG";
                string par = n.GetProp("parametrization", "COLOR");
                switch (id)
                {
                    case "Color": return par == "COLOR";
                    case "Melanin": case "Melanin Redness": case "Tint": case "Random Color": return par == "MELANIN";
                    case "Absorption Coefficient": return par == "ABSORPTION";
                    case "Aspect Ratio": case "Reflection": case "Transmission": case "Secondary Reflection": return huang;
                    case "Radial Roughness": case "Coat": case "Offset": return !huang;
                    default: return true;
                }
            };
        }
    }
}
