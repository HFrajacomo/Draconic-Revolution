"""
Edits hand-made third-person clips in place, keeping their animation: ends eased onto another clip's pose, a torso
twist cut down, the right arm held further out from the body, and the held item's grip set from another clip.

Run headless with Blender (5.1), on Characters.blend (or a copy), with Blender closed:
	blender -b Characters.blend --python tp_edit.py -- --in-place
	blender -b Characters.blend --python tp_edit.py -- --only "Sheathe - Sword" --out test.blend

	--in-place   save into the opened file (Blender keeps the previous file as .blend1)
	--out        save as this file instead
	--only       comma-separated clips to edit (default: every clip in EDITS)

For each clip in EDITS, in this order (clips are edited in the table's order, so a clip other clips end on comes first):
	arm_out (degrees, share) the right upper arm turns this far out from the body, about the body's forward axis, on
	        every frame; the forearm turns back by `share` of it, so the hand moves out with the elbow without tilting
	        the item as much. Done once per clip: the action is marked (MARK_ARM_OUT), and later runs leave it alone.
	grab    (share, turned) for an Unsheathe: at `share` of the clip the item moves from the belt anchor (GRAB_ANCHOR) to
	        the hand (AN_SwitchAttachmentAnchorBehaviour's normalizedTime in the battle style must be the same). There the
	        right arm is nudged so the item's bone sits exactly on the belt anchor (the hand takes the hilt where the item
	        hangs; the nudge fades out over GRAB_REACH frames either side), and the item's bone takes the belt anchor's
	        rotation, so the item does not jump or flip when it changes hands. From there it turns in the hand into the
	        clip's own grip, which it reaches at `turned` of the clip. Done once per clip (MARK_GRAB).
	grip    the held item's bone (GRIP_BONE) takes this action's first-frame pose on every frame: the way the item sits in
	        the hand. Use it when a clip holds the item turned differently from the clip it ends on, so the end blend does
	        not spin the item in the hand. Before the item is taken from the belt it is not on this bone, so nothing shows
	        there. Setting it again changes nothing.
	twist   share of the torso's twist that is kept: the turn about the vertical of Hips, LowerTorso and UpperTorso, away
	        from the clip's first frame, is cut to this share (the lean forward and back stays). Done once per clip: the
	        action is marked (MARK_TWIST), and later runs leave the twist alone.
	start, end   the clip begins / ends exactly on the first frame of this action. Each channel's difference to that pose
	        is faded in over START_BLEND / END_BLEND seconds on top of the clip's motion, and a foot that has to move takes
	        a step instead of sliding (retarget_mocap.blend_pose). An end already on its pose is left as it is, so running
	        this again changes nothing.
	hold    share of the clip (0..1) before which the weapon arm (HOLD_BONES) must not move: every Sheathe moves the weapon
	        from the hand to the belt at 0.8 of the clip, and every Unsheathe from the belt to the hand at 0.2
	        (AN_SwitchAttachmentAnchorBehaviour in the battle styles), so the hand has to be where the clip puts it until
	        then. These bones ease into the end pose only after it (and over END_BLEND at most).
Changed channels get a key on every frame; the others keep their keys. The file's Pose / Rest Position setting is kept.
"""
import bpy, sys, os, math, argparse
from mathutils import Matrix, Quaternion, Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import retarget_mocap as rm

ARMATURE = 'CharacterArmature'
SLOT = 'OB' + ARMATURE
FPS = 24.0
START_BLEND = 0.3		# seconds
END_BLEND = 0.5			# seconds
TWIST_BONES = ('Hips', 'LowerTorso', 'UpperTorso')
MARK_TWIST = 'tp_edit_twist'
MARK_ARM_OUT = 'tp_edit_arm_out'
MARK_GRAB = 'tp_edit_grab'
GRAB_ANCHOR = 'BeltStraight.R'		# BASE_CHARACTER_BELT_STRAIGHT_RIGHT
GRAB_REACH = 5						# frames
# The bones that carry the right hand (and its weapon) relative to Hips, which holds the belt anchors (BeltStraight.R)
HOLD_ROOTS = ('LowerTorso', 'UpperTorso', 'Shoulder.R')
# The bone the right-hand item is attached to (BASE_CHARACTER_HAND_RIGHT)
GRIP_BONE = 'Item.R'

