"""
Cuts shared by the clothes of every skill. build_characters.py runs the files of this folder in order, this one first, with its own names
(Part, Ring, arm_on, foot...), so they aren't scripts to run by themselves.

Every garment ends on the joints of the part it replaces, so any top goes with any legs and boots of the same gender. That also needs common sizes:
	- skirts fit inside SKIRT, and what hangs from a top over the legs goes outside it
	- legs are at most as thick as the shafts of the boots at their height, which always go outside
f is True for the female cut. Heights (z) are in Blender units, and the other sizes in pixels.
"""
def mix(*pairs):
	"""Weights added up by share: the 4 strongest bones, which is what Unity keeps."""
	out = {}
	for w, s in pairs:
		for k, v in dw(w).items(): out[k] = out.get(k, 0) + v * s
	best = sorted(((v, k) for k, v in out.items() if v > 1e-3), reverse=True)[:4]; total = sum(v for v, _ in best)
	return {k: round(v / total, 4) for v, k in best}

def hang(z, w, d, y=None):
	"""Level ring of cloth that hangs over the legs: lower down, each side follows its own leg."""
	s = min(max((2.0 - z) / 0.36, 0), 1)
	return Ring(z, w, d, mix(({'Hips': 0.5, 'Shape_Hip.L': 0.5}, 1 - s), ('UpperLeg.L', s)), y=leg_y(z) * s if y is None else y)

class Cloth:
	"""The surface between the rings of a garment, from the top down, to lay other pieces on it."""
	def __init__(s, *rings): s.rings = rings
	def span(s, z):
		for a, b in zip(s.rings, s.rings[1:]):
			if b.z - 1e-6 <= z <= a.z + 1e-6: return a, b, (a.z - z) / (a.z - b.z)
		raise SystemExit('[C3] no cloth at %.3f' % z)
	def ring(s, z, grow=0.0):
		"""Its outline at a height, grow pixels wider."""
		a, b, t = s.span(z); at = lambda k: getattr(a, k) * (1 - t) + getattr(b, k) * t
		return Ring(z, at('w') + grow, at('d') + grow, mix((a.weights, 1 - t), (b.weights, t)), y=at('y'))
	def at(s, x, z, out=0.0, back=False):
		"""Point on its front or back, x pixels from the middle and out pixels away from it, with its weights."""
		r = s.ring(z); side = min(max((x / 2 if z < 2.45 else x / r.w * 2) / 2 + 0.5, 0), 1)
		return Vector((x * P, r.y + (r.d / 2 + out) * P * (1 if back else -1), z)), mix((r.weights_at(-1), 1 - side), (r.weights_at(1), side))

def columns(r):
	"""A ring cut in a narrow middle and a left side, so each leg pushes its own side of the cloth."""
	def quad(x0, x1): return {(i, j): (Vector((x * P, r.corner(1, j).y, r.z)), r.weights_at(i if x0 < 0 else 1)) for i, x in ((-1, x0), (1, x1)) for j in (-1, 1)}
	return quad(-2, 2), quad(2, r.w / 2)

def tube(p, tags, rings, ch=None, top='skip', bottom='patch'):
	"""Cloth around both legs: a skirt, or the lower part of a shirt."""
	for n, tag in enumerate(tags):
		ends = [(f, how) for f, edge, how in (('top', n == 0, top), ('bottom', n == len(tags) - 1, bottom)) if edge]
		patch = tuple(f for f, how in ends if how == 'patch'); skip = tuple(f for f in ENDS if f not in [e for e, _ in ends] or (f, 'skip') in ends)
		(m0, s0), (m1, s1) = columns(rings[n]), columns(rings[n + 1])
		p.join(tag, m0, m1, ch=ch, patch=patch, skip=skip + ('left', 'right'), both=False)
		p.join(tag, s0, s1, ch=ch, patch=patch, skip=skip + ('right',))

def strap(p, tag, path, w, ch=SECONDARY, both=True, out=0.9, inn=0.5):
	"""Band along a path that starts at the front, as (point, weights, direction of its width, outward direction)."""
	quads = [{(i, j): (c + (x.normalized() * i * w / 2 + n.normalized() * (out if j < 0 else -inn)) * P, weights) for i in (-1, 1) for j in (-1, 1)} for c, weights, x, n in path]
	axes = []
	for (a, _, x0, _), (b, _, x1, _) in zip(path, path[1:]):
		z = (b - a).normalized(); x = (x0.normalized() + x1.normalized()); x = (x - z * z.dot(x)).normalized(); axes.append((x, z.cross(x), z))
	p.chain((tag,) * len(axes), quads[::-1], axes[::-1], ch, both=both, start='patch', end='patch')

