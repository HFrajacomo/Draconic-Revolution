"""
Remakes the first-person (-FP) clips from their third-person clips, so the FP arms move like the new mocap while
keeping the old FP clips' framing in the camera.

Run headless with Blender (5.1), on Characters.blend (or a copy) once its third-person clips are done:
	blender -b Characters.blend --python make_fp.py -- --in-place
	blender -b Characters.blend --python make_fp.py -- --only "Idle - Sword -FP,Attack 1 - Sword -FP" --out test.blend

	--in-place   save into the opened file (Blender keeps the previous file as .blend1)
	--out        save as this file instead
	--only       comma-separated FP clips to remake (default: every clip in FP_CLIPS except HAND_MADE, the FP clips
	             now animated by hand; naming one of those here remakes it from its third-person clip)
	--make-ref   instead of remaking clips: read the old hand-made FP idles of the opened file into fp_reference.json
	             (done once, from the original Characters.blend; the FP idles are outputs of this script afterwards)

The game puts the FP armature 3.8 below the camera, looking along the character's forward (60° vertical view), and
draws only the arms and torso. How a clip is made:
	1. Camera on the chest: every frame of the third-person clip is moved as a whole so the head stays where the old
	   FP clips put it, turned with the chest. The arms keep their motion relative to the chest.
	2. Framing: each arm (Shoulder down to Hand and Item, not the fingers) gets a fixed turn per bone so that at the
	   battle style's reference pose (frame 0 of its third-person idle) it matches the old FP idle (fp_reference.json).
	3. FP arms: each arm the old FP idle shows (the weapon arm, both fists for Unarmed) is re-solved by IK every
	   frame. Its hand starts from the old FP idle hand and makes a share (FOLLOW) of the third-person hand's movement
	   and of its turn, both measured from the third-person idle relative to the chest: the strike keeps its
	   timing and direction, in a band around the idle that the camera can show. The hand is then softly kept inside
	   a comfortable part of the view (HAND_ACROSS, HAND_UP) and distance (HAND_DIST); the elbow hangs down and out
	   (ELBOW_HINT), so the forearm rises into view from below; the held item keeps the old FP idle's grip in the
	   hand. Unarmed fists sit HAND_SPREAD further apart.
	4. in / out (unsheathe, draw / sheathe, stow): steps 2 and 3 ease in after the grab (from 25% of the clip), or out
	   before the put-away (done by 75%). Their end (start) is then blended onto the new FP idle's first frame.
	5. run (FP-only clips, no third-person counterpart): the arms hold the style's FP idle pose, and the hands bob
	   with the hips of "Run Forward" (RUN_BOB): a small, step-timed bob, without the run's arm pump.
	   "Run Forward" does not close exactly, so its end-to-start gap is spread over the cycle: the FP loops are seamless.
	6. path (throws): the right arm follows keys designed for the camera (FP_PATHS), with the third-person clip's timing,
	   and everything else holds the pose with no arm in view (PATH_BODY).
	Later additions (see the constants): STYLE_PLACE moves a style's FP hand from the old idle; SWING draws sword and
	pickaxe attacks from the third-person swing as the camera would see it, the weapon aimed at its tip; held items
	keep the FP grip on every frame; runs are framed for the run's wider view (RUN_FOV) with RUN_BOB / RUN_PUMP;
	SWAY cuts an idle's side-to-side sway; JOIN_END blends a clip's end onto the FP idle.
The clip keeps the third-person clip's length, so the FP and third-person animators stay in step.
"""
import bpy, sys, os, math, json, argparse
import numpy as np
from mathutils import Matrix, Quaternion, Vector

ARMATURE = 'CharacterArmature'
SLOT = 'OB' + ARMATURE
REF_FILE = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'fp_reference.json')
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
CAMERA = Vector((0, 0, 3.8))	# CharacterBuilder: the FP rig sits 3.8 below the camera
FINGERS = ('Fingers', 'FingerTips', 'Thumb', 'Index', 'IndexTip')
LOOPS = ('Idle', 'Carry Hold', 'Run Forward')	# looping clips (their last frame repeats the first)
JOIN_SHARE = 0.35		# unsheathe/draw end and sheathe/stow start blend onto the FP idle over this share of the clip
# FP arms: where the hand may go, as the camera sees it (degrees; + across = right of centre for the right hand,
# outward for the left), widened to hold the style's idle hand. Beyond the limits the hand is eased back, not cut.
HAND_ACROSS = (-30.0, 50.0)		# inward, outward
HAND_UP = (-52.0, 0.0)			# below centre, above centre
HAND_DIST = (0.85, 1.8)			# from the camera
SOFT_DEG, SOFT_DIST = 10.0, 0.15	# how gently the limits are approached
ELBOW_HINT = (0.6, 0.25, -1.0)	# elbow direction: outward, back, down (armature axes, mirrored for the left arm)
HAND_SPREAD = {'Unarmed': 0.12}	# per style: each hand this much further out to its side
# share of the third-person hand's movement (from its idle, relative to the chest) and of its turn that the FP hand
# makes: (move, turn) for an arm holding a weapon, and for a fist
FOLLOW = {'weapon': (0.8, 0.85), 'fist': (0.55, 0.6)}
# per style: where the FP hand sits, moved from the old FP idle as the camera sees it: (outward deg, up deg, distance)
STYLE_PLACE = {'Pickaxe': (0.0, 8.0, 0.0), 'Torch': (0.0, 0.0, 0.2), 'Carry Torch': (0.0, 0.0, 0.2), 'Unarmed': (0.0, 0.0, 0.15)}
# per FP clip: share of the hand's and held item's side-to-side sway kept
SWAY = {'Idle - Torch -FP': 0.5, 'Carry Hold - Torch -FP': 0.5}
JOIN_END = ('Attack 1 - Torch -FP',)	# FP clips whose end is also blended onto the style's FP idle first frame
# weapon attacks drawn from the third-person swing as the camera would see it: per style, the share of the hand's and
# the weapon tip's view angles (across, up) and of the hand's distance kept, and extra distance while swinging
SWING = {'Sword': (0.68, 0.66, 0.5, 0.0), 'Pickaxe': (0.55, 0.35, 0.25, 0.2)}
BLADE = 1.0				# length along the held item (its Y axis) at which its tip is aimed
SWING_TIP = ((-40.0, 40.0), (-24.0, 28.0))	# a swinging weapon's tip is softly kept inside this part of the view (across, up)
# runs: BaseMovePreset widens the 60° view by up to 15° while running, which pulls everything towards the middle;
# FP runs are framed so that at full run they look like the idle at 60°
VIEW_FOV, RUN_FOV = 60.0, 75.0
RUN_BOB = (0.02, 0.07, 2)		# hands sway across and bob up (armature units) with the run's steps; the weapon tip lags (frames)
RUN_PUMP = {'Unarmed': (0.09, 0.05)}	# per style: each fist rises (up, forward) in turn, with its arm's run swing
# FP clips now animated by hand (and steadied with fp_steady.py): a run without --only leaves them alone.
HAND_MADE = ('Attack 1 - Sword -FP', 'Attack 2 - Sword -FP', 'Attack 3 - Sword -FP')
WEAPON_SIDE = {'Sword': 'R', 'Torch': 'R', 'Pickaxe': 'R', 'Carry Torch': 'L', 'Unarmed': None}

