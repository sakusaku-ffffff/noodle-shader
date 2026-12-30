// Noodle Shader — ノードごとの HLSL 出力
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace NoodleShader.NodeEditor
{
    public static class BNEmitters
    {
        static Dictionary<string, BNNodeDef> defs;

        static void E(string type, Action<BNFunc, BNNodeData> a)
        {
            if (defs.TryGetValue(type, out var d)) d.emit = a;
        }

        const string V0 = "float3(0.0, 0.0, 0.0)";

        public static void Attach(Dictionary<string, BNNodeDef> d)
        {
            defs = d;
            AttachInput();
            AttachBExtras();
            AttachShader();
            AttachTexture();
            AttachColor();
            AttachVector();
            AttachConverter();
            AttachLayout();
        }

        // ------------------------------------------------------------------ 入力
        static void AttachInput()
        {
            E("ShaderNodeTexCoord", (f, n) =>
            {
                foreach (var o in new[] { "Generated", "Normal", "Object" })
                    if (f.OutLinked(o)) f.ctx.UsesObjectSpace(f.Label + " (" + o + ")");
                f.Register("Generated", BNType.Vector, "bn_generated(IN)");
                f.Register("Normal", BNType.Vector, "bn_safe_normalize(IN.objN)");
                f.Register("UV", BNType.Vector, "float3(IN.uv0, 0.0)");
                f.Register("Object", BNType.Vector, "IN.objP");
                f.Register("Camera", BNType.Vector, "IN.camP");
                f.Register("Window", BNType.Vector, "IN.window");
                f.Register("Reflection", BNType.Vector, "(2.0 * dot(IN.N, IN.I) * IN.N - IN.I)");
            });
            E("ShaderNodeUVMap", (f, n) =>
            {
                int k = f.PropIndex("uv_map", "UV0", "UV1", "UV2", "UV3");
                f.Register("UV", BNType.Vector, $"float3(IN.uv{k}, 0.0)");
            });
            E("ShaderNodeVertexColor", (f, n) =>
            {
                // Blender のカラー属性（バイト）は sRGB で保存され、シェーダーではリニアで読まれる
                // 「そのまま」: 塗った・ベイクしたマスクを保存された値のまま使う
                if (f.Prop("color_space") == "RAW") f.Register("Color", BNType.Color, "float4(IN.vcol.rgb, 1.0)");
                else f.Register("Color", BNType.Color, "float4(bn_srgb_to_linear(IN.vcol.rgb), 1.0)");
                f.Register("Alpha", BNType.Float, "IN.vcol.a");
            });
            E("ShaderNodeNewGeometry", (f, n) =>
            {
                f.Register("Position", BNType.Vector, "IN.P");
                f.Register("Normal", BNType.Vector, "IN.N");
                f.Register("Tangent", BNType.Vector, "bn_safe_normalize(IN.T)");
                f.Register("True Normal", BNType.Vector, "IN.Ng");
                f.Register("Incoming", BNType.Vector, "IN.I");
                f.Register("Parametric", BNType.Vector, V0);
                f.Register("Backfacing", BNType.Float, "IN.backfacing");
                f.Register("Pointiness", BNType.Float, PointinessExpr(f));
                f.Register("Random Per Island", BNType.Float, "0.0");
            });
            E("ShaderNodeLayerWeight", (f, n) =>
            {
                var blend = f.InF("Blend");
                var nrm = f.InV("Normal");
                var fr = f.Decl("Fresnel");
                var fa = f.Decl("Facing");
                f.Line($"bn_layer_weight({blend}, IN.I, {nrm}, IN.backfacing > 0.5, {fr}, {fa});");
            });
            E("ShaderNodeFresnel", (f, n) =>
            {
                var ior = f.InF("IOR");
                var nrm = f.InV("Normal");
                f.Out("Fac", $"bn_fresnel_node({ior}, IN.I, {nrm}, IN.backfacing > 0.5)");
            });
            E("ShaderNodeCameraData", (f, n) =>
            {
                f.Register("View Vector", BNType.Vector, "bn_safe_normalize(IN.camP)");
                f.Register("View Z Depth", BNType.Float, "(-IN.camP.z)");
                f.Register("View Distance", BNType.Float, "length(IN.camP)");
            });
            E("ShaderNodeObjectInfo", (f, n) =>
            {
                int src = f.PropIndex("random_source", "ORIGIN", "PROPERTY");
                bool rnd = f.OutLinked("Random");
                if (f.OutLinked("Location")) f.ctx.UsesObjectSpace(f.Label);
                if (rnd) ObjectRandomProps(f.ctx, src);
                f.Register("Location", BNType.Vector, "IN.objOrigin");
                f.Register("Color", BNType.Color, "float4(1.0, 1.0, 1.0, 1.0)");
                f.Register("Alpha", BNType.Float, "1.0");
                f.Register("Material Index", BNType.Float, "0.0");
                f.Register("Random", BNType.Float, rnd ? $"bn_object_random(IN, {src})" : "0.0");
                // Blender の Pass Index の代わり: マテリアルプロパティ（MaterialPropertyBlock でオブジェクトごとに変えられる）
                if (f.OutLinked("Object Index"))
                {
                    f.ctx.AddProperty("_BN_ObjectIndex", $"_BN_ObjectIndex (\"{(BNLang.Ja ? "オブジェクトインデックス（Pass Index。MaterialPropertyBlock で変更）" : "Object Index (Pass Index, set via MaterialPropertyBlock)")}\", Float) = 0");
                    f.Register("Object Index", BNType.Float, "bn_object_index()");
                }
                else f.Register("Object Index", BNType.Float, "0.0");
            });
            E("ShaderNodeAttribute", EmitAttribute);
            E("ShaderNodeLightPath", (f, n) =>
            {
                // リアルタイムなのでレイは「カメラから」だけ。影のパスでは影のレイ、平面反射のカメラでは反射のレイ
                f.Register("Is Camera Ray", BNType.Float, "bn_is_camera_ray(L)");
                f.Register("Is Shadow Ray", BNType.Float, "bn_is_shadow_ray(L)");
                f.Register("Is Diffuse Ray", BNType.Float, "0.0");
                f.Register("Is Glossy Ray", BNType.Float, "bn_is_reflection_ray(L)");
                f.Register("Is Singular Ray", BNType.Float, "bn_is_reflection_ray(L)");
                f.Register("Is Reflection Ray", BNType.Float, "bn_is_reflection_ray(L)");
                f.Register("Is Transmission Ray", BNType.Float, "0.0");
                f.Register("Is Volume Scatter Ray", BNType.Float, "0.0");
                f.Register("Ray Length", BNType.Float, "length(IN.camP)");
                f.Register("Ray Depth", BNType.Float, "bn_is_reflection_ray(L)");
                f.Register("Diffuse Depth", BNType.Float, "0.0");
                f.Register("Glossy Depth", BNType.Float, "bn_is_reflection_ray(L)");
                f.Register("Transparent Depth", BNType.Float, "0.0");
                f.Register("Transmission Depth", BNType.Float, "0.0");
            });
            E("ShaderNodeAmbientOcclusion", (f, n) =>
            {
                f.Warn(BNLang.Ja ? "アンビエントオクルージョンノードは定数（AO = 1）として扱っています。ベイクした AO を画像テクスチャで使い、AO 出力ノードにつないでください"
                                 : "Ambient Occlusion node is treated as constant (AO = 1). Use a baked AO texture with the AO Output node");
                f.Register("Color", BNType.Color, f.InC("Color"));
                f.Register("AO", BNType.Float, "1.0");
            });
            E("ShaderNodeBevel", (f, n) =>
            {
                f.Warn(BNLang.Ja ? "ベベルは Cycles 専用です（入力の法線をそのまま返します）。モデリングするかノーマルマップにベイクしてください"
                                 : "Bevel is Cycles-only (returns the input normal). Model it or bake it to a normal map");
                f.Out("Normal", $"bn_safe_normalize({f.InV("Normal")})");
            });
            E("BNSceneDepth", (f, n) =>
            {
                f.ctx.Feature("SCENE_DEPTH");
                var dist = f.InF("Distance");
                var a = f.Decl("Scene Depth"); var b = f.Decl("Surface Depth"); var c = f.Decl("Thickness"); var d = f.Decl("Depth Fade");
                f.Line($"bn_scene_depth(IN, L, {dist}, {a}, {b}, {c}, {d});");
            });
            E("BNPlanarReflection", (f, n) =>
            {
                var nr = f.InV("Normal"); var dist = f.InF("Distortion"); var blur = f.InF("Blur");
                if (f.Prop("source") == "VRC_MIRROR")
                {
                    f.ctx.Feature("VRCMIRROR");
                    f.ctx.AddProperty("_ReflectionTex0", "[HideInInspector] _ReflectionTex0 (\"VRChat Mirror L\", 2D) = \"black\" {}");
                    f.ctx.AddProperty("_ReflectionTex1", "[HideInInspector] _ReflectionTex1 (\"VRChat Mirror R\", 2D) = \"black\" {}");
                    f.Out("Color", $"bn_vrc_mirror_reflection(IN, L, {nr}, {dist}, {blur})");
                }
                else
                {
                    bool ja = BNLang.Ja;
                    f.ctx.Feature("PLANAR");
                    f.ctx.AddProperty("_BN_PlanarReflTex", $"_BN_PlanarReflTex (\"{(ja ? "平面反射のテクスチャ（左目・単眼）" : "Planar Reflection Texture (Left / Mono)")}\", 2D) = \"black\" {{}}");
                    f.ctx.AddProperty("_BN_PlanarReflTexR", $"_BN_PlanarReflTexR (\"{(ja ? "平面反射のテクスチャ（右目）" : "Planar Reflection Texture (Right)")}\", 2D) = \"black\" {{}}");
                    f.ctx.AddProperty("_BN_PlanarReflStereo", $"[ToggleUI] _BN_PlanarReflStereo (\"{(ja ? "平面反射: 右目は別のテクスチャ" : "Planar Reflection: Separate Right Eye")}\", Float) = 0");
                    f.ctx.AddProperty("_BN_PlanarReflFlipX", $"[ToggleUI] _BN_PlanarReflFlipX (\"{(ja ? "平面反射: 左右反転して描いたテクスチャ" : "Planar Reflection: Flipped X")}\", Float) = 0");
                    f.Out("Color", $"bn_planar_reflection(IN, L, {nr}, {dist}, {blur})");
                }
            });
            E("ShaderNodeValue", (f, n) =>
            {
                float v = BNFormat.ParseF(n.GetProp("value", "0.5"), 0.5f);
                f.Register("Value", BNType.Float, ValueExpr(f, n, BNType.Float, new[] { v }, "#value"));
            });
            E("ShaderNodeRGB", (f, n) =>
            {
                var c = BNFormat.ParseArr(n.GetProp("color", "0.5,0.5,0.5,1"), 4, new[] { 0.5f, 0.5f, 0.5f, 1f });
                f.Register("Color", BNType.Color, ValueExpr(f, n, BNType.Color, c, "#color"));
            });
            E("BNTime", (f, n) =>
            {
                f.Register("Seconds", BNType.Float, "_Time.y");
                f.Register("Sine", BNType.Float, "sin(_Time.y)");
                f.Register("Cosine", BNType.Float, "cos(_Time.y)");
            });
            E("BNLightInfo", (f, n) =>
            {
                f.Register("Direction", BNType.Vector, "bn_light_dir_b(L)");
                f.Register("Color", BNType.Color, "float4(L.color, 1.0)");
                f.Register("Shadow", BNType.Float, "L.atten");
                f.Register("Ambient", BNType.Color, "bn_light_ambient(IN, L)");
            });
        }

        /// 凸部分: Blender でベイクした曲率（0.5 = 平ら、凸 > 0.5）を頂点カラー / UV から読む
        static string PointinessExpr(BNFunc f)
        {
            string raw;
            switch (f.Prop("pointiness_source"))
            {
                case "VCOL_R": raw = "IN.vcol.r"; break;
                case "VCOL_G": raw = "IN.vcol.g"; break;
                case "VCOL_B": raw = "IN.vcol.b"; break;
                case "VCOL_A": raw = "IN.vcol.a"; break;
                case "UV2_X": raw = "IN.uv2.x"; break;
                case "UV2_Y": raw = "IN.uv2.y"; break;
                case "UV3_X": raw = "IN.uv3.x"; break;
                case "UV3_Y": raw = "IN.uv3.y"; break;
                default: return "0.5";
            }
            return $"(0.5 + ({raw} - 0.5) * {BNFormat.H(f.PropFloat("pointiness_scale"))} + {BNFormat.H(f.PropFloat("pointiness_bias"))})";
        }

        /// オブジェクトのランダム用のマテリアルプロパティ
        static void ObjectRandomProps(BNCompileContext ctx, int src)
        {
            bool ja = BNLang.Ja;
            if (src == 1)
                ctx.AddProperty("_BN_ObjectRandom", $"_BN_ObjectRandom (\"{(ja ? "オブジェクトのランダム（MaterialPropertyBlock で変更）" : "Object Random (set via MaterialPropertyBlock)")}\", Range(0, 1)) = 0");
            else
                ctx.AddProperty("_BN_ObjectSeed", $"_BN_ObjectSeed (\"{(ja ? "オブジェクトのランダムのシード" : "Object Random Seed")}\", Float) = 0");
        }

        /// 属性: 名前を頂点カラー / UV / オブジェクトのランダム / マテリアルプロパティ（_attr_名前）に割り当てる
        static void EmitAttribute(BNFunc f, BNNodeData n)
        {
            var type = f.Prop("attribute_type");
            var name = (f.Prop("attribute_name") ?? "").Trim();
            var key = name.ToLowerInvariant();
            bool ja = BNLang.Ja;
            string c;
            switch (key)
            {
                case "": case "color": case "col": case "vcol": case "attribute": case "color_attribute":
                    c = "float4(bn_srgb_to_linear(IN.vcol.rgb), IN.vcol.a)"; break;
                case "uv0": case "uvmap": case "uv": c = "float4(IN.uv0, 0.0, 1.0)"; break;
                case "uv1": c = "float4(IN.uv1, 0.0, 1.0)"; break;
                case "uv2": c = "float4(IN.uv2, 0.0, 1.0)"; break;
                case "uv3": c = "float4(IN.uv3, 0.0, 1.0)"; break;
                case "random_object":
                    f.ctx.UsesObjectSpace(f.Label);
                    ObjectRandomProps(f.ctx, 0);
                    c = "bn_f2c(bn_object_random(IN, 0))"; break;
                default:
                    if (type == "GEOMETRY")
                    {
                        f.Warn((ja ? "属性ノード: Unity では読めないジオメトリの属性です（0 になります）: " : "Attribute node: geometry attribute not available in Unity (0): ") + name);
                        c = "float4(0.0, 0.0, 0.0, 1.0)";
                    }
                    else
                    {
                        // オブジェクト / インスタンサー / ビューレイヤーの属性はマテリアルプロパティ（MaterialPropertyBlock で変えられる）
                        var prop = "_attr_" + BNCompileContext.San(name);
                        if (f.ctx.Declare(prop, $"float4 {prop};"))
                            f.ctx.AddProperty(prop, $"{prop} (\"{(ja ? "属性: " : "Attribute: ")}{BNCompileContext.PropLabel(name)}\", Vector) = (0, 0, 0, 1)");
                        c = prop;
                    }
                    break;
            }
            var t = f.Tmp("float4", c);
            f.Register("Color", BNType.Color, $"float4({t}.rgb, 1.0)");
            f.Register("Vector", BNType.Vector, $"{t}.rgb");
            f.Register("Fac", BNType.Float, $"bn_v2f({t}.rgb)");
            f.Register("Alpha", BNType.Float, $"{t}.a");
        }

        /// 値ノード / RGB ノードの値。公開ならインスペクターに出るプロパティ
        static string ValueExpr(BNFunc f, BNNodeData n, BNType t, float[] v, string key)
        {
            var ctx = f.ctx;
            if (n.exposed)
            {
                var name = BNShaderGen.ExposedName(n, t == BNType.Float ? "_Value" : "_Color");
                var label = BNCompileContext.PropLabel(string.IsNullOrEmpty(n.label) ? name.TrimStart('_') : n.label);
                if (t == BNType.Float)
                {
                    if (ctx.Declare(name, $"float {name};"))
                    {
                        ctx.exposedProps.Add($"{name} (\"{label}\", Float) = {BNFormat.H(v[0])}");
                        ctx.AddBinding(new BNBinding { name = name, kind = BNBindKind.Float, nodeId = n.id, key = key, exposed = true, label = label });
                    }
                    return name;
                }
                if (ctx.Declare(name, $"float4 {name};"))
                {
                    // Color プロパティは sRGB として保存されるので、既定値もガンマ空間で書く
                    var g = new Color(v[0], v[1], v[2], v[3]).gamma;
                    ctx.exposedProps.Add($"[HDR] {name} (\"{label}\", Color) = ({BNFormat.H(g.r)}, {BNFormat.H(g.g)}, {BNFormat.H(g.b)}, {BNFormat.H(v[3])})");
                    ctx.AddBinding(new BNBinding { name = name, kind = BNBindKind.Color, nodeId = n.id, key = key, exposed = true, label = label });
                }
                return name;
            }
            if (ctx.inlineConstants) return BNFunc.Literal(t, v);
            var hn = "_" + f.Id + "_" + (t == BNType.Float ? "value" : "color");
            f.DeclareVectorUniform(hn, t, v, n.id, key);
            return hn;
        }

        // ------------------------------------------------------------------ シェーダー
        static void AttachShader()
        {
            E("ShaderNodeBsdfPrincipled", (f, n) =>
            {
                var vals = new Dictionary<string, string>();
                foreach (var id in new[] { "Base Color", "Metallic", "Roughness", "IOR", "Alpha", "Normal", "Subsurface Weight",
                    "Specular IOR Level", "Specular Tint", "Transmission Weight", "Coat Weight", "Coat Roughness", "Coat IOR", "Coat Tint",
                    "Coat Normal", "Sheen Weight", "Sheen Roughness", "Sheen Tint", "Emission Color", "Emission Strength" })
                {
                    // Subsurface Weight はこの下の SSS 近似で使う: ここではつないだ先の評価だけ（未接続の値は下で扱い、定数 0 ならプロパティを作らない）
                    if (id == "Subsurface Weight") { if (f.Linked(id)) f.In(id); continue; }
                    vals[id] = id == "Normal" || id == "Coat Normal" ? BsdfNormal(f, id) : f.In(id);
                }
                // 拡散の粗さ（Oren-Nayar）・異方性・薄膜干渉
                foreach (var id in new[] { "Diffuse Roughness", "Anisotropic", "Anisotropic Rotation", "Thin Film Thickness", "Thin Film IOR" })
                    vals[id] = f.In(id);
                vals["Tangent"] = f.InV("Tangent");
                WarnThinFilm(f, n);
                var p = "p" + f.Id;
                // ゼロで初期化しておく（あとで構造体にフィールドが増えても、未設定のまま渡してコンパイルエラーにならないように）
                f.Line($"BNPrincipled {p} = (BNPrincipled)0;");
                f.Line($"{p}.baseColor = ({vals["Base Color"]}).rgb;");
                f.Line($"{p}.metallic = {vals["Metallic"]};");
                f.Line($"{p}.roughness = {vals["Roughness"]};");
                f.Line($"{p}.ior = {vals["IOR"]};");
                f.Line($"{p}.alpha = {vals["Alpha"]};");
                f.Line($"{p}.N = {vals["Normal"]};");
                f.Line($"{p}.specularIorLevel = {vals["Specular IOR Level"]};");
                f.Line($"{p}.specularTint = ({vals["Specular Tint"]}).rgb;");
                f.Line($"{p}.transmission = {vals["Transmission Weight"]};");
                f.Line($"{p}.coatWeight = {vals["Coat Weight"]};");
                f.Line($"{p}.coatRoughness = {vals["Coat Roughness"]};");
                f.Line($"{p}.coatIor = {vals["Coat IOR"]};");
                f.Line($"{p}.coatTint = ({vals["Coat Tint"]}).rgb;");
                f.Line($"{p}.coatN = {vals["Coat Normal"]};");
                f.Line($"{p}.sheenWeight = {vals["Sheen Weight"]};");
                f.Line($"{p}.sheenRoughness = {vals["Sheen Roughness"]};");
                f.Line($"{p}.sheenTint = ({vals["Sheen Tint"]}).rgb;");
                f.Line($"{p}.emissionColor = ({vals["Emission Color"]}).rgb;");
                f.Line($"{p}.emissionStrength = {vals["Emission Strength"]};");
                f.Line($"{p}.diffuseRoughness = {vals["Diffuse Roughness"]};");
                f.Line($"{p}.anisotropic = {vals["Anisotropic"]};");
                f.Line($"{p}.anisotropicRotation = {vals["Anisotropic Rotation"]};");
                f.Line($"{p}.T = {vals["Tangent"]};");
                f.Line($"{p}.thinFilmThickness = {vals["Thin Film Thickness"]};");
                f.Line($"{p}.thinFilmIor = {vals["Thin Film IOR"]};");
                // Subsurface（SSS 近似: BNLighting.cginc の bn_sss_diffuse）。ウェイトが定数 0 なら、ほかの Subsurface 入力は評価しない
                if (f.InlineConst01("Subsurface Weight") == 0)
                {
                    f.Line($"{p}.subsurfaceWeight = 0.0;");
                    f.Line($"{p}.subsurfaceRadius = float3(0.0, 0.0, 0.0);");
                    f.Line($"{p}.subsurfaceScale = 0.0;");
                    f.Line($"{p}.subsurfaceAniso = 0.0;");
                }
                else
                {
                    f.Line($"{p}.subsurfaceWeight = {f.InF("Subsurface Weight")};");
                    f.Line($"{p}.subsurfaceRadius = {f.InV("Subsurface Radius")};");
                    f.Line($"{p}.subsurfaceScale = {f.InF("Subsurface Scale")};");
                    f.Line($"{p}.subsurfaceAniso = {f.InF("Subsurface Anisotropy")};");
                    if (f.Linked("Subsurface Weight") || BNFormat.ParseF(n.GetInput("Subsurface Weight")) > 0f)
                        f.Warn(BNLang.Ja ? "プリンシプルBSDF のサブサーフェスはリアルタイム近似です（ラップ拡散 + 半径による色付きの回り込み + 薄い部分の透過。Burley / ランダムウォークの拡散プロファイルではありません）"
                                         : "Principled BSDF Subsurface is a real-time approximation (wrapped diffuse + radius-tinted wrap + thin-part transmission), not a Burley / Random Walk profile");
                }
                // 強さがマテリアルのプロパティなら、あとから値だけ変えられるので常に放射ありとみなす（0 ならベイクは黒）
                if (f.Linked("Emission Strength") || !f.ctx.inlineConstants || BNFormat.ParseF(n.GetInput("Emission Strength")) > 0f)
                    if (!f.ctx.InputUpstreamHas(n.id, "Emission Color", "ShaderNodeShaderToRGB")) f.ctx.result.hasEmission = true;
                f.Out("BSDF", $"bn_bsdf_principled(IN, L, {p})");
            });
            E("ShaderNodeBsdfDiffuse", (f, n) =>
            {
                var c = f.InC("Color"); var r = f.InF("Roughness"); var nr = BsdfNormal(f, "Normal");
                f.Out("BSDF", $"bn_bsdf_diffuse(IN, L, {c}, {r}, {nr})");
            });
            E("ShaderNodeBsdfGlossy", (f, n) =>
            {
                // 異方性（Anisotropy / Rotation / Tangent）と分布（Beckmann / Ashikhmin-Shirley）を反映する
                var c = f.InC("Color"); var r = f.InF("Roughness"); var nr = BsdfNormal(f, "Normal");
                var an = f.InF("Anisotropy"); var rot = f.InF("Rotation"); var tg = f.InV("Tangent");
                f.Out("BSDF", $"bn_bsdf_glossy_ex(IN, L, {c}, {r}, {nr}, {tg}, {an}, {rot}, {SpecDist(f)})");
            });
            E("ShaderNodeBsdfMetallic", (f, n) =>
            {
                var r = f.InF("Roughness"); var nr = BsdfNormal(f, "Normal");
                var an = f.InF("Anisotropy"); var rot = f.InF("Rotation"); var tg = f.InV("Tangent");
                var tf = f.InF("Thin Film Thickness"); var tfi = f.InF("Thin Film IOR");
                WarnThinFilm(f, n);
                var extra = $"{tg}, {an}, {rot}, {SpecDist(f)}, {tf}, {tfi}";
                if (f.Prop("fresnel_type") == "PHYSICAL_CONDUCTOR")
                {
                    var ior = f.InV("IOR"); var ext = f.InV("Extinction");
                    f.Out("BSDF", $"bn_bsdf_metallic_physical_ex(IN, L, {ior}, {ext}, {r}, {nr}, {extra})");
                }
                else
                {
                    var bc = f.InC("Base Color"); var et = f.InC("Edge Tint");
                    f.Out("BSDF", $"bn_bsdf_metallic_ex(IN, L, {bc}, {et}, {r}, {nr}, {extra})");
                }
            });
            Action<BNFunc, BNNodeData> glass = (f, n) =>
            {
                bool refl = n.type == "ShaderNodeBsdfGlass";
                bool screen = f.PropBool("screen_refraction");
                if (screen) f.ctx.Feature("GRAB");
                else if (f.ctx.graph.settings.renderMethod != BNRenderMethod.Blended)
                    f.Warn(BNLang.Ja ? "ガラス / 屈折 BSDF の透過はレンダーメソッドが「ブレンド」のときだけ効きます（または「画面の屈折」をオン）"
                                     : "Glass / Refraction transmission needs the Blended render method (or Screen Refraction)");
                var c = f.InC("Color"); var r = f.InF("Roughness"); var ior = f.InF("IOR"); var nr = f.InV("Normal");
                // 分布 Beckmann は反射の NDF に反映（屈折 BSDF は反射がないので関係なし）
                f.Out("BSDF", $"bn_bsdf_glass_dist(IN, L, {c}, {r}, {ior}, {nr}, {f.B(refl)}, {f.B(screen)}, {SpecDist(f)})");
            };
            E("ShaderNodeBsdfGlass", glass);
            E("ShaderNodeBsdfRefraction", glass);
            E("ShaderNodeVolumeAbsorption", (f, n) =>
            {
                f.Out("Volume", $"bn_volume_absorption({f.InC("Color")}, {f.InF("Density")})");
            });
            E("ShaderNodeVolumeScatter", (f, n) =>
            {
                WarnVolumeAnisotropy(f, n);
                f.Out("Volume", $"bn_volume_scatter_g({f.InC("Color")}, {f.InF("Density")}, {f.InF("Anisotropy")})");
            });
            E("ShaderNodeVolumePrincipled", (f, n) =>
            {
                // 放射・黒体は面の後ろの厚みの分を積分して加算、異方性はメインライトの散乱に反映（環境光は等方）
                WarnVolumeAnisotropy(f, n);
                f.Out("Volume", $"bn_volume_principled_ex({f.InC("Color")}, {f.InF("Density")}, {f.InC("Absorption Color")}, {f.InF("Anisotropy")}, " +
                                $"{f.InC("Emission Color")}, {f.InF("Emission Strength")}, {f.InF("Blackbody Intensity")}, {f.InC("Blackbody Tint")}, {f.InF("Temperature")})");
            });
            E("ShaderNodeEmission", (f, n) =>
            {
                var c = f.InC("Color"); var s = f.InF("Strength");
                if (f.ctx.InputUpstreamHas(n.id, "Color", "ShaderNodeShaderToRGB"))
                {
                    // シェーダーをRGBに を経由した色（トゥーン）: 照明済みの色なので、Meta ではアルベドとして渡す
                    f.Out("Emission", $"bn_lit_color_to_closure(L, ({c}).rgb * ({s}))");
                    return;
                }
                f.ctx.result.hasEmission = true;
                f.Out("Emission", $"bn_cl_emission(L, ({c}).rgb, {s})");
            });
            E("ShaderNodeBsdfTransparent", (f, n) =>
            {
                var c = f.InC("Color");
                f.Out("BSDF", $"bn_cl_transparent(({c}).rgb)");
            });
            E("ShaderNodeMixShader", (f, n) =>
            {
                // 係数が定数 0 / 1 なら、使わない側は評価しない（上流のノードごと出力しない。結果は同じ）
                int k = f.InlineConst01("Fac");
                var fac = f.InF("Fac");
                var a = k == 1 ? "bn_cl_zero()" : f.InS("Shader");
                var b = k == 0 ? "bn_cl_zero()" : f.InS("Shader_001");
                f.Out("Shader", $"bn_cl_mix({fac}, {a}, {b})");
            });
            E("ShaderNodeAddShader", (f, n) =>
            {
                var a = f.InS("Shader"); var b = f.InS("Shader_001");
                f.Out("Shader", $"bn_cl_add({a}, {b})");
            });
            E("ShaderNodeShaderToRGB", (f, n) =>
            {
                var s = f.InS("Shader");
                var t = f.Tmp("float4", $"bn_shader_to_rgb({s})");
                f.Register("Color", BNType.Color, $"float4({t}.rgb, 1.0)");
                f.Register("Alpha", BNType.Float, $"{t}.a");
            });

            AttachHairC();   // Hair BSDF / Principled Hair BSDF（C担当。下の AttachHairC）
        }

        /// 光沢 / メタリック / グラスの分布 → bn_ggx_ex の dist（0 GGX・マルチスキャッター / 1 Beckmann / 2 Ashikhmin-Shirley）
        static string SpecDist(BNFunc f)
        {
            switch (f.Prop("distribution"))
            {
                case "BECKMANN": return "1.0";
                case "ASHIKHMIN_SHIRLEY": return "2.0";
                default: return "0.0";
            }
        }
        /// 薄膜干渉は Cycles の厳密な計算ではなく、1 層の Airy の式を RGB の代表波長で評価する近似なので、使っているときだけ知らせる
        static void WarnThinFilm(BNFunc f, BNNodeData n)
        {
            if (f.Linked("Thin Film Thickness") || BNFormat.ParseF(n.GetInput("Thin Film Thickness")) > 0f)
                f.Warn(BNLang.Ja ? "薄膜干渉は簡易近似です（1 層の Airy の式を RGB の 3 波長で評価。金属の基板は実数の屈折率で近似）"
                                 : "Thin film is a simplified approximation (single-layer Airy formula at 3 RGB wavelengths; metal substrate uses a real IOR)");
        }
        /// ボリュームの異方性（Henyey-Greenstein）はメインライトの散乱だけに反映し、環境光は等方散乱で近似する
        static void WarnVolumeAnisotropy(BNFunc f, BNNodeData n)
        {
            if (f.Linked("Anisotropy") || BNFormat.ParseF(n.GetInput("Anisotropy")) != 0f)
                f.Warn(BNLang.Ja ? "ボリュームの異方性（Henyey-Greenstein）はメインライトの散乱だけに反映し、環境光の散乱は等方で近似しています"
                                 : "Volume anisotropy (Henyey-Greenstein) is applied to the main light scattering only; ambient scattering is isotropic");
        }

        /// BSDF の法線: 未接続なら BN_NORMAL_UNLINKED（bn_shading_normal が補間した法線 IN.Nu をそのまま使い、正規化し直さない）。
        /// N を bn_shading_normal だけで使う BSDF 用（ガラスはフレネルにも使うので対象外）
        static string BsdfNormal(BNFunc f, string socket) => f.Linked(socket) ? f.InV(socket) : "BN_NORMAL_UNLINKED";

        // ------------------------------------------------------------------ テクスチャ
        static void AttachTexture()
        {
            E("ShaderNodeTexImage", EmitImage);

            E("ShaderNodeTexNoise", (f, n) =>
            {
                int dims = f.PropIndex("noise_dimensions", "1D", "2D", "3D", "4D") + 1;
                int type = f.PropIndex("noise_type", "FBM", "MULTIFRACTAL", "HYBRID_MULTIFRACTAL", "RIDGED_MULTIFRACTAL", "HETERO_TERRAIN");
                var vec = dims == 1 ? V0 : f.InV("Vector");
                var w = (dims == 1 || dims == 4) ? f.InF("W") : "0.0";
                var scale = f.InF("Scale"); var detail = f.InF("Detail"); var rough = f.InF("Roughness"); var lac = f.InF("Lacunarity");
                var offset = f.InOr("Offset", BNType.Float, "0.0");
                var gain = f.InOr("Gain", BNType.Float, "1.0");
                var dist = f.InF("Distortion");
                var fac = f.Decl("Fac");
                var col = f.Decl("Color");
                int channels = f.OutLinked("Color") ? 3 : 1;
                f.Line($"bn_node_noise({dims}, {vec}, {w}, {scale}, {detail}, {rough}, {lac}, {offset}, {gain}, {dist}, {type}, {f.B(f.PropBool("normalize"))}, {channels}, {fac}, {col});");
            });

            E("ShaderNodeTexVoronoi", (f, n) =>
            {
                int dims = f.PropIndex("voronoi_dimensions", "1D", "2D", "3D", "4D") + 1;
                int feature = f.PropIndex("feature", "F1", "F2", "SMOOTH_F1", "DISTANCE_TO_EDGE", "N_SPHERE_RADIUS");
                int metric = f.PropIndex("distance", "EUCLIDEAN", "MANHATTAN", "CHEBYCHEV", "MINKOWSKI");
                var vec = dims == 1 ? V0 : f.InV("Vector");
                var w = (dims == 1 || dims == 4) ? f.InF("W") : "0.0";
                var scale = f.InF("Scale");
                var detail = f.InOr("Detail", BNType.Float, "0.0");
                var rough = f.InOr("Roughness", BNType.Float, "0.5");
                var lac = f.InOr("Lacunarity", BNType.Float, "2.0");
                var smooth = f.InOr("Smoothness", BNType.Float, "1.0");
                var expo = f.InOr("Exponent", BNType.Float, "0.5");
                var rnd = f.InF("Randomness");
                var od = f.Decl("Distance"); var oc = f.Decl("Color"); var op = f.Decl("Position");
                var ow = f.Decl("W"); var orr = f.Decl("Radius");
                f.Line($"bn_node_voronoi({dims}, {feature}, {metric}, {vec}, {w}, {scale}, {detail}, {rough}, {lac}, {smooth}, {expo}, {rnd}, {f.B(f.PropBool("normalize"))}, {od}, {oc}, {op}, {ow}, {orr});");
            });

            E("ShaderNodeTexGradient", (f, n) =>
            {
                int t = f.PropIndex("gradient_type", "LINEAR", "QUADRATIC", "EASING", "DIAGONAL", "SPHERICAL", "QUADRATIC_SPHERE", "RADIAL");
                var vec = f.InV("Vector");
                f.Out("Fac", $"saturate(bn_gradient({t}, {vec}))");
                f.Register("Color", BNType.Color, $"bn_f2c({f.VarName("Fac")})");
            });

            E("ShaderNodeTexChecker", (f, n) =>
            {
                var vec = f.InV("Vector"); var c1 = f.InC("Color1"); var c2 = f.InC("Color2"); var s = f.InF("Scale");
                f.Out("Fac", $"bn_checker({vec} * {s})");
                f.Out("Color", $"float4(((({f.VarName("Fac")}) == 1.0) ? ({c1}) : ({c2})).rgb, 1.0)");
            });

            E("ShaderNodeTexWhiteNoise", (f, n) =>
            {
                int dims = f.PropIndex("noise_dimensions", "1D", "2D", "3D", "4D") + 1;
                var vec = dims == 1 ? V0 : f.InV("Vector");
                var w = (dims == 1 || dims == 4) ? f.InF("W") : "0.0";
                string k, sfx;
                switch (dims)
                {
                    case 1: k = w; sfx = "f"; break;
                    case 2: k = $"({vec}).xy"; sfx = "f2"; break;
                    case 4: k = $"float4({vec}, {w})"; sfx = "f4"; break;
                    default: k = vec; sfx = "f3"; break;
                }
                var key = f.Tmp(dims == 1 ? "float" : dims == 2 ? "float2" : dims == 3 ? "float3" : "float4", k);
                f.Out("Value", $"bn_hash_{sfx}_f({key})");
                f.Out("Color", $"float4(bn_hash_{sfx}_f3({key}), 1.0)");
            });

            E("ShaderNodeTexWave", (f, n) =>
            {
                int type = f.PropIndex("wave_type", "BANDS", "RINGS");
                int dir = type == 0 ? f.PropIndex("bands_direction", "X", "Y", "Z", "DIAGONAL") : f.PropIndex("rings_direction", "X", "Y", "Z", "SPHERICAL");
                int prof = f.PropIndex("wave_profile", "SIN", "SAW", "TRI");
                var vec = f.InV("Vector"); var s = f.InF("Scale"); var dist = f.InF("Distortion"); var det = f.InF("Detail");
                var ds = f.InF("Detail Scale"); var dr = f.InF("Detail Roughness"); var ph = f.InF("Phase Offset");
                f.Out("Fac", $"bn_wave({type}, {dir}, {prof}, {vec} * {s}, {dist}, {det}, {ds}, {dr}, {ph})");
                f.Register("Color", BNType.Color, $"bn_f2c({f.VarName("Fac")})");
            });

            E("ShaderNodeTexMagic", (f, n) =>
            {
                var vec = f.InV("Vector"); var s = f.InF("Scale"); var dist = f.InF("Distortion");
                int depth = Mathf.Clamp(f.PropInt("turbulence_depth"), 0, 10);
                var c = f.Tmp("float3", $"bn_magic({vec}, {s}, {dist}, {depth})");
                f.Register("Color", BNType.Color, $"float4({c}, 1.0)");
                f.Register("Fac", BNType.Float, $"bn_v2f({c})");
            });

            E("ShaderNodeTexBrick", (f, n) =>
            {
                var vec = f.InV("Vector"); var c1 = f.InC("Color1"); var c2 = f.InC("Color2"); var mo = f.InC("Mortar");
                var s = f.InF("Scale"); var ms = f.InF("Mortar Size"); var msm = f.InF("Mortar Smooth"); var bias = f.InF("Bias");
                var bw = f.InF("Brick Width"); var rh = f.InF("Row Height");
                var off = BNFormat.H(f.PropFloat("offset")); var sq = BNFormat.H(f.PropFloat("squash"));
                int offf = f.PropInt("offset_frequency"), sqf = f.PropInt("squash_frequency");
                var br = f.Tmp("float2", $"bn_brick({vec} * {s}, {ms}, {msm}, {bias}, {bw}, {rh}, {off}, {offf}, {sq}, {sqf})");
                f.Out("Color", $"float4(lerp(lerp(({c1}).rgb, ({c2}).rgb, {br}.x), ({mo}).rgb, {br}.y), 1.0)");
                f.Register("Fac", BNType.Float, $"{br}.y");
            });
        }

        // 画像テクスチャ
        static void EmitImage(BNFunc f, BNNodeData n)
        {
            var ctx = f.ctx;
            var tex = string.IsNullOrEmpty(n.propertyName) ? "_" + f.Id + "_Image" : BNShaderGen.ExposedName(n, "_" + f.Id + "_Image");
            var info = BNTexInfo.Of(n.texture);

            if (ctx.Declare(tex, $"Texture2D {tex}; SamplerState sampler{tex}; float4 {tex}_TexelSize;"))
            {
                string label = !string.IsNullOrEmpty(n.label) ? n.label : (n.texture != null ? n.texture.name : (BNLang.Ja ? "画像テクスチャ" : "Image Texture")) ;
                label = BNCompileContext.PropLabel(label + " (" + n.id + ")");
                ctx.exposedProps.Add($"[NoScaleOffset] {tex} (\"{label}\", 2D) = \"{(info.isNormalMap ? "bump" : "white")}\" {{}}");
                ctx.AddBinding(new BNBinding { name = tex, kind = BNBindKind.Texture, nodeId = n.id, key = "#image", exposed = false, label = label });
            }

            string interp = f.Prop("interpolation");
            string ext = f.Prop("extension");
            string proj = f.Prop("projection");
            string wrap = ext == "MIRROR" ? "mirror" : ext == "REPEAT" ? "repeat" : "clamp";
            string sampler;
            if (interp == "Closest")
            {
                sampler = $"bn_point_{wrap}_sampler";
                ctx.Declare(sampler, $"SamplerState {sampler};");
            }
            else if (wrap == "repeat" && n.GetProp("shared_sampler", "0") == "1")
            {
                // lilToon から変換したグラフのマスクなど（D3D11 のサンプラーは 16 個まで。BNLilConvert が付ける）
                sampler = "bn_trilinear_repeat_sampler";
                ctx.Declare(sampler, $"SamplerState {sampler};");
            }
            else if (wrap == "repeat") sampler = "sampler" + tex;
            else
            {
                sampler = $"bn_trilinear_{wrap}_sampler";
                ctx.Declare(sampler, $"SamplerState {sampler};");
            }

            string grad = null, hex = null;
            var vlink = ctx.LinkTo(n.id, "Vector");
            var vfrom = vlink != null && vlink.fromSocket == "Vector" && proj == "FLAT" ? ctx.Node(vlink.fromNode) : null;
            if (vfrom != null && (vfrom.type == "BNUntilingMap" || vfrom.type == "BNUntilingMapNoRotate"))
            {
                if (!f.vertex) grad = f.Eval(vfrom, "__grad", BNType.Color);
                // ヘックスタイリングのときは 3 か所を読んで混ぜる
                if (vfrom.type == "BNUntilingMapNoRotate") hex = f.Eval(vfrom, "__hex", BNType.Color);
            }
            Func<string, string> sample = uv =>
            {
                if (ext == "CLIP") uv = f.Tmp("float2", uv);
                string s;
                if (f.vertex) s = $"{tex}.SampleLevel({sampler}, {uv}, 0.0)";
                else if (grad != null && interp != "Cubic") s = $"{tex}.SampleGrad({sampler}, {uv}, ({grad}).xy, ({grad}).zw)";
                else if (interp == "Cubic") s = $"bn_tex_cubic({tex}, {sampler}, {uv}, {tex}_TexelSize)";
                else s = $"{tex}.Sample({sampler}, {uv})";
                if (ext == "CLIP") return $"(bn_uv_outside({uv}) ? float4(0.0, 0.0, 0.0, 0.0) : {s})";
                return s;
            };

            var co = f.Tmp("float3", f.InV("Vector"));
            string raw;
            switch (proj)
            {
                case "BOX":
                {
                    f.ctx.UsesObjectSpace(f.Label + " (Box)");
                    var nn = f.Tmp("float3", "bn_safe_normalize(IN.objN)");
                    var w = f.Tmp("float3", $"bn_box_weights({nn}, {BNFormat.H(f.PropFloat("projection_blend"))})");
                    var sx = sample($"float2(({nn}.x < 0.0) ? 1.0 - {co}.y : {co}.y, {co}.z)");
                    var sy = sample($"float2(({nn}.y > 0.0) ? 1.0 - {co}.x : {co}.x, {co}.z)");
                    var sz = sample($"float2(({nn}.z > 0.0) ? 1.0 - {co}.y : {co}.y, {co}.x)");
                    raw = f.Tmp("float4", $"{w}.x * {sx} + {w}.y * {sy} + {w}.z * {sz}");
                    break;
                }
                case "SPHERE": raw = f.Tmp("float4", sample($"bn_map_to_sphere({co})")); break;
                case "TUBE": raw = f.Tmp("float4", sample($"bn_map_to_tube({co})")); break;
                default:
                    if (hex != null)
                    {
                        var uv12 = f.Eval(vfrom, "__hexUV12", BNType.Color);
                        var uv3 = f.Eval(vfrom, "__hexUV3", BNType.Color);
                        var s1 = f.Tmp("float4", sample($"{uv12}.xy"));
                        var s2 = f.Tmp("float4", sample($"{uv12}.zw"));
                        var s3 = f.Tmp("float4", sample($"{uv3}.xy"));
                        raw = f.Tmp("float4", $"bn_hex_blend({s1}, {s2}, {s3}, {hex})");
                    }
                    else raw = f.Tmp("float4", sample($"{co}.xy"));
                    break;
            }

            bool wantSrgb = f.Prop("colorspace") != "Non-Color";
            string rgb = $"{raw}.rgb";
            string alpha = $"{raw}.a";
            if (info.isNormalMap)
            {
                // ノーマルマップとしてインポートされたテクスチャは圧縮形式なので生の RGB に戻す
                var un = f.Tmp("float4", $"bn_unpack_normal_texture({raw})");
                rgb = $"{un}.rgb";
                alpha = "1.0";
                if (wantSrgb) rgb = $"bn_srgb_to_linear({rgb})";
            }
            else if (info.valid)
            {
                if (info.sRGB && !wantSrgb) rgb = $"bn_linear_to_srgb({rgb})";
                else if (!info.sRGB && wantSrgb) rgb = $"bn_srgb_to_linear({rgb})";
            }
            // Blender: アルファ出力が未接続なら色はアルファを掛けた値になる（ストレートアルファの画像）
            bool premul = wantSrgb && f.Prop("alpha_mode") != "CHANNEL_PACKED" && !f.OutLinked("Alpha");
            f.Out("Color", premul ? $"float4(({rgb}) * {alpha}, 1.0)" : $"float4({rgb}, 1.0)");
            f.Register("Alpha", BNType.Float, alpha);
        }

        // ------------------------------------------------------------------ カラー
        static void AttachColor()
        {
            E("ShaderNodeMix", (f, n) =>
            {
                var dt = f.Prop("data_type");
                bool clampFac = f.PropBool("clamp_factor");
                // 係数が定数 0 / 1 なら、使わない側は評価しない（0 を入れる。上流のノードごと出力しない）
                if (dt == "FLOAT")
                {
                    int k = f.InlineConst01("Factor_Float");
                    var fac = f.InF("Factor_Float"); if (clampFac) fac = $"saturate({fac})";
                    var a = k == 1 ? "0.0" : f.InF("A_Float"); var b = k == 0 ? "0.0" : f.InF("B_Float");
                    f.Out("Result_Float", $"lerp({a}, {b}, {fac})");
                }
                else if (dt == "VECTOR")
                {
                    var fs = f.Prop("factor_mode") == "NON_UNIFORM" ? "Factor_Vector" : "Factor_Float";
                    int k = f.InlineConst01(fs);
                    string fac = fs == "Factor_Vector" ? f.InV(fs) : f.InF(fs);
                    if (clampFac) fac = $"saturate({fac})";
                    var a = k == 1 ? V0 : f.InV("A_Vector"); var b = k == 0 ? V0 : f.InV("B_Vector");
                    f.Out("Result_Vector", $"lerp({a}, {b}, {fac})");
                }
                else
                {
                    int mode = Math.Max(0, Array.IndexOf(BNLibrary.BlendModes, f.Prop("blend_type")));
                    // 係数 0 ではどのブレンドも B を使わない。係数 1 で A を使わないのはミックス（BN_MIX_BLEND）だけ
                    int k = f.InlineConst01("Factor_Float");
                    var fac = f.InF("Factor_Float"); if (clampFac) fac = $"saturate({fac})";
                    var a = k == 1 && mode == 0 ? BNFunc.Zero(BNType.Color) : f.InC("A_Color");
                    var b = k == 0 ? BNFunc.Zero(BNType.Color) : f.InC("B_Color");
                    var e = $"bn_mix_color({mode}, {fac}, ({a}).rgb, ({b}).rgb)";
                    if (f.PropBool("clamp_result")) e = $"saturate({e})";
                    f.Out("Result_Color", $"float4({e}, 1.0)");
                }
            });
            E("ShaderNodeRGBCurve", EmitCurve);

            E("ShaderNodeHueSaturation", (f, n) =>
            {
                var h = f.InF("Hue"); var s = f.InF("Saturation"); var v = f.InF("Value"); var fac = f.InF("Fac");
                var c = f.Tmp("float4", f.InC("Color"));
                f.Out("Color", $"float4(bn_hsv_node({c}.rgb, {h}, {s}, {v}, {fac}), {c}.a)");
            });
            E("ShaderNodeInvert", (f, n) =>
            {
                var fac = f.InF("Fac"); var c = f.Tmp("float4", f.InC("Color"));
                f.Out("Color", $"float4(bn_invert({c}.rgb, {fac}), {c}.a)");
            });
            E("ShaderNodeBrightContrast", (f, n) =>
            {
                var c = f.Tmp("float4", f.InC("Color")); var b = f.InF("Bright"); var k = f.InF("Contrast");
                f.Out("Color", $"float4(bn_bright_contrast({c}.rgb, {b}, {k}), {c}.a)");
            });
            E("ShaderNodeGamma", (f, n) =>
            {
                var c = f.Tmp("float4", f.InC("Color")); var g = f.InF("Gamma");
                f.Out("Color", $"float4(bn_gamma({c}.rgb, {g}), {c}.a)");
            });
        }

        // ------------------------------------------------------------------ ベクトル
        static void AttachVector()
        {
            E("ShaderNodeMapping", (f, n) =>
            {
                int t = f.PropIndex("vector_type", "POINT", "TEXTURE", "VECTOR", "NORMAL");
                var v = f.InV("Vector");
                var loc = f.InOr("Location", BNType.Vector, V0);
                var rot = f.InV("Rotation"); var s = f.InV("Scale");
                f.Out("Vector", $"bn_mapping({t}, {v}, {loc}, {rot}, {s})");
            });
            E("BNUntilingMap", (f, n) =>
            {
                var v = f.Tmp("float3", f.InV("Vector"));
                var sc = f.Tmp("float", f.InF("Scale"));
                var wob = f.InF("Edge Wobble"); var bl = f.InF("Edge Blend"); var bs = f.InF("Blend Scale");
                var hs = f.InF("Hide Seams"); var seed = f.InF("Seed");
                var ov = f.Decl("Vector");
                var oc = f.Decl("Colour Per Cell");
                var ang = "a" + f.Id; var k = "k" + f.Id;
                f.Line($"float {ang}, {k};");
                f.Line($"bn_untiling_map({v}, {sc}, {wob}, {bl}, {bs}, {hs}, {seed}, {ov}, {oc}, {ang}, {k});");
                // 画像テクスチャがこの座標を使うとき、セルの境目でミップが崩れないようにする微分
                if (!f.vertex) f.OutT("__grad", BNType.Color, $"bn_untiling_grad({v}, {ang}, {k})");
            });
            E("BNUntilingMapNoRotate", (f, n) =>
            {
                var v = f.Tmp("float3", f.InV("Vector"));
                var sc = f.Tmp("float", f.InF("Scale"));
                var cs = f.InF("Cell Size"); var seed = f.InF("Seed");
                var ov = f.Decl("Vector");
                var oc = f.Decl("Colour Per Cell");
                if (f.Prop("mode") == "GRID")
                {
                    var dx = f.InF("Divisions X"); var dy = f.InF("Divisions Y");
                    f.Line($"bn_untiling_grid({v}, {sc}, {cs}, {dx}, {dy}, {seed}, {ov}, {oc});");
                }
                else
                {
                    var bl = f.InF("Edge Blend");
                    var uv12 = "h" + f.Id + "_uv12"; var uv3 = "h" + f.Id + "_uv3"; var w = "h" + f.Id + "_w";
                    f.Line($"float4 {uv12}, {uv3}, {w};");
                    f.Line($"bn_untiling_hex({v}, {sc}, {cs}, {bl}, {seed}, {ov}, {oc}, {uv12}, {uv3}, {w});");
                    // 画像テクスチャが読む 3 か所の座標と重み
                    f.Register("__hexUV12", BNType.Color, uv12);
                    f.Register("__hexUV3", BNType.Color, uv3);
                    f.Register("__hex", BNType.Color, w);
                }
                // セルごとのずれは一定なので、ミップ選択にはずらす前の座標の微分を使う
                if (!f.vertex) f.OutT("__grad", BNType.Color, $"float4(ddx({v}.xy * {sc}), ddy({v}.xy * {sc}))");
            });
            E("ShaderNodeVectorCurve", EmitCurve);
            E("ShaderNodeNormalMap", (f, n) =>
            {
                int space = f.PropIndex("space", "TANGENT", "OBJECT", "WORLD", "BLENDER_OBJECT", "BLENDER_WORLD");
                if (space == 1 || space == 3) f.ctx.UsesObjectSpace(f.Label);
                var s = f.InF("Strength");
                var c = f.InC("Color");
                if (f.Prop("convention") == "DIRECTX") { var t = f.Tmp("float4", c); c = $"float4({t}.r, 1.0 - {t}.g, {t}.b, {t}.a)"; }
                f.Out("Normal", $"bn_normal_map(IN, {space}, {c}, {s})");
            });
            E("ShaderNodeBump", (f, n) =>
            {
                var nr = f.InV("Normal");
                if (f.vertex) { f.Out("Normal", nr); return; }
                var s = f.InF("Strength"); var d = f.InF("Distance"); var h = f.InF("Height");
                f.Out("Normal", $"bn_bump(IN, {s}, {d}, {h}, {nr}, {f.B(f.PropBool("invert"))})");
            });
            E("ShaderNodeVectorMath", (f, n) =>
            {
                int op = Math.Max(0, Array.IndexOf(BNLibrary.VMathOps, f.Prop("operation")));
                var a = f.InV("Vector");
                var b = f.InOr("Vector_001", BNType.Vector, V0);
                var c = f.InOr("Vector_002", BNType.Vector, V0);
                var s = f.InOr("Scale", BNType.Float, "1.0");
                var val = f.Decl("Value");
                f.Out("Vector", $"bn_vmath({op}, {a}, {b}, {c}, {s}, {val})");
            });
            E("ShaderNodeVectorRotate", (f, n) =>
            {
                int t = f.PropIndex("rotation_type", "AXIS_ANGLE", "X_AXIS", "Y_AXIS", "Z_AXIS", "EULER_XYZ");
                var v = f.InV("Vector"); var c = f.InV("Center");
                var ax = f.InOr("Axis", BNType.Vector, "float3(0.0, 0.0, 1.0)");
                var an = f.InOr("Angle", BNType.Float, "0.0");
                var rot = f.InOr("Rotation", BNType.Vector, V0);
                f.Out("Vector", $"bn_vector_rotate({t}, {v}, {c}, {ax}, {an}, {rot}, {f.B(f.PropBool("invert"))})");
            });
            E("ShaderNodeVectorTransform", (f, n) =>
            {
                int t = f.PropIndex("vector_type", "POINT", "VECTOR", "NORMAL");
                int from = f.PropIndex("convert_from", "WORLD", "OBJECT", "CAMERA");
                int to = f.PropIndex("convert_to", "WORLD", "OBJECT", "CAMERA");
                if (from != to && (from == 1 || to == 1)) f.ctx.UsesObjectSpace(f.Label);
                var v = f.InV("Vector");
                f.Out("Vector", $"bn_vector_transform({t}, {from}, {to}, {v})");
            });
            E("ShaderNodeNormal", (f, n) =>
            {
                var dir = BNFormat.ParseArr(n.GetProp("direction", "0,0,1"), 3, new[] { 0f, 0f, 1f });
                var len = Mathf.Sqrt(dir[0] * dir[0] + dir[1] * dir[1] + dir[2] * dir[2]);
                if (len > 1e-6f) for (int i = 0; i < 3; i++) dir[i] /= len;
                string d;
                if (f.ctx.inlineConstants) d = BNFunc.Literal(BNType.Vector, dir);
                else
                {
                    var name = "_" + f.Id + "_direction";
                    f.DeclareVectorUniform(name, BNType.Vector, dir, n.id, "#direction");
                    d = $"bn_safe_normalize({name}.xyz)";
                }
                var inp = f.InV("Normal");
                f.Out("Normal", d);
                f.Out("Dot", $"dot({f.VarName("Normal")}, bn_safe_normalize({inp}))");
            });
        }

        // ------------------------------------------------------------------ コンバーター
        static void AttachConverter()
        {
            E("ShaderNodeMath", (f, n) =>
            {
                int op = Math.Max(0, Array.IndexOf(BNLibrary.MathOps, f.Prop("operation")));
                // 掛け算で片方が定数 0 なら、もう片方は評価しない（0 を入れる。Cycles の定数畳み込みと同じく結果は 0）
                bool mul0 = op == 2 && (f.InlineConst01("Value") == 0 || f.InlineConst01("Value_001") == 0);
                var a = mul0 ? "0.0" : f.InF("Value");
                var b = mul0 ? "0.0" : f.InOr("Value_001", BNType.Float, "0.0");
                var c = f.InOr("Value_002", BNType.Float, "0.0");
                var e = $"bn_math({op}, {a}, {b}, {c})";
                if (f.PropBool("use_clamp")) e = $"saturate({e})";
                f.Out("Value", e);
            });
            E("ShaderNodeMapRange", (f, n) =>
            {
                int it = f.PropIndex("interpolation_type", "LINEAR", "STEPPED", "SMOOTHSTEP", "SMOOTHERSTEP");
                var cl = f.B(f.PropBool("clamp"));
                if (f.Prop("data_type") == "FLOAT_VECTOR")
                {
                    var v = f.InV("Vector"); var a = f.InV("From_Min_FLOAT3"); var b = f.InV("From_Max_FLOAT3");
                    var c = f.InV("To_Min_FLOAT3"); var d = f.InV("To_Max_FLOAT3");
                    var st = f.InOr("Steps_FLOAT3", BNType.Vector, "float3(4.0, 4.0, 4.0)");
                    f.Out("Vector", $"bn_map_range3({it}, {v}, {a}, {b}, {c}, {d}, {st}, {cl})");
                }
                else
                {
                    var v = f.InF("Value"); var a = f.InF("From Min"); var b = f.InF("From Max");
                    var c = f.InF("To Min"); var d = f.InF("To Max");
                    var st = f.InOr("Steps", BNType.Float, "4.0");
                    f.Out("Result", $"bn_map_range({it}, {v}, {a}, {b}, {c}, {d}, {st}, {cl})");
                }
            });
            E("ShaderNodeClamp", (f, n) =>
            {
                int t = f.PropIndex("clamp_type", "MINMAX", "RANGE");
                var v = f.InF("Value"); var a = f.InF("Min"); var b = f.InF("Max");
                f.Out("Result", $"bn_clamp_node({t}, {v}, {a}, {b})");
            });
            E("ShaderNodeValToRGB", EmitRamp);
            E("ShaderNodeFloatCurve", EmitCurve);
            E("ShaderNodeCombineXYZ", (f, n) =>
            {
                var x = f.InF("X"); var y = f.InF("Y"); var z = f.InF("Z");
                f.Out("Vector", $"float3({x}, {y}, {z})");
            });
            E("ShaderNodeSeparateXYZ", (f, n) =>
            {
                var v = f.Tmp("float3", f.InV("Vector"));
                f.Register("X", BNType.Float, $"{v}.x");
                f.Register("Y", BNType.Float, $"{v}.y");
                f.Register("Z", BNType.Float, $"{v}.z");
            });
            E("ShaderNodeCombineColor", (f, n) =>
            {
                var r = f.InF("Red"); var g = f.InF("Green"); var b = f.InF("Blue");
                var m = f.Prop("mode");
                var e = $"float3({r}, {g}, {b})";
                if (m == "HSV") e = $"bn_hsv_to_rgb({e})";
                else if (m == "HSL") e = $"bn_hsl_to_rgb({e})";
                f.Out("Color", $"float4({e}, 1.0)");
            });
            E("ShaderNodeSeparateColor", (f, n) =>
            {
                var c = f.InC("Color");
                var m = f.Prop("mode");
                var e = $"({c}).rgb";
                if (m == "HSV") e = $"bn_rgb_to_hsv({e})";
                else if (m == "HSL") e = $"bn_rgb_to_hsl({e})";
                var t = f.Tmp("float3", e);
                f.Register("Red", BNType.Float, $"{t}.x");
                f.Register("Green", BNType.Float, $"{t}.y");
                f.Register("Blue", BNType.Float, $"{t}.z");
            });
            E("ShaderNodeRGBToBW", (f, n) =>
            {
                var c = f.InC("Color");
                f.Out("Val", $"bn_c2f({c})");
            });
            E("ShaderNodeBlackbody", (f, n) =>
            {
                var t = f.InF("Temperature");
                f.Out("Color", $"float4(bn_blackbody({t}), 1.0)");
            });
        }

        /// RGB カーブ / ベクトルカーブ / フロートカーブ: CPU で 256 段のテーブルにして埋め込む（カーブを変えると再コンパイル）
        static void EmitCurve(BNFunc f, BNNodeData n)
        {
            var tbl = BNCurves.Table(n, out float minX, out float maxX);
            bool ext = f.Prop("extend") == "EXTRAPOLATED";
            int cnt = BNCurves.TableSize;
            var name = "bn_curve_" + f.Id;
            var vals = new List<string>();
            foreach (var t in tbl)
                vals.Add(t.Length == 1 ? BNFormat.H(t[0]) : $"float3({BNFormat.H(t[0])}, {BNFormat.H(t[1])}, {BNFormat.H(t[2])})");
            string et = tbl[0].Length == 1 ? "float" : "float3";
            var sbv = new System.Text.StringBuilder();
            for (int i = 0; i < vals.Count; i++) { if (i > 0) sbv.Append(i % 8 == 0 ? ",\n    " : ", "); sbv.Append(vals[i]); }
            f.ctx.Declare(name, $"static const {et} {name}[{cnt}] = {{\n    {sbv}\n}};");
            string range = BNFormat.H(maxX - minX), mn = BNFormat.H(minX);
            // rgb_ramp_lookup と同じ: 0〜1 の外は外挿（設定がオンなら）、中は線形補間
            Func<string, string, string> lookup = (x, comp) =>
            {
                var r = f.Tmp("float", $"(({x}) - {mn}) / {range}");
                var o = f.Tmp("float", "0.0");
                var a = f.Tmp("float", $"saturate({r}) * {cnt - 1}.0");
                var i = f.Tmp("int", $"clamp((int){a}, 0, {cnt - 1})");
                f.Line($"{o} = lerp({name}[{i}]{comp}, {name}[min({i} + 1, {cnt - 1})]{comp}, {a} - (float){i});");
                if (ext)
                {
                    f.Line($"if ({r} < 0.0) {o} = {name}[0]{comp} + ({name}[0]{comp} - {name}[1]{comp}) * (-{r}) * {cnt - 1}.0;");
                    f.Line($"else if ({r} > 1.0) {o} = {name}[{cnt - 1}]{comp} + ({name}[{cnt - 1}]{comp} - {name}[{cnt - 2}]{comp}) * ({r} - 1.0) * {cnt - 1}.0;");
                }
                return o;
            };
            if (n.type == "ShaderNodeFloatCurve")
            {
                var fac = f.InF("Factor"); var v = f.Tmp("float", f.InF("Value"));
                var o = lookup(v, "");
                f.Out("Value", $"lerp({v}, {o}, {fac})");
            }
            else if (n.type == "ShaderNodeVectorCurve")
            {
                var fac = f.InF("Fac"); var v = f.Tmp("float3", f.InV("Vector"));
                var x = lookup($"{v}.x", ".x"); var y = lookup($"{v}.y", ".y"); var z = lookup($"{v}.z", ".z");
                f.Out("Vector", $"lerp({v}, float3({x}, {y}, {z}), {fac})");
            }
            else
            {
                var fac = f.InF("Fac"); var c = f.Tmp("float4", f.InC("Color"));
                var x = lookup($"{c}.r", ".x"); var y = lookup($"{c}.g", ".y"); var z = lookup($"{c}.b", ".z");
                f.Out("Color", $"float4(lerp({c}.rgb, float3({x}, {y}, {z}), {fac}), {c}.a)");
            }
        }

        /// カラーランプの既定（黒 → 白）
        public static void EnsureRamp(BNNodeData n)
        {
            if (n.ramp == null) n.ramp = new List<BNRampStop>();
            if (n.ramp.Count == 0)
            {
                n.ramp.Add(new BNRampStop { pos = 0f, color = new Color(0f, 0f, 0f, 1f) });
                n.ramp.Add(new BNRampStop { pos = 1f, color = new Color(1f, 1f, 1f, 1f) });
            }
        }

        static void EmitRamp(BNFunc f, BNNodeData n)
        {
            var stops = n.ramp != null && n.ramp.Count > 0 ? n.ramp.OrderBy(s => s.pos).ToList()
                : new List<BNRampStop> { new BNRampStop { pos = 0f, color = Color.black }, new BNRampStop { pos = 1f, color = Color.white } };
            int cnt = stops.Count;
            var cols = new string[cnt];
            var poss = new string[cnt];
            for (int i = 0; i < cnt; i++)
            {
                var c = stops[i].color;
                if (f.ctx.inlineConstants)
                {
                    cols[i] = BNFunc.Literal(BNType.Color, new[] { c.r, c.g, c.b, c.a });
                    poss[i] = BNFormat.H(stops[i].pos);
                }
                else
                {
                    var cn = "_" + f.Id + "_ramp" + i;
                    var pn = "_" + f.Id + "_rampPos" + i;
                    f.DeclareVectorUniform(cn, BNType.Color, new[] { c.r, c.g, c.b, c.a }, n.id, "#ramp" + i);
                    f.DeclareVectorUniform(pn, BNType.Float, new[] { stops[i].pos }, n.id, "#rampPos" + i);
                    cols[i] = cn; poss[i] = pn;
                }
            }
            // Cycles は 0〜1 に制限した係数で 256 段のテーブルを引く
            var t = f.Tmp("float", $"saturate({f.InF("Fac")})");
            var res = f.VarName("Color") + "_rgba";
            var interp = f.Prop("interpolation");
            string id = f.Id;
            if (interp == "B_SPLINE" || interp == "CARDINAL")
            {
                // BKE_colorband_evaluate と同じ: 最初と最後の外側に仮想のストップ（位置 0 / 1）を置き、前後 4 点で補間して 0〜1 に制限
                var ra = "rc" + id; var rp = "rp" + id;
                f.Line($"float4 {ra}[{cnt}] = {{ {string.Join(", ", cols)} }};");
                f.Line($"float {rp}[{cnt}] = {{ {string.Join(", ", poss)} }};");
                f.Line($"int a{id} = 0;");
                f.Line($"[unroll] for (int j{id} = 0; j{id} < {cnt}; j{id}++) a{id} += ({rp}[j{id}] <= {t}) ? 1 : 0;");
                f.Line($"float4 c1{id}, c2{id}; float p1{id}, p2{id};");
                f.Line($"if (a{id} >= {cnt}) {{ c2{id} = {ra}[{cnt - 1}]; p2{id} = {rp}[{cnt - 1}]; c1{id} = c2{id}; p1{id} = 1.0; }}");
                f.Line($"else if (a{id} == 0) {{ c1{id} = {ra}[0]; p1{id} = {rp}[0]; c2{id} = c1{id}; p2{id} = 0.0; }}");
                f.Line($"else {{ c1{id} = {ra}[a{id}]; p1{id} = {rp}[a{id}]; c2{id} = {ra}[a{id} - 1]; p2{id} = {rp}[a{id} - 1]; }}");
                f.Line($"float u{id} = (p2{id} != p1{id}) ? ({t} - p1{id}) / (p2{id} - p1{id}) : ((a{id} != {cnt}) ? 0.0 : 1.0);");
                f.Line($"float4 c0{id} = (a{id} >= {cnt - 1}) ? c1{id} : {ra}[min(a{id} + 1, {cnt - 1})];");
                f.Line($"float4 c3{id} = (a{id} < 2) ? c2{id} : {ra}[max(a{id} - 2, 0)];");
                f.Line($"float4 w{id} = bn_ramp_weights(saturate(u{id}), {(interp == "CARDINAL" ? 1 : 0)});");
                f.Line($"float4 {res} = saturate(w{id}.w * c3{id} + w{id}.z * c2{id} + w{id}.y * c1{id} + w{id}.x * c0{id});");
            }
            else
            {
                string tt = t;
                if (interp == "CONSTANT") tt = f.Tmp("float", $"floor({t} * 255.0) / 255.0");   // 補間なしのテーブル参照と同じ段差
                f.Line($"float4 {res} = {cols[0]};");
                for (int i = 1; i < cnt; i++)
                {
                    if (interp == "CONSTANT")
                        f.Line($"{res} = ({tt} >= {poss[i]}) ? {cols[i]} : {res};");
                    else
                    {
                        var u = $"saturate(({tt} - {poss[i - 1]}) / max({poss[i]} - {poss[i - 1]}, 1e-8))";
                        if (interp == "EASE") u = $"bn_ease({u})";
                        f.Line($"{res} = lerp({res}, {cols[i]}, {u});");
                    }
                }
            }
            f.Register("Color", BNType.Color, $"float4({res}.rgb, 1.0)");
            f.Register("Alpha", BNType.Float, $"{res}.a");
        }

        // ------------------------------------------------------------------ Blender 互換ノードの追加（Translucent / Toon / Sheen / SSS / Tangent / Wireframe / Light Falloff）
        static void AttachBExtras()
        {
            E("ShaderNodeBsdfTranslucent", (f, n) =>
            {
                var c = f.InC("Color"); var nr = BsdfNormal(f, "Normal");
                f.Out("BSDF", $"bn_bsdf_translucent(IN, L, {c}, {nr})");
            });
            E("ShaderNodeBsdfToon", (f, n) =>
            {
                bool glossy = f.Prop("component") == "GLOSSY";
                var c = f.InC("Color"); var size = f.InF("Size"); var sm = f.InF("Smooth"); var nr = BsdfNormal(f, "Normal");
                f.Out("BSDF", $"bn_bsdf_toon(IN, L, {c}, {size}, {sm}, {nr}, {f.B(glossy)})");
            });
            E("ShaderNodeBsdfSheen", (f, n) =>
            {
                bool micro = f.Prop("distribution") != "ASHIKHMIN";
                var c = f.InC("Color"); var r = f.InF("Roughness"); var nr = BsdfNormal(f, "Normal");
                f.Out("BSDF", $"bn_bsdf_sheen(IN, L, {c}, {r}, {nr}, {f.B(micro)})");
            });
            E("ShaderNodeSubsurfaceScattering", (f, n) =>
            {
                f.Warn(BNLang.Ja ? "サブサーフェススキャタリングはリアルタイム近似です（ラップ拡散 + 半径による色付きの回り込み + 薄い部分の透過。Burley / ランダムウォークの拡散プロファイルと IOR は使いません）"
                                 : "Subsurface Scattering is a real-time approximation (wrapped diffuse + radius-tinted wrap + thin-part transmission); falloff profiles and IOR are ignored");
                var c = f.InC("Color"); var rad = f.InV("Radius"); var sc = f.InF("Scale"); var an = f.InF("Anisotropy"); var nr = BsdfNormal(f, "Normal");
                f.Out("BSDF", $"bn_bsdf_sss(IN, L, {c}, {rad}, {sc}, {an}, {nr})");
            });
            E("ShaderNodeTangent", (f, n) =>
            {
                if (f.Prop("direction_type") == "UV_MAP")
                {
                    int k = f.PropIndex("uv_map", "UV0", "UV1", "UV2", "UV3");
                    f.Out("Tangent", k == 0 ? "bn_tangent_uv0(IN)" : $"bn_tangent_from_uv(IN, IN.uv{k})");
                }
                else
                {
                    f.ctx.UsesObjectSpace(f.Label);
                    int axis = f.PropIndex("axis", "X", "Y", "Z");
                    f.Out("Tangent", $"bn_tangent_radial(IN, {axis})");
                }
            });
            E("ShaderNodeWireframe", (f, n) =>
            {
                f.Warn(BNLang.Ja ? "ワイヤーフレームは近似です（重心座標がないので、画面空間の微分で面の向きが変わる辺（折れ目）だけを約 2 ピクセルの線で出します。平らな面の中の辺は出ません）"
                                 : "Wireframe is approximated with screen-space derivatives: only creased edges are drawn, about 2 pixels wide (edges inside flat faces are not shown)");
                var size = f.InF("Size");
                f.Out("Fac", $"bn_wireframe(IN, {size}, {f.B(f.PropBool("use_pixel_size"))})");
            });
            E("ShaderNodeLightFalloff", (f, n) =>
            {
                var strength = f.InF("Strength"); var sm = f.InF("Smooth");
                var q = f.Decl("Quadratic"); var l = f.Decl("Linear"); var c = f.Decl("Constant");
                f.Line($"bn_light_falloff(L, {strength}, {sm}, {q}, {l}, {c});");
            });
        }

        // ------------------------------------------------------------------ レイアウト・出力
        static void AttachLayout()
        {
            E("NodeReroute", (f, n) =>
            {
                var t = f.ctx.OutputType(n, "Output", 0);
                f.Register("Output", t, f.InAs("Input", t));
            });
            E("ShaderNodeOutputMaterial", (f, n) => { });
            E("BNOutlineOutput", (f, n) => { });
            E("BNAOOutput", (f, n) => { });
        }

        // ------------------------------------------------------------------ Hair BSDF (C担当)
        /// 毛の接線（Blender 空間）。Tangent 未接続のとき tangent_from が BITANGENT なら UV の V 方向を使う
        static string HairTangent(BNFunc f)
        {
            if (!f.Linked("Tangent") && f.Prop("tangent_from") == "BITANGENT") return "bn_hair_bitangent(IN)";
            return f.InV("Tangent");
        }

        static void AttachHairC()
        {
            E("ShaderNodeBsdfHair", (f, n) =>
            {
                bool trans = f.Prop("component") == "TRANSMISSION";
                var c = f.InC("Color"); var off = f.InF("Offset");
                var ru = f.InF("RoughnessU"); var rv = f.InF("RoughnessV");
                var t = HairTangent(f);
                f.Out("BSDF", $"bn_bsdf_hair(IN, L, {c}, {off}, {ru}, {rv}, {t}, {f.B(trans)})");
            });

            E("ShaderNodeBsdfHairPrincipled", (f, n) =>
            {
                bool ja = BNLang.Ja;
                bool huang = f.Prop("model") == "HUANG";
                string par = f.Prop("parametrization");
                if (huang)
                    f.Warn(ja ? "プリンシプルヘアBSDF: Huang モデルは Chiang と同じ近似（R / TT / TRT のガウス近似）で表示します。"
                                + "楕円断面（Aspect Ratio）は使わず、Reflection / Transmission / Secondary Reflection は各ローブの強さとして掛けます"
                              : "Principled Hair BSDF: Huang model is approximated with the same Gaussian R / TT / TRT lobes as Chiang. "
                                + "Aspect Ratio is ignored; Reflection / Transmission / Secondary Reflection scale the lobes");

                // ランダム（Cycles と同じ: 係数 = 1 + 2 (random - 0.5) × 量）。Random 未接続は 0
                var rnd = f.InF("Random");
                var rrAmount = f.InF("Random Roughness");
                var rf = f.Tmp("float", $"max(1.0 + 2.0 * (({rnd}) - 0.5) * ({rrAmount}), 0.0)");
                var rough = f.Tmp("float", $"clamp(({f.InF("Roughness")}) * {rf}, 0.001, 1.0)");
                var radial = huang ? rough : f.Tmp("float", $"clamp(({f.InF("Radial Roughness")}) * {rf}, 0.001, 1.0)");

                string sigma;
                if (par == "ABSORPTION")
                    sigma = f.Tmp("float3", $"max({f.InV("Absorption Coefficient")}, 0.0)");
                else if (par == "MELANIN")
                    sigma = f.Tmp("float3", $"bn_hair_sigma_melanin({f.InF("Melanin")}, {f.InF("Melanin Redness")}, ({f.InC("Tint")}).rgb, {f.InF("Random Color")}, {rnd}, {radial})");
                else
                    sigma = f.Tmp("float3", $"bn_hair_sigma_reflectance(({f.InC("Color")}).rgb, {radial})");

                var coat = huang ? "0.0" : f.InF("Coat");
                var offset = huang ? "0.034906585" : f.InF("Offset");
                var ior = f.InF("IOR");
                var w = huang
                    ? $"float3(saturate({f.InF("Reflection")}), saturate({f.InF("Transmission")}), saturate({f.InF("Secondary Reflection")}))"
                    : "float3(1.0, 1.0, 1.0)";
                var t = HairTangent(f);
                f.Out("BSDF", $"bn_bsdf_hair_principled(IN, L, {sigma}, {rough}, {radial}, {coat}, {ior}, {offset}, {w}, {t})");
            });
        }
    }

    /// テクスチャのインポート設定（色空間・ノーマルマップ）
    public struct BNTexInfo
    {
        public bool valid, sRGB, isNormalMap;

        public static BNTexInfo Of(Texture t)
        {
            var r = new BNTexInfo { valid = false, sRGB = true, isNormalMap = false };
            if (t == null) return r;
            var path = AssetDatabase.GetAssetPath(t);
            var imp = string.IsNullOrEmpty(path) ? null : AssetImporter.GetAtPath(path) as TextureImporter;
            if (imp == null) return r;
            r.valid = true;
            r.isNormalMap = imp.textureType == TextureImporterType.NormalMap;
            r.sRGB = imp.sRGBTexture && !r.isNormalMap;
            return r;
        }
    }
}
