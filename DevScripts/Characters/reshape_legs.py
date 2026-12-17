# Reshapes C2_Legs in Characters.blend: widens each leg (side to side, X only) and moves it towards the
# body's middle, by height, without touching the bones, the weights, the UVs or the seams.
#
#   blender -b Assets/BlenderFiles/Characters.blend --python DevScripts/Characters/reshape_legs.py -- --out test.blend
#   blender -b Assets/BlenderFiles/Characters.blend --python DevScripts/Characters/reshape_legs.py -- --in-place
#
# Close Blender first (never write a .blend Blender has open) and back the file up.
#
# Each leg is a stack of 8-vertex rings around its leg bone (UpperLeg/LowerLeg, at x = +-0.255). For a vertex
# at height z, its sideways offset from the bone is scaled by WIDTH(z), and the whole ring moves by SHIFT(z)
# towards the middle (negative = inwards), both read off RINGS by linear interpolation:
#   - above HIP_Z (the pelvis rows and the hip seam with C2_Torso) nothing moves;
#   - below ANKLE_Z (the ankle seam with C2_Feet) nothing moves, so the feet still fit.
# Running it twice applies it twice: re-run only on the backup, or set RINGS to the change still wanted.
import bpy, sys

LEGS = 'C2_Legs'
BONE_X = 0.255
HIP_Z = 1.78
ANKLE_Z = 0.26
# (z, WIDTH, SHIFT), from the ankle up. Before: thigh 0.30 wide with a 0.21 gap at the crotch, knee 0.26
# (gap 0.25), calf 0.28 (gap 0.23), ankle 0.19.
RINGS = (
	(ANKLE_Z, 1.00, 0.000),
	(0.94, 1.20, -0.012),	# calf: 0.34 wide, gap 0.15
	(1.17, 1.19, -0.015),	# knee: 0.31 wide, gap 0.17
	(1.51, 1.20, -0.020),	# thigh: 0.36 wide, gap 0.11, outer edge level with the hips (0.415)
	(1.66, 1.20, -0.020),
	(HIP_Z, 1.00, 0.000),
)

def parse_args():
	a = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
	if '--in-place' in a: return None
	if '--out' in a: return a[a.index('--out') + 1]
	raise SystemExit('reshape_legs: pass --in-place or --out <file.blend>')

def at(z):
	if z <= RINGS[0][0] or z >= RINGS[-1][0]: return 1.0, 0.0
	for (z0, w0, s0), (z1, w1, s1) in zip(RINGS, RINGS[1:]):
		if z0 <= z <= z1:
			t = (z - z0) / (z1 - z0)
			return w0 + (w1 - w0) * t, s0 + (s1 - s0) * t

def main():
	out = parse_args()
	o = bpy.data.objects[LEGS]; me = o.data
	if me.shape_keys: raise SystemExit('reshape_legs: %s has shape keys; this script only moves the base mesh' % LEGS)
	mw = o.matrix_world; inv = mw.inverted()
	moved, widest = 0, 0.0
	for v in me.vertices:
		p = mw @ v.co
		if abs(p.x) < 1e-4: continue			# centre line (crotch, pelvis middle)
		side = 1.0 if p.x > 0 else -1.0
		w, s = at(p.z)
		if w == 1.0 and s == 0.0: continue
		off = side * p.x - BONE_X
		p.x = side * (BONE_X + s + off * w)
		v.co = inv @ p
		moved += 1; widest = max(widest, abs(p.x))
	me.update()
	print('RESHAPE_LEGS', {'moved': moved, 'outer_x': round(widest, 3)})
	if out: bpy.ops.wm.save_as_mainfile(filepath=out, copy=True)
	else: bpy.ops.wm.save_mainfile()

main()
