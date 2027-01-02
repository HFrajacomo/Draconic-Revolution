"""
Makes clips that are another clip played backwards, like the arm going down after aiming a throw.

Run headless with Blender (5.1), on Characters.blend (or a copy), with the file closed in Blender:
	blender -b Characters.blend --python reverse_clip.py -- --in-place
	blender -b Characters.blend --python reverse_clip.py -- --only "Action - EndingThrow" --out test.blend

	--in-place   save into the opened file (Blender keeps the previous file as .blend1)
	--out        save as this file instead
	--only       comma-separated clips to make (default: every clip in REVERSED)

A reversed clip has the same length and a key on every frame. Run this again whenever its source changes: a reversed clip
that already exists is replaced.
"""
import bpy, sys, argparse

# new clip: the clip it plays backwards
REVERSED = {
	'Action - EndingThrow': 'Action - StartingThrow',
	'Action - EndingThrow -FP': 'Action - StartingThrow -FP',
}


def parse_args():
	ap = argparse.ArgumentParser(prog='reverse_clip.py')
	ap.add_argument('--in-place', action='store_true')
	ap.add_argument('--out')
	ap.add_argument('--only')
	args = ap.parse_args(sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else [])
	if not args.in_place and not args.out:
		ap.error('give --in-place or --out')
	return args


def reverse(name, source):
	src = bpy.data.actions.get(source)
	if src is None:
		raise SystemExit('No action named "%s"' % source)
	old = bpy.data.actions.get(name)
	if old is not None:
		bpy.data.actions.remove(old)
	act = src.copy()
	act.name = name
	act.use_fake_user = True
	for k in list(act.keys()):		# what the source was made from says nothing about this one
		del act[k]
	f0, f1 = int(round(src.frame_range[0])), int(round(src.frame_range[1]))
	n = f1 - f0 + 1
	for layer in act.layers:
		for strip in layer.strips:
			for cb in strip.channelbags:
				for fc in cb.fcurves:
					vals = [fc.evaluate(f1 - t) for t in range(n)]
					fc.keyframe_points.clear()
					fc.keyframe_points.add(n)
					fc.keyframe_points.foreach_set('co', [x for t in range(n) for x in (float(f0 + t), vals[t])])
					for kp in fc.keyframe_points:
						kp.interpolation = 'LINEAR'
					fc.update()
	act.frame_range = (f0, f1)
	print('REVERSED', name, 'from', source, 'frames', n - 1)


def main():
	args = parse_args()
	todo = [s.strip() for s in args.only.split(',')] if args.only else list(REVERSED)
	for name in todo:
		if name not in REVERSED:
			raise SystemExit('"%s" is not a clip this script knows: %s' % (name, ', '.join(REVERSED)))
		reverse(name, REVERSED[name])
	if args.in_place:
		bpy.ops.wm.save_mainfile()
	else:
		bpy.ops.wm.save_as_mainfile(filepath=args.out, copy=False)


main()
