"""
Character model generator (the "Pixel-Forged" body).

Rebuilds parts of Assets/BlenderFiles/Characters.blend procedurally, then runs finalize_characters.py on it (textures,
UV check, no materials, save, Characters.fbx export with every animation):
	"C:\\Program Files\\Blender Foundation\\Blender 5.1\\blender.exe" -b --python DevScripts/Characters/build_characters.py -- --overwrite --only C2_Feet

The script refuses to overwrite the .blend unless "--overwrite" is passed.

KEEPING HAND-MADE EDITS: a part that is not rebuilt is copied from the existing .blend as it is (geometry, UVs and
vertex weights). Every part has its own UVs for its own 128x128 texture, so rebuilt parts never move kept ones.
	-- --overwrite --only C2_Feet,C2_Head	rebuild only these parts, keep every other part from the file
	-- --overwrite							rebuild every part
The hands are part of C2_Torso (joined by hand on 2026-12-11), so rebuilding C2_Torso also rebuilds the procedural
hands, welded to the wrists. After editing any hand geometry, re-apply its weights with reweight_hands.py.
Every generated mesh stores a fingerprint of its geometry ("c2_hash"). If a part that is about to be rebuilt was
edited in Blender since it was generated, the script lists it and stops, so the edit is never lost silently: keep it
out of --only, port the edit into this script, or pass "--discard-edits" to rebuild it anyway.

The rig is authored in Characters.blend itself: CharacterArmature (with the Index and Shape_* bones and the BodyShape
drivers) and every animation (action) are copied from the file unchanged, so bone names, rest pose, rolls and
animations never change here. Edit them in Blender.

Textures are written to Assets/Resources/CharacterModels/Textures. The .blend holds no materials: in game a model is a
mesh plus a texture, joined in the db files (see finalize_characters.py).

Conventions: metric, Z up, the character faces -Y, .L is +X.
Unity scales the model by Constants.PLAYER_MODEL_SCALING_FACTOR (0.45), so the texel density
of 64 px per Unity metre is 28.8 px per Blender unit.
"""
import bpy, math, os, sys, hashlib
import numpy as np
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, '..', '..'))
TEX_DIR = os.path.join(REPO, 'Assets', 'Resources', 'CharacterModels', 'Textures')
BLEND_OUT = os.path.join(REPO, 'Assets', 'BlenderFiles', 'Characters.blend')

D = 28.8			# texel density: pixels per Blender unit (64 px per Unity metre)
TEX = 128			# every part has its own TEX x TEX texture (see finalize_characters.py)
FACE_TEX = 32		# the face is laid out on a 32 px grid (body texel density), its texture frames are that x4
FRONT = Vector((0, -1, 0))
UP = Vector((0, 0, 1))
LIGHT = Vector((-0.35, -0.55, 0.75)).normalized()

def clamp(x, a=0.0, b=1.0):
	return a if x < a else (b if x > b else x)

def hsh(x, y):
	h = (int(x) * 374761393 + int(y) * 668265263) & 0xffffffff
	h = (h ^ (h >> 13)) * 1274126177 & 0xffffffff
	return (h ^ (h >> 16)) & 0xffffffff

def geo_hash(me):
	"""Fingerprint of a mesh's geometry (vertex positions and faces), stored on every generated mesh."""
	h = hashlib.md5()
	for v in me.vertices: h.update(('%.5f,%.5f,%.5f;' % tuple(v.co)).encode())
	for p in me.polygons: h.update((','.join(map(str, p.vertices)) + ';').encode())
	return h.hexdigest()

# The .blend holds the rig, the animations and hand edits. Never overwrite it silently.
if not os.path.exists(BLEND_OUT):
	raise SystemExit('[C2] %s is missing: the rig and the animations are authored there, so this script can only '
		'rebuild parts of an existing file.' % BLEND_OUT)
if '--overwrite' not in sys.argv:
	raise SystemExit('[C2] %s already exists. Re-run with "-- --overwrite" to regenerate it (parts outside "--only", '
		'are kept from the file).' % BLEND_OUT)

PART_NAMES = ['C2_Head', 'C2_Face', 'C2_Torso', 'C2_Legs', 'C2_Feet', 'C2_Ears_Human',
	'C2_Ears_Elven', 'C2_Ears_Orcish', 'C2_Horns_Dragonling',
	'C2_Hair_Short_SidePart', 'C2_Hair_Long_Straight']
ONLY = None
if '--only' in sys.argv:
	ONLY = {n.strip() for n in sys.argv[sys.argv.index('--only') + 1].split(',') if n.strip()}
	unknown = ONLY - set(PART_NAMES)
	if unknown: raise SystemExit('[C2] unknown part(s) in --only: %s. Parts: %s' % (', '.join(sorted(unknown)), ', '.join(PART_NAMES)))

def wants_rebuild(name):
	return ONLY is None or name in ONLY

# ============================================================ scene + rig
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.unit_settings.system = 'METRIC'
scene.unit_settings.scale_length = 1.0

# ------------------------------------------------------------ keep the parts that are not rebuilt
# A mesh datablock carries the geometry, UVs and vertex groups (group names live on the mesh).
KEPT = {}
if os.path.exists(BLEND_OUT):
	with bpy.data.libraries.load(BLEND_OUT, link=False) as (src, dst):
		dst.meshes = [n for n in src.meshes if n in PART_NAMES]
	# A part about to be rebuilt that was edited by hand since it was generated would be lost: stop and say which.
	edited = [me.name for me in dst.meshes if wants_rebuild(me.name)
		and me.get('c2_hash') is not None and me['c2_hash'] != geo_hash(me)]
	if edited and '--discard-edits' not in sys.argv:
		raise SystemExit('[C2] These meshes were edited in Blender since they were generated and would be replaced: %s. '
			'Leave them out of "--only", port the edits into build_characters.py, or pass "--discard-edits" to '
			'rebuild them anyway.' % ', '.join(edited))
	for me in dst.meshes:
		if wants_rebuild(me.name): bpy.data.meshes.remove(me)
		else: KEPT[me.name] = me; me.materials.clear()
	for m in list(bpy.data.materials): bpy.data.materials.remove(m)		# only the appended copies exist here
	for im in list(bpy.data.images): bpy.data.images.remove(im)

def rebuilt(name):
	return name not in KEPT

def new_collection(name, parent=None):
	c = bpy.data.collections.new(name)
	(parent or scene.collection).children.link(c)
	return c

COL_RIG = new_collection('Rig')
COL_BODY = new_collection('Body')
COL_ADDONS = new_collection('Addons')
COL_HAIR = new_collection('Hair')
COL_HAIR_SHORT = new_collection('Hair_Short', COL_HAIR)
COL_HAIR_LONG = new_collection('Hair_Long', COL_HAIR)

# The rig and every animation come from Characters.blend unchanged (bones, rest pose, BodyShape drivers, actions)
with bpy.data.libraries.load(BLEND_OUT, link=False) as (src, dst):
	dst.objects = ['CharacterArmature'] if 'CharacterArmature' in src.objects else []
	dst.actions = list(src.actions)
if not dst.objects or dst.objects[0] is None:
	raise SystemExit('[C2] CharacterArmature is missing from %s' % BLEND_OUT)
arm = dst.objects[0]
COL_RIG.objects.link(arm)
if arm.animation_data is not None:
	arm.animation_data.action = None		# rest pose; the drivers stay
for pb in arm.pose.bones:
	pb.location = (0, 0, 0); pb.rotation_quaternion = (1, 0, 0, 0); pb.rotation_euler = (0, 0, 0); pb.scale = (1, 1, 1)
for a in bpy.data.actions:
	a.use_fake_user = True				# animations aren't assigned to anything: keep them saved
missing = [n for n in ('Index.L', 'IndexTip.L', 'Index.R', 'IndexTip.R', 'Shape_Chest.L', 'Shape_Chest.R', 'Shape_Waist',
	'Shape_Hip.L', 'Shape_Hip.R') if n not in arm.data.bones]
if missing or 'BodyShape' not in arm:
	raise SystemExit('[C2] CharacterArmature in %s is missing %s' % (BLEND_OUT, ', '.join(missing + ([] if 'BodyShape' in arm else ['the BodyShape property']))))