# style: (third-person reference pose, old FP reference pose)
STYLE_REF = {
	'Sword': ('Idle - Sword', 'Idle - Sword -FP'),
	'Unarmed': ('Idle - Unarmed', 'Idle - Unarmed -FP'),
	'Torch': ('Idle - Torch', 'Idle - Torch -FP'),
	'Pickaxe': ('Idle - Pickaxe', 'Idle - Pickaxe -FP'),
	'Carry Torch': ('Carry Hold - Torch', 'Carry Hold - Torch -FP'),
}
# FP clip: (third-person source, mode, style)
FP_CLIPS = {}
for _style in ('Sword', 'Unarmed', 'Torch', 'Pickaxe'):
	FP_CLIPS['Idle - %s -FP' % _style] = ('Idle - %s' % _style, 'full', _style)
	FP_CLIPS['Unsheathe - %s -FP' % _style] = ('Unsheathe - %s' % _style, 'in', _style)
	FP_CLIPS['Sheathe - %s -FP' % _style] = ('Sheathe - %s' % _style, 'out', _style)
	FP_CLIPS['Run Forward - %s -FP' % _style] = ('Run Forward', 'run', _style)
for _n in (1, 2, 3):
	FP_CLIPS['Attack %d - Sword -FP' % _n] = ('Attack %d - Sword' % _n, 'full', 'Sword')
	FP_CLIPS['Attack %d - Unarmed -FP' % _n] = ('Attack %d - Unarmed' % _n, 'full', 'Unarmed')
FP_CLIPS['Attack 1 - Torch -FP'] = ('Attack 1 - Torch', 'full', 'Torch')
FP_CLIPS['Attack X - Pickaxe -FP'] = ('Attack X - Pickaxe', 'full', 'Pickaxe')
FP_CLIPS['Carry Hold - Torch -FP'] = ('Carry Hold - Torch', 'full', 'Carry Torch')
FP_CLIPS['Carry Draw - Torch -FP'] = ('Carry Draw - Torch', 'in', 'Carry Torch')
FP_CLIPS['Carry Stow - Torch -FP'] = ('Carry Stow - Torch', 'out', 'Carry Torch')
FP_CLIPS['Carry Run - Torch -FP'] = ('Run Forward', 'run', 'Carry Torch')
FP_CLIPS['Action - StartingThrow -FP'] = ('Action - StartingThrow', 'path', 'Unarmed')
FP_CLIPS['Action - Throw -FP'] = ('Action - Throw', 'path', 'Unarmed')

# 'path' clips: the third-person hand goes where the camera can't see it (behind the head, in a throw), so the FP one is
# designed here, with the third-person clip's length and timing. Everything but the right arm holds PATH_BODY, the pose
# with no arm in view that the game rests on in first person while no weapon is drawn.
PATH_BODY = ('Sheathe - Unarmed -FP', -1)	# (clip, frame; -1 is its last one)
HIDDEN = 'hidden'		# the arm exactly as in PATH_BODY
TWIST_SPREAD = 0.9		# share of the hand's turn around the forearm that the arm takes: half at the shoulder, half at the elbow
PATH_EASE = 4			# frames in which the designed arm takes over from HIDDEN, or gives way to it
# Per clip, keys of the right arm: (frame, wrist, fingers, palm, curl), or (frame, HIDDEN)
#	wrist: (across, up, distance) as the camera sees it, in degrees and armature units
#	fingers, palm: where the fingers point and the palm faces, as the camera sees it: (right, up, ahead). The fingers
#		stay within about 25 degrees of the forearm toward the thumb or the little finger: a wrist can't bend more that way
#	curl: how closed the fingers are, from 0 (open) to 1 (the fist of Idle - Unarmed)
# Aiming: where StartingThrow ends and Throw starts. At the right edge of the view, so the hand leaves the path of the throw in sight.
# ThrowAimLine.cs draws that path from the item in this hand: moving the hand needs its HAND_RIGHT and HAND_DOWN changed too
_HOLD = ((42.0, -20.0, 1.34), (0.17, 0.86, 0.5), (-1.0, 0.15, 0.1), 0.45)
# 'Action - EndingThrow -FP' isn't here: it's StartingThrow -FP played backwards, made by reverse_clip.py. Remake it after that one
FP_PATHS = {
	'Action - StartingThrow -FP': [
		(0, HIDDEN),
		(8, (48.0, -40.0, 1.18), (0.0, 1.0, 0.45), (-1.0, 0.1, 0.1), 0.45),
		(15,) + _HOLD,
		(19,) + _HOLD],
	# The hand swings at frames 9 to 12 and lets go at 11 (releaseSeconds of the item's attack), like the third-person one
	'Action - Throw -FP': [
		(0,) + _HOLD,
		(3,) + _HOLD,
		(8, (36.0, -9.0, 1.12), (0.2, 0.95, 0.22), (-0.9, 0.15, 0.4), 0.5),
		(10, (23.0, 2.0, 1.33), (0.05, 0.88, 0.5), (-0.7, -0.1, 0.8), 0.45),
		(11, (10.0, -2.0, 1.42), (-0.15, 0.45, 1.0), (-0.4, -1.0, 0.4), 0.15),
		(12, (-2.0, -15.0, 1.36), (-0.25, 0.05, 1.0), (-0.3, -1.0, 0.0), 0.1),
		(14, (-9.0, -38.0, 1.18), (-0.35, 0.0, 1.0), (-0.3, -1.0, -0.1), 0.2),
		(17, (-2.0, -62.0, 1.05), (-0.3, 0.2, 1.0), (-0.4, -1.0, 0.1), 0.2),
		(26, HIDDEN)],
}


