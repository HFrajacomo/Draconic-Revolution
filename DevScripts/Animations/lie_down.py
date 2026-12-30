"""
Makes a death (or any fall) clip end lying flat on the ground. Takes are recorded falling onto a mattress, so a converted
fall stops propped at an angle; this carries the fall through to the floor and keeps the motion before it.

Run headless with Blender (5.1), on the file that holds the clip, with Blender closed:
	blender -b goblin_review.blend --python lie_down.py -- --action "Goblin Death" --in-place
	blender -b goblin_review.blend --python lie_down.py -- --action "Goblin Death" --out test.blend
	blender -b characters_review.blend --python lie_down.py -- --action "Player Death" --in-place
	        --meshes "C3_Head,C3_Face,C3_Torso,C3_Legs,C3_Feet,C3_Top_Gloves,C3_Ears_Human,C3_Ears_Elven,C3_Ears_Orcish"

	--action      the clip to change (converted by process_take.py, or any clip of CharacterArmature)
	--fall-start  frame where the fall begins (default: where the hips start their drop into the landing: going back from
	              their fastest drop, the last frame they sink faster than FALL_SPEED)
	--land        frame where the body hits the ground (default: LAND_SECONDS after --fall-start)
	--face        up or down: how the body lies (default: the way the chest faces on the clip's last frame)
	--head-turn   degrees the head turns to the side once down, + to its left, - to its right (default: HEAD_TURN, to
	              the side it already turns to on the last frame); the head stops turning where an ear meets the floor
	--meshes      comma-separated meshes the pose is fitted to (default: the shown meshes skinned to the armature). For
	              a modular character, name the body and every ear variant, and leave out hair and horns, which vary
	              per character and may touch the floor
	--straight-head  only straightens the head of clips that are already laid down (--action takes several, separated by
	              commas): see below
	--in-place    save into the opened file (Blender keeps the previous file as .blend1)
	--out         save as this file instead

The lying pose is the rig's rest pose (an A pose) turned to lie along the way the clip falls (the head goes where the
clip's head goes on its last frame), with the feet where they were planted when the fall began, the body pivoting
over them. It is then relaxed and fitted to the mesh, so nothing goes through the floor and nothing floats:
	- the back rests on the floor
	- the legs roll outward (LEG_ROLL), the knees bend a little (KNEE_BEND), the feet point (FOOT_POINT) and are lowered
	  until the heels (or the backs of the legs) touch the floor
	- the arms keep the A pose with a slight bend at the elbow (ELBOW_BEND), turned down until the hands (or the backs
	  of the arms) touch the floor
	- the neck bends forward until the head rests on the floor (a big head would otherwise hold the shoulders up), and
	  the head turns to the side until an ear meets the floor
The clip blends into it: the body topples over the feet, speeding up like a fall, and hits the ground at --land; the
feet lift and swing into place as it goes (FEET_LIFT), and the arms and the head settle LIMB_SETTLE frames after (an arm
or the head that would go through the floor on the way settles sooner instead; anything else lifts the body there).
The held items follow the hands. Every channel gets a key on every frame. A clip is laid down once (the action is
marked); to do it again, convert the take again (process_take.py --reuse). The Pose / Rest Position setting is kept.

--straight-head: a big, blocky head can't be bent clear of the floor without looking propped up. This lines the head up with
the spine instead, facing the sky, so the whole body lies flat. The back of the head then sinks a little into the floor
(printed as head_sink). In the fall, the head straightens as the body topples and is straight when it lands. In a clip that only
holds the pose (like Player Fallen, a copy of the last frame), every frame is straight. Only the Neck's rotation changes:
	blender -b Characters.blend --python lie_down.py -- --action "Player Death,Player Fallen" --straight-head --in-place
"""
import argparse
import math
import os
import sys

import bpy
from mathutils import Euler, Matrix, Quaternion, Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import retarget_mocap as rm

