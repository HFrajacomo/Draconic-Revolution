"""
Character model generator (3.0): the blocky body, its clothes, hair and race addons.

Rebuilds the generated C3_ meshes inside Assets/BlenderFiles/Characters.blend and their masks in
Resources/CharacterModels/Textures. Run it from the repository root with the file closed in Blender, then export:
	"C:\\Program Files\\Blender Foundation\\Blender 5.1\\blender.exe" -b Assets/BlenderFiles/Characters.blend --python DevScripts/Characters/build_characters.py -- --overwrite

Only the models listed in PARTS (and C3_Face) are replaced. The rig, every action and every model you added yourself
stay as they are. The file is first copied to %TEMP%/character_backups.

	-- --overwrite			required: this replaces every generated mesh and texture
	-- --discard-edits		also needed when one of them was edited by hand since it was generated (shape, UVs, weights or pixels)

The body is made of six-sided blocks joined along shared polygons: each block starts on exactly the four corners where its
neighbour ends, and the face between them is left out, so arms, hands, legs and feet are one connected surface with the
trunk. Where two MODELS meet (neck, hips, ankles), both have the same polygon with the same weights: RING_NECK, HIPS_*
and RING_ANKLE. Every top, pair of pants and pair of boots must end on them.
The polygon of a joint sits on the bone's pivot and follows both bones by half. Elbows and knees are hinges: one edge on the
outer side of the bend, and a narrow strip on the inner side that folds away, so the limb doesn't get thin when it bends.
Sizes are in texture pixels (P = 1/28.8 Blender units). Two faces on the same plane would flicker, so blocks that do overlap
(hair, ears, hems) always differ a little in size (check_characters.py looks for it, and checks the joints).

Mask textures: R = skin, G = primary, B = secondary, A = cut-out. Every pixel uses one channel. A plain surface is that
channel at 255, so the game shows exactly the picked colour, and only painted details (folds, seams, laces, strands, deep
creases) are darker values of it. Shades in this file are perceived ones (0.5 looks half as bright) and are converted,
because the game reads masks as linear.

Conventions: Z up, the character faces -Y, .L is +X.
"""
import bpy, glob, hashlib, math, os, shutil, sys, tempfile, time
import numpy as np
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, '..', '..'))
TEX_DIR = os.path.join(REPO, 'Assets', 'Resources', 'CharacterModels', 'Textures')
BLEND = os.path.join(REPO, 'Assets', 'BlenderFiles', 'Characters.blend')
GOBLIN = os.path.join(REPO, 'Assets', 'BlenderFiles', 'Monsters', 'Goblin.blend')

D = 28.8			# texel density: pixels per Blender unit (64 px per Unity metre)
P = 1.0 / D			# one pixel, in Blender units
TEX = 128
ARGS = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []

SKIN, PRIMARY, SECONDARY = 0, 1, 2		# mask channels

# ============================================================ protection of hand edits
def geo_hash(me):
	h = hashlib.md5()
	for v in me.vertices: h.update(('%.5f,%.5f,%.5f;' % tuple(v.co)).encode())
	for p in me.polygons: h.update((','.join(map(str, p.vertices)) + ';').encode())
	for l in me.uv_layers[0].data: h.update(('%.4f,%.4f;' % tuple(l.uv)).encode())
	for v in me.vertices: h.update((','.join('%d:%.4f' % (g.group, g.weight) for g in v.groups) + ';').encode())
	return h.hexdigest()

def file_hash(path):
	with open(path, 'rb') as f: return hashlib.md5(f.read()).hexdigest()

def tex_path(name): return os.path.join(TEX_DIR, name + '.png')

def guard():
	if os.path.normcase(os.path.abspath(bpy.data.filepath or '')) != os.path.normcase(BLEND):
		raise SystemExit('[C3] Open %s with this script (see its header)' % BLEND)
	if '--overwrite' not in ARGS:
		raise SystemExit('[C3] This replaces every generated mesh and texture. Add "-- --overwrite" to do it')
	if '--discard-edits' in ARGS: return
	edited = []
	for me in [o.data for o in bpy.data.objects if o.name in GENERATED]:
		if me.get('c3_hash') != geo_hash(me): edited.append(me.name)
		tex = me.get('c3_texture')
		if tex and os.path.exists(tex_path(tex)) and me.get('c3_tex_hash') != file_hash(tex_path(tex)) and tex + '.png' not in edited: edited.append(tex + '.png')
	if edited:
		raise SystemExit('[C3] Edited by hand since they were generated: %s. Port the edits into this script, or add '
			'"--discard-edits" to lose them' % ', '.join(edited))

# ============================================================ rig (kept)
scene = bpy.context.scene
arm = bpy.data.objects['CharacterArmature']
arm.data.pose_position = 'POSE'
if arm.animation_data: arm.animation_data.action = None
for pb in arm.pose.bones: pb.matrix_basis.identity()
if 'BodyShape' in arm: arm['BodyShape'] = 0.5
BONES = {b.name: (b.head_local.copy(), b.tail_local.copy()) for b in arm.data.bones}

# ============================================================ boxes
FACES = ('right', 'front', 'left', 'back', 'top', 'bottom')		# right = -X, left = +X (the character's own sides)

FACE_CORNERS = {		# (x, y, z) sides of each corner, in the order of CORNERS: u to the right, v up, seen from outside
	'front': ((-1, -1, -1), (1, -1, -1), (1, -1, 1), (-1, -1, 1)), 'back': ((1, 1, -1), (-1, 1, -1), (-1, 1, 1), (1, 1, 1)),
	'left': ((1, -1, -1), (1, 1, -1), (1, 1, 1), (1, -1, 1)), 'right': ((-1, 1, -1), (-1, -1, -1), (-1, -1, 1), (-1, 1, 1)),
	'top': ((-1, -1, 1), (1, -1, 1), (1, 1, 1), (-1, 1, 1)), 'bottom': ((-1, 1, -1), (1, 1, -1), (1, -1, -1), (-1, -1, -1))}

class Box:
	"""Eight corners, each with its weights, so a block can taper, lean or turn. A face's texture is its real shape, rounded to
	whole pixels, so the pixel art is never sheared. skip: faces that aren't made, because the next block starts there."""
	def __init__(s, tag, corners, weights, ch, patch, skip, axes):
		s.tag, s.corners, s.weights, s.ch, s.patch, s.skip, s.axes = tag, corners, weights, ch, patch, skip, axes
		s.mirror = False			# geometry mirrored to the other side of the body
		s.isl = {}					# face -> (island, u offset, flipped)
		s.c = sum(corners.values(), Vector()) / 8
		side = lambda k: sum((p * i[k] for i, p in corners.items()), Vector()) / 4
		x, y, z = side(0), side(1), side(2)
		s.ax = (x.normalized(), y.normalized(), x.cross(y).normalized())
		s.size = (x.length * D, y.length * D, abs(z.dot(s.ax[2])) * D)
		s.frames = {}
		for f in FACES:
			q = [corners[k] for k in FACE_CORNERS[f]]
			n = (q[2] - q[0]).cross(q[3] - q[1]).normalized()
			u = axes[0] if f in ('front', 'top', 'bottom') else (-axes[0] if f == 'back' else (axes[1] if f == 'left' else -axes[1]))
			e1 = (u - n * n.dot(u)).normalized(); e2 = n.cross(e1)			# pixel rows follow the block's axes, not its slanted edges
			flat = [((p - q[0]).dot(e1) * D, (p - q[0]).dot(e2) * D) for p in q]
			lo = [min(c[k] for c in flat) for k in (0, 1)]; ext = [max(c[k] for c in flat) - lo[k] for k in (0, 1)]
			dims = tuple(max(1, round(e)) for e in ext)
			s.frames[f] = (q[0], e1, e2, n, lo, [e / d for e, d in zip(ext, dims)], dims, flat)
	def half(s): return [n / 2 for n in s.size]
	def dims(s, face): return s.frames[face][6]
	def place(s, p): return Vector((-p.x, p.y, p.z)) if s.mirror else p.copy()
	def at(s, face, u, v):
		"""Face pixel to the model's space."""
		o, e1, e2, n, lo, k, _, _ = s.frames[face]
		return s.place(o + (e1 * (u * k[0] + lo[0]) + e2 * (v * k[1] + lo[1])) * P)
	def corner_pixels(s, face):
		_, _, _, _, lo, k, _, flat = s.frames[face]
		return [((c[0] - lo[0]) / k[0], (c[1] - lo[1]) / k[1]) for c in flat]
	def normal(s, face): return s.place(s.frames[face][3])

WORLD = (Vector((1, 0, 0)), Vector((0, 1, 0)), Vector((0, 0, 1)))

def swap_side(name): return name[:-2] + {'.L': '.R', '.R': '.L'}[name[-2:]] if name[-2:] in ('.L', '.R') else name
def swap_sides(weights): return {swap_side(k): v for k, v in weights.items()}

class Ring:
	"""A level rectangle: height z, size (w, d) in pixels, centre x in pixels and y in units. Its .L bones become .R on the
	right half when the ring is in the middle of the body."""
	def __init__(s, z, w, d, weights, x=0.0, y=0.0):
		s.z, s.w, s.d, s.x, s.y = z, w, d, x, y
		s.weights = {weights: 1.0} if isinstance(weights, str) else dict(weights)
	def corner(s, i, j): return Vector(((s.x + i * s.w / 2) * P, s.y + j * s.d / 2 * P, s.z))
	def weights_at(s, i): return swap_sides(s.weights) if i < 0 and s.x == 0 else s.weights

	def quad(s): return {(i, j): (s.corner(i, j), s.weights_at(i)) for i in (-1, 1) for j in (-1, 1)}