bpy.context.view_layer.objects.active = arm
arm.select_set(True)

BONES = {b.name: (b.head_local.copy(), b.tail_local.copy()) for b in arm.data.bones}

# ============================================================ mesh building
def blend_w(wts, bone, s):
	if s <= 0: return wts
	out = {k: v * (1 - s) for k, v in wts.items()}
	out[bone] = out.get(bone, 0.0) + s
	return out

def overlay(p, wts):
	"""Shape-bone and shoulder weights as a pure function of position, so seam rings match across parts.
	The arms are built without it (explicit weights only)."""
	x, y, z = p.x, p.y, p.z
	sx = '.L' if x > 0 else '.R'
	f = -y
	# the |x| upper limits keep arms and hands (which hang beside these regions) free of shape-bone weights;
	# reweight_hands.py uses the same limits (SHAPE_LIMITS)
	if 2.78 < z < 3.22 and f > 0.10 and 0.02 < abs(x) <= 0.36:
		wts = blend_w(wts, 'Shape_Chest' + sx, 0.8 * clamp(1 - abs(z - 3.0) / 0.22) * clamp((f - 0.10) / 0.12))
	if 2.25 < z < 2.75 and 0.18 < abs(x) <= 0.45:
		wts = blend_w(wts, 'Shape_Waist', 0.55 * clamp(1 - abs(z - 2.5) / 0.25) * clamp((abs(x) - 0.18) / 0.12))
	if 1.76 < z < 2.20 and 0.16 < abs(x) <= 0.55:
		wts = blend_w(wts, 'Shape_Hip' + sx, 0.5 * clamp(1 - abs(z - 1.98) / 0.22) * clamp((abs(x) - 0.16) / 0.14))
	if z > 3.02 and abs(x) > 0.28:
		wts = blend_w(wts, 'Shoulder' + sx, 0.5 * clamp((abs(x) - 0.28) / 0.12) * clamp((z - 3.02) / 0.12))
	return wts

def finalize_w(wts):
	items = sorted(((k, v) for k, v in wts.items() if v > 1e-4), key=lambda kv: -kv[1])[:4]
	s = sum(v for _, v in items)
	return {k: v / s for k, v in items}

class Station:
	"""One cross-section ring: centre, axis frame, half sizes (w along side, d along front) and weights."""
	def __init__(s, c, axis, w, d, wts, front_ref=FRONT, adj=None, name=None):
		s.c = Vector(c); s.axis = Vector(axis).normalized()
		f = Vector(front_ref) - s.axis * s.axis.dot(Vector(front_ref)); f.normalize()
		s.front = f; s.side = s.axis.cross(f).normalized()
		s.w, s.d, s.wts, s.adj, s.name = w, d, wts, adj, name
	def ring(s, n):
		pts = []
		for k in range(n):
			t = -math.pi / 2 + 2 * math.pi * k / n
			p = s.c + s.side * (s.w * math.cos(t)) + s.front * (s.d * math.sin(t))
			if s.adj: p = s.adj(k, t, p)
			pts.append(p)
		return pts
	def weights(s, p):
		return s.wts(p) if callable(s.wts) else dict(s.wts)

def box_station(c, axis, w, d, wts, front_ref=FRONT):
	"""A 4-vertex rectangular ring (use with n = 4): corners at +-w along side and +-d along front."""
	st = Station(c, axis, w, d, wts, front_ref)
	corner = ((1, -1), (1, 1), (-1, 1), (-1, -1))
	st.adj = lambda k, t, p, st=st: st.c + st.side * (st.w * corner[k][0]) + st.front * (st.d * corner[k][1])
	return st

class Ring:
	"""A loop of vertices that already exist in the part, used as a loft station: the loft welds onto them."""
	def __init__(s, ids): s.ids = list(ids)

def align_loop(part, ids, st, n):
	"""Rotate/reverse an existing vertex loop so that ids[k] faces the same way as st.ring(n)[k] (shape match)."""
	target = st.ring(n)
	ct = sum(target, Vector()) / n
	cl = sum((part.v[i] for i in ids), Vector()) / len(ids)
	best = None
	for loop in (list(ids), list(reversed(ids))):
		for sh in range(n):
			cand = loop[sh:] + loop[:sh]
			cost = sum(((part.v[i] - cl) - (p - ct)).length_squared for i, p in zip(cand, target))
			if best is None or cost < best[0]: best = (cost, cand)
	return Ring(best[1])

class Part:
	def __init__(s, name, atlas, use_overlay=True):
		s.name, s.atlas, s.use_overlay = name, atlas, use_overlay
		s.v, s.w, s.faces, s.islands = [], [], [], []
		s.seams = {}
	def vert(s, p, wts):
		if s.use_overlay: wts = overlay(p, wts)
		s.v.append(Vector(p)); s.w.append(finalize_w(wts)); return len(s.v) - 1
	def island(s, w, h):
		s.islands.append(dict(w=int(w), h=int(h), x=0, y=0)); return len(s.islands) - 1
	def face(s, idx, uvs, isl, tag, centre_hint, seam_v=(), detail=None, flip_ok=True):
		pts = [s.v[i] for i in idx]
		n = (pts[1] - pts[0]).cross(pts[-1] - pts[0])
		if len(pts) == 4: n = (pts[2] - pts[0]).cross(pts[3] - pts[1])
		if n.length < 1e-12: return
		n.normalize()
		ctr = sum(pts, Vector()) / len(pts)
		if flip_ok and n.dot(ctr - centre_hint) < 0:
			idx = list(reversed(idx)); uvs = list(reversed(uvs)); n = -n
		s.faces.append(dict(idx=list(idx), uv=list(uvs), isl=isl, tag=tag, n=n, seam_v=list(seam_v), detail=detail))
	def compact(s):
		"""Drop vertices no face uses (e.g. the centres of the arm sockets)."""
		used = sorted({i for f in s.faces for i in f['idx']})
		remap = {o: k for k, o in enumerate(used)}
		s.v = [s.v[i] for i in used]; s.w = [s.w[i] for i in used]
		for f in s.faces: f['idx'] = [remap[i] for i in f['idx']]

def loft(part, sts, n, cap0=None, cap1=None, tag='skin', seam_ids=(), detail=None):
	"""Bridge consecutive rings; optional fan caps (cap = Vector offset of the cap centre).
	A Ring entry reuses existing vertices (shared with the rest of the part), a Station makes new ones."""
	rings, idx, centres = [], [], []
	for st in sts:
		if isinstance(st, Ring):
			assert len(st.ids) == n
			ids = st.ids; pts = [part.v[i] for i in ids]
			centres.append(sum(pts, Vector()) / n)
		else:
			pts = st.ring(n)
			ids = [part.vert(p, st.weights(p)) for p in pts]
			centres.append(st.c)
			if st.name:
				part.seams.setdefault(st.name, []).extend([(part.v[i].copy(), part.w[i]) for i in ids])
		rings.append(pts); idx.append(ids)
	# strip UV: u around ring (centred), v along averaged vertex distance; snapped to pixels
	per, cums = [], []
	for pts in rings:
		c = [0.0]
		for k in range(n): c.append(c[-1] + (pts[(k + 1) % n] - pts[k]).length)
		per.append(c[-1]); cums.append(c)
	W = max(per) * D
	vs = [0.0]
	for i in range(1, len(rings)):
		vs.append(vs[-1] + sum((rings[i][k] - rings[i - 1][k]).length for k in range(n)) / n * D)
	U = [[round(W / 2 + (cums[i][k] - per[i] / 2) * D) for k in range(n + 1)] for i in range(len(rings))]
	V = [round(v) for v in vs]
	isl = part.island(math.ceil(W) + 1, V[-1] + 1)
	seam_rows = {i: V[i] for i in seam_ids}
	for i in range(len(rings) - 1):
		hint = (centres[i] + centres[i + 1]) / 2
		sv = [seam_rows[j] for j in (i, i + 1) if j in seam_rows]
		for k in range(n):
			k1 = (k + 1) % n
			part.face([idx[i][k], idx[i][k1], idx[i + 1][k1], idx[i + 1][k]],
				[(U[i][k], V[i]), (U[i][k + 1], V[i]), (U[i + 1][k + 1], V[i + 1]), (U[i + 1][k], V[i + 1])],
				isl, tag, hint, sv, detail)
	for cap, ri in ((cap0, 0), (cap1, len(rings) - 1)):
		if cap is None: continue
		st = sts[ri]
		assert not isinstance(st, Ring)
		cpos = st.c + cap
		ci = part.vert(cpos, st.weights(cpos))
		loc = [((p - st.c).dot(st.side) * D, (p - st.c).dot(st.front) * D) for p in rings[ri]]
		mnu = min(u for u, _ in loc); mnv = min(v for _, v in loc)
		loc = [(round(u - mnu), round(v - mnv)) for u, v in loc]
		cu = round(-mnu); cv = round(-mnv)
		isl2 = part.island(max(u for u, _ in loc) + 1, max(v for _, v in loc) + 1)
		hint = st.c - cap * 4
		for k in range(n):
			k1 = (k + 1) % n
			part.face([ci, idx[ri][k], idx[ri][k1]], [(cu, cv), loc[k], loc[k1]], isl2, tag, hint, (), detail)
	return idx