def shoulder(rings, x, back=False):
	"""Point on the slope between the collar (rings[0]) and the shoulder (rings[1]), x pixels from the middle."""
	a, b = rings[0], rings[1]; t = (abs(x) - a.w / 2) / (b.w / 2 - a.w / 2); j = 1 if back else -1
	p = a.corner(1, j).lerp(b.corner(1, j), t); i = 1 if x > 0 else -1
	return Vector((x * P, p.y, p.z)), mix((a.weights_at(i), 1 - t), (b.weights_at(i), t))

def belt(p, tag, cloth, z0, z1, grow, ch=SECONDARY):
	p.loft((tag,), (cloth.ring(z0, grow), cloth.ring(z1, grow)), ch=ch)

# ============================================================ tops
BARE_ARM = ((15.1, 5.6, 6.2),)
def shirt(p, f, hem, collar=True, big=0.0):
	"""The trunk of a shirt, from the neck to its hem. hem: rings under the waist. Returns its Cloth and the two rings where arms start."""
	yoke = Ring(3.30, 12.8, 11, 'UpperTorso', y=0.008)
	if f: r = [Ring(3.215, 20 + big, 10.6 + big, SHOULDER), Ring(2.92, 19.4 + big, 12.8 + big, 'UpperTorso', y=-0.016), Ring(2.72, 17.8 + big, 12.0 + big, RIBS, y=-0.010), Ring(2.47, 16.4 + big, 10.8 + big, 'Shape_Waist')]
	else: r = [Ring(3.215, 21.4 + big, 10.8 + big, SHOULDER), Ring(2.92, 21.2 + big, 12.4 + big, 'UpperTorso', y=-0.004), Ring(2.72, 20.4 + big, 12.4 + big, RIBS), Ring(2.47, 19.8 + big, 12.0 + big, 'Shape_Waist')]
	if collar:
		lip = Ring(3.41, 9.8, 9.2, 'UpperTorso', y=0.012)
		p.loft(('collar_top', 'collar', 'shirt_shoulders'), (lip, Ring(3.405, 11.4, 10.8, 'UpperTorso', y=0.012), yoke, r[0]), top='skip', bottom='skip')
	else:
		lip = Ring(3.352, 9.9, 9.3, 'UpperTorso', y=0.012)
		p.loft(('neck_edge', 'neckline', 'shirt_shoulders'), (lip, Ring(3.348, 11.2, 10.4, 'UpperTorso', y=0.010), yoke, r[0]), top='skip', bottom='skip')
	p.loft(('shirt', 'shirt_ribs', 'shirt_waist', 'shirt_under'), r + [RING_HIPS], top='skip', open_sides=('shirt',))
	p.loft(('collar_inside',), (lip, RING_NECK), top='skip'); p.points += HIPS_MID
	tube(p, ['shirt_low'] * (len(hem) - 1) + ['shirt_hem'], [r[3]] + list(hem))
	return Cloth(yoke, *r, *hem), r[0], r[1]

def arms(p, f, t1, t2, style, big=0.0):
	"""style: 'rolled' over the elbow with bare hands, 'short' with bare arms, or 'gloves' with long sleeves."""
	s = -0.5 if f else 0.0
	if style == 'short':
		wrist = arm_on(p, ('sleeve_cap', 'bare_arm', 'bare_forearm'), t1, t2, (7.8, 8.4), (7, 7.6), BARE_ARM, [None, SKIN, SKIN])
		p.along('short_sleeve', 'UpperArm.L', (9.4 + s, 10 + s), 0.3, 7.6, end=(10 + s, 10.6 + s), patch=('top',), both=True)
	elif style == 'rolled':
		wrist = arm_on(p, ('sleeve_cap', 'sleeve', 'roll_top', 'sleeve_roll', 'roll_under', 'bare_forearm'), t1, t2, (9.2 + s, 9.6 + s), (8.4 + s, 8.8 + s),
			((3.0, 9.8 + s, 10.2 + s), (5.8, 9.4 + s, 9.8 + s), (5.9, 6.7, 7.3)) + BARE_ARM, [None] * 5 + [SKIN])
	else:
		wrist = arm_on(p, ('sleeve_cap', 'sleeve', 'sleeve_low', 'cuff_top', 'glove_cuff', 'glove_wrist'), t1, t2, (9.2 + big + s, 9.6 + big + s), (8.4 + big + s, 8.8 + big + s),
			((8.6, 7.8 + big / 2, 8.2 + big / 2), (8.7, 9.6, 10), (12.4, 8.6, 9), (15.1, 6.6, 7.2)), [None, None, None, SECONDARY, SECONDARY, SECONDARY])
	hand(p, wrist, SECONDARY if style == 'gloves' else SKIN, 1.9 if style == 'gloves' else 1)