EDITS = {
	# The sword idle holds the right arm further from the body; the sword clips that end on it come after it
	'Idle - Sword': dict(arm_out=(12.0, 0.5)),
	'Attack 1 - Sword': dict(start='Idle - Sword', end='Idle - Sword'),
	'Attack 2 - Sword': dict(end='Idle - Sword'),
	'Attack 3 - Sword': dict(end='Idle - Sword'),
	# Third-person pickaxe strike: the body of the old cross-body swing, with its twist cut, starting and ending on the
	# idle (the clip plays as Attacks 1, 2 and 3 in a row). fp_steady.py then rebuilds the arm as an overhead strike.
	'Attack X - Pickaxe': dict(twist=0.3, start='Idle - Pickaxe', end='Idle - Pickaxe'),
	'Attack 1 - Torch': dict(end='Idle - Torch'),
	# Sheathes end on the plain Idle, which the character plays once the weapon is away
	'Sheathe - Unarmed': dict(end='Idle'),
	'Sheathe - Sword': dict(end='Idle', hold=0.8),
	'Sheathe - Pickaxe': dict(end='Idle', hold=0.8),
	'Sheathe - Torch': dict(end='Idle', hold=0.8),
	# Unsheathes end on their weapon's idle; the weapon reaches the hand at 0.2 of the clip
	'Unsheathe - Unarmed': dict(end='Idle - Unarmed'),
	# The sword reaches the hand at frame 10 of 24 (0.417), where the hand passes the hilt on its way up
	'Unsheathe - Sword': dict(grab=(0.417, 0.75), end='Idle - Sword', hold=0.417),
	# The mocap unsheathe held the pickaxe turned about 150 degrees around its handle from the idle's grip
	'Unsheathe - Pickaxe': dict(grip='Idle - Pickaxe', end='Idle - Pickaxe', hold=0.2),
	'Unsheathe - Torch': dict(end='Idle - Torch', hold=0.2),
}


def parse_args():
	ap = argparse.ArgumentParser(prog='tp_edit.py')
	ap.add_argument('--in-place', action='store_true')
	ap.add_argument('--out')
	ap.add_argument('--only')
	args = ap.parse_args(sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else [])
	if not args.in_place and not args.out:
		ap.error('give --in-place or --out')
	return args


def channels(act):
	return {(fc.data_path, fc.array_index): fc for layer in act.layers for strip in layer.strips
		for cb in strip.channelbags if cb.slot.identifier == SLOT for fc in cb.fcurves}


def write_curve(fc, f0, v):
	fc.keyframe_points.clear()
	fc.keyframe_points.add(len(v))
	fc.keyframe_points.foreach_set('co', [x for t in range(len(v)) for x in (float(f0 + t), float(v[t]))])
	for kp in fc.keyframe_points:
		kp.interpolation = 'LINEAR'
	fc.update()


def yaw(m):
	"""Turn of a pose matrix about the vertical (degrees), read from its X axis."""
	x = m.to_3x3() @ Vector((1, 0, 0))
	return math.degrees(math.atan2(x.y, x.x))


def cut_twist(arm, act, keep):
	"""Cuts the twist of TWIST_BONES (away from the first frame) to `keep` of it; their lean stays."""
	if act.get(MARK_TWIST) is not None:
		return 'already done (%.2f)' % act[MARK_TWIST]
	ad = arm.animation_data or arm.animation_data_create()
	ad.action, ad.action_slot = act, act.slots[SLOT]
	f0, f1 = int(round(act.frame_range[0])), int(round(act.frame_range[1]))
	frames = []
	for t in range(f0, f1 + 1):
		bpy.context.scene.frame_set(t)
		frames.append({pb.name: pb.matrix.copy() for pb in arm.pose.bones})
	first = {b: yaw(frames[0][b]) for b in TWIST_BONES}
	out = {b: [] for b in TWIST_BONES}
	most = 0.0
	for P in frames:
		new = dict(P)
		for b in TWIST_BONES:		# parents first
			d = (yaw(P[b]) - first[b] + 180.0) % 360.0 - 180.0
			most = max(most, abs(d))
			bone = arm.data.bones[b]
			rot = Quaternion((0, 0, 1), math.radians(-(1.0 - keep) * d)) @ P[b].to_quaternion()
			if bone.parent is None:
				head = P[b].translation
			else:
				rest = bone.parent.matrix_local.inverted() @ bone.matrix_local
				own = (P[bone.parent.name] @ rest).inverted() @ P[b]		# its channels: their translation is kept
				head = (new[bone.parent.name] @ rest @ Matrix.Translation(own.translation)).translation
			new[b] = Matrix.Translation(head) @ rot.to_matrix().to_4x4()
			if bone.parent is None:
				local = bone.matrix_local.inverted() @ new[b]
			else:
				local = (new[bone.parent.name] @ (bone.parent.matrix_local.inverted() @ bone.matrix_local)).inverted() @ new[b]
			q = local.to_quaternion()
			if out[b] and q.dot(out[b][-1]) < 0:
				q.negate()
			out[b].append(q)
	fcs = channels(act)
	for b in TWIST_BONES:
		for i in range(4):
			key = ('pose.bones["%s"].rotation_quaternion' % b, i)
			fc = fcs.get(key) or act.fcurve_ensure_for_datablock(arm, key[0], index=i, group_name=b)
			write_curve(fc, f0, [q[i] for q in out[b]])
	act[MARK_TWIST] = keep
	ad.action = None
	return 'cut to %d%% (it turned up to %.0f degrees)' % (round(keep * 100), most)


