"""
Measures how much the character clips changed after their keys were reduced on import (Keyframe Reduction in
Assets/Scripts/Editor/CharacterImportSettings.cs), by comparing every clip with a backup of the clips before the change.

Run with any Python 3 (no Blender), after Editor Tools > Animations > Build Controllers regenerated the clips:
	python -I check_clip_reduction.py --before <backup folder>
	python -I check_clip_reduction.py --before <backup folder> --after ../../Assets/Resources/AnimationClips --only Sword

	--before     folder with the .anim files from before the change (copy Resources/AnimationClips there first: Build
	             Controllers deletes and regenerates it, and it isn't in git)
	--after      folder with the regenerated .anim files (default: Assets/Resources/AnimationClips)
	--only       only clips whose file name contains this text
	--limit      percent of the skeleton height an end effector may move before it is flagged (default 0.5, ~9 mm on a
	             1.8 m character)
	--bones      also list the worst other bones of every clip (default: only the end effectors)

How it works:
	1. Reads the runtime curves of both versions of a clip from the .anim YAML: m_RotationCurves (quaternions),
	   m_PositionCurves and m_ScaleCurves, one per bone path. The bone hierarchy comes from the paths.
	2. Samples both at every frame of the original (its m_SampleRate, from 0 to m_StopTime), evaluating keys like Unity:
	   a cubic Hermite per segment from the keys' outSlope and inSlope (an infinite slope holds the key's value),
	   quaternions per component and normalized, values clamped to the first and last keys.
	   A curve the reduction removed (like a constant scale) keeps the value of the original curve, which must have
	   been constant; a removed curve that wasn't is reported.
	3. Forward kinematics from the root, and the world position difference of every bone per frame.
	4. Errors are given as a percent of the skeleton height (the vertical span of the bones on frame 0 of the A-Pose
	   clip) and in mm for a 1.8 m character. End effectors (hands, held items, feet, neck, item anchors) over --limit are
	   flagged, and the script exits with code 1.
"""

import argparse
import bisect
import glob
import math
import os
import re
import sys

# Hands, held items and feet, the top of the chain (Neck: the rig has no Head bone), and the anchors items are put away
# on: a held item must meet its anchor at the grab and put-away events, or the item pops
END_EFFECTORS = ('Hand.L', 'Hand.R', 'Item.L', 'Item.R', 'Foot.L', 'Foot.R', 'Toe.L', 'Toe.R', 'Neck',
	'BeltStraight.L', 'BeltStraight.R', 'BeltCurved.L', 'BeltCurved.R', 'BackStraight', 'BackCurved.L', 'BackCurved.R', 'BackShield')
HEIGHT_CLIP = 'CharacterArmature_0APose.anim'
REFERENCE_HEIGHT_MM = 1800.0
CONSTANT_EPSILON = 1e-4
SECTIONS = {'  m_RotationCurves:': 'rot', '  m_PositionCurves:': 'pos', '  m_ScaleCurves:': 'scale'}

VECTOR = re.compile(r'\{x: ([^,]+), y: ([^,}]+), z: ([^,}]+)(?:, w: ([^}]+))?\}')


def parse_args():
	ap = argparse.ArgumentParser(prog='check_clip_reduction.py')
	ap.add_argument('--before', required=True)
	ap.add_argument('--after', default=os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'Assets', 'Resources', 'AnimationClips'))
	ap.add_argument('--only', default=None)
	ap.add_argument('--limit', type=float, default=0.5)
	ap.add_argument('--bones', action='store_true')
	return ap.parse_args()


def parse_vector(text):
	m = VECTOR.search(text)
	values = [float(m.group(1)), float(m.group(2)), float(m.group(3))]

	if m.group(4) is not None:
		values.append(float(m.group(4)))

	return values


class Curve:
	# Keys of one bone channel: times, values (lists of 3 or 4 floats) and slopes
	def __init__(self):
		self.times = []
		self.values = []
		self.in_slopes = []
		self.out_slopes = []
		self.weighted = False

	def add(self, key):
		self.times.append(key['time'])
		self.values.append(key['value'])
		self.in_slopes.append(key['inSlope'])
		self.out_slopes.append(key['outSlope'])
		self.weighted = self.weighted or key['weighted']

	def is_constant(self):
		first = self.values[0]
		return all(abs(a - b) <= CONSTANT_EPSILON for v in self.values for a, b in zip(v, first))

	def evaluate(self, t):
		times = self.times

		if t <= times[0] or len(times) == 1:
			return list(self.values[0])
		if t >= times[-1]:
			return list(self.values[-1])

		i = bisect.bisect_right(times, t) - 1
		t0, t1 = times[i], times[i + 1]
		dt = t1 - t0
		s = (t - t0) / dt
		s2 = s * s
		s3 = s2 * s
		h00 = 2 * s3 - 3 * s2 + 1
		h10 = s3 - 2 * s2 + s
		h01 = -2 * s3 + 3 * s2
		h11 = s3 - s2
		v0, v1 = self.values[i], self.values[i + 1]
		m0, m1 = self.out_slopes[i], self.in_slopes[i + 1]
		out = []

		for c in range(len(v0)):
			if math.isinf(m0[c]) or math.isinf(m1[c]):
				out.append(v0[c])
			else:
				out.append(h00 * v0[c] + h10 * dt * m0[c] + h01 * v1[c] + h11 * dt * m1[c])

		return out


