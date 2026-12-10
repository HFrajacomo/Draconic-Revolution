"""
Adds the Voxel Ambient GI override to HDRP Lit Shader Graphs (see VoxelAmbientGI in Assets/Scripts/Rendering/ShaderFunctions/VoxelLightIntensity.hlsl
and the APV notes in Game Details/Voxel_Lighting.md).

For each graph it:
 - turns on Graph Settings -> Override Baked GI (LightingData.m_OverrideBakedGI)
 - adds a Transform node (Tangent -> World, Direction, normalized) fed by whatever feeds the NormalTS block (or (0,0,1) if nothing does)
 - adds a VoxelAmbientGI Custom Function node (File mode, VoxelLightIntensity.hlsl) fed by the Transform node
 - adds the Baked GI and Baked Back GI blocks to the fragment context, fed by the Custom Function

Why: with the Light Probe System on Adaptive Probe Volumes, Deferred only keeps a material's Ambient Occlusion on pixels without emission,
and the voxel shaders gate the sky ambient through AO. Overriding Baked GI makes HDRP store ambient * AO in the GBuffer again.

The graph is edited as text (new objects are appended, ids are inserted into GraphData's lists), so the rest of the file stays byte-identical.
Idempotent: graphs that already have a VoxelAmbientGI node are skipped. Unity re-serializes the graph the next time it is saved.

Usage: python add_voxel_ambient_gi.py <graph.shadergraph> [more graphs...]
       With no arguments it processes DEFAULT_GRAPHS (relative to the project root).
"""

import json
import os
import sys
import uuid

# GUID of Assets/Scripts/Rendering/ShaderFunctions/VoxelLightIntensity.hlsl (from its .meta)
VOXEL_LIGHT_HLSL_GUID = "84b23346a69dc5f46876504c7e45df3a"
FUNCTION_NAME = "VoxelAmbientGI"

PROJECT_ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))

# Opaque (Deferred) graphs that gate the sky ambient through AO with VoxelLightShade
DEFAULT_GRAPHS = [
	"Assets/Shader/Game Shaders/Ground.shadergraph",
	"Assets/Shader/Game Shaders/Objects.shadergraph",
	"Assets/Shader/Game Shaders/LeavesShader.shadergraph",
	"Assets/Shader/Game Shaders/Ice.shadergraph",
	"Assets/Shader/Game Shaders/AnimatedObjects.shadergraph",
	"Assets/Shader/Game Shaders/DropItem.shadergraph",
	"Assets/Shader/Game Shaders/Foliage.shadergraph",
	"Assets/Shader/Clothing Shaders/BasicTextureWithColor.shadergraph",
	"Assets/Shader/Clothing Shaders/DragonlingSkin.shadergraph",
	"Assets/Shader/Clothing Shaders/Face.shadergraph",
	"Assets/Shader/Clothing Shaders/PlainClothing.shadergraph",
]


def new_id():
	return uuid.uuid4().hex


def parse_objects(text):
	decoder = json.JSONDecoder()
	objects = []
	i = 0

	while i < len(text):
		while i < len(text) and text[i].isspace():
			i += 1
		if i >= len(text):
			break
		obj, i = decoder.raw_decode(text, i)
		objects.append(obj)

	return objects


def draw_state(x, y, width, height):
	return {
		"m_Expanded": True,
		"m_Position": {"serializedVersion": "2", "x": float(x), "y": float(y), "width": float(width), "height": float(height)}
	}


def vector3_slot(slot_id, name, slot_type, stage, value=(0.0, 0.0, 0.0), slot_class="Vector3MaterialSlot"):
	return {
		"m_SGVersion": 0,
		"m_Type": "UnityEditor.ShaderGraph." + slot_class,
		"m_ObjectId": new_id(),
		"m_Id": slot_id,
		"m_DisplayName": name,
		"m_SlotType": slot_type,
		"m_Hidden": False,
		"m_HideConnector": False,
		"m_ShaderOutputName": name.replace(" ", ""),
		"m_StageCapability": stage,
		"m_CustomBinding": "",
		"m_Value": {"x": value[0], "y": value[1], "z": value[2]},
		"m_DefaultValue": {"x": value[0], "y": value[1], "z": value[2]},
		"m_Labels": []
	}