def arm_out(arm, act, deg, share):
	"""Turns UpperArm.R `deg` out from the body about the body's forward axis, and LowerArm.R back by `share` of it."""
	if act.get(MARK_ARM_OUT) is not None:
		return 'already done (%.1f degrees)' % act[MARK_ARM_OUT]
	ad = arm.animation_data or arm.animation_data_create()
	ad.action, ad.action_slot = act, act.slots[SLOT]
	f0, f1 = int(round(act.frame_range[0])), int(round(act.frame_range[1]))
	bones = arm.data.bones
	ua, la = bones['UpperArm.R'], bones['LowerArm.R']
	rel = {b.name: b.parent.matrix_local.inverted() @ b.matrix_local for b in (ua, la)}
	out = {'UpperArm.R': [], 'LowerArm.R': []}
	for t in range(f0, f1 + 1):
		bpy.context.scene.frame_set(t)
		P = {b: arm.pose.bones[b].matrix.copy() for b in ('Shoulder.R', 'UpperArm.R', 'LowerArm.R', 'UpperArm.L')}
		across = P['UpperArm.L'].translation - P['UpperArm.R'].translation		# right shoulder to left
		across.z = 0.0
		axis = Vector((0, 0, 1)).cross(across.normalized())		# turning about it by + takes the right arm out
		q_ua = Quaternion(axis, math.radians(deg))
		q_la = Quaternion(axis, math.radians(-deg * share))
		new_ua = Matrix.Translation(P['UpperArm.R'].translation) @ (q_ua @ P['UpperArm.R'].to_quaternion()).to_matrix().to_4x4()
		own_la = (P['UpperArm.R'] @ rel['LowerArm.R']).inverted() @ P['LowerArm.R']		# its own channels
		elbow = (new_ua @ rel['LowerArm.R'] @ Matrix.Translation(own_la.translation)).translation
		new_la = Matrix.Translation(elbow) @ (q_la @ q_ua @ P['LowerArm.R'].to_quaternion()).to_matrix().to_4x4()
		for name, new, parent in (('UpperArm.R', new_ua, P['Shoulder.R']), ('LowerArm.R', new_la, new_ua)):
			q = ((parent @ rel[name]).inverted() @ new).to_quaternion()
			if out[name] and q.dot(out[name][-1]) < 0:
				q.negate()
			out[name].append(q)
	fcs = channels(act)
	for b, qs in out.items():
		for i in range(4):
			key = ('pose.bones["%s"].rotation_quaternion' % b, i)
			fc = fcs.get(key) or act.fcurve_ensure_for_datablock(arm, key[0], index=i, group_name=b)
			write_curve(fc, f0, [q[i] for q in qs])
	act[MARK_ARM_OUT] = deg
	ad.action = None
	return 'upper arm %.1f degrees out, forearm %.1f back' % (deg, deg * share)


def smoothstep(x):
	x = min(1.0, max(0.0, x))
	return x * x * (3.0 - 2.0 * x)


