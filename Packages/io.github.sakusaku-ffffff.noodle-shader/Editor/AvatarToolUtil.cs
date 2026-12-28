// =============================================================================
//  AvatarToolUtil.cs  (Editor 専用)
//
//  アバター向け Editor ツール（NoodleAvatarSetup / NoodleAvatarLights）の共通ヘルパー。
//  VRChat SDK / Modular Avatar の型は参照せず、リフレクションと SerializedObject で扱う。
// =============================================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace NoodleShader.EditorTools
{
    internal static class AvatarToolUtil
    {
        // VRChat のレイヤー番号
        public const int LayerPlayer = 9, LayerPlayerLocal = 10, LayerMirrorReflection = 18;

        // 色メニュー（0 = 白, 以降 暖色 → 赤 → 黄 → 緑 → 水色 → 青 → 紫）
        public static readonly (float t, Color col)[] ColorStops =
        {
            (0f, new Color(1f, 1f, 1f)),
            (0.15f, new Color(1f, 0.75f, 0.45f)),
            (0.3f, new Color(1f, 0.2f, 0.2f)),
            (0.45f, new Color(1f, 0.95f, 0.2f)),
            (0.6f, new Color(0.2f, 1f, 0.3f)),
            (0.75f, new Color(0.2f, 0.9f, 1f)),
            (0.9f, new Color(0.35f, 0.35f, 1f)),
            (1f, new Color(1f, 0.3f, 1f)),
        };

        // =====================================================================
        //  シーン / アセット
        // =====================================================================
        public static GameObject DetectAvatar()
        {
            var dt = FindType("VRC.SDK3.Avatars.Components.VRCAvatarDescriptor");
            if (dt == null) return null;
            for (var t = Selection.activeTransform; t != null; t = t.parent)
                if (t.GetComponent(dt) != null) return t.gameObject;
            var all = Object.FindObjectsOfType(dt, false).Cast<Component>().ToArray();
            return all.Length > 0 ? all[0].gameObject : null;
        }

        public static void MarkSceneDirty(GameObject go)
        {
            if (go != null) EditorSceneManager.MarkSceneDirty(go.scene);
        }

        public static Type FindType(string fullName)
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                var t = asm.GetType(fullName, false);
                if (t != null) return t;
            }
            return null;
        }

        public static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            var parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(parent)) EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        public static GameObject NewChild(GameObject parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            return go;
        }

        public static GameObject ReplaceLight(GameObject old, string rootName, string directory,
            string controllerPrefix, string avatarName, string undoName, Func<GameObject, AnimatorController, SerializedObject> build)
        {
            EnsureFolder(directory);
            var safeName = Regex.Replace(avatarName, @"[^\w\-]", "_");
            var path = AssetDatabase.GenerateUniqueAssetPath($"{directory}/{controllerPrefix}_{safeName}.controller");
            AnimatorController controller = null;
            GameObject root = null;
            int undoGroup = -1;
            try
            {
                controller = AnimatorController.CreateAnimatorControllerAtPath(path);
                if (controller == null) throw new IOException($"コントローラーを作成できませんでした: {path}");
                root = new GameObject(rootName);
                var merge = build(root, controller);
                if (controller.layers.Length == 0 || controller.layers.Any(layer => layer.stateMachine?.defaultState == null))
                    throw new InvalidOperationException($"コントローラーに既定のステートがありません: {path}");
                EditorUtility.SetDirty(controller);
                AssetDatabase.SaveAssetIfDirty(controller);
                ClearControllerUndo(path);

                var animator = merge.FindProperty("animator") ??
                    throw new InvalidOperationException("MA Merge Animator に animator プロパティがありません。");
                animator.objectReferenceValue = controller;
                merge.ApplyModifiedPropertiesWithoutUndo();
                merge.Update();
                if (animator.objectReferenceValue != controller)
                    throw new InvalidOperationException($"MA Merge Animator にコントローラーを設定できませんでした: {path}");

                // シーンの Undo / Redo が参照できるよう、世代ごとのコントローラーを保存しておく。
                Undo.IncrementCurrentGroup();
                undoGroup = Undo.GetCurrentGroup();
                Undo.SetCurrentGroupName(undoName);
                Undo.RegisterCreatedObjectUndo(root, undoName);
                if (old != null) Undo.DestroyObjectImmediate(old);
                Undo.CollapseUndoOperations(undoGroup);
                return root;
            }
            catch
            {
                if (undoGroup >= 0) Undo.RevertAllDownToGroup(undoGroup);
                if (root != null) Object.DestroyImmediate(root);
                if (controller != null)
                {
                    ClearControllerUndo(path);
                    AssetDatabase.DeleteAsset(path);
                }
                throw;
            }
        }

        static void ClearControllerUndo(string path)
        {
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path))
                if (asset != null) Undo.ClearUndo(asset);
        }

        // =====================================================================
        //  SerializedObject
        // =====================================================================
        public static SerializedProperty Prop(SerializedObject so, string path)
        {
            var p = so.FindProperty(path);
            if (p == null) Debug.LogWarning($"[Noodle Shader] {so.targetObject.GetType().Name} にプロパティ {path} が見つかりません。");
            return p;
        }

        public static void SetInt(SerializedObject so, string path, int v) { var p = Prop(so, path); if (p != null) p.intValue = v; }
        public static void SetFloat(SerializedObject so, string path, float v) { var p = Prop(so, path); if (p != null) p.floatValue = v; }
        public static void SetBool(SerializedObject so, string path, bool v) { var p = Prop(so, path); if (p != null) p.boolValue = v; }
        public static void SetString(SerializedObject so, string path, string v) { var p = Prop(so, path); if (p != null) p.stringValue = v; }
        public static void SetObj(SerializedObject so, string path, Object v) { var p = Prop(so, path); if (p != null) p.objectReferenceValue = v; }
        public static void SetCurve(SerializedObject so, string path, AnimationCurve v) { var p = Prop(so, path); if (p != null) p.animationCurveValue = v; }

        // =====================================================================
        //  Modular Avatar メニュー
        //  controlType: Button=101 / Toggle=102 / SubMenu=103 / Radial=203
        // =====================================================================
        public static void AddMenuControl(Type itemType, GameObject go, string label, int controlType, string parameter,
                                          float value, string[] subParameters, bool childrenSubmenu,
                                          bool isSynced = true, bool isSaved = true)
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
                int n = subParameters?.Length ?? 0;
                sub.arraySize = n;
                for (int i = 0; i < n; i++)
                    sub.GetArrayElementAtIndex(i).FindPropertyRelative("name").stringValue = subParameters[i];
            }
            if (childrenSubmenu) SetInt(so, "MenuSource", 1);   // Children
            SetBool(so, "isSynced", isSynced);
            SetBool(so, "isSaved", isSaved);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // =====================================================================
        //  AnimatorController
        // =====================================================================
        public static AnimationClip NewClip(AnimatorController c, string name)
        {
            var clip = new AnimationClip { name = name };
            AssetDatabase.AddObjectToAsset(clip, c);
            return clip;
        }

        public static AnimationCurve LinearCurve((float t, float v)[] keys)
        {
            var curve = new AnimationCurve(keys.Select(k => new Keyframe(k.t, k.v)).ToArray());
            for (int i = 0; i < curve.length; i++)
            {
                AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.Linear);
                AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.Linear);
            }
            return curve;
        }

        public static AnimatorStateMachine AddLayer(AnimatorController c, string name)
        {
            var sm = new AnimatorStateMachine { name = name, hideFlags = HideFlags.HideInHierarchy };
            AssetDatabase.AddObjectToAsset(sm, c);
            c.AddLayer(new AnimatorControllerLayer { name = name, stateMachine = sm, defaultWeight = 1f });
            return sm;
        }

        public static AnimatorState AddState(AnimatorStateMachine sm, string name, Motion motion)
        {
            var st = sm.AddState(name);
            st.motion = motion;
            st.writeDefaultValues = false;   // MA が アバターの Write Defaults 設定に合わせる
            return st;
        }

        public static void AddTransition(AnimatorState from, AnimatorState to, AnimatorConditionMode mode, string param)
        {
            var t = from.AddTransition(to);
            t.hasExitTime = false;
            t.duration = 0f;
            t.AddCondition(mode, 0f, param);
        }

        /// <summary>複数条件（AND）・しきい値つきの遷移。</summary>
        public static void AddConditionalTransition(AnimatorState from, AnimatorState to,
            params (AnimatorConditionMode mode, string param, float threshold)[] conditions)
        {
            var t = from.AddTransition(to);
            t.hasExitTime = false;
            t.duration = 0f;
            foreach (var c in conditions) t.AddCondition(c.mode, c.threshold, c.param);
        }

        /// <summary>Any State からの遷移（自己遷移なし）。</summary>
        public static void AddAnyTransition(AnimatorStateMachine sm, AnimatorState to,
            params (AnimatorConditionMode mode, string param, float threshold)[] conditions)
        {
            var t = sm.AddAnyStateTransition(to);
            t.hasExitTime = false;
            t.duration = 0f;
            t.canTransitionToSelf = false;
            foreach (var c in conditions) t.AddCondition(c.mode, c.threshold, c.param);
        }
    }
}