class Clip:
	def __init__(self, path):
		self.path = path
		self.name = os.path.basename(path)
		self.size = os.path.getsize(path)
		self.curves = {'rot': {}, 'pos': {}, 'scale': {}}
		self.stop_time = 0.0
		self.sample_rate = 24.0
		self.compressed = False
		self.read()

	def read(self):
		section = None
		curve = None
		key = None

		with open(self.path, encoding='utf-8') as fh:
			for line in fh:
				line = line.rstrip('\r\n')

				if line.startswith('  m_') or line.startswith('  serializedVersion'):
					section = SECTIONS.get(line)

					if line.startswith('  m_CompressedRotationCurves:') and not line.endswith('[]'):
						self.compressed = True
					elif line.startswith('  m_SampleRate:'):
						self.sample_rate = float(line.split(':')[1])
					elif line.startswith('  m_EditorCurves:'):
						break

					curve = None
					continue

				if line.startswith('    m_StopTime:'):
					self.stop_time = float(line.split(':')[1])
					continue

				if section is None:
					continue

				stripped = line.strip()

				if stripped == '- curve:':
					curve = Curve()
				elif stripped == '- serializedVersion: 3':
					key = {'weighted': False}
				elif key is not None and stripped.startswith('time:'):
					key['time'] = float(stripped[5:])
				elif key is not None and stripped.startswith('value:'):
					key['value'] = parse_vector(stripped)
				elif key is not None and stripped.startswith('inSlope:'):
					key['inSlope'] = parse_vector(stripped)
				elif key is not None and stripped.startswith('outSlope:'):
					key['outSlope'] = parse_vector(stripped)
				elif key is not None and stripped.startswith('weightedMode:'):
					key['weighted'] = int(stripped[13:]) != 0
				elif key is not None and stripped.startswith('outWeight:'):
					curve.add(key)
					key = None
				elif line.startswith('    path:'):
					if curve is not None and curve.times:
						self.curves[section][line[len('    path:'):].strip()] = curve
					curve = None

		# The clip settings (m_StopTime) are written after the editor curves in older layouts
		if self.stop_time == 0.0:
			with open(self.path, encoding='utf-8') as fh:
				for line in fh:
					if line.startswith('    m_StopTime:'):
						self.stop_time = float(line.split(':')[1])
						break

	def bones(self):
		paths = set()

		for channel in self.curves.values():
			paths.update(channel.keys())

		return paths

	def is_weighted(self):
		return any(c.weighted for channel in self.curves.values() for c in channel.values())


def q_mul(a, b):
	ax, ay, az, aw = a
	bx, by, bz, bw = b
	return [aw * bx + ax * bw + ay * bz - az * by,
			aw * by - ax * bz + ay * bw + az * bx,
			aw * bz + ax * by - ay * bx + az * bw,
			aw * bw - ax * bx - ay * by - az * bz]


def q_rotate(q, v):
	x, y, z, w = q
	vx, vy, vz = v
	# t = 2 * cross(q.xyz, v); v' = v + w * t + cross(q.xyz, t)
	tx = 2 * (y * vz - z * vy)
	ty = 2 * (z * vx - x * vz)
	tz = 2 * (x * vy - y * vx)
	return [vx + w * tx + (y * tz - z * ty),
			vy + w * ty + (z * tx - x * tz),
			vz + w * tz + (x * ty - y * tx)]


def q_normalize(q):
	n = math.sqrt(sum(c * c for c in q))
	return [c / n for c in q] if n > 0 else [0.0, 0.0, 0.0, 1.0]


def channel_value(clip, fallback, channel, path, t, default):
	curve = clip.curves[channel].get(path)

	if curve is None and fallback is not None:
		curve = fallback.curves[channel].get(path)
	if curve is None:
		return list(default)

	return curve.evaluate(t)


def world_positions(clip, fallback, order, t):
	# Positions of every bone at time t. Scale is taken as uniform (its x), which holds for these rigs
	world = {}
	positions = {}

	for path in order:
		parent = path.rsplit('/', 1)[0] if '/' in path else None
		rot = q_normalize(channel_value(clip, fallback, 'rot', path, t, (0.0, 0.0, 0.0, 1.0)))
		pos = channel_value(clip, fallback, 'pos', path, t, (0.0, 0.0, 0.0))
		scale = channel_value(clip, fallback, 'scale', path, t, (1.0, 1.0, 1.0))[0]

		if parent in world:
			p_pos, p_rot, p_scale = world[parent]
			offset = q_rotate(p_rot, [c * p_scale for c in pos])
			w_pos = [a + b for a, b in zip(p_pos, offset)]
			w_rot = q_mul(p_rot, rot)
			w_scale = p_scale * scale
		else:
			w_pos, w_rot, w_scale = pos, rot, scale

		world[path] = (w_pos, w_rot, w_scale)
		positions[path] = w_pos

	return positions


