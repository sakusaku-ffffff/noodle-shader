// Noodle Shader — RGB カーブ / ベクトルカーブ / フロートカーブの編集 UI（Blender のカーブウィジェットに合わせる）
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace NoodleShader.NodeEditor
{
    public partial class BNNodeView
    {
        int curveSel;      // 編集中のカーブ（C / R / G / B など）
        int pointSel = -1; // 選択中の点
        bool curveDragging;

        static readonly Color[] CurveColors =
        {
            new Color(0.9f, 0.9f, 0.9f), new Color(0.95f, 0.35f, 0.35f), new Color(0.4f, 0.85f, 0.4f), new Color(0.45f, 0.55f, 1f)
        };

        void BuildCurve()
        {
            BNCurves.Ensure(data);
            var box = new IMGUIContainer(DrawCurve);
            box.AddToClassList("bn-curve");
            StopDrag(box);
            propsBox.Add(box);
        }

        Color CurveColor(int i)
        {
            if (data.type == "ShaderNodeRGBCurve") return CurveColors[i];
            if (data.type == "ShaderNodeVectorCurve") return CurveColors[i + 1];
            return CurveColors[0];
        }

        void DrawCurve()
        {
            BNCurves.Ensure(data);
            var names = BNCurves.CurveNames(data.type);
            curveSel = Mathf.Clamp(curveSel, 0, data.curves.Count - 1);
            var curve = data.curves[curveSel];
            var pts = curve.points;
            float lo = BNCurves.RangeMin(data.type), hi = BNCurves.RangeMax(data.type);
            var e = Event.current;

            // カーブの切り替えとボタン
            using (new EditorGUILayout.HorizontalScope())
            {
                if (names.Length > 1)
                {
                    int ns = GUILayout.Toolbar(curveSel, names, EditorStyles.miniButton, GUILayout.Width(26 * names.Length));
                    if (ns != curveSel) { curveSel = ns; pointSel = -1; }
                }
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(pointSel < 0 || pts.Count <= 2))
                    if (GUILayout.Button("-", EditorStyles.miniButtonLeft, GUILayout.Width(22)))
                    {
                        gv.Record("Curve Remove Point");
                        pts.RemoveAt(pointSel);
                        pointSel = -1;
                        gv.window.StructureChanged();
                    }
                if (GUILayout.Button(Ja ? "リセット" : "Reset", EditorStyles.miniButtonRight, GUILayout.Width(52)))
                {
                    gv.Record("Curve Reset");
                    curve.points = BNCurves.DefaultCurve(lo, hi).points;
                    pointSel = -1;
                    gv.window.StructureChanged();
                }
            }

            // グラフ
            var r = GUILayoutUtility.GetAspectRect(1f);
            r = new Rect(r.x + 2, r.y + 2, r.width - 4, r.height - 4);
            System.Func<float, float, Vector2> toScreen = (x, y) =>
                new Vector2(r.x + (x - lo) / (hi - lo) * r.width, r.yMax - (y - lo) / (hi - lo) * r.height);
            System.Func<Vector2, Vector2> toCurve = p =>
                new Vector2(lo + (p.x - r.x) / r.width * (hi - lo), lo + (r.yMax - p.y) / r.height * (hi - lo));

            if (e.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(r, new Color(0.16f, 0.16f, 0.16f));
                Handles.color = new Color(1f, 1f, 1f, 0.08f);
                for (int i = 1; i < 4; i++)
                {
                    float t = i / 4f;
                    Handles.DrawLine(new Vector3(r.x + r.width * t, r.y), new Vector3(r.x + r.width * t, r.yMax));
                    Handles.DrawLine(new Vector3(r.x, r.y + r.height * t), new Vector3(r.xMax, r.y + r.height * t));
                }
                bool ext = data.GetProp("extend", "EXTRAPOLATED") == "EXTRAPOLATED";
                // 選択していないカーブを薄く、選択中を最後に描く
                var order = Enumerable.Range(0, data.curves.Count).Where(i => i != curveSel).Concat(new[] { curveSel });
                foreach (int ci in order)
                {
                    var ev = BNCurves.Make(data.curves[ci], lo, hi, ext);
                    var col = CurveColor(ci);
                    if (ci != curveSel) col.a = 0.35f;
                    Handles.color = col;
                    var line = new List<Vector3>();
                    const int steps = 96;
                    for (int i = 0; i <= steps; i++)
                    {
                        float x = lo + (hi - lo) * i / steps;
                        float y = BNCurves.Evaluate(ev, x);
                        var p = toScreen(x, Mathf.Clamp(y, lo - (hi - lo), hi + (hi - lo)));
                        p.y = Mathf.Clamp(p.y, r.y, r.yMax);
                        line.Add(p);
                    }
                    Handles.DrawAAPolyLine(2f, line.ToArray());
                }
                for (int i = 0; i < pts.Count; i++)
                {
                    var p = toScreen(pts[i].x, pts[i].y);
                    var mk = new Rect(p.x - 3, p.y - 3, 6, 6);
                    EditorGUI.DrawRect(mk, i == pointSel ? Color.white : Color.black);
                    EditorGUI.DrawRect(new Rect(mk.x + 1, mk.y + 1, 4, 4), i == pointSel ? new Color(1f, 0.6f, 0.2f) : CurveColor(curveSel));
                }
            }

            int id = GUIUtility.GetControlID(FocusType.Passive);
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown:
                    if (e.button == 0 && r.Contains(e.mousePosition))
                    {
                        int best = -1; float bd = 8f;
                        for (int i = 0; i < pts.Count; i++)
                        {
                            float d = Vector2.Distance(toScreen(pts[i].x, pts[i].y), e.mousePosition);
                            if (d < bd) { bd = d; best = i; }
                        }
                        gv.Record("Curve Point");
                        if (best < 0)
                        {
                            // 空いている所をクリック: 点を追加（Blender と同じ）
                            var c = toCurve(e.mousePosition);
                            var np = new BNCurvePoint { x = Mathf.Clamp(c.x, lo, hi), y = Mathf.Clamp(c.y, lo, hi) };
                            pts.Add(np);
                            pts.Sort((a, b) => a.x.CompareTo(b.x));
                            best = pts.IndexOf(np);
                            gv.window.StructureChanged();
                        }
                        pointSel = best;
                        curveDragging = true;
                        GUIUtility.hotControl = id;
                        e.Use();
                    }
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl == id && curveDragging && pointSel >= 0 && pointSel < pts.Count)
                    {
                        var c = toCurve(e.mousePosition);
                        var sp = pts[pointSel];
                        sp.x = Mathf.Clamp(c.x, lo, hi);
                        sp.y = Mathf.Clamp(c.y, lo, hi);
                        pts.Sort((a, b) => a.x.CompareTo(b.x));
                        pointSel = pts.IndexOf(sp);
                        gv.window.StructureChanged();
                        e.Use();
                    }
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl == id) { GUIUtility.hotControl = 0; curveDragging = false; e.Use(); }
                    break;
            }

            // 選択中の点
            if (pointSel >= 0 && pointSel < pts.Count)
            {
                var sp = pts[pointSel];
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUI.BeginChangeCheck();
                    EditorGUIUtility.labelWidth = 14;
                    float nx = EditorGUILayout.FloatField("X", sp.x, GUILayout.MinWidth(40));
                    float ny = EditorGUILayout.FloatField("Y", sp.y, GUILayout.MinWidth(40));
                    EditorGUIUtility.labelWidth = 0;
                    int nh = EditorGUILayout.Popup(sp.handle,
                        Ja ? new[] { "自動", "自動（クランプ）", "ベクトル" } : new[] { "Auto", "Auto Clamped", "Vector" }, GUILayout.MinWidth(60));
                    if (EditorGUI.EndChangeCheck())
                    {
                        gv.Record("Curve Point");
                        sp.x = Mathf.Clamp(nx, lo, hi);
                        sp.y = Mathf.Clamp(ny, lo, hi);
                        sp.handle = nh;
                        pts.Sort((a, b) => a.x.CompareTo(b.x));
                        pointSel = pts.IndexOf(sp);
                        gv.window.StructureChanged();
                    }
                }
            }
        }
    }
}