# A quad is a polygon that two blocks share: {(i, j): (point, weights)}, i = -1/1 along the block's x and j = -1/1 along its y
def as_quad(q): return q.quad() if isinstance(q, Ring) else q
def dw(w): return {w: 1.0} if isinstance(w, str) else dict(w)
def across(p, axes, w, d0, d1, weights):
	"""Quad around a point: w wide along the x axis, from d0 to d1 along the y axis (pixels)."""
	return {(i, j): (p + (axes[0] * i * w / 2 + axes[1] * (d0 if j < 0 else d1)) * P, dw(weights)) for i in (-1, 1) for j in (-1, 1)}
def plate(front, back, weights):
	"""Quad lying between a front and a back edge, each (centre x and width in pixels, y, z)."""
	return {(i, j): (Vector(((e[0] + i * e[1] / 2) * P, e[2], e[3])), dw(weights)) for i in (-1, 1) for j, e in ((-1, front), (1, back))}
def split(q, t, mid=None):
	"""Cuts a quad across its y: the front and back halves, which share the edge at t (0 = front, 1 = back)."""
	m = {i: (q[(i, -1)][0].lerp(q[(i, 1)][0], t), dw(mid) if mid else q[(i, -1)][1]) for i in (-1, 1)}
	return {(i, j): q[(i, -1)] if j < 0 else m[i] for i in (-1, 1) for j in (-1, 1)}, {(i, j): m[i] if j < 0 else q[(i, 1)] for i in (-1, 1) for j in (-1, 1)}
def bone_axes(bone):
	"""x (outwards), y (back) and z (up along the bone)."""
	a, b = BONES[bone]; z = (a - b).normalized(); y = Vector((0, 1, 0)); y = (y - z * z.dot(y)).normalized()
	return y.cross(z), y, z
def on_bone(bone, t):
	"""Point t pixels past the bone's head."""
	a, b = BONES[bone]; return a + (b - a).normalized() * t * P

class Part:
	def __init__(s, name, texture, compact=False):
		s.name, s.texture, s.compact, s.boxes, s.points = name, texture, compact, [], []
		s.shade = None			# painting of its own, instead of shade(). See class_clothes/_garments.py
		s.hairline = None		# hats only: the height of the plane that flattens the hair under them
	def box(s, tag, corners, weights, ch, patch, skip, both, axes=WORLD):
		b = Box(tag, corners, weights, PRIMARY if ch is None else ch, set(patch), set(skip), axes); s.boxes.append(b)
		if both:
			m = Box(tag, corners, {k: swap_sides(w) for k, w in weights.items()}, b.ch, b.patch, b.skip, axes)
			m.mirror = True; m.twin = b; s.boxes.append(m)
		return b
	def join(s, tag, up, lo, axes=WORLD, ch=None, patch=(), skip=('top', 'bottom'), both=True):
		"""Block between two quads (or rings): up is its top and lo its bottom."""
		c = {(i, j, k): q[(i, j)] for k, q in ((1, as_quad(up)), (-1, as_quad(lo))) for i in (-1, 1) for j in (-1, 1)}
		return s.box(tag, {k: v[0] for k, v in c.items()}, {k: v[1] for k, v in c.items()}, ch, patch, set(skip) - set(patch), both, axes)
	def chain(s, tags, quads, axes=WORLD, ch=None, both=True, skip=(), end='skip', start='skip'):
		"""Blocks one after the other, each starting on the quad where the last one ends. end and start: 'skip', 'patch' or 'paint'
		for the last and the first face. axes and ch can be lists, one per block."""
		for n, tag in enumerate(tags):
			last = n == len(tags) - 1
			s.join(tag, quads[n], quads[n + 1], axes[n] if isinstance(axes, list) else axes, ch[n] if isinstance(ch, list) else ch,
				(('bottom',) if last and end == 'patch' else ()) + (('top',) if n == 0 and start == 'patch' else ()), ('top',) + (() if last and end != 'skip' else ('bottom',)) + tuple(skip), both)
	def add(s, tag, bone, size, centre, axes=WORLD, ch=None, grow=0.0, patch=(), both=False, low=None):
		"""Box from its size (w, d, h). low: size (w, d) of its lower end, when it tapers. grow: extra pixels on every side's size."""
		weights = {bone: 1.0} if isinstance(bone, str) else dict(bone)
		w, d, h = size; low = low or (w, d); corners = {}
		for i in (-1, 1):
			for j in (-1, 1):
				for k in (-1, 1):
					a, b = (w, d) if k > 0 else low
					corners[(i, j, k)] = Vector(centre) + (axes[0] * i * (a + grow) + axes[1] * j * (b + grow) + axes[2] * k * (h + grow)) * P / 2
		return s.box(tag, corners, {k: weights for k in corners}, ch, patch, (), both, axes)
	def block(s, tag, bone, size, x, y, z0, **kw):
		"""Upright box: centre x and y, bottom z0."""
		return s.add(tag, bone, size, (x, y, z0 + size[2] * P / 2), **kw)
	def loft(s, tags, rings, ch=None, both=False, top='patch', bottom='patch', open_sides=()):
		"""Level blocks stacked between rings, from the top down. top and bottom: how the two end faces are made: 'patch' (plain, for
		ends that are buried or on a shared ring), 'paint' or 'skip'. open_sides: tags whose left and right faces are left out."""
		for n, tag in enumerate(tags):
			patch, skip = set(), {'left', 'right'} if tag in open_sides else set()
			for face, inner, how in (('top', n > 0, top), ('bottom', n < len(tags) - 1, bottom)):
				if inner or how == 'skip': skip.add(face)
				elif how == 'patch': patch.add(face)
			s.join(tag, rings[n], rings[n + 1], WORLD, ch, patch, skip, both)
	def along(s, tag, bone, wd, t0, h, off=(0, 0), path=None, end=None, **kw):
		"""Box around a bone (or path = (start, end)), from t0 pixels past its head and h pixels long. wd: its size (w, d) there,
		and end: its size at the far end, when it tapers. off: pixels sideways."""
		a, b = path or BONES[bone]
		a, b = Vector(a), Vector(b)
		dr = (b - a).normalized()
		z = dr if dr.z > 0 else -dr
		y = Vector((0, 1, 0)); y = (y - z * z.dot(y)).normalized()
		x = y.cross(z)
		c = a + dr * (t0 + h / 2) * P + (x * off[0] + y * off[1]) * P
		up, low = (end or wd, wd) if dr.z > 0 else (wd, end or wd)
		return s.add(tag, kw.pop('weights', bone), (up[0], up[1], h), c, axes=(x, y, z), low=low, **kw)

ENDS = ('top', 'bottom')

# ============================================================ rings shared between models
FOOT_X = 0.255 * D				# the leg bones' x, in pixels
def leg_y(z):
	"""y of the leg bones at a height."""
	return 0.017 - 0.096 * (2.059 - z) / 0.889 if z > 1.17 else -0.079 + 0.138 * (1.17 - z) / 1.032
HIP = {'Hips': 0.5, 'Shape_Hip.L': 0.5}
HIP_LOW = {'Hips': 0.4, 'Shape_Hip.L': 0.6}
RING_NECK = Ring(3.335, 9.4, 8.8, {'UpperTorso': 0.5, 'Neck': 0.5}, y=0.012)			# head / torso or top
RING_HIPS = Ring(2.10, 20.2, 12.2, HIP, y=0.004)									# torso or top / legs or pants, with HIPS_MID
HIPS_MID = [(Vector((0, RING_HIPS.corner(1, j).y, RING_HIPS.z)), {'Hips': 1.0}) for j in (-1, 1)]	# where the two legs' halves meet
RING_ANKLE = Ring(0.30, 7.8, 7.8, 'LowerLeg.L', FOOT_X, leg_y(0.30))					# legs or pants / feet or boots

ELBOW, WRIST = {'UpperArm.L': 0.5, 'LowerArm.L': 0.5}, {'LowerArm.L': 0.5, 'Hand.L': 0.5}
KNEE, FOOT_JOINT = {'UpperLeg.L': 0.5, 'LowerLeg.L': 0.5}, {'LowerLeg.L': 0.5, 'Foot.L': 0.5}
CROTCH = {'Hips': 0.8, 'UpperLeg.L': 0.1, 'UpperLeg.R': 0.1}
GROIN = {'Hips': 0.3, 'Shape_Hip.L': 0.2, 'UpperLeg.L': 0.5}
AX_UP, AX_LOW, AX_HAND = bone_axes('UpperArm.L'), bone_axes('LowerArm.L'), bone_axes('Hand.L')

FOLD = 2.5				# half the height of the strip on the inner side of elbows and knees, in pixels
def hinge(p, tag, quad, axis, upper, lower, inner, axes=WORLD, ch=None):
	"""Elbow or knee, from the quad around its pivot (weights by half). inner: the side it bends to, -1 = front (elbows), 1 =
	back (knees). Returns the quads where the upper part ends and the lower part starts."""
	up, lo = dict(quad), dict(quad)
	for i in (-1, 1):
		c = quad[(i, inner)][0]; up[(i, inner)] = (c + axis * FOLD * P, dw(upper)); lo[(i, inner)] = (c - axis * FOLD * P, dw(lower))
	p.join(tag, up, lo, axes, ch, skip=ENDS + ('back' if inner < 0 else 'front',))
	return up, lo