def card(part, path, lat, width, wts_fn, tag='card'):
	"""A strip of quads along a polyline (hair card). lat: lateral direction."""
	lat = Vector(lat).normalized()
	ids = []
	for p in path:
		p = Vector(p)
		ids.append((part.vert(p - lat * width / 2, wts_fn(p)), part.vert(p + lat * width / 2, wts_fn(p))))
	Wp = max(2, round(width * D))
	vs = [0.0]
	for i in range(1, len(path)): vs.append(vs[-1] + (Vector(path[i]) - Vector(path[i - 1])).length * D)
	V = [round(vs[-1] - v) for v in vs]			# v = 0 at the bottom (tips)
	isl = part.island(Wp + 1, V[0] + 1)
	for i in range(len(path) - 1):
		a, b = ids[i], ids[i + 1]
		part.face([a[0], a[1], b[1], b[0]], [(0, V[i]), (Wp, V[i]), (Wp, V[i + 1]), (0, V[i + 1])], isl, tag, Vector(path[i]) + Vector((0, 0, 0)), (), None, flip_ok=False)

# ------------------------------------------------------------ shared seam stations
# Rings shared by two parts: built from the same Station, so positions and weights are identical on both sides.
# the neck was widened by hand on 2026-12-11 (x1.100185 of 0.15 x 0.14): these are the exact sizes of C2_Torso's top ring
NECK_SEAM = Station((0, 0.0, 3.33), UP, 0.1650277, 0.1540259, {'UpperTorso': 0.4, 'Neck': 0.6}, name='neck')
HIP_SEAM = Station((0, 0.0, 2.05), UP, 0.40, 0.25, {'Hips': 0.7, 'LowerTorso': 0.3}, name='hip')

def along(bone, t):
	h, tl = BONES[bone]; return h + (tl - h) * t
def bdir(bone):
	h, tl = BONES[bone]; return (tl - h).normalized()

WRIST, ANKLE = {}, {}
for sfx in ('.L', '.R'):
	WRIST[sfx] = Station(BONES['LowerArm' + sfx][1], bdir('LowerArm' + sfx), 0.095, 0.105, {'LowerArm' + sfx: 0.6, 'Hand' + sfx: 0.4}, name='wrist' + sfx)
	ANKLE[sfx] = Station(along('LowerLeg' + sfx, 0.90), bdir('LowerLeg' + sfx), 0.095, 0.10, {'LowerLeg' + sfx: 0.8, 'Foot' + sfx: 0.2}, name='ankle' + sfx)

# ------------------------------------------------------------ head (+ neck)
# 12 sides: the neck seam is shared with the 12-sided torso. Big (about 1/5.6 of the body) but shaped like a real head:
# the skull reaches back past the neck, the jaw line slopes up from the chin to the jaw angle under the ear, and the
# front column (k6) carries the chin, a small nose and the brow. Each row lists the half ring k0 (back) .. k6 (front)
# as (x, y, z); k7..k11 mirror k5..k1. Rows run bottom to top. The face texture (C2_Face) relies on these heights:
# mouth between the 3.59 and 3.70 rows, eyes between 3.70 and 3.86, brows between 3.86 and 3.98.
HEAD_ROWS = [
	# neck, just above the seam
	[(0, 0.143, 3.42), (0.074, 0.124, 3.42), (0.128, 0.072, 3.42), (0.148, 0.005, 3.42), (0.128, -0.064, 3.42), (0.074, -0.115, 3.42), (0, -0.133, 3.40)],
	# jaw underside: nape at the back, jaw angle under the ear, chin at the front
	[(0, 0.155, 3.50), (0.085, 0.140, 3.50), (0.155, 0.085, 3.52), (0.225, 0.000, 3.54), (0.200, -0.160, 3.495), (0.120, -0.245, 3.46), (0, -0.265, 3.45)],
	# mouth / base of the skull
	[(0, 0.265, 3.60), (0.150, 0.235, 3.60), (0.255, 0.130, 3.61), (0.270, -0.005, 3.62), (0.245, -0.175, 3.60), (0.135, -0.285, 3.59), (0, -0.300, 3.59)],
	# cheekbones, nose tip
	[(0, 0.315, 3.72), (0.175, 0.280, 3.72), (0.290, 0.150, 3.71), (0.300, -0.010, 3.71), (0.280, -0.190, 3.70), (0.155, -0.305, 3.70), (0, -0.345, 3.70)],
	# brow ridge, widest part of the skull
	[(0, 0.335, 3.86), (0.185, 0.295, 3.86), (0.305, 0.160, 3.86), (0.315, -0.010, 3.86), (0.290, -0.185, 3.86), (0.160, -0.310, 3.86), (0, -0.315, 3.86)],
	# forehead, temples
	[(0, 0.325, 3.99), (0.180, 0.285, 3.99), (0.295, 0.155, 3.98), (0.305, -0.010, 3.98), (0.280, -0.175, 3.98), (0.155, -0.290, 3.98), (0, -0.305, 3.98)],
	# upper skull
	[(0, 0.285, 4.10), (0.160, 0.250, 4.10), (0.265, 0.135, 4.09), (0.275, -0.010, 4.09), (0.250, -0.155, 4.09), (0.135, -0.250, 4.09), (0, -0.265, 4.09)],
	# crown
	[(0, 0.200, 4.165), (0.115, 0.175, 4.165), (0.190, 0.100, 4.16), (0.200, 0.000, 4.16), (0.180, -0.105, 4.16), (0.105, -0.175, 4.16), (0, -0.190, 4.16)]]
HEAD_CAP = Vector((0, 0.005, 4.20))		# top of the head

def head_row_station(row):
	half = [Vector(p) for p in row]
	full = half + [Vector((-p.x, p.y, p.z)) for p in reversed(half[1:-1])]		# k7..k11 mirror k5..k1
	c = sum(full, Vector()) / len(full)
	return Station(c, UP, 0.3, 0.3, {'Neck': 1.0}, adj=lambda k, t, p, full=full: full[k].copy())

head = Part('C2_Head', 'body', use_overlay=False)		# only Neck (and the seam's UpperTorso): no shoulder weights
sts = [NECK_SEAM] + [head_row_station(r) for r in HEAD_ROWS]
loft(head, sts, 12, cap1=HEAD_CAP - sts[-1].c, tag='head', seam_ids=(0,))

# The head surface, for the parts that sit on it (hair, ears check). Built from the head as it ends up in the file.
from mathutils.bvhtree import BVHTree
def head_surface():
	if rebuilt('C2_Head'): return BVHTree.FromPolygons([tuple(v) for v in head.v], [f['idx'] for f in head.faces])
	me = KEPT['C2_Head']
	return BVHTree.FromPolygons([tuple(v.co) for v in me.vertices], [tuple(p.vertices) for p in me.polygons])
HEAD_BVH = head_surface()

