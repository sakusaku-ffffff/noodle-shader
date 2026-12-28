"""Run inside Blender with --background --python-exit-code 1 --python."""

import importlib.util
import json
from pathlib import Path
import sys
import tempfile
import unittest

import bpy

sys.dont_write_bytecode = True
export_script = Path(__file__).resolve().parents[1] / "Packages" / "io.github.sakusaku-ffffff.noodle-shader" / "NodeEditor" / "BlenderExport" / "bn_export.py"
spec = importlib.util.spec_from_file_location("bn_export", export_script)
bn_export = importlib.util.module_from_spec(spec)
spec.loader.exec_module(bn_export)


class BlenderExportTests(unittest.TestCase):
    def setUp(self):
        self.mat = bpy.data.materials.new(self.id())
        self.addCleanup(bpy.data.materials.remove, self.mat)
        if self.mat.node_tree is None:
            self.mat.use_nodes = True
        self.tree = self.mat.node_tree
        self.tree.nodes.clear()
        self.bsdf = self.tree.nodes.new("ShaderNodeBsdfPrincipled")
        output = self.tree.nodes.new("ShaderNodeOutputMaterial")
        self.tree.links.new(self.bsdf.outputs[0], output.inputs["Surface"])

    def read_export(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "materials.json"
            bn_export.export(path, [self.mat.name])
            return json.loads(path.read_text(encoding="utf-8"))["materials"][0]

    def node_values(self, material, node, field="props"):
        exported = next(n for n in material["nodes"] if n["name"] == node.name)
        return {entry["key"]: entry["value"] for entry in exported[field]}

    def assert_link(self, material, source, output, target, input_):
        self.assertIn({"fromNode": source.name, "fromSocket": output.identifier,
                       "toNode": target.name, "toSocket": input_.identifier}, material["links"])

    def test_value_and_rgb_output_defaults(self):
        value = self.tree.nodes.new("ShaderNodeValue")
        rgb = self.tree.nodes.new("ShaderNodeRGB")
        roughness = self.bsdf.inputs["Roughness"]
        base_color = self.bsdf.inputs["Base Color"]
        self.tree.links.new(value.outputs[0], roughness)
        self.tree.links.new(rgb.outputs[0], base_color)
        for number, rgba in ((0.125, (1, 0, 0, 1)), (0.875, (0, 0.5, 0, 0.25))):
            with self.subTest(number=number, rgba=rgba):
                value.outputs[0].default_value = number
                rgb.outputs[0].default_value = rgba
                material = self.read_export()
                self.assertEqual(float(self.node_values(material, value).get("value", "nan")), number)
                self.assertEqual(tuple(map(float, self.node_values(material, rgb).get("color", "0").split(","))), rgba)
                self.assert_link(material, value, value.outputs[0], self.bsdf, roughness)
                self.assert_link(material, rgb, rgb.outputs[0], self.bsdf, base_color)

    def test_integer_rna_properties(self):
        brick = self.tree.nodes.new("ShaderNodeTexBrick")
        brick.offset_frequency = 2
        brick.squash_frequency = 3
        brick.squash = 1.5
        self.tree.links.new(brick.outputs["Color"], self.bsdf.inputs["Base Color"])
        magic = self.tree.nodes.new("ShaderNodeTexMagic")
        magic.turbulence_depth = 4
        self.tree.links.new(magic.outputs["Fac"], self.bsdf.inputs["Roughness"])
        material = self.read_export()
        props = self.node_values(material, brick)
        self.assertEqual([props["offset_frequency"], props["squash_frequency"]], ["2", "3"])
        self.assertEqual(float(props["squash"]), 1.5)
        self.assertEqual(self.node_values(material, magic)["turbulence_depth"], "4")

    def test_dithered_preserves_constant_and_linked_alpha(self):
        self.mat.surface_render_method = "DITHERED"
        alpha = self.bsdf.inputs["Alpha"]
        alpha.default_value = 0.25
        material = self.read_export()
        self.assertEqual(material["render_method"], "DITHERED")
        self.assertEqual(float(self.node_values(material, self.bsdf, "inputs")[alpha.identifier]), 0.25)
        self.assertFalse(any(link["toSocket"] == alpha.identifier for link in material["links"]))

        alpha.default_value = 1
        image = self.tree.nodes.new("ShaderNodeTexImage")
        image.image = bpy.data.images.new("Alpha fixture", width=1, height=1, alpha=True)
        self.addCleanup(bpy.data.images.remove, image.image)
        self.tree.links.new(image.outputs["Alpha"], alpha)
        material = self.read_export()
        self.assertEqual(material["render_method"], "DITHERED")
        self.assert_link(material, image, image.outputs["Alpha"], self.bsdf, alpha)


if __name__ == "__main__":
    result = unittest.main(argv=[__file__], exit=False).result
    if not result.wasSuccessful():
        raise RuntimeError("Blender JSON export regression tests failed")
