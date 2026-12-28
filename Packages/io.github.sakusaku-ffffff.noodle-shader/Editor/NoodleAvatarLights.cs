// =============================================================================
//  NoodleAvatarLights.cs  (Editor 専用。アップロードには含まれない)
//
//  メニュー: Tools > Noodle Shader > アバター内蔵ライト
//
//  アバターに最大 3 個のライトを内蔵する（設計: Documentation~/AvatarLights_DESIGN_ja.md）。
//   - Point / Directional をメニューで切り替え
//   - 位置は VRC Position Constraint でボーンに付ける。World Fix は Freeze To World（位置・回転・照射方向）でワールド座標に固定
//   - 向きは VRC Aim Constraint で、メニューで選んだ Bone に追従
//   - 明るさ / 色 / 位置（X・Y・Z）をメニューで変更
//  Modular Avatar でメニュー・パラメーター・FX アニメーターを非破壊で追加する。
//
//  VRChat SDK / Modular Avatar の型はリフレクションと SerializedObject で扱うので、
//  asmdef の参照設定なしでコンパイルできる。アバターではスクリプトが動かないため UdonSharp は使わない。
// =============================================================================
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Object = UnityEngine.Object;
using static NoodleShader.EditorTools.AvatarToolUtil;

namespace NoodleShader.EditorTools
{
    public class NoodleAvatarLights : EditorWindow
    {
        // ---- 名前・パス ------------------------------------------------------
        const string GeneratedDir = "Assets/NoodleShader/AvatarLights/Generated";
        const string MarkerMatPath = GeneratedDir + "/AvatarLights_Marker.mat";
        const string RootName = "BP_AvatarLights";
        const string ParamRoot = "BPLight";
        const int MaxLights = 3;
        const int MaxBones = 8;                       // メニュー 1 ページ分

        const string PositionConstraintType = "VRC.SDK3.Dynamics.Constraint.Components.VRCPositionConstraint";
        const string RotationConstraintType = "VRC.SDK3.Dynamics.Constraint.Components.VRCRotationConstraint";
        const string ParameterDriverType = "VRC.SDK3.Avatars.Components.VRCAvatarParameterDriver";
        const string AimConstraintType = "VRC.SDK3.Dynamics.Constraint.Components.VRCAimConstraint";

        // MA ParameterSyncType
        const int SyncInt = 1, SyncFloat = 2, SyncBool = 3;
        // Expressions メニューの Control.type
        const int CtlToggle = 102, CtlSubMenu = 103, CtlRadial = 203;

        // ---- 設定 ------------------------------------------------------------
        enum LightKind { 切替可, Pointのみ, Directionalのみ }

        [Serializable]
        class LightConfig
        {
            public LightKind kind = LightKind.切替可;
            public Vector3 position = new Vector3(0f, 0.4f, 0.8f);   // 選んだボーンからのずれ（m。向きはアバター基準）
            public bool defaultDirectional = false;
            public bool defaultOn = false;
            public float intensity01 = 0.5f;
            public float maxPoint = 2f;
            public float maxDirectional = 1f;
            public float range = 4f;
            public float remoteRange = 1.5f;              // 他の人の画面での Point の範囲（他のアバターを照らしにくくする）
            public HumanBodyBones defaultBone = HumanBodyBones.Chest;
            public bool foldout = true;
        }

        static readonly (HumanBodyBones bone, string label)[] BoneChoices =
        {
            (HumanBodyBones.Head, "頭"), (HumanBodyBones.Neck, "首"), (HumanBodyBones.Chest, "胸"),
            (HumanBodyBones.Spine, "腹"), (HumanBodyBones.Hips, "腰"),
            (HumanBodyBones.LeftHand, "左手"), (HumanBodyBones.RightHand, "右手"),
            (HumanBodyBones.LeftFoot, "左足"), (HumanBodyBones.RightFoot, "右足"),
        };

        [SerializeField] GameObject avatar;
        [SerializeField] int lightCount = 1;
        [SerializeField] List<LightConfig> configs = new List<LightConfig>();
        [SerializeField] bool[] boneOn = { true, false, true, false, true, true, true, true, true };

        [SerializeField] bool fIntensity = true, fColor = true, fBone = true, fPos = true, fFix = true, fMarker = true;
        [SerializeField] bool sync = true;
        [SerializeField] bool shareWithOthers = true;
        [SerializeField] float rangeXZ = 2f, rangeY = 1.5f;
        Vector2 scroll;

        /// <summary>他の人に見せないときは同期しない。</summary>
        bool SyncEffective => sync && shareWithOthers;

        /// <summary>点灯・種類・明るさ: 他の人の画面で見える Point があるライトだけ同期する（Directional のみなら不要）。</summary>
        bool SyncLight(LightConfig cfg) => SyncEffective && cfg.kind != LightKind.Directionalのみ;

        /// <summary>位置・ボーン・固定・色: 他の人の画面に Point か目印が出るライトだけ同期する。</summary>
        bool SyncShape(LightConfig cfg) => SyncEffective && (cfg.kind != LightKind.Directionalのみ || fMarker);

        [MenuItem("Tools/Noodle Shader/アバター内蔵ライト")]
        static void Open()
        {
            var w = GetWindow<NoodleAvatarLights>("アバター内蔵ライト");
            w.minSize = new Vector2(400, 560);
        }

        void OnEnable()
        {
            if (avatar == null) avatar = DetectAvatar();
            while (configs.Count < MaxLights)
            {
                var c = new LightConfig();
                int i = configs.Count;
                if (i == 0) { c.position = new Vector3(0f, 0.4f, 0.8f); c.defaultOn = true; }
                else if (i == 1) c.position = new Vector3(-0.8f, 0.4f, 0.4f);
                else c.position = new Vector3(0.8f, 0.4f, 0.4f);
                configs.Add(c);
            }
            if (boneOn == null || boneOn.Length != BoneChoices.Length)
                boneOn = new[] { true, false, true, false, true, true, true, true, true };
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
                EditorGUILayout.HelpBox("ビルドターゲットが Android です。ライトは PC 専用です。", MessageType.Warning);

            EditorGUILayout.Space();
            lightCount = EditorGUILayout.IntSlider("ライトの数", lightCount, 1, MaxLights);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("共通設定", EditorStyles.boldLabel);
            DrawCommon();

            EditorGUILayout.Space();
            for (int i = 0; i < lightCount; i++) DrawLight(i);

            EditorGUILayout.Space();
            DrawSummary();
            DrawButtons();
            EditorGUILayout.EndScrollView();
        }

