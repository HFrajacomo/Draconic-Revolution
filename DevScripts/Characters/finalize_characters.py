"""
Makes Assets/BlenderFiles/Characters.blend game-ready, in place, and exports Characters.fbx.

	"C:\\Program Files\\Blender Foundation\\Blender 5.1\\blender.exe" -b Assets/BlenderFiles/Characters.blend --python DevScripts/Characters/finalize_characters.py

Run it with the file closed in Blender, after any hand edit (build_characters.py also runs it at the end). It:
	1. removes every material and image from the file: in game a model is a mesh plus a texture, joined by the db files;
	2. gives every body part UVs of its own inside 0-1 for a 128x128 texture, at 28.8 px per Blender unit, on whole
	   pixels. A part whose UVs are already laid out that way is left alone. A part with broken UVs (overlapping
	   islands, outside its texture, or stretched by a hand edit) is unwrapped again by projecting each face onto
	   the side of a cube it faces most;
	3. writes the base textures (see TEXTURES) in Assets/Resources/CharacterModels/Textures, only the ones that don't
	   exist yet: a texture that is there may be painted by hand, so it is never overwritten;
	4. saves the .blend and exports Characters.fbx with every animation (export_characters.py).
Geometry, faces, vertex weights, the rig and the animations are never changed.

Texture convention (every texture is 128x128 RGBA, Point filtered in Unity):
	R = skin colour, G = primary colour, B = secondary colour, A = cut-out (alpha clip at 0.5).
The face is the one exception: it uses the Face shader, and its strip holds one 128x128 frame per expression.
"""
import bpy, os, sys, math
import numpy as np
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, '..', '..'))
TEX_DIR = os.path.join(REPO, 'Assets', 'Resources', 'CharacterModels', 'Textures')
BLEND_OUT = os.path.join(REPO, 'Assets', 'BlenderFiles', 'Characters.blend')

TEX = 128			# every model texture is TEX x TEX (the face strip is TEX x TEX per frame)
D = 28.8			# texel density: pixels per Blender unit (64 px per Unity metre at the 0.45 model scale)
FACE_DESIGN = 32	# the face is drawn on a 32 px grid (same texel density as the body) and scaled up to TEX
FACE_FRAMES = 4		# FaceExpressionAnimator blinks 0 <-> 1 and 2 <-> 3

SKIN_PARTS = ('C2_Head', 'C2_Torso', 'C2_Legs', 'C2_Feet', 'C2_Ears_Human', 'C2_Ears_Elven', 'C2_Ears_Orcish',
	'C2_Horns_Dragonling')	# all on C2_Skin (the hands are part of C2_Torso), except the horns: full-green C2_Primary in a fixed colour
HAIR_PARTS = ('C2_Hair_Short_SidePart', 'C2_Hair_Long_Straight')						# own texture each
# Base textures written when missing: C2_Skin (full red), the face strip, and full-green hair (no cut-out until painted)
TEXTURES = ('C2_Skin', 'C2_Hair_Short_SidePart', 'C2_Hair_Long_Straight', 'C2_Face')
# UV scale the parts of an old file were laid out at (pixels per UV unit), when the mesh doesn't say
OLD_UV_SIZE = {n: 256 for n in SKIN_PARTS}
OLD_UV_SIZE.update({n: 128 for n in HAIR_PARTS})


# ============================================================ UV islands
def uv_islands(me, uv, size):
	"""Faces grouped into islands: two faces are joined when they share an edge with the same UVs on both ends."""
	parent = list(range(len(me.polygons)))
	def find(a):
		while parent[a] != a:
			parent[a] = parent[parent[a]]; a = parent[a]
		return a
	edge_owner = {}
	for p in me.polygons:
		li = list(p.loop_indices)
		for k in range(len(li)):
			a, b = li[k], li[(k + 1) % len(li)]
			va, vb = me.loops[a].vertex_index, me.loops[b].vertex_index
			ua = tuple(round(c * size, 3) for c in uv[a]); ub = tuple(round(c * size, 3) for c in uv[b])
			key = (min((va, ua), (vb, ub)), max((va, ua), (vb, ub)))
			if key in edge_owner:
				ra, rb = find(edge_owner[key]), find(p.index)
				if ra != rb: parent[ra] = rb
			else:
				edge_owner[key] = p.index
	groups = {}
	for p in me.polygons: groups.setdefault(find(p.index), []).append(p.index)
	return list(groups.values())

