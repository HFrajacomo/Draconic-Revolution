"""
Re-applies the weight painting of the hands in Assets/BlenderFiles/Characters.blend, in place, keeping the mesh as it is.
The hands are part of C2_Torso: a hand vertex is any vertex past the wrist ring (the end of the LowerArm bone), close to
the forearm's axis. Use it after editing the hand geometry by hand:
	"C:\\Program Files\\Blender Foundation\\Blender 5.1\\blender.exe" -b Assets/BlenderFiles/Characters.blend --python DevScripts/Characters/reweight_hands.py

How it works:
	1. Every hand vertex is classified as palm, index finger, mitten (three fingers) or thumb by its position in that
	   part's bone frame (anisotropic box distance, the closest part wins).
	2. Within its part, the weights follow the bone chain (the same stations build_characters.py uses), interpolated
	   along the part's axis, so edited vertices anywhere along a finger get a smooth gradient.
	3. One light smoothing pass across welded part boundaries (seam vertices excluded).
	4. The wrist ring (the forearm's last ring, and any vertex at the same spot) keeps the forearm's weights.
It also removes body-shape bone weights (Shape_*) from arm and hand vertices, where they never belong.
"""
import bpy, os
from mathutils import Vector

TORSO_OBJ = 'C2_Torso'			# the hands are part of the torso
HAND_REACH = 0.6				# a hand vertex lies at most this far past the wrist along the forearm
HAND_RADIUS = 0.3				# and at most this far from the forearm's axis
FRONT = Vector((0, -1, 0))
SHAPE_LIMITS = {'Shape_Chest': 0.36, 'Shape_Waist': 0.45, 'Shape_Hip': 0.55}	# max |x| where each shape bone may weigh

arm = bpy.data.objects['CharacterArmature']
B = {b.name: (b.head_local.copy(), b.tail_local.copy()) for b in arm.data.bones}

def finalize(w):
	items = sorted(((k, v) for k, v in w.items() if v > 0.02), key=lambda kv: -kv[1])[:4]
	s = sum(v for _, v in items)
	return {k: v / s for k, v in items}

def lerp_w(a, b, t):
	out = {k: v * (1 - t) for k, v in a.items()}
	for k, v in b.items(): out[k] = out.get(k, 0.0) + v * t
	return out

def chain(stations, s):
	"""Piecewise-linear interpolation of weight dicts along a parameter."""
	if s <= stations[0][0]: return dict(stations[0][1])
	for (s0, w0), (s1, w1) in zip(stations, stations[1:]):
		if s <= s1: return lerp_w(w0, w1, (s - s0) / (s1 - s0))
	return dict(stations[-1][1])

def frame(u):
	u = u.normalized(); f = (FRONT - u * u.dot(FRONT)).normalized(); return u, f, u.cross(f).normalized()

def strip_shape_weights(ob):
	"""Remove Shape_* weights beyond their |x| limits and renormalise. Returns the number of vertices changed."""
	groups = {g.index: g.name for g in ob.vertex_groups}
	changed = 0
	for v in ob.data.vertices:
		x = abs((ob.matrix_world @ v.co).x)
		bad = [g for g in v.groups if any(groups[g.group].startswith(k) and x > lim for k, lim in SHAPE_LIMITS.items())]
		if not bad: continue
		keep = {groups[g.group]: g.weight for g in v.groups if g not in bad and g.weight > 0}
		for g in bad: ob.vertex_groups[groups[g.group]].remove([v.index])
		s = sum(keep.values())
		for name, w in keep.items(): ob.vertex_groups[name].add([v.index], w / s, 'REPLACE')
		changed += 1
	return changed

def parts_for(sfx):
	O, K = B['Hand' + sfx]
	hax, hf, hs = frame(K - O)
	fdir = (B['FingerTips' + sfx][1] - K).normalized()
	ih = B['Index' + sfx][0]
	mb = K - hf * 0.045
	th, tt = B['Thumb' + sfx]
	jh, jt = B['HandJoint' + sfx]
	fl = (B['Fingers' + sfx][1] - B['Fingers' + sfx][0]).length
	il = (B['Index' + sfx][1] - B['Index' + sfx][0]).length
	H, F, FT, I, IT, J, T, LA = ('Hand' + sfx, 'Fingers' + sfx, 'FingerTips' + sfx, 'Index' + sfx, 'IndexTip' + sfx,
		'HandJoint' + sfx, 'Thumb' + sfx, 'LowerArm' + sfx)
	tdir = (tt - th).normalized()
	s_jmid = ((jh + jt) / 2 - th).dot(tdir)
	# name: (origin, axis, s-range, lateral half size, thickness half size, weight stations)
	return {
		'palm': (O, hax, (0.0, (K - O).length), 0.155, 0.082,
			[(0.0, {LA: 0.6, H: 0.4}), (0.07, {H: 1.0})]),
		'index': (ih, fdir, (-0.04, 2 * il + 0.025), 0.047, 0.058,
			[(-0.04, {H: 0.6, I: 0.4}), (0.0, {I: 1.0}), (il, {I: 0.5, IT: 0.5}), (il + 0.09, {IT: 1.0})]),
		'mitten': (mb, fdir, (-0.04, 2 * fl + 0.03), 0.105, 0.062,
			[(-0.04, {H: 0.6, F: 0.4}), (0.0, {F: 1.0}), (fl, {F: 0.5, FT: 0.5}), (fl + 0.09, {FT: 1.0})]),
		'thumb': (th, tdir, (s_jmid - 0.02, (tt - th).length + 0.03), 0.055, 0.055,
			[(s_jmid, {J: 1.0}), (0.0, {J: 0.4, T: 0.6}), (0.11, {T: 1.0})]),
	}