        void DrawCommon()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                fIntensity = EditorGUILayout.ToggleLeft("明るさ", fIntensity, GUILayout.Width(80));
                fColor = EditorGUILayout.ToggleLeft("色", fColor, GUILayout.Width(60));
                fBone = EditorGUILayout.ToggleLeft("追従ボーン選択", fBone, GUILayout.Width(120));
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                fPos = EditorGUILayout.ToggleLeft("位置", fPos, GUILayout.Width(80));
                fFix = EditorGUILayout.ToggleLeft("ワールド固定", fFix, GUILayout.Width(100));
                fMarker = EditorGUILayout.ToggleLeft("位置の目印", fMarker, GUILayout.Width(100));
            }
            using (new EditorGUI.DisabledScope(!fPos))
            {
                rangeXZ = EditorGUILayout.Slider("動かせる範囲 左右・前後 (±m)", rangeXZ, 0.2f, 5f);
                rangeY = EditorGUILayout.Slider("動かせる範囲 高さ (±m)", rangeY, 0.2f, 4f);
            }
            shareWithOthers = EditorGUILayout.Toggle("他の人にもライトを見せる", shareWithOthers);
            using (new EditorGUI.DisabledScope(!shareWithOthers))
                sync = EditorGUILayout.Toggle("他の人にも反映する（同期）", sync);
            EditorGUILayout.HelpBox(
                shareWithOthers
                    ? "あなたの画面では、あなたのアバターと鏡だけを照らします（他のプレイヤーは照らしません）。\n" +
                      "他の人の画面では、範囲を絞った Point ライトだけを出し、その人自身のアバターと鏡は照らしません。" +
                      "ただし範囲内にいる第三者のアバターは照らされます（VRChat のレイヤーでは区別できません）。Directional は他の人には見えません。"
                    : "他の人からはライトが見えず、あなたの画面のアバターと鏡だけを照らします。同期パラメーターは 0 bit です。",
                MessageType.None);