def skeleton_height(folder):
	path = os.path.join(folder, HEIGHT_CLIP)

	if not os.path.exists(path):
		return None

	clip = Clip(path)
	order = sorted(clip.bones(), key=lambda p: p.count('/'))
	ys = [p[1] for p in world_positions(clip, None, order, 0.0).values()]
	return max(ys) - min(ys)


def compare(before, after):
	"""Returns ({bone: (max error, mean error)}, removed non-constant curves) in rig units"""
	problems = []

	for channel in ('rot', 'pos', 'scale'):
		for path, curve in before.curves[channel].items():
			if path not in after.curves[channel] and not curve.is_constant():
				problems.append(f'{channel} {path.split("/")[-1]}')

	order = sorted(before.bones() | after.bones(), key=lambda p: p.count('/'))
	frames = max(1, int(round(before.stop_time * before.sample_rate)))
	errors = {path: [0.0, 0.0] for path in order}

	for f in range(frames + 1):
		t = min(f / before.sample_rate, before.stop_time)
		a = world_positions(before, None, order, t)
		b = world_positions(after, before, order, t)

		for path in order:
			d = math.dist(a[path], b[path])
			errors[path][0] = max(errors[path][0], d)
			errors[path][1] += d / (frames + 1)

	return {path: tuple(e) for path, e in errors.items()}, problems


def is_end_effector(path):
	return path.split('/')[-1] in END_EFFECTORS


def main():
	args = parse_args()
	height = skeleton_height(args.before)
	flagged = []
	total_before = total_after = 0
	compared = 0

	if not height:
		sys.exit(f'{HEIGHT_CLIP} not found in {args.before}: the skeleton height is measured on it')

	def pct(v):
		return 100.0 * v / height

	def mm(v):
		return REFERENCE_HEIGHT_MM * v / height

	print(f'Skeleton height: {height:.4f} rig units (errors: % of it, and mm on a {REFERENCE_HEIGHT_MM / 1000:.1f} m character)\n')

	for before_path in sorted(glob.glob(os.path.join(args.before, '*.anim'))):
		name = os.path.basename(before_path)
		after_path = os.path.join(args.after, name)

		if args.only and args.only not in name:
			continue
		if not os.path.exists(after_path):
			print(f'{name}: missing in --after')
			continue

		before = Clip(before_path)
		after = Clip(after_path)
		total_before += before.size
		total_after += after.size

		if not before.curves['rot'] and not before.curves['pos']:
			continue

		compared += 1
		errors, problems = compare(before, after)
		effectors = sorted(((p, e) for p, e in errors.items() if is_end_effector(p)), key=lambda x: -x[1][0])
		worst = effectors[0] if effectors else max(errors.items(), key=lambda x: x[1][0])
		over = [p for p, e in effectors if pct(e[0]) > args.limit]

		mark = '  FLAGGED' if over or problems else ''
		print(f'{name}: {before.size / 1024:,.0f} KB -> {after.size / 1024:,.0f} KB, worst {worst[0].split("/")[-1]} '
			f'{pct(worst[1][0]):.3f}% ({mm(worst[1][0]):.1f} mm, mean {mm(worst[1][1]):.1f} mm){mark}')

		for p, e in effectors:
			print(f'\t{p.split("/")[-1]:<10} max {mm(e[0]):6.2f} mm  mean {mm(e[1]):6.2f} mm')

		if args.bones:
			others = sorted(((p, e) for p, e in errors.items() if not is_end_effector(p)), key=lambda x: -x[1][0])[:5]

			for p, e in others:
				print(f'\t{p.split("/")[-1]:<10} max {mm(e[0]):6.2f} mm  mean {mm(e[1]):6.2f} mm')

		for problem in problems:
			print(f'\tremoved a curve that changes over time: {problem}')
		if after.compressed:
			print('\tthe reduced clip has compressed rotation curves, which this script does not read')
		if after.is_weighted() or before.is_weighted():
			print('\tsome keys use weighted tangents, which this script evaluates as unweighted')

		if over or problems:
			flagged.append(name)

	print(f'\n{compared} clips compared. Size: {total_before / 1048576:,.1f} MB -> {total_after / 1048576:,.1f} MB')

	if flagged:
		print(f'{len(flagged)} clips over {args.limit}% of the skeleton height ({mm(height * args.limit / 100):.1f} mm) on an end effector:')
		for name in flagged:
			print(f'\t{name}')
		sys.exit(1)

	print(f'No end effector moved over {args.limit}% of the skeleton height ({mm(height * args.limit / 100):.1f} mm)')


if __name__ == '__main__':
	main()