def arm_on(p, tags, top_ring, low_ring, size, elbow, forearm, ch):
	"""Arm that starts on the side of the chest, between two of its rings: that face is the armhole. size, elbow: (w, d) of the
	upper arm and the elbow. forearm: the rings below the elbow, as (pixels past it, w, d), up to the wrist. Returns the wrist's quad."""
	hole = {(i, j): (ring.corner(1, j), ring.weights_at(1)) for i, ring in ((1, top_ring), (-1, low_ring)) for j in (-1, 1)}
	w, d = size; joint = {}
	for i, t, weights in ((1, 0.4, {'UpperArm.L': 0.85, 'Shoulder.L': 0.15}), (-1, 6.6, {'UpperArm.L': 0.6, 'UpperTorso': 0.4})):		# slanted, from the shoulder to the armpit
		for j in (-1, 1): joint[(i, j)] = (on_bone('UpperArm.L', t) + (AX_UP[0] * i * w + AX_UP[1] * j * d) * P / 2, weights)
	for j in (-1, 1):																				# a thick arm's armpit stays outside the chest
		c, need = joint[(-1, j)][0], low_ring.corner(1, j).x + 0.7 * P
		if c.x < need: joint[(-1, j)] = (c + AX_UP[0] * (need - c.x) / AX_UP[0].x, joint[(-1, j)][1])
	bend = across(BONES['LowerArm.L'][0], AX_LOW, elbow[0], -elbow[1] / 2, elbow[1] / 2, ELBOW)
	low = [across(on_bone('LowerArm.L', t), AX_LOW, a, -b / 2, b / 2, WRIST if n == len(forearm) - 1 else 'LowerArm.L') for n, (t, a, b) in enumerate(forearm)]
	ch = ch if isinstance(ch, list) else [ch] * len(tags)
	upper, lower = hinge(p, 'elbow', bend, AX_LOW[2], 'UpperArm.L', 'LowerArm.L', -1, AX_LOW, ch[1])
	p.chain(tags[:2], [hole, joint, upper], AX_UP, ch[:2])
	p.chain(tags[2:], [lower] + low, AX_LOW, ch[2:])
	return low[-1]

def hand(p, wrist, ch, e):
	"""Palm in two halves, one for the index finger and one for the three-finger mitten, and the thumb on the palm's inner side.
	Every finger starts on the polygon where the palm ends. e: extra pixels around it. Little of it goes to
	the index finger's side, where a held weapon has its guard."""
	ef = min(e / 2, 0.3); eb = e - ef
	x, y, z = AX_HAND; middle = Vector((0, -0.121, 0))				# y of the line between the index finger and the mitten
	def cut_at(q, mid=None): a, b = q[(-1, -1)][0].y, q[(-1, 1)][0].y; return split(q, (middle.y - a) / (b - a), mid)
	palm = across(on_bone('Hand.L', 2.4), AX_HAND, 4 + e, -3.3 - ef, 2.9 + eb, 'Hand.L')
	k = on_bone('Hand.L', 5)
	knuckles = across(k, AX_HAND, 3.9 + e, -3.9 - ef, 3.3 + eb, 'Hand.L')
	(w1, w2), (p1, p2) = split(wrist, 0.36), cut_at(palm)
	k1, k2 = cut_at(knuckles, {'Hand.L': 0.6, 'Index.L': 0.2, 'Fingers.L': 0.2})
	for q, j, bone in ((k1, -1, 'Index.L'), (k2, 1, 'Fingers.L')):
		for i in (-1, 1): q[(i, j)] = (q[(i, j)][0], {'Hand.L': 0.5, bone: 0.5})
	p.join('palm_index', w1, p1, AX_HAND, ch, skip=ENDS + ('back', 'right'))				# its inner side is the thumb's root
	p.join('palm', w2, p2, AX_HAND, ch, skip=ENDS + ('front',))
	p.join('palm_index', p1, k1, AX_HAND, ch, skip=ENDS + ('back',))
	p.join('palm', p2, k2, AX_HAND, ch, skip=ENDS + ('front',))
	for tag, bone, tip, q, y0, y1 in (('index', 'Index.L', 'IndexTip.L', k1, -0.163 - (1.2 + ef) * P, middle.y - 0.1 * P), ('mitten', 'Fingers.L', 'FingerTips.L', k2, middle.y + 0.1 * P, middle.y + (4.9 + eb) * P)):
		A, B = bone_axes(bone), bone_axes(tip); a, b = BONES[tip][0], on_bone(tip, 3.6 if tag == 'mitten' else 3.2)
		mid = across(a, B, 3.4 + e, (y0 - a.y) * D, (y1 - a.y) * D, {bone: 0.5, tip: 0.5})
		end = across(b, B, 2.8 + e, (y0 - b.y) * D + 0.25, (y1 - b.y) * D - 0.25, tip)
		p.chain((tag, tag + '_tip'), [q, mid, end], [A, B], ch, end='paint')
	T = bone_axes('Thumb.L')
	root = {(-1, j): w1[(-1, j)] for j in (-1, 1)}; root.update({(1, j): p1[(-1, j)] for j in (-1, 1)})
	p.chain(('thumb_base', 'thumb'), [root, across(on_bone('Thumb.L', 2.6), T, 2.5 + e * 0.7, -1.4 - ef, 1.1 + eb / 2, 'Thumb.L'),
		across(on_bone('Thumb.L', 6.8), T, 2.1 + e * 0.7, -1.2 - ef, 0.9 + eb / 2, 'Thumb.L')], [T, T], ch, end='paint')

def half(ring, w_mid=None, z_mid=None):
	"""Left half of a ring in the middle of the body, for blocks that divide into two legs."""
	q = ring.quad()
	for j in (-1, 1): c = q[(1, j)][0]; q[(-1, j)] = (Vector((0, c.y, z_mid or ring.z)), dw(w_mid or 'Hips'))
	return q

# ============================================================ the body
HEAD_Z, HEAD_TOP, HEAD_Y = 3.45, 3.45 + 23.2 * P, 0.017
HEAD_X, HEAD_FRONT = 10.8 * P, HEAD_Y - 10 * P

class Level:
	"""One height of the head, in pixels from HEAD_Z and HEAD_Y: an eight-sided outline with a flat front and back and slanted
	corners. z: height at the front, zb: at the back. w: half width, c: half width of the flat front and back, f and b: y of the
	front and the back, cf and cb: how deep the front and back corners are cut."""
	KEYS = ('z', 'zb', 'w', 'c', 'f', 'b', 'cf', 'cb')
	def __init__(s, *v, weights='Neck'):
		for k, x in zip(s.KEYS, v): setattr(s, k, x)
		s.weights = weights
	def but(s, weights=None, **kw): return Level(*(kw.get(k, getattr(s, k)) for k in s.KEYS), weights=weights or s.weights)
	def grown(s, e, up=0.0):
		"""The same outline e pixels further out, for hair. up: pixels higher."""
		return s.but(z=s.z + up, zb=s.zb + up, w=s.w + e, c=s.c + e / 2, f=s.f - e, b=s.b + e)
	def middle(s): return s.quad(((-s.c, s.f, s.z), (s.c, s.f, s.z), (-s.c, s.b, s.zb), (s.c, s.b, s.zb)))
	def side(s): return s.quad(((s.c, s.f, s.z), (s.w, s.f + s.cf, s.z), (s.c, s.b, s.zb), (s.w, s.b - s.cb, s.zb)))
	def quad(s, points):
		return {k: (Vector((x * P, HEAD_Y + y * P, HEAD_Z + z * P)), dw(s.weights)) for k, (x, y, z) in zip(((-1, -1), (1, -1), (-1, 1), (1, 1)), points)}

HEAD = (Level(23.2, 23.2, 7.2, 5.4, -6.0, 6.4, 1.4, 1.6), Level(21.0, 21.0, 9.9, 7.5, -8.9, 9.0, 2.6, 2.6), Level(18.2, 18.2, 10.8, 8.4, -10, 10, 3.0, 3.2),
	Level(8.0, 8.0, 10.7, 8.3, -10, 9.8, 2.8, 3.0), Level(3.2, 4.6, 9.8, 7.6, -10, 7.8, 2.4, 2.4), Level(-0.2, 1.2, 8.0, 6.2, -10, 5.4, 2.0, 1.4),
	Level(-0.2, -0.2, 4.4, 4.4, -4.2, 4.2, 0, 0))		# top, crown, forehead, cheeks, jaw, chin, neck. The front is flat from the forehead to the chin, for the face

def head_at(z):
	"""The head's outline at a height between two levels."""
	for a, b in zip(HEAD, HEAD[1:]):
		if b.z <= z <= a.z: t = (a.z - z) / (a.z - b.z); return Level(*(getattr(a, k) * (1 - t) + getattr(b, k) * t for k in Level.KEYS)).but(z=z, zb=z)

def skull(p, tags, levels, ch=None, top='paint', bottom='paint', patch=()):
	"""Connected blocks around levels, from the top down: a middle one and one on each side, whose slanted corners round the head."""
	for n, tag in enumerate(tags):
		ends = {k: how for k, edge, how in (('top', n == 0, top), ('bottom', n == len(tags) - 1, bottom)) if edge}
		plain = tuple(k for k, how in ends.items() if how == 'patch')
		skip = tuple(k for k in ENDS if ends.get(k, 'skip') == 'skip')
		p.join(tag, levels[n].middle(), levels[n + 1].middle(), WORLD, ch, plain + tuple(patch), skip + ('left', 'right'), both=False)
		p.join(tag, levels[n].side(), levels[n + 1].side(), WORLD, ch, plain, skip + ('right',))

head = Part('C3_Head', 'C3_Skin', True)
skull(head, ('head_top', 'head_crown', 'head', 'head_cheeks', 'head_jaw', 'head_under'), HEAD, SKIN, bottom='skip')
head.loft(('neck',), (Ring(HEAD_Z - 0.2 * P, 8.8, 8.4, 'Neck', y=HEAD_Y), RING_NECK), ch=SKIN, top='skip')
head.add('nose', 'Neck', (1.8, 0.9, 5), (0, HEAD_FRONT + 0.2 * P, HEAD_Z + 8.9 * P), ch=SKIN, low=(3, 2.8), patch=('back',))