def parse_args():
	ap = argparse.ArgumentParser(prog='make_fp.py')
	ap.add_argument('--in-place', action='store_true')
	ap.add_argument('--out')
	ap.add_argument('--only')
	ap.add_argument('--make-ref', action='store_true')
	args = ap.parse_args(sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else [])
	if not args.make_ref and not args.in_place and not args.out:
		ap.error('give --in-place or --out')
	return args


def smoother(x):
	x = min(max(x, 0.0), 1.0)
	return x * x * (3 - 2 * x)


def soft_clamp(x, lo, hi, m):
	"""x inside [lo + m, hi - m] unchanged; beyond, eased towards lo / hi without reaching them."""
	if x > hi - m:
		return hi - m * math.exp(-(x - (hi - m)) / m)
	if x < lo + m:
		return lo + m * math.exp(-((lo + m) - x) / m)
	return x


def channels(act):
	return {(fc.data_path, fc.array_index): fc for layer in act.layers for strip in layer.strips
		for cb in strip.channelbags if cb.slot.identifier == SLOT for fc in cb.fcurves}


def bone_of(path):
	return path.split('"')[1] if path.startswith('pose.bones["') else None


def rest_in_parent(arm, name):
	b = arm.data.bones[name]
	return b.parent.matrix_local.inverted() @ b.matrix_local


def arm_chain(arm, side):
	top = arm.data.bones['Shoulder.' + side]
	return [b.name for b in [top] + list(top.children_recursive) if not b.name.startswith(FINGERS)]


def mat(rows):
	return Matrix([rows[i * 4:(i + 1) * 4] for i in range(4)])


class Clip:
	"""An action, evaluated: per frame each bone's pose matrix (armature space), and the raw channel values."""
	def __init__(self, arm, name):
		act = bpy.data.actions.get(name)
		if act is None:
			raise SystemExit('No action named "%s"' % name)
		self.name, self.act = name, act
		ad = arm.animation_data or arm.animation_data_create()
		ad.action = act
		ad.action_slot = act.slots[SLOT]
		self.f0, f1 = int(round(act.frame_range[0])), int(round(act.frame_range[1]))
		self.n = f1 - self.f0 + 1
		self.fcs = channels(act)
		self.groups = {k: (fc.group.name if fc.group else '') for k, fc in self.fcs.items()}
		self.vals = {k: [fc.evaluate(self.f0 + t) for t in range(self.n)] for k, fc in self.fcs.items()}
		self.pose = []
		for t in range(self.n):
			bpy.context.scene.frame_set(self.f0 + t)
			self.pose.append({pb.name: pb.matrix.copy() for pb in arm.pose.bones})
		ad.action = None
		self.loop = name.startswith(LOOPS)

	def quat(self, bone, t):
		return Quaternion([self.vals[('pose.bones["%s"].rotation_quaternion' % bone, i)][t] for i in range(4)])

	def has_quat(self, bone):
		return all(('pose.bones["%s"].rotation_quaternion' % bone, i) in self.vals for i in range(4))

	def loc(self, bone, t):
		return Vector([self.vals[('pose.bones["%s"].location' % bone, i)][t] for i in range(3)])

	def has_loc(self, bone):
		return all(('pose.bones["%s"].location' % bone, i) in self.vals for i in range(3))


class RefPose:
	"""Frame 0 of an old hand-made FP idle, as kept in fp_reference.json: every bone's pose matrix and channels."""
	def __init__(self, data):
		self.pose = [{b: mat(v['pose']) for b, v in data.items()}]
		self.data = data

	def quat(self, bone, t=0):
		return Quaternion(self.data[bone]['quat'])

	def has_quat(self, bone):
		return bone in self.data and self.data[bone].get('quat') is not None

	def loc(self, bone, t=0):
		return Vector(self.data[bone]['loc'])

	def has_loc(self, bone):
		return bone in self.data and self.data[bone].get('loc') is not None


def make_reference(arm):
	out = {}
	for style, (_, fp_name) in STYLE_REF.items():
		clip = Clip(arm, fp_name)
		bones = {}
		for b in arm.data.bones:
			bones[b.name] = {
				'pose': [x for row in clip.pose[0][b.name] for x in row],
				'quat': list(clip.quat(b.name, 0)) if clip.has_quat(b.name) else None,
				'loc': list(clip.loc(b.name, 0)) if clip.has_loc(b.name) else None}
		out[fp_name] = bones
	with open(REF_FILE, 'w', encoding='utf-8') as f:
		json.dump({'about': 'Frame 0 of the hand-made FP idles (make_fp.py --make-ref): the FP framing reference',
			'idles': out}, f, indent=None)
	print('MAKE_FP reference written:', REF_FILE, sorted(out))


CHEST_TO_NECK = None	# the Neck's rest pose seen from the UpperTorso: where the head would be, carried by the chest


def anchors_of(clip):
	"""Per frame: the camera anchor of the clip, the Neck's position turned with the chest."""
	out = []
	for t in range(clip.n):
		P = clip.pose[t]
		q = (P['UpperTorso'] @ CHEST_TO_NECK).to_quaternion()
		out.append(Matrix.Translation(P['Neck'].translation) @ q.to_matrix().to_4x4())
	return out


def view_of(p):
	"""(across, up, distance) of an armature-space point from the camera; across + = to the character's right."""
	v = p - CAMERA
	ahead = max(-v.y, 0.05)
	return (math.degrees(math.atan2(-v.x, ahead)), math.degrees(math.atan2(v.z, math.hypot(ahead, v.x))), v.length)


def from_view(across, up, dist):
	a, u = math.radians(across), math.radians(up)
	return CAMERA + dist * Vector((-math.sin(a) * math.cos(u), -math.cos(a) * math.cos(u), math.sin(u)))


def hand_limits(side, ref_hand):
	"""Across/up/distance limits of an arm's hand, widened to hold the reference (idle) hand."""
	sgn = 1.0 if side == 'R' else -1.0			# across, + outward
	a, u, d = view_of(ref_hand)
	a *= sgn
	across = (min(HAND_ACROSS[0], a - 5.0), max(HAND_ACROSS[1], a + 5.0))
	up = (min(HAND_UP[0], u - 5.0), max(HAND_UP[1], u + 5.0))
	dist = (min(HAND_DIST[0], d - 0.1), max(HAND_DIST[1], d + 0.1))
	return sgn, across, up, dist


