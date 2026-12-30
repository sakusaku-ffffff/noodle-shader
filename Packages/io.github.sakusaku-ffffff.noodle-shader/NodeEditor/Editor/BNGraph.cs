// Noodle Shader — グラフのデータ（ScriptableObject として .asset に保存）
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;

namespace NoodleShader.NodeEditor
{
    [Serializable]
    public class BNValue
    {
        public string key;
        public string value;
    }

    [Serializable]
    public class BNRampStop
    {
        public float pos;
        public Color color = Color.white;
    }

    /// カーブの点（RGB カーブ / フロートカーブ / ベクトルカーブ）
    [Serializable]
    public class BNCurvePoint
    {
        public float x, y;
        public int handle;   // 0 自動 / 1 自動（クランプ） / 2 ベクトル
    }

    [Serializable]
    public class BNCurve
    {
        public List<BNCurvePoint> points = new List<BNCurvePoint>();
    }

    [Serializable]
    public class BNNodeData
    {
        public string id;
        public string type;
        public Vector2 position;
        public string label = "";
        public List<BNValue> props = new List<BNValue>();
        public List<BNValue> inputs = new List<BNValue>();
        public Texture texture;                          // 画像テクスチャ
        public List<BNRampStop> ramp = new List<BNRampStop>();   // カラーランプ
        public List<BNCurve> curves = new List<BNCurve>();       // RGB カーブ（C, R, G, B）/ ベクトルカーブ（X, Y, Z）/ フロートカーブ
        public bool exposed;                             // 値 / RGB をマテリアルプロパティにする
        public string propertyName = "";
        public bool collapsed;
        public List<string> openPanels = new List<string>();

        public string GetProp(string key, string def)
        {
            foreach (var p in props) if (p.key == key) return p.value;
            return def;
        }
        public void SetProp(string key, string value)
        {
            foreach (var p in props) if (p.key == key) { p.value = value; return; }
            props.Add(new BNValue { key = key, value = value });
        }
        public string GetInput(string socket)
        {
            foreach (var p in inputs) if (p.key == socket) return p.value;
            return null;
        }
        public void SetInput(string socket, string value)
        {
            foreach (var p in inputs) if (p.key == socket) { p.value = value; return; }
            inputs.Add(new BNValue { key = socket, value = value });
        }

        public BNNodeData Clone()
        {
            var c = (BNNodeData)MemberwiseClone();
            c.props = new List<BNValue>();
            foreach (var p in props) c.props.Add(new BNValue { key = p.key, value = p.value });
            c.inputs = new List<BNValue>();
            foreach (var p in inputs) c.inputs.Add(new BNValue { key = p.key, value = p.value });
            c.ramp = new List<BNRampStop>();
            foreach (var r in ramp) c.ramp.Add(new BNRampStop { pos = r.pos, color = r.color });
            c.openPanels = new List<string>(openPanels);
            c.curves = new List<BNCurve>();
            if (curves != null)
                foreach (var cv in curves)
                {
                    var nc = new BNCurve();
                    foreach (var pt in cv.points) nc.points.Add(new BNCurvePoint { x = pt.x, y = pt.y, handle = pt.handle });
                    c.curves.Add(nc);
                }
            return c;
        }
    }

    [Serializable]
    public class BNLinkData
    {
        public string fromNode;
        public string fromSocket;
        public string toNode;
        public string toSocket;
    }

    /// フレームで焼き込んだ 1 つの出力（フレームの外へつながる出力ソケット 1 つ = テクスチャ 1 枚）
    [Serializable]
    public class BNBakedOutput
    {
        public string node;
        public string socket;
        public BNType type;          // Float / Color
        public Texture2D texture;
    }

    /// フレーム（ノードを囲む箱。Blender のフレームと同じく見た目だけのまとまり）
    /// bake がオンのときは「結果の焼き込み」: 中のノードの結果をテクスチャに焼いて、シェーダーではそのテクスチャを読む
    [Serializable]
    public class BNFrameData
    {
        public string id;
        public string label = "";
        public Rect rect;                                  // 中にノードがないときの位置と大きさ
        public List<string> nodes = new List<string>();    // 中のノードの ID
        public bool bake;
        public int bakeResolution = 1024;
        public bool bakeHDR;                               // 16bit 浮動小数（EXR）で保存する（0〜1 の外の値も保つ）
        public List<BNBakedOutput> baked = new List<BNBakedOutput>();
        public string bakedOwnerGuid = "";                 // 焼いたグラフの GUID（複製先・所有者不明の旧データでは使わない）
        public string bakedHash = "";                      // 焼いたときの中身のハッシュ（変わったら焼き直しが必要）
    }

    public enum BNRenderMethod { Opaque, AlphaClip, Dithered, Blended }
    /// DisableBatching タグ（Auto: オブジェクト座標などを使っていたら True）
    public enum BNBatching { Auto, Off, On, LODFading }