# ============================================================ legs
SKIRT = ((1.95, 22.8, 14.2), (1.60, 25.6, 17.0), (1.20, 27.6, 19.0))		# the widest a skirt can be at each height
def skirt_ring(z, grow=0.0):
	for (z0, w0, d0), (z1, w1, d1) in zip(SKIRT, SKIRT[1:]):
		if z1 <= z <= z0: t = (z0 - z) / (z0 - z1); return hang(z, w0 * (1 - t) + w1 * t + grow, d0 * (1 - t) + d1 * t + grow)

def skirt(p, hem):
	p.loft(('skirt_band',), (Ring(2.094, 21.2, 13, HIP, y=0.005), Ring(2.02, 22, 13.6, HIP, y=0.006)), bottom='skip')
	tube(p, ('skirt', 'skirt', 'skirt_hem'), (Ring(2.02, 22, 13.6, HIP, y=0.006), skirt_ring(1.95), skirt_ring(1.60), skirt_ring(hem)))

def trousers(p, e, tags, rings, ch=None, low_ch=None, tight=False):
	"""Both legs down to the ankle. e: pixels around the bare leg. tags and rings: what follows the knee. tight: goes under a skirt."""
	seat = Ring(1.87, (20.2 if tight else 22.0) + e, (11.4 if tight else 12.6) + e, GROIN, y=0.008)
	if tight: p.chain(('seat_top',), [half(RING_HIPS), half(seat, CROTCH, 1.77)], ch=ch, skip=('right',))
	else: p.chain(('band_top', 'waistband', 'seat'), [half(RING_HIPS), half(Ring(2.095, 21, 13, HIP, y=0.005)), half(Ring(2.0, 21.8, 13.4, HIP, y=0.006)), half(seat, CROTCH, 1.77)], ch=ch, skip=('right',))
	upper, lower = hinge(p, 'trouser_knee', Ring(1.17, 9.8 + e, 9.8 + e, KNEE, 7.25, leg_y(1.17)).quad(), UP, 'UpperLeg.L', 'LowerLeg.L', 1, ch=ch)
	p.chain(('trouser', 'trouser_mid'), [half(seat, CROTCH, 1.77), Ring(1.57, min(10.8 + e, 11.8) - (0.8 if tight else 0), 11.5 + e - (0.8 if tight else 0), 'UpperLeg.L', 5.8 if tight else 6.1, leg_y(1.57)), upper], ch=ch)
	p.chain(tags, [lower] + rings + [RING_ANKLE], ch=low_ch or [ch] * len(tags))

def shin(z, w, d=None): return Ring(z, w, d or w + 0.2, 'LowerLeg.L', 7.3 if z > 0.7 else FOOT_X, leg_y(z))

# ============================================================ boots
def footwear(p, e, tags, rings, ch=None):
	"""Foot with a sole and a toe cap, under the rings of a shaft. e: pixels around the bare foot."""
	(heel, instep), tips = foot(p, ('boot', 'sole'), e, ((0.145, 0.125, 0), (2 * P, 2 * P, 0.4), (0, 0, 0.6)), -0.25, ch)
	p.chain(tags, rings + [plate(instep, heel, FOOT_JOINT)], ch=ch, start='patch')
	p.loft(('boot_inside',), (RING_ANKLE, Ring(0.17, 7.2, 7.2, 'LowerLeg.L', FOOT_X, 0.045)), ch=ch, both=True)
	for n, tag in enumerate(('toe_cap', 'sole_front')):
		a, b = tips[n], tips[n + 1]; z = (0.115, 2 * P, 0)
		p.join(tag, plate((a[0], a[1] - 1, -0.465 + (0.03 if n == 0 else 0), z[n]), a, 'Foot.L'), plate((b[0], b[1] - 1, -0.465, z[n + 1]), b, 'Foot.L'), ch=ch, patch=('bottom',) if n else (), skip=('back',) + (('top',) if n else ('bottom',)))

# ============================================================ painting
def fray(b, face, i, j): return 0.94 if noise(seed(b.tag), FACES.index(face), i, j) > 0.975 else 1.0
