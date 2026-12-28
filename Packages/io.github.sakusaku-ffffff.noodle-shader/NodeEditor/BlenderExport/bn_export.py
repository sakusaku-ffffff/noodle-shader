"""Blender のマテリアルのノードツリーを JSON に書き出す（Noodle Shader ノードエディタの「Blender から読み込む」用）。

使い方（Blender 5.x）:
  ・Blender の テキストエディタで開いて実行する（シーンで使っているマテリアルをすべて書き出す）
  ・コマンドライン:
      blender -b scene.blend -P bn_export.py -- <出力の .json> [マテリアル名 ...]

書き出すのはアクティブな「マテリアル出力」から上流にたどれるノードだけ（つながっていないノードは捨てる）。
ソケットは identifier、プロパティは RNA の名前のまま書き出す。Unity 側で Noodle Shader のノード定義に
あるものだけを読み込む。形は Unity の JsonUtility で読めるように、辞書の代わりに {key, value} の配列にする。
"""
import json
import os
import sys

import bpy

# どのノードにもある UI 用のプロパティは書き出さない
SKIP_PROPS = {
    "rna_type", "name", "label", "location", "location_absolute", "width", "width_hidden", "height",
    "dimensions", "parent", "select", "show_options", "show_preview", "hide", "mute", "show_texture",
    "use_custom_color", "color", "color_tag", "bl_idname", "bl_label", "bl_description", "bl_icon",
    "bl_static_type", "bl_width_default", "bl_width_min", "bl_width_max", "bl_height_default",
    "bl_height_min", "bl_height_max", "type", "inputs", "outputs", "internal_links", "warning_propagation",
}


def _num(v):
    return repr(float(v))


def _socket_value(sock):
    if not hasattr(sock, "default_value"):
        return None
    v = sock.default_value
    try:
        return ",".join(_num(x) for x in v)
    except TypeError:
        if isinstance(v, (bool, int, float)):
            return _num(v)
    return None


def _props(node):
    out = {}
    for p in node.bl_rna.properties:
        if p.identifier in SKIP_PROPS or p.is_readonly:
            continue
        if p.type not in {"ENUM", "BOOLEAN", "INT", "FLOAT"} or getattr(p, "is_array", False):
            continue
        v = getattr(node, p.identifier)
        if p.type == "ENUM":
            if isinstance(v, (set, frozenset)):
                continue
            out[p.identifier] = str(v)
        elif p.type == "BOOLEAN":
            out[p.identifier] = "1" if v else "0"
        elif p.type == "INT":
            out[p.identifier] = str(v)
        else:
            out[p.identifier] = _num(v)
    return out


def _upstream(output):
    seen, stack = [], [output]
    while stack:
        n = stack.pop()
        if n in seen:
            continue
        seen.append(n)
        for s in n.inputs:
            for link in s.links:
                if link.is_valid and not link.is_muted:
                    stack.append(link.from_node)
    return seen


def _active_output(nt):
    outs = [n for n in nt.nodes if n.bl_idname == "ShaderNodeOutputMaterial"]
    for n in outs:
        if n.is_active_output:
            return n
    return outs[0] if outs else None


def _skip_reroutes(link):
    """リルートを飛ばして元のソケットを返す。"""
    s = link.from_socket
    n = link.from_node
    while n.bl_idname == "NodeReroute" and n.inputs[0].links:
        l2 = n.inputs[0].links[0]
        n, s = l2.from_node, l2.from_socket
    return n, s


def _uv_index(mat, uv_name):
    """マテリアルを使っている最初のメッシュで、UV の名前が何番目かを返す（見つからなければ 0）。"""
    if not uv_name:
        return 0
    for ob in bpy.data.objects:
        if ob.type == "MESH" and any(s.material == mat for s in ob.material_slots):
            names = [l.name for l in ob.data.uv_layers]
            if uv_name in names:
                return min(names.index(uv_name), 3)
    return 0