SHOULDER = {'Shoulder.L': 0.6, 'UpperTorso': 0.4}
RIBS = {'UpperTorso': 0.5, 'LowerTorso': 0.5}
torso = Part('C3_Torso', 'C3_Skin', True)
S1, S2 = Ring(3.20, 19.8, 9.6, SHOULDER), Ring(2.92, 19.4, 10.9, 'UpperTorso', y=-0.004)
torso.loft(('shoulders', 'chest', 'ribs', 'waist', 'belly'), (RING_NECK, S1, S2, Ring(2.72, 18.2, 10.8, RIBS), Ring(2.48, 17.4, 10.4, 'Shape_Waist'), RING_HIPS),
	ch=SKIN, open_sides=('chest',))
torso.points += HIPS_MID
# Hidden just under the chest's front: the BodyShape slider brings it out
torso.loft(('bust',), (Ring(3.04, 7, 3, 'Shape_Chest.L', 4.7, -0.156 + 1.5 * P), Ring(2.82, 7, 3, 'Shape_Chest.L', 4.7, -0.170 + 1.5 * P)), ch=SKIN, both=True)
hand(torso, arm_on(torso, ('shoulder', 'upper_arm', 'forearm'), S1, S2, (7.8, 8.4), (7, 7.6), ((15.1, 5.6, 6.2),), SKIN), SKIN, 1)

legs = Part('C3_Legs', 'C3_Skin', True)
GROIN_RING = Ring(1.89, 22.2, 12.8, GROIN, y=0.008)
legs.chain(('pelvis',), [half(RING_HIPS), half(GROIN_RING, CROTCH, 1.79)], ch=SKIN, skip=('right',))
UP = Vector((0, 0, 1))
upper, lower = hinge(legs, 'knee', Ring(1.17, 9.8, 9.8, KNEE, 7.2, leg_y(1.17)).quad(), UP, 'UpperLeg.L', 'LowerLeg.L', 1, ch=SKIN)
legs.chain(('thigh', 'thigh_low'), [half(GROIN_RING, CROTCH, 1.79), Ring(1.58, 10.8, 11.5, 'UpperLeg.L', 6.0, leg_y(1.58)), upper], ch=SKIN)
legs.chain(('calf', 'calf_low'), [lower, Ring(0.78, 9.2, 9.2, 'LowerLeg.L', 7.3, leg_y(0.78)), RING_ANKLE], ch=SKIN)

def foot(p, tags, e, layers, toe_y, ch):
	"""Heel under the ankle and instep in front of it. layers: heights of the horizontal cuts, from the instep down to the ground,
	as (z at the ankle, z at the front, extra width). Returns the front edges, where the toes start."""
	x = FOOT_X; back, front = 0.176 + e * P / 2, -0.100 - e * P / 4; edges = []
	for n, (za, zf, we) in enumerate(layers):
		edges.append(((x, 7.9 + e + we, back, za), (x, 8.1 + e + we, front, za), (x, 8.8 + e + we, toe_y, zf)))
	w = [FOOT_JOINT if n == 0 else 'Foot.L' for n in range(len(layers))]
	for n, tag in enumerate(tags):
		(b0, f0, t0), (b1, f1, t1) = edges[n], edges[n + 1]; last = n == len(tags) - 1
		up = plate(f0, b0, w[n]); lo = plate(f1, b1, w[n + 1])
		p.join(tag, up, lo, ch=ch, patch=('bottom',) if last else (), skip=('top', 'front') + (() if last else ('bottom',)))
		tip = plate(t0, f0, w[n]); tip.update({(i, -1): (tip[(i, -1)][0], dw('Foot.L')) for i in (-1, 1)})
		p.join(tag + '_front', tip, plate(t1, f1, w[n + 1]), ch=ch, patch=('bottom',) if last else (), skip=('back', 'front') + (() if n == 0 else ('top',)) + (() if last else ('bottom',)))
	return edges[0][0:2], [k[2] for k in edges]

feet = Part('C3_Feet', 'C3_Skin', True)
(HEEL, INSTEP), (t0, t1) = foot(feet, ('foot',), 0, ((0.138, 0.088, 0), (0, 0, 0.6)), -0.262, SKIN)
feet.chain(('ankle',), [RING_ANKLE, plate(INSTEP, HEEL, FOOT_JOINT)], ch=SKIN)
def toe(tag, a, b, y, z, skip):
	"""Toe between two shares (0 = inner side, 1 = outer) of the instep's front edge."""
	def edge(k, y1, z1, tight): l, r_ = k[0] - k[1] / 2 + k[1] * a, k[0] - k[1] / 2 + k[1] * b; return ((l + r_) / 2, r_ - l - tight, y1, z1)
	feet.join(tag, plate(edge(t0, y, z, 0.5), edge(t0, t0[2], t0[3], 0), 'Foot.L'), plate(edge(t1, y, 0, 0.3), edge(t1, t1[2], 0, 0), 'Foot.L'), ch=SKIN, patch=('bottom',), skip=('back',) + skip)
for n in range(4): toe('toe%d' % n, n / 4, (n + 1) / 4, -0.410, 0.066, ())			# four toes of the same size

# ============================================================ clothes (they end on the same rings as the body part they replace)
top = Part('C3_Top_Gloves', 'C3_Top_Gloves')
T1, T2, TW = Ring(3.215, 21, 10.8, SHOULDER), Ring(2.92, 20.8, 12.2, 'UpperTorso', y=-0.004), Ring(2.46, 19, 11.8, 'Shape_Waist')
LIP = Ring(3.41, 9.8, 9.2, 'UpperTorso', y=0.012)
top.loft(('collar_top', 'collar', 'shirt_shoulders', 'shirt', 'shirt_ribs', 'shirt_waist', 'shirt_under'), (LIP, Ring(3.405, 11.4, 10.8, 'UpperTorso', y=0.012), Ring(3.30, 12.8, 11, 'UpperTorso', y=0.008),
	T1, T2, Ring(2.72, 19.6, 12.1, RIBS), TW, RING_HIPS), top='skip', open_sides=('shirt',))
top.loft(('collar_inside',), (LIP, RING_NECK), top='skip')								# down behind the collar to the neck
top.points += HIPS_MID
top.loft(('shirt_low', 'shirt_hem'), (TW, Ring(2.20, 21.8, 13.8, HIP, y=0.004), Ring(1.95, 23.6, 15, HIP_LOW, y=0.006)), top='skip')		# the skirt hangs from the waist
top.loft(('shirt_bust',), (Ring(3.06, 8, 3, 'Shape_Chest.L', 4.9, -0.174 + 1.5 * P), Ring(2.80, 8, 3, 'Shape_Chest.L', 4.9, -0.192 + 1.5 * P)), both=True)
hand(top, arm_on(top, ('sleeve_cap', 'sleeve', 'sleeve_low', 'cuff_top', 'glove_cuff', 'glove_wrist'), T1, T2, (9, 9.4), (8.2, 8.6),
	((8.6, 7.6, 8), (8.7, 9.4, 9.8), (12.4, 8.6, 9), (15.1, 6.6, 7.2)), [None, None, None, SECONDARY, SECONDARY, SECONDARY]), SECONDARY, 1.9)

pants = Part('C3_Pants_Simple', 'C3_Pants_Simple')
SEAT = Ring(1.87, 23.2, 13.9, GROIN, y=0.008)
pants.chain(('band_top', 'waistband', 'seat'), [half(RING_HIPS), half(Ring(2.095, 21, 13, HIP, y=0.005)), half(Ring(2.0, 21.8, 13.4, HIP, y=0.006)), half(SEAT, CROTCH, 1.76)], skip=('right',))
upper, lower = hinge(pants, 'trouser_knee', Ring(1.17, 11, 11, KNEE, 7.3, leg_y(1.17)).quad(), UP, 'UpperLeg.L', 'LowerLeg.L', 1)
pants.chain(('trouser', 'trouser_mid'), [half(SEAT, CROTCH, 1.76), Ring(1.56, 11.7, 12.6, 'UpperLeg.L', 6.15, leg_y(1.56)), upper])
pants.chain(('trouser_low', 'cuff_top', 'trouser_cuff', 'trouser_end'), [lower, Ring(0.52, 9.4, 9.6, 'LowerLeg.L', FOOT_X, leg_y(0.52)), Ring(0.515, 10.1, 10.3, 'LowerLeg.L', FOOT_X, leg_y(0.52)), Ring(0.41, 9.8, 10, 'LowerLeg.L', FOOT_X, leg_y(0.41)), RING_ANKLE])

boots = Part('C3_Boots_Simple', 'C3_Boots_Simple')
(HEEL, INSTEP), tips = foot(boots, ('boot', 'sole'), 2.1, ((0.145, 0.125, 0), (2 * P, 2 * P, 0.4), (0, 0, 0.6)), -0.25, None)
boots.chain(('roll_top', 'roll', 'roll_under', 'shaft', 'shaft_low'), [Ring(0.80, 11.2, 11.4, 'LowerLeg.L', FOOT_X, leg_y(0.8)), Ring(0.795, 12.6, 12.8, 'LowerLeg.L', FOOT_X, leg_y(0.8)), Ring(0.67, 12.4, 12.6, 'LowerLeg.L', FOOT_X, leg_y(0.67)),
	Ring(0.665, 11.6, 11.8, 'LowerLeg.L', FOOT_X, leg_y(0.67)), Ring(0.30, 10.6, 10.8, 'LowerLeg.L', FOOT_X, leg_y(0.30)), plate(INSTEP, HEEL, FOOT_JOINT)], start='patch')
boots.loft(('boot_inside',), (RING_ANKLE, Ring(0.17, 7.2, 7.2, 'LowerLeg.L', FOOT_X, 0.045)), both=True)			# the ankle, down inside the shaft
for n, tag in enumerate(('toe_cap', 'sole_front')):
	a, b = tips[n], tips[n + 1]; z = (0.115, 2 * P, 0)
	boots.join(tag, plate((a[0], a[1] - 1, -0.465 + (0.03 if n == 0 else 0), z[n]), a, 'Foot.L'), plate((b[0], b[1] - 1, -0.465, z[n + 1]), b, 'Foot.L'), patch=('bottom',) if n else (), skip=('back',) + (('top',) if n else ('bottom',)))

