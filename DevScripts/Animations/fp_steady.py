"""
Steadies hand-animated first-person weapon clips: keeps the hand's path as the animator drew it, and rebuilds the
weapon arm around it so the arm, the hand, the thumb and the weapon do not wobble.

Run headless with Blender (5.1), on Characters.blend (or a copy), with Blender closed:
	blender -b Characters.blend --python fp_steady.py -- --in-place
	blender -b Characters.blend --python fp_steady.py -- --only "Attack 2 - Sword -FP" --out test.blend

	--in-place   save into the opened file (Blender keeps the previous file as .blend1)
	--out        save as this file instead
	--only       comma-separated clips to steady (default: every clip in STEADY)

For each clip in STEADY, on its weapon arm (the other arm, off screen, keeps its keys):
	1. Hand path: the wrist's path as animated (armature space: what the FP camera sees), smoothed more where the hand
	   moves slowly than where it strikes (PATH_SIGMA, PATH_SPEED), so strikes keep their speed. A clip can instead
	   take a designed path ('path': keys of view angles, joined by a monotone cubic), and can have part of its path
	   lowered on screen ('lower'). The shoulder keeps its animation, lightly smoothed (SHOULDER_SIGMA).
	2. Weapon: points along the directions named in the clip's keys (BLADE, in camera terms), and turns between keys
	   with an eased slerp. Its roll about its own length starts from the FP idle's, carried by the smallest turn
	   from the idle's weapon direction (step 3 may roll it further). It keeps the FP idle's grip on every frame, so
	   it never slides in the hand.
	3. Arm: two-bone IK from the FP idle's arm. On each frame the elbow swings (about the shoulder-to-wrist line), and
	   the weapon rolls about its length, to where the wrist bends least from the idle's wrist, kept near the
	   animator's elbow (ELBOW_KEEP) and the keyed roll (ROLL_KEEP), both smoothed over time (ELBOW_SIGMA). A share
	   of the hand's twist about the forearm goes into the forearm (TWIST_SHARE), so the wrist does not wring. The
	   thumb's base (HandJoint) moves with the hand as it does in the idle.
	4. Joins: a clip's 'start' and 'end' can be pinned to a pose: 'idle' (the FP idle's first frame) or (clip, frame),
	   such as the frame of the previous attack where the combo moves on to this one. The path, the shoulder, the
	   elbow, the weapon's roll and the hand's fingers ease onto that pose's over JOIN_FRAMES, so with a 'start'
	   ('end') weapon key there the clip meets that pose exactly. Elsewhere the fingers keep their keys.
Every quaternion channel of the clip is also made sign-continuous, so Unity cannot spin a bone between two keys.
Running it again is safe: the animation a clip was rebuilt from (wrist, shoulder, elbow; the fingers) is kept on its
action (MARK_SRC, MARK_FINGERS), with the wrist path written (MARK_WRIST). While the clip's wrist is still where it was written, the next
run starts from that kept animation, so it gives the same clip; once the clip is edited, the edited clip is used.
Re-run it after editing a clip's hand path or keys; make_fp.py leaves these clips alone (see its HAND_MADE).
A third-person clip works the same way with space='body': its path keys and weapon directions are then in the body's
terms (right, forward, height; right, up, forward) instead of the FP camera's, and a hand out of reach comes nearer the
shoulder. Attack X - Pickaxe is built so, after tp_edit.py has cut its torso twist and pinned its ends to the idle.
"""
import bpy, sys, math, argparse
import numpy as np
from mathutils import Matrix, Quaternion, Vector

ARMATURE = 'CharacterArmature'
SLOT = 'OB' + ARMATURE
CAMERA = Vector((0, 0, 3.8))	# CharacterBuilder: the FP rig sits 3.8 below the camera, looking along -Y


def cam(right, up, forward):
	"""A direction in camera terms (screen right, screen up, away from the camera) in armature space."""
	return Vector((-right, -forward, up)).normalized()