def node_common(sg_version, node_type, name, position, slots):
	return {
		"m_SGVersion": sg_version,
		"m_Type": node_type,
		"m_ObjectId": new_id(),
		"m_Group": {"m_Id": ""},
		"m_Name": name,
		"m_DrawState": position,
		"m_Slots": [{"m_Id": s["m_ObjectId"]} for s in slots],
		"synonyms": [],
		"m_Precision": 0,
		"m_PreviewExpanded": False,
		"m_DismissedVersion": 0,
		"m_PreviewMode": 0,
		"m_CustomColors": {"m_SerializableColors": []}
	}


def edge(out_node, out_slot, in_node, in_slot):
	return {
		"m_OutputSlot": {"m_Node": {"m_Id": out_node}, "m_SlotId": out_slot},
		"m_InputSlot": {"m_Node": {"m_Id": in_node}, "m_SlotId": in_slot}
	}


def indent_block(text, spaces):
	pad = " " * spaces
	return "\n".join(pad + line for line in text.split("\n"))


def insert_list_entries(text, start, key, entries_text, label):
	"""Inserts entries_text right after the opening bracket of the list `key`, searching from `start`."""
	marker = '"' + key + '": ['
	pos = text.find(marker, start)

	if pos < 0:
		raise ValueError("list " + label + " not found")

	after = pos + len(marker)
	# Empty list: "key": []
	if text[after] == "]":
		raise ValueError("list " + label + " is empty, not supported")

	return text[:after] + "\n" + entries_text + "," + text[after:]