# ============================================================ race addons
EAR_X = HEAD_X + 0.6 * P
ears = Part('C3_Ears_Human', 'C3_Skin', True)
ears.block('ear', 'Neck', (2.2, 3.6, 5), EAR_X, 0.045, 3.73, ch=SKIN, low=(1.4, 2.2), patch=('right',), both=True)

ears_elven = Part('C3_Ears_Elven', 'C3_Skin', True)
e0 = Vector((EAR_X, 0.045, 3.80)); ed = Vector((0.42, 0.62, 0.66)).normalized()
ears_elven.block('ear', 'Neck', (2, 3, 4), EAR_X, 0.045, 3.74, ch=SKIN, patch=('right', 'bottom'), both=True)
ears_elven.along('ear_long', None, (2, 5), 0, 6, path=(e0, e0 + ed), weights='Neck', ch=SKIN, patch=('bottom',), both=True)
ears_elven.along('ear_tip', None, (1, 3), 5, 5, path=(e0, e0 + ed), weights='Neck', ch=SKIN, patch=('bottom',), both=True)

ears_orcish = Part('C3_Ears_Orcish', 'C3_Skin', True)
o0 = Vector((EAR_X, 0.06, 3.80)); od = Vector((0.62, 0.72, 0.30)).normalized()
ears_orcish.block('ear', 'Neck', (2, 5, 5), EAR_X, 0.05, 3.72, ch=SKIN, patch=('right', 'bottom'), both=True)
ears_orcish.along('ear_long', None, (2, 5), 0, 5, path=(o0, o0 + od), weights='Neck', ch=SKIN, patch=('bottom',), both=True)
ears_orcish.along('ear_tip', None, (1, 3), 4, 3, path=(o0, o0 + od), weights='Neck', ch=SKIN, patch=('bottom',), both=True)

horns = Part('C3_Horns_Dragonling', 'C3_Horns')
HORN = [Vector(p) for p in ((0.155, -0.115, HEAD_TOP - 0.17), (0.215, -0.15, HEAD_TOP + 0.06), (0.265, -0.09, HEAD_TOP + 0.21),
	(0.29, 0.03, HEAD_TOP + 0.28), (0.295, 0.15, HEAD_TOP + 0.31))]
for i, w in enumerate((5, 4, 3, 2)):
	n = round((HORN[i + 1] - HORN[i]).length * D)
	horns.along('horn%d' % i, None, (w, w), -0.5 if i else 0, n + 1, path=(HORN[i], HORN[i + 1]), weights='Neck', both=True)

# ============================================================ hair
def fringe(p, columns, tip=0.72):
	"""Strands over the forehead: (left edge, width, height of the tip, how far out), in pixels. tip: width of the tips."""
	for x, w, z, out in columns:
		h = 20.2 - z
		p.add('fringe', 'Neck', (w, 2.6, h), ((x + w / 2) * P, HEAD_FRONT + (0.9 - out) * P, HEAD_Z + (z + h / 2) * P), low=(w * tip, 1.6))

def lock(p, tag, x, levels):
	"""A hanging lock on each side: (height, width, depth, y, weights) from the top down, in pixels."""
	rings = [Ring(HEAD_Z + z * P, w, d, weights, x + dx, HEAD_Y + y * P) for z, w, d, dx, y, weights in levels]
	p.chain((tag,) * (len(rings) - 1), rings, start='patch', end='paint')

def cap(p):
	"""The hair around the top of the head. Its hem is higher over the forehead than at the back."""
	skull(p, ('hair_top', 'hair_crown', 'hair_cap'), (HEAD[0].grown(1.0, 1.2), HEAD[1].grown(1.3, 0.8), HEAD[2].grown(1.3).but(z=19.2), head_at(17.0).grown(1.3).but(z=18.2, zb=14.5)))

LOOSE_HAIR = {'Neck': 0.5, 'UpperTorso': 0.5}
hair_s = Part('C3_Hair_Short_SidePart', 'C3_Hair_Short_SidePart')
cap(hair_s)
hair_s.add('hair_tuft', 'Neck', (7.6, 9.5, 2), (-2.6 * P, HEAD_Y, HEAD_Z + 25.2 * P), low=(9.6, 12.4), patch=('bottom',))		# the parting is the gap between the tufts
hair_s.add('hair_tuft', 'Neck', (3.2, 8.5, 1.6), (4.6 * P, HEAD_Y, HEAD_Z + 25.0 * P), low=(4.4, 11.4), patch=('bottom',))
skull(hair_s, ('hair_back', 'hair_back', 'hair_nape'), [head_at(z).grown(e).but(f=2.4, cf=0) for z, e in ((16.0, 1.1), (9.0, 1.1), (5.6, 1.2), (3.4, 0.6))], top='patch', patch=('front',))
lock(hair_s, 'hair_side', 10.8, ((18.4, 1.8, 10.4, -0.1, -2.0, 'Neck'), (11.6, 1.6, 6.0, 0, -0.4, 'Neck')))
fringe(hair_s, ((-8.8, 4.5, 15.9, 1.6), (-4.3, 4.0, 16.4, 1.9), (-0.3, 3.6, 16.8, 1.5), (3.3, 2.9, 17.1, 1.8), (6.2, 2.6, 16.5, 1.4)), 0.8)

hair_l = Part('C3_Hair_Long_Straight', 'C3_Hair_Long_Straight')
cap(hair_l)
hair_l.add('hair_tuft', 'Neck', (4.6, 9.5, 1.8), (3.5 * P, HEAD_Y, HEAD_Z + 25.1 * P), low=(6.2, 12.4), patch=('bottom',), both=True)
skull(hair_l, ('hair_back', 'hair_back', 'hair_back', 'hair_back_low'), (head_at(16.0).grown(1.0).but(f=5, cf=0), Level(7, 7, 12.4, 8.4, 5.6, 11.8, 0, 3), Level(0, 0, 13.6, 8.6, 6.0, 12.2, 0, 3),
	Level(-4, -4, 11.4, 7.4, 6.4, 11.4, 0, 2.6), Level(-16, -16, 7.8, 4.8, 7.2, 9.8, 0, 1.2, weights=LOOSE_HAIR)), top='patch')
# The sides go over the ears, from inside the cap to behind the front lock, flare out towards the chin and curl in at the tips
lock(hair_l, 'hair_side', 11.4, ((18.4, 2.8, 15, -0.9, -0.2, 'Neck'), (12, 4.0, 15.4, 0, -0.2, 'Neck'), (5, 4.6, 15.6, 0.5, -0.2, 'Neck'), (0.6, 6.0, 16.0, 1.4, -0.1, 'Neck'), (-2, 4.2, 14.4, 0.4, 0.1, 'Neck')))
lock(hair_l, 'hair_lock', 10.2, ((19.0, 2.4, 3.6, -0.8, -8.2, 'Neck'), (10, 3.2, 3.8, 0, -8.3, 'Neck'), (3, 4.0, 3.8, 0.5, -8.3, 'Neck'), (-0.6, 3.8, 3.2, 1.2, -7.8, 'Neck')))
fringe(hair_l, ((-8.6, 4.0, 15.9, 1.3), (-4.6, 3.6, 16.2, 1.7), (-1.0, 2.0, 16.4, 1.4), (1.0, 3.6, 16.2, 1.6), (4.6, 4.0, 15.9, 1.3)), 0.92)

# ============================================================ class clothes
# One file per skill in class_clothes/, which adds its parts to CLASS_CLOTHES as (part, preview colour). _garments.py is read first
CLASS_CLOTHES = []
for path in sorted(glob.glob(os.path.join(HERE, 'class_clothes', '*.py'))):
	with open(path, encoding='utf-8') as f: exec(compile(f.read(), path, 'exec'), globals())

PARTS = [head, torso, legs, feet, top, pants, boots, ears, ears_elven, ears_orcish, horns, hair_s, hair_l] + [p for p, _ in CLASS_CLOTHES]
GENERATED = ['C3_Face'] + [p.name for p in PARTS]

guard()
BACKUP = os.path.join(tempfile.gettempdir(), 'character_backups', time.strftime('Characters_%Y%m%d_%H%M%S.blend'))
os.makedirs(os.path.dirname(BACKUP), exist_ok=True); shutil.copy2(BLEND, BACKUP)
print('[C3] backup: %s' % BACKUP)

for name in GENERATED:
	ob = bpy.data.objects.get(name)
	if ob is None: continue
	me, mats = ob.data, [m for m in ob.data.materials if m]
	bpy.data.objects.remove(ob)
	if me.users == 0: bpy.data.meshes.remove(me)
	for m in mats:
		if m.name.startswith('C3_') and m.users == (1 if m.use_fake_user else 0): bpy.data.materials.remove(m)
for m in [m for m in bpy.data.materials if m.name.startswith('C3_Face_')]: bpy.data.materials.remove(m)
for im in [i for i in bpy.data.images if i.name.startswith('C3_Face_') and i.users == 0]: bpy.data.images.remove(im)
BY_TEXTURE = {}
for p in PARTS: BY_TEXTURE.setdefault(p.texture, []).append(p)

# ============================================================ texture layout
class Island:
	def __init__(s, w, h): s.w, s.h, s.x, s.y = w, h, 0, 0