def head_hit(th, z):
	"""Where the horizontal ray from the head axis at height z, at ring angle th (k0 = back, front = -Y), leaves the
	head: (point, outward normal). Above the head (no hit) the ray is cast down onto the crown instead."""
	d = Vector((math.cos(th), -math.sin(th), 0.0))
	hit = HEAD_BVH.ray_cast(Vector((0, 0.0, z)), d)
	if hit[0] is None: hit = HEAD_BVH.ray_cast(Vector((d.x * 0.1, d.y * 0.1, 4.5)), Vector((0, 0, -1)))
	n = hit[1].normalized()
	if n.dot(hit[0] - Vector((0, 0.0, z))) < 0: n = -n
	return hit[0], n

# ------------------------------------------------------------ torso (+ arms welded into shoulder sockets)
# 12-sided rings: k0 = back (+Y), k3 = +X side (.L), k6 = front (-Y), k9 = -X side (.R).
# Each arm is a straight tube that runs on into the body: its socket is the arm tube cut by one slanted plane, from
# the armpit corner on the chest side (where the inner arm line meets the chest) up to the outer shoulder edge (where
# the outer arm line meets the shoulder top). The socket vertices replace columns k2-k4 of three torso rings, so the
# armpit is a single clean corner, the front and back of the arm run straight into the chest and back, and the
# shoulder top runs on into the outer arm line. Below the armpit the chest stays narrower than the arms (no clipping).
torso = Part('C2_Torso', 'body')
tw = lambda a, b=None, t=0.5: {a: 1.0} if b is None else {a: 1 - t, b: t}
TORSO = [	# z, half width, half depth, y offset, weights
	(2.05, 0.40, 0.25, 0.0, None),							# hip seam (shared with C2_Legs)
	(2.25, 0.36, 0.245, 0.0, tw('Hips', 'LowerTorso', 0.7)),
	(2.50, 0.31, 0.24, 0.0, {'LowerTorso': 1.0}),							# waist (narrowed by hand on 2026-12-11)
	(2.70, 0.31, 0.26, -0.01, tw('LowerTorso', 'UpperTorso', 0.5)),
	(2.97, 0.30, 0.26, -0.02, tw('LowerTorso', 'UpperTorso', 0.8)),		# socket bottom row (armpit corner)
	(3.07, 0.36, 0.26, -0.02, {'UpperTorso': 1.0}),						# socket middle row
	(3.14, 0.37, 0.26, -0.02, {'UpperTorso': 1.0}),						# socket top row (columns k2-k4 move onto the socket)
	(3.24, 0.45, 0.25, -0.01, {'UpperTorso': 1.0}),						# shoulder top
	(3.29, 0.26, 0.185, 0.0, tw('UpperTorso', 'Neck', 0.2)),
	(3.33, 0.1650277, 0.1540259, 0.0, None)]				# neck seam (shared with C2_Head)
SOCKET_ROWS = (4, 5, 6)
SOCKET_COLS = {'.L': (2, 3, 4), '.R': (8, 9, 10)}
sts = [HIP_SEAM] + [Station((0, yo, z), UP, w_, d_, wt) for z, w_, d_, yo, wt in TORSO[1:-1]] + [NECK_SEAM]
# On the socket rows the chest's diagonal columns (k1, k5, k7, k11) move out towards the arm, so the fold between the
# chest and the front/back of the arm stays a narrow strip and the chest faces beside it keep facing forward/back.
SOCKET_DIAG_X = (0.22, 0.26, 0.28)
for row, dx in zip((4, 5, 6), SOCKET_DIAG_X):
	def diag_adj(k, t, p, dx=dx):
		if k in (1, 5, 7, 11): p = Vector((math.copysign(dx, p.x), p.y, p.z))
		return p
	sts[row].adj = diag_adj

def torso_section(z):
	"""Half width, half depth and y offset of the torso rings at height z (linear between rings)."""
	for a, b in zip(TORSO, TORSO[1:]):
		if a[0] <= z <= b[0]:
			t = (z - a[0]) / (b[0] - a[0])
			return tuple(a[i] + (b[i] - a[i]) * t for i in (1, 2, 3))
	return None

def torso_detail(p, v):
	f = -p.y
	if f > 0.15 and abs(p.x) < 0.035 and abs(p.z - 2.43) < 0.03: return v * 0.62			# navel
	if f > 0.12 and 0.06 < abs(p.x) < 0.22 and abs(p.z - (3.19 - abs(p.x) * 0.12)) < 0.017: return v * 0.9	# collarbones
	return v
rows = loft(torso, sts, 12, tag='torso', seam_ids=(0, len(sts) - 1), detail=torso_detail)

# socket weights, from the armpit corner (mostly chest) to the outer shoulder edge (mostly Shoulder and UpperArm);
# no shape-bone overlay
def socket_w(row, sfx):
	return ({'UpperTorso': 0.55, 'LowerTorso': 0.1, 'Shoulder' + sfx: 0.15, 'UpperArm' + sfx: 0.2},
		{'UpperTorso': 0.35, 'Shoulder' + sfx: 0.4, 'UpperArm' + sfx: 0.25},
		{'Shoulder' + sfx: 0.5, 'UpperArm' + sfx: 0.35, 'UpperTorso': 0.15})[row]

def torso_metric(p):
	"""< 1 inside the torso, > 1 outside (rings treated as ellipses)."""
	sec = torso_section(p.z)
	return 9.0 if sec is None else (p.x / sec[0]) ** 2 + ((p.y - sec[2]) / sec[1]) ** 2

SHOULDER_EDGE_Z = 3.12		# height where the outer arm line meets the shoulder top

def onto_torso(p, axis, reach=0.4):
	"""Slide p back along -axis until it reaches the torso surface (or stop at its closest approach)."""
	steps = [k * 0.005 for k in range(int(reach / 0.005) + 1)]
	hit = next((s for s in steps if torso_metric(p - axis * s) < 1.0), None)
	if hit is None:
		print('[C2] WARNING: an arm line misses the torso; using its closest approach')
		return p - axis * min(steps, key=lambda s: torso_metric(p - axis * s))
	lo, hi = max(0.0, hit - 0.005), hit
	for _ in range(20):
		mid = (lo + hi) / 2
		if torso_metric(p - axis * mid) < 1.0: hi = mid
		else: lo = mid
	return p - axis * lo

UPPER = {}
SOCKET = {}
for sfx, (ka, kb, kc) in SOCKET_COLS.items():
	ua = 'UpperArm' + sfx
	a_ua = bdir(ua)
	UPPER[sfx] = upper = Station(along(ua, 0.5), a_ua, 0.145, 0.175, {ua: 1.0})		# deeper front to back: fills the chest depth
	r0, r1, r2 = (rows[i] for i in SOCKET_ROWS)
	centre = r1[kb]
	torso.faces = [f for f in torso.faces if centre not in f['idx']]			# open the socket (4 quads)
	slots = [r0[ka], r0[kb], r0[kc], r1[kc], r2[kc], r2[kb], r2[ka], r1[ka]]
	for row, ids in ((0, (r0[ka], r0[kb], r0[kc])), (1, (r1[ka], r1[kc])), (2, (r2[ka], r2[kb], r2[kc]))):
		for i in ids: torso.w[i] = finalize_w(socket_w(row, sfx))
	# Socket = the arm tube extended up its own axis and cut by a plane through the armpit corner (the inner arm line
	# meeting the chest) and the outer shoulder edge (the outer arm line at SHOULDER_EDGE_Z): each socket vertex is
	# the matching arm-ring vertex slid back along the arm, so the arm continues straight into the body (no ledge).
	ring = upper.ring(8)
	inner = min(ring, key=lambda p: abs(p.x)); outer = max(ring, key=lambda p: abs(p.x))
	s_in = (inner - onto_torso(inner, a_ua)).length
	s_out = (SHOULDER_EDGE_Z - outer.z) / -a_ua.z
	io = outer - inner
	hits = [p - a_ua * (s_in + (s_out - s_in) * clamp((p - inner).dot(io) / io.length_squared)) for p in ring]
	ordered = align_loop(torso, slots, upper, 8).ids				# slot facing the same way as ring vertex k
	for i, h in zip(ordered, hits): torso.v[i] = h
	SOCKET[sfx] = Ring(ordered)