FALL_SPEED = 0.2		# the fall begins where the hips sink faster than this share of their rest height per second
LAND_SECONDS = 0.45		# from the start of the fall to the ground (a body toppling from a lean takes about this long)
KNEE_BEND = {'L': 18.0, 'R': 8.0}		# degrees each knee stays bent, lying
LEG_ROLL = {'L': 30.0, 'R': 22.0}		# degrees each leg rolls outward, lying (knee and toes turn out)
FOOT_POINT = 20.0		# degrees the relaxed feet point, lying
ELBOW_BEND = {'L': 12.0, 'R': 18.0}		# degrees each elbow stays bent, lying (the arms are otherwise in the A pose)
HEAD_TURN = 25.0		# most the head turns to the side, lying (degrees)
FEET_LIFT = 0.25		# the feet lift this high (rig units) halfway through their swing
LIMB_SETTLE = 6		# frames after --land in which the arms and the head settle
LIMB_STEP = 0.15		# an arm or the head settling sooner (to stay out of the floor) moves at most this share of the way a frame
LEG_SETTLE = 4		# frames after --land in which the legs settle
MARK = 'lie_down'		# set on the action once it is laid down
ARMATURE = 'CharacterArmature'
HAND_GROUPS = ('Hand', 'HandJoint', 'Thumb', 'Fingers', 'FingerTips', 'Index', 'IndexTip')
TORSO_GROUPS = ('Hips', 'LowerTorso', 'UpperTorso', 'Shoulder.L', 'Shoulder.R')


def parse_args():
	argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
	ap = argparse.ArgumentParser(prog='lie_down.py')
	ap.add_argument('--action', required=True)
	ap.add_argument('--fall-start', type=int, default=None)
	ap.add_argument('--land', type=int, default=None)
	ap.add_argument('--face', choices=('up', 'down'), default=None)
	ap.add_argument('--head-turn', type=float, default=None)
	ap.add_argument('--meshes', default=None)
	ap.add_argument('--straight-head', action='store_true')
	ap.add_argument('--in-place', action='store_true')
	ap.add_argument('--out', default=None)
	args = ap.parse_args(argv)
	if not args.in_place and not args.out:
		ap.error('give --out <file.blend>, or --in-place to write the opened file')
	return args


def smoothstep(x):
	x = min(1.0, max(0.0, x))
	return x * x * (3 - 2 * x)


def slerp_vec(a, b, w):
	"""Turns direction a toward direction b by share w (both unit vectors)"""
	ang = a.angle(b, 0.0)
	if ang < 1e-6:
		return a.copy()
	axis = a.cross(b)
	if axis.length < 1e-9:
		axis = a.orthogonal()
	return Quaternion(axis.normalized(), ang * w) @ a


class Body:
	"""The meshes the pose is fitted to (named, or the shown ones skinned to the armature), each vertex sorted by the
	bone that moves it most, measured in armature space. Hidden ones are shown while this runs (restore() hides them)."""
	def __init__(self, arm, names=None):
		self.arm = arm
		self.parts = []
		self.hidden = []
		skinned = [ob for ob in bpy.data.objects if ob.type == 'MESH' and any(m.type == 'ARMATURE' and m.object == arm for m in ob.modifiers)]
		if names:
			missing = [n for n in names if n not in {ob.name for ob in skinned}]
			if missing:
				raise SystemExit('Not meshes skinned to %s: %s' % (arm.name, ', '.join(missing)))
			skinned = [ob for ob in skinned if ob.name in names]
		else:
			skinned = [ob for ob in skinned if not ob.hide_get() and not ob.hide_viewport]
		for ob in skinned:
			if ob.hide_get():
				self.hidden.append(ob)
				ob.hide_set(False)
			names = {g.index: g.name for g in ob.vertex_groups}
			owner = []
			for v in ob.data.vertices:
				best = max(v.groups, key=lambda e: e.weight, default=None)
				owner.append(names.get(best.group, '') if best else '')
			self.parts.append((ob, owner))
		if not self.parts:
			raise SystemExit('No mesh is skinned to %s' % arm.name)
		self.names = [ob.name for ob, _ in self.parts]

	def restore(self):
		for ob in self.hidden:
			ob.hide_set(True)

	def low(self, test):
		"""Lowest point (z) of the vertices whose bone passes test(name), as posed now"""
		bpy.context.view_layer.update()
		dg = bpy.context.evaluated_depsgraph_get()
		inv = self.arm.matrix_world.inverted()
		z = math.inf
		for ob, owner in self.parts:
			oe = ob.evaluated_get(dg)
			me = oe.to_mesh()
			M = inv @ ob.matrix_world
			for v, name in zip(me.vertices, owner):
				if test(name):
					z = min(z, (M @ v.co).z)
			oe.to_mesh_clear()
		return z


def side_of(sd, name):
	return name.endswith('.' + sd)