def classify(p, parts):
	best, best_sc, best_s = None, 1e9, 0.0
	for name, (o, u, (s0, s1), hl, ht, _) in parts.items():
		u, f, sd = frame(u)
		d = p - o
		s = d.dot(u)
		sc = max(abs(d.dot(f)) / hl, abs(d.dot(sd)) / ht) + max(0.0, s0 - s, s - s1) / 0.03
		if sc < best_sc: best, best_sc, best_s = name, sc, s
	return best, best_s

# ------------------------------------------------------------ 1. clean the torso, find the hands and the wrist rings
torso = bpy.data.objects[TORSO_OBJ]
fixed_torso = strip_shape_weights(torso)
tgroups = {g.index: g.name for g in torso.vertex_groups}
me = torso.data
P = [torso.matrix_world @ v.co for v in me.vertices]
OLD = [{tgroups[g.group]: g.weight for g in v.groups if g.weight > 0} for v in me.vertices]
nbr = [[] for _ in P]
for e in me.edges:
	a, b = e.vertices; nbr[a].append(b); nbr[b].append(a)

def along_forearm(p, sfx):
	"""(distance past the wrist along the forearm, distance from the forearm's axis)"""
	h, t = B['LowerArm' + sfx]
	ax = (t - h).normalized(); d = p - t; s = d.dot(ax)
	return s, (d - ax * s).length

SIDE, S = [None] * len(P), [0.0] * len(P)
for i, p in enumerate(P):
	sfx = '.L' if p.x > 0 else '.R'
	s, perp = along_forearm(p, sfx)
	if -1e-3 < s < HAND_REACH and perp < HAND_RADIUS: SIDE[i], S[i] = sfx, s
# the wrist ring: on the wrist plane and joined to the forearm; plus any vertex at the same spot (an unwelded hand)
ring = {i for i in range(len(P)) if SIDE[i] and abs(S[i]) <= 1e-3 and any(S[j] < -1e-3 or SIDE[j] is None for j in nbr[i])}
ring_pos = [(P[i], OLD[i]) for i in ring]
seam = set(ring)
W = list(OLD)
for i in range(len(P)):
	if SIDE[i] and abs(S[i]) <= 1e-3 and i not in ring:
		twin = next((w for q, w in ring_pos if (q - P[i]).length < 1e-4), None)
		if twin is not None: W[i] = dict(twin); seam.add(i)
hand = [i for i in range(len(P)) if SIDE[i] and i not in seam]

# ------------------------------------------------------------ 2. procedural hand weights
parts = {'.L': parts_for('.L'), '.R': parts_for('.R')}
region = {}
for i in hand:
	name, s = classify(P[i], parts[SIDE[i]])
	W[i] = chain(parts[SIDE[i]][name][5], s); region[i] = name

# ------------------------------------------------------------ 3. one light smoothing pass (only hand vertices move)
hand_set = set(hand)
smoothed = dict()
for i in hand:
	if not nbr[i]: smoothed[i] = W[i]; continue
	avg = {}
	for j in nbr[i]:
		for k, v in W[j].items(): avg[k] = avg.get(k, 0.0) + v / len(nbr[i])
	smoothed[i] = finalize(lerp_w(W[i], avg, 0.35))
for i in hand: W[i] = smoothed[i]

# ------------------------------------------------------------ 4. write the vertex groups of the hand and wrist vertices
for name in sorted({k for i in hand_set | seam for k in W[i]}):
	if name not in B: raise RuntimeError('unknown bone ' + name)
	if name not in torso.vertex_groups: torso.vertex_groups.new(name=name)
for i in hand_set | seam:
	for name in [torso.vertex_groups[g.group].name for g in me.vertices[i].groups]: torso.vertex_groups[name].remove([i])
	for k, v in W[i].items(): torso.vertex_groups[k].add([i], v, 'REPLACE')
for g in list(torso.vertex_groups):			# drop groups nothing uses any more
	if not any(g.index == x.group for v in me.vertices for x in v.groups): torso.vertex_groups.remove(g)

# ------------------------------------------------------------ report + save
from collections import Counter
over4 = sum(1 for v in me.vertices if sum(1 for g in v.groups if g.weight > 0) > 4)
badsum = sum(1 for v in me.vertices if abs(sum(g.weight for g in v.groups) - 1) > 1e-3)
unweighted = sum(1 for v in me.vertices if not v.groups)
print('[RW] torso vertices cleaned of stray Shape_* weights:', fixed_torso)
print('[RW] hand vertices reweighted: %d (.L %d, .R %d), wrist-ring vertices kept: %d' % (len(hand),
	sum(1 for i in hand if SIDE[i] == '.L'), sum(1 for i in hand if SIDE[i] == '.R'), len(seam)))
print('[RW] regions:', dict(Counter(region.values())))
print('[RW] C2_Torso: >4 influences: %d, bad sums: %d, unweighted: %d' % (over4, badsum, unweighted))
bpy.context.preferences.filepaths.save_version = 0
bpy.ops.wm.save_mainfile()
print('[RW] saved', bpy.data.filepath)