def grab(arm, act, share, turned):
	"""The hand takes the item where it hangs on GRAB_ANCHOR at `share` of the clip; it turns into the grip by `turned`."""
	if act.get(MARK_GRAB) is not None:
		return 'already done (frame %d)' % act[MARK_GRAB]
	ad = arm.animation_data or arm.animation_data_create()
	ad.action, ad.action_slot = act, act.slots[SLOT]
	f0, f1 = int(round(act.frame_range[0])), int(round(act.frame_range[1]))
	n = f1 - f0 + 1
	g, g_end = int(round(share * (n - 1))), int(round(turned * (n - 1)))
	bones = arm.data.bones
	names = ('Shoulder.R', 'UpperArm.R', 'LowerArm.R', GRIP_BONE, GRAB_ANCHOR)
	rel = {b: bones[b].parent.matrix_local.inverted() @ bones[b].matrix_local for b in ('UpperArm.R', 'LowerArm.R', GRIP_BONE)}
	P = []
	for t in range(n):
		bpy.context.scene.frame_set(f0 + t)
		P.append({b: arm.pose.bones[b].matrix.copy() for b in names})
	miss = P[g][GRAB_ANCHOR].translation - P[g][GRIP_BONE].translation
	out = {'UpperArm.R': [], 'LowerArm.R': [], GRIP_BONE: []}
	worst = 0.0
	new_la = []
	for t in range(n):
		M = P[t]
		w = smoothstep(1.0 - abs(t - g) / float(GRAB_REACH))
		S, E, I = M['UpperArm.R'].translation, M['LowerArm.R'].translation, M[GRIP_BONE].translation
		target = I + miss * w
		a, b = (E - S).length, (I - E).length
		d = min(a + b - 1e-4, max(abs(a - b) + 1e-4, (target - S).length))
		hinge = (E - S).cross(I - E)
		hinge = hinge.normalized() if hinge.length > 1e-6 else M['LowerArm.R'].to_3x3() @ Vector((1, 0, 0))
		th_now = (S - E).angle(I - E)
		th_new = math.acos(max(-1.0, min(1.0, (a * a + b * b - d * d) / (2.0 * a * b))))
		bend = Quaternion(hinge, th_now - th_new)
		I2 = E + bend @ (I - E)
		swing = (I2 - S).rotation_difference(target - S)
		ua = Matrix.Translation(S) @ (swing @ M['UpperArm.R'].to_quaternion()).to_matrix().to_4x4()
		E2 = S + swing @ (E - S)
		la = Matrix.Translation(E2) @ (swing @ bend @ M['LowerArm.R'].to_quaternion()).to_matrix().to_4x4()
		worst = max(worst, ((swing @ (I2 - S)) + S - target).length)
		new_la.append(la)
		for name, new, parent in (('UpperArm.R', ua, M['Shoulder.R']), ('LowerArm.R', la, ua)):
			out[name].append(((parent @ rel[name]).inverted() @ new).to_quaternion())
	# The item: the belt anchor's rotation, held in the hand until the grab, then turned into the clip's own grip
	def local_item(t, world_rot):
		return (new_la[t] @ rel[GRIP_BONE]).to_quaternion().inverted() @ world_rot
	q_g = local_item(g, P[g][GRAB_ANCHOR].to_quaternion())
	for t in range(n):
		own = ((P[t]['LowerArm.R'] @ rel[GRIP_BONE]).inverted() @ P[t][GRIP_BONE]).to_quaternion()		# the clip's grip
		if t <= g:
			q = q_g.copy()
		elif t >= g_end:
			q = own
		else:
			if own.dot(q_g) < 0:
				own.negate()
			q = q_g.slerp(own, smoothstep((t - g) / float(g_end - g)))
		out[GRIP_BONE].append(q)
	for name, qs in out.items():
		for i in range(1, len(qs)):
			if qs[i].dot(qs[i - 1]) < 0:
				qs[i].negate()
	fcs = channels(act)
	for b, qs in out.items():
		for i in range(4):
			key = ('pose.bones["%s"].rotation_quaternion' % b, i)
			fc = fcs.get(key) or act.fcurve_ensure_for_datablock(arm, key[0], index=i, group_name=b)
			write_curve(fc, f0, [q[i] for q in qs])
	act[MARK_GRAB] = g
	ad.action = None
	return 'frame %d (normalizedTime %.3f): hand moved %.3f onto the anchor (IK miss %.4f); turned into the grip by frame %d' % (g, g / float(n - 1), miss.length, worst, g_end)