# Weapon directions the keys can name. Also: 'idle' (the FP idle's own weapon turn), 'start' / 'end' (the turn of
# the pose the clip's start / end is pinned to).
BLADE = {
	'ne': cam(0.62, 0.78, -0.12),	# up and to the right on screen, leaning a little back over the shoulder
	'nw': cam(-0.62, 0.78, -0.12),	# its mirror: up and to the left, back over the other shoulder
	'fwd': cam(0.0, 0.57, 0.82),	# straight ahead, raised 35°: on screen it points towards the middle
}
IDLE_SWORD = 'Idle - Sword -FP'
# Per clip:
#	side    the weapon arm
#	idle    the FP idle the arm is rebuilt from
#	start, end   pose the clip's first / last frame is pinned to: None, 'idle', or (clip, frame)
#	blade   keys (frame, direction): the direction holds between keys with the same name, turns between others.
#	        A direction can also be ('aim', across, up): the weapon turned so its tip shows at that point of the
#	        screen (view angles in degrees, as for 'path'), seen from where the hand is on that frame.
#	path    optional designed hand path instead of the animated one: keys (frame, (across, up, distance)), view
#	        angles in degrees (across + = right of the screen's centre, up + = above it) and distance from the
#	        camera, or 'start' / 'end' for the pinned pose's hand. Where the arm can't reach that far, the hand
#	        comes nearer the camera along the same line of sight (REACH), so it still shows at those angles.
#	lower   optional keys (frame, degrees): how far the hand path is lowered on screen, eased between keys
#	space   'body' for a third-person clip: path keys are (right, forward, height) in armature units from the body's
#	        centre line and the floor, and a direction can be ('dir', right, up, forward) in the body's terms
#	elbow   optional keys (frame, (right, forward, up)): the side the elbow points to from the shoulder, in the body's
#	        terms, eased between keys. The elbow follows it exactly, and only the weapon's roll in the hand is searched:
#	        for poses where the wrist alone gives no clear side, such as a weapon raised over the head.
#	        Or 'animated': the elbow follows the clip's own elbow exactly, frame by frame (not smoothed), and only the
#	        weapon's roll is searched: for captured motion whose elbow is good but whose wrist (and so the weapon) is not.
#	elbow_keep   optional: ELBOW_KEEP for this clip. Higher keeps the elbow nearer the animator's, at the cost of more
#	        wrist bend: for fast animated strikes, where swinging the elbow round to spare the wrist would pop.
# Clips are done in this order, so a clip pinned to another one's frame sees that clip's new version.
STEADY = {
	'Attack 1 - Sword -FP': dict(side='R', idle=IDLE_SWORD, start='idle', end='idle',
		blade=((0, 'start'), (5, 'ne'), (9, 'ne'), (13, 'fwd'), (29, 'fwd'), (36, 'end'))),
	# From Attack 1 halfway through (where the combo moves on to Attack 2), the sword raised level with the eyes,
	# held horizontally and pointing left; then a draw cut from left to right: the hand crosses from left of the
	# centre to the right edge, the sword trailing level behind it (its tip from the left edge to the centre).
	'Attack 2 - Sword -FP': dict(side='R', idle=IDLE_SWORD, start=('Attack 1 - Sword -FP', 18), end='idle',
		blade=((0, 'start'), (5, ('aim', -44.0, -5.0)), (8, ('aim', -45.2, -4.0)), (9, ('aim', -42.9, -4.2)), (10, ('aim', -36.5, -4.8)), (11, ('aim', -26.2, -5.5)), (12, ('aim', -13.8, -6.2)), (13, ('aim', -3.2, -6.8)), (14, ('aim', 1.2, -7.0)), (17, ('aim', 3.0, -8.0)), (41, 'end')),
		path=((0, 'start'), (5, (-15.0, -5.0, 0.9)), (8, (-17.7, -4.0, 0.9)), (9, (-13.2, -4.2, 0.9)), (10, (-1.6, -4.8, 0.9)), (11, (13.6, -5.5, 0.9)), (12, (27.0, -6.2, 0.9)), (13, (35.7, -6.8, 0.9)), (14, (38.7, -7.0, 0.9)), (17, (40.0, -8.0, 0.95)), (41, 'end'))),
	'Attack 3 - Sword -FP': dict(side='R', idle=IDLE_SWORD, start=None, end='idle',
		blade=((0, 'ne'), (5, 'ne'), (14, 'fwd'), (34, 'fwd'), (41, 'end')),
		lower=((5, 0.0), (14, 10.0), (24, 0.0))),
	# Third person sword: the arm keeps its captured motion, elbow included ('animated'); the blade, which the capture
	# did not give (it only followed the wrist, and went through the head and the body), is keyed so it stays clear
	# of them. Attacks 1 and 3: raised upright over the right shoulder, away from the head; swung over and down to
	# point ahead and to the left, held there through the follow-through, ahead of the body; ahead and up on the way
	# back to the idle. Attack 2, the rising cut: from a guard pointing ahead, swept up and held high on the right.
	'Attack 1 - Sword': dict(side='R', idle='Idle - Sword', start='idle', end='idle', space='body', elbow='animated',
		blade=((0, 'start'), (3, ('dir', 0.30, 0.85, -0.40)), (8, ('dir', 0.35, 0.85, -0.40)), (9, ('dir', 0.15, 0.95, 0.25)),
			(10, ('dir', -0.25, 0.55, 0.80)), (11, ('dir', -0.50, 0.25, 0.83)), (19, ('dir', -0.50, 0.25, 0.83)),
			(23, ('dir', -0.25, 0.50, 0.83)), (36, 'end'))),
	'Attack 2 - Sword': dict(side='R', idle='Idle - Sword', start=None, end='idle', space='body', elbow='animated',
		blade=((0, ('dir', -0.20, 0.50, 0.84)), (3, ('dir', -0.15, 0.55, 0.82)), (5, ('dir', 0.00, 0.70, 0.71)),
			(7, ('dir', -0.65, 0.55, 0.50)), (25, ('dir', -0.70, 0.62, 0.30)), (31, ('dir', -0.60, 0.75, 0.20)), (41, 'end'))),
	'Attack 3 - Sword': dict(side='R', idle='Idle - Sword', start=None, end='idle', space='body', elbow='animated',
		blade=((0, ('dir', 0.30, 0.80, -0.50)), (4, ('dir', 0.30, 0.85, -0.40)), (5, ('dir', 0.15, 0.95, 0.25)),
			(6, ('dir', -0.25, 0.55, 0.80)), (7, ('dir', -0.50, 0.25, 0.83)), (17, ('dir', -0.50, 0.25, 0.83)),
			(23, ('dir', -0.25, 0.50, 0.83)), (41, 'end'))),
	# Third person: an overhead strike. From the idle the pickaxe is raised in front of the right shoulder and over it,
	# turning up and back (frame 4), until it is cocked: the elbow up in front and the head hanging down behind the shoulders (8). It is
	# whipped over the top (9-11) and brought straight down in front, the head striking at waist height about 1.8 ahead
	# at frame 12, as the body's lean peaks; it rebounds a little, then comes back to the idle.
	'Attack X - Pickaxe': dict(side='R', idle='Idle - Pickaxe', start='idle', end='idle', space='body',
		path=((0, 'start'), (4, (0.62, 0.40, 2.95)), (6, (0.58, 0.30, 3.65)), (8, (0.45, -0.05, 3.95)), (9, (0.40, 0.25, 3.90)), (10, (0.33, 0.60, 3.50)),
			(11, (0.26, 0.85, 2.90)), (12, (0.20, 0.95, 2.35)), (15, (0.20, 0.92, 2.42)), (18, (0.30, 0.75, 2.55)), (25, (0.55, 0.30, 2.35)), (31, 'end')),
		blade=((0, 'start'), (4, ('dir', 0.0, 0.95, -0.30)), (8, ('dir', 0.05, -0.45, -0.89)), (9, ('dir', 0.03, 0.05, -1.0)),
			(10, ('dir', 0.0, 0.95, -0.30)), (11, ('dir', 0.0, 0.50, 0.87)), (12, ('dir', 0.0, -0.45, 0.89)), (16, ('dir', 0.0, -0.40, 0.92)),
			(23, ('dir', -0.10, 0.50, 0.86)), (31, 'end')),
		elbow=((0, (0.3, -0.3, -1.0)), (3, (0.9, 0.0, -0.45)), (5, (0.8, -0.2, -0.55)), (7, (0.6, 0.8, 0.0)), (9, (0.4, 0.6, 0.6)), (11, (0.8, 0.4, -0.1)),
			(13, (0.7, 0.2, -0.7)), (21, (0.6, 0.0, -0.8)), (31, (0.3, -0.3, -1.0)))),
}
PATH_SIGMA = (1.5, 0.5)		# hand path smoothing (frames): while the hand is slow, while it is fast
PATH_SPEED = (0.01, 0.06)	# hand speed (armature units per frame) counted as slow, as fast
SHOULDER_SIGMA = 1.0		# shoulder smoothing (frames)
TWIST_SHARE = 0.5		# share of the hand's twist about the forearm taken by the forearm
ELBOW_KEEP = 0.25		# elbow swing: cost of each degree² away from the animator's elbow, against the wrist's bend²
ROLL_KEEP = 0.25		# weapon roll about its length: cost of each degree² away from the keyed roll
ELBOW_SIGMA = 1.5		# elbow swing and weapon roll smoothing (frames)
MARK_SRC, MARK_WRIST = 'fp_steady_source', 'fp_steady_wrist'	# action properties: the animation started from, the wrist written
MARK_FINGERS = 'fp_steady_fingers'				# and the hand's fingers it started from
TIP_LENGTH = 1.0		# where the weapon's tip is, along its length (the held item's Y axis), for 'aim' keys
REACH = 0.95			# a designed path keeps the arm within this share of its full stretch
JOIN_FRAMES = 7			# frames over which a pinned end eases onto its pose
DEBUG = bool(__import__('os').environ.get('FP_STEADY_DEBUG'))	# per-frame elbow, roll and wrist bend