def solve_arm(arm, P, side, target, hand_rot, grip):
	"""Two-bone IK of one arm on pose matrices P (armature space): the wrist (Hand head) to target, the elbow towards
	ELBOW_HINT, the hand turned to hand_rot, the item held with grip (Hand-to-Item matrix). Returns new pose matrices
	for UpperArm, LowerArm, Hand, HandJoint and Item of that side."""
	ua, la, hd, hj, it = ('UpperArm.' + side, 'LowerArm.' + side, 'Hand.' + side, 'HandJoint.' + side, 'Item.' + side)
	S, E0, W0 = P[ua].translation, P[la].translation, P[hd].translation
	l1, l2 = (E0 - S).length, (W0 - E0).length
	d = target - S
	D = min(max(d.length, abs(l1 - l2) + 1e-3), (l1 + l2) * 0.995)
	dn = d.normalized()
	a = (l1 * l1 - l2 * l2 + D * D) / (2 * D)
	h = math.sqrt(max(l1 * l1 - a * a, 0.0))
	sgn = 1.0 if side == 'L' else -1.0				# left arm outward is +X
	hint = Vector((sgn * ELBOW_HINT[0], ELBOW_HINT[1], ELBOW_HINT[2]))
	perp = hint - hint.dot(dn) * dn
	perp = perp.normalized() if perp.length > 1e-6 else Vector((0, 0, -1))
	E = S + dn * a + perp * h
	W = S + dn * D
	R1 = (E0 - S).normalized().rotation_difference((E - S).normalized())
	UA = Matrix.Translation(S) @ (R1.to_matrix() @ P[ua].to_3x3()).to_4x4()
	E1 = S + R1 @ (E0 - S)
	R2 = (R1 @ (W0 - E0)).normalized().rotation_difference((W - E1).normalized())
	LA = Matrix.Translation(E1) @ ((R2 @ R1).to_matrix() @ P[la].to_3x3()).to_4x4()
	W1 = E1 + (R2 @ R1) @ (W0 - E0)
	HD = Matrix.Translation(W1) @ hand_rot.to_matrix().to_4x4()
	turn = hand_rot.to_matrix() @ P[hd].to_3x3().inverted()		# how the hand turned, to carry the thumb with it
	HJ = Matrix.Translation(W1 + turn @ (P[hj].translation - W0)) @ (turn @ P[hj].to_3x3()).to_4x4()
	IT = HD @ grip
	return {ua: UA, la: LA, hd: HD, hj: HJ, it: IT}


def spread_twist(arm, P, new, side, share):
	"""How far the solved hand turns around the forearm, in radians, and (with a share) the arm with that turn spread over
	it: the upper arm and the forearm roll around their own lines, so the wrist and the elbow stay where they are.
	A wrist that takes the whole turn looks wrung: the mesh pinches there."""
	ua, la, hd = 'UpperArm.' + side, 'LowerArm.' + side, 'Hand.' + side
	q = ((new[la] @ rest_in_parent(arm, hd)).inverted() @ new[hd]).to_quaternion()
	twist = 2 * math.atan2(q.y, q.w)
	twist = (twist + math.pi) % (2 * math.pi) - math.pi
	if share is None:
		return twist, new
	out = dict(new)
	S, E, W = new[ua].translation, new[la].translation, new[hd].translation
	for b, at, end, turn in ((ua, S, E, share * TWIST_SPREAD / 2), (la, E, W, share * TWIST_SPREAD)):
		out[b] = Matrix.Translation(at) @ Quaternion((end - at).normalized(), turn).to_matrix().to_4x4() @ Matrix.Translation(-at) @ new[b]
	return twist, out


def write_channels(arm, act, n, vals, groups):
	ad = arm.animation_data or arm.animation_data_create()
	ad.action = act
	ad.action_slot = act.slots[SLOT]
	for layer in act.layers:
		for strip in layer.strips:
			for cb in strip.channelbags:
				if cb.slot.identifier == SLOT:
					for fc in list(cb.fcurves):
						cb.fcurves.remove(fc)
	for key, v in vals.items():
		fc = act.fcurve_ensure_for_datablock(arm, key[0], index=key[1], group_name=groups.get(key) or (bone_of(key[0]) or ''))
		fc.keyframe_points.add(n)
		fc.keyframe_points.foreach_set('co', [x for t in range(n) for x in (float(t), float(v[t]))])
		for kp in fc.keyframe_points:
			kp.interpolation = 'LINEAR'
		fc.update()
	act.frame_range = (0, n - 1)
	ad.action = None


def view_dir(v):
	"""A (right, up, ahead) direction as the camera sees it, in armature space."""
	return Vector((-v[0], -v[2], v[1])).normalized()


def hand_turn(arm, fingers, palm):
	"""The right hand's armature-space rotation with the fingers and the palm pointing there (armature-space directions).
	At rest the arm hangs: the fingers follow the Hand bone and the palm faces the body (+X)."""
	def frame(along, face):
		y = along.normalized()
		x = (face - y * face.dot(y)).normalized()
		return Matrix((x, y, x.cross(y))).transposed()
	bone = arm.data.bones['Hand.R']
	rest = frame((bone.tail_local - bone.head_local), Vector((1, 0, 0)))
	return (frame(fingers, palm) @ rest.transposed() @ bone.matrix_local.to_3x3()).to_quaternion()


def smooth_keys(keys, n):
	"""Vectors keyed by frame, [(frame, vector)], joined by a monotone cubic."""
	from fp_steady import pchip
	cols = [pchip([k[0] for k in keys], [k[1][i] for k in keys], n) for i in range(len(keys[0][1]))]
	return [tuple(float(c[t]) for c in cols) for t in range(n)]