ARM_IDS = []
torso.use_overlay = False
for sfx, sgn in (('.L', 1), ('.R', -1)):
	ua, la = 'UpperArm' + sfx, 'LowerArm' + sfx
	a_ua = bdir(ua); a_la = bdir(la)
	upper = UPPER[sfx]
	sts = [SOCKET[sfx], upper,
		Station(along(ua, 1.0), (a_ua + a_la).normalized(), 0.125, 0.13, {ua: 0.5, la: 0.5}),
		Station(along(la, 0.3), a_la, 0.13, 0.125, {la: 1.0}),
		WRIST[sfx]]
	ids = loft(torso, sts, 8, tag='arm', seam_ids=(len(sts) - 1,))
	ARM_IDS += [i for ring in ids[1:] for i in ring]
torso.use_overlay = True
CLIP_ARMS = [torso.v[i].copy() for i in ARM_IDS] + [sum((torso.v[i] for i in f['idx']), Vector()) / len(f['idx'])
	for f in torso.faces if f['tag'] == 'arm' and all(i in set(ARM_IDS) for i in f['idx'])]
torso.compact()

# ------------------------------------------------------------ hands (part of the torso, welded to the wrists)
if rebuilt('C2_Torso'):
	hands = torso
	for sfx in ('.L', '.R'):
		# the palm starts on the forearm's last ring, so hand and arm share the wrist vertices
		wrist_pts = WRIST[sfx].ring(8)
		wrist_ids = [min(range(len(torso.v)), key=lambda j: (torso.v[j] - p).length) for p in wrist_pts]
		assert all((torso.v[j] - p).length < 1e-6 for j, p in zip(wrist_ids, wrist_pts)), "wrist ring not found on the torso"
		hh, ht = BONES['Hand' + sfx]
		hax = (ht - hh).normalized()
		hf = (FRONT - hax * hax.dot(FRONT)).normalized()
		fdir = (BONES['FingerTips' + sfx][1] - ht).normalized()
		H, F, FT, I, IT = 'Hand' + sfx, 'Fingers' + sfx, 'FingerTips' + sfx, 'Index' + sfx, 'IndexTip' + sfx
		loft(hands, [Ring(wrist_ids),
			Station(hh + hax * 0.07, hax, 0.082, 0.14, {H: 1.0}),
			Station(ht, hax, 0.074, 0.155, {H: 1.0})], 8, cap1=hax * 0.0001, tag='palm', seam_ids=(0,))
		# index finger (thumb side)
		ib = ht + hf * 0.095
		loft(hands, [Station(ib - fdir * 0.04, fdir, 0.055, 0.045, {H: 0.6, I: 0.4}, front_ref=hf),
			Station(ib, fdir, 0.055, 0.045, {I: 1.0}, front_ref=hf),
			Station(ib + fdir * 0.10, fdir, 0.05, 0.042, {I: 0.5, IT: 0.5}, front_ref=hf),
			Station(ib + fdir * 0.19, fdir, 0.042, 0.036, {IT: 1.0}, front_ref=hf)], 6, cap1=fdir * 0.025, tag='index')
		# three-finger mitten
		mb = ht - hf * 0.045
		mfront = hf
		def mitten_detail(p, v, mb=mb, fdir=fdir, mfront=mfront):
			a = (p - mb).dot(fdir)
			lat = (p - mb).dot(mfront)
			if a > 0.035 and (abs(lat - 0.033) < 0.009 or abs(lat + 0.033) < 0.009): return v * 0.8
			return v
		loft(hands, [Station(mb - fdir * 0.04, fdir, 0.062, 0.10, {H: 0.6, F: 0.4}, front_ref=hf),
			Station(mb, fdir, 0.062, 0.10, {F: 1.0}, front_ref=hf),
			Station(mb + fdir * 0.10, fdir, 0.058, 0.095, {F: 0.5, FT: 0.5}, front_ref=hf),
			Station(mb + fdir * 0.20, fdir, 0.05, 0.085, {FT: 1.0}, front_ref=hf)], 8, cap1=fdir * 0.03, tag='mitten', detail=mitten_detail)
		# thumb
		jh, jt = BONES['HandJoint' + sfx]
		th, tt = BONES['Thumb' + sfx]
		tdir = (tt - th).normalized()
		J, T = 'HandJoint' + sfx, 'Thumb' + sfx
		loft(hands, [Station((jh + jt) / 2, tdir, 0.05, 0.052, {J: 1.0}),
			Station(th, tdir, 0.048, 0.05, {J: 0.4, T: 0.6}),
			Station(th + tdir * 0.11, tdir, 0.044, 0.045, {T: 1.0}),
			Station(th + tdir * 0.19, tdir, 0.036, 0.038, {T: 1.0})], 6, cap1=tdir * 0.025, tag='thumb')

# ------------------------------------------------------------ legs (pelvis welded to both thighs)
# The pelvis bottom ring (12 sides) is split in two halves; each half plus one crotch vertex is the first ring of a
# thigh (8 sides), so the legs share the pelvis vertices and are never wider than the hips.
legs = Part('C2_Legs', 'body')
def pelvis_bottom_w(p):
	if abs(p.x) < 0.03: return {'Hips': 0.7, 'UpperLeg.L': 0.15, 'UpperLeg.R': 0.15}
	return {'Hips': 0.5, 'UpperLeg' + ('.L' if p.x > 0 else '.R'): 0.5}
prow = loft(legs, [HIP_SEAM,
	Station((0, 0, 1.94), UP, 0.41, 0.255, {'Hips': 1.0}),
	Station((0, 0, 1.85), UP, 0.40, 0.235, pelvis_bottom_w)], 12, tag='pelvis', seam_ids=(0,))
bot = prow[2]
crotch = legs.vert(Vector((0, -0.01, 1.79)), {'Hips': 0.6, 'UpperLeg.L': 0.2, 'UpperLeg.R': 0.2})
LEG_LOOP = {'.L': bot[0:7] + [crotch], '.R': bot[6:12] + [bot[0], crotch]}
for sfx in ('.L', '.R'):
	ul, ll = 'UpperLeg' + sfx, 'LowerLeg' + sfx
	a_ul, a_ll = bdir(ul), bdir(ll)
	t1 = Station(along(ul, 0.35), a_ul, 0.15, 0.18, {'Hips': 0.15, ul: 0.85})
	loft(legs, [align_loop(legs, LEG_LOOP[sfx], t1, 8), t1,
		Station(along(ul, 0.62), a_ul, 0.15, 0.17, {ul: 1.0}),
		Station(along(ul, 1.0), (a_ul + a_ll).normalized(), 0.13, 0.14, {ul: 0.5, ll: 0.5}),
		Station(along(ll, 0.22) + Vector((0, 0.015, 0)), a_ll, 0.14, 0.15, {ll: 1.0}),
		ANKLE[sfx]], 8, tag='leg', seam_ids=(5,))

# ------------------------------------------------------------ feet
# Bare feet: one continuous tube per foot, starting on the ankle seam (the same 8 vertices as the bottom of C2_Legs) and
# bending forward from the shin to the toes, so nothing overlaps or pokes through the leg when the foot bends.
# Each ring is tilted a little more than the one above it: its back vertex (k0) runs down the heel and along the sole,
# its front vertex (k4) down the front of the ankle and along the top of the foot. Heights match the earlier foot block
# (heel back at y ~0.165, instep top ~0.19-0.21, ball ~0.16) so it still reads as a foot rather than a flat board.
# From the heel to the toes the three bottom vertices of each ring lie on the ground, so the sole is flat.
# Weights go from the seam's LowerLeg 0.8 / Foot 0.2 to Foot only near the ground: the higher a vertex sits on the
# heel or instep, the more it follows the shin, so the ankle stretches instead of folding when the foot bends.
feet = Part('C2_Feet', 'body')
TOE = Vector((0, -1, 0))
def tilt(deg):
	"""Axis and front for a ring tilted deg degrees from pointing down (0) to pointing at the toes (90)."""
	a = math.radians(deg)
	return Vector((0, -math.sin(a), -math.cos(a))), Vector((0, -math.cos(a), math.sin(a)))
def sole(k, t, p):
	"""Flat sole: the three bottom vertices of a ring (k7, k0, k1) sit on the ground."""
	return Vector((p.x, p.y, 0.0)) if k in (7, 0, 1) else p