def parse_args():
	ap = argparse.ArgumentParser(prog='fp_steady.py')
	ap.add_argument('--in-place', action='store_true')
	ap.add_argument('--out')
	ap.add_argument('--only')
	args = ap.parse_args(sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else [])
	if not args.in_place and not args.out:
		ap.error('give --in-place or --out')
	return args


def smoother(x):
	x = min(max(x, 0.0), 1.0)
	return x * x * (3 - 2 * x)


def rest_in_parent(arm, name):
	b = arm.data.bones[name]
	return b.parent.matrix_local.inverted() @ b.matrix_local


def local_of(arm, P, name):
	"""A pose matrix (armature space) as the bone's own channels' matrix."""
	b = arm.data.bones[name]
	if b.parent is None:
		return b.matrix_local.inverted() @ P[name]
	return (P[b.parent.name] @ rest_in_parent(arm, name)).inverted() @ P[name]


def evaluate(arm, act):
	ad = arm.animation_data or arm.animation_data_create()
	ad.action = act
	ad.action_slot = act.slots[SLOT]
	n = int(round(act.frame_range[1])) + 1
	frames = []
	for t in range(n):
		bpy.context.scene.frame_set(t)
		frames.append({pb.name: pb.matrix.copy() for pb in arm.pose.bones})
	return frames


def channels(act):
	return {(fc.data_path, fc.array_index): fc for layer in act.layers for strip in layer.strips
		for cb in strip.channelbags if cb.slot.identifier == SLOT for fc in cb.fcurves}


def write_curve(fc, v):
	n = len(v)
	fc.keyframe_points.clear()
	fc.keyframe_points.add(n)
	fc.keyframe_points.foreach_set('co', [x for t in range(n) for x in (float(t), float(v[t]))])
	for kp in fc.keyframe_points:
		kp.interpolation = 'LINEAR'
	fc.update()


def gauss(vals, sigmas):
	"""Per-frame Gaussian smoothing of rows of vals, each frame with its own sigma; the ends are held."""
	n = len(vals)
	out = np.empty_like(vals)
	for t in range(n):
		s = sigmas[t]
		if s < 1e-3:
			out[t] = vals[t]
			continue
		r = int(math.ceil(3 * s))
		off = np.arange(-r, r + 1)
		w = np.exp(-0.5 * (off / s) ** 2)
		idx = np.clip(t + off, 0, n - 1)
		out[t] = (vals[idx] * w[:, None]).sum(0) / w.sum()
	return out