def make_path(arm, fp_name, src_name, style):
	"""A 'path' clip: PATH_BODY held, with the right arm solved along its FP_PATHS keys."""
	n = Clip(arm, src_name).n
	body = Clip(arm, PATH_BODY[0])
	at = PATH_BODY[1] % body.n
	B = body.pose[at]
	idle = Clip(arm, STYLE_REF[style][1])
	side = 'R'
	bones = [b + side for b in ('UpperArm.', 'LowerArm.', 'Hand.', 'HandJoint.', 'Item.')]
	curled = [b for b in idle.pose[0] if b.startswith(FINGERS) and b.endswith('.' + side) and idle.has_quat(b)]
	rest = lambda b: rest_in_parent(arm, b)
	local = lambda P, b: (P[arm.data.bones[b].parent.name] @ rest(b)).inverted() @ P[b]
	grip = arm.data.bones['Hand.R'].matrix_local.inverted() @ arm.data.bones['Item.R'].matrix_local

	keys = FP_PATHS[fp_name]
	shown = [k for k in keys if k[1] != HIDDEN]
	hidden = [k[0] for k in keys if k[1] == HIDDEN]
	wrist = smooth_keys([(k[0], B['Hand.' + side].translation if k[1] == HIDDEN else from_view(*k[1])) for k in keys], n)
	fingers = smooth_keys([(k[0], view_dir(k[2])) for k in shown], n)
	palm = smooth_keys([(k[0], view_dir(k[3])) for k in shown], n)
	curl = smooth_keys([(k[0], (0.0,) if k[1] == HIDDEN else (k[4],)) for k in keys], n)

	def weight(t):			# 0 where the arm is hidden, 1 once the designed one took over
		w = 1.0
		for h in hidden:
			before = h > shown[0][0]		# hidden after the keys, or before them
			w = min(w, smoother(((h - t) if before else (t - h)) / PATH_EASE) if (t < h) == before else 0.0)
		return w

	vals = {k: [v[at]] * n for k, v in body.vals.items()}
	groups = dict(body.groups)
	out = {b: [] for b in ['Shoulder.' + side] + bones + curled}
	last_twist = None
	for t in range(n):
		w = weight(t)
		P = dict(B)
		q0, q1 = body.quat('Shoulder.' + side, at), idle.quat('Shoulder.' + side, 0)
		if q0.dot(q1) < 0:
			q1.negate()
		shoulder = (Vector((0, 0, 0)), q0.slerp(q1, smoother(w)))
		out['Shoulder.' + side].append(shoulder)
		sh = 'Shoulder.' + side
		P[sh] = P['UpperTorso'] @ rest(sh) @ shoulder[1].to_matrix().to_4x4()
		for b in bones:
			P[b] = P[arm.data.bones[b].parent.name] @ rest(b) @ local(B, b)
		new = solve_arm(arm, P, side, Vector(wrist[t]), hand_turn(arm, Vector(fingers[t]), Vector(palm[t])), grip)
		twist = spread_twist(arm, P, new, side, None)[0]
		if last_twist is not None:		# the same turn as the frame before, not the one the other way around
			twist += 2 * math.pi * round((last_twist - twist) / (2 * math.pi))
		last_twist = twist
		new = spread_twist(arm, P, new, side, twist)[1]
		parent = dict(P)
		for b in bones:				# parent before child
			par = parent[arm.data.bones[b].parent.name] @ rest(b)
			loc0, a, _ = local(B, b).decompose()
			loc1, z, _ = (par.inverted() @ new[b]).decompose()
			if a.dot(z) < 0:
				z.negate()
			q, loc = a.slerp(z, w), loc0.lerp(loc1, w)
			if out[b] and q.dot(out[b][-1][1]) < 0:
				q.negate()
			out[b].append((loc, q))
			parent[b] = par @ Matrix.Translation(loc) @ q.to_matrix().to_4x4()
		for b in curled:
			out[b].append((None, body.quat(b, at).slerp(idle.quat(b, 0), curl[t][0]) if body.has_quat(b) else Quaternion().slerp(idle.quat(b, 0), curl[t][0])))
	for b, rows in out.items():
		for i in range(4):
			vals[('pose.bones["%s"].rotation_quaternion' % b, i)] = [q[i] for _, q in rows]
		if b in bones and (body.has_loc(b) or max(loc.length for loc, _ in rows) > 1e-5):
			for i in range(3):
				vals[('pose.bones["%s"].location' % b, i)] = [loc[i] for loc, _ in rows]
	act = bpy.data.actions.get(fp_name)
	if act is None:
		act = bpy.data.actions[src_name].copy()		# a new clip: its channels are replaced below
		act.name = fp_name
		for k in list(act.keys()):
			del act[k]
	act.use_fake_user = True
	write_channels(arm, act, n, vals, groups)
	return {'fp': fp_name, 'from': src_name, 'mode': 'path', 'frames': n - 1}