def blend_ends(arm, rig, act, cfg):
	f0, f1 = int(round(act.frame_range[0])), int(round(act.frame_range[1]))
	frames = f1 - f0 + 1
	fcs = channels(act)
	series = {k: [fc.evaluate(f0 + t) for t in range(frames)] for k, fc in fcs.items()}
	before = {k: list(v) for k, v in series.items()}
	groups = {k: (fc.group.name if fc.group else '') for k, fc in fcs.items()}
	held = set()
	if cfg.get('hold') is not None:
		for r in HOLD_ROOTS:
			held.add(r)
			held.update(b.name for b in arm.data.bones[r].children_recursive)
	blended = {'all': [0.0] * frames, 'L': [0.0] * frames, 'R': [0.0] * frames}
	n = {'start': int(round(START_BLEND * FPS)), 'end': int(round(END_BLEND * FPS))}
	if cfg.get('start') and cfg.get('end') and n['start'] + n['end'] > frames - 1:
		k = (frames - 1) / (n['start'] + n['end'])
		n = {w: int(v * k) for w, v in n.items()}
	if held:
		n_hold = min(max(1, n['end']), max(1, (frames - 1) - int(math.ceil(cfg['hold'] * (frames - 1))) + 1))
	n_for = (lambda bone: n_hold if bone in held else None) if held else None
	report = {}
	for which in ('start', 'end'):
		if cfg.get(which):
			r = rm.blend_pose(arm, rig, SLOT, series, groups, frames, which, cfg[which], max(1, n[which]), blended,
				n_for if which == 'end' else None)
			r['blend_frames'] = n[which]
			if held and which == 'end':
				r['arm_blend_frames'] = n_hold
			report[which] = r
	ad = arm.animation_data or arm.animation_data_create()
	ad.action, ad.action_slot = act, act.slots[SLOT]		# needed to add a channel
	changed = 0
	for key, vals in series.items():
		if key in before and max(abs(a - b) for a, b in zip(vals, before[key])) < 1e-6:
			continue
		changed += 1
		fc = fcs.get(key) or act.fcurve_ensure_for_datablock(arm, key[0], index=key[1], group_name=groups.get(key) or (key[0].split('"')[1] if '"' in key[0] else ''))
		write_curve(fc, f0, vals)
	report['channels_rewritten'] = changed
	return report


def set_grip(act, src):
	"""GRIP_BONE's channels take `src`'s first-frame values on every frame of `act`."""
	f0, f1 = int(round(act.frame_range[0])), int(round(act.frame_range[1]))
	have, want = channels(act), channels(src)
	s0 = int(round(src.frame_range[0]))
	changed = 0
	for path, size, rest in (('location', 3, (0.0, 0.0, 0.0)), ('rotation_quaternion', 4, (1.0, 0.0, 0.0, 0.0))):
		for i in range(size):
			key = ('pose.bones["%s"].%s' % (GRIP_BONE, path), i)
			v = want[key].evaluate(s0) if key in want else rest[i]
			fc = have.get(key)
			if fc is not None and all(abs(fc.evaluate(t) - v) < 1e-6 for t in range(f0, f1 + 1)):
				continue
			if fc is None:
				ad = bpy.data.objects[ARMATURE].animation_data
				ad.action, ad.action_slot = act, act.slots[SLOT]
				fc = act.fcurve_ensure_for_datablock(bpy.data.objects[ARMATURE], key[0], index=i, group_name=GRIP_BONE)
			write_curve(fc, f0, [v] * (f1 - f0 + 1))
			changed += 1
	return 'from "%s" (%d channels rewritten)' % (src.name, changed)


def main():
	args = parse_args()
	arm = bpy.data.objects[ARMATURE]
	pose_position = arm.data.pose_position		# the twist is read by playing the frames; put back before saving
	arm.data.pose_position = 'POSE'
	todo = [s.strip() for s in args.only.split(',')] if args.only else list(EDITS)
	for name in todo:
		if name not in EDITS:
			raise SystemExit('"%s" is not a clip this script knows: %s' % (name, ', '.join(EDITS)))
		for a in [name] + [EDITS[name][w] for w in ('grip', 'start', 'end') if EDITS[name].get(w)]:
			if a not in bpy.data.actions:
				raise SystemExit('"%s" (needed by "%s") is missing from the file' % (a, name))
	rig = rm.Rig(arm)
	for name in todo:
		act, cfg = bpy.data.actions[name], EDITS[name]
		report = {'clip': name}
		if cfg.get('grip'):
			arm.animation_data_create()
			report['grip'] = set_grip(act, bpy.data.actions[cfg['grip']])
		if cfg.get('grab'):
			report['grab'] = grab(arm, act, *cfg['grab'])
		if cfg.get('arm_out'):
			report['arm_out'] = arm_out(arm, act, *cfg['arm_out'])
		if cfg.get('twist') is not None:
			report['twist'] = cut_twist(arm, act, cfg['twist'])
		report.update(blend_ends(arm, rig, act, cfg))
		print('TP_EDIT', report)
	if arm.animation_data:
		arm.animation_data.action = None
	arm.data.pose_position = pose_position
	if args.in_place:
		bpy.ops.wm.save_mainfile()
	else:
		bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(args.out), copy=True)


main()