            EditorGUILayout.LabelField("追従ボーンの候補（最大 8）");
            for (int row = 0; row < 2; row++)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    for (int i = row * 5; i < Mathf.Min(BoneChoices.Length, row * 5 + 5); i++)
                        boneOn[i] = EditorGUILayout.ToggleLeft(BoneChoices[i].label, boneOn[i], GUILayout.Width(60));
                }
            }
            if (boneOn.Count(b => b) > MaxBones)
                EditorGUILayout.HelpBox("メニューに出せるのは 1 ライトあたり 8 個までです。既定のボーンを優先して、残りは先頭から 8 個になるまで使います。", MessageType.Warning);
            if (boneOn.All(b => !b))
                EditorGUILayout.HelpBox("候補が 1 つもありません。", MessageType.Error);
        }

        void DrawLight(int i)
        {
            var c = configs[i];
            c.foldout = EditorGUILayout.Foldout(c.foldout, $"ライト {i + 1}", true);
            if (!c.foldout) return;
            using (new EditorGUI.IndentLevelScope())
            {
                c.kind = (LightKind)EditorGUILayout.EnumPopup("種類", c.kind);
                if (c.kind == LightKind.切替可)
                    c.defaultDirectional = EditorGUILayout.Toggle("初期は Directional", c.defaultDirectional);
                c.defaultOn = EditorGUILayout.Toggle("初期状態で点灯", c.defaultOn);
                c.position = EditorGUILayout.Vector3Field("初期位置（選んだボーンからのずれ, m）", c.position);
                if (c.position.magnitude < 0.05f)
                    EditorGUILayout.HelpBox("ずれが 0 に近いと、ライトがボーンと重なって向き（Directional）が定まりません。", MessageType.Warning);
                c.intensity01 = EditorGUILayout.Slider("明るさの初期値 (0-1)", c.intensity01, 0f, 1f);
                if (c.kind != LightKind.Directionalのみ)
                {
                    c.maxPoint = EditorGUILayout.Slider("Point 最大の明るさ", c.maxPoint, 0.2f, 8f);
                    c.range = EditorGUILayout.Slider("Point 照らす範囲 (m)", c.range, 0.5f, 15f);
                    if (shareWithOthers)
                        c.remoteRange = EditorGUILayout.Slider("他の人の画面での範囲 (m)", Mathf.Min(c.remoteRange, c.range), 0.3f, Mathf.Max(0.3f, c.range));
                }
                if (c.kind != LightKind.Pointのみ)
                    c.maxDirectional = EditorGUILayout.Slider("Directional 最大の明るさ", c.maxDirectional, 0.1f, 4f);
                var labels = new List<string>();
                var bones = new List<HumanBodyBones>();
                for (int k = 0; k < BoneChoices.Length; k++)
                    if (boneOn[k]) { labels.Add(BoneChoices[k].label); bones.Add(BoneChoices[k].bone); }
                if (bones.Count > 0)
                {
                    int cur = Mathf.Max(0, bones.IndexOf(c.defaultBone));
                    cur = EditorGUILayout.Popup("初期の追従ボーン", cur, labels.ToArray());
                    c.defaultBone = bones[cur];
                }
            }
        }

        void DrawSummary()
        {
            int bits = 0, lights = 0;
            int nb = Mathf.Min(MaxBones, boneOn.Count(b => b));
            for (int i = 0; i < lightCount; i++)
            {
                foreach (var p in ParamDefs(i + 1, configs[i], nb))
                    if (SyncEffective && !p.local) bits += p.type == SyncBool ? 1 : 8;
                lights += (configs[i].kind == LightKind.切替可 ? 2 : 1) + (shareWithOthers && configs[i].kind != LightKind.Directionalのみ ? 1 : 0);
            }
            EditorGUILayout.HelpBox(
                $"同期パラメーターを {(SyncEffective ? bits : 0)} bit 使います（アバター全体の上限は 256 bit。既存のパラメーターとの合計に注意）。\n" +
                $"Light コンポーネントを {lights} 個作ります。ライトを持つとパフォーマンスランクは大きく下がります。\n" +
                "ライトの位置は選んだボーンに付いて動きます。ワールド固定中は位置が固定され、調整も「固定した瞬間のアバターの向き」を基準に動きます。\n" +
                "ライトは ForcePixel（頂点ライトにしない）で、照らされる全レンダラーの描画が増えるため負荷に注意してください。\n" +
                "このリポジトリのシェーダーは追加ライトを既定で「明るい方」で合成するため、弱く見えることがあります。",
                MessageType.None);
        }

        void DrawButtons()
        {
            var existing = FindExisting();
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(boneOn.All(b => !b)))
                {
                    if (GUILayout.Button(existing != null ? "ライトを作り直す" : "ライトを作成")) EditorApplication.delayCall += Create;
                }
                using (new EditorGUI.DisabledScope(existing == null))
                {
                    if (GUILayout.Button("ライトを削除"))
                    {
                        Undo.DestroyObjectImmediate(existing);
                        MarkSceneDirty(avatar);
                    }
                }
            }
        }

        // =====================================================================
        //  生成
        // =====================================================================
        class BoneEntry { public HumanBodyBones bone; public string label; public Transform t; }

        class LightRig
        {
            public int n;
            public LightConfig cfg;
            public List<BoneEntry> bones;             // 先頭が既定ボーン
            public bool hasPoint, hasDir;
            public GameObject root, offX, offY, offZ, aim, point, dir, pointR, marker;
            public bool hasRemote;                    // 他の人の画面用の Point（範囲を絞る）
            public Component posC, rotC, aimC;
            public string AimPath => $"Light{n}/OffX/OffY/OffZ/Aim";
            public string RootPath => $"Light{n}";
        }

        class PDef { public string name; public int type; public float def; public bool saved; public bool local; }

        /// <summary>ボーン番号を表すのに必要な bit 数（候補 8 個まで → 最大 3 bit）。</summary>
        static int BoneBits(int count) => count <= 2 ? 1 : count <= 4 ? 2 : 3;

        GameObject FindExisting()
        {
            if (avatar == null) return null;
            return avatar.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == RootName)?.gameObject;
        }

        static string P(int n, string name) => $"{ParamRoot}/{n}/{name}";

        /// <summary>ライト 1 個ぶんのパラメーター定義（UI の bit 見積もりと生成で共用）。</summary>
        List<PDef> ParamDefs(int n, LightConfig cfg, int boneCount)
        {
            bool locL = !SyncLight(cfg);              // true なら同期しない（0 bit）
            bool loc = !SyncShape(cfg);
            var l = new List<PDef> { new PDef { name = P(n, "On"), type = SyncBool, def = cfg.defaultOn ? 1f : 0f, saved = true, local = locL } };
            if (cfg.kind == LightKind.切替可)
                l.Add(new PDef { name = P(n, "Dir"), type = SyncBool, def = cfg.defaultDirectional ? 1f : 0f, saved = true, local = locL });
            if (fFix) l.Add(new PDef { name = P(n, "Fix"), type = SyncBool, def = 0f, saved = false, local = loc });
            if (fIntensity) l.Add(new PDef { name = P(n, "Intensity"), type = SyncFloat, def = cfg.intensity01, saved = true, local = locL });
            if (fColor) l.Add(new PDef { name = P(n, "Color"), type = SyncFloat, def = 0f, saved = true, local = loc });
            if (fBone && boneCount >= 2)
            {
                // 同期するときは、メニュー用の Int（同期しない）を少ない bit の Bool に変換して送る
                l.Add(new PDef { name = P(n, "Bone"), type = SyncInt, def = 0f, saved = true, local = true });
                if (!loc)
                    for (int b = 0; b < BoneBits(boneCount); b++)
                        l.Add(new PDef { name = P(n, $"BoneB{b}"), type = SyncBool, def = 0f, saved = false });
            }
            if (fPos)
                foreach (var a in new[] { "PosX", "PosY", "PosZ" })
                    l.Add(new PDef { name = P(n, a), type = SyncFloat, def = 0.5f, saved = true, local = loc });
            if (fMarker) l.Add(new PDef { name = P(n, "Marker"), type = SyncBool, def = 0f, saved = false });   // 目印はどの画面でも見える
            return l;
        }

        List<BoneEntry> ResolveBones(Animator anim)
        {
            var all = new List<BoneEntry>();
            for (int k = 0; k < BoneChoices.Length; k++)
            {
                if (!boneOn[k]) continue;
                var t = anim.GetBoneTransform(BoneChoices[k].bone);
                if (t == null) { Debug.Log($"[Noodle Shader] 追従ボーン候補 {BoneChoices[k].label} が見つからないので除外します。"); continue; }
                all.Add(new BoneEntry { bone = BoneChoices[k].bone, label = BoneChoices[k].label, t = t });
            }
            return all;
        }

        void Create()
        {
            var posType = FindType(PositionConstraintType);
            var rotType = FindType(RotationConstraintType);
            var driverType = FindType(ParameterDriverType);
            var aimType = FindType(AimConstraintType);
            var maMergeType = FindType("nadena.dev.modular_avatar.core.ModularAvatarMergeAnimator");
            var maParamsType = FindType("nadena.dev.modular_avatar.core.ModularAvatarParameters");
            var maInstallerType = FindType("nadena.dev.modular_avatar.core.ModularAvatarMenuInstaller");
            var maItemType = FindType("nadena.dev.modular_avatar.core.ModularAvatarMenuItem");
            if (posType == null || aimType == null || rotType == null)
            {
                EditorUtility.DisplayDialog("Noodle Shader", "VRChat Constraints（VRCPositionConstraint / VRCRotationConstraint / VRCAimConstraint）が見つかりません。VRChat SDK 3.7 以降が必要です。", "OK");
                return;
            }
            if (maMergeType == null || maParamsType == null || maInstallerType == null || maItemType == null)
            {
                EditorUtility.DisplayDialog("Noodle Shader", "Modular Avatar が見つかりません。", "OK");
                return;
            }
            var anim = avatar.GetComponent<Animator>();
            if (anim == null || !anim.isHuman)
            {
                EditorUtility.DisplayDialog("Noodle Shader", "Humanoid のボーンが見つかりません（Animator の Avatar 設定を確認してください）。", "OK");
                return;
            }
            var bones = ResolveBones(anim);
            if (bones.Count == 0)
            {
                EditorUtility.DisplayDialog("Noodle Shader", "追従ボーンの候補が 1 つも取得できませんでした。", "OK");
                return;
            }

            try
            {
                var root = ReplaceLight(FindExisting(), RootName, GeneratedDir, "AvatarLights", avatar.name,
                    "Create Avatar Lights", (newRoot, controller) =>
                    {
                        newRoot.transform.SetParent(avatar.transform, false);
                        var rigs = BuildHierarchy(newRoot, bones, posType, rotType, aimType);
                        ValidateRigs(newRoot, rigs);
                        if (fBone && rigs.Any(r => SyncShape(r.cfg) && r.bones.Count >= 2)) PreflightDriver(driverType);
                        var defs = new List<PDef>();
                        foreach (var r in rigs) defs.AddRange(ParamDefs(r.n, r.cfg, r.bones.Count));
                        var merge = AddMergeAnimator(newRoot, maMergeType);
                        AddParameters(newRoot, maParamsType, defs);
                        BuildMenu(newRoot, rigs, maInstallerType, maItemType);
                        BuildController(controller, rigs, defs, posType, rotType, aimType, driverType);
                        return merge;
                    });
                Selection.activeGameObject = root;
                MarkSceneDirty(avatar);
                Debug.Log($"[Noodle Shader] アバター内蔵ライトを {lightCount} 個作成しました。");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Noodle Shader] アバター内蔵ライトの作成に失敗しました: {e}");
                EditorUtility.DisplayDialog("Noodle Shader", "作成に失敗したため元に戻しました。\n\n" + e.Message, "OK");
            }
        }

        // ---------------------------------------------------------------------
        //  階層
        // ---------------------------------------------------------------------
        List<LightRig> BuildHierarchy(GameObject root, List<BoneEntry> allBones, Type posType, Type rotType, Type aimType)
        {
            var rigs = new List<LightRig>();
            var follow = NewChild(root, "Follow");   // 回転の追従元（identity）。World Fix で回転も固定するため
            // 自分の画面: 自分のアバター（PlayerLocal）と鏡だけを照らし、他のプレイヤー（Player）は照らさない
            int cullMask = (1 << LayerPlayerLocal) | (1 << LayerMirrorReflection);
            // 他の人の画面: その人自身（PlayerLocal）と鏡は照らさない。Player 層は全員なので範囲を絞って影響を減らす
            int remoteMask = 1 << LayerPlayer;

            for (int i = 0; i < lightCount; i++)
            {
                var cfg = configs[i];
                var rig = new LightRig { n = i + 1, cfg = cfg };

                // 既定ボーンを先頭に並べる（Toggle を外すと値が 0 に戻るため）
                var ordered = new List<BoneEntry>(allBones);
                int di = ordered.FindIndex(b => b.bone == cfg.defaultBone);
                if (di > 0) { var d = ordered[di]; ordered.RemoveAt(di); ordered.Insert(0, d); }
                else if (di < 0)
                    Debug.LogWarning($"[Noodle Shader] ライト{rig.n}: 既定の追従ボーン {cfg.defaultBone} が候補にないため、先頭の候補を既定にします。");
                rig.bones = fBone ? ordered.Take(MaxBones).ToList() : ordered.Take(1).ToList();

                rig.hasPoint = cfg.kind != LightKind.Directionalのみ;
                rig.hasDir = cfg.kind != LightKind.Pointのみ;
                rig.hasRemote = shareWithOthers && rig.hasPoint;

                rig.root = NewChild(root, $"Light{rig.n}");
                rig.offX = NewChild(rig.root, "OffX");
                rig.offY = NewChild(rig.offX, "OffY");
                rig.offZ = NewChild(rig.offY, "OffZ");
                rig.aim = NewChild(rig.offZ, "Aim");
                rig.offX.transform.localPosition = new Vector3(cfg.position.x, 0f, 0f);
                rig.offY.transform.localPosition = new Vector3(0f, cfg.position.y, 0f);
                rig.offZ.transform.localPosition = new Vector3(0f, 0f, cfg.position.z);

                bool useDir = cfg.kind == LightKind.Directionalのみ || (cfg.kind == LightKind.切替可 && cfg.defaultDirectional);
                if (rig.hasPoint) rig.point = CreateLight(rig.aim, "Point", LightType.Point, cfg, cfg.maxPoint, cfg.defaultOn && !useDir, cullMask);
                if (rig.hasDir) rig.dir = CreateLight(rig.aim, "Directional", LightType.Directional, cfg, cfg.maxDirectional, cfg.defaultOn && useDir, cullMask);
                if (rig.hasRemote)
                {
                    rig.pointR = CreateLight(rig.aim, "PointRemote", LightType.Point, cfg, cfg.maxPoint, false, remoteMask);
                    rig.pointR.GetComponent<Light>().range = Mathf.Min(cfg.remoteRange, cfg.range);
                }
                if (fMarker) rig.marker = CreateMarker(rig.aim);

                // 位置: Position Constraint（ソース = 候補ボーン。選んだボーンのウェイトだけ 1）。
                // World Fix（FreezeToWorld）でこの位置を固定する。オフセットは子の OffX/Y/Z がアバター基準の軸で持つ
                var boneSources = rig.bones.Select((b, k) => (b.t, k == 0 ? 1f : 0f)).ToList();
                rig.posC = rig.root.AddComponent(posType);
                SetupConstraint(rig.posC, boneSources, false);
                if (fFix)
                {
                    // World Fix 中にアバターが回ってもオフセットが回らないよう、回転も一緒に固定する
                    rig.rotC = rig.root.AddComponent(rotType);
                    SetupConstraint(rig.rotC, new List<(Transform, float)> { (follow.transform, 1f) }, false);
                }

                // 向き: Aim Constraint（同じ候補ボーン。位置と同じウェイトで切り替える）
                rig.aimC = rig.aim.AddComponent(aimType);
                SetupConstraint(rig.aimC, boneSources, true);

                rigs.Add(rig);
            }
            return rigs;
        }

        GameObject CreateLight(GameObject parent, string name, LightType type, LightConfig cfg, float maxIntensity, bool active, int cullMask)
        {
            var go = NewChild(parent, name);
            go.SetActive(active);
            var l = go.AddComponent<Light>();
            l.type = type;
            if (type == LightType.Point) l.range = cfg.range;
            l.intensity = maxIntensity * cfg.intensity01;
            l.color = Color.white;
            l.shadows = LightShadows.None;
            l.renderMode = LightRenderMode.ForcePixel;
            l.cullingMask = cullMask;
            return go;
        }

        GameObject CreateMarker(GameObject parent)
        {
            var go = NewChild(parent, "Marker");
            go.SetActive(false);
            go.transform.localScale = Vector3.one * 0.05f;
            go.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = GetMarkerMaterial();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            return go;
        }

        static Material GetMarkerMaterial()
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(MarkerMatPath);
            if (m == null)
            {
                m = new Material(Shader.Find("Unlit/Color")) { name = "AvatarLights_Marker", color = Color.white };
                AssetDatabase.CreateAsset(m, MarkerMatPath);
            }
            return m;
        }

        // ---------------------------------------------------------------------
        //  VRC Constraint（SerializedObject のみ。公開 API には依存しない）
        // ---------------------------------------------------------------------
        static SerializedProperty Require(SerializedObject so, string path)
        {
            var p = so.FindProperty(path);
            if (p == null)
                throw new InvalidOperationException(
                    $"{so.targetObject.GetType().Name} にプロパティ {path} が見つかりません。想定外の VRChat SDK バージョンの可能性があります（対応: 3.7.1〜）。");
            return p;
        }

        static void TryBool(SerializedObject so, string path, bool v) { var p = so.FindProperty(path); if (p != null) p.boolValue = v; }

        static void TryVec3(SerializedObject so, string path, Vector3 v)
        {
            var p = so.FindProperty(path);
            if (p != null && p.propertyType == SerializedPropertyType.Vector3) p.vector3Value = v;
        }

        static void SetupConstraint(Component c, List<(Transform t, float w)> sources, bool aim)
        {
            var so = new SerializedObject(c);
            Require(so, "IsActive").boolValue = true;
            Require(so, "FreezeToWorld").boolValue = false;
            TryBool(so, "Locked", true);
            TryBool(so, "SolveInLocalSpace", false);
            TryBool(so, "RebakeOffsetsWhenUnfrozen", false);
            var gw = so.FindProperty("GlobalWeight"); if (gw != null) gw.floatValue = 1f;
            // 凍結・計算の対象軸は既定で全軸。念のため明示する（プロパティがあれば）
            foreach (var axis in new[] { "X", "Y", "Z" })
            {
                TryBool(so, (aim ? "AffectsRotation" : "AffectsPosition") + axis, true);
                if (!aim) TryBool(so, "AffectsRotation" + axis, true);
            }

            Require(so, "Sources.totalLength").intValue = sources.Count;
            for (int k = 0; k < sources.Count; k++)
            {
                Require(so, $"Sources.source{k}.SourceTransform").objectReferenceValue = sources[k].t;
                Require(so, $"Sources.source{k}.Weight").floatValue = sources[k].w;
            }
            // オフセット・静止姿勢は 0 を明示する（プロパティがあれば）
            TryVec3(so, "PositionAtRest", Vector3.zero);
            TryVec3(so, "RotationAtRest", Vector3.zero);
            TryVec3(so, "RotationOffset", Vector3.zero);
            TryVec3(so, "PositionOffset", Vector3.zero);
            for (int k = 0; k < sources.Count; k++)
            {
                TryVec3(so, $"Sources.source{k}.ParentPositionOffset", Vector3.zero);
                TryVec3(so, $"Sources.source{k}.ParentRotationOffset", Vector3.zero);
            }
            if (aim)
            {
                var aa = so.FindProperty("AimAxis"); if (aa != null) aa.vector3Value = new Vector3(0f, 0f, 1f);
                var ua = so.FindProperty("UpAxis"); if (ua != null) ua.vector3Value = new Vector3(0f, 1f, 0f);
                var wu = so.FindProperty("WorldUp"); if (wu != null) wu.intValue = 0;   // Scene Up
            }
            so.ApplyModifiedPropertiesWithoutUndo();

            // オフセットを 0 にして有効化する公開メソッドがあれば呼ぶ（無くても動く）
            var zero = c.GetType().GetMethod("ZeroConstraint", Type.EmptyTypes);
            if (zero != null) { try { zero.Invoke(c, null); } catch (Exception e) { Debug.LogWarning($"[Noodle Shader] ZeroConstraint に失敗: {e.Message}"); } }
        }

        /// <summary>アセットを作る前に、Constraint の設定とアニメーション可能なプロパティを読み戻して確認する。</summary>
        void ValidateRigs(GameObject root, List<LightRig> rigs)
        {
            foreach (var r in rigs)
            {
                var weights = new List<string>();
                if (fBone && r.bones.Count >= 2)
                    for (int k = 0; k < r.bones.Count; k++) weights.Add($"Sources.source{k}.Weight");
                var posProps = new List<string>(weights);
                if (fFix) posProps.Add("FreezeToWorld");
                var boneTs = r.bones.Select(b => b.t).ToList();
                ValidateConstraint(root, r.posC, r.bones.Count, boneTs, posProps.ToArray());
                if (r.rotC != null) ValidateConstraint(root, r.rotC, 1, null, new[] { "FreezeToWorld" });
                var aimProps = new List<string>(weights);
                if (fFix) aimProps.Add("FreezeToWorld");
                ValidateConstraint(root, r.aimC, r.bones.Count, boneTs, aimProps.ToArray());
            }
        }

        /// <summary>Parameter Driver のプロパティを、コントローラーを作る前に確認する（作れなければ中断）。</summary>
        static void PreflightDriver(Type driverType)
        {
            if (driverType == null)
                throw new InvalidOperationException("VRCAvatarParameterDriver が見つかりません（VRChat SDK 3.7 以降が必要です）。");
            var tmp = ScriptableObject.CreateInstance(driverType);
            try
            {
                var so = new SerializedObject(tmp);
                Require(so, "localOnly");
                var ps = Require(so, "parameters");
                ps.arraySize = 1;
                var e = ps.GetArrayElementAtIndex(0);
                RelProp(e, "type"); RelProp(e, "name"); RelProp(e, "value");
            }
            finally { Object.DestroyImmediate(tmp); }
        }

        /// <summary>ステート突入時に、同期用の Bool パラメーターへ値のビットを書く（自分の画面でだけ実行）。</summary>
        static void AddBitDriver(AnimatorState st, Type driverType, string[] names, int value)
        {
            var beh = st.AddStateMachineBehaviour(driverType);
            var so = new SerializedObject(beh);
            Require(so, "localOnly").boolValue = true;
            var ps = Require(so, "parameters");
            ps.arraySize = names.Length;
            for (int i = 0; i < names.Length; i++)
            {
                var e = ps.GetArrayElementAtIndex(i);
                RelProp(e, "type").intValue = 0;                 // Set
                RelProp(e, "name").stringValue = names[i];
                RelProp(e, "value").floatValue = (value >> i) & 1;
            }
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static void ValidateConstraint(GameObject root, Component c, int sourceCount, List<Transform> sourceTs, string[] animatedProps)
        {
            var so = new SerializedObject(c);
            string name = c.GetType().Name;
            if (!Require(so, "IsActive").boolValue) throw new InvalidOperationException($"{name}: IsActive が有効になっていません。");
            if (Require(so, "FreezeToWorld").boolValue) throw new InvalidOperationException($"{name}: FreezeToWorld が最初から有効になっています。");
            if (Require(so, "Sources.totalLength").intValue != sourceCount)
                throw new InvalidOperationException($"{name}: ソース数が {sourceCount} になっていません。");
            for (int k = 0; k < sourceCount; k++)
            {
                var tp = Require(so, $"Sources.source{k}.SourceTransform").objectReferenceValue;
                if (tp == null) throw new InvalidOperationException($"{name}: ソース {k} の Transform が空です。");
                if (sourceTs != null && tp != sourceTs[k]) throw new InvalidOperationException($"{name}: ソース {k} の Transform が想定と違います。");
                float w = Require(so, $"Sources.source{k}.Weight").floatValue;
                if (!Mathf.Approximately(w, k == 0 ? 1f : 0f) && sourceTs != null)
                    throw new InvalidOperationException($"{name}: ソース {k} のウェイトが想定と違います（{w}）。");
            }
            if (animatedProps.Length == 0) return;
            var mine = AnimationUtility.GetAnimatableBindings(c.gameObject, root).Where(b => b.type == c.GetType()).ToList();
            if (mine.Count == 0)
            {
                Debug.LogWarning($"[Noodle Shader] {name} のアニメーション可能なプロパティを列挙できませんでした。実機でメニューの動作を確認してください。");
                return;
            }
            foreach (var prop in animatedProps)
                if (!mine.Any(b => b.propertyName == prop))
                    throw new InvalidOperationException($"{name}: アニメーションで操作できるプロパティ {prop} がありません。想定外の VRChat SDK バージョンの可能性があります。");
        }

        // ---------------------------------------------------------------------
        //  FX アニメーター
        // ---------------------------------------------------------------------
        static void SetActiveCurve(AnimationClip clip, string path, bool on)
            => clip.SetCurve(path, typeof(GameObject), "m_IsActive", AnimationCurve.Constant(0f, 1f / 60f, on ? 1f : 0f));

        static void SetPosCurve(AnimationClip clip, string path, Vector3 v)
        {
            clip.SetCurve(path, typeof(Transform), "localPosition.x", AnimationCurve.Constant(0f, 1f / 60f, v.x));
            clip.SetCurve(path, typeof(Transform), "localPosition.y", AnimationCurve.Constant(0f, 1f / 60f, v.y));
            clip.SetCurve(path, typeof(Transform), "localPosition.z", AnimationCurve.Constant(0f, 1f / 60f, v.z));
        }

        void BuildController(AnimatorController c, List<LightRig> rigs, List<PDef> defs, Type posType, Type rotType, Type aimType, Type driverType)
        {
            foreach (var d in defs)
            {
                var prm = new AnimatorControllerParameter { name = d.name };
                if (d.type == SyncBool) { prm.type = AnimatorControllerParameterType.Bool; prm.defaultBool = d.def > 0.5f; }
                else if (d.type == SyncInt) { prm.type = AnimatorControllerParameterType.Int; prm.defaultInt = Mathf.RoundToInt(d.def); }
                else { prm.type = AnimatorControllerParameterType.Float; prm.defaultFloat = d.def; }
                c.AddParameter(prm);
            }
            c.AddParameter("IsLocal", AnimatorControllerParameterType.Bool);   // VRChat 組み込み（自分の画面かどうか）

            int layerIndex = 0;
            Func<string, AnimatorStateMachine> newLayer = name =>
            {
                if (layerIndex++ == 0)
                {
                    var ls = c.layers;
                    ls[0].name = name;
                    ls[0].defaultWeight = 1f;
                    c.layers = ls;
                    return c.layers[0].stateMachine;
                }
                return AddLayer(c, name);
            };
            Action<string, AnimationClip, string> motionTimeLayer = (name, clip, param) =>
            {
                var sm = newLayer(name);
                var st = AddState(sm, "State", clip);
                st.timeParameterActive = true;
                st.timeParameter = param;
                sm.defaultState = st;
            };

            foreach (var r in rigs)
            {
                string tag = $"BPL{r.n}";
                var cfg = r.cfg;
                string pt = r.hasPoint ? r.AimPath + "/Point" : null;
                string dr = r.hasDir ? r.AimPath + "/Directional" : null;
                string mk = r.marker != null ? r.AimPath + "/Marker" : null;
                string pr = r.pointR != null ? r.AimPath + "/PointRemote" : null;

                // ---- Switch（On / 種類） ---------------------------------------
                {
                    Func<bool, bool, AnimationClip> mkClip = (ptOn, drOn) =>
                    {
                        var clip = NewClip(c, $"{tag}_Sw_{(ptOn ? "P" : "")}{(drOn ? "D" : "")}{(!ptOn && !drOn ? "Off" : "")}");
                        if (pt != null) SetActiveCurve(clip, pt, ptOn);
                        if (dr != null) SetActiveCurve(clip, dr, drOn);
                        return clip;
                    };
                    string pOn = P(r.n, "On"), pDir = P(r.n, "Dir");
                    var sm = newLayer($"{tag} Switch");
                    var off = AddState(sm, "Off", mkClip(false, false));
                    if (r.hasPoint && r.hasDir)
                    {
                        var sp = AddState(sm, "Point", mkClip(true, false));
                        var sd = AddState(sm, "Directional", mkClip(false, true));
                        AddConditionalTransition(off, sp, (AnimatorConditionMode.If, pOn, 0f), (AnimatorConditionMode.IfNot, pDir, 0f));
                        AddConditionalTransition(off, sd, (AnimatorConditionMode.If, pOn, 0f), (AnimatorConditionMode.If, pDir, 0f));
                        AddConditionalTransition(sp, off, (AnimatorConditionMode.IfNot, pOn, 0f));
                        AddConditionalTransition(sd, off, (AnimatorConditionMode.IfNot, pOn, 0f));
                        AddConditionalTransition(sp, sd, (AnimatorConditionMode.If, pOn, 0f), (AnimatorConditionMode.If, pDir, 0f));
                        AddConditionalTransition(sd, sp, (AnimatorConditionMode.If, pOn, 0f), (AnimatorConditionMode.IfNot, pDir, 0f));
                    }
                    else
                    {
                        var on = AddState(sm, "On", mkClip(r.hasPoint, r.hasDir));
                        AddConditionalTransition(off, on, (AnimatorConditionMode.If, pOn, 0f));
                        AddConditionalTransition(on, off, (AnimatorConditionMode.IfNot, pOn, 0f));
                    }
                    // 初期の点灯状態は、IsLocal で Off に入ったあと On パラメーター（保存値）で決まる。
                    // 他の人の画面では Remote のまま（この Light 群は全消灯）。自分の画面だけ IsLocal で通常動作へ。
                    // 他の人には、範囲を絞った PointRemote だけを下の Remote レイヤーで出す
                    var remote = AddState(sm, "Remote", mkClip(false, false));
                    AddConditionalTransition(remote, off, (AnimatorConditionMode.If, "IsLocal", 0f));
                    sm.defaultState = remote;
                }

                // ---- 他の人の画面用（Point のみ・範囲を絞る） ---------------------
                if (r.hasRemote)
                {
                    string pOn = P(r.n, "On"), pDir = P(r.n, "Dir");
                    var smR = newLayer($"{tag} Remote");
                    var clipOff = NewClip(c, $"{tag}_RemoteOff");
                    SetActiveCurve(clipOff, pr, false);
                    var clipOn = NewClip(c, $"{tag}_RemoteOn");
                    SetActiveCurve(clipOn, pr, true);
                    var rOff = AddState(smR, "Off", clipOff);
                    var rOn = AddState(smR, "On", clipOn);
                    smR.defaultState = rOff;
                    var onConds = new List<(AnimatorConditionMode mode, string param, float threshold)>
                    {
                        (AnimatorConditionMode.IfNot, "IsLocal", 0f), (AnimatorConditionMode.If, pOn, 0f),
                    };
                    if (r.hasDir) onConds.Add((AnimatorConditionMode.IfNot, pDir, 0f));
                    AddConditionalTransition(rOff, rOn, onConds.ToArray());
                    AddConditionalTransition(rOn, rOff, (AnimatorConditionMode.If, "IsLocal", 0f));
                    AddConditionalTransition(rOn, rOff, (AnimatorConditionMode.IfNot, pOn, 0f));
                    if (r.hasDir) AddConditionalTransition(rOn, rOff, (AnimatorConditionMode.If, pDir, 0f));
                }

                // ---- 明るさ ------------------------------------------------------
                if (fIntensity)
                {
                    var clip = NewClip(c, $"{tag}_Intensity");
                    if (pt != null) clip.SetCurve(pt, typeof(Light), "m_Intensity", AnimationCurve.Linear(0f, 0f, 1f, cfg.maxPoint));
                    if (dr != null) clip.SetCurve(dr, typeof(Light), "m_Intensity", AnimationCurve.Linear(0f, 0f, 1f, cfg.maxDirectional));
                    if (pr != null) clip.SetCurve(pr, typeof(Light), "m_Intensity", AnimationCurve.Linear(0f, 0f, 1f, cfg.maxPoint));
                    motionTimeLayer($"{tag} Intensity", clip, P(r.n, "Intensity"));
                }

                // ---- 色 ----------------------------------------------------------
                if (fColor)
                {
                    var clip = NewClip(c, $"{tag}_Color");
                    string[] ch = { "r", "g", "b" };
                    for (int k = 0; k < 3; k++)
                    {
                        var curve = LinearCurve(ColorStops.Select(s => (s.t, s.col[k])).ToArray());
                        if (pt != null) clip.SetCurve(pt, typeof(Light), "m_Color." + ch[k], curve);
                        if (dr != null) clip.SetCurve(dr, typeof(Light), "m_Color." + ch[k], curve);
                        if (pr != null) clip.SetCurve(pr, typeof(Light), "m_Color." + ch[k], curve);
                        if (mk != null) clip.SetCurve(mk, typeof(MeshRenderer), "material._Color." + ch[k], curve);
                    }
                    motionTimeLayer($"{tag} Color", clip, P(r.n, "Color"));
                }

                // ---- 追従ボーン（位置と向きの one-hot ウェイト） -----------------
                if (fBone && r.bones.Count >= 2)
                {
                    string pBone = P(r.n, "Bone");
                    bool pack = SyncShape(cfg);                 // 同期するときは少ない bit の Bool で送る
                    int nBits = BoneBits(r.bones.Count);
                    var bitNames = Enumerable.Range(0, nBits).Select(b => P(r.n, $"BoneB{b}")).ToArray();

                    var sm = newLayer($"{tag} Bone");
                    AnimatorState first = null;
                    for (int k = 0; k < r.bones.Count; k++)
                    {
                        var clip = NewClip(c, $"{tag}_Bone_{k}");
                        for (int j = 0; j < r.bones.Count; j++)
                        {
                            var w = AnimationCurve.Constant(0f, 1f / 60f, j == k ? 1f : 0f);
                            clip.SetCurve(r.RootPath, posType, $"Sources.source{j}.Weight", w);
                            clip.SetCurve(r.AimPath, aimType, $"Sources.source{j}.Weight", w);
                        }
                        var st = AddState(sm, r.bones[k].label, clip);
                        if (pack)
                        {
                            var conds = new (AnimatorConditionMode mode, string param, float threshold)[nBits];
                            for (int b = 0; b < nBits; b++)
                                conds[b] = (((k >> b) & 1) == 1 ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot, bitNames[b], 0f);
                            AddAnyTransition(sm, st, conds);
                        }
                        else AddAnyTransition(sm, st, (AnimatorConditionMode.Equals, pBone, k));
                        if (k == 0) first = st;
                    }
                    sm.defaultState = first;
                    // 保存された番号が範囲外のとき（候補を減らして作り直した後など）は 0 番へ戻す
                    if (!pack) AddAnyTransition(sm, first, (AnimatorConditionMode.Greater, pBone, r.bones.Count - 1));

                    if (pack)
                    {
                        // 自分の画面でだけ、メニューの番号（Int）をビットに変えて同期する
                        var smE = newLayer($"{tag} BoneEncode");
                        AnimatorState firstE = null;
                        for (int k = 0; k < r.bones.Count; k++)
                        {
                            var st = AddState(smE, $"Encode{k}", null);
                            AddBitDriver(st, driverType, bitNames, k);
                            AddAnyTransition(smE, st, (AnimatorConditionMode.Equals, pBone, k));
                            if (k == 0) firstE = st;
                        }
                        smE.defaultState = firstE;
                        AddAnyTransition(smE, firstE, (AnimatorConditionMode.Greater, pBone, r.bones.Count - 1));
                    }
                }

                // ---- ワールド固定 ------------------------------------------------
                if (fFix)
                {
                    string pFix = P(r.n, "Fix");
                    var follow = NewClip(c, $"{tag}_Follow");
                    follow.SetCurve(r.RootPath, posType, "FreezeToWorld", AnimationCurve.Constant(0f, 1f / 60f, 0f));
                    follow.SetCurve(r.RootPath, rotType, "FreezeToWorld", AnimationCurve.Constant(0f, 1f / 60f, 0f));
                    follow.SetCurve(r.AimPath, aimType, "FreezeToWorld", AnimationCurve.Constant(0f, 1f / 60f, 0f));
                    var frozen = NewClip(c, $"{tag}_Frozen");
                    frozen.SetCurve(r.RootPath, posType, "FreezeToWorld", AnimationCurve.Constant(0f, 1f / 60f, 1f));
                    frozen.SetCurve(r.RootPath, rotType, "FreezeToWorld", AnimationCurve.Constant(0f, 1f / 60f, 1f));
                    // 照射方向（Aim）も固定する。解除するとボーンへの追従が再開する
                    frozen.SetCurve(r.AimPath, aimType, "FreezeToWorld", AnimationCurve.Constant(0f, 1f / 60f, 1f));
                    var sm = newLayer($"{tag} Fix");
                    var sf = AddState(sm, "Follow", follow);
                    var sz = AddState(sm, "Frozen", frozen);
                    sm.defaultState = sf;
                    AddTransition(sf, sz, AnimatorConditionMode.If, pFix);
                    AddTransition(sz, sf, AnimatorConditionMode.IfNot, pFix);
                }

                // ---- 位置（軸ごとに専用の入れ子 Transform） -------------------
                if (fPos)
                {
                    var axes = new[]
                    {
                        (name: "PosX", go: r.offX, init: cfg.position.x, range: rangeXZ, vec: new Vector3(1f, 0f, 0f)),
                        (name: "PosY", go: r.offY, init: cfg.position.y, range: rangeY, vec: new Vector3(0f, 1f, 0f)),
                        (name: "PosZ", go: r.offZ, init: cfg.position.z, range: rangeXZ, vec: new Vector3(0f, 0f, 1f)),
                    };
                    foreach (var a in axes)
                    {
                        string offPath = a.go == r.offX ? $"{r.RootPath}/OffX"
                                       : a.go == r.offY ? $"{r.RootPath}/OffX/OffY"
                                       : $"{r.RootPath}/OffX/OffY/OffZ";
                        var lo = NewClip(c, $"{tag}_{a.name}_Min");
                        SetPosCurve(lo, offPath, a.vec * (a.init - a.range));
                        var hi = NewClip(c, $"{tag}_{a.name}_Max");
                        SetPosCurve(hi, offPath, a.vec * (a.init + a.range));
                        var bt = new BlendTree
                        {
                            name = $"{tag}_{a.name}",
                            blendType = BlendTreeType.Simple1D,
                            blendParameter = P(r.n, a.name),
                            useAutomaticThresholds = false,
                        };
                        AssetDatabase.AddObjectToAsset(bt, c);
                        bt.AddChild(lo, 0f);
                        bt.AddChild(hi, 1f);
                        var sm = newLayer($"{tag} {a.name}");
                        var st = AddState(sm, "State", bt);
                        sm.defaultState = st;
                    }
                }

                // ---- 目印 --------------------------------------------------------
                if (fMarker && mk != null)
                {
                    var hide = NewClip(c, $"{tag}_MarkerHide");
                    SetActiveCurve(hide, mk, false);
                    var show = NewClip(c, $"{tag}_MarkerShow");
                    SetActiveCurve(show, mk, true);
                    string pM = P(r.n, "Marker");
                    var sm = newLayer($"{tag} Marker");
                    var sh = AddState(sm, "Hide", hide);
                    var ss = AddState(sm, "Show", show);
                    sm.defaultState = sh;
                    AddTransition(sh, ss, AnimatorConditionMode.If, pM);
                    AddTransition(ss, sh, AnimatorConditionMode.IfNot, pM);
                }
            }
        }

        // ---------------------------------------------------------------------
        //  Modular Avatar
        // ---------------------------------------------------------------------
        /// <summary>Merge Animator を作る。animator は後でコントローラー完成後に設定するので、その SerializedObject を返す。</summary>
        static SerializedObject AddMergeAnimator(GameObject root, Type maMergeType)
        {
            var merge = root.AddComponent(maMergeType);
            var so = new SerializedObject(merge);
            Require(so, "animator");                  // 無ければここで中断（コントローラーを作る前）
            SetInt(so, "pathMode", 0);                // Relative（BP_AvatarLights 基準）
            SetBool(so, "matchAvatarWriteDefaults", true);
            SetBool(so, "deleteAttachedAnimator", false);
            so.ApplyModifiedPropertiesWithoutUndo();
            return so;
        }

        static SerializedProperty RelProp(SerializedProperty parent, string name)
        {
            var p = parent.FindPropertyRelative(name);
            if (p == null) throw new InvalidOperationException($"設定項目 {name} がありません。想定外の VRChat SDK / Modular Avatar バージョンの可能性があります。");
            return p;
        }

        void AddParameters(GameObject root, Type maParamsType, List<PDef> defs)
        {
            var prm = root.AddComponent(maParamsType);
            var so = new SerializedObject(prm);
            var list = Require(so, "parameters");
            list.arraySize = defs.Count;
            for (int i = 0; i < defs.Count; i++)
            {
                var e = list.GetArrayElementAtIndex(i);
                RelProp(e, "nameOrPrefix").stringValue = defs[i].name;
                RelProp(e, "remapTo").stringValue = "";
                RelProp(e, "internalParameter").boolValue = false;
                RelProp(e, "isPrefix").boolValue = false;
                RelProp(e, "syncType").intValue = defs[i].type;
                RelProp(e, "localOnly").boolValue = !SyncEffective || defs[i].local;   // 同期しない = 0 bit（メニューからは操作できる）
                RelProp(e, "defaultValue").floatValue = defs[i].def;
                RelProp(e, "saved").boolValue = defs[i].saved;
                var hed = e.FindPropertyRelative("hasExplicitDefaultValue");
                if (hed != null) hed.boolValue = true;
            }
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        void BuildMenu(GameObject root, List<LightRig> rigs, Type installerType, Type itemType)
        {
            var menu = new GameObject("Menu");
            menu.transform.SetParent(root.transform, false);
            menu.AddComponent(installerType);
            AddMenuControl(itemType, menu, "アバターライト", CtlSubMenu, null, 0f, null, true);

            foreach (var r in rigs)
            {
                var lm = NewChild(menu, $"ライト{r.n}");
                AddMenuControl(itemType, lm, $"ライト{r.n}", CtlSubMenu, null, 0f, null, true);

                AddMenuControl(itemType, NewChild(lm, "ライト"), "ライト", CtlToggle, P(r.n, "On"), 1f, null, false);
                if (r.hasPoint && r.hasDir)
                    AddMenuControl(itemType, NewChild(lm, "平行光源"), "平行光源", CtlToggle, P(r.n, "Dir"), 1f, null, false);
                if (fFix)
                    AddMenuControl(itemType, NewChild(lm, "ワールド固定"), "ワールド固定", CtlToggle, P(r.n, "Fix"), 1f, null, false, SyncShape(r.cfg), false);
                if (fIntensity)
                    AddMenuControl(itemType, NewChild(lm, "明るさ"), "明るさ", CtlRadial, null, 0f, new[] { P(r.n, "Intensity") }, false);
                if (fColor)
                    AddMenuControl(itemType, NewChild(lm, "色"), "色", CtlRadial, null, 0f, new[] { P(r.n, "Color") }, false);
                if (fBone && r.bones.Count >= 2)
                {
                    var bm = NewChild(lm, "追従ボーン");
                    AddMenuControl(itemType, bm, "追従ボーン", CtlSubMenu, null, 0f, null, true);
                    for (int k = 0; k < r.bones.Count; k++)
                        AddMenuControl(itemType, NewChild(bm, r.bones[k].label), r.bones[k].label, CtlToggle, P(r.n, "Bone"), k, null, false, false, true);
                }
                if (fPos)
                {
                    var pm = NewChild(lm, "位置");
                    AddMenuControl(itemType, pm, "位置", CtlSubMenu, null, 0f, null, true);
                    AddMenuControl(itemType, NewChild(pm, "左右"), "左右", CtlRadial, null, 0f, new[] { P(r.n, "PosX") }, false);
                    AddMenuControl(itemType, NewChild(pm, "高さ"), "高さ", CtlRadial, null, 0f, new[] { P(r.n, "PosY") }, false);
                    AddMenuControl(itemType, NewChild(pm, "前後"), "前後", CtlRadial, null, 0f, new[] { P(r.n, "PosZ") }, false);
                }
                if (fMarker)
                    AddMenuControl(itemType, NewChild(lm, "目印"), "目印", CtlToggle, P(r.n, "Marker"), 1f, null, false, SyncEffective, false);
            }
        }
    }
}