for sfx in ('.L', '.R'):
	ll, ft = 'LowerLeg' + sfx, 'Foot' + sfx
	x = BONES[ft][0].x
	def foot_w(p, ll=ll, ft=ft):
		s = 0.6 * clamp((p.z - 0.06) / 0.18)
		return {ll: s, ft: 1.0 - s}
	def foot_detail(p, v, x=x):
		if p.y < -0.30 and p.z > 0.045 and (abs(p.x - x - 0.035) < 0.009 or abs(p.x - x + 0.035) < 0.009): return v * 0.82	# toe lines
		return v
	ax1, fr1 = tilt(20)
	ax2, fr2 = tilt(50)
	loft(feet, [ANKLE[sfx],
		Station((x, 0.05, 0.17), ax1, 0.10, 0.105, foot_w, front_ref=fr1),							# ankle bones
		Station((x, 0.0525, 0.095), ax2, 0.10, 0.147, foot_w, front_ref=fr2, adj=sole),						# heel (back) / instep (front)
		Station((x, -0.13, 0.095), TOE, 0.105, 0.095, foot_w, front_ref=UP, adj=sole),						# arch
		Station((x, -0.24, 0.08), TOE, 0.115, 0.08, {ft: 1.0}, front_ref=UP, adj=sole),						# ball
		Station((x, -0.36, 0.063), TOE, 0.11, 0.063, {ft: 1.0}, front_ref=UP, adj=sole)], 8,					# toes
		cap1=Vector((0, -0.04, -0.006)), tag='foot', seam_ids=(0,), detail=foot_detail)

# ------------------------------------------------------------ ears (race addon)
ears = Part('C2_Ears_Human', 'body', use_overlay=False)
for sgn in (1, -1):
	ax = Vector((sgn, 0, 0))
	loft(ears, [Station((0.28 * sgn, 0.02, 3.79), ax, 0.085, 0.045, {'Neck': 1.0}),
		Station((0.38 * sgn, 0.035, 3.80), ax, 0.075, 0.035, {'Neck': 1.0})], 6, cap1=ax * 0.012, tag='ear')

# ------------------------------------------------------------ race addons: elven ears, orcish ears, dragonling horns
# Built like the human ears: a root ring sunk into the side of the head, an outer plate at x = 0.356 (where the human
# ear's plate is) and a small bump in its middle. Only the outline differs. Outlines are (y, z, out): out pushes that
# point further from the head, so tips lean outwards. Every addon follows the head only (Neck).
EAR_PLATE_X = 0.356
EAR_ROOT = [(0.035, 3.73), (0.0, 3.765), (0.0, 3.83), (0.025, 3.86), (0.06, 3.865), (0.072, 3.83), (0.07, 3.76)]
def head_side_x(sgn, y, z):
	hit = HEAD_BVH.ray_cast(Vector((0.8 * sgn, y, z)), Vector((-sgn, 0, 0)))
	return hit[0].x if hit[0] is not None else 0.29 * sgn
def ear_addon(part, outline, tag):
	n = len(outline)
	for sgn in (1, -1):
		root = [Vector((head_side_x(sgn, y, z) - 0.015 * sgn, y, z)) for y, z in EAR_ROOT]
		outer = [Vector(((EAR_PLATE_X + out) * sgn, y, z)) for y, z, out in outline]
		ax = Vector((sgn, 0, 0))
		def st(pts):
			c = sum(pts, Vector()) / len(pts)
			return Station(c, ax, 0.05, 0.05, {'Neck': 1.0}, adj=lambda k, t, p, pts=pts: pts[k].copy())
		loft(part, [st(root), st(outer)], n, cap1=ax * 0.012, tag=tag)

# Elven: the human lobe and front edge, with the top drawn up and back into a long point that leans outwards
ears_elven = Part('C2_Ears_Elven', 'body', use_overlay=False)
if rebuilt('C2_Ears_Elven'):
	ear_addon(ears_elven, [(0.035, 3.715, 0.0), (-0.002, 3.755, 0.0), (0.0, 3.85, 0.01), (0.045, 3.93, 0.03),
		(0.125, 4.01, 0.06), (0.085, 3.865, 0.015), (0.07, 3.75, 0.0)], 'ear')

# Orcish: broader and lower, a point aimed back and out, and a notch bitten out of the back edge
ears_orcish = Part('C2_Ears_Orcish', 'body', use_overlay=False)
if rebuilt('C2_Ears_Orcish'):
	ear_addon(ears_orcish, [(0.03, 3.705, 0.0), (-0.01, 3.75, 0.0), (-0.005, 3.86, 0.005), (0.05, 3.905, 0.02),
		(0.165, 3.89, 0.075), (0.10, 3.825, 0.03), (0.085, 3.745, 0.01)], 'ear')

# Dragonling horns: a tapering six-sided horn on each side of the top of the forehead, rising and curving back over
# the skull. The base ring is sunk into the head; the tip ends in a point.
horns = Part('C2_Horns_Dragonling', 'body', use_overlay=False)
HORN_PATH = [((0.0, 0.0, 0.0), 0.062, 0.055), ((0.012, 0.0, 0.07), 0.056, 0.05), ((0.03, 0.035, 0.16), 0.044, 0.04),
	((0.045, 0.105, 0.24), 0.03, 0.028), ((0.055, 0.19, 0.29), 0.016, 0.015)]	# (offset from the base, half width, half depth)
if rebuilt('C2_Horns_Dragonling'):
	for sgn in (1, -1):
		bx, by = 0.13 * sgn, -0.12
		top = HEAD_BVH.ray_cast(Vector((bx, by, 5.0)), Vector((0, 0, -1)))[0]
		base = Vector((bx, by, top.z - 0.035))
		pts = [base + Vector((o[0] * sgn, o[1], o[2])) for o, _, _ in HORN_PATH]
		sts = []
		for i, (p, (_, w, d)) in enumerate(zip(pts, HORN_PATH)):
			a = (pts[min(i + 1, len(pts) - 1)] - pts[max(i - 1, 0)]).normalized()
			sts.append(Station(p, a, w, d, {'Neck': 1.0}))
		tip_dir = (pts[-1] - pts[-2]).normalized()
		loft(horns, sts, 6, cap1=tip_dir * 0.05, tag='horn')

# ------------------------------------------------------------ face decal (copy of the head front faces)
face = Part('C2_Face', 'face', use_overlay=False)
sel = [f for f in head.faces if len(f['idx']) == 4 and -f['n'].y > 0.6 and min(head.v[i].z for i in f['idx']) >= 3.59 - 1e-6 and max(head.v[i].z for i in f['idx']) <= 3.99 + 1e-6]
vmap = {}
vnorm = {}
for f in sel:
	for i in f['idx']: vnorm[i] = vnorm.get(i, Vector()) + f['n']
for f in sel:
	nid = []
	for i in f['idx']:
		if i not in vmap:
			vmap[i] = face.vert(head.v[i] + vnorm[i].normalized() * 0.006, {'Neck': 1.0})
		nid.append(vmap[i])
	face.faces.append(dict(idx=nid, uv=None, isl=None, tag='face', n=f['n'], seam_v=[], detail=None))
FACE_Z0 = 3.50

# ------------------------------------------------------------ hair
def hair_shell(part, contour, inflate, z_top=4.17, cap_z=4.255, min_profile_z=None):
	"""A shell over the head: rings from the hairline (contour) up to the crown, each pushed out from the head surface
	along its normal by inflate[ring]. Below min_profile_z the hair hangs straight down (long hair)."""
	n = 10
	fracs = [0.0, 0.4, 0.75, 0.93, 1.0]
	sts = []
	for j, t in enumerate(fracs):
		def adj(k, th, p, t=t, j=j):
			zc = contour(k, th)
			z = zc + (z_top - zc) * t
			zp = max(z, min_profile_z) if min_profile_z else z
			hp, hn = head_hit(th, zp)
			q = hp + hn * inflate[j]
			q.z += z - zp
			return q
		sts.append(Station((0, 0, 3.9 + 0.1 * j), UP, 0.3, 0.3, {'Neck': 1.0}, adj=adj))
	loft(part, sts, n, cap1=None, tag='hair', seam_ids=(0,))
	# crown cap (the ring of the last station, closed at cap_z)
	last = part.v[-n:]
	ctr = sum(last, Vector()) / n
	ci = part.vert(Vector((ctr.x, ctr.y, cap_z)), {'Neck': 1.0})
	base = len(part.v) - 1 - n
	loc = [((p - ctr).x * D, (-(p - ctr).y) * D) for p in last]
	mnu = min(u for u, _ in loc); mnv = min(v for _, v in loc)
	loc = [(round(u - mnu), round(v - mnv)) for u, v in loc]
	isl = part.island(max(u for u, _ in loc) + 1, max(v for _, v in loc) + 1)
	for k in range(n):
		k1 = (k + 1) % n
		part.face([ci, base + k, base + k1], [(round(-mnu), round(-mnv)), loc[k], loc[k1]], isl, 'hair', ctr - Vector((0, 0, 0.3)))