def make(arm, fp_name, src_name, mode, style, refs):
	if mode == 'path':
		return make_path(arm, fp_name, src_name, style)
	src = Clip(arm, src_name)
	ref_tp, ref_fp, offsets, anchor_old, kept, M0 = refs[style]
	M = [anchor_old @ a.inverted() for a in anchors_of(src)]		# camera on the chest: whole-body move per frame
	n = src.n
	vals = {k: list(v) for k, v in src.vals.items()}
	groups = dict(src.groups)

	def weight(t):
		u = t / max(1, n - 1)
		if mode == 'in':
			return smoother((u - 0.25) / 0.75)
		if mode == 'out':
			return 1.0 - smoother(u / 0.75)
		return 1.0

	# 1. Root bones (Hips, IK targets and poles) moved with the anchor
	for b in arm.data.bones:
		if b.parent is not None:
			continue
		qs, ls = [], []
		for t in range(n):
			loc, q, _ = (b.matrix_local.inverted() @ M[t] @ src.pose[t][b.name]).decompose()
			if qs and q.dot(qs[-1]) < 0:
				q.negate()
			qs.append(q); ls.append(loc)
		for i in range(4):
			vals[('pose.bones["%s"].rotation_quaternion' % b.name, i)] = [q[i] for q in qs]
		for i in range(3):
			vals[('pose.bones["%s"].location' % b.name, i)] = [l[i] for l in ls]

	# 2. Arms: the style's framing turn; a run holds the FP idle pose
	for side in 'LR':
		for bone in arm_chain(arm, side):
			if not src.has_quat(bone) or bone not in offsets:
				continue
			qpath = 'pose.bones["%s"].rotation_quaternion' % bone
			D, target = offsets[bone]
			if mode == 'run' and bone.startswith('Shoulder.'):
				par = (M[0] @ src.pose[0]['UpperTorso']).to_quaternion()
				target = (par @ rest_in_parent(arm, bone).to_quaternion()).inverted() @ ref_fp.pose[0][bone].to_quaternion()
			new = []
			for t in range(n):
				q = Quaternion(target) if mode == 'run' else Quaternion().slerp(D, weight(t)) @ src.quat(bone, t)
				q.normalize()
				if new and q.dot(new[-1]) < 0:
					q.negate()
				new.append(q)
			for i in range(4):
				vals[(qpath, i)] = [q[i] for q in new]
			if bone.startswith('Item.') and src.has_loc(bone) and ref_fp.has_loc(bone):
				dl = ref_fp.loc(bone) - ref_tp.loc(bone, 0)
				for i in range(3):
					key = ('pose.bones["%s"].location' % bone, i)
					vals[key] = [ref_fp.loc(bone)[i]] * n if mode == 'run' else [vals[key][t] + weight(t) * dl[i] for t in range(n)]

	if mode == 'run':
		# "Run Forward" does not close exactly: spread its end-to-start gap over the cycle, so the FP loop is seamless
		for key, v in vals.items():
			gap = v[-1] - v[0]
			vals[key] = [v[t] - gap * t / (n - 1) for t in range(n)]

	act = bpy.data.actions[fp_name]
	write_channels(arm, act, n, vals, groups)

	# 3. FP arms by IK: per kept arm and frame, where the hand goes, how it turns, and where the weapon tip shows
	plan = {}
	swing = SWING.get(style) if fp_name.startswith('Attack') else None
	sway = SWAY.get(fp_name, 1.0)
	if mode == 'run':
		hips_z = closed_signal([src.pose[t]['Hips'].translation.z for t in range(n)])
		hips_x = closed_signal([src.pose[t]['Hips'].translation.x for t in range(n)])
	for side, (limits, grip, hand0) in kept.items():
		tip0 = tip_of(hand0 @ grip) if grip is not None else None
		ref_m = M0 @ ref_tp.pose[0]['Hand.' + side]
		ref_tip = tip_of(M0 @ ref_tp.pose[0]['Item.' + side])
		k_move, k_turn = FOLLOW['weapon' if grip is not None else 'fist']
		rows = []
		if mode == 'run':
			pump = RUN_PUMP.get(style)
			if pump:
				swing_y = closed_signal([-(M[t] @ src.pose[t]['Hand.' + side]).translation.y for t in range(n)])
			for t in range(n):
				bob = Vector((RUN_BOB[0] * hips_x[t], 0.0, RUN_BOB[1] * hips_z[t]))
				want = fov_framed(hand0.translation) + bob
				if pump:
					want += Vector((0.0, -pump[1] * swing_y[t], pump[0] * swing_y[t]))
				tip = None
				if tip0 is not None:
					lag = (t - RUN_BOB[2]) % (n - 1)		# the cycle's last frame repeats its first
					tip = fov_framed(tip0) + Vector((RUN_BOB[0] * hips_x[lag], 0.0, RUN_BOB[1] * hips_z[lag]))
				rows.append((want, hand0.to_quaternion(), tip))
		else:
			for t in range(n):
				m = M[t] @ src.pose[t]['Hand.' + side]
				if swing:
					tp_tip = tip_of(M[t] @ src.pose[t]['Item.' + side])
					rows.append(swing_place(hand0, tip0, m.translation, tp_tip, ref_m.translation, ref_tip, swing))
					continue
				move = m.translation - ref_m.translation
				move.x *= sway
				turn = m.to_quaternion() @ ref_m.to_quaternion().inverted()
				if turn.w < 0:
					turn.negate()
				rot = Quaternion().slerp(turn, k_turn) @ hand0.to_quaternion()
				tip = None
				if tip0 is not None and sway < 1.0:		# the tip's sway across cut like the hand's
					a, u, _ = view_of(tip_of(Matrix.Translation(hand0.translation + k_move * move) @ rot.to_matrix().to_4x4() @ grip))
					a0, _, d0 = view_of(tip0)
					tip = from_view(a0 + sway * (a - a0), u, d0)
				rows.append((hand0.translation + k_move * move, rot, tip))
		plan[side] = rows
	moved = fp_arms(arm, act, n, kept, weight, plan)
	report = {'fp': fp_name, 'from': src_name, 'mode': mode, 'frames': n - 1, 'hand_moved': moved}
	if mode in ('in', 'out'):
		report['join_gap_deg'] = blend_to_pose(arm, act, n, STYLE_REF[style][1], 'end' if mode == 'in' else 'start')
	elif fp_name in JOIN_END:
		report['join_gap_deg'] = blend_to_pose(arm, act, n, STYLE_REF[style][1], 'end')
	return report


def fp_arms(arm, act, n, kept, weight, plan):
	"""Step 3 on the written action: re-solves each kept arm, frame by frame, from its plan (hand target, hand turn,
	and where the weapon tip should show, or None), and rewrites its channels (a key on every frame). Returns, per
	arm, how far the softly limited hand was moved at most."""
	ad = arm.animation_data
	ad.action = act
	ad.action_slot = act.slots[SLOT]
	frames = []
	for t in range(n):
		bpy.context.scene.frame_set(t)
		frames.append({pb.name: pb.matrix.copy() for pb in arm.pose.bones})
	fcs = channels(act)
	moved = {}
	for side, (limits, grip, hand0) in kept.items():
		bones = [b + side for b in ('UpperArm.', 'LowerArm.', 'Hand.', 'HandJoint.', 'Item.')]
		out = {b: ([], []) for b in bones}
		far = 0.0
		fix = aim_fix(limits, grip, hand0)
		for t, P in enumerate(frames):
			w = weight(t)
			W0 = P['Hand.' + side].translation
			want, hand_rot, tip = plan[side][t]
			target = clamp_view(want, limits)
			if tip is not None:
				hand_rot = aim_hand(target, hand_rot, grip, hand0, tip, fix)
			g = grip if grip is not None else P['Hand.' + side].inverted() @ P['Item.' + side]
			new = solve_arm(arm, P, side, target, hand_rot, g)
			far = max(far, (target - W0).length * w)
			parent = dict(P)
			for b in bones:					# parent before child: UpperArm, LowerArm, then the hand's bones
				par = parent[arm.data.bones[b].parent.name]
				wb = w
				if grip is not None and b.startswith('Item.'):
					new[b] = parent['Hand.' + side] @ grip		# a held weapon keeps its FP grip on every frame
					wb = 1.0
				full = (par @ rest_in_parent(arm, b)).inverted() @ new[b]
				orig = (P[arm.data.bones[b].parent.name] @ rest_in_parent(arm, b)).inverted() @ P[b]
				loc0, q0, _ = orig.decompose()
				loc1, q1, _ = full.decompose()
				if q1.dot(q0) < 0:
					q1.negate()
				q = q0.slerp(q1, wb)
				loc = loc0.lerp(loc1, wb)
				qs, ls = out[b]
				if qs and q.dot(qs[-1]) < 0:
					q.negate()
				qs.append(q); ls.append(loc)
				parent[b] = par @ rest_in_parent(arm, b) @ (Matrix.Translation(loc) @ q.to_matrix().to_4x4())
		for b in bones:
			qs, ls = out[b]
			for i in range(4):
				key = ('pose.bones["%s"].rotation_quaternion' % b, i)
				fc = fcs.get(key) or act.fcurve_ensure_for_datablock(arm, key[0], index=i, group_name=b)
				write_curve(fc, [q[i] for q in qs])
			if max(l.length for l in ls) > 1e-5 or ('pose.bones["%s"].location' % b, 0) in fcs:
				for i in range(3):
					key = ('pose.bones["%s"].location' % b, i)
					fc = fcs.get(key) or act.fcurve_ensure_for_datablock(arm, key[0], index=i, group_name=b)
					write_curve(fc, [l[i] for l in ls])
		moved[side] = round(far, 3)
	ad.action = None
	return moved