def tri_texels(a, b, c, size):
	"""Texels whose centres lie inside the triangle (pixel units)."""
	(ax, ay), (bx, by), (cx, cy) = a, b, c
	den = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy)
	if abs(den) < 1e-9: return
	for py in range(int(math.floor(min(ay, by, cy))), int(math.ceil(max(ay, by, cy)))):
		for px in range(int(math.floor(min(ax, bx, cx))), int(math.ceil(max(ax, bx, cx)))):
			sx, sy = px + 0.5, py + 0.5
			l1 = ((by - cy) * (sx - cx) + (cx - bx) * (sy - cy)) / den
			l2 = ((cy - ay) * (sx - cx) + (ax - cx) * (sy - cy)) / den
			if min(l1, l2, 1 - l1 - l2) >= -1e-6: yield px, py

OVERLAP = 'overlapping islands'

def uv_problems(me, uv, size):
	"""Why the current UVs can't be kept: outside the texture, a texel density off by >20 %, or overlapping islands
	(checked last, so OVERLAP means the islands themselves are fine and only need moving apart, e.g. after a join)."""
	area3, area2 = 0.0, 0.0
	for p in me.polygons:
		area3 += p.area
		pts = [Vector(uv[l]) * size for l in p.loop_indices]
		if any(q.x < -1e-3 or q.y < -1e-3 or q.x > size + 1e-3 or q.y > size + 1e-3 for q in pts):
			return 'outside its texture'
		area2 += abs(sum(pts[i].x * pts[(i + 1) % len(pts)].y - pts[(i + 1) % len(pts)].x * pts[i].y for i in range(len(pts)))) / 2
	density = math.sqrt(area2 / area3) if area3 > 0 else D
	if abs(density - D) / D > 0.2: return 'texel density %.1f px/BU instead of %.1f' % (density, D)
	owner = {}
	for k, faces in enumerate(uv_islands(me, uv, size)):
		for fi in faces:
			pts = [Vector(uv[l]) * size for l in me.polygons[fi].loop_indices]
			for t in range(1, len(pts) - 1):
				for px in tri_texels(pts[0], pts[t], pts[t + 1], size):
					if owner.setdefault(px, k) != k: return OVERLAP
	return None

CUBE_AXES = {		# (tangent, bitangent) per dominant normal direction, so every projected face keeps its winding
	(0, 1): (Vector((0, 1, 0)), Vector((0, 0, 1))), (0, -1): (Vector((0, -1, 0)), Vector((0, 0, 1))),
	(1, 1): (Vector((-1, 0, 0)), Vector((0, 0, 1))), (1, -1): (Vector((1, 0, 0)), Vector((0, 0, 1))),
	(2, 1): (Vector((1, 0, 0)), Vector((0, 1, 0))), (2, -1): (Vector((-1, 0, 0)), Vector((0, 1, 0))),
}

def cube_unwrap(me, uv):
	"""Projects every face onto the cube side it faces most, at D px per unit (pixel units, not packed yet)."""
	for p in me.polygons:
		n = p.normal
		axis = max(range(3), key=lambda a: abs(n[a]))
		T, B = CUBE_AXES[(axis, 1 if n[axis] >= 0 else -1)]
		for l in p.loop_indices:
			co = me.vertices[me.loops[l].vertex_index].co
			uv[l] = (co.dot(T) * D, co.dot(B) * D)