def short_contour(k, th):
	f, c = math.sin(th), math.cos(th)
	if f > 0.55: return 3.95 if c < -0.2 else 4.01		# fringe, swept down on the right (-X) side
	if f > -0.3: return 3.76								# over the top of the ears
	return 3.63											# nape, just under the base of the skull

def long_contour(k, th):
	f, c = math.sin(th), math.cos(th)
	if f > 0.95: return 4.02
	if f > 0.55: return 3.97
	if f > 0.0: return 3.55
	if f > -0.5: return 3.48
	return 3.42

hair_s = Part('C2_Hair_Short_SidePart', 'hair', use_overlay=False)
hair_shell(hair_s, short_contour, (0.025, 0.04, 0.045, 0.04, 0.035))
hair_l = Part('C2_Hair_Long_Straight', 'hair', use_overlay=False)
hair_shell(hair_l, long_contour, (0.045, 0.05, 0.05, 0.045, 0.035), min_profile_z=3.64)
def card_w(p):
	t = clamp((3.45 - p.z) / 0.3)
	return {'Neck': 1 - t, 'UpperTorso': t} if t > 0 else {'Neck': 1.0}
# back cards start on the shell over the back of the head and fall behind the shoulders
for k in range(4):
	x = -0.21 + 0.14 * k
	y0 = HEAD_BVH.ray_cast(Vector((x, 0.0, 3.80)), Vector((0, 1, 0)))[0].y + 0.035
	card(hair_l, [(x, y0, 3.80), (x * 1.05, y0 - 0.01, 3.50), (x * 1.1, max(0.32, y0 - 0.04), 3.15), (x * 1.12, max(0.31, y0 - 0.05), 2.92)], (1, 0, 0), 0.15, card_w)
# side cards start under the shell beside the jaw and fall forward over the shoulders
for sgn in (1, -1):
	card(hair_l, [(0.27 * sgn, -0.02, 3.62), (0.28 * sgn, -0.12, 3.36), (0.28 * sgn, -0.27, 3.24), (0.28 * sgn, -0.33, 3.08), (0.28 * sgn, -0.35, 2.95)], (1, 0, 0), 0.12, card_w)

# ============================================================ texel helpers
def tri_texels(a, b, c, size):
	"""Texels whose centres lie inside the UV triangle (pixel units), with barycentric weights."""
	(ax, ay), (bx, by), (cx, cy) = a, b, c
	den = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy)
	if abs(den) < 1e-9: return
	for py in range(max(0, int(math.floor(min(ay, by, cy)))), min(size, int(math.ceil(max(ay, by, cy))))):
		for px in range(max(0, int(math.floor(min(ax, bx, cx)))), min(size, int(math.ceil(max(ax, bx, cx))))):
			sx, sy = px + 0.5, py + 0.5
			l1 = ((by - cy) * (sx - cx) + (cx - bx) * (sy - cy)) / den
			l2 = ((cy - ay) * (sx - cx) + (ax - cx) * (sy - cy)) / den
			l3 = 1 - l1 - l2
			if l1 < -1e-6 or l2 < -1e-6 or l3 < -1e-6: continue
			yield px, py, l1, l2, l3

def grow(m, iters=1):
	"""Binary dilation by one texel per iteration (4-neighbourhood, no wrap-around)."""
	for _ in range(iters):
		g = m.copy()
		g[1:] |= m[:-1]; g[:-1] |= m[1:]; g[:, 1:] |= m[:, :-1]; g[:, :-1] |= m[:, 1:]
		m = g
	return m

# ============================================================ UV packing
def pack(parts, size):
	"""Place every island at the lowest, then leftmost, free spot (1 texel gap)."""
	occ = np.zeros((size, size), dtype=bool)
	used = 0
	for part in parts:
		for isl in sorted(part.islands, key=lambda i: (-i['h'], -i['w'])):
			w_, h_ = isl['w'] + 1, isl['h'] + 1
			assert w_ <= size and h_ <= size, 'island too big'
			S = np.zeros((size + 1, size + 1), dtype=np.int32)
			S[1:, 1:] = occ.astype(np.int32).cumsum(0).cumsum(1)
			win = S[h_:, w_:] - S[:-h_, w_:] - S[h_:, :-w_] + S[:-h_, :-w_]
			free = np.argwhere(win == 0)
			assert len(free), '%s does not fit in its %d px texture' % (part.name, size)
			y, x = (int(c) for c in free[0])
			isl['x'], isl['y'] = x, y
			occ[y:y + h_, x:x + w_] = True
			used = max(used, y + h_)
	return used

# Every part gets its own TEX x TEX texture, so each one is packed alone
ROWS_USED = {}
for part in (torso, legs, head, feet, ears, ears_elven, ears_orcish, horns, hair_s, hair_l):
	if rebuilt(part.name): ROWS_USED[part.name] = pack([part], TEX)

def global_uv(part, f):
	isl = part.islands[f['isl']]
	return [((u + isl['x']), (v + isl['y'])) for u, v in f['uv']]

# ============================================================ hair cut-outs
# The hair textures are full green (primary colour); their alpha cuts the fringe tips and the strand cards.
# Only a rebuilt hair part gets a new texture, because its UVs may have moved.
def raster_alpha(part, size, alpha_fn):
	a = np.zeros((size, size), dtype=np.float32)
	for f in part.faces:
		uv = global_uv(part, f)
		isl = part.islands[f['isl']]
		for t in range(1, len(uv) - 1):
			for px, py, l1, l2, l3 in tri_texels(uv[0], uv[t], uv[t + 1], size):
				a[py, px] = alpha_fn(f, px, py + 0.5 - isl['y'])
	return a

def hair_alpha(f, px, lv):
	if f['tag'] == 'card':
		return 0.0 if lv < hsh(px, 7) % 4 else 1.0
	return 0.0 if (f['seam_v'] and lv < 1.0 and px % 2 == 1) else 1.0

os.makedirs(TEX_DIR, exist_ok=True)
for part in (hair_s, hair_l):
	if not rebuilt(part.name): continue
	alpha = raster_alpha(part, TEX, hair_alpha)
	img = np.zeros((TEX, TEX, 4), dtype=np.float32)
	img[..., 1] = 1.0; img[..., 3] = alpha
	im = bpy.data.images.new(part.name, width=TEX, height=TEX, alpha=True)
	im.colorspace_settings.name = 'Non-Color'
	im.pixels.foreach_set(img.reshape(-1))
	im.filepath_raw = os.path.join(TEX_DIR, part.name + '.png'); im.file_format = 'PNG'; im.save()
	bpy.data.images.remove(im)

# ============================================================ objects
def build_object(part, col, tex_size, uv_override=None):
	me = bpy.data.meshes.new(part.name)
	me.from_pydata([tuple(v) for v in part.v], [], [f['idx'] for f in part.faces])
	me.update()
	uvl = me.uv_layers.new(name='UVMap')
	for poly, f in zip(me.polygons, part.faces):
		uvs = uv_override(part, f) if uv_override else [(u / tex_size, v / tex_size) for u, v in global_uv(part, f)]
		for li, uv in zip(poly.loop_indices, uvs): uvl.data[li].uv = uv
	for p in me.polygons: p.use_smooth = False
	ob = bpy.data.objects.new(part.name, me)
	col.objects.link(ob)
	ob.parent = arm
	for bname in sorted({b for wd in part.w for b in wd}):
		ob.vertex_groups.new(name=bname)
	for i, wd in enumerate(part.w):
		for b, wt in wd.items(): ob.vertex_groups[b].add([i], wt, 'REPLACE')
	mod = ob.modifiers.new('Armature', 'ARMATURE'); mod.object = arm
	me['c2_hash'] = geo_hash(me)				# lets the next run detect hand edits to this mesh
	me['c2_uv_size'] = TEX						# UVs already laid out for its own TEX texture
	return ob

