// =============================================================================
//  NoodleAvatarSetup.cs  (Editor 専用。アップロードには含まれない)
//
//  メニュー: Tools > Noodle Shader > アバター設定（マテリアル・グラブライト）
//
//   1. 移植した肌マテリアル（体 / 顔）をアバターのスロットに割り当てる
//   2. PhysBone で掴んで動かせるポイントライトを生成する
//      - Modular Avatar でメニュー・パラメーター・FX アニメーターを非破壊で追加
//      - メニュー: ライト ON/OFF / 明るさ / 色 / 位置リセット
//
//  VRChat SDK / Modular Avatar の型はリフレクションと SerializedObject で扱うので、
//  asmdef の参照設定なしでコンパイルできる。
//  ※ アバターでは Udon が動かないため、これは UdonSharp ではない通常の Editor 拡張。
// =============================================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;
using static NoodleShader.EditorTools.AvatarToolUtil;

namespace NoodleShader.EditorTools
{
    public class NoodleAvatarSetup : EditorWindow
    {
        // ---- 生成物の置き場所・名前 -----------------------------------------
        const string GeneratedDir = "Assets/NoodleShader/GrabLight/Generated";
        const string BulbMatPath = GeneratedDir + "/GrabLight_Bulb.mat";
        const string RootName = "BP_GrabLight";

        const string P_On = "GrabLight/On";
        const string P_Intensity = "GrabLight/Intensity";
        const string P_Color = "GrabLight/Color";
        const string P_Reset = "GrabLight/Reset";

        // ---- UI 状態 ---------------------------------------------------------
        GameObject avatar;
        Material bodyMat, faceMat;

        enum SlotChoice { 変更しない, 体, 顔 }

        class SlotEntry
        {
            public Renderer renderer;
            public int index;
            public SlotChoice choice;
        }

        List<SlotEntry> slots = new List<SlotEntry>();
        GameObject slotsBuiltFor;

        HumanBodyBones attachBone = HumanBodyBones.Chest;
        float armLength = 0.3f;
        float maxStretch = 5f;
        bool othersCanGrab = false;
        bool defaultOn = true;
        float lightRange = 3f;
        float maxIntensity = 2f;
        float defaultIntensity01 = 0.5f;
        bool colorMenu = true;
        bool avatarOnly = false;
        bool shadows = false;
        Vector2 scroll;

        [MenuItem("Tools/Noodle Shader/アバター設定（マテリアル・グラブライト）")]
        static void Open()
        {
            var w = GetWindow<NoodleAvatarSetup>("Noodle Shader 設定");
            w.minSize = new Vector2(380, 520);
        }

        void OnEnable()
        {
            if (avatar == null) avatar = DetectAvatar();
        }

        // =====================================================================
        //  GUI
        // =====================================================================
        void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);

            EditorGUILayout.Space();
            avatar = (GameObject)EditorGUILayout.ObjectField("アバター", avatar, typeof(GameObject), true);
            if (avatar == null)
            {
                EditorGUILayout.HelpBox("VRC Avatar Descriptor が付いたアバターを指定してください。", MessageType.Info);
                if (GUILayout.Button("シーンから探す")) avatar = DetectAvatar();
                EditorGUILayout.EndScrollView();
                return;
            }
            if (FindType("VRC.SDK3.Avatars.Components.VRCAvatarDescriptor") is Type dt && avatar.GetComponent(dt) == null)
                EditorGUILayout.HelpBox("このオブジェクトには VRC Avatar Descriptor がありません。", MessageType.Warning);
            if (EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android)
                EditorGUILayout.HelpBox("ビルドターゲットが Android です。カスタムシェーダーとライトは PC 専用です。", MessageType.Warning);

            DrawMaterialSection();
            EditorGUILayout.Space(12);
            DrawLightSection();