def view_of(p):
	"""(across, up, distance) of an armature-space point from the camera; across + = to the screen's right."""
	v = p - CAMERA
	ahead = max(-v.y, 0.05)
	return (math.degrees(math.atan2(-v.x, ahead)), math.degrees(math.atan2(v.z, math.hypot(ahead, v.x))), v.length)


def from_view(across, up, dist):
	a, u, dist = math.radians(float(across)), math.radians(float(up)), float(dist)
	return CAMERA + dist * Vector((-math.sin(a) * math.cos(u), -math.cos(a) * math.cos(u), math.sin(u)))


def body_point(right, forward, height):
	return Vector((-float(right), -float(forward), float(height)))


def body_of(p):
	return (-p.x, -p.y, p.z)


def pchip(xk, yk, n):
	"""Monotone cubic through keys (xk, yk), sampled on frames 0..n-1 (held beyond the keys): no overshoot."""
	xk, yk = np.asarray(xk, dtype=float), np.asarray(yk, dtype=float)
	if len(xk) == 1:
		return np.full(n, yk[0])
	h = np.diff(xk)
	d = np.diff(yk) / h
	m = np.zeros(len(xk))
	for i in range(1, len(xk) - 1):
		if d[i - 1] * d[i] > 0:
			w1, w2 = 2 * h[i] + h[i - 1], h[i] + 2 * h[i - 1]
			m[i] = (w1 + w2) / (w1 / d[i - 1] + w2 / d[i])
	out = np.empty(n)
	for t in range(n):
		if t <= xk[0]:
			out[t] = yk[0]
			continue
		if t >= xk[-1]:
			out[t] = yk[-1]
			continue
		i = int(np.searchsorted(xk, t) - 1)
		u = (t - xk[i]) / h[i]
		out[t] = ((2 * u ** 3 - 3 * u ** 2 + 1) * yk[i] + (u ** 3 - 2 * u ** 2 + u) * h[i] * m[i]
			+ (-2 * u ** 3 + 3 * u ** 2) * yk[i + 1] + (u ** 3 - u ** 2) * h[i] * m[i + 1])
	return out


def join_weights(n, start, end):
	"""Per frame, how far the start and the end are eased onto their pinned poses."""
	ws = [1.0 - smoother(t / JOIN_FRAMES) if start is not None else 0.0 for t in range(n)]
	we = [smoother((t - (n - 1 - JOIN_FRAMES)) / JOIN_FRAMES) if end is not None else 0.0 for t in range(n)]
	return ws, we


def aim_dir(head, tip):
	"""Direction from the weapon's head that shows its tip (TIP_LENGTH along it) at the screen point of tip: the point
	on the camera's line of sight through tip that is TIP_LENGTH from head, the far one (pointing away from the
	camera rather than at it); the nearest point of that line if none is."""
	u = (tip - CAMERA).normalized()
	w = CAMERA - head
	b = u.dot(w)
	disc = b * b - w.length_squared + TIP_LENGTH * TIP_LENGTH
	s = -b + math.sqrt(disc) if disc > 0 else -b
	return (CAMERA + u * s - head).normalized()


def weapon_turns(keys, n, idle_item, pinned, wrists, grip):
	"""The weapon's turn (armature space) on every frame, from the clip's keys; pinned: the weapon's pose matrix of
	the poses 'start' and 'end' are pinned to; wrists: the hand path, for keys that aim the weapon's tip."""
	base = idle_item.to_quaternion()
	blade0 = (idle_item.to_3x3() @ Vector((0, 1, 0))).normalized()
	held = grip.to_quaternion().inverted()
	def turn(label, t):
		if isinstance(label, tuple) and label[0] == 'dir':		# ('dir', right, up, forward): in the body's terms
			return blade0.rotation_difference(cam(*label[1:])) @ base
		if isinstance(label, tuple):		# ('aim', across, up): the tip shows at that point of the screen
			tip = from_view(label[1], label[2], 1.0)
			q = base
			for _ in range(3):
				head = wrists[t] + (q @ held).to_matrix() @ grip.translation
				q = blade0.rotation_difference(aim_dir(head, tip)) @ base
			return q
		if label == 'idle':
			return base.copy()
		if label in ('start', 'end'):
			if pinned.get(label) is None:
				raise SystemExit('a weapon key names "%s", but that end is not pinned' % label)
			return pinned[label].to_quaternion()
		return blade0.rotation_difference(BLADE[label]) @ base
	out = []
	for t in range(n):
		if t <= keys[0][0]:
			q = turn(keys[0][1], t)
		elif t >= keys[-1][0]:
			q = turn(keys[-1][1], t)
		else:
			for (f0, l0), (f1, l1) in zip(keys, keys[1:]):
				if f0 <= t <= f1:
					break
			qa, qb = turn(l0, t), turn(l1, t)
			if qa.dot(qb) < 0:
				qb.negate()
			q = qa.slerp(qb, smoother((t - f0) / (f1 - f0)))
		if out and q.dot(out[-1]) < 0:
			q.negate()
		out.append(q)
	return out