    [Serializable]
    public class BNSettings
    {
        public BNRenderMethod renderMethod = BNRenderMethod.Opaque;
        public float alphaClip = 0.5f;
        public CullMode cull = CullMode.Back;
        public bool castShadows = true;
        public bool zWriteWhenBlended = false;
        public bool discardInvisible = false;    // Blended: 何も見えない画素を捨てる（深度を書き込むとき、透明な部分が後ろの物を隠さない）
        public int queueOffset = 0;
        public bool additionalLights = true;
        public string vrcFallback = "Auto";
        public bool inlineConstants = false;     // 値を定数として埋め込む（速いが値の変更のたびに再コンパイル）
        public bool lockConstants = false;       // VRChat 用の定数ロック書き出し（値の埋め込みに加えて、分岐を決めるマテリアル共通の設定も定数にする。アップロード用）
        public bool outlineEnabled = true;
        public bool outlineNoShadows = false;    // アウトラインは影を受けない（影の取得と頂点ライトを省いて軽くする）
        // ステンシル（髪の上に目を描く等）
        public int stencilRef = 0;
        public CompareFunction stencilComp = CompareFunction.Always;
        public StencilOp stencilPass = StencilOp.Keep;
        public CompareFunction zTest = CompareFunction.LessEqual;
        // ワールド向け
        public bool lightmapSupport = false;     // ライトマップ・シャドウマスク・Meta パス（アバター用はオフのまま）
        public BNBatching disableBatching = BNBatching.Auto;
        public bool receiveShadows = true;
        public bool lodCrossFade = false;        // LOD グループのクロスフェード
        public string fallback = "";             // Fallback シェーダー（空ならなし）
        // テスト用: シェーダーコンパイラーの最適化を切る（巨大なグラフのコンパイルが速くなる代わりに実行時は重い。アップロード前にオフ）
        public bool skipOptimizations = false;
        // ノイズのオクターブ・Voronoi のループを展開する（実行時は少し速いが、プロシージャルを多く使うグラフはコンパイルが非常に遅くなる）
        public bool unrollLoops = false;
    }

    public class BNGraph : ScriptableObject
    {
        public List<BNNodeData> nodes = new List<BNNodeData>();
        public List<BNLinkData> links = new List<BNLinkData>();
        public List<BNFrameData> frames = new List<BNFrameData>();
        public BNSettings settings = new BNSettings();
        public Shader shader;
        public Material material;
        public Vector3 viewPosition = Vector3.zero;
        public Vector3 viewScale = Vector3.one;
        public bool autoCompile = true;
        public int nextId = 1;

        public BNNodeData Find(string id)
        {
            foreach (var n in nodes) if (n.id == id) return n;
            return null;
        }

        public BNFrameData FindFrame(string id)
        {
            if (frames == null) return null;
            foreach (var f in frames) if (f.id == id) return f;
            return null;
        }

        /// ノードが入っているフレーム（なければ null）
        public BNFrameData FrameOf(string nodeId)
        {
            if (frames == null) return null;
            foreach (var f in frames) if (f.nodes.Contains(nodeId)) return f;
            return null;
        }

        /// 新しいフレーム ID（焼き込んだテクスチャのプロパティ名に使う）
        public string NewFrameId()
        {
            string id;
            do { id = "F" + (nextId++); } while (FindFrame(id) != null);
            return id;
        }

        /// 新しいノード ID（マテリアルのプロパティ名に使うので変わらない値にする）
        public string NewId()
        {
            string id;
            do { id = "N" + (nextId++); } while (Find(id) != null);
            return id;
        }
    }

    /// 値の文字列表現（カルチャに依存しない）
    public static class BNFormat
    {
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;

        public static string F(float v) => v.ToString("R", CI);

        public static string I(int v) => v.ToString(CI);

        public static bool TryParseI(string s, out int value)
        {
            if (int.TryParse(s, NumberStyles.Integer, CI, out value)) return true;
            // 旧エクスポーターは RNA の整数も "2.0" のように保存していた。
            if (!decimal.TryParse(s, NumberStyles.Integer | NumberStyles.AllowDecimalPoint, CI, out var number) ||
                number != decimal.Truncate(number) || number < int.MinValue || number > int.MaxValue) return false;
            value = (int)number;
            return true;
        }

        public static float ParseF(string s, float def = 0f)
        {
            if (string.IsNullOrEmpty(s)) return def;
            var parts = s.Split(',');
            return float.TryParse(parts[0], NumberStyles.Float, CI, out var r) ? r : def;
        }

        public static float[] ParseArr(string s, int n, float[] def)
        {
            var r = new float[n];
            for (int i = 0; i < n; i++) r[i] = def != null && i < def.Length ? def[i] : 0f;
            if (string.IsNullOrEmpty(s)) return r;
            var parts = s.Split(',');
            for (int i = 0; i < n && i < parts.Length; i++)
                if (float.TryParse(parts[i], NumberStyles.Float, CI, out var v)) r[i] = v;
            return r;
        }

        public static string Arr(params float[] v)
        {
            var parts = new string[v.Length];
            for (int i = 0; i < v.Length; i++) parts[i] = F(v[i]);
            return string.Join(",", parts);
        }

        /// HLSL の浮動小数リテラル
        public static string H(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) v = 0f;
            var s = v.ToString("R", CI);
            if (s.Contains("E")) s = ((double)v).ToString("0.0################", CI);
            if (!s.Contains(".")) s += ".0";
            return s;
        }
    }
}
