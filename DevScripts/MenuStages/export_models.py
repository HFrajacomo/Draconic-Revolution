"""
Exports the models the Menu Stage viewer draws to models.json: the character in its default clothes, playing Idle, and the aura crystal.

	"C:\\Program Files\\Blender Foundation\\Blender 5.1\\blender.exe" -b Assets/BlenderFiles/Characters.blend --python DevScripts/MenuStages/export_models.py

Only needed again when those models or the Idle animation change. It never saves a .blend.

models.json
	fps      frames per second of the frames below
	parts    [{name, texture, uv, frames}], one for each model of the character. Its triangles aren't indexed: 3 vertices for each triangle
	             uv      base64 of float32, 2 for each vertex. v goes up, as in Unity
	             frames  base64 of int16, one string for each frame, 3 values for each vertex, in 1/4000 of a block
	crystal  the same, with one frame. It points up and stands on y 0, 1 unit high
Positions are in Unity's axes: y up, and the character looks towards -z, like the one of the stages
"""
import array, base64, json, os
import bpy

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, '..', '..'))
CRYSTAL = os.path.join(REPO, 'Assets', 'BlenderFiles', 'Voxels', 'Crystal.blend')
OUT = os.path.join(HERE, 'models.json')

ACTION = 'Idle'
SCALE = 0.45			# PLAYER_MODEL_SCALING_FACTOR
UNITS = 4000			# int16 values in a block
FRAMES = 24				# frames taken from the whole action, spread evenly
PARTS = {
	'C3_Head': 'C3_Skin', 'C3_Ears_Human': 'C3_Skin', 'C3_Face': 'C3_Face_Gentle', 'C3_Top_Gloves': 'C3_Top_Gloves',
	'C3_Pants_Simple': 'C3_Pants_Simple', 'C3_Boots_Simple': 'C3_Boots_Simple', 'C3_Hair_Short_SidePart': 'C3_Hair_Short_SidePart',
}


def show_all(collection):
	collection.exclude = False
	collection.hide_viewport = False
	for child in collection.children: show_all(child)

def pack(values, kind):
	return base64.b64encode(array.array(kind, values).tobytes()).decode()

def triangles(ob, scale):
	"""Positions and UVs of the mesh as it is posed now. Blender is z up with the character facing -y, so (x, y, z) becomes (x, z, y)"""
	evaluated = ob.evaluated_get(bpy.context.evaluated_depsgraph_get())
	mesh = evaluated.to_mesh()
	mesh.calc_loop_triangles()
	layer = mesh.uv_layers.active.data
	points, uvs = [], []
	for tri in mesh.loop_triangles:
		for loop in reversed(tri.loops):		# swapping two axes mirrors the mesh, so triangles are turned back
			v = ob.matrix_world @ mesh.vertices[mesh.loops[loop].vertex_index].co
			points += [v.x * scale, v.z * scale, v.y * scale]
			uvs += list(layer[loop].uv)
	evaluated.to_mesh_clear()
	return points, uvs

def quantize(points):
	return pack([max(-32767, min(32767, round(p * UNITS))) for p in points], 'h')

def export_character():
	show_all(bpy.context.view_layer.layer_collection)
	arm = bpy.data.objects['CharacterArmature']
	action = bpy.data.actions[ACTION]
	arm.data.pose_position = 'POSE'
	arm.animation_data_create()
	arm.animation_data.action = action
	if hasattr(arm.animation_data, 'action_slot') and arm.animation_data.action_slot is None and len(action.slots) > 0:
		arm.animation_data.action_slot = action.slots[0]
	if 'BodyShape' in arm: arm['BodyShape'] = 0.5

	parts = {n: {'name': n, 'texture': t, 'uv': None, 'frames': []} for n, t in PARTS.items()}
	for n in PARTS: bpy.data.objects[n].hide_set(False); bpy.data.objects[n].hide_viewport = False
	start, end = action.frame_range
	for i in range(FRAMES):
		frame = start + (end - start) * i / FRAMES
		bpy.context.scene.frame_set(int(frame), subframe=frame - int(frame))
		for n in PARTS:
			points, uvs = triangles(bpy.data.objects[n], SCALE)
			parts[n]['frames'].append(quantize(points))
			parts[n]['uv'] = pack(uvs, 'f')
	seconds = (end - start) / bpy.context.scene.render.fps
	print('[STAGES] %s: %.1f s, %d frames' % (ACTION, seconds, FRAMES))
	return list(parts.values()), FRAMES / seconds

def export_crystal():
	bpy.ops.wm.open_mainfile(filepath=CRYSTAL)
	points, uvs = triangles(next(o for o in bpy.data.objects if o.type == 'MESH'), 1)
	low, high = min(points[1::3]), max(points[1::3])
	middle = [(min(points[a::3]) + max(points[a::3])) / 2 for a in (0, 2)]
	for i in range(0, len(points), 3):
		points[i] = (points[i] - middle[0]) / (high - low)
		points[i+1] = (points[i+1] - low) / (high - low)
		points[i+2] = (points[i+2] - middle[1]) / (high - low)
	return {'uv': pack(uvs, 'f'), 'frames': [quantize(points)]}

parts, fps = export_character()
with open(OUT, 'w', encoding='utf-8', newline='\n') as f:
	json.dump({'fps': round(fps, 3), 'units': UNITS, 'parts': parts, 'crystal': export_crystal()}, f, separators=(',', ':'))
print('[STAGES] wrote %s (%d KB)' % (OUT, os.path.getsize(OUT) // 1024))