def pack(islands, gap):
	occ = np.zeros((TEX, TEX), dtype=bool); used = 0
	for isl in sorted(islands, key=lambda i: (-i.h, -i.w)):
		w, h = min(isl.w + gap, TEX), min(isl.h + gap, TEX)
		S = np.zeros((TEX + 1, TEX + 1), dtype=np.int32); S[1:, 1:] = occ.astype(np.int32).cumsum(0).cumsum(1)
		free = np.argwhere(S[h:, w:] - S[:-h, w:] - S[h:, :-w] + S[:-h, :-w] == 0)
		if not len(free): return None
		isl.y, isl.x = (int(c) for c in free[0]); occ[isl.y:isl.y + h, isl.x:isl.x + w] = True; used = max(used, isl.y + isl.h)
	return used

def lay_out(texture, parts):
	"""Clothes and hair: the four sides of a box are one strip, unmirrored. Skin (compact): both arms and both legs share their
	pixels, and so do the two sides of the boxes in the middle of the body. Faces in 'patch' (box ends that are buried
	in the next box) all use one plain square."""
	islands, patches = [], {}
	for part in parts:
		for b in part.boxes:
			if b.mirror and part.compact: b.isl = b.twin.isl; continue
			for f in b.patch: patches.setdefault(b.ch, []).append((b, f))
			sides = [f for f in FACES[:4] if f not in b.patch and f not in b.skip]
			if part.compact:
				central = abs(b.c.x) < 1e-6
				for f in sides:
					if f == 'right' and central and 'left' in b.isl: b.isl[f] = (b.isl['left'][0], 0, True); continue
					if f == 'left' and central and 'right' in b.isl: b.isl[f] = (b.isl['right'][0], 0, True); continue
					i = Island(*b.dims(f)); islands.append(i); b.isl[f] = (i, 0, False)
			elif sides:
				i = Island(sum(b.dims(f)[0] for f in sides), max(b.dims(f)[1] for f in sides)); islands.append(i); u = 0
				for f in sides: b.isl[f] = (i, u, False); u += b.dims(f)[0]
			for f in ENDS:
				if f not in b.patch and f not in b.skip: i = Island(*b.dims(f)); islands.append(i); b.isl[f] = (i, 0, False)
	for ch, faces in patches.items():
		i = Island(max(b.dims(f)[0] for b, f in faces), max(b.dims(f)[1] for b, f in faces)); i.patch = ch; islands.append(i)
		for b, f in faces: b.isl[f] = (i, 0, False)
	for gap in (1, 0):
		used = pack(islands, gap)
		if used is not None: break
	if used is None: raise SystemExit('[C3] %s does not fit in %d px (%d px of islands)' % (texture, TEX, sum(i.w * i.h for i in islands)))
	print('[C3] %-26s %3d islands, %3d of %d rows, %d px apart' % (texture, len(islands), used, TEX, gap))
	return islands

def face_uv(b, face, u, v):
	i, off, flip = b.isl[face]
	if flip: u = b.dims(face)[0] - u
	return ((i.x + off + u), (i.y + v))

# ============================================================ painting
def noise(*k):
	h = 2166136261
	for x in k: h = ((h ^ (int(x) & 0xffffffff)) * 16777619) & 0xffffffff
	h ^= h >> 13; h = (h * 1274126177) & 0xffffffff
	return ((h ^ (h >> 16)) & 0xffff) / 65535.0

def seed(s): return int(hashlib.md5(s.encode()).hexdigest()[:6], 16)

DIRS = []
for k in range(40):			# directions over a hemisphere, denser around the normal
	r, a = math.sqrt((k + 0.5) / 40), k * 2.39996
	DIRS.append((r * math.cos(a), r * math.sin(a), math.sqrt(max(0.0, 1 - r * r))))
DIRS = np.array(DIRS)

def occlusion(pts, nrm, boxes, reach=0.34):
	"""How open the surface is at each point (1 = nothing near, 0 = buried), from the boxes around it."""
	C = np.array([(-b.c.x if b.mirror else b.c.x, b.c.y, b.c.z) for b in boxes])
	A = np.array([[[(-a.x if b.mirror else a.x), a.y, a.z] for a in b.ax] for b in boxes])
	H = np.array([b.half() for b in boxes]) * P - 1e-4
	open_, buried = np.ones(len(pts)), np.zeros(len(pts), dtype=bool)
	for s in range(0, len(pts), 1024):
		p, n = pts[s:s + 1024], nrm[s:s + 1024]
		t = np.where(np.abs(n[:, 2:3]) < 0.9, np.array([[0, 0, 1.0]]), np.array([[1.0, 0, 0]]))
		x = np.cross(t, n); x /= np.linalg.norm(x, axis=1, keepdims=True); y = np.cross(n, x)
		d = DIRS[None, :, 0:1] * x[:, None] + DIRS[None, :, 1:2] * y[:, None] + DIRS[None, :, 2:3] * n[:, None]
		o = np.einsum('bij,pbj->pbi', A, (p + n * 0.004)[:, None] - C[None])
		buried[s:s + 1024] = (np.abs(o) < H[None]).all(2).any(1)
		q = np.einsum('bij,pkj->pkbi', A, d); q = np.where(np.abs(q) < 1e-9, 1e-9, q)
		t0, t1 = (-H - o)[:, None] / q, (H - o)[:, None] / q
		near, far = np.minimum(t0, t1).max(3), np.maximum(t0, t1).min(3)
		hit = np.where((near < far) & (far > 0), np.maximum(near, 0), 9.0).min(2)
		open_[s:s + 1024] = np.clip(hit / reach, 0, 1).mean(1)
	return open_, buried

STEPS = 24					# shades are rounded to steps, so gradients look painted and not smooth
CREASE = 0.42				# how closed in a spot must be (0 = buried, 1 = open) before it gets a shadow