def export_material(mat):
    nt = mat.node_tree
    if nt is None:
        return None
    out = _active_output(nt)
    if out is None:
        return None
    nodes = [n for n in _upstream(out) if n.bl_idname != "NodeReroute"]
    names = {n.name for n in nodes}
    data_nodes = []
    for n in nodes:
        d = {
            "name": n.name,
            "type": n.bl_idname,
            "label": n.label,
            "location": {"x": n.location.x, "y": n.location.y},
            "props": _props(n),
            "inputs": {},
        }
        if n.bl_idname == "ShaderNodeValue":
            d["props"]["value"] = _socket_value(n.outputs[0])
        elif n.bl_idname == "ShaderNodeRGB":
            d["props"]["color"] = _socket_value(n.outputs[0])
        for s in n.inputs:
            v = _socket_value(s)
            if v is not None:
                d["inputs"][s.identifier] = v
        if n.bl_idname == "ShaderNodeTexImage" and n.image is not None:
            im = n.image
            d["image"] = {
                "name": im.name,
                "file": os.path.basename(bpy.path.abspath(im.filepath)) if im.filepath else im.name,
                "path": bpy.path.abspath(im.filepath) if im.filepath else "",
                "colorspace": im.colorspace_settings.name,
            }
            d["props"]["colorspace"] = "Non-Color" if im.colorspace_settings.name == "Non-Color" else "sRGB"
        if n.bl_idname == "ShaderNodeTangent" and n.direction_type == "UV_MAP":
            # Tangent ノードの UV マップも名前（文字列）なので、UV Map ノードと同じくスロット番号に直す
            d["props"]["uv_map"] = f"UV{_uv_index(mat, n.uv_map)}"
        if n.bl_idname == "ShaderNodeUVMap":
            # Noodle Shader は UV の名前ではなくスロット番号（UV0〜UV3）で読むので、このマテリアルを使う
            # メッシュでの並び順に直す（名前が空ならアクティブなレンダー用の UV = UV0）
            d["props"]["uv_map"] = f"UV{_uv_index(mat, n.uv_map)}"
        if n.bl_idname == "ShaderNodeValToRGB":
            cr = n.color_ramp
            d["props"]["interpolation"] = cr.interpolation
            d["ramp"] = [{"pos": e.position, "color": list(e.color)} for e in cr.elements]
        if hasattr(n, "mapping") and n.bl_idname in {"ShaderNodeRGBCurve", "ShaderNodeVectorCurve", "ShaderNodeFloatCurve"}:
            m = n.mapping
            d["props"]["extend"] = m.extend
            handles = {"AUTO": 0, "AUTO_CLAMPED": 1, "VECTOR": 2}
            d["curves"] = [{"points": [{"x": p.location[0], "y": p.location[1], "handle": handles.get(p.handle_type, 0)}
                                       for p in c.points]} for c in m.curves]
        d["props"] = [{"key": k, "value": v} for k, v in d["props"].items()]
        d["inputs"] = [{"key": k, "value": v} for k, v in d["inputs"].items()]
        data_nodes.append(d)

    links = []
    for n in nodes:
        for s in n.inputs:
            for link in s.links:
                if not link.is_valid or link.is_muted:
                    continue
                fn, fs = _skip_reroutes(link)
                if fn.name in names:
                    links.append({"fromNode": fn.name, "fromSocket": fs.identifier,
                                  "toNode": n.name, "toSocket": s.identifier})

    return {
        "name": mat.name,
        "render_method": getattr(mat, "surface_render_method", "DITHERED"),
        "blend_method": getattr(mat, "blend_method", "OPAQUE"),
        "backface_culling": bool(getattr(mat, "use_backface_culling", False)),
        "nodes": data_nodes,
        "links": links,
    }


def export(path, names=None):
    mats = []
    if names:
        targets = [bpy.data.materials[n] for n in names]
    else:
        used = set()
        for ob in bpy.data.objects:
            if ob.type == "MESH":
                for s in ob.material_slots:
                    if s.material is not None:
                        used.add(s.material)
        targets = sorted(used, key=lambda m: m.name)
    for m in targets:
        d = export_material(m)
        if d is not None:
            mats.append(d)
    doc = {"format": "blenderport-nodes", "version": 1, "blender": bpy.app.version_string, "materials": mats}
    with open(path, "w", encoding="utf-8") as f:
        json.dump(doc, f, ensure_ascii=False, indent=1)
    print(f"bn_export: {len(mats)} materials -> {path}")
    for m in mats:
        print(f"  {m['name']}: {len(m['nodes'])} nodes, {len(m['links'])} links")
    return path


if __name__ == "__main__":
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    if argv:
        export(argv[0], argv[1:] or None)
    else:
        blend = bpy.data.filepath
        export(os.path.splitext(blend)[0] + "_materials.json" if blend else os.path.join(bpy.app.tempdir, "materials.json"))