def solve(lo, hi, f, steps=24):
	"""The largest x in [lo, hi] with f(x) >= 0, for f falling with x (bisection); lo if none"""
	if f(hi) >= 0:
		return hi
	if f(lo) < 0:
		return lo
	for _ in range(steps):
		mid = (lo + hi) / 2
		if f(mid) >= 0:
			lo = mid
		else:
			hi = mid
	return lo


def channels(act, slot_id):
	out = {}
	for layer in act.layers:
		for strip in layer.strips:
			for cb in strip.channelbags:
				if cb.slot.identifier == slot_id:
					for fc in cb.fcurves:
						out[(fc.data_path, fc.array_index)] = fc
	return out


def straighten_head(args):
	"""Eases the Neck of clips already laid down to its rest rotation: straight along the spine when the body lands"""
	arm = next((o for o in bpy.data.objects if o.name == ARMATURE and o.library is None), None)
	if arm is None:
		raise SystemExit('The opened file has no %s of its own' % ARMATURE)
	names = [n.strip() for n in args.action.split(',')]
	for name in names:
		if name not in bpy.data.actions or not bpy.data.actions[name].get(MARK):
			raise SystemExit('"%s" is not a clip that was laid down' % name)
	pose_position = arm.data.pose_position
	arm.data.pose_position = 'POSE'
	ad = arm.animation_data or arm.animation_data_create()
	shown = (ad.action, ad.action_slot.identifier if ad.action_slot else None)
	body = Body(arm, [n.strip() for n in args.meshes.split(',')] if args.meshes else None)
	ground = min(rm.Rig(arm).sole_floor.values())
	for name in names:
		act = bpy.data.actions[name]
		slot_id = 'OB' + arm.name
		if act.slots.get(slot_id) is None:
			raise SystemExit('"%s" has no slot for %s' % (name, arm.name))
		f0, f1 = int(round(act.frame_range[0])), int(round(act.frame_range[1]))
		t0, t1 = (int(x) for x in act[MARK].split(',')[0].split()[1].split('-'))		# 'fall 18-29, up'
		if args.fall_start is not None:
			t0 = args.fall_start
		if args.land is not None:
			t1 = args.land
		held = t1 > f1		# the fall isn't in this clip: it only holds the lying pose
		fcs = channels(act, slot_id)
		curves = [fcs[('pose.bones["Neck"].rotation_quaternion', i)] for i in range(4)]
		frames = sorted({kp.co.x for fc in curves for kp in fc.keyframe_points})
		values = {}
		for f in frames:
			q = Quaternion([fc.evaluate(f) for fc in curves]).normalized()
			straight = Quaternion() if q.w >= 0 else Quaternion((-1, 0, 0, 0))		# the same rotation, on the curves' side
			values[f] = q.slerp(straight, 1.0 if held else smoothstep((f - t0) / (t1 - t0)))
		for i, fc in enumerate(curves):
			for kp in fc.keyframe_points:
				kp.co.y = values[kp.co.x][i]
			fc.update()
		ad.action = act
		ad.action_slot = act.slots[slot_id]
		sink = 0.0
		for f in range(f0, f1 + 1):
			bpy.context.scene.frame_set(f)
			sink = max(sink, ground - body.low(lambda n: n == 'Neck'))
		print('STRAIGHT_HEAD ' + str({'action': name, 'fall': 'held pose' if held else '%d-%d' % (t0, t1), 'keys': len(frames), 'head_sink': round(sink, 3)}))
	body.restore()
	ad.action = shown[0]
	if shown[0] is not None and shown[1] in shown[0].slots:
		ad.action_slot = shown[0].slots[shown[1]]
	arm.data.pose_position = pose_position
	if args.in_place:
		bpy.ops.wm.save_mainfile()
	else:
		bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(args.out), copy=True)