def process(path):
	with open(path, "rb") as f:
		raw = f.read().decode("utf-8")

	crlf = "\r\n" in raw
	text = raw.replace("\r\n", "\n")
	objects = parse_objects(text)

	if any(o.get("m_Type") == "UnityEditor.ShaderGraph.CustomFunctionNode" and o.get("m_FunctionName") == FUNCTION_NAME for o in objects):
		print("skip (already has " + FUNCTION_NAME + "): " + path)
		return

	graph = objects[0]
	if graph.get("m_Type") != "UnityEditor.ShaderGraph.GraphData":
		raise ValueError("first object isn't GraphData")

	by_id = {o.get("m_ObjectId"): o for o in objects}

	# Override Baked GI
	lighting = [o for o in objects if o.get("m_Type") == "UnityEditor.Rendering.HighDefinition.ShaderGraph.LightingData"]
	if len(lighting) != 1:
		raise ValueError("expected 1 LightingData, found " + str(len(lighting)))
	if text.count('"m_OverrideBakedGI": false') != 1:
		raise ValueError("expected exactly one m_OverrideBakedGI: false")
	text = text.replace('"m_OverrideBakedGI": false', '"m_OverrideBakedGI": true')

	# What feeds NormalTS (the normal-mapped normal, in tangent space)
	normal_source = None
	for o in objects:
		if o.get("m_SerializedDescriptor") == "SurfaceDescription.NormalTS":
			for e in graph["m_Edges"]:
				if e["m_InputSlot"]["m_Node"]["m_Id"] == o["m_ObjectId"]:
					normal_source = (e["m_OutputSlot"]["m_Node"]["m_Id"], e["m_OutputSlot"]["m_SlotId"])

	if normal_source is not None and normal_source[0] not in by_id:
		raise ValueError("NormalTS source node not found")

	context = graph["m_FragmentContext"]["m_Position"]
	cx, cy = context["x"], context["y"]

	# Transform: Tangent -> World, Direction, normalized
	t_in = vector3_slot(0, "In", 0, 3, (0.0, 0.0, 1.0))
	t_out = vector3_slot(1, "Out", 1, 3)
	transform = node_common(2, "UnityEditor.ShaderGraph.TransformNode", "Transform", draw_state(cx - 1000, cy + 900, 212, 157), [t_in, t_out])
	transform["synonyms"] = ["world", "tangent", "object", "view", "screen", "convert"]
	transform["m_Conversion"] = {"from": 3, "to": 2}
	transform["m_ConversionType"] = 1
	transform["m_Normalize"] = True

	# VoxelAmbientGI custom function
	cf_in = vector3_slot(0, "NormalWS", 0, 2)
	cf_gi = vector3_slot(1, "BakedGI", 1, 2)
	cf_back = vector3_slot(2, "BackBakedGI", 1, 2)
	function = node_common(1, "UnityEditor.ShaderGraph.CustomFunctionNode", FUNCTION_NAME + " (Custom Function)", draw_state(cx - 650, cy + 900, 260, 120), [cf_in, cf_gi, cf_back])
	function["synonyms"] = ["code", "HLSL"]
	function["m_SourceType"] = 0
	function["m_FunctionName"] = FUNCTION_NAME
	function["m_FunctionSource"] = VOXEL_LIGHT_HLSL_GUID
	function["m_FunctionSourceUsePragmas"] = True
	function["m_FunctionBody"] = "Enter function body here..."

	# Baked GI blocks
	gi_slot = vector3_slot(0, "Baked GI", 0, 2, slot_class="DefaultMaterialSlot")
	back_slot = vector3_slot(0, "Baked Back GI", 0, 2, slot_class="DefaultMaterialSlot")
	gi_block = node_common(0, "UnityEditor.ShaderGraph.BlockNode", "SurfaceDescription.BakedGI", draw_state(0, 0, 0, 0), [gi_slot])
	back_block = node_common(0, "UnityEditor.ShaderGraph.BlockNode", "SurfaceDescription.BakedBackGI", draw_state(0, 0, 0, 0), [back_slot])
	for block, descriptor in ((gi_block, "SurfaceDescription.BakedGI"), (back_block, "SurfaceDescription.BakedBackGI")):
		block["m_PreviewExpanded"] = True
		block["m_SerializedDescriptor"] = descriptor

	edges = [
		edge(transform["m_ObjectId"], 1, function["m_ObjectId"], 0),
		edge(function["m_ObjectId"], 1, gi_block["m_ObjectId"], 0),
		edge(function["m_ObjectId"], 2, back_block["m_ObjectId"], 0),
	]
	if normal_source is not None:
		edges.insert(0, edge(normal_source[0], normal_source[1], transform["m_ObjectId"], 0))

	# GraphData lists (all inside the first object, which ends at the first blank line)
	graph_end = text.find("\n}\n") + 2

	def id_entries(ids, spaces):
		return ",\n".join(indent_block(json.dumps({"m_Id": i}, indent=4), spaces) for i in ids)

	head = text[:graph_end]
	rest = text[graph_end:]

	head = insert_list_entries(head, 0, "m_Nodes", id_entries([transform["m_ObjectId"], function["m_ObjectId"], gi_block["m_ObjectId"], back_block["m_ObjectId"]], 8), "m_Nodes")
	head = insert_list_entries(head, 0, "m_Edges", ",\n".join(indent_block(json.dumps(e, indent=4), 8) for e in edges), "m_Edges")
	fragment = head.find('"m_FragmentContext"')
	if fragment < 0:
		raise ValueError("m_FragmentContext not found")
	head = insert_list_entries(head, fragment, "m_Blocks", id_entries([gi_block["m_ObjectId"], back_block["m_ObjectId"]], 12), "fragment m_Blocks")

	new_objects = [transform, t_in, t_out, function, cf_in, cf_gi, cf_back, gi_block, gi_slot, back_block, back_slot]

	body = (head + rest).rstrip()
	tail = text[len(text.rstrip()):] or "\n"
	body += "\n\n" + "\n\n".join(json.dumps(o, indent=4, ensure_ascii=False) for o in new_objects) + tail

	# Sanity check: the result still parses and has everything wired
	check = parse_objects(body)
	check_ids = {o.get("m_ObjectId") for o in check}
	check_graph = check[0]
	for o in new_objects:
		if o["m_ObjectId"] not in check_ids:
			raise ValueError("object missing after write")
	if len(check_graph["m_Edges"]) != len(graph["m_Edges"]) + len(edges):
		raise ValueError("edge count mismatch after write")
	if len(check_graph["m_FragmentContext"]["m_Blocks"]) != len(graph["m_FragmentContext"]["m_Blocks"]) + 2:
		raise ValueError("block count mismatch after write")

	if crlf:
		body = body.replace("\n", "\r\n")

	with open(path, "wb") as f:
		f.write(body.encode("utf-8"))

	print("done (" + ("NormalTS source wired" if normal_source else "no NormalTS source, vertex normal") + "): " + path)


def main():
	paths = sys.argv[1:] or [os.path.join(PROJECT_ROOT, p) for p in DEFAULT_GRAPHS]
	failed = False

	for p in paths:
		try:
			process(p)
		except Exception as e:
			failed = True
			print("FAILED: " + p + ": " + str(e))

	sys.exit(1 if failed else 0)


if __name__ == "__main__":
	main()