def fold(b, face, i, j):
	"""Short, slightly curved creases across the cloth, broken up so they never make a full stripe."""
	k = seed(b.tag) % 97; w = b.dims(face)[0]
	row = j + round(1.4 * math.sin((i + k) * 0.55))
	return (row + k) % 4 == 0 and noise(k, FACES.index(face), row, (i + k) // max(4, w // 2)) > 0.42

def shade(b, face, i, j, W, H):
	"""Hand-placed detail: a perceived brightness for pixel i (from the left), j (from the top) of a W x H face."""
	t = b.tag; s = 1.0; n = noise(seed(t), FACES.index(face), i, j)
	side = face in ('left', 'right'); wall = face in FACES[:4]
	mid = abs(i + 0.5 - W / 2)
	seam = i if face == 'front' else W - 1 - i			# pixels from the body's middle, on blocks split into two legs
	# outer = distance in pixels from the outer (little finger, outer leg) edge isn't needed: both sides are symmetric
	if b.ch == SKIN:
		if t == 'nose': s *= 0.80 if face == 'bottom' else (0.88 if face == 'front' and j == H - 1 else 1.0)
		elif t == 'chest':
			if face == 'front' and j == 0 and 2 <= mid < 6: s *= 0.93							# collarbones
			if face == 'back' and mid < 1: s *= 0.95											# spine
		elif t in ('ribs', 'waist'):
			if face == 'back' and mid < 1: s *= 0.95
		elif t == 'belly':
			if face == 'front' and j == 4 and mid < 1: s *= 0.80								# navel
		elif t in ('mitten', 'mitten_tip') and side and i in (1, W - 2): s *= 0.86		# lines between the fingers
		elif t in ('mitten', 'mitten_tip') and face == 'bottom' and j in (1, H - 2): s *= 0.86
		elif t[:3] == 'toe' and ((face == 'left' and t != 'toe3') or (face == 'right' and t != 'toe0')): s *= 0.80	# between the toes
		elif t in ('ear', 'ear_long') and face in ('left', 'front') and 0 < i < W - 1 and 0 < j < H - 1: s *= 0.80
		return s
	if t.startswith('hair') or t == 'fringe':
		if not wall: return 0.90 if face == 'top' and noise(seed(t), i, 9) < 0.28 else 1.0
		run = i + (1 if noise(seed(t), i, j // 5) > 0.75 else 0)								# strands that shift now and then
		c = noise(seed(t), FACES.index(face), run)
		s = 0.80 if c < 0.15 else (0.90 if c < 0.36 else 1.0)
		if j >= H - 1 - (run % 2): s *= 0.88													# darker tips
		return s
	if t.startswith('horn'):
		ring = (j + int(t[-1])) % 3
		return 1.0 if ring else 0.74
	# ---- cloth and leather
	if n > 0.975: s *= 0.94								# a few loose threads and scuffs, never an even noise
	elif n < 0.015: s *= 1.04
	if t in ('waistband', 'trouser_cuff', 'collar', 'glove_cuff', 'roll') and wall and H > 1:
		s *= 1.02
		if j == 0: s *= 1.05
		if j == H - 1: s *= 0.82
		if t != 'roll' and j == H - 2 and i % 3 != 2: s *= 0.80								# stitching
	if t == 'collar':
		if face == 'front' and mid < 1: s *= 0.62
	elif t == 'shirt':
		if face == 'front' and mid < 1: s *= 0.74												# laced neck opening
		if face == 'front' and j in (1, 4) and 1 <= mid < 3: s *= 0.70
		if side and i == W // 2: s *= 0.88
	elif t == 'shirt_ribs' and wall:
		if face == 'front' and mid < 1: s *= 0.74 if j < 2 else 0.90							# the opening ends in a seam
		if side and i == W // 2: s *= 0.88
	elif t == 'shirt_waist' and wall:
		if fold(b, face, i, j): s *= 0.88														# folds pulled to the middle
		if face == 'front' and mid < 1: s *= 0.90
		if side and i == W // 2: s *= 0.88
	elif t in ('shirt_low', 'shirt_hem') and wall:
		if face == 'front' and mid < 1: s *= 0.90
		if (i + (j // 4)) % 6 == 0 and (t == 'shirt_hem' or j > 2) and (t == 'shirt_low' or j < H - 3): s *= 0.90
		if side and i == W // 2: s *= 0.88
		if t == 'shirt_hem' and j == H - 1: s *= 0.82
		if t == 'shirt_hem' and j == H - 3 and i % 3 != 2: s *= 0.80
	elif t == 'sleeve' and wall:
		if j > 7 and fold(b, face, i, j): s *= 0.86			# folds above the elbow
		if j == 1: s *= 0.86								# shoulder seam
	elif t == 'sleeve_low' and wall:
		if j < 8 and fold(b, face, i, j): s *= 0.86
		if face == 'back' and i == W // 2: s *= 0.88
	elif t in ('palm', 'palm_index', 'mitten', 'mitten_tip', 'index', 'index_tip', 'thumb', 'thumb_base', 'glove_wrist'):
		if t in ('mitten', 'mitten_tip') and side and i in (1, W - 2): s *= 0.76
		if t in ('mitten_tip', 'index_tip', 'thumb') and wall and j >= H - 1: s *= 0.86
		if t == 'glove_wrist' and wall and j % 2: s *= 0.86
	elif t == 'seat' and wall:
		if face in ('front', 'back') and seam == 0: s *= 0.80
		if face == 'front' and seam >= 5 and j == 1 + int((seam - 5) * 0.6): s *= 0.70				# pocket openings
	elif t == 'waistband' and wall:
		if face == 'front' and seam == 0: s *= 0.60
		elif i % 6 == 3: s *= 1.10																# loops
	elif t == 'trouser' and wall:
		if face == 'left' and i == W // 2: s *= 0.84
		if face == 'left' and i == W // 2 + 1 and j % 3 != 0: s *= 0.90
	elif t == 'trouser_mid' and wall:
		if face == 'left' and i == W // 2: s *= 0.84
		if face != 'left' and fold(b, face, i, j): s *= 0.86									# folds above the knee
	elif t == 'trouser_low' and wall:
		if face == 'left' and i == W // 2: s *= 0.84
		if face == 'front' and 1 <= j <= 7 and 1 <= i <= W - 2:									# knee patch
			s *= 1.05
			if (j in (1, 7) or i in (1, W - 2)): s *= 0.76 if (i + j) % 2 else 0.90
		if j > H - 9 and (j * 2 + i) % 7 < 2: s *= 0.88
	elif t in ('sole', 'sole_front'): s *= 0.55 if wall else 1.0
	elif t == 'boot_front' and face == 'top' and abs(mid) < 2: s *= 0.62 if j % 2 else 0.95		# laces over the instep
	elif t == 'boot':
		if wall and j == H - 1: s *= 0.80
		if side and i == W // 2 + 1: s *= 0.80
	elif t == 'toe_cap':
		if face == 'top' and j == 0: s *= 0.70
		if face == 'top' and 1 < j < 4 and 2 < i < W - 3: s *= 1.08
		if face in ('left', 'right') and j == H - 1: s *= 0.8
	elif t in ('shaft', 'shaft_low') and wall:
		if face == 'front' and mid < 2: s *= 0.62 if j % 2 else 0.95
		elif face == 'front' and mid < 3: s *= 0.84
		if face == 'back' and mid < 1: s *= 0.80
		if side and (j + i // 3) % 6 == 0: s *= 0.88
	return s

# The BodyShape slider slides these boxes along their neighbours, so the pixels under them can show: they aren't shaded by them
SLIDES_ON = {'chest': ('bust',), 'ribs': ('bust',), 'shirt': ('shirt_bust',), 'shirt_ribs': ('shirt_bust',)}

def paint(texture, parts, islands):
	near = [b for p in parts for b in p.boxes]
	if texture != 'C3_Skin': near = near + [b for b in head.boxes]								# the head shades collars and hair
	if texture == 'C3_Skin': near = [b for p in (head, torso, legs, feet) for b in p.boxes]
	img = np.zeros((TEX, TEX, 4), dtype=np.float32); img[..., 3] = 1.0
	base = SKIN if texture == 'C3_Skin' else PRIMARY
	img[..., base] = 1.0																		# pixels no face uses
	for i in islands:
		if hasattr(i, 'patch'): img[i.y:i.y + i.h, i.x:i.x + i.w, :3] = 0; img[i.y:i.y + i.h, i.x:i.x + i.w, i.patch] = 1.0
	px, pts, nrm = [], [], []
	done = set()
	for part in parts:
		for b in part.boxes:
			for f in FACES:
				if f in b.patch or f in b.skip: continue
				isl, off, flip = b.isl[f]
				if (id(isl), off) in done: continue
				done.add((id(isl), off))
				W, H = b.dims(f); n = b.normal(f)
				for j in range(H):
					for i in range(W):
						x, y = face_uv(b, f, i + 0.5, j + 0.5)
						px.append((int(y), int(x), b, f, i, H - 1 - j, W, H, part.shade or shade)); pts.append(b.at(f, i + 0.5, j + 0.5)); nrm.append(n)
	pts, nrm, tags = np.array(pts), np.array(nrm), np.array([q[2].tag for q in px])
	open_, buried = np.ones(len(px)), np.zeros(len(px), dtype=bool)
	for skip in {SLIDES_ON.get(t, ()) for t in tags}:
		k = np.array([SLIDES_ON.get(t, ()) == skip for t in tags])
		open_[k], buried[k] = occlusion(pts[k], nrm[k], [b for b in near if b.tag not in skip])
	for (y, x, b, f, i, j, W, H, painter), o, bur in zip(px, open_, buried):
		s = painter(b, f, i, j, W, H); ch = b.ch
		if isinstance(s, tuple): s, ch = s				# a patch of another colour, such as leather on a knee
		if not bur and o < CREASE: s *= 1.0 - 0.30 * (CREASE - o) / CREASE						# buried pixels stay plain: they show when a joint bends
		s = round(min(max(s, 0.25), 1.0) * STEPS) / STEPS
		img[y, x, :3] = 0; img[y, x, ch] = s ** 2.2
	os.makedirs(TEX_DIR, exist_ok=True)
	im = bpy.data.images.new(texture, width=TEX, height=TEX, alpha=True); im.colorspace_settings.name = 'Non-Color'
	im.pixels.foreach_set(img.reshape(-1)); im.filepath_raw = tex_path(texture); im.file_format = 'PNG'; im.save()
	bpy.data.images.remove(im)

# ============================================================ preview materials (the game never uses them)
COLOURS = {'Skin': (0.58, 0.30, 0.18, 1), 'Primary': (0.13, 0.20, 0.33, 1), 'Secondary': (0.16, 0.075, 0.035, 1),
	'Hair': (0.115, 0.048, 0.02, 1), 'Eyes': (0.05, 0.19, 0.42, 1), 'Horn': (0.0056, 0.0056, 0.0056, 1), 'Pants': (0.19, 0.125, 0.075, 1),
	'Boots': (0.10, 0.05, 0.028, 1), 'Lips': (0.42, 0.13, 0.11, 1)}

def load_image(name):
	im = bpy.data.images.load(tex_path(name), check_existing=True); im.colorspace_settings.name = 'Non-Color'
	return im

def new_material(name):
	m = bpy.data.materials.new(name); m.use_nodes = True; nt = m.node_tree; nt.nodes.clear()
	out, bsdf = nt.nodes.new('ShaderNodeOutputMaterial'), nt.nodes.new('ShaderNodeBsdfDiffuse')
	nt.links.new(bsdf.outputs[0], out.inputs[0]); out.location = (600, 0); bsdf.location = (400, 0)
	m.use_backface_culling = True
	return m, nt, bsdf

def rgb(nt, label, colour, y):
	n = nt.nodes.new('ShaderNodeRGB'); n.name = n.label = label; n.outputs[0].default_value = colour; n.location = (-500, y); return n

def texture_node(nt, name):
	t = nt.nodes.new('ShaderNodeTexImage'); t.image = load_image(name); t.interpolation = 'Closest'; t.extension = 'EXTEND'; t.location = (-800, 0); return t

def mask_material(name, texture, primary, secondary='Secondary'):
	"""R x skin + G x primary + B x secondary, as in CharacterMask.hlsl. Change the colours in its RGB nodes."""
	m, nt, bsdf = new_material(name); tex = texture_node(nt, texture)
	sep = nt.nodes.new('ShaderNodeSeparateColor'); sep.location = (-500, 0); nt.links.new(tex.outputs[0], sep.inputs[0]); total = None
	for k, (label, c) in enumerate((('Skin', 'Skin'), ('Primary', primary), ('Secondary', secondary))):
		mul = nt.nodes.new('ShaderNodeVectorMath'); mul.operation = 'SCALE'; mul.location = (-250, -200 * k)
		nt.links.new(rgb(nt, label, COLOURS[c], -200 - 200 * k).outputs[0], mul.inputs[0]); nt.links.new(sep.outputs[k], mul.inputs['Scale'])
		if total is None: total = mul.outputs[0]
		else:
			add = nt.nodes.new('ShaderNodeVectorMath'); add.location = (0, -200 * k)
			nt.links.new(total, add.inputs[0]); nt.links.new(mul.outputs[0], add.inputs[1]); total = add.outputs[0]
	nt.links.new(total, bsdf.inputs[0])
	return m

def face_material(name, strip, frames):
	"""The face code of the Face shader (FaceMask), as a node group taken from Goblin.blend. Shows the strip's first frame."""
	if 'FaceMask' not in bpy.data.node_groups:
		with bpy.data.libraries.load(GOBLIN, link=False) as (src, dst): dst.node_groups = ['FaceMask']
	m, nt, bsdf = new_material(name); tex = texture_node(nt, strip)
	uv = nt.nodes.new('ShaderNodeUVMap'); uv.uv_map = 'UVMap'; uv.location = (-1200, 0)
	mp = nt.nodes.new('ShaderNodeMapping'); mp.inputs['Scale'].default_value = (1 / frames, 1, 1); mp.location = (-1000, 0)
	nt.links.new(uv.outputs[0], mp.inputs[0]); nt.links.new(mp.outputs[0], tex.inputs[0])
	g = nt.nodes.new('ShaderNodeGroup'); g.node_tree = bpy.data.node_groups['FaceMask']; g.location = (0, 0)
	nt.links.new(tex.outputs[0], g.inputs['Texel']); nt.links.new(tex.outputs[1], g.inputs['Alpha'])
	for k, (label, c) in enumerate((('Skin', 'Skin'), ('Eyes', 'Eyes'), ('Secondary', 'Lips'), ('Hair', 'Hair'))):
		nt.links.new(rgb(nt, label, COLOURS[c], -200 - 200 * k).outputs[0], g.inputs[label])
	nt.links.new(g.outputs[0], bsdf.inputs[0]); m.use_fake_user = True
	return m

# ============================================================ objects
def new_object(name, verts, faces, uvs, weights, texture, material, collection):
	me = bpy.data.meshes.new(name); me.from_pydata([tuple(v) for v in verts], [], faces); me.update()
	layer = me.uv_layers.new(name='UVMap')
	for poly, fuv in zip(me.polygons, uvs):
		poly.use_smooth = False
		for l, c in zip(poly.loop_indices, fuv): layer.data[l].uv = c
	ob = bpy.data.objects.new(name, me); collection.objects.link(ob); ob.parent = arm
	for bone in sorted({b for w in weights for b in w}): ob.vertex_groups.new(name=bone)
	for i, w in enumerate(weights):
		for bone, x in w.items(): ob.vertex_groups[bone].add([i], x, 'REPLACE')
	ob.modifiers.new('Armature', 'ARMATURE').object = arm
	me.materials.append(material)
	me['c3_hash'] = geo_hash(me)
	if texture: me['c3_texture'] = texture; me['c3_tex_hash'] = file_hash(tex_path(texture))
	return ob

LOOSE = ('bust', 'shirt_bust')		# blocks inside another one, joined to nothing
def build(part, material, collection):
	verts, faces, uvs, weights, box, index = [], [], [], [], [], {}
	def vertex(p, w):
		key = (tuple(round(c, 5) + 0.0 for c in p), tuple(sorted(w.items())))
		if key not in index: index[key] = len(verts); verts.append(p); weights.append(w)
		return index[key]
	for p, w in part.points: vertex(p, w)
	made = []
	for n, b in enumerate(part.boxes):
		at = {k: vertex(b.place(p), b.weights[k]) for k, p in b.corners.items()}
		for f in FACES:
			if f not in b.skip: made.append((n, b, f, [at[k] for k in FACE_CORNERS[f]], b.corner_pixels(f)))
	linked = {i for _, b, _, idx, _ in made for i in idx if b.tag not in LOOSE} | set(range(len(part.points)))
	for n, b, f, idx, px in made:
		loop, fuv = [], []
		for k in range(4):
			a, c = verts[idx[k]], verts[idx[(k + 1) % 4]]; e = c - a; on = [(0.0, idx[k])]
			if e.length < 1e-6: continue															# an edge of no length: the face is a triangle
			if b.tag not in LOOSE:
				for v in linked:																	# a neighbour's corner on this edge joins the polygon
					t = (verts[v] - a).dot(e) / e.length_squared
					if 1e-3 < t < 1 - 1e-3 and (a + e * t - verts[v]).length < 1e-4: on.append((t, v))
			for t, v in sorted(on):
				x, y = face_uv(b, f, *(px[k][m] + (px[(k + 1) % 4][m] - px[k][m]) * t for m in (0, 1)))
				loop.append(v); fuv.append((x / TEX, y / TEX))
		if b.mirror: loop.reverse(); fuv.reverse()
		faces.append(loop); uvs.append(fuv); box.append(n)
	ob = new_object(part.name, verts, faces, uvs, weights, part.texture, material, collection)
	if part.hairline is not None: add_hairline(ob, part.hairline)
	ob.data.attributes.new('c3_box', 'INT', 'FACE').data.foreach_set('value', box + ([-1] if part.hairline is not None else []))		# which faces make a box, for check_characters.py
	return ob

def add_hairline(ob, z):
	"""A hat's last submesh: a level plane, with the last 4 vertices of the mesh. The game flattens the hair over it and drops it."""
	import bmesh
	me = ob.data; slot = bpy.data.materials.get('C3_Hairline') or bpy.data.materials.new('C3_Hairline'); me.materials.append(slot)
	bm = bmesh.new(); bm.from_mesh(me); deform, uv = bm.verts.layers.deform.active, bm.loops.layers.uv.active
	vs = [bm.verts.new((x * 9 * P, HEAD_Y + y * 9 * P, z)) for x, y in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
	for v in vs: v[deform][ob.vertex_groups['Neck'].index] = 1.0
	f = bm.faces.new(vs); f.material_index = 1
	for l, c in zip(f.loops, ((0, 0), (18, 0), (18, 18), (0, 18))): l[uv].uv = (c[0] / TEX, c[1] / TEX)
	bm.to_mesh(me); bm.free(); me['c3_hash'] = geo_hash(me)

def collection(name, parent=None):
	c = bpy.data.collections.get(name)
	if c is None: c = bpy.data.collections.new(name); (parent or scene.collection).children.link(c)
	return c

for texture, parts in BY_TEXTURE.items(): paint(texture, parts, lay_out(texture, parts))

C_BODY, C_BARE = collection('Body'), collection('Body_Unclothed')
C_CLOTHES, C_ADDONS, C_HAIR = collection('Clothes'), collection('Addons'), collection('Hair')
C_SHORT, C_LONG = collection('Hair_Short', C_HAIR), collection('Hair_Long', C_HAIR)
skin = mask_material('C3_Skin', 'C3_Skin', 'Primary')
for part, col, mat in ((head, C_BODY, skin), (torso, C_BARE, skin), (legs, C_BARE, skin), (feet, C_BARE, skin),
		(top, C_CLOTHES, mask_material('C3_Top_Gloves', 'C3_Top_Gloves', 'Primary')),
		(pants, C_CLOTHES, mask_material('C3_Pants_Simple', 'C3_Pants_Simple', 'Pants')),
		(boots, C_CLOTHES, mask_material('C3_Boots_Simple', 'C3_Boots_Simple', 'Boots')),
		(ears, C_ADDONS, skin), (ears_elven, C_ADDONS, skin), (ears_orcish, C_ADDONS, skin),
		(horns, C_ADDONS, mask_material('C3_Horns_Dragonling', 'C3_Horns', 'Horn')),
		(hair_s, C_SHORT, mask_material('C3_Hair_Short_SidePart', 'C3_Hair_Short_SidePart', 'Hair')),
		(hair_l, C_LONG, mask_material('C3_Hair_Long_Straight', 'C3_Hair_Long_Straight', 'Hair'))):
	build(part, mat, col)

C_CLASS = collection('Class_Clothes', C_CLOTHES)
for part, colour in CLASS_CLOTHES: build(part, mask_material(part.name, part.texture, colour), C_CLASS)

# The face: a flat piece over the head's front, with the same outline. It shows the 100 x 100 px of a 128 px frame that hold the
# features (from 14 px in, 2 px down), 5 of them per body pixel, and the skin under them down to the chin.
FACE_LEVELS = HEAD[5:1:-1]		# from the chin up to the forehead
FACE_UP = 0.4					# how much higher the features sit on the head, in body pixels
outline = [(l.c, l.z) for l in FACE_LEVELS] + [(-l.c, l.z) for l in reversed(FACE_LEVELS)]
new_object('C3_Face', [(x * P, HEAD_FRONT - 0.006, HEAD_Z + z * P) for x, z in outline], [tuple(range(len(outline)))],
	[[((64 + 5 * x) / 128, (26 + 5 * (z - FACE_UP)) / 128) for x, z in outline]], [{'Neck': 1.0}] * len(outline), None, face_material('C3_Face_Gentle', 'C3_Face_Gentle', 2), C_BODY)
for n in ('Cheerful', 'Stern', 'Weary'): face_material('C3_Face_' + n, 'C3_Face_' + n, 2)		# to try on C3_Face; painted by paint_faces.py

def hide_alternatives():
	"""Models that would overlap the default outfit start hidden with the Outliner's eye (never 'Disable in Viewports',
	whose icon Blender doesn't show by default, so its objects look greyed out with no way back)."""
	layers = bpy.context.view_layer.layer_collection.children
	bpy.context.view_layer.update()
	for n in ('C3_Ears_Elven', 'C3_Ears_Orcish', 'C3_Horns_Dragonling'): bpy.data.objects[n].hide_set(True)
	layers['Body_Unclothed'].hide_viewport = True
	layers['Hair'].children['Hair_Long'].hide_viewport = True
	layers['Clothes'].children['Class_Clothes'].hide_viewport = True
hide_alternatives()

for im in bpy.data.images:
	if im.filepath and not im.filepath.startswith('//'): im.filepath = bpy.path.relpath(im.filepath, start=os.path.dirname(BLEND))
for lib in list(bpy.data.libraries): bpy.data.libraries.remove(lib)
for a in bpy.data.actions: a.use_fake_user = True
scene.frame_set(0)
bpy.context.preferences.filepaths.save_version = 0
bpy.ops.wm.save_as_mainfile(filepath=BLEND, relative_remap=False)
for ob in sorted((o for o in bpy.data.objects if o.type == 'MESH'), key=lambda o: o.name):
	print('[C3] %-26s %3d vertices, %4d triangles' % (ob.name, len(ob.data.vertices), sum(len(p.vertices) - 2 for p in ob.data.polygons)))
print('[C3] saved %s with %d actions' % (BLEND, len(bpy.data.actions)))