def elbow_circle(Pi, side, S, target, ref):
	"""Where the elbow can be for the wrist at target: the circle's centre, radius and axes (u towards ref, the side
	the idle bends the elbow to), and the wrist point actually reached."""
	ua, la, hd = 'UpperArm.' + side, 'LowerArm.' + side, 'Hand.' + side
	Si, Ei, Wi = Pi[ua].translation, Pi[la].translation, Pi[hd].translation
	l1, l2 = (Ei - Si).length, (Wi - Ei).length
	d = target - S
	D = min(max(d.length, abs(l1 - l2) + 1e-3), (l1 + l2) * 0.999)
	dn = d.normalized()
	a = (l1 * l1 - l2 * l2 + D * D) / (2 * D)
	h = math.sqrt(max(l1 * l1 - a * a, 0.0))
	u = ref - ref.dot(dn) * dn
	u.normalize()
	return S + dn * a, h, u, dn.cross(u), S + dn * D


def swing_of(circle, E):
	"""The elbow's swing angle (degrees) on its circle: 0 on the idle's side."""
	c, h, u, v, W = circle
	return math.degrees(math.atan2((E - c).dot(v), (E - c).dot(u)))


def solve(Pi, side, S, circle, phi, hand_rot, grip, hinge=False):
	"""Two-bone IK from the FP idle's arm (Pi): shoulder joint S, the elbow at swing phi (degrees) on its circle,
	the hand turned to hand_rot, TWIST_SHARE of its twist taken by the forearm. Returns the arm's new pose matrices
	and the wrist's bend from the idle's (degrees). hinge: the upper arm also turns about its length so the elbow bends
	as a hinge, in the plane of the shoulder, elbow and wrist, as in the idle (for big arm moves, such as raising the arm
	over the head; without it the forearm swings the shortest way, which twists it about its length)."""
	ua, la, hd, hj, it = (b + side for b in ('UpperArm.', 'LowerArm.', 'Hand.', 'HandJoint.', 'Item.'))
	Si, Ei, Wi = Pi[ua].translation, Pi[la].translation, Pi[hd].translation
	c, h, u, v, W = circle
	p = math.radians(phi)
	E = c + h * (math.cos(p) * u + math.sin(p) * v)
	R1 = (Ei - Si).normalized().rotation_difference((E - S).normalized())
	if hinge:
		a0 = (Ei - Si).cross(Wi - Ei)
		a = (E - S).cross(W - E)
		if a0.length > 1e-6 and a.length > 1e-4:		# not on a straight arm, whose hinge is undefined
			d = (E - S).normalized()
			b = R1 @ a0.normalized()
			b = (b - b.dot(d) * d).normalized()
			a = a.normalized()
			a = (a - a.dot(d) * d).normalized()
			R1 = Quaternion(d, math.atan2(d.dot(b.cross(a)), b.dot(a))) @ R1
	UA = Matrix.Translation(S) @ (R1.to_matrix() @ Pi[ua].to_3x3()).to_4x4()
	R2 = (R1 @ (Wi - Ei)).normalized().rotation_difference((W - E).normalized())
	la_rot = (R2 @ R1).to_matrix() @ Pi[la].to_3x3()
	hrot = hand_rot.to_matrix()
	# The hand's turn from where the idle's wrist would hold it on this forearm; its twist about the forearm is shared.
	held = la_rot @ (Pi[la].to_3x3().inverted() @ Pi[hd].to_3x3())
	dq = (hrot @ held.inverted()).to_quaternion()
	k = (W - E).normalized()
	tw = Quaternion((dq.w, *(k * Vector((dq.x, dq.y, dq.z)).dot(k))))
	if tw.magnitude > 1e-6:
		tw.normalize()
		if tw.w < 0:
			tw.negate()			# the short way round
		la_rot = Quaternion().slerp(tw, TWIST_SHARE).to_matrix() @ la_rot
	held = la_rot @ (Pi[la].to_3x3().inverted() @ Pi[hd].to_3x3())
	bend = (hrot @ held.inverted()).to_quaternion().angle
	bend = math.degrees(min(bend, 2 * math.pi - bend))
	LA = Matrix.Translation(E) @ la_rot.to_4x4()
	HD = Matrix.Translation(W) @ hrot.to_4x4()
	turn = hrot @ Pi[hd].to_3x3().inverted()
	HJ = Matrix.Translation(W + turn @ (Pi[hj].translation - Wi)) @ (turn @ Pi[hj].to_3x3()).to_4x4()
	IT = HD @ grip
	return {ua: UA, la: LA, hd: HD, hj: HJ, it: IT}, bend


def unwrap(deg):
	return np.degrees(np.unwrap(np.radians(np.array(deg, dtype=float))))


def continuous_quaternions(act):
	"""Flips the sign of whole quaternion keys so each is on the same side as the one before (same rotations, but
	no bone spins the long way between keys). Returns how many keys it flipped."""
	fcs = channels(act)
	flipped = 0
	for path in {p for p, i in fcs if p.endswith('rotation_quaternion')}:
		comps = [fcs.get((path, i)) for i in range(4)]
		if None in comps:
			continue
		frames = [[kp.co.x for kp in fc.keyframe_points] for fc in comps]
		if any(f != frames[0] for f in frames[1:]):
			continue
		prev = None
		for j in range(len(frames[0])):
			q = [fc.keyframe_points[j].co.y for fc in comps]
			if prev is not None and sum(a * b for a, b in zip(q, prev)) < 0:
				for fc in comps:
					kp = fc.keyframe_points[j]
					kp.co.y = -kp.co.y
					kp.handle_left.y = -kp.handle_left.y
					kp.handle_right.y = -kp.handle_right.y
				q = [-x for x in q]
				flipped += 1
			prev = q
		for fc in comps:
			fc.update()
	return flipped


def pinned_pose(arm, spec, Pi):
	if spec is None:
		return None
	if spec == 'idle':
		return Pi
	clip, frame = spec
	return evaluate(arm, bpy.data.actions[clip])[frame]


