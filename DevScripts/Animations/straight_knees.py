"""
Turns the knees of a clip towards its feet, in Characters.blend or in a humanoid monster's file such as Monsters/Goblin.blend. When a knee points far to the side of its toes, the leg looks twisted, because the
mesh turns between the hip, the knee and the ankle. Only the knee poles (IK_KneePole) change: the hips, feet and arms stay as they are.

Run it from the repository root with the file closed in Blender, then export and run Build Controllers:
	"C:\\Program Files\\Blender Foundation\\Blender 5.1\\blender.exe" -b Assets/BlenderFiles/Characters.blend --python DevScripts/Animations/straight_knees.py -- --clips "Idle,Sheathe - Sword"

	--clips     the actions to change, separated by commas
	--report    only prints the angles, and changes nothing

A knee within KEEP degrees of its toes isn't touched, and a bigger angle is brought down to LIMIT at most. Clips that blend into
each other get the same result on the frames they share, so change them together. Running it again changes almost nothing.
The file is first copied to %TEMP%/character_backups.
"""
import bpy, math, os, shutil, sys, tempfile, time
from mathutils import Matrix, Vector

KEEP, LIMIT = 3.0, 5.0
ARGS = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
if '--clips' not in ARGS: raise SystemExit('Name the clips: -- --clips "Idle,Sheathe - Sword"')
CLIPS = [n.strip() for n in ARGS[ARGS.index('--clips') + 1].split(',')]
missing = [n for n in CLIPS if n not in bpy.data.actions]
if missing: raise SystemExit('No such action: %s' % ', '.join(missing))
# The file's own armature: in a monster's file that is the library override, and the linked original has the same name
scene, arm = bpy.context.scene, next(o for o in bpy.data.objects if o.name == 'CharacterArmature' and o.library is None)
PB = arm.pose.bones

def turn(pb):
	"""Rotation of a bone away from its rest pose, in armature space."""
	return pb.matrix.to_3x3().normalized() @ pb.bone.matrix_local.to_3x3().inverted()

def leg(side):
	"""Hip position, hip to ankle direction, and how far the toes are turned from the knee around it, in degrees."""
	hip, ankle = PB['UpperLeg.' + side].head.copy(), PB['LowerLeg.' + side].tail.copy(); axis = (ankle - hip).normalized()
	toes, knee = (turn(PB[b + side]) @ Vector((0, -1, 0)) for b in ('Foot.', 'LowerLeg.'))
	toes, knee = toes - axis * toes.dot(axis), knee - axis * knee.dot(axis)
	if toes.length < 0.35 or knee.length < 0.35: return hip, axis, 0.0			# the foot points along the leg: no direction to read
	return hip, axis, math.degrees(math.atan2(axis.dot(knee.cross(toes)), knee.dot(toes)))

def allowed(angle):
	size = abs(angle)
	return angle if size <= KEEP else math.copysign(KEEP + (LIMIT - KEEP) * math.tanh((size - KEEP) / (LIMIT - KEEP)), angle)

def pole_curves(action, side):
	path = 'pose.bones["IK_KneePole.%s"].location' % side
	found = {c.array_index: c for l in action.layers for st in l.strips for bag in st.channelbags for c in bag.fcurves if c.data_path == path}
	if len(found) != 3: raise SystemExit('%s: IK_KneePole.%s has no location keys' % (action.name, side))
	return [found[i] for i in range(3)]

def straighten(name):
	action = bpy.data.actions[name]; arm.animation_data.action = action
	if action.slots: arm.animation_data.action_slot = action.slots[0]
	for side in 'LR':
		curves = pole_curves(action, side); pole = PB['IK_KneePole.' + side]; new, before, after = {}, [], []
		for frame in sorted({round(k.co.x, 3) for c in curves for k in c.keyframe_points}):
			scene.frame_set(int(math.floor(frame)), subframe=frame - math.floor(frame))
			hip, axis, angle = leg(side); goal = allowed(angle); before.append(angle)
			for _ in range(4):																	# the solver bends the leg a little as the pole moves
				if abs(angle - goal) < 0.05: break
				m = pole.matrix.copy(); m.translation = hip + Matrix.Rotation(math.radians(angle - goal), 3, axis) @ (m.translation - hip)
				pole.matrix = m; bpy.context.view_layer.update(); hip, axis, angle = leg(side)
			new[frame] = pole.location.copy(); after.append(angle)
		print('%-24s %s: knee to toes %4d..%-4d -> %4d..%d' % (name, side, min(before), max(before), min(after), max(after)))
		if '--report' in ARGS: continue
		for i, c in enumerate(curves):
			for k in c.keyframe_points:
				d = new[round(k.co.x, 3)][i] - k.co.y
				k.co.y += d; k.handle_left.y += d; k.handle_right.y += d
			c.update()

saved = (arm.animation_data.action, scene.frame_current) if arm.animation_data else (None, 0)
if arm.animation_data is None: arm.animation_data_create()
for name in CLIPS: straighten(name)
arm.animation_data.action = saved[0]
if saved[0] is None:
	for pb in PB: pb.matrix_basis.identity()
scene.frame_set(saved[1])
if '--report' not in ARGS:
	backup = os.path.join(tempfile.gettempdir(), 'character_backups', os.path.splitext(os.path.basename(bpy.data.filepath))[0] + time.strftime('_%Y%m%d_%H%M%S.blend'))
	os.makedirs(os.path.dirname(backup), exist_ok=True); shutil.copy2(bpy.data.filepath, backup)
	bpy.context.preferences.filepaths.save_version = 0
	bpy.ops.wm.save_mainfile(); print('saved %s (backup: %s)' % (bpy.data.filepath, backup))