def main():
	args = parse_args()
	if args.straight_head:
		straighten_head(args)
		return
	arm = next((o for o in bpy.data.objects if o.name == ARMATURE and o.library is None), None)
	if arm is None:
		raise SystemExit('The opened file has no %s of its own' % ARMATURE)
	act = bpy.data.actions.get(args.action)
	if act is None:
		raise SystemExit('No action named "%s" in the file' % args.action)
	if act.get(MARK):
		raise SystemExit('"%s" is already laid down; convert its take again (process_take.py --reuse) to do it over' % args.action)
	slot_id = 'OB' + arm.name
	slot = act.slots.get(slot_id)
	if slot is None:
		raise SystemExit('"%s" has no slot for %s' % (args.action, arm.name))
	pose_position = arm.data.pose_position
	arm.data.pose_position = 'POSE'
	ad = arm.animation_data or arm.animation_data_create()
	shown = (ad.action, ad.action_slot.identifier if ad.action_slot else None)
	rig = rm.Rig(arm)
	body = Body(arm, [n.strip() for n in args.meshes.split(',')] if args.meshes else None)
	ground = min(rig.sole_floor.values())
	pb = arm.pose.bones
	scene = bpy.context.scene
	f0, f1 = int(round(act.frame_range[0])), int(round(act.frame_range[1]))
	frames = f1 - f0 + 1
	fcs = channels(act, slot_id)

	# ---- The clip as it plays
	ad.action = act
	ad.action_slot = slot
	cap = {'hips_pos': [], 'hips_rot': [], 'tilt': [], 'ankle': {s: [] for s in 'LR'}, 'foot': {s: [] for s in 'LR'},
		'pole': {s: [] for s in 'LR'}}
	for t in range(frames):
		scene.frame_set(f0 + t)
		h, n = pb['Hips'].head.copy(), pb['Neck'].head.copy()
		cap['hips_pos'].append(h)
		cap['hips_rot'].append(pb['Hips'].matrix.to_quaternion())
		cap['tilt'].append(math.degrees((n - h).angle(Vector((0, 0, 1)), 0.0)))
		for s in 'LR':
			cap['ankle'][s].append(pb['IK_KneeTarget.' + s].head.copy())
			cap['foot'][s].append(pb['Foot.' + s].matrix.to_quaternion())
			cap['pole'][s].append(pb['IK_KneePole.' + s].head.copy())
	last_neck = (pb['Neck'].head - pb['Hips'].head)
	chest_fwd = pb['UpperTorso'].matrix.to_quaternion() @ (rig.rest_rot['UpperTorso'].inverted() @ Vector((0, -1, 0)))
	head_fwd = pb['Neck'].matrix.to_quaternion() @ (rig.rest_rot['Neck'].inverted() @ Vector((0, -1, 0)))
	chest_up = pb['UpperTorso'].matrix.to_quaternion() @ (rig.rest_rot['UpperTorso'].inverted() @ Vector((0, 0, 1)))
	elbow_axis = {}
	for s in 'LR':		# the elbow's hinge: the axis of the clip's most bent frame
		qs = [Quaternion([fcs[('pose.bones["LowerArm.%s"].rotation_quaternion' % s, i)].evaluate(f0 + t) for i in range(4)]) for t in range(frames)]
		q = max(qs, key=lambda q: q.angle if q.angle <= math.pi else 2 * math.pi - q.angle)
		axis, ang = q.to_axis_angle()
		elbow_axis[s] = axis if ang <= math.pi else -axis

	if args.fall_start is not None:
		t0 = args.fall_start - f0
	else:		# a lean or a stagger before the fall moves the hips little: the fall is their fastest drop, traced back
		sink = [0.0] + [cap['hips_pos'][t - 1].z - cap['hips_pos'][t].z for t in range(1, frames)]
		limit = FALL_SPEED * rig.head['Hips'].z / rm.OUT_FPS
		t0 = max(range(frames), key=lambda t: sink[t])
		if sink[t0] <= limit:
			raise SystemExit('The hips never drop faster than %.2f of their height per second: give --fall-start' % FALL_SPEED)
		while t0 > 0 and sink[t0] > limit:
			t0 -= 1
	t1 = args.land - f0 if args.land is not None else t0 + int(round(LAND_SECONDS * rm.OUT_FPS))
	t1 = min(t1, frames - 1)
	if not 0 <= t0 < t1:
		raise SystemExit('--fall-start must come before --land, inside the clip (frames %d-%d)' % (f0, f1))
	face = args.face or ('up' if chest_fwd.z >= 0 else 'down')

	# ---- The way the body lies: the rest pose turned so its up goes where the head falls, its front up or down
	d = Vector((last_neck.x, last_neck.y, 0))
	if d.length < 1e-3:
		d = Vector((0, 1, 0)) if face == 'up' else Vector((0, -1, 0))
	d.normalize()
	ry = Vector((0, 0, -1)) if face == 'up' else Vector((0, 0, 1))
	R = Matrix((ry.cross(d), ry, d)).transposed()		# columns: where rest x, y, z go
	Rq = R.to_quaternion()
	g_body = R.inverted() @ Vector((0, 0, -1))		# toward the floor, in the rest pose's frame
	turn = args.head_turn
	if turn is None:
		side = head_fwd.cross(chest_fwd).dot(chest_up)
		turn = -HEAD_TURN if side > 0.05 else HEAD_TURN

	ad.action = None
	for b in pb:
		b.matrix_basis = Matrix()
	mid_rest = (rig.ankle_rest['L'] + rig.ankle_rest['R']) / 2
	planted = (cap['ankle']['L'][t0] + cap['ankle']['R'][t0]) / 2
	shift = Vector((planted.x, planted.y, 0)) - (R @ mid_rest) * Vector((1, 1, 0))

	def place_hips(z):
		M = Matrix.Translation(shift + Vector((0, 0, z))) @ R.to_4x4() @ rig.rest['Hips']
		pb['Hips'].matrix_basis = rig.rest['Hips'].inverted() @ M

	place_hips(0.0)
	low = body.low(lambda n: n in TORSO_GROUPS or n.startswith('Shape_'))
	lift = ground - low
	place_hips(lift)
	T = Matrix.Translation(shift + Vector((0, 0, lift))) @ R.to_4x4()		# rest -> lying, rigid

	# Neck: bend forward (away from the floor) until the head is clear of it, then turn until an ear meets it
	flex_axis = Vector((0, 0, 1)).cross(-g_body).normalized()
	neck_rest = rig.rest['Neck']
	pivot = rig.head['Neck']

	def pose_neck(flex, tw):
		rot = Quaternion(flex_axis, math.radians(flex)) @ Quaternion(Vector((0, 0, 1)), math.radians(tw))
		M = T @ Matrix.Translation(pivot) @ rot.to_matrix().to_4x4() @ Matrix.Translation(-pivot) @ neck_rest
		bpy.context.view_layer.update()
		pb['Neck'].matrix = M

	head_low = lambda: body.low(lambda n: n == 'Neck') - ground
	pose_neck(0.0, 0.0)
	flex = 0.0 if head_low() >= 0 else 60.0 - solve(0.0, 60.0, lambda x: (pose_neck(60.0 - x, 0.0), head_low())[1])
	tw = solve(0.0, abs(turn), lambda x: (pose_neck(flex, math.copysign(x, turn)), head_low() + 1e-4)[1])
	pose_neck(flex, math.copysign(tw, turn))
	if head_low() < 0:
		flex = 60.0 - solve(0.0, 60.0 - flex, lambda x: (pose_neck(60.0 - x, math.copysign(tw, turn)), head_low())[1])
		pose_neck(flex, math.copysign(tw, turn))

	# Arms: the A pose, the elbows bent a little, turned down at the shoulder until the hands touch the floor
	for s in 'LR':
		bpy.context.view_layer.update()
		pb['LowerArm.' + s].matrix_basis = Quaternion(elbow_axis[s], math.radians(ELBOW_BEND[s])).to_matrix().to_4x4()
		sh = rig.head['UpperArm.' + s]
		arm_dir = (rig.head['Hand.' + s] - sh).normalized()
		axis = arm_dir.cross(g_body).normalized()

		def pose_arm(a, s=s, sh=sh, axis=axis):
			M = T @ Matrix.Translation(sh) @ Quaternion(axis, math.radians(a)).to_matrix().to_4x4() @ Matrix.Translation(-sh) @ rig.rest['UpperArm.' + s]
			bpy.context.view_layer.update()
			pb['UpperArm.' + s].matrix = M

		hand_low = lambda s=s: body.low(lambda n: side_of(s, n) and n.rsplit('.', 1)[0] in HAND_GROUPS + ('UpperArm', 'LowerArm')) - ground
		# the arm goes down as it turns: find where it just touches (the hand, or the back of the arm)
		a = -20.0 + solve(0.0, 90.0, lambda x: (pose_arm(-20.0 + x), hand_low())[1])
		pose_arm(a)

	# Legs: rolled out, knees bent, feet pointed, lowered until the heels touch the floor
	hip_rest = {s: rig.head['UpperLeg.' + s] for s in 'LR'}
	lie = {'ankle': {}, 'foot': {}, 'pole': {}}
	bpy.context.view_layer.update()
	hips_pos = pb['Hips'].head.copy()
	hips_rot = pb['Hips'].matrix.to_quaternion()
	for s in 'LR':
		a_rest = rig.ankle_rest[s]
		leg = (a_rest - hip_rest[s])
		axis = leg.normalized()
		up = 1.0 if s == 'L' else -1.0		# rolling out: L about -axis, R about +axis
		roll = Quaternion(-axis * up, math.radians(LEG_ROLL[s]))
		u, l = rig.length['UpperLeg.' + s], rig.length['LowerLeg.' + s]
		reach = math.sqrt(u * u + l * l + 2 * u * l * math.cos(math.radians(KNEE_BEND[s])))
		ankle_b = hip_rest[s] + axis * min(reach, leg.length)
		pole_b = hip_rest[s] + roll @ (rig.head['IK_KneePole.' + s] - hip_rest[s])
		foot_b = roll @ Quaternion(Vector((1, 0, 0)), math.radians(FOOT_POINT)) @ rig.rest_rot['Foot.' + s]
		lie['pole'][s] = T @ pole_b
		lie['foot'][s] = Rq @ foot_b
		base = T @ ankle_b
		q = rm.foot_target_quats(arm, rig, s, [tuple(lie['foot'][s])])[0]

		def pose_leg(dz, s=s, base=base, q=q):
			a = base + Vector((0, 0, -dz))
			pb['IK_KneeTarget.' + s].location = rm.ik_target_loc(rig, s, hips_pos, hips_rot, a)
			pb['IK_KneeTarget.' + s].rotation_quaternion = q
			pb['IK_KneePole.' + s].location = rig.rest_rot['IK_KneePole.' + s].inverted() @ (lie['pole'][s] - rig.head['IK_KneePole.' + s])

		foot_low = lambda s=s: body.low(lambda n: n in ('Foot.' + s, 'LowerLeg.' + s, 'UpperLeg.' + s)) - ground
		dz = solve(-0.5, 1.0, lambda x: (pose_leg(x), foot_low())[1])
		pose_leg(dz)
		bpy.context.view_layer.update()
		lie['ankle'][s] = pb['IK_KneeTarget.' + s].head.copy()

	# Anything else through the floor (a bent elbow, the loincloth) lifts the whole body
	extra = ground - body.low(lambda n: True)
	if extra > 1e-4:
		for b in ['Hips'] + ['IK_KneeTarget.' + s for s in 'LR'] + ['IK_KneePole.' + s for s in 'LR']:
			pb[b].location += rig.rest_rot[b].inverted() @ Vector((0, 0, extra))
		for s in 'LR':
			lie['ankle'][s] += Vector((0, 0, extra))
			lie['pole'][s] += Vector((0, 0, extra))
	bpy.context.view_layer.update()
	lie['hips_pos'] = pb['Hips'].head.copy()
	lie['hips_rot'] = pb['Hips'].matrix.to_quaternion()
	fk = ['LowerTorso', 'UpperTorso', 'Neck'] + [b + '.' + s for s in 'LR' for b in ('Shoulder', 'UpperArm', 'LowerArm', 'Hand', 'HandJoint')]
	lie['basis'] = {b: pb[b].matrix_basis.to_quaternion() for b in fk}

	# ---- Blend the clip into it
	def w_body(t):
		return min(1.0, max(0.0, (t - t0) / (t1 - t0))) ** 2		# speeding up like a fall, hitting the ground at t1

	tf, ta = t0 + 0.25 * (t1 - t0), t0 + 0.4 * (t1 - t0)
	w_feet = lambda t: smoothstep((t - tf) / (t1 + LEG_SETTLE - tf))
	w_limb = lambda t: smoothstep((t - ta) / (t1 + LIMB_SETTLE - ta))
	w_bone = {b: (w_limb if b.split('.')[0] in ('Shoulder', 'UpperArm', 'LowerArm', 'Hand', 'HandJoint', 'Neck') else w_body) for b in fk}
	pivot = Vector((planted.x, planted.y, ground))
	new = {}
	blend_q = {b: {} for b in fk}		# captured and lying basis of each quaternion bone, per frame (for the floor pass)

	def put(key, t, v):
		new.setdefault(key, [fcs[key].evaluate(f0 + u) for u in range(frames)] if key in fcs else [0.0] * frames)[t] = v

	prev_euler = None
	for t in range(t0, frames):
		wb = w_body(t)
		vc, vl = cap['hips_pos'][t] - pivot, lie['hips_pos'] - pivot
		hp = pivot + slerp_vec(vc.normalized(), vl.normalized(), wb) * (vc.length + (vl.length - vc.length) * wb)
		hq = cap['hips_rot'][t].slerp(lie['hips_rot'], wb)
		hips_basis = rig.rest['Hips'].inverted() @ (Matrix.Translation(hp) @ hq.to_matrix().to_4x4())
		for i in range(3):
			put(('pose.bones["Hips"].location', i), t, hips_basis.translation[i])
		q = hips_basis.to_quaternion()
		for i in range(4):
			put(('pose.bones["Hips"].rotation_quaternion', i), t, q[i])
		for b in fk:
			w = w_bone[b](t)
			if b == 'LowerTorso':
				e0 = [fcs[('pose.bones["LowerTorso"].rotation_euler', i)].evaluate(f0 + t) for i in range(3)]
				e = Euler(e0, 'XYZ').to_quaternion().slerp(lie['basis'][b], w).to_euler('XYZ', prev_euler or Euler(e0, 'XYZ'))
				prev_euler = e
				for i in range(3):
					put(('pose.bones["LowerTorso"].rotation_euler', i), t, e[i])
				continue
			path = 'pose.bones["%s"].rotation_quaternion' % b
			qc = Quaternion([fcs[(path, i)].evaluate(f0 + t) for i in range(4)]) if (path, 0) in fcs else Quaternion()
			ql = lie['basis'][b].copy()
			if qc.dot(ql) < 0:
				ql.negate()
			blend_q[b][t] = (qc, ql)
			qb = qc.slerp(ql, w)
			for i in range(4):
				put((path, i), t, qb[i])
		wf = w_feet(t)
		for s in 'LR':
			a = cap['ankle'][s][t].lerp(lie['ankle'][s], wf) + Vector((0, 0, FEET_LIFT * 4 * wf * (1 - wf)))
			loc = rm.ik_target_loc(rig, s, hp, hq, a)
			for i in range(3):
				put(('pose.bones["IK_KneeTarget.%s"].location' % s, i), t, loc[i])
			fq = cap['foot'][s][t].slerp(lie['foot'][s] if cap['foot'][s][t].dot(lie['foot'][s]) >= 0 else -lie['foot'][s], wf)
			tq = rm.foot_target_quats(arm, rig, s, [tuple(fq)])[0]
			path = 'pose.bones["IK_KneeTarget.%s"].rotation_quaternion' % s
			prev = Quaternion([new[(path, i)][t - 1] if (path, i) in new else fcs[(path, i)].evaluate(f0 + t - 1) for i in range(4)]) if t > 0 else None
			if prev is not None and tq.dot(prev) < 0:
				tq.negate()
			for i in range(4):
				put((path, i), t, tq[i])
			p = cap['pole'][s][t].lerp(lie['pole'][s], wf)
			pl = rig.rest_rot['IK_KneePole.' + s].inverted() @ (p - rig.head['IK_KneePole.' + s])
			for i in range(3):
				put(('pose.bones["IK_KneePole.%s"].location' % s, i), t, pl[i])

	def write(key, vals):
		fc = fcs.get(key)
		if fc is None:
			fc = act.fcurve_ensure_for_datablock(arm, key[0], index=key[1], group_name=key[0].split('"')[1])
			fcs[key] = fc
		fc.keyframe_points.clear()
		fc.keyframe_points.add(frames)
		fc.keyframe_points.foreach_set('co', [x for t in range(frames) for x in (float(f0 + t), float(vals[t]))])
		for kp in fc.keyframe_points:
			kp.interpolation = 'LINEAR'
		fc.update()

	for key, vals in new.items():
		write(key, vals)

	# Nothing through the floor on any frame. An arm or the head that goes through it while settling settles sooner,
	# just enough (and, once down, never goes back up); anything else lifts the whole body on that frame.
	ad.action = act
	ad.action_slot = slot
	limbs = {s: ([b + '.' + s for b in ('Shoulder', 'UpperArm', 'LowerArm', 'Hand', 'HandJoint')],
		lambda n, s=s: side_of(s, n) and n.rsplit('.', 1)[0] in HAND_GROUPS + ('UpperArm', 'LowerArm', 'Shoulder')) for s in 'LR'}
	limbs['head'] = (['Neck'], lambda n: n == 'Neck')
	wl = {k: [w_limb(t) for t in range(frames)] for k in limbs}

	def set_limb(k, t, w):
		for b in limbs[k][0]:
			qc, ql = blend_q[b][t]
			q = qc.slerp(ql, w)
			for i in range(4):
				fc = fcs[('pose.bones["%s"].rotation_quaternion' % b, i)]
				fc.keyframe_points[t].co.y = q[i]
				fc.update()
		scene.frame_set(f0 + t)

	settled = 0
	for t in range(t0, frames):		# how far each limb must have settled on each frame to stay out of the floor
		scene.frame_set(f0 + t)
		for k, (_, test) in limbs.items():
			w0 = max(wl[k][t], wl[k][t - 1]) if t > t1 else wl[k][t]
			if w0 != wl[k][t]:
				set_limb(k, t, w0)
				wl[k][t] = w0
			if w0 < 1.0 and body.low(test) < ground - 1e-4:
				clear = lambda y, k=k, t=t, test=test: (set_limb(k, t, 1.0 - y), body.low(test) - ground)[1]
				wl[k][t] = 1.0 - solve(0.0, 1.0 - w0, clear, 12)
				set_limb(k, t, wl[k][t])
				settled += 1
	for k in limbs:		# no faster than LIMB_STEP a frame: an earlier start instead of a snap
		for t in range(frames - 1, t0, -1):
			wl[k][t - 1] = max(wl[k][t - 1], wl[k][t] - LIMB_STEP)
		for t in range(t1 + 1, frames):
			wl[k][t] = max(wl[k][t], wl[k][t - 1])
		for t in range(t0, frames):
			set_limb(k, t, wl[k][t])
	lifted = 0.0
	for t in range(frames):
		scene.frame_set(f0 + t)
		dz = ground - body.low(lambda n: True)
		if dz > 1e-4:
			lifted = max(lifted, dz)
			for b in ['Hips'] + ['IK_KneeTarget.' + s for s in 'LR'] + ['IK_KneePole.' + s for s in 'LR']:
				off = rig.rest_rot[b].inverted() @ Vector((0, 0, dz))
				for i in range(3):
					fc = fcs[('pose.bones["%s"].location' % b, i)]
					fc.keyframe_points[t].co.y += off[i]
					fc.update()

	# Items follow the hands: Item = Hand @ Hand_rest^-1 @ Item_rest, in LowerArm's posed frame
	items = {}
	for t in range(t0, frames):
		scene.frame_set(f0 + t)
		for s in 'LR':
			want = pb['Hand.' + s].matrix @ rig.rest['Hand.' + s].inverted() @ rig.rest['Item.' + s]
			B = (pb['LowerArm.' + s].matrix @ rig.local_rest('Item.' + s)).inverted() @ want
			items.setdefault(s, []).append((B.translation.copy(), B.to_quaternion()))
	for s in 'LR':
		for prop, n in (('location', 3), ('rotation_quaternion', 4)):
			key0 = ('pose.bones["Item.%s"].%s' % (s, prop), 0)
			if key0 not in fcs:
				continue
			for i in range(n):
				key = (key0[0], i)
				vals = [fcs[key].evaluate(f0 + u) for u in range(frames)]
				for k, (loc, rot) in enumerate(items[s]):
					vals[t0 + k] = (loc if prop == 'location' else rot)[i]
				write(key, vals)

	act[MARK] = 'fall %d-%d, %s' % (f0 + t0, f0 + t1, face)
	body.restore()
	ad.action = shown[0]
	if shown[0] is not None and shown[1] in shown[0].slots:
		ad.action_slot = shown[0].slots[shown[1]]
	print('LIE_DOWN ' + str({'action': args.action, 'fall_start': f0 + t0, 'land': f0 + t1, 'face': face,
		'direction': tuple(round(x, 2) for x in d), 'neck_bend': round(flex, 1), 'head_turn': round(math.copysign(tw, turn), 1),
		'body_lift': round(extra if extra > 1e-4 else 0.0, 4), 'frame_lift_max': round(lifted, 4), 'limb_frames_settled_sooner': settled, 'fitted_to': body.names}))
	arm.data.pose_position = pose_position
	if args.in_place:
		bpy.ops.wm.save_mainfile()
	else:
		bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(args.out), copy=True)


if __name__ == '__main__':
	main()