def tip_of(item):
	"""The point BLADE along a held item's Y axis (its shaft)."""
	return item.translation + (item.to_3x3() @ Vector((0, 1, 0))).normalized() * BLADE


def clamp_view(p, limits):
	sgn, across_lim, up_lim, dist_lim = limits
	a, u, d = view_of(p)
	a2 = sgn * soft_clamp(sgn * a, across_lim[0], across_lim[1], SOFT_DEG)
	u2 = soft_clamp(u, up_lim[0], up_lim[1], SOFT_DEG)
	d2 = soft_clamp(d, dist_lim[0], dist_lim[1], SOFT_DIST)
	return from_view(a2, u2, d2)


def aim_dir(head, tip):
	"""Direction from the item's head to where the camera should see its tip: the point on the camera ray through
	tip that is BLADE from head, the far one (the weapon points away from the camera rather than at it)."""
	u = (tip - CAMERA).normalized()
	w = CAMERA - head
	b = u.dot(w)
	disc = b * b - w.length_squared + BLADE * BLADE
	s = -b + math.sqrt(disc) if disc > 0 else -b
	return (CAMERA + u * s - head).normalized()


def blade_of(rot, grip):
	return (rot.to_matrix() @ grip.to_3x3() @ Vector((0, 1, 0))).normalized()


def aim_fix(limits, grip, hand0):
	"""The turn that makes aim_dir give back the old FP idle's own weapon direction at the idle, so a planned clip
	matches the idle exactly where its plan does."""
	if grip is None:
		return Quaternion()
	target = clamp_view(hand0.translation, limits)
	head = target + (hand0 @ grip).translation - hand0.translation
	return aim_dir(head, tip_of(hand0 @ grip)).rotation_difference(blade_of(hand0.to_quaternion(), grip))


def aim_hand(target, rot, grip, hand0, tip, fix):
	"""Turns the hand (smallest turn) so its weapon points at tip as the camera sees it."""
	head = target + (hand0 @ grip).translation - hand0.translation
	want = fix @ aim_dir(head, tip)
	return blade_of(rot, grip).rotation_difference(want) @ rot


def swing_place(hand0, tip0, tp_hand, tp_tip, tp_hand0, tp_tip0, swing):
	"""A weapon attack's hand and tip for one frame: the third-person swing as the camera would see it (view angles
	from its idle), scaled by the style's SWING shares around the FP idle."""
	k_across, k_up, k_dist, extra = swing
	ha, hu, hd = view_of(tp_hand)
	ha0, hu0, hd0 = view_of(tp_hand0)
	ta, tu, _ = view_of(tp_tip)
	ta0, tu0, _ = view_of(tp_tip0)
	fa, fu, fd = view_of(hand0.translation)
	amount = min(1.0, math.hypot(ha - ha0, hu - hu0) / 25.0)
	want = from_view(fa + k_across * (ha - ha0), fu + k_up * (hu - hu0), fd + k_dist * (hd - hd0) + extra * amount)
	ga, gu, gd = view_of(tip0)
	(a_lo, a_hi), (u_lo, u_hi) = SWING_TIP
	e = SOFT_DEG + 1.0		# the idle tip stays exactly where it is
	a_lo, a_hi, u_lo, u_hi = min(a_lo, ga - e), max(a_hi, ga + e), min(u_lo, gu - e), max(u_hi, gu + e)
	tip = from_view(soft_clamp(ga + k_across * (ta - ta0), a_lo, a_hi, SOFT_DEG),
		soft_clamp(gu + k_up * (tu - tu0), u_lo, u_hi, SOFT_DEG), gd)
	return want, hand0.to_quaternion(), tip


def fov_framed(p):
	"""Where p must be so that at the run's wider view it shows where it shows at the normal view."""
	v = p - CAMERA
	ahead = -v.y
	k = math.tan(math.radians(RUN_FOV / 2)) / math.tan(math.radians(VIEW_FOV / 2))
	sx, sy = -v.x / ahead * k, v.z / ahead * k
	return CAMERA + Vector((-sx, -1.0, sy)).normalized() * v.length


def closed_signal(v):
	"""A looping signal made seamless (end-to-start gap spread over the cycle), centred and scaled to -1..1."""
	v = np.array(v, dtype=float)
	v = v - (v[-1] - v[0]) * np.linspace(0.0, 1.0, len(v))
	v = v - v.mean()
	m = np.abs(v).max()
	return v / m if m > 1e-9 else v


def write_curve(fc, v):
	n = len(v)
	if len(fc.keyframe_points) != n:
		fc.keyframe_points.clear()
		fc.keyframe_points.add(n)
	fc.keyframe_points.foreach_set('co', [x for t in range(n) for x in (float(t), float(v[t]))])
	for kp in fc.keyframe_points:
		kp.interpolation = 'LINEAR'
	fc.update()