def face_uv(part, f):
	return [((16 + part.v[i].x * D) / FACE_TEX, ((part.v[i].z - FACE_Z0) * D) / FACE_TEX) for i in f['idx']]

def kept_object(name, col):
	me = KEPT[name]
	ob = bpy.data.objects.new(name, me); col.objects.link(ob); ob.parent = arm
	mod = ob.modifiers.new('Armature', 'ARMATURE'); mod.object = arm
	return ob

objs = {}
for part, col, size, uvf in ((head, COL_BODY, TEX, None), (torso, COL_BODY, TEX, None),
		(legs, COL_BODY, TEX, None),
		(feet, COL_BODY, TEX, None), (face, COL_BODY, FACE_TEX, face_uv),
		(ears, COL_ADDONS, TEX, None), (ears_elven, COL_ADDONS, TEX, None), (ears_orcish, COL_ADDONS, TEX, None),
		(horns, COL_ADDONS, TEX, None), (hair_s, COL_HAIR_SHORT, TEX, None),
		(hair_l, COL_HAIR_LONG, TEX, None)):
	name = part.name
	objs[name] = build_object(part, col, size, uvf) if rebuilt(name) else kept_object(name, col)
bpy.context.view_layer.layer_collection.children['Hair'].children['Hair_Long'].hide_viewport = True

# ============================================================ validation report
def obj_weights(ob):
	names = {g.index: g.name for g in ob.vertex_groups}
	return [{names[g.group]: g.weight for g in v.groups if g.weight > 0} for v in ob.data.vertices]

report = []
bone_names = set(arm.data.bones.keys())
ok = True
for name in ('C2_Head', 'C2_Face', 'C2_Torso', 'C2_Legs', 'C2_Feet', 'C2_Ears_Human', 'C2_Ears_Elven', 'C2_Ears_Orcish',
		'C2_Horns_Dragonling', hair_s.name, hair_l.name):
	ob = objs[name]
	ws = obj_weights(ob)
	bad_groups = [g.name for g in ob.vertex_groups if g.name not in bone_names]
	over4 = sum(1 for wd in ws if len(wd) > 4)
	badsum = sum(1 for wd in ws if wd and abs(sum(wd.values()) - 1) > 1e-3)
	unweighted = sum(1 for wd in ws if not wd)
	tris = sum(len(p.vertices) - 2 for p in ob.data.polygons)
	ok &= not bad_groups and not over4 and not badsum and not unweighted
	report.append('%-24s verts %4d  tris %4d  groups %2d  unknown %s  >4inf %d  badsum %d  unweighted %d' % (name, len(ws), tris, len(ob.vertex_groups), bad_groups, over4, badsum, unweighted))

def ring_key(ring):
	return sorted((round(v.x, 5), round(v.y, 5), round(v.z, 5), tuple(sorted((k, round(x, 4)) for k, x in w.items()))) for v, w in ring)

def seam_check(name, parts):
	sets = [ring_key(p.seams.get(name, [])) for p in parts]
	same = all(s == sets[0] for s in sets) and len(sets[0]) > 0
	return '%-10s %s (%d verts)' % (name, 'MATCH' if same else 'MISMATCH', len(sets[0]))

def seam_check_object(name, part, ob):
	"""Seam ring of a generated part against an object kept from the file (matched by position)."""
	ws = obj_weights(ob); co = [v.co.copy() for v in ob.data.vertices]
	found = []
	for p, _ in part.seams[name]:
		j = min(range(len(co)), key=lambda j: (co[j] - p).length)
		if (co[j] - p).length < 1e-4: found.append((co[j], ws[j]))
	same = len(found) == len(part.seams[name]) and ring_key(found) == ring_key(part.seams[name])
	return '%-10s %s (%d verts)' % (name, 'MATCH' if same else 'MISMATCH', len(part.seams[name]))

# A seam is checked when at least one side is rebuilt: a rebuilt side against a kept side must find the kept vertices
# exactly where the generator put the ring (otherwise the kept part's ring was moved by hand and the two won't stitch).
checks = [('neck', (head, torso)), ('hip', (torso, legs)), ('ankle.L', (legs, feet)), ('ankle.R', (legs, feet))]
for nm, (a, b) in checks:
	na, nb = a.name, b.name
	if rebuilt(na) and rebuilt(nb): line = seam_check(nm, (a, b))
	elif rebuilt(na): line = seam_check_object(nm, a, objs[nb])
	elif rebuilt(nb): line = seam_check_object(nm, b, objs[na])
	else:
		report.append('seam %-10s both sides kept from the file (not checked)' % nm); continue
	ok &= 'MISMATCH' not in line; report.append('seam ' + line)

if rebuilt('C2_Torso'):
	# arms vs chest: arm vertices and face centres (the socket band excluded) must stay outside the torso rings
	inside = 0
	for p in CLIP_ARMS:
		sec = torso_section(p.z)
		if sec and (p.x / sec[0]) ** 2 + ((p.y - sec[2]) / sec[1]) ** 2 < 1.0: inside += 1
	ok &= inside == 0
	report.append('arm points inside the torso: %d of %d' % (inside, len(CLIP_ARMS)))
def inside_head(p):
	"""A point is inside the head when the closest head face looks away from it."""
	loc, nrm, _, _ = HEAD_BVH.find_nearest(p)
	return loc is not None and nrm.dot(p - loc) < -1e-4
for name in (hair_s.name, hair_l.name):
	ob = objs[name]
	part = hair_s if name == hair_s.name else hair_l
	shell = {i for f in part.faces if f['tag'] == 'hair' for i in f['idx']}		# card roots are tucked into the head on purpose
	n_in = sum(1 for i, v in enumerate(ob.data.vertices) if i in shell and inside_head(v.co)) if rebuilt(name) else 0
	ok &= n_in == 0
	report.append('%s shell vertices inside the head: %s' % (name, n_in if rebuilt(name) else 'kept (not checked)'))
for name in ('C2_Ears_Human', 'C2_Ears_Elven', 'C2_Ears_Orcish', 'C2_Horns_Dragonling'):		# race addons: rooted in the head
	ob = objs[name]
	n_in = sum(1 for v in ob.data.vertices if inside_head(v.co))
	ok &= 0 < n_in < len(ob.data.vertices)
	report.append('%s vertices sunk into the head (the roots): %d of %d' % (name, n_in, len(ob.data.vertices)))
if rebuilt('C2_Legs'):
	leg_x = max(abs(v.x) for v in legs.v)
	report.append('legs: widest |x| %.3f, hip seam half width %.3f' % (leg_x, HIP_SEAM.w))
	ok &= leg_x <= 0.41 + 1e-6
report.append('texture rows used (of %d): %s' % (TEX, ', '.join('%s %d' % kv for kv in ROWS_USED.items()) or 'nothing rebuilt'))
report.append('kept from the file: %s' % (', '.join(n for n in PART_NAMES if n in KEPT) or 'nothing'))
report.append('rebuilt: %s' % ', '.join(n for n in PART_NAMES if n not in KEPT))
total = sum(sum(len(p.vertices) - 2 for p in objs[n].data.polygons) for n in ('C2_Head', 'C2_Torso', 'C2_Legs', 'C2_Feet'))
report.append('body tris (head+torso with hands+legs+feet): %d' % total)
report.append('RESULT: %s' % ('OK' if ok else 'PROBLEMS FOUND'))
print('\n'.join('[C2] ' + r for r in report))

# ============================================================ save, textures, export
# finalize_characters writes the textures, checks every part's UVs, saves the .blend and exports Characters.fbx
for lib in list(bpy.data.libraries):			# everything was appended (local copies): drop the source references,
	bpy.data.libraries.remove(lib)				# otherwise Blender refuses to overwrite the file the kept parts came from
sys.dont_write_bytecode = True			# no __pycache__ inside Assets/
sys.path.insert(0, HERE)
import finalize_characters
finalize_characters.finalize(BLEND_OUT)