def pack_islands(me, uv, size):
	"""Moves every island (pixel units in uv) by whole pixels into a TEX x TEX square, 1 texel apart. Returns rows used."""
	islands = []
	for faces in uv_islands(me, uv, 1):
		loops = [l for fi in faces for l in me.polygons[fi].loop_indices]
		xs = [uv[l][0] for l in loops]; ys = [uv[l][1] for l in loops]
		x0, y0 = math.floor(min(xs) + 1e-4), math.floor(min(ys) + 1e-4)
		w, h = math.ceil(max(xs) - 1e-4) - x0, math.ceil(max(ys) - 1e-4) - y0
		islands.append({'loops': loops, 'x0': x0, 'y0': y0, 'w': max(w, 1), 'h': max(h, 1)})
	occ = np.zeros((size, size), dtype=bool)
	used = 0
	for isl in sorted(islands, key=lambda i: (-i['h'], -i['w'])):
		w_, h_ = isl['w'] + 1, isl['h'] + 1
		if w_ > size or h_ > size: raise SystemExit('[C2] %s: an island of %dx%d px is bigger than the %d px texture' % (me.name, isl['w'], isl['h'], size))
		S = np.zeros((size + 1, size + 1), dtype=np.int32)
		S[1:, 1:] = occ.astype(np.int32).cumsum(0).cumsum(1)
		win = S[h_:, w_:] - S[:-h_, w_:] - S[h_:, :-w_] + S[:-h_, :-w_]
		free = np.argwhere(win == 0)
		if not len(free): raise SystemExit('[C2] %s does not fit in a %d px texture at %.1f px per unit' % (me.name, size, D))
		y, x = (int(c) for c in free[0])
		occ[y:y + h_, x:x + w_] = True
		used = max(used, y + h_)
		for l in isl['loops']:
			uv[l] = ((uv[l][0] - isl['x0'] + x) / size, (uv[l][1] - isl['y0'] + y) / size)
	return used

def layout_part(ob, log):
	"""Gives a skin part its own 0-1 UVs for a TEX texture. Returns nothing; reports what it did in log."""
	me = ob.data
	src = me.get('c2_uv_size', OLD_UV_SIZE.get(me.name, TEX))
	layer = me.uv_layers.active
	uv = [tuple(l.uv) for l in layer.data]
	if src == TEX and uv_problems(me, uv, TEX) is None:
		log.append('%-24s UVs already on its own %d px texture, kept' % (me.name, TEX)); return
	why = uv_problems(me, uv, src)
	if why is None or why == OVERLAP:
		uv = [(u * src, v * src) for u, v in uv]			# pixel units at the same density: only moved
		how = 'islands moved' + (' apart (they overlapped)' if why == OVERLAP else '')
	else:
		cube_unwrap(me, uv)
		how = 'unwrapped again (%s)' % why
	used = pack_islands(me, uv, TEX)
	for l, c in zip(layer.data, uv): l.uv = c
	me['c2_uv_size'] = TEX
	log.append('%-24s %s, %d of %d rows used' % (me.name, how, used, TEX))


# ============================================================ textures
def save_png(name, arr):
	"""arr: H x W x 4 floats, row 0 at the bottom (Blender's order)."""
	h, w = arr.shape[:2]
	img = bpy.data.images.new(name, width=w, height=h, alpha=True)
	img.colorspace_settings.name = 'Non-Color'		# write the values as they are
	img.pixels.foreach_set(arr.reshape(-1).astype(np.float32))
	img.filepath_raw = os.path.join(TEX_DIR, name + '.png')
	img.file_format = 'PNG'
	img.save()
	bpy.data.images.remove(img)

def skin_texture():
	a = np.zeros((TEX, TEX, 4), dtype=np.float32)
	a[..., 0] = 1.0; a[..., 3] = 1.0					# full red: every texel takes the skin colour
	return a

def hair_texture(alpha):
	a = np.zeros((TEX, TEX, 4), dtype=np.float32)
	a[..., 1] = 1.0										# full green: the hair takes the primary colour
	a[..., 3] = 1.0 if alpha is None else (alpha > 0.5).astype(np.float32)
	return a