def blend_to_pose(arm, act, n, ref_name, which):
	"""Makes the clip's end (or start) exactly the first frame of ref_name, the style's (new) FP idle: each channel's
	difference to it there is added back with a weight that fades over JOIN_SHARE of the clip (quaternions turned
	by the slerped difference). Returns the bones it had to turn most, in degrees."""
	ref = channels(bpy.data.actions[ref_name])
	fcs = channels(act)
	edge = n - 1 if which == 'end' else 0
	span = max(1.0, JOIN_SHARE * (n - 1))

	def w(t):
		d = (n - 1 - t) if which == 'end' else t
		return 1.0 - smoother(d / span)

	gaps = {}
	done = set()
	for (path, idx), fc in fcs.items():
		if (path, idx) in done or (path, idx) not in ref:
			continue
		if path.endswith('rotation_quaternion'):
			keys = [(path, i) for i in range(4)]
			if not all(k in fcs and k in ref for k in keys):
				continue
			series = [[fcs[k].evaluate(t) for t in range(n)] for k in keys]
			qe = Quaternion([series[i][edge] for i in range(4)])
			delta = Quaternion([ref[k].evaluate(0) for k in keys]) @ qe.inverted()
			if delta.w < 0:
				delta.negate()
			gaps[bone_of(path) or path] = math.degrees(delta.angle)
			for t in range(n):
				q = Quaternion().slerp(delta, w(t)) @ Quaternion([series[i][t] for i in range(4)])
				q.normalize()
				for i in range(4):
					series[i][t] = q[i]
			for i, k in enumerate(keys):
				write_curve(fcs[k], series[i])
				done.add(k)
		else:
			vals = [fc.evaluate(t) for t in range(n)]
			diff = ref[(path, idx)].evaluate(0) - vals[edge]
			if path.endswith('rotation_euler'):
				diff = (diff + math.pi) % (2 * math.pi) - math.pi
			write_curve(fc, [vals[t] + w(t) * diff for t in range(n)])
			done.add((path, idx))
	top = sorted(gaps.items(), key=lambda kv: -kv[1])[:4]
	return {k: round(v, 1) for k, v in top}


def style_refs(arm, styles):
	"""Per style: its third-person reference pose, the old FP reference pose, the old FP camera anchor, per arm bone
	the framing turn D that takes the third-person reference onto the old FP one, and the arms kept in view (with
	their hand limits and the item's grip)."""
	if not os.path.exists(REF_FILE):
		raise SystemExit('No %s: run once with --make-ref on a file holding the old hand-made FP idles' % REF_FILE)
	with open(REF_FILE, encoding='utf-8') as f:
		idles = json.load(f)['idles']
	refs = {}
	for style in styles:
		tp_name, fp_name = STYLE_REF[style]
		ref_tp, ref_fp = Clip(arm, tp_name), RefPose(idles[fp_name])
		anchor_old = ref_fp.pose[0]['Neck'].copy()
		M0 = anchor_old @ anchors_of(ref_tp)[0].inverted()
		offsets = {}
		for side in 'LR':
			for bone in arm_chain(arm, side):
				if not (ref_tp.has_quat(bone) and ref_fp.has_quat(bone)):
					continue
				if bone.startswith('Shoulder.'):
					par = (M0 @ ref_tp.pose[0]['UpperTorso']).to_quaternion()
					target = (par @ rest_in_parent(arm, bone).to_quaternion()).inverted() @ ref_fp.pose[0][bone].to_quaternion()
				else:
					target = ref_fp.quat(bone)
				D = target @ ref_tp.quat(bone, 0).inverted()
				D.normalize()
				if D.w < 0:
					D.negate()
				offsets[bone] = (D, target)
		P0 = ref_fp.pose[0]
		kept = {}
		for sd in 'LR':
			pts = [P0['Hand.' + sd].translation]
			weapon = WEAPON_SIDE[style] == sd
			if weapon:
				it = P0['Item.' + sd]
				pts += [it.translation + (it.to_3x3() @ Vector((0, 1, 0))).normalized() * k for k in (0.25, 0.5, 0.75, 1.0)]
			if any(on_screen(p) for p in pts):
				grip = (P0['Hand.' + sd].inverted() @ P0['Item.' + sd]) if weapon else None
				hand0 = placed_hand(P0['Hand.' + sd], sd, style)
				kept[sd] = (hand_limits(sd, hand0.translation), grip, hand0)
		refs[style] = (ref_tp, ref_fp, offsets, anchor_old, kept, M0)
	return refs


def placed_hand(hand, side, style):
	"""The old FP idle's hand moved by HAND_SPREAD and STYLE_PLACE (its turn kept)."""
	out_sgn = 1.0 if side == 'R' else -1.0		# view across: + to the character's right
	p = hand.translation + Vector((HAND_SPREAD.get(style, 0.0) * -out_sgn, 0, 0))
	da, du, dd = STYLE_PLACE.get(style, (0.0, 0.0, 0.0))
	a, u, d = view_of(p)
	return Matrix.Translation(from_view(a + out_sgn * da, u + du, d + dd)) @ hand.to_quaternion().to_matrix().to_4x4()


def on_screen(p):
	v = p - CAMERA
	ahead = -v.y
	if ahead <= 0.05:
		return False
	return abs(math.degrees(math.atan2(-v.x, ahead))) <= 53.0 and abs(math.degrees(math.atan2(v.z, ahead))) <= 30.0


def main():
	args = parse_args()
	arm = bpy.data.objects[ARMATURE]
	# The poses are read by playing the frames, so the armature must be in Pose Position while this runs (the file may
	# be saved in Rest Position); the setting is put back before saving.
	pose_position = arm.data.pose_position
	arm.data.pose_position = 'POSE'
	global CHEST_TO_NECK
	CHEST_TO_NECK = arm.data.bones['UpperTorso'].matrix_local.inverted() @ arm.data.bones['Neck'].matrix_local
	if args.make_ref:
		make_reference(arm)
		arm.data.pose_position = pose_position
		return
	todo = [s.strip() for s in args.only.split(',')] if args.only else [n for n in FP_CLIPS if n not in HAND_MADE]
	if not args.only:
		print('MAKE_FP skipped (hand-made, name them in --only to remake):', ', '.join(HAND_MADE))
	for name in todo:
		if name not in FP_CLIPS:
			raise SystemExit('"%s" is not an FP clip this script knows: %s' % (name, ', '.join(FP_CLIPS)))
		if name not in bpy.data.actions and name not in FP_PATHS:
			raise SystemExit('No action named "%s" in the file' % name)
	refs = style_refs(arm, sorted({FP_CLIPS[n][2] for n in todo}))
	for name in todo:
		src, mode, style = FP_CLIPS[name]
		print('MAKE_FP', make(arm, name, src, mode, style, refs))
	arm.data.pose_position = pose_position
	if args.in_place:
		bpy.ops.wm.save_mainfile()
	else:
		bpy.ops.wm.save_as_mainfile(filepath=args.out, copy=False)


main()