def steady(arm, name, cfg):
	side, keys = cfg['side'], cfg['blade']
	act = bpy.data.actions[name]
	Pi = evaluate(arm, bpy.data.actions[cfg['idle']])[0]
	pins = {'start': pinned_pose(arm, cfg.get('start'), Pi), 'end': pinned_pose(arm, cfg.get('end'), Pi)}
	frames = evaluate(arm, act)
	n = len(frames)
	for k in (keys, cfg.get('path', ()), cfg.get('lower', ())):
		if k and k[-1][0] > n - 1:
			raise SystemExit('"%s" has %d frames but a key is at %d' % (name, n, k[-1][0]))
	sh, ua, la, hd, hj, it = (b + side for b in ('Shoulder.', 'UpperArm.', 'LowerArm.', 'Hand.', 'HandJoint.', 'Item.'))
	grip = Pi[hd].inverted() @ Pi[it]
	grip_rot = grip.to_quaternion()
	# The side the idle bends the elbow to, across the shoulder-to-wrist line.
	dn0 = (Pi[hd].translation - Pi[ua].translation).normalized()
	e0 = Pi[la].translation - Pi[ua].translation
	hint = (e0 - e0.dot(dn0) * dn0).normalized()
	# The animation the arm is rebuilt from, per frame: wrist (3), shoulder channels (rotation 4, location 3) and
	# elbow (3). The clip as it is, or, when its wrist is still where the last run wrote it (not edited since), the
	# animation that run started from, so running again gives the same clip.
	now = np.array([list(P[hd].translation) + list(local_of(arm, P, sh).to_quaternion())
		+ list(local_of(arm, P, sh).translation) + list(P[la].translation) for P in frames])
	# The hand's fingers likewise: per finger bone, per frame its channels (rotation 4, location 3).
	fingers = [b.name for top in (hd, hj) for b in arm.data.bones[top].children_recursive]
	fing_now = np.array([[list(local_of(arm, P, b).to_quaternion()) + list(local_of(arm, P, b).translation)
		for b in fingers] for P in frames])
	src, written, fing = act.get(MARK_SRC), act.get(MARK_WRIST), act.get(MARK_FINGERS)
	if src is not None and written is not None and fing is not None and len(src) == 13 * n \
			and len(written) == 3 * n and len(fing) == fing_now.size \
			and np.abs(np.array(written).reshape(n, 3) - now[:, 0:3]).max() < 1e-4:
		raw, fing_raw, reused = np.array(src).reshape(n, 13), np.array(fing).reshape(fing_now.shape), True
	else:
		raw, fing_raw, reused = now, fing_now, False
	ws, we = join_weights(n, pins['start'], pins['end'])
	w_join = [max(a, b) for a, b in zip(ws, we)]

	# 1. hand path and shoulder
	body = cfg.get('space') == 'body'
	if cfg.get('path'):
		pk = cfg['path']
		to_keys, from_keys = (body_of, body_point) if body else (view_of, from_view)
		views = [to_keys(pins[v][hd].translation) if isinstance(v, str) else v for f, v in pk]
		cols = [pchip([f for f, v in pk], [vw[i] for vw in views], n) for i in range(3)]
		targets = [from_keys(cols[0][t], cols[1][t], cols[2][t]) for t in range(n)]
	else:
		path = raw[:, 0:3]
		speed = np.linalg.norm(np.gradient(path, axis=0), axis=1)
		slow, fast = PATH_SIGMA
		sig = [slow + (fast - slow) * smoother((s - PATH_SPEED[0]) / (PATH_SPEED[1] - PATH_SPEED[0])) for s in speed]
		targets = [Vector(p) for p in gauss(path, sig)]
	if cfg.get('lower'):
		lk = cfg['lower']
		drop = pchip([f for f, v in lk], [v for f, v in lk], n)
		targets = [from_view(*(lambda a, u, d: (a, u - drop[t], d))(*view_of(p))) for t, p in enumerate(targets)]
	for end, w in (('start', ws), ('end', we)):
		if pins[end] is not None:
			targets = [p.lerp(pins[end][hd].translation, w[t]) for t, p in enumerate(targets)]
	sh_loc = [Vector(r[7:10]) for r in raw]
	q_sh = []
	for r in raw:
		q = Quaternion(r[3:7])
		if q_sh and q.dot(Quaternion(q_sh[-1])) < 0:
			q.negate()
		q_sh.append(list(q))
	q_sh = gauss(np.array(q_sh), [SHOULDER_SIGMA] * n)

	# 2. weapon turns
	shoulders, circles = [], []
	for t, P in enumerate(frames):
		q = Quaternion(q_sh[t]).normalized()
		loc = sh_loc[t].copy()
		for end, w in (('start', ws), ('end', we)):
			if pins[end] is not None:
				m = local_of(arm, pins[end], sh)
				qp = m.to_quaternion()
				if q.dot(qp) < 0:
					q.negate()
				q = q.slerp(qp, w[t])
				loc = loc.lerp(m.translation, w[t])
		par = arm.data.bones[sh].parent.name
		shoulders.append(P[par] @ rest_in_parent(arm, sh) @ (Matrix.Translation(loc) @ q.to_matrix().to_4x4()))
	joints = [(m @ rest_in_parent(arm, ua)).translation for m in shoulders]
	if cfg.get('path') and body:
		# A designed hand the arm can't reach comes nearer the shoulder (not at pinned ends).
		full = (Pi[la].translation - Pi[ua].translation).length + (Pi[hd].translation - Pi[la].translation).length
		near = [joints[t] + (p - joints[t]).normalized() * min((p - joints[t]).length, REACH * full) for t, p in enumerate(targets)]
		targets = [q.lerp(p, w_join[t]) for t, (p, q) in enumerate(zip(targets, near))]
	elif cfg.get('path'):
		# A designed hand the arm can't reach comes nearer the camera along its line of sight (not at pinned ends).
		full = (Pi[la].translation - Pi[ua].translation).length + (Pi[hd].translation - Pi[la].translation).length
		dists = []
		for t, p in enumerate(targets):
			r = (p - CAMERA).normalized()
			w = CAMERA - joints[t]
			b = r.dot(w)
			disc = b * b - (w.length_squared - (REACH * full) ** 2)
			d = (p - CAMERA).length
			if disc > 0:
				d = min(d, -b + math.sqrt(disc))
			dists.append(d)
		dists = gauss(np.array(dists)[:, None], [1.0] * n)[:, 0]
		targets = [CAMERA + (p - CAMERA).normalized() * (d + ((p - CAMERA).length - d) * w_join[t])
			for t, (p, d) in enumerate(zip(targets, dists))]
	turns = weapon_turns(keys, n, Pi[it], {k: (v[it] if v is not None else None) for k, v in pins.items()}, targets, grip)
	hand_rots = [q @ grip_rot.inverted() for q in turns]
	for t in range(n):
		circles.append((joints[t], elbow_circle(Pi, side, joints[t], targets[t], hint)))

	# 3. arm: on each frame the elbow swings, and the weapon rolls about its length, to where the wrist bends least,
	# near the animator's elbow and the keyed roll; both are then smoothed over time
	if cfg.get('elbow') == 'animated':		# the clip's own elbow, frame by frame
		mine = unwrap([swing_of(c, Vector(r[10:13])) for (S, c), r in zip(circles, raw)])
	elif cfg.get('elbow'):		# keyed elbow sides
		ek = cfg['elbow']
		cols = [pchip([f for f, v in ek], [v[i] for f, v in ek], n) for i in range(3)]
		# Each frame's swing is read off that frame's circle, whose zero turns with the shoulder-to-wrist line, so these
		# angles are not smoothed over time: the keyed direction already is.
		mine = unwrap([swing_of(c, c[0] + body_point(cols[0][t], cols[1][t], cols[2][t])) for t, (S, c) in enumerate(circles)])
	elif cfg.get('path'):
		mine = np.zeros(n)		# a designed path: near the side the idle bends the elbow to
	else:
		mine = gauss(unwrap([swing_of(c, Vector(r[10:13])) for (S, c), r in zip(circles, raw)])[:, None], [ELBOW_SIGMA] * n)[:, 0]
	def rolled(t, psi):
		axis = turns[t] @ Vector((0, 1, 0))
		return Quaternion(axis, math.radians(psi)) @ hand_rots[t]
	def cost(t, phi, psi):
		S, c = circles[t]
		bend = solve(Pi, side, S, c, phi, rolled(t, psi), grip, body)[1]
		return bend * bend + cfg.get('elbow_keep', ELBOW_KEEP) * (phi - mine[t]) ** 2 + ROLL_KEEP * psi * psi
	chosen = []
	swings = (0.0,) if cfg.get('elbow') else np.arange(-150.0, 151.0, 10.0)		# keyed elbows are followed exactly
	fine = (0.0,) if cfg.get('elbow') else np.arange(-10.0, 11.0, 2.0)
	for t in range(n):
		best = min(((cost(t, mine[t] + phi, psi), mine[t] + phi, psi)
			for phi in swings for psi in np.arange(-90.0, 91.0, 10.0)), key=lambda x: x[0])
		_, phi0, psi0 = best
		best = min(((cost(t, phi0 + dp, psi0 + dr), phi0 + dp, psi0 + dr)
			for dp in fine for dr in np.arange(-10.0, 11.0, 2.0)), key=lambda x: x[0])
		chosen.append((best[1], best[2]))
	phis = unwrap([c[0] for c in chosen])
	if not cfg.get('elbow'):
		phis = gauss(phis[:, None], [ELBOW_SIGMA] * n)[:, 0]
	psis = gauss(np.array([c[1] for c in chosen])[:, None], [ELBOW_SIGMA] * n)[:, 0]
	# at pinned ends: the pinned pose's own elbow, and the keyed roll (its weapon key gives the pose's turn)
	for end, w in (('start', ws), ('end', we)):
		if cfg.get(end) == 'idle':
			ref = np.zeros(n)		# the idle's own side: its elbow at its frame
		elif pins[end] is not None:
			ref = unwrap([swing_of(circles[t][1], pins[end][la].translation) for t in range(n)])
		if pins[end] is not None:
			ref = ref + 360.0 * np.round((np.array(phis) - ref) / 360.0)
			phis = [phi + (r - phi) * w[t] for t, (phi, r) in enumerate(zip(phis, ref))]
	psis = [psi * (1.0 - w) for psi, w in zip(psis, w_join)]
	hand_rots = [rolled(t, psis[t]) for t in range(n)]
	chosen = phis
	bones = [sh, ua, la, hd, hj, it]
	out = {b: ([], []) for b in bones}
	worst = {'miss': 0.0, 'bend': 0.0}
	steps = {b: (0.0, 0) for b in (ua, la, hd, it)}
	prev = None
	for t, P in enumerate(frames):
		S, c = circles[t]
		new = {sh: shoulders[t]}
		arm_new, bend = solve(Pi, side, S, c, chosen[t], hand_rots[t], grip, body)
		if DEBUG:
			print('FP_STEADY_DEBUG f%02d elbow swing %+7.1f roll %+6.1f wrist bend %5.1f' % (t, chosen[t], psis[t], bend))
		new.update(arm_new)
		worst['miss'] = max(worst['miss'], (c[4] - targets[t]).length)
		worst['bend'] = max(worst['bend'], bend)
		if prev is not None:
			for b in steps:
				s = math.degrees(new[b].to_quaternion().rotation_difference(prev[b].to_quaternion()).angle)
				s = min(s, 360.0 - s)
				if s > steps[b][0]:
					steps[b] = (s, t)
		prev = new
		pose = dict(P)
		pose.update(new)
		for b in bones:
			m = local_of(arm, pose, b)
			l, r, _ = m.decompose()
			qs, ls = out[b]
			if qs and r.dot(qs[-1]) < 0:
				r.negate()
			qs.append(r)
			ls.append(l)

	fcs = channels(act)
	for b in bones:
		qs, ls = out[b]
		for i in range(4):
			key = ('pose.bones["%s"].rotation_quaternion' % b, i)
			fc = fcs.get(key) or act.fcurve_ensure_for_datablock(arm, key[0], index=i, group_name=b)
			write_curve(fc, [r[i] for r in qs])
		if max(l.length for l in ls) > 1e-5 or ('pose.bones["%s"].location' % b, 0) in fcs:
			for i in range(3):
				key = ('pose.bones["%s"].location' % b, i)
				fc = fcs.get(key) or act.fcurve_ensure_for_datablock(arm, key[0], index=i, group_name=b)
				write_curve(fc, [l[i] for l in ls])
	# The hand's fingers keep their keys, except near a pinned end: there they ease onto the pinned pose's.
	for j, b in enumerate(fingers):
		qs, ls, moved = [], [], 0.0
		for t, P in enumerate(frames):
			r, l = Quaternion(fing_raw[t, j, 0:4]), Vector(fing_raw[t, j, 4:7])
			c = local_of(arm, P, b)
			l0, r0 = c.translation, c.to_quaternion()
			for end, w in (('start', ws), ('end', we)):
				if pins[end] is not None and w[t] > 0:
					lp, rp, _ = local_of(arm, pins[end], b).decompose()
					if r.dot(rp) < 0:
						rp.negate()
					r = r.slerp(rp, w[t])
					l = l.lerp(lp, w[t])
			a = r.rotation_difference(r0).angle
			moved = max(moved, min(a, 2 * math.pi - a), (l - l0).length)
			if qs and r.dot(qs[-1]) < 0:
				r.negate()
			qs.append(r)
			ls.append(l)
		if moved > 1e-6:
			for i in range(4):
				key = ('pose.bones["%s"].rotation_quaternion' % b, i)
				fc = fcs.get(key) or act.fcurve_ensure_for_datablock(arm, key[0], index=i, group_name=b)
				write_curve(fc, [r[i] for r in qs])
			# A connected bone (a fingertip) ignores its location channel: leave that channel as it is.
			if not arm.data.bones[b].use_connect and (max(l.length for l in ls) > 1e-5 or ('pose.bones["%s"].location' % b, 0) in fcs):
				for i in range(3):
					key = ('pose.bones["%s"].location' % b, i)
					fc = fcs.get(key) or act.fcurve_ensure_for_datablock(arm, key[0], index=i, group_name=b)
					write_curve(fc, [l[i] for l in ls])
	act[MARK_SRC] = [float(x) for x in raw.reshape(-1)]
	act[MARK_FINGERS] = [float(x) for x in fing_raw.reshape(-1)]
	act[MARK_WRIST] = [float(x) for t in range(n) for x in circles[t][1][4]]
	flipped = continuous_quaternions(act)
	return {'clip': name, 'frames': n, 'source': 'kept from the last run' if reused else 'the clip as it is', 'wrist_miss': round(worst['miss'], 4), 'wrist_bend_deg': round(worst['bend'], 1),
		'max_step_deg': {b: (round(s, 1), f) for b, (s, f) in steps.items()}, 'quaternion_keys_flipped': flipped}


def main():
	args = parse_args()
	arm = bpy.data.objects[ARMATURE]
	# The poses are read by playing the frames, so the armature must be in Pose Position while this runs (the file may
	# be saved in Rest Position); the setting is put back before saving.
	pose_position = arm.data.pose_position
	arm.data.pose_position = 'POSE'
	todo = [s.strip() for s in args.only.split(',')] if args.only else list(STEADY)
	for name in todo:
		if name not in STEADY:
			raise SystemExit('"%s" is not a clip this script knows: %s' % (name, ', '.join(STEADY)))
		cfg = STEADY[name]
		needed = [name, cfg['idle']] + [p[0] for p in (cfg.get('start'), cfg.get('end')) if isinstance(p, tuple)]
		for a in needed:
			if a not in bpy.data.actions:
				raise SystemExit('"%s" (needed by "%s") is missing from the file' % (a, name))
	for name in todo:
		print('FP_STEADY', steady(arm, name, STEADY[name]))
	arm.animation_data.action = None
	arm.data.pose_position = pose_position
	if args.in_place:
		bpy.ops.wm.save_mainfile()
	else:
		bpy.ops.wm.save_as_mainfile(filepath=args.out, copy=False)


if __name__ == '__main__':
	main()