def face_strip():
	"""
	Face strip in the Face shader's colour code (Face.shadergraph):
		transparent = skin colour, grey (R = G = B) = itself, only red r = skin x r, only blue b = face primary x b (the
		iris), only green g = face secondary x g, red = blue v (no green) = hair colour x v, anything else = itself.
		(FaceMask in Assets/Scripts/Rendering/ShaderFunctions/CharacterMask.hlsl; see SOPs/add_new_character_model.md)
	Drawn on a 32 px grid (the body's texel density) and scaled x4, so face pixels match body pixels.
	Frames: 0 neutral, 1 neutral blink, 2 = 0, 3 = 1 (FaceExpressionAnimator blinks 0 <-> 1 and 2 <-> 3).
	"""
	IRIS, WHITE = (0.0, 0.0, 0.85, 1.0), (1.0, 1.0, 1.0, 1.0)
	BROW = (0.23, 0.17, 0.13, 1.0)
	LIP, LID = (0.0, 0.72, 0.0, 1.0), (0.0, 0.55, 0.0, 1.0)
	def frame(blink):
		f = np.zeros((FACE_DESIGN, FACE_DESIGN, 4), dtype=np.float32)		# [row from the bottom, column]
		for c0 in (12, 18):
			if blink:
				for c in (c0, c0 + 1): f[8, c] = LID
			else:
				for c in (c0, c0 + 1):
					for r in (8, 9): f[r, c] = IRIS
		if not blink: f[9, 13] = WHITE; f[9, 18] = WHITE
		for c in (11, 12, 13, 18, 19, 20): f[11, c] = BROW
		f[3, 15] = LIP; f[3, 16] = LIP
		k = TEX // FACE_DESIGN
		return np.repeat(np.repeat(f, k, axis=0), k, axis=1)
	frames = [frame(False), frame(True)]
	return np.concatenate([frames[i % 2] for i in range(FACE_FRAMES)], axis=1)

def write_textures(log):
	os.makedirs(TEX_DIR, exist_ok=True)
	for name in TEXTURES:
		if os.path.exists(os.path.join(TEX_DIR, name + '.png')):
			log.append('texture %-24s kept (already exists)' % name)
			continue
		if name == 'C2_Skin':
			arr = skin_texture()
		elif name == 'C2_Face':
			arr = face_strip()
		else:
			arr = hair_texture(None)
		save_png(name, arr)
		log.append('texture %-24s written, %dx%d' % (name, arr.shape[1], arr.shape[0]))


# ============================================================ entry point
def finalize(blend_path=BLEND_OUT):
	log = []
	for ob in bpy.data.objects:
		if ob.type == 'MESH': ob.data.materials.clear()
	for m in list(bpy.data.materials): bpy.data.materials.remove(m)
	for im in list(bpy.data.images): bpy.data.images.remove(im)
	log.append('materials and images in the file: %d, %d' % (len(bpy.data.materials), len(bpy.data.images)))

	for name in SKIN_PARTS:
		ob = bpy.data.objects.get(name)
		if ob is None: raise SystemExit('[C2] %s is missing from the file' % name)
		layout_part(ob, log)
	for name in HAIR_PARTS:
		ob = bpy.data.objects.get(name)
		if ob is not None: ob.data['c2_uv_size'] = TEX
	if 'C2_Face' in bpy.data.objects: bpy.data.objects['C2_Face'].data['c2_uv_size'] = TEX

	write_textures(log)

	for lib in list(bpy.data.libraries): bpy.data.libraries.remove(lib)
	bpy.context.preferences.filepaths.save_version = 0		# no .blend1 backups inside Assets/BlenderFiles
	bpy.ops.wm.save_as_mainfile(filepath=blend_path)
	log.append('saved %s' % blend_path)

	sys.dont_write_bytecode = True
	sys.path.insert(0, HERE)
	import export_characters
	log.append(export_characters.export())
	print('\n'.join('[C2] ' + line for line in log))

if __name__ == '__main__':
	finalize(bpy.data.filepath or BLEND_OUT)