            EditorGUILayout.EndScrollView();
        }

        void DrawMaterialSection()
        {
            EditorGUILayout.LabelField("マテリアルの割り当て", EditorStyles.boldLabel);
            bodyMat = (Material)EditorGUILayout.ObjectField("体マテリアル", bodyMat, typeof(Material), false);
            faceMat = (Material)EditorGUILayout.ObjectField("顔マテリアル", faceMat, typeof(Material), false);

            if (slotsBuiltFor != avatar) BuildSlotList();

            if (slots.Count == 0)
            {
                EditorGUILayout.HelpBox("Body_base / Body という名前のレンダラーが見つかりません。", MessageType.Info);
            }
            else
            {
                using (new EditorGUI.IndentLevelScope())
                {
                    foreach (var s in slots)
                    {
                        var mats = s.renderer.sharedMaterials;
                        var cur = s.index < mats.Length && mats[s.index] ? mats[s.index].name : "(なし)";
                        s.choice = (SlotChoice)EditorGUILayout.EnumPopup($"{s.renderer.name} [{s.index}] {cur}", s.choice);
                    }
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("一覧を更新")) BuildSlotList();
                using (new EditorGUI.DisabledScope(slots.All(s => s.choice == SlotChoice.変更しない)))
                {
                    if (GUILayout.Button("マテリアルを割り当てる")) AssignMaterials();
                }
            }
        }

        void DrawLightSection()
        {
            EditorGUILayout.LabelField("掴めるライト（PhysBone・ポイントライト）", EditorStyles.boldLabel);
            attachBone = (HumanBodyBones)EditorGUILayout.EnumPopup("付ける場所（ボーン）", attachBone);
            armLength = EditorGUILayout.Slider("初期位置（体の前方, m）", armLength, 0.1f, 1.0f);
            maxStretch = EditorGUILayout.Slider("伸ばせる倍率 (Max Stretch)", maxStretch, 0f, 10f);
            EditorGUILayout.LabelField(" ", $"掴んで動かせる距離: 約 {armLength * (1f + maxStretch):0.0} m まで", EditorStyles.miniLabel);
            othersCanGrab = EditorGUILayout.Toggle("他人も掴める", othersCanGrab);
            defaultOn = EditorGUILayout.Toggle("初期状態で点灯", defaultOn);
            lightRange = EditorGUILayout.Slider("照らす範囲 (Range, m)", lightRange, 0.5f, 15f);
            maxIntensity = EditorGUILayout.Slider("最大の明るさ", maxIntensity, 0.2f, 8f);
            defaultIntensity01 = EditorGUILayout.Slider("明るさの初期値 (0-1)", defaultIntensity01, 0f, 1f);
            colorMenu = EditorGUILayout.Toggle("色を変えるメニュー", colorMenu);
            avatarOnly = EditorGUILayout.Toggle("アバターだけ照らす", avatarOnly);
            shadows = EditorGUILayout.Toggle("影を落とす（重い）", shadows);

            int bits = 1 + 8 + (colorMenu ? 8 : 0) + 1;
            EditorGUILayout.HelpBox(
                $"同期パラメーターを {bits} bit 使います。ライトを 1 つ持つとパフォーマンスランクは Poor になります。\n" +
                "置いた場所に残すには、掴んだままトリガーを引いてポーズしてください。", MessageType.None);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(FindExistingLight() != null ? "ライトを作り直す" : "ライトを作成")) CreateGrabLight();
                using (new EditorGUI.DisabledScope(FindExistingLight() == null))
                {
                    if (GUILayout.Button("ライトを削除"))
                    {
                        Undo.DestroyObjectImmediate(FindExistingLight());
                        MarkDirty();
                    }
                }
            }
        }

        // =====================================================================
        //  マテリアル
        // =====================================================================
        void BuildSlotList()
        {
            slots.Clear();
            slotsBuiltFor = avatar;
            if (avatar == null) return;
            foreach (var r in avatar.GetComponentsInChildren<Renderer>(true))
            {
                bool isBody = r.name == "Body_base";
                bool isFace = r.name == "Body";
                if (!isBody && !isFace) continue;
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    var n = mats[i] ? mats[i].name.ToLowerInvariant() : "";
                    var choice = SlotChoice.変更しない;
                    if (isBody) choice = SlotChoice.体;
                    else if (n.Contains("face") && !n.Contains("alpha") && !n.Contains("mask")) choice = SlotChoice.顔;
                    slots.Add(new SlotEntry { renderer = r, index = i, choice = choice });
                }
            }
        }

        void AssignMaterials()
        {
            int changed = 0;
            foreach (var group in slots.GroupBy(s => s.renderer))
            {
                var r = group.Key;
                var mats = r.sharedMaterials;
                bool dirty = false;
                foreach (var s in group)
                {
                    var m = s.choice == SlotChoice.体 ? bodyMat : s.choice == SlotChoice.顔 ? faceMat : null;
                    if (m == null || s.index >= mats.Length || mats[s.index] == m) continue;
                    mats[s.index] = m;
                    dirty = true;
                    changed++;
                }
                if (!dirty) continue;
                Undo.RecordObject(r, "Assign Noodle Shader Materials");
                r.sharedMaterials = mats;
                PrefabUtility.RecordPrefabInstancePropertyModifications(r);
            }
            MarkDirty();
            Debug.Log($"[Noodle Shader] {changed} スロットのマテリアルを変更しました（Ctrl+Z で元に戻せます）。");
            BuildSlotList();
        }

        // =====================================================================
        //  グラブライト
        // =====================================================================
        GameObject FindExistingLight()
        {
            if (avatar == null) return null;
            return avatar.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == RootName)?.gameObject;
        }

        void CreateGrabLight()
        {
            var pbType = FindType("VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBone");
            var maMergeType = FindType("nadena.dev.modular_avatar.core.ModularAvatarMergeAnimator");
            var maParamsType = FindType("nadena.dev.modular_avatar.core.ModularAvatarParameters");
            var maInstallerType = FindType("nadena.dev.modular_avatar.core.ModularAvatarMenuInstaller");
            var maItemType = FindType("nadena.dev.modular_avatar.core.ModularAvatarMenuItem");
            if (pbType == null || maMergeType == null || maParamsType == null || maInstallerType == null || maItemType == null)
            {
                EditorUtility.DisplayDialog("Noodle Shader", "VRChat SDK (PhysBone) または Modular Avatar が見つかりません。", "OK");
                return;
            }

            var anim = avatar.GetComponent<Animator>();
            Transform bone = null;
            if (anim != null && anim.isHuman)
            {
                bone = anim.GetBoneTransform(attachBone);
                if (bone == null) bone = anim.GetBoneTransform(HumanBodyBones.Spine);
                if (bone == null) bone = anim.GetBoneTransform(HumanBodyBones.Hips);
            }
            if (bone == null)
            {
                EditorUtility.DisplayDialog("Noodle Shader", "Humanoid のボーンが見つかりません（Animator の Avatar 設定を確認してください）。", "OK");
                return;
            }

            try
            {
                var root = ReplaceLight(FindExistingLight(), RootName, GeneratedDir, "GrabLight_FX", avatar.name,
                    "Create Grab Light", (newRoot, controller) =>
                    {
                        var merge = BuildGrabLightHierarchy(newRoot, bone, pbType, maMergeType, maParamsType, maInstallerType, maItemType);
                        BuildController(controller, pbType);
                        return merge;
                    });
                Selection.activeGameObject = root;
                MarkDirty();
                Debug.Log($"[Noodle Shader] 掴めるライトを {bone.name} に作成しました。");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Noodle Shader] グラブライトの作成に失敗しました: {e}");
                EditorUtility.DisplayDialog("Noodle Shader", "作成に失敗したため元に戻しました。\n\n" + e.Message, "OK");
            }
        }

        SerializedObject BuildGrabLightHierarchy(GameObject root, Transform bone, Type pbType, Type maMergeType,
            Type maParamsType, Type maInstallerType, Type maItemType)
        {
            var bulbMat = CreateBulbMaterial();
            // ---- 階層 ----------------------------------------------------------
            // BP_GrabLight (MA Merge Animator, MA Parameters)
            //   Anchor (VRCPhysBone)
            //     Tip
            //       Light (Light)
            //         Bulb (MeshRenderer)
            //   Menu (MA Menu Installer, MA Menu Item: SubMenu)
            //     ライト / 明るさ / 色 / 位置リセット (MA Menu Item)
            root.transform.SetPositionAndRotation(bone.position, avatar.transform.rotation);
            root.transform.SetParent(bone, true);

            var anchor = new GameObject("Anchor");
            anchor.transform.SetParent(root.transform, false);

            var tip = new GameObject("Tip");
            tip.transform.SetParent(anchor.transform, false);
            tip.transform.localPosition = new Vector3(0f, 0f, armLength);

            var lightGo = new GameObject("Light");
            lightGo.transform.SetParent(tip.transform, false);
            lightGo.SetActive(defaultOn);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Point;
            light.range = lightRange;
            light.intensity = maxIntensity * defaultIntensity01;
            light.color = Color.white;
            light.shadows = shadows ? LightShadows.Soft : LightShadows.None;
            light.renderMode = LightRenderMode.ForcePixel;
            light.cullingMask = avatarOnly
                ? (1 << LayerPlayer) | (1 << LayerPlayerLocal) | (1 << LayerMirrorReflection)
                : ~0;

            var bulb = new GameObject("Bulb");
            bulb.transform.SetParent(lightGo.transform, false);
            bulb.transform.localScale = Vector3.one * 0.04f;
            bulb.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
            var mr = bulb.AddComponent<MeshRenderer>();
            mr.sharedMaterial = bulbMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;

            // ---- PhysBone -------------------------------------------------------
            var pb = anchor.AddComponent(pbType);
            var so = new SerializedObject(pb);
            SetInt(so, "version", 1);                 // Version 1.1
            SetInt(so, "integrationType", 0);         // Simplified
            SetObj(so, "rootTransform", anchor.transform);
            var ign = so.FindProperty("ignoreTransforms");
            if (ign != null)
            {
                ign.arraySize = 1;
                ign.GetArrayElementAtIndex(0).objectReferenceValue = lightGo.transform;  // ライトと電球はチェーンに含めない
            }
            SetFloat(so, "pull", 0.2f);
            SetFloat(so, "spring", 0.2f);
            SetFloat(so, "stiffness", 0.2f);
            SetFloat(so, "gravity", 0f);
            SetFloat(so, "gravityFalloff", 0f);
            SetInt(so, "immobileType", 1);            // World
            SetFloat(so, "immobile", 0f);
            SetInt(so, "allowCollision", 0);
            SetFloat(so, "radius", 0.06f);
            SetCurve(so, "radiusCurve", new AnimationCurve(new Keyframe(0f, 0.15f), new Keyframe(1f, 1f)));
            SetInt(so, "limitType", 0);
            SetFloat(so, "maxStretch", maxStretch);
            SetFloat(so, "maxSquish", 0f);
            SetFloat(so, "stretchMotion", 0f);
            // AdvancedBool: 0 = False, 1 = True（全員）, 2 = Other（フィルター指定）
            SetInt(so, "allowGrabbing", othersCanGrab ? 1 : 2);
            SetBool(so, "grabFilter.allowSelf", true);
            SetBool(so, "grabFilter.allowOthers", othersCanGrab);
            SetInt(so, "allowPosing", othersCanGrab ? 1 : 2);
            SetBool(so, "poseFilter.allowSelf", true);
            SetBool(so, "poseFilter.allowOthers", othersCanGrab);
            SetBool(so, "snapToHand", false);
            SetFloat(so, "grabMovement", 1f);
            SetBool(so, "resetWhenDisabled", true);
            SetString(so, "parameter", "");
            so.ApplyModifiedPropertiesWithoutUndo();

            // ---- MA Merge Animator / Parameters ---------------------------------
            var merge = new SerializedObject(root.AddComponent(maMergeType));
            so = merge;
            SetInt(so, "pathMode", 0);                // Relative（BP_GrabLight 基準）
            SetBool(so, "matchAvatarWriteDefaults", true);
            SetBool(so, "deleteAttachedAnimator", false);
            so.ApplyModifiedPropertiesWithoutUndo();

            var prm = root.AddComponent(maParamsType);
            so = new SerializedObject(prm);
            var list = so.FindProperty("parameters");
            var defs = new List<(string name, int syncType, float def, bool saved)>
            {
                (P_On, 3, defaultOn ? 1f : 0f, true),         // Bool
                (P_Intensity, 2, defaultIntensity01, true),   // Float
                (P_Reset, 3, 0f, false),                      // Bool
            };
            if (colorMenu) defs.Add((P_Color, 2, 0f, true));
            list.arraySize = defs.Count;
            for (int i = 0; i < defs.Count; i++)
            {
                var e = list.GetArrayElementAtIndex(i);
                e.FindPropertyRelative("nameOrPrefix").stringValue = defs[i].name;
                e.FindPropertyRelative("remapTo").stringValue = "";
                e.FindPropertyRelative("internalParameter").boolValue = false;
                e.FindPropertyRelative("isPrefix").boolValue = false;
                e.FindPropertyRelative("syncType").intValue = defs[i].syncType;
                e.FindPropertyRelative("localOnly").boolValue = false;
                e.FindPropertyRelative("defaultValue").floatValue = defs[i].def;
                e.FindPropertyRelative("saved").boolValue = defs[i].saved;
                var hed = e.FindPropertyRelative("hasExplicitDefaultValue");
                if (hed != null) hed.boolValue = true;
            }
            so.ApplyModifiedPropertiesWithoutUndo();

            // ---- メニュー --------------------------------------------------------
            var menu = new GameObject("Menu");
            menu.transform.SetParent(root.transform, false);
            menu.AddComponent(maInstallerType);
            AddMenuItem(maItemType, menu, "グラブライト", 103, null, 0f, null, true);               // SubMenu（子を使う）
            AddMenuItem(maItemType, NewChild(menu, "ライト"), "ライト", 102, P_On, 1f, null, false);  // Toggle
            AddMenuItem(maItemType, NewChild(menu, "明るさ"), "明るさ", 203, null, 0f, P_Intensity, false); // Radial
            if (colorMenu)
                AddMenuItem(maItemType, NewChild(menu, "色"), "色", 203, null, 0f, P_Color, false);
            AddMenuItem(maItemType, NewChild(menu, "位置リセット"), "位置リセット", 101, P_Reset, 1f, null, false); // Button

            return merge;
        }

        static void AddMenuItem(Type itemType, GameObject go, string label, int controlType, string parameter,
                                float value, string radialParam, bool childrenSubmenu)
        {
            var item = go.AddComponent(itemType);
            var so = new SerializedObject(item);
            SetString(so, "label", label);
            SetString(so, "Control.name", label);
            SetInt(so, "Control.type", controlType);
            SetString(so, "Control.parameter.name", parameter ?? "");
            SetFloat(so, "Control.value", value);
            var sub = so.FindProperty("Control.subParameters");
            if (sub != null)
            {
                sub.arraySize = radialParam != null ? 1 : 0;
                if (radialParam != null) sub.GetArrayElementAtIndex(0).FindPropertyRelative("name").stringValue = radialParam;
            }
            if (childrenSubmenu) SetInt(so, "MenuSource", 1);   // Children
            SetBool(so, "isSynced", true);
            SetBool(so, "isSaved", true);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        Material CreateBulbMaterial()
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(BulbMatPath);
            if (m == null)
            {
                m = new Material(Shader.Find("Unlit/Color")) { name = "GrabLight_Bulb", color = Color.white };
                AssetDatabase.CreateAsset(m, BulbMatPath);
            }
            return m;
        }

        // ---------------------------------------------------------------------
        //  FX アニメーター（MA Merge Animator で FX に追加される）
        // ---------------------------------------------------------------------
        void BuildController(AnimatorController c, Type pbType)
        {
            c.AddParameter(P_On, AnimatorControllerParameterType.Bool);
            c.AddParameter(P_Intensity, AnimatorControllerParameterType.Float);
            c.AddParameter(P_Reset, AnimatorControllerParameterType.Bool);
            if (colorMenu) c.AddParameter(P_Color, AnimatorControllerParameterType.Float);
            var ps = c.parameters;
            foreach (var p in ps)
            {
                if (p.name == P_On) p.defaultBool = defaultOn;
                if (p.name == P_Intensity) p.defaultFloat = defaultIntensity01;
            }
            c.parameters = ps;

            const string lightPath = "Anchor/Tip/Light";
            const string bulbPath = "Anchor/Tip/Light/Bulb";

            // ON / OFF
            var clipOn = NewClip(c, "GL_On");
            clipOn.SetCurve(lightPath, typeof(GameObject), "m_IsActive", AnimationCurve.Constant(0f, 1f / 60f, 1f));
            var clipOff = NewClip(c, "GL_Off");
            clipOff.SetCurve(lightPath, typeof(GameObject), "m_IsActive", AnimationCurve.Constant(0f, 1f / 60f, 0f));

            // 明るさ（Motion Time）
            var clipIntensity = NewClip(c, "GL_Intensity");
            clipIntensity.SetCurve(lightPath, typeof(Light), "m_Intensity", AnimationCurve.Linear(0f, 0f, 1f, maxIntensity));

            // PhysBone の有効/無効（位置リセット用）
            var clipPbOn = NewClip(c, "GL_PB_On");
            clipPbOn.SetCurve("Anchor", pbType, "m_Enabled", AnimationCurve.Constant(0f, 1f / 60f, 1f));
            var clipPbOff = NewClip(c, "GL_PB_Off");
            clipPbOff.SetCurve("Anchor", pbType, "m_Enabled", AnimationCurve.Constant(0f, 1f / 60f, 0f));

            // レイヤー 1: ON/OFF（既存の Base Layer を流用）
            var layers = c.layers;
            layers[0].name = "GrabLight On";
            layers[0].defaultWeight = 1f;
            c.layers = layers;
            {
                var sm = c.layers[0].stateMachine;
                var on = AddState(sm, "On", clipOn);
                var off = AddState(sm, "Off", clipOff);
                sm.defaultState = defaultOn ? on : off;
                AddTransition(off, on, AnimatorConditionMode.If, P_On);
                AddTransition(on, off, AnimatorConditionMode.IfNot, P_On);
            }

            // レイヤー 2: 明るさ
            {
                var sm = AddLayer(c, "GrabLight Intensity");
                var st = AddState(sm, "Intensity", clipIntensity);
                st.timeParameterActive = true;
                st.timeParameter = P_Intensity;
                sm.defaultState = st;
            }

            // レイヤー 3: 色
            if (colorMenu)
            {
                var clipColor = NewClip(c, "GL_Color");
                var stops = ColorStops;
                string[] ch = { "r", "g", "b" };
                for (int k = 0; k < 3; k++)
                {
                    var curve = LinearCurve(stops.Select(s => (s.t, s.col[k])).ToArray());
                    clipColor.SetCurve(lightPath, typeof(Light), "m_Color." + ch[k], curve);
                    clipColor.SetCurve(bulbPath, typeof(MeshRenderer), "material._Color." + ch[k], curve);
                }
                var sm = AddLayer(c, "GrabLight Color");
                var st = AddState(sm, "Color", clipColor);
                st.timeParameterActive = true;
                st.timeParameter = P_Color;
                sm.defaultState = st;
            }

            // レイヤー 4: 位置リセット（押している間 PhysBone を無効化 → Reset When Disabled で初期位置へ）
            {
                var sm = AddLayer(c, "GrabLight Reset");
                var idle = AddState(sm, "Idle", clipPbOn);
                var reset = AddState(sm, "Reset", clipPbOff);
                sm.defaultState = idle;
                AddTransition(idle, reset, AnimatorConditionMode.If, P_Reset);
                AddTransition(reset, idle, AnimatorConditionMode.IfNot, P_Reset);
            }
        }

        // =====================================================================
        //  ユーティリティ
        // =====================================================================
        void MarkDirty()
        {
            if (avatar != null) EditorSceneManager.MarkSceneDirty(avatar.scene);
        }
    }
}
