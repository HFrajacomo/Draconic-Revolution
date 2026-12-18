"""
Puts a GEM-X motion capture take on CharacterArmature and saves it as an action of the opened file: Characters.blend, or
a humanoid monster's file such as Goblin.blend (its CharacterArmature is a library override of the player's rig, and the
feet are kept above the ground by the monster's own foot mesh).

Run headless with Blender (5.1):
	blender -b Characters.blend --python retarget_mocap.py -- --take walk.npz --action "Walk Forward" --mode loop --cycle-length 1.1 --out test.blend

	--take      .npz written by gemx_export.py from a GEM-X motion.pt
	--existing  instead of a take: fix the --action already in the file (a converted clip you may have edited by hand). Its
	            feet are planted and kept out of the ground and its --start-pose/--end-pose blended, as for a new one-shot;
	            the rest of its motion and every channel that doesn't change keep their keys. No --take or --mode.
	--action    the action to replace (it keeps its name, so battle styles and controllers keep working); when the file
	            has no action of that name, a new one is made (with a fake user)
	--mode      loop     a cycle of locomotion: travel removed, the cleanest cycle picked (clear of the start and stop, one step
	                     of each foot) and closed
	            idle     a standing loop: the cleanest stretch of --cycle-length seconds picked and closed
	            oneshot  attacks, sheathe and the like: the --start/--end stretch, kept in place, retimed to --duration
	--cycle-length     loop and idle: the length of the cycle to look for, in seconds (the old clip's length is a good start)
	--start, --end   the stretch of the take to use, in seconds of the take (default: all of it)
	--duration  oneshot: retime the stretch to last this many seconds; loop: retime one cycle (default: as performed)
	--smooth    jitter filter on fast-moving joints, in frames of the 30 fps take (default 1.0; 0 turns it off)
	--smooth-still   jitter filter on nearly still joints, in frames of the 30 fps take (default 4.0; 0 = same as --smooth)
	--flat-feet, --no-flat-feet   planted feet lie flat on the ground from landing to mid-contact, then roll onto the
	            ball of the foot as the captured heel lifts (default: on). A foot captured clearly on tiptoe keeps its angle,
	            pivoting on the ball of the foot
	--stride    loop: lengthen the stride so each planted foot sweeps this many leg lengths under the body, from ahead of the
	            hips to behind them (a run is about 0.8, a walk about 1.0; default 0 keeps the captured stride). For takes
	            performed nearly on the spot: the swing then carries the foot forward again, and the hips drop where needed
	--face      which way is forward: clip   the stretch's own average facing (default for loops and idles)
	                                  video  the whole video's facing while the performer stands still (default for oneshots):
	                                         every clip cut from one video faces the same way, and a twisting strike doesn't
	                                         turn its own clip off centre
	--head-straight   take away this share (0 to 1) of the head's turn away from straight ahead, so the eyes stay on the
	            target while the body twists (default 0: as captured)
	--grip-from finger, thumb and index pose taken from the first frame of this action (default: --action itself; a new
	            action without --grip-from keeps the fingers at rest)
	--start-pose, --end-pose   oneshot: start and/or end exactly on the first frame of this action (an attack begins and ends
	            in its weapon's idle). The difference fades over --start-blend / --end-blend seconds (default 0.3 / 0.5),
	            on top of the captured motion, so the move keeps going through the blend; a foot that has to move takes a step.
	            A bone the clip keys and that action doesn't (fingertips curled by hand) blends to its rest pose. With
	            --existing, a first or last frame that was set to the pose by itself (the clip snaps to it in one frame) is
	            replaced by the frame next to it first, so the blend makes the transition
	--out       save the result as this .blend (the input file is never written unless --in-place is given)
	--in-place  save into the opened file (make a backup first)
	--report    write a JSON report here

How it works (see README.md for the whole pipeline):
	1. The take's joint transforms go from SOMA's world (metres, Y up) to Blender's (Z up), turned so the character faces -Y like the rig.
	2. Every FK bone takes the world rotation of its SOMA joint, through a calibration offset found once from SOMA's zero pose:
	   each SOMA segment is aligned with the matching bone of the rig's rest pose, so A-pose and T-pose differences don't leak in.
	3. Legs stay on the rig's IK: hips and ankle positions are scaled from the take (by leg length) and placed on the ground,
	   planted feet are pinned while in contact, and knee poles follow the captured knee bend (over the toes when the leg
	   is nearly straight, where the bend is too small to read). The foot angle goes through IK_KneeTarget's rotation, which
	   Foot copies (Copy Rotation, Local/Local, some axes inverted; Foot doesn't inherit the shin's rotation).
	4. Item.L/R follow the wrist, so a held weapon stays in the palm. Fingers keep the grip pose of --grip-from.
	5. Every channel the old action keyed and the mocap doesn't drive keeps the old action's first-frame value.
	6. Jitter: every joint is filtered heavily while it is nearly still and lightly while it moves fast, so an idle loses
	   GEM-X's tremor and an attack keeps its snap. Legs are scaled by leg length and hung from the hip sockets, so the
	   knees bend as much as the captured ones.
	7. The result is resampled to 24 fps and keyed on every frame (the FBX export bakes every frame anyway).
	8. The take is first turned so the ground under its planted feet is level, and planted feet lie flat (--flat-feet).
	   No foot ever goes lower than its rest pose (the foot mesh's lowest point is checked on every frame), and where a
	   planted foot is out of the leg's reach the hips sink, instead of the foot hanging in the air.
"""
import argparse
import json
import math
import os
import sys

import bpy
import numpy as np
from mathutils import Euler, Matrix, Quaternion, Vector

ARMATURE = 'CharacterArmature'
OUT_FPS = 24.0
SRC_FPS = 30.0

# Target bone -> (SOMA joint whose world rotation drives it, calibration segment of SOMA joints, rig bone whose rest direction the segment matches)
FK_MAP = {}
for side, s in (('L', 'Left'), ('R', 'Right')):
	FK_MAP['Shoulder.' + side] = (s + 'Shoulder', (s + 'Shoulder', s + 'Arm'), 'Shoulder.' + side)
	FK_MAP['UpperArm.' + side] = (s + 'Arm', (s + 'Arm', s + 'ForeArm'), 'UpperArm.' + side)
	FK_MAP['LowerArm.' + side] = (s + 'ForeArm', (s + 'ForeArm', s + 'Hand'), 'LowerArm.' + side)
	FK_MAP['Hand.' + side] = (s + 'Hand', (s + 'Hand', s + 'HandMiddle2'), 'Hand.' + side)
	FK_MAP['HandJoint.' + side] = (s + 'Hand', (s + 'Hand', s + 'HandMiddle2'), 'Hand.' + side)	# the same rigid wrist as Hand
FK_MAP['Hips'] = ('Hips', ('Hips', 'Spine1'), 'Hips')
FK_MAP['LowerTorso'] = ('Spine2', ('Spine2', 'Chest'), 'LowerTorso')
FK_MAP['UpperTorso'] = ('Chest', ('Chest', 'Neck1'), 'UpperTorso')
FK_MAP['Neck'] = ('Head', ('Neck1', 'HeadEnd'), 'Neck')		# the rig's Neck bone carries the whole head
HEAD_JOINTS = ('Head', 'HeadEnd', 'Jaw', 'LeftEye', 'RightEye')	# --head-straight turns these together
# Order in which bases are solved: parents before children
FK_ORDER = ['Hips', 'LowerTorso', 'UpperTorso', 'Neck',
	'Shoulder.L', 'UpperArm.L', 'LowerArm.L', 'Hand.L', 'HandJoint.L',
	'Shoulder.R', 'UpperArm.R', 'LowerArm.R', 'Hand.R', 'HandJoint.R']

LEGS = {'L': ('LeftLeg', 'LeftShin', 'LeftFoot', 'LeftToeBase'), 'R': ('RightLeg', 'RightShin', 'RightFoot', 'RightToeBase')}

# Foot contact detection on the scaled ankle: slower than this (rig units per second) and lower than this above its resting height
CONTACT_SPEED = 0.9
CONTACT_HEIGHT = 0.18
POLE_DISTANCE = 0.8		# knee pole this far in front of the knee
# Knee direction: the captured bend counts fully below this knee angle and not at all above the second (degrees, 180 =
# straight); in between it blends into the toes' direction, since a nearly straight leg's bend is mostly noise
POLE_BEND_FULL = 155.0
POLE_BEND_NONE = 172.0
# Adaptive jitter filter: joints slower than the first speed get --smooth-still, faster than the second get --smooth
STILL_DEG_S = (20.0, 90.0)		# rotation speed, degrees per second
STILL_M_S = (0.10, 0.50)		# position speed, metres per second (the take's own units)
GROUND_SPEED = 0.15				# an ankle slower than this (m/s) counts as standing, for finding the ground
# Locomotion cycles (--mode loop): a take whose hips travel faster than TRAVEL_SPEED (m/s, 90th percentile) is a travelling
# take, and its frames slower than STILL_FRACTION of that speed are its start or stop, never part of the cycle; a foot faster
# than SWING_SPEED (m/s) is swinging, and each foot must swing exactly once per cycle
TRAVEL_SPEED = 0.2
STILL_FRACTION = 0.25
SWING_SPEED = 0.4
TRAVEL_MATCH = 0.5				# cycle ends: 1 m/s of difference in travel velocity costs like 0.5 m of pose difference
FOOT_MATCH = 1.0				# cycle ends: the ankles' offsets from the hips count this much on top of the pose (a mismatch there slides the feet)
MIN_STEPS = 3					# fewer steps per foot than this in a loop take gets a warning (the first and last are the start and stop)
# Ground levelling: GEM-X's floor can come out tilted by a few degrees. The planted ankles (slower than GROUND_SPEED) are fitted
# with a plane and the take is turned level, along each horizontal axis over which they spread at least LEVEL_SPREAD metres
# (a take on the spot can't show a tilt along an axis the feet don't spread over; a stance's width is enough to show the sideways
# roll that otherwise leans the whole body); a tilt above LEVEL_MAX_DEG is more likely a real slope or a bad fit, and is left alone
LEVEL_SPREAD = 0.3
LEVEL_MAX_DEG = 15.0
FLAT_EASE = 3			# flat feet: frames of the take over which a foot eases from its captured angle to flat, before and after a contact
BALL_SHARE = 0.6		# the ball of the foot, which the heel pivots about late in a contact, is this far along the Foot bone (horizontally)
STRIDE_PIVOT_DEG = 30.0	# --stride: the heel lifts by up to this much at push-off (rolling onto the ball), so the leg reaches the longer stride
STRIDE_FOLLOW = 0.3		# --stride: share of the planted foot's backward speed it keeps as it leaves and reaches the ground (more swings it further behind and ahead)
STRIDE_HIPS_EASE = 3	# --stride: frames of the take over which the hips ease down before a contact (to keep the planted foot reachable) and up after it
POLE_SMOOTH = 2.0		# Gaussian smoothing of the knee direction, in frames of the take
FLIP_DEG = 25.0			# a bone turning more than this in one output frame, and FLIP_SPIKE times more than in the frames
FLIP_SPIKE = 2.0		# around it, is reported as a flip
FOOT_MISS_DEG = 1.0		# the evaluated foot may differ from the captured one by at most this much
TIPTOE_DEG = (15.0, 30.0)	# a planted foot captured toe-down by less than the first angle lies flat (GEM-X's feet are often a few degrees
						# off), by more than the second keeps its captured angle, pivoting on the ball of the foot (a lunge on tiptoe)
BLEND_STEP = 0.08		# --start-pose/--end-pose: a foot that has to move farther than this (rig units) to reach the pose takes a step
STEP_LIFT = (0.35, 0.25)	# a step lifts the foot by this share of its move, at most this high (rig units)
STEP_SHARE = 0.6		# when both feet step, each steps in this share of the blend, the farther one first
SNAP = (3.0, 0.02)		# --existing: an end frame that changes more than this many times as much as the frame next to it does, and more
				# than this much, was set to a pose by itself (a snap); it is replaced by the frame next to it before the blend
REST_VALUE = {'location': (0.0, 0.0, 0.0), 'rotation_quaternion': (1.0, 0.0, 0.0, 0.0), 'rotation_euler': (0.0, 0.0, 0.0),
	'rotation_axis_angle': (0.0, 0.0, 1.0, 0.0), 'scale': (1.0, 1.0, 1.0)}	# a bone channel's value at rest
LEG_REACH = 0.999		# IK targets are kept within this fraction of the leg's length, so the stretchy IK never stretches (0.999 still lets a knee straighten to about 175 degrees)


def parse_args():
	argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
	ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
	ap.add_argument('--take', default=None)
	ap.add_argument('--existing', action='store_true')
	ap.add_argument('--action', required=True)
	ap.add_argument('--mode', choices=('loop', 'idle', 'oneshot'), default=None)
	ap.add_argument('--cycle-length', type=float, default=1.1)
	ap.add_argument('--start', type=float, default=None)
	ap.add_argument('--end', type=float, default=None)
	ap.add_argument('--duration', type=float, default=None)
	ap.add_argument('--smooth', type=float, default=1.0)
	ap.add_argument('--smooth-still', type=float, default=4.0)
	ap.add_argument('--flat-feet', action=argparse.BooleanOptionalAction, default=None)
	ap.add_argument('--stride', type=float, default=0.0)
	ap.add_argument('--grip-from', default=None)
	ap.add_argument('--face', choices=('clip', 'video'), default=None)
	ap.add_argument('--head-straight', type=float, default=0.0)
	ap.add_argument('--start-pose', default=None)
	ap.add_argument('--end-pose', default=None)
	ap.add_argument('--start-blend', type=float, default=0.3)
	ap.add_argument('--end-blend', type=float, default=0.5)
	ap.add_argument('--out', default=None)
	ap.add_argument('--in-place', action='store_true')
	ap.add_argument('--report', default=None)
	args = ap.parse_args(argv)
	if not args.out and not args.in_place:
		ap.error('give --out <file.blend>, or --in-place to write the opened file')
	if args.existing:
		if args.take or (args.mode and args.mode != 'oneshot'):
			ap.error('--existing works on the action already in the file, as a one-shot: leave out --take and --mode')
		if args.face or args.head_straight:
			ap.error('--face and --head-straight need the take: convert the clip again instead of --existing')
		args.mode = 'oneshot'
	elif not args.take or not args.mode:
		ap.error('give --take and --mode (or --existing, to fix an action already in the file)')
	if args.flat_feet is None:
		args.flat_feet = True
	if args.face is None:
		args.face = 'video' if args.mode == 'oneshot' else 'clip'
	if not 0.0 <= args.head_straight <= 1.0:
		ap.error('--head-straight is a share, from 0 to 1')
	if (args.start_pose or args.end_pose) and args.mode != 'oneshot':
		ap.error('--start-pose and --end-pose are for --mode oneshot (loops and idles join onto themselves)')
	if args.stride and args.mode != 'loop':
		ap.error('--stride is for --mode loop')
	return args


# ---------------------------------------------------------------- numeric helpers

def gaussian_smooth(arr, sigma):
	"""Gaussian filter along axis 0, edges held"""
	if sigma <= 0 or len(arr) < 3:
		return arr.copy()
	r = int(math.ceil(3 * sigma))
	k = np.exp(-0.5 * (np.arange(-r, r + 1) / sigma) ** 2)
	k /= k.sum()
	pad = np.concatenate([np.repeat(arr[:1], r, 0), arr, np.repeat(arr[-1:], r, 0)], 0)
	out = np.zeros_like(arr)
	for i, w in enumerate(k):
		out += w * pad[i:i + len(arr)]
	return out


def quat_continuity(q):
	"""Flips quaternion signs so consecutive frames lie on the same hemisphere ((T, ..., 4), w first)"""
	q = q.copy()
	for t in range(1, len(q)):
		dot = (q[t] * q[t - 1]).sum(-1, keepdims=True)
		q[t] *= np.where(dot < 0, -1.0, 1.0)
	return q


def smooth_quats(q, sigma):
	q = gaussian_smooth(quat_continuity(q), sigma)
	return q / np.linalg.norm(q, axis=-1, keepdims=True)


def _blend_weight(speed, lo, hi, sigma):
	"""0 where a joint is slower than lo, 1 faster than hi, eased and spread over time so the switch is invisible"""
	x = np.clip((speed - lo) / (hi - lo), 0.0, 1.0)
	x = gaussian_smooth(x, max(sigma, 1.0))
	return x * x * (3 - 2 * x)


def adaptive_smooth_quats(q, light, still, fps):
	"""(T, J, 4): per joint and frame, heavy filtering while the joint barely turns, light while it turns fast"""
	q = quat_continuity(q)
	q_l = smooth_quats(q, light)
	if still <= light:
		return q_l
	q_h = smooth_quats(q, still)
	speed = np.zeros(q.shape[:2])
	dots = np.clip(np.abs((q_h[1:] * q_h[:-1]).sum(-1)), 0.0, 1.0)
	speed[1:] = np.degrees(2 * np.arccos(dots)) * fps
	speed[0] = speed[1]
	w = _blend_weight(speed, STILL_DEG_S[0], STILL_DEG_S[1], still)[..., None]
	out = (1 - w) * q_h + w * q_l
	return out / np.linalg.norm(out, axis=-1, keepdims=True)


def adaptive_smooth_pos(p, light, still, fps):
	"""(T, J, 3): the same for positions, by linear speed"""
	p_l = gaussian_smooth(p, light)
	if still <= light:
		return p_l
	p_h = gaussian_smooth(p, still)
	speed = np.zeros(p.shape[:2])
	speed[1:] = np.linalg.norm(np.diff(p_h, axis=0), axis=-1) * fps
	speed[0] = speed[1]
	w = _blend_weight(speed, STILL_M_S[0], STILL_M_S[1], still)[..., None]
	return (1 - w) * p_h + w * p_l


def mat_to_quat_array(m):
	"""(..., 3, 3) rotation matrices -> (..., 4) quaternions, w first"""
	flat = m.reshape(-1, 3, 3)
	out = np.array([tuple(Matrix(x.tolist()).to_quaternion()) for x in flat])
	return out.reshape(m.shape[:-2] + (4,))


def Q(a):
	return Quaternion((float(a[0]), float(a[1]), float(a[2]), float(a[3])))


def V(a):
	return Vector((float(a[0]), float(a[1]), float(a[2])))


def sample(arr, t, quat=False):
	"""Value of a per-frame array at fractional frame t (normalised lerp for quaternions)"""
	i = int(math.floor(t))
	i = max(0, min(len(arr) - 1, i))
	j = min(len(arr) - 1, i + 1)
	f = min(max(t - i, 0.0), 1.0)
	a, b = arr[i], arr[j]
	if quat and np.dot(a, b) < 0:
		b = -b
	v = a * (1 - f) + b * f
	return v / np.linalg.norm(v) if quat else v


# ---------------------------------------------------------------- the take

class Take:
	"""The take in rig space: world rotations (T, J, 4) and positions (T, J, 3), Z up, facing -Y"""

	def __init__(self, path):
		d = np.load(path, allow_pickle=False)
		self.names = [str(n) for n in d['names']]
		self.index = {n: i for i, n in enumerate(self.names)}
		world = d['world'].astype(np.float64)
		zero = d['zero'].astype(np.float64)
		self.contacts_logits = d['contacts'] if 'contacts' in d.files else None
		self.fps = float(d['fps']) if 'fps' in d.files else SRC_FPS

		# Y up -> Z up: (x, y, z) -> (x, -z, y)
		C = np.array([[1, 0, 0], [0, 0, -1], [0, 1, 0]], dtype=np.float64)
		self.zero_rot = C @ zero[:, :3, :3]
		self.zero_pos = (C @ zero[:, :3, 3, None])[..., 0]
		self.rot = C @ world[:, :, :3, :3]
		self.pos = (C @ world[:, :, :3, 3, None])[..., 0]

		# The zero pose faces -Y
		self._turn_zero(self._facing_angle(self.zero_pos[None])[0])

	def j(self, name):
		return self.index[name]

	def _facing_angle(self, pos):
		"""Per frame, the angle about Z that turns the body's facing to -Y (facing = left x up, left = LeftLeg - RightLeg)"""
		left = pos[:, self.j('LeftLeg')] - pos[:, self.j('RightLeg')]
		fwd = np.stack([left[:, 1], -left[:, 0], np.zeros(len(left))], 1)	# left x (0,0,1)
		ang = np.arctan2(fwd[:, 1], fwd[:, 0])
		return -math.pi / 2 - ang

	@staticmethod
	def _rz(a):
		c, s = math.cos(a), math.sin(a)
		return np.array([[c, -s, 0], [s, c, 0], [0, 0, 1]], dtype=np.float64)

	def _turn_zero(self, a):
		R = self._rz(a)
		self.zero_rot = R @ self.zero_rot
		self.zero_pos = (R @ self.zero_pos[..., None])[..., 0]

	def trim(self, start, end):
		n = len(self.rot)
		a = 0 if start is None else max(0, int(round(start * self.fps)))
		b = n if end is None else min(n, int(round(end * self.fps)) + 1)
		return self.cut(a, b)

	def cut(self, a, b):
		"""Keeps frames a .. b - 1"""
		self.rot, self.pos = self.rot[a:b], self.pos[a:b]
		if hasattr(self, 'quat'):
			self.quat = self.quat[a:b]
		if self.contacts_logits is not None:
			self.contacts_logits = self.contacts_logits[a:b]
		return a, b

	def facing_turn(self, standing=False):
		"""The turn about Z (radians) that brings the average facing to -Y: over every frame, or (standing) over the frames
		whose hips stand still, which in a whole video is where the performer faces the way they mean to"""
		ang = self._facing_angle(self.pos)
		if standing:
			still = ground_speed(self.pos[:, self.j('Hips')], self.fps) < GROUND_SPEED
			if still.sum() >= 10:
				ang = ang[still]
		return math.atan2(np.sin(ang).mean(), np.cos(ang).mean())

	def face_forward(self, a=None):
		"""Turns the whole take by a (radians about Z), by default so its own average facing is -Y"""
		if a is None:
			a = self.facing_turn()
		R = self._rz(a)
		self.rot = R @ self.rot
		self.pos = (R @ self.pos[..., None])[..., 0]
		if hasattr(self, 'quat'):
			self.quat = mat_to_quat_array(self.rot)
		return math.degrees(a)

	def head_headings(self):
		"""(T,) heading of the face in degrees, 0 = -Y (straight ahead once the take faces forward), + toward +X"""
		h = self.j('Head')
		f = self.rot[:, h] @ (self.zero_rot[h].T @ np.array([0.0, -1.0, 0.0]))	# the zero pose faces -Y
		return np.degrees(np.arctan2(f[:, 0], -f[:, 1]))

	def straighten_head(self, share):
		"""Turns the head (and the joints above it) about the vertical, taking away this share of its heading away from
		straight ahead. Returns the largest heading before and after, in degrees"""
		before = self.head_headings()
		h = self.j('Head')
		joints = [self.j(n) for n in HEAD_JOINTS if n in self.index]
		for t, deg in enumerate(before):
			R = self._rz(math.radians(-share * deg))
			piv = self.pos[t, h].copy()
			for k in joints:
				self.rot[t, k] = R @ self.rot[t, k]
				self.pos[t, k] = piv + R @ (self.pos[t, k] - piv)
		if hasattr(self, 'quat'):
			self.quat = mat_to_quat_array(self.rot)
		return float(np.abs(before).max()), float(np.abs(self.head_headings()).max())

	def level(self):
		"""Turns the take so the ground under its planted ankles is level. Returns the tilt in degrees and whether it was removed."""
		pts = []
		for sd in 'LR':
			ank = self.pos[:, self.j(LEGS[sd][2])]
			pts.append(ank[ground_speed(ank, self.fps) < GROUND_SPEED])
		pts = np.concatenate(pts)
		if len(pts) < 10:
			return 0.0, False
		xy = pts[:, :2] - pts[:, :2].mean(0)
		_, axes = np.linalg.eigh(np.cov(xy.T))
		cols = [axes[:, k] for k in (1, 0) if np.ptp(xy @ axes[:, k]) >= LEVEL_SPREAD]
		if not cols:
			return 0.0, False
		A = np.stack([xy @ c for c in cols] + [np.ones(len(xy))], 1)
		keep = np.ones(len(pts), bool)
		for _ in range(3):		# the lowest points are the planted ones: a foot turning in mid-air is slow too, but higher
			coef = np.linalg.lstsq(A[keep], pts[keep, 2], rcond=None)[0]
			r = pts[:, 2] - A @ coef
			keep = r < np.median(r[keep]) + 0.02
		grad = sum(coef[k] * cols[k] for k in range(len(cols)))
		n = Vector((-grad[0], -grad[1], 1.0)).normalized()
		tilt = math.degrees(math.acos(min(1.0, n.z)))
		if tilt > LEVEL_MAX_DEG:
			return tilt, False
		R = np.array(n.rotation_difference(Vector((0, 0, 1))).to_matrix())
		self.rot = R @ self.rot
		self.pos = (R @ self.pos[..., None])[..., 0]
		if hasattr(self, 'quat'):
			self.quat = mat_to_quat_array(self.rot)
		return tilt, True

	def smooth(self, light, still):
		"""Filters jitter, heavily on nearly still joints and lightly on fast ones; rotations are kept as matrices too,
		so later turns stay consistent"""
		still = max(still, light)
		q = adaptive_smooth_quats(mat_to_quat_array(self.rot), light, still, self.fps)
		self.rot = np.array([np.array(Q(x).to_matrix()) for x in q.reshape(-1, 4)]).reshape(self.rot.shape)
		self.pos = adaptive_smooth_pos(self.pos, light, still, self.fps)
		self.quat = q


# ---------------------------------------------------------------- the rig

class Rig:
	def __init__(self, arm):
		self.arm = arm
		self.rest = {b.name: b.matrix_local.copy() for b in arm.data.bones}
		self.rest_rot = {n: m.to_quaternion() for n, m in self.rest.items()}
		self.parent = {b.name: (b.parent.name if b.parent else None) for b in arm.data.bones}
		self.head = {b.name: b.head_local.copy() for b in arm.data.bones}
		self.dir = {b.name: (b.tail_local - b.head_local).normalized() for b in arm.data.bones}
		self.length = {b.name: b.length for b in arm.data.bones}
		self.ankle_rest = {s: self.head['Foot.' + s].copy() for s in 'LR'}
		self.leg_length = {s: self.length['UpperLeg.' + s] + self.length['LowerLeg.' + s] for s in 'LR'}
		# Foot mesh points in the Foot bone's rest frame (relative to the ankle), and the lowest of them at rest: the floor
		inv = arm.matrix_world.inverted()
		self.sole, self.sole_floor = {}, {}
		for s in 'LR':
			pts = []
			for o in bpy.data.objects:
				g = o.vertex_groups.get('Foot.' + s) if o.type == 'MESH' else None
				if g is None or not any(m.type == 'ARMATURE' and m.object == arm for m in o.modifiers):
					continue
				M = inv @ o.matrix_world
				pts += [M @ v.co for v in o.data.vertices if any(e.group == g.index and e.weight > 0.5 for e in v.groups)]
			if not pts:
				raise SystemExit('No mesh is weighted to Foot.%s, so the feet can\'t be kept above the ground' % s)
			r0 = self.rest_rot['Foot.' + s].inverted()
			self.sole[s] = np.array([tuple(r0 @ (p - self.ankle_rest[s])) for p in pts])
			self.sole_floor[s] = min(p.z for p in pts)

	def basis_rot(self, bone, arm_rot, parent_arm_rot):
		"""Pose-basis rotation of a bone from its armature-space rotation and its parent's"""
		p = self.parent[bone]
		if p is None:
			return self.rest_rot[bone].inverted() @ arm_rot
		rel = self.rest_rot[p].inverted() @ self.rest_rot[bone]
		return (parent_arm_rot @ rel).inverted() @ arm_rot

	def socket(self, side, hips_pos, hips_arm_rot):
		"""Armature-space position of the UpperLeg head, given the Hips bone's position and armature rotation"""
		rel = self.rest_rot['Hips'].inverted() @ (self.head['UpperLeg.' + side] - self.head['Hips'])
		return V(hips_pos) + (hips_arm_rot @ rel)

	def local_rest(self, bone):
		p = self.parent[bone]
		return self.rest[bone] if p is None else self.rest[p].inverted() @ self.rest[bone]


# ---------------------------------------------------------------- retarget

def calibrate(take, rig):
	"""Constant offsets: bone armature rotation = joint world rotation @ offset"""
	offsets = {}
	for bone, (joint, (a, b), dir_bone) in FK_MAP.items():
		d_src = V(take.zero_pos[take.j(b)] - take.zero_pos[take.j(a)]).normalized()
		delta = d_src.rotation_difference(rig.dir[dir_bone])
		r_cal = delta @ Q(mat_to_quat_array(take.zero_rot[take.j(joint)][None])[0])
		offsets[bone] = r_cal.inverted() @ rig.rest_rot[bone]
	# Foot: the SOMA foot's ankle -> toe segment matches the rig's Foot bone
	for s, (_, _, foot, toe) in LEGS.items():
		d_src = V(take.zero_pos[take.j(toe)] - take.zero_pos[take.j(foot)]).normalized()
		delta = d_src.rotation_difference(rig.dir['Foot.' + s])
		r_cal = delta @ Q(mat_to_quat_array(take.zero_rot[take.j(foot)][None])[0])
		offsets['Foot.' + s] = r_cal.inverted() @ rig.rest_rot['Foot.' + s]
	return offsets


def scale_and_ground(take, rig):
	"""Scale from the take's leg length (hip socket - knee - ankle, zero pose) to the rig's, and the take's ankle height
	when standing: the median height of the lower ankle over the frames where it is nearly still"""
	zp = take.zero_pos
	src = np.mean([np.linalg.norm(zp[take.j(LEGS[sd][0])] - zp[take.j(LEGS[sd][1])]) +
		np.linalg.norm(zp[take.j(LEGS[sd][1])] - zp[take.j(LEGS[sd][2])]) for sd in 'LR'])
	s = float(np.mean([rig.leg_length[sd] for sd in 'LR']) / src)
	both = np.stack([take.pos[:, take.j(LEGS[sd][2])] for sd in 'LR'], 1)		# (T, 2, 3)
	low = np.argmin(both[:, :, 2], axis=1)
	a = both[np.arange(len(both)), low]
	speed = np.zeros(len(a))
	speed[1:] = np.linalg.norm(np.diff(a[:, :2], axis=0), axis=1) * take.fps
	speed[0] = speed[1] if len(a) > 1 else 0
	standing = a[speed < GROUND_SPEED, 2]
	ground = float(np.median(standing)) if len(standing) >= 5 else float(np.percentile(a[:, 2], 5))
	return s, ground


def to_rig_space(take, s, ground, ankle_z, origin):
	"""Maps take positions (T, ..., 3) to rig positions: scaled, the standing ankle height put on the rig's"""
	def f(p):
		out = (p - origin) * s
		out[..., 2] = (p[..., 2] - ground) * s + ankle_z
		return out
	return f


def sole_height(rig, sd, foot_rot, ankle):
	"""(T,) height of the foot mesh's lowest point above its rest height (the ground), for each frame"""
	out = np.zeros(len(ankle))
	for t in range(len(ankle)):
		R = np.array(Q(foot_rot[t]).to_matrix())
		out[t] = ankle[t][2] + float((rig.sole[sd] @ R.T)[:, 2].min()) - rig.sole_floor[sd]
	return out


def detect_contacts(ankle, rest_z, fps, sole=None):
	"""(T, 3) rig-space ankle -> boolean (T,) planted: slow, and the ankle near its rest height (or, given the foot's
	sole height, its lowest point near the ground, so a foot on its toes with the heel up counts as planted)"""
	vel = np.zeros(len(ankle))
	vel[1:] = np.linalg.norm(np.diff(ankle[:, :2], axis=0), axis=1) * fps
	vel[0] = vel[1] if len(vel) > 1 else 0
	low = (ankle[:, 2] < rest_z + CONTACT_HEIGHT) if sole is None else (sole < CONTACT_HEIGHT)
	c = (vel < CONTACT_SPEED) & low
	# drop single-frame blips
	for t in range(1, len(c) - 1):
		if c[t - 1] == c[t + 1] != c[t]:
			c[t] = c[t - 1]
	return c


def pin_feet(ankle, contact, rest_z, flat=False):
	"""Pins a planted ankle in place: each contact span holds its average spot, eased over 2 frames at its edges.
	A flat foot's ankle sits at its rest height, where the whole sole touches the ground."""
	out = ankle.copy()
	t, n = 0, len(ankle)
	spans = []
	while t < n:
		if not contact[t]:
			t += 1
			continue
		a = t
		while t < n and contact[t]:
			t += 1
		spans.append((a, t))
	for a, b in spans:
		spot = ankle[a:b].mean(0)
		spot[2] = rest_z if flat else max(rest_z, min(spot[2], ankle[a:b, 2].min()))
		for i in range(a, b):
			out[i] = spot
		for k, w in ((1, 0.66), (2, 0.33)):
			for i in (a - k, b - 1 + k):
				if 0 <= i < n and not contact[i]:
					out[i] = ankle[i] * (1 - w) + spot * w
	out[:, 2] = np.maximum(out[:, 2], rest_z)
	return out, spans


def join_seam(spans, n):
	"""A loop's frame n - 1 is its frame 0, so a contact that runs across the seam is one contact, not a contact that ends
	on the last frame plus one that starts on frame 0 (each half would get its own push-off, lifting the heel at the
	loop's ends while the foot is planted). The joined span is (a, n - 1 + k): its frames past n - 2 are frames 0..k - 1."""
	if len(spans) < 2 or spans[0][0] != 0 or spans[-1][1] != n:
		return spans
	return spans[1:-1] + [(spans[-1][0], n - 1 + spans[0][1])]


def contact_weight(n, spans, ease, cyclic):
	"""(n,) 1 inside the contact spans, easing to 0 over `ease` frames on both sides (a loop's frame n - 1 is its frame 0)"""
	w = np.zeros(n)
	shifts = (-(n - 1), 0, n - 1) if cyclic else (0,)
	for a, b in spans:
		for sh in shifts:
			for t in range(n):
				u = t - sh
				d = (a - u) if u < a else (u - (b - 1)) if u > b - 1 else 0
				if d < ease + 1:
					x = 1.0 - d / (ease + 1)
					w[t] = max(w[t], x * x * (3 - 2 * x))
	return w


def late_contact(n, spans, cyclic):
	"""(n,) 0 up to the middle of each contact, easing to 1 at its last frame, and 1 after it (while the foot eases back
	into its captured swing). A contact that lasts to the end of a one-shot, or through the whole of a loop (an idle's
	feet), has no push-off: it stays 0."""
	w = np.zeros(n)
	shifts = (-(n - 1), 0, n - 1) if cyclic else (0,)
	for a, b in spans:
		if (not cyclic and b >= n) or (cyclic and b - a >= n - 1):
			continue
		mid = 0.5 * (a + b - 1)
		for sh in shifts:
			for t in range(n):
				u = t - sh
				if mid < u <= b - 1 + FLAT_EASE:
					x = min(1.0, (u - mid) / max(1e-6, b - 1 - mid))
					w[t] = max(w[t], x * x * (3 - 2 * x))
	return w


def plant_feet(rig, sd, foot_rot, ankle, spans, n, cyclic, pivot_deg):
	"""Planted feet: flat on the ground (the rest angle, sole down, turned to the captured heading) from landing to
	mid-contact; from there the heel lifts, pivoting about the ball of the foot, by the captured toe-down angle or a ramp
	up to pivot_deg, whichever is larger; eased into and out of the captured swing. A foot captured clearly on tiptoe
	(TIPTOE_DEG) keeps its angle all through the contact. Returns the new rotations and ankles."""
	rest_q = rig.rest_rot['Foot.' + sd]
	yr = rest_q @ Vector((0, 1, 0))
	d = rig.dir['Foot.' + sd]
	ball_ahead = BALL_SHARE * rig.length['Foot.' + sd] * math.hypot(d.x, d.y)
	rest_z = rig.ankle_rest[sd].z
	w = contact_weight(n, spans, FLAT_EASE, cyclic)
	late = late_contact(n, spans, cyclic)
	rots, out = [], ankle.copy()
	for t in range(n):
		F = Q(foot_rot[t])
		y = F @ Vector((0, 1, 0))
		turn = Quaternion((0, 0, 1), math.atan2(y.y, y.x) - math.atan2(yr.y, yr.x))
		flat = turn @ rest_q
		yf = flat @ Vector((0, 1, 0))
		cap = math.degrees(math.atan2(-y.z, math.hypot(y.x, y.y)) - math.atan2(-yf.z, math.hypot(yf.x, yf.y)))	# toe-down
		x = min(1.0, max(0.0, (cap - TIPTOE_DEG[0]) / (TIPTOE_DEG[1] - TIPTOE_DEG[0])))
		theta = math.radians(max(late[t] * max(cap, pivot_deg, 0.0), x * x * (3 - 2 * x) * cap))
		side = turn @ Vector((1, 0, 0))
		Rp = Quaternion(side, theta)
		if (Rp @ yf).z > yf.z:		# the toe goes down, the heel up
			Rp = Quaternion(side, -theta)
		a0 = Vector((ankle[t][0], ankle[t][1], rest_z))
		fwd = turn @ Vector((yr.x, yr.y, 0)).normalized()
		ball = a0 + fwd * ball_ahead - Vector((0, 0, rest_z))
		a_pose = ball + Rp @ (a0 - ball)
		rots.append(tuple(F.slerp(Rp @ flat, w[t])))
		out[t] = np.array(V(ankle[t]).lerp(a_pose, w[t]))
	return quat_continuity(np.array(rots)), out


def cyclic_spans(c):
	"""(P,) booleans of one loop period -> [(start, length)] runs of True, a run may wrap past the end"""
	P = len(c)
	if c.all() or not c.any():
		return []
	s0 = int(np.flatnonzero(~c)[0])		# start from a frame off the ground, so no run is cut by the wrap
	runs, t = [], 0
	while t < P:
		i = (s0 + t) % P
		if c[i]:
			L = 0
			while t < P and c[(s0 + t) % P]:
				L += 1
				t += 1
			runs.append((i, L))
		else:
			t += 1
	return runs


def stride_offsets(c, extra):
	"""(P,) contact booleans of one loop period and the extra sweep -> (P,) offsets along the travel direction: while planted
	the foot moves back from +extra/2 to -extra/2 at a constant speed; off the ground a cubic carries it forward again,
	leaving and arriving with STRIDE_FOLLOW of that speed (so it follows through a little behind, and reaches a little past
	its landing spot before setting down)"""
	P = len(c)
	runs = cyclic_spans(c)
	if len(runs) != 1:
		return None
	a, Lc = runs[0]
	Ls = P - Lc
	if Lc < 2 or Ls < 2:
		return None
	u = np.zeros(P)
	rate = extra / Lc				# per frame
	for k in range(Lc + 1):
		u[(a + k) % P] = extra / 2 - rate * k
	m = -rate * Ls * STRIDE_FOLLOW	# Hermite tangents, over the swing's normalised time
	for k in range(1, Ls):
		x = k / Ls
		h00, h10, h01, h11 = 2*x**3 - 3*x**2 + 1, x**3 - 2*x**2 + x, -2*x**3 + 3*x**2, x**3 - x**2
		u[(a + Lc + k) % P] = h00 * (-extra / 2) + h10 * m + h01 * (extra / 2) + h11 * m
	return u


def ground_speed(p, fps):
	"""(T, 3) positions -> (T,) horizontal speed in m/s, averaged over 5 frames"""
	v = np.zeros(len(p))
	if len(p) > 1:
		v[1:] = np.linalg.norm(np.diff(p[:, :2], axis=0), axis=1) * fps
		v[0] = v[1]
	return np.convolve(np.pad(v, 2, mode='edge'), np.ones(5) / 5, mode='valid')


def gait(take, fps):
	"""What a locomotion cycle must respect: (still, onsets).
	still: (T,) frames where a travelling take stands still (its start and stop), all False if the take doesn't travel.
	onsets: per foot, the frames where a swing starts; None if a foot never swings (an air loop or the like)."""
	spd = ground_speed(take.pos[:, take.j('Hips')], fps)
	ref = float(np.percentile(spd, 90))
	still = spd < STILL_FRACTION * ref if ref > TRAVEL_SPEED else np.zeros(len(spd), bool)
	onsets = []
	for sd in 'LR':
		sw = ground_speed(take.pos[:, take.j(LEGS[sd][2])], fps) > SWING_SPEED
		onsets.append(np.flatnonzero(sw[1:] & ~sw[:-1]) + 1)
	if any(len(o) == 0 for o in onsets):
		onsets = None
	return still, onsets


def best_cycle(take, fps, cycle, locomotion, lo=0.6, hi=1.5):
	"""The stretch [a, b] whose ends match best (pose, pose velocity, ankle placement and travel velocity), b - a near the
	expected cycle length. Pose is every third joint relative to the hips; GEM-X's Root is left out, as it stays at the origin
	while the body travels.
	A locomotion cycle also never contains the take's start or stop, and each foot steps exactly once in it."""
	h = take.j('Hips')
	feat = np.concatenate([take.pos[:, i] - take.pos[:, h] for i in range(len(take.names)) if i % 3 == 0 and take.names[i] != 'Root'], 1)
	feet = np.concatenate([take.pos[:, take.j(LEGS[sd][2])] - take.pos[:, h] for sd in 'LR'], 1)
	n = len(feat)
	vel = np.zeros_like(feat)
	vel[1:] = np.diff(feat, axis=0)
	travel = np.zeros((n, 2))
	if n > 1:
		travel[1:] = np.diff(take.pos[:, h, :2], axis=0) * fps
		travel[0] = travel[1]
	still_n = np.zeros(n + 1, int)		# still frames before each frame
	steps_n = None						# per foot, swing onsets up to each frame
	if locomotion:
		still, onsets = gait(take, fps)
		still_n[1:] = np.cumsum(still)
		if onsets is not None:
			steps_n = [np.cumsum(np.isin(np.arange(n), o)) for o in onsets]
	best = None
	for a in range(0, n):
		for b in range(a + int(cycle * lo * fps), min(n, a + int(cycle * hi * fps) + 1)):
			if still_n[b + 1] - still_n[a] > 0:
				continue
			if steps_n is not None and any(s[b] - s[a] != 1 for s in steps_n):
				continue
			cost = np.linalg.norm(feat[a] - feat[b]) + 0.5 * np.linalg.norm(vel[a] - vel[b]) * fps / 10
			cost += TRAVEL_MATCH * np.linalg.norm(travel[a] - travel[b]) + FOOT_MATCH * np.linalg.norm(feet[a] - feet[b])
			cost += 0.05 * abs((b - a) / fps - cycle)
			if best is None or cost < best[0]:
				best = (cost, a, b)
	if best is None:
		if locomotion:
			raise SystemExit('No full cycle of steady motion in the take (between --start and --end each foot must step once, '
				'without stopping, within %.2f-%.2f s): record 4 or more steps, or widen --start/--end or --cycle-length' % (cycle * lo, cycle * hi))
		raise SystemExit('The take is too short for a %.2f s cycle' % cycle)
	return best


def close_loop_quats(q):
	"""Spreads the end/start mismatch over the cycle so the last frame equals the first: q(t) @ slerp(I, q(T)^-1 q(0), t/T)"""
	T = len(q) - 1
	out = q.copy()
	end_fix = Q(q[-1]).inverted() @ Q(q[0])
	if end_fix.w < 0:
		end_fix.negate()		# the short way round
	for t in range(len(q)):
		fix = Quaternion().slerp(end_fix, t / T)
		v = Q(q[t]) @ fix
		out[t] = tuple(v)
	return out


def close_loop_vec(p):
	T = len(p) - 1
	ramp = np.linspace(0, 1, len(p)).reshape(-1, *([1] * (p.ndim - 1)))
	return p + (p[0] - p[-1]) * ramp


def knee_directions(take, sd, foot_rot):
	"""(T, 3) unit directions the knee points to, perpendicular to the hip-ankle line, measured on the take's own joints.
	The captured bend counts on bent legs; on nearly straight legs it fades into the toes' direction (the bone's +Y), and
	the result never points behind the toes, so a straight leg can't flip its knee around."""
	hip, shin, foot = (take.pos[:, take.j(LEGS[sd][i])] for i in range(3))
	n = len(hip)
	out = np.zeros((n, 3))
	for t in range(n):
		h, k, a = V(hip[t]), V(shin[t]), V(foot[t])
		axis = (a - h).normalized()
		toe = Q(foot_rot[t]) @ Vector((0, 1, 0))
		toe = toe - axis * toe.dot(axis)
		toe = toe.normalized() if toe.length > 1e-6 else Vector((0, -1, 0))
		bend = (k - h) - axis * (k - h).dot(axis)
		angle = math.degrees((h - k).angle(a - k, math.pi))
		x = min(max((POLE_BEND_NONE - angle) / (POLE_BEND_NONE - POLE_BEND_FULL), 0.0), 1.0)
		w = x * x * (3 - 2 * x)
		d = toe * (1 - w)
		if bend.length > 1e-6:
			d = d + bend.normalized() * w
		back = d.dot(toe)
		if back < 0:
			d = d - toe * back		# never behind the toes: at most sideways
		if d.length < 1e-6:
			d = toe
		out[t] = tuple(d.normalized())
	out = gaussian_smooth(out, POLE_SMOOTH)
	return out / np.maximum(np.linalg.norm(out, axis=1, keepdims=True), 1e-9)


def lengthen_stride(args, rig, n, fps, contacts, travel, hips, arm_rot, ankle, pole):
	"""Adds the stride a take performed on the spot lacks: in place, along the travel direction (the facing if the take
	barely travels). Changes ankle, pole and hips in place; returns report fields."""
	P = n - 1
	d = travel / np.linalg.norm(travel) if np.linalg.norm(travel) / (P / fps) > 0.2 else np.array([0.0, -1.0])
	out = {'stride_extra': {}}
	planted, runs = {}, {}
	for sd in 'LR':
		c = np.zeros(P, bool)
		for a, b in contacts[sd]:
			for t in range(a, b):
				c[t % P] = True		# frame n - 1 of a loop is its frame 0
		planted[sd] = c
		runs[sd] = cyclic_spans(c)
		if len(runs[sd]) != 1:
			print('WARNING: --stride needs one contact of each foot per cycle; %s has %d, its stride is left as captured' % (sd, len(runs[sd])))
	ok = [sd for sd in 'LR' if len(runs[sd]) == 1]
	if not ok:
		return out
	# One ground speed for both feet (else one of them skates): --stride leg lengths over the average contact time
	mean_c = np.mean([runs[sd][0][1] for sd in ok])
	speed = args.stride * np.mean([rig.leg_length[sd] for sd in 'LR']) / mean_c		# rig units per frame of the take
	for sd in ok:
		Lc = runs[sd][0][1]
		c = planted[sd]
		# the sweep the take already has: how far the planted foot moves back relative to the hips
		a0 = runs[sd][0][0]
		a1 = (a0 + Lc - 1) % P
		rel = lambda t: (ankle[sd][t, :2] - hips[t, :2]) @ d
		have = max(0.0, rel(a0) - rel(a1)) * Lc / max(1, Lc - 1)
		want = speed * Lc
		extra = max(0.0, want - have)
		u = stride_offsets(c, extra)
		if u is None:
			continue
		u = np.append(u, u[0])
		off = np.zeros((n, 3))
		off[:, :2] = u[:, None] * d[None, :]
		ankle[sd] += off
		pole[sd] += 0.5 * off
		out['stride_extra'][sd] = round(extra, 3)
	out['stride_speed'] = round(float(speed * fps), 4)
	return out


def keep_soles_up(rig, sd, foot_rot, ankle):
	"""Raises the ankle on every frame where the foot mesh's lowest point would go below its rest height (a toe or heel
	in the ground). Changes ankle in place; returns the largest lift."""
	lift = 0.0
	for t in range(len(ankle)):
		R = np.array(Q(foot_rot[t]).to_matrix())
		low = ankle[t][2] + float((rig.sole[sd] @ R.T)[:, 2].min())
		if low < rig.sole_floor[sd]:
			ankle[t][2] += rig.sole_floor[sd] - low
			lift = max(lift, rig.sole_floor[sd] - low)
	return lift


def keep_reachable(rig, n, contacts, hips, arm_rot, ankle, cyclic):
	"""Keeps planted feet within the legs' reach: through each contact the hips sink by as much as its farthest frame needs,
	easing down before it and up after it, so they are lowest while a foot is planted and rise in the flight phase, as in
	a run (a foot off the ground is let go: the IK lifts it towards the hip). Without it a planted foot the leg can't
	reach would hang in the air. Changes hips in place; returns the deepest drop."""
	frames = lambda a, b: [u if u < n else u - (n - 1) for u in range(a, b)]	# a loop's contact may run past the seam
	need = np.zeros(n)
	for sd in 'LR':
		for a, b in contacts[sd]:
			for t in frames(a, b):
				sock = rig.socket(sd, hips[t], Q(arm_rot['Hips'][t]))
				an = V(ankle[sd][t])
				R = rig.leg_length[sd] * LEG_REACH * 0.99
				h = math.hypot(an.x - sock.x, an.y - sock.y)
				if h < R and (sock - an).length > R:
					need[t] = max(need[t], (sock.z - an.z) - math.sqrt(R * R - h * h))
	drop = np.zeros(n)
	for sd in 'LR':
		for a, b in contacts[sd]:
			depth = float(max(need[t] for t in frames(a, b))) if b > a else 0.0
			drop = np.maximum(drop, depth * contact_weight(n, [(a, b)], STRIDE_HIPS_EASE, cyclic))
	hips[:, 2] -= drop
	return float(drop.max())


def retarget(args, arm, rig):
	take = Take(args.take)
	video_turn = take.facing_turn(standing=True) if args.face == 'video' else None	# before the take is cut to the stretch
	src_range = take.trim(args.start, args.end)
	take.smooth(args.smooth, args.smooth_still)
	tilt, levelled = take.level()
	s, ground = scale_and_ground(take, rig)
	report = {'take': os.path.basename(args.take), 'take_frames': [int(src_range[0]), int(src_range[1])], 'scale': round(s, 4), 'ground_m': round(ground, 4),
		'ground_tilt_deg': round(tilt, 1), 'levelled': levelled}

	# Loops and idles: the cycle whose ends match best (pose relative to the hips, travel velocity), then only that cycle is
	# kept; a locomotion cycle stays clear of the take's start and stop and holds one step of each foot
	fps = take.fps
	if args.mode == 'loop':
		_, onsets = gait(take, fps)
		report['steps_per_foot'] = 0 if onsets is None else int(min(len(o) for o in onsets))
	if args.mode in ('loop', 'idle'):
		cost, a, b = best_cycle(take, fps, args.cycle_length, args.mode == 'loop')
		report['cycle_frames'] = [int(src_range[0] + a), int(src_range[0] + b)]
		report['cycle_seconds'] = round((b - a) / fps, 3)
		report['cycle_match_cost'] = round(float(cost), 4)
		take.cut(a, b + 1)
	report['turned_deg'] = round(take.face_forward(video_turn), 1)
	report['facing'] = args.face
	if args.head_straight:
		was, now = take.straighten_head(args.head_straight)
		report['head_turn_deg'] = [round(was, 1), round(now, 1)]
	offsets = calibrate(take, rig)
	n = len(take.quat)

	ankle_z = 0.5 * (rig.ankle_rest['L'].z + rig.ankle_rest['R'].z)
	sockets = {sd: take.pos[:, take.j(LEGS[sd][0])] for sd in 'LR'}
	socket_mid = 0.5 * (sockets['L'] + sockets['R'])
	origin = np.array([socket_mid[0, 0], socket_mid[0, 1], 0.0])
	m = to_rig_space(take, s, ground, ankle_z, origin)

	# World (rig-space) channels at the take's rate
	arm_rot = {b: np.array([tuple(Q(take.quat[t, take.j(FK_MAP[b][0])]) @ offsets[b]) for t in range(n)]) for b in FK_MAP}
	foot_rot = {sd: np.array([tuple(Q(take.quat[t, take.j(LEGS[sd][2])]) @ offsets['Foot.' + sd]) for t in range(n)]) for sd in 'LR'}
	# Legs, feet first: each ankle goes where the take's is (scaled by leg length, on the ground), and each hip socket
	# hangs above its ankle at the captured offset scaled by that leg's own captured length, so every knee bends exactly
	# as much as in the take (GEM-X's legs differ a little in length between sides and over time, and on a straight leg
	# even 0.5 % shows as a bent knee). The pelvis then sits between the two sockets: the Hips bone is placed and turned
	# so the rig's socket line lies along them. Only the Hips bone changes: the spine and arms keep their captured world
	# rotations. (The two skeletons also put their sockets at different heights relative to the Hips joint.)
	zero, ident = Vector((0, 0, 0)), Quaternion()
	mid_rest = 0.5 * (rig.socket('L', zero, ident) + rig.socket('R', zero, ident))
	line_rest = rig.socket('L', zero, ident) - rig.socket('R', zero, ident)
	ankle, want_socket = {}, {}
	for sd in 'LR':
		knee_p, ank_p = take.pos[:, take.j(LEGS[sd][1])], take.pos[:, take.j(LEGS[sd][2])]
		cap_len = np.linalg.norm(knee_p - sockets[sd], axis=1) + np.linalg.norm(ank_p - knee_p, axis=1)
		ankle[sd] = m(ank_p)
		want_socket[sd] = ankle[sd] + (sockets[sd] - ank_p) * (rig.leg_length[sd] / cap_len)[:, None]
	hips_rot, hips = [], []
	for t in range(n):
		rh = Q(arm_rot['Hips'][t])
		fix = (rh @ line_rest).rotation_difference(V(want_socket['L'][t] - want_socket['R'][t]))
		rh = fix @ rh
		hips_rot.append(tuple(rh))
		hips.append(tuple(V(0.5 * (want_socket['L'][t] + want_socket['R'][t])) - rh @ mid_rest))
	arm_rot['Hips'] = quat_continuity(np.array(hips_rot))
	hips = np.array(hips)

	# Planted feet stay put (before the travel is removed, so they pin in the world)
	contacts = {}
	for sd in 'LR':
		sole = sole_height(rig, sd, foot_rot[sd], ankle[sd]) if args.mode == 'oneshot' else None	# one-shots: feet on their toes too
		c = detect_contacts(ankle[sd], rig.ankle_rest[sd].z, take.fps, sole)
		ankle[sd], spans = pin_feet(ankle[sd], c, rig.ankle_rest[sd].z, args.flat_feet)
		# A loop: one contact across the seam (pinned in two halves above, a cycle apart in the world, which line up
		# once the travel is removed), so its heel rolls once, where the foot really pushes off
		contacts[sd] = join_seam(spans, n) if args.mode in ('loop', 'idle') else spans

	# Knee poles: in front of the knee, in the direction the captured knee points
	knee_dir = {sd: knee_directions(take, sd, foot_rot[sd]) for sd in 'LR'}
	pole = {}
	for sd in 'LR':
		pl = np.zeros((n, 3))
		for t in range(n):
			h = rig.socket(sd, hips[t], Q(arm_rot['Hips'][t]))
			a = V(ankle[sd][t])
			axis = (a - h).normalized()
			d = V(knee_dir[sd][t])
			d = d - axis * d.dot(axis)
			if d.length < 1e-4:
				d = Q(foot_rot[sd][t]) @ Vector((0, 1, 0))
				d = d - axis * d.dot(axis)
			pl[t] = h.lerp(a, 0.5) + d.normalized() * POLE_DISTANCE
		pole[sd] = pl

	length = n - 1

	# Travel: loops lose the cycle's straight-line travel (and report it as the stride speed); idles and one-shots start
	# and end on the spot, keeping their sway and steps in between
	travel = hips[-1, :2] - hips[0, :2]
	if args.mode == 'loop':
		report['stride_speed'] = round(float(np.linalg.norm(travel) / (length / fps)), 4)
	ramp = np.linspace(0, 1, length + 1)[:, None]
	shift = np.zeros((length + 1, 3))
	shift[:, :2] = hips[0, :2] + travel * ramp
	if args.mode == 'idle':
		shift[:, :2] = hips[:, :2].mean(0)
	hips = hips - shift
	for sd in 'LR':
		ankle[sd] = ankle[sd] - shift
		pole[sd] = pole[sd] - shift

	if args.mode in ('loop', 'idle'):
		seam = max(float(np.linalg.norm(hips[0] - hips[-1])), *(float(np.linalg.norm(ankle[sd][0] - ankle[sd][-1])) for sd in 'LR'))
		report['seam_before_close'] = round(seam, 4)
		arm_rot = {k: close_loop_quats(v) for k, v in arm_rot.items()}
		foot_rot = {k: close_loop_quats(v) for k, v in foot_rot.items()}
		hips = close_loop_vec(hips)
		ankle = {k: close_loop_vec(v) for k, v in ankle.items()}
		pole = {k: close_loop_vec(v) for k, v in pole.items()}

	# Longer stride (loops): each planted foot sweeps --stride leg lengths back under the body, and swings forward again
	if args.mode == 'loop' and args.stride > 0:
		stride_report = lengthen_stride(args, rig, n, fps, contacts, travel, hips, arm_rot, ankle, pole)
		report.update(stride_report)

	# Flat feet: planted feet lie flat from landing to mid-contact, then roll onto the ball of the foot (after the loop is
	# closed, so closing it can't tilt or sink them again)
	if args.flat_feet:
		pivot = STRIDE_PIVOT_DEG if (args.mode == 'loop' and args.stride > 0) else 0.0
		for sd in 'LR':
			foot_rot[sd], ankle[sd] = plant_feet(rig, sd, foot_rot[sd], ankle[sd], contacts[sd], n, args.mode in ('loop', 'idle'), pivot)
	# No toe or heel below the ground, then the hips sink wherever a planted foot is out of the leg's reach
	report['sole_lift'] = round(max(keep_soles_up(rig, sd, foot_rot[sd], ankle[sd]) for sd in 'LR'), 3)
	report['hips_drop'] = round(keep_reachable(rig, n, contacts, hips, arm_rot, ankle, args.mode in ('loop', 'idle')), 3)

	# Resample to 24 fps (and retime one-shots)
	src_seconds = length / fps
	out_seconds = args.duration if (args.mode in ('oneshot', 'loop') and args.duration) else src_seconds
	if args.mode == 'loop' and 'stride_speed' in report:
		report['stride_speed'] = round(report['stride_speed'] * src_seconds / out_seconds, 4)	# a faster cycle travels faster
	frames = max(2, int(round(out_seconds * OUT_FPS)))
	report['frames'] = frames
	report['seconds'] = round(frames / OUT_FPS, 3)
	times = [i * length / frames for i in range(frames + 1)]
	R = {k: np.array([sample(v, t, True) for t in times]) for k, v in arm_rot.items()}
	F = {k: np.array([sample(v, t, True) for t in times]) for k, v in foot_rot.items()}
	H = np.array([sample(hips, t) for t in times])
	A = {k: np.array([sample(v, t) for t in times]) for k, v in ankle.items()}
	P = {k: np.array([sample(v, t) for t in times]) for k, v in pole.items()}

	# Report: how far planted feet slide (after travel removal a loop's planted foot slides at the stride speed by design)
	report['contacts'] = {sd: [[int(x), int(y)] for x, y in contacts[sd]] for sd in 'LR'}
	cyc = args.mode in ('loop', 'idle')
	planted = {sd: [any(x <= tm <= y - 1 or (cyc and x <= tm + length <= y - 1) for x, y in contacts[sd]) for tm in times] for sd in 'LR'}
	return dict(R=R, F=F, H=H, A=A, P=P, frames=frames, planted=planted), report


# ---------------------------------------------------------------- write the action

def old_constants(action, slot_id):
	"""data_path, index -> first-frame value of every channel of the old action"""
	vals = {}
	f0 = action.frame_range[0]
	for layer in action.layers:
		for strip in layer.strips:
			for cb in strip.channelbags:
				if cb.slot.identifier != slot_id:
					continue
				for fc in cb.fcurves:
					vals[(fc.data_path, fc.array_index)] = (fc.evaluate(f0), fc.group.name if fc.group else '')
	return vals


def foot_target_quats(arm, rig, sd, foot_rots):
	"""IK_KneeTarget basis rotations that give Foot these armature rotations. Foot copies IK_KneeTarget's basis rotation
	(Local/Local, through Euler angles, some of them inverted) and doesn't inherit the shin's rotation, so its armature
	rotation is Foot_rest @ copy(target basis). copy() negates the inverted Euler angles, so it is its own inverse:
	target basis = copy(Foot_rest^-1 @ wanted foot rotation)."""
	pbone = arm.pose.bones['Foot.' + sd]
	if pbone.bone.use_inherit_rotation:
		raise SystemExit('Foot.%s inherits its rotation; the foot mapping in retarget_mocap.py assumes it does not' % sd)
	cons = [c for c in pbone.constraints if c.type == 'COPY_ROTATION' and c.subtarget == 'IK_KneeTarget.' + sd]
	if len(cons) != 1 or cons[0].target_space != 'LOCAL' or cons[0].owner_space != 'LOCAL' or cons[0].mix_mode != 'REPLACE':
		raise SystemExit('Foot.%s no longer has the Local/Local Copy Rotation of IK_KneeTarget.%s that the retarget expects' % (sd, sd))
	c = cons[0]
	order = c.euler_order if c.euler_order != 'AUTO' else (pbone.rotation_mode if len(pbone.rotation_mode) == 3 else 'XYZ')
	inv = (c.invert_x, c.invert_y, c.invert_z)
	rest_inv = rig.rest_rot['Foot.' + sd].inverted()
	vals = []
	for f in foot_rots:
		e = (rest_inv @ Q(f)).to_euler(order)
		q = Euler([-e[i] if inv[i] else e[i] for i in range(3)], order).to_quaternion()
		if vals and q.dot(vals[-1]) < 0:
			q.negate()
		vals.append(q)
	return vals


def ik_target_loc(rig, sd, hips_pos, hips_arm_rot, a):
	"""IK_KneeTarget basis location that puts the ankle at a, kept within the leg's reach of the posed hip socket"""
	sock = rig.socket(sd, hips_pos, hips_arm_rot)
	a = V(a)
	d = a - sock
	reach = rig.leg_length[sd] * LEG_REACH
	if d.length > reach:
		a = sock + d.normalized() * reach
	return tuple(rig.rest_rot['IK_KneeTarget.' + sd].inverted() @ (a - rig.head['IK_KneeTarget.' + sd]))


def channel_values(rig, ch):
	"""Per-frame pose-basis values: (data_path, index) -> list over frames"""
	frames = ch['frames'] + 1
	out = {}

	def put(bone, prop, values):
		for i in range(len(values[0])):
			out[('pose.bones["%s"].%s' % (bone, prop), i)] = [v[i] for v in values]

	arm_q = {b: [Q(x) for x in ch['R'][b]] for b in FK_MAP}
	basis = {b: [] for b in FK_MAP}
	for t in range(frames):
		for b in FK_ORDER:
			p = rig.parent[b]
			pq = arm_q[p][t] if p in arm_q else None
			if p is not None and pq is None:
				raise RuntimeError('parent of %s is not driven' % b)
			basis[b].append(rig.basis_rot(b, arm_q[b][t], pq))
	for b in FK_ORDER:
		qs = basis[b]
		for t in range(1, len(qs)):
			if qs[t].dot(qs[t - 1]) < 0:
				qs[t].negate()
		if b == 'LowerTorso':
			eul, prev = [], None
			for q in qs:
				e = q.to_euler('XYZ', prev) if prev is not None else q.to_euler('XYZ')
				eul.append(tuple(e))
				prev = e
			put(b, 'rotation_euler', eul)
		else:
			put(b, 'rotation_quaternion', [tuple(q) for q in qs])

	# Hips location (root bone): basis translation = rest^-1 @ desired
	hips_loc = []
	for t in range(frames):
		M = Matrix.Translation(V(ch['H'][t])) @ arm_q['Hips'][t].to_matrix().to_4x4()
		hips_loc.append(tuple((rig.rest['Hips'].inverted() @ M).translation))
	put('Hips', 'location', hips_loc)

	# Leg IK targets and poles (root bones): kept within the leg's reach of the posed hip socket
	for sd in 'LR':
		tgt, pol = [], []
		for t in range(frames):
			tgt.append(ik_target_loc(rig, sd, ch['H'][t], arm_q['Hips'][t], ch['A'][sd][t]))
			pol.append(tuple(rig.rest_rot['IK_KneePole.' + sd].inverted() @ (V(ch['P'][sd][t]) - rig.head['IK_KneePole.' + sd])))
		put('IK_KneeTarget.' + sd, 'location', tgt)
		put('IK_KneePole.' + sd, 'location', pol)

	# Item.L/R follow the wrist: Item = Hand @ Hand_rest^-1 @ Item_rest, then expressed in LowerArm's posed frame
	def fk(bone, t, cache):
		if bone in cache:
			return cache[bone]
		p = rig.parent[bone]
		B = basis[bone][t].to_matrix().to_4x4()
		if bone == 'Hips':
			B = Matrix.Translation(V(hips_loc[t])) @ B
		M = rig.rest[bone] @ B if p is None else fk(p, t, cache) @ rig.local_rest(bone) @ B
		cache[bone] = M
		return M
	for sd in 'LR':
		locs, rots = [], []
		for t in range(frames):
			cache = {}
			hand = fk('Hand.' + sd, t, cache)
			want = hand @ rig.rest['Hand.' + sd].inverted() @ rig.rest['Item.' + sd]
			base = fk('LowerArm.' + sd, t, cache) @ rig.local_rest('Item.' + sd)
			B = base.inverted() @ want
			locs.append(tuple(B.translation))
			rots.append(tuple(B.to_quaternion()))
		put('Item.' + sd, 'location', locs)
		put('Item.' + sd, 'rotation_quaternion', rots)
	return out


def raise_sunk_feet(arm, rig, act, slot_id, f0, frames):
	"""Last pass on the finished action: on any frame where a foot mesh dips below its rest height (where blended
	channels meet), the IK target is raised by that much. The targets are keyed on every frame. Returns the largest raise."""
	bags = [cb for layer in act.layers for strip in layer.strips for cb in strip.channelbags if cb.slot.identifier == slot_id]
	scene = bpy.context.scene
	worst = 0.0
	for t in range(frames):
		scene.frame_set(f0 + t)
		for sd in 'LR':
			pb = arm.pose.bones['Foot.' + sd]
			R = np.array(pb.matrix.to_quaternion().to_matrix())
			low = pb.head.z + float((rig.sole[sd] @ R.T)[:, 2].min()) - rig.sole_floor[sd]
			if low >= -1e-4:
				continue
			up = rig.rest_rot['IK_KneeTarget.' + sd].inverted() @ Vector((0, 0, -low))
			for cb in bags:
				for fc in cb.fcurves:
					if fc.data_path == 'pose.bones["IK_KneeTarget.%s"].location' % sd and len(fc.keyframe_points) == frames:
						fc.keyframe_points[t].co.y += up[fc.array_index]
						fc.update()
			worst = max(worst, -low)
	return round(worst, 4)


def ground_check(arm, rig, f0, frames, planted):
	"""Evaluates the action on the armature: the deepest any foot mesh goes below its rest height (sinking), and the
	highest a planted foot's lowest point is above it (floating), in rig units"""
	scene = bpy.context.scene
	sink, float_ = 0.0, 0.0
	for t in range(frames):
		scene.frame_set(f0 + t)
		for sd in 'LR':
			pb = arm.pose.bones['Foot.' + sd]
			R = np.array(pb.matrix.to_quaternion().to_matrix())
			low = pb.head.z + float((rig.sole[sd] @ R.T)[:, 2].min()) - rig.sole_floor[sd]
			sink = max(sink, -low)
			if planted[sd][t]:
				float_ = max(float_, low)
	return round(sink, 4), round(float_, 4)


def smoother(x):
	x = min(1.0, max(0.0, x))
	return x * x * x * (x * (6 * x - 15) + 10)


def unsnap_edge(series, frames, which):
	"""--existing: a clip whose first (which='start') or last ('end') frame was set to a pose by itself, so the clip snaps
	to it in one frame, has that frame replaced by the frame next to it, channel by channel (all of a property's
	components together). The blend to the pose then spreads the change over its frames. Returns the bones changed."""
	if frames < 4:
		return []
	e, e1, e2 = (0, 1, 2) if which == 'start' else (frames - 1, frames - 2, frames - 3)
	paths = {}
	for path, i in series:
		paths.setdefault(path, []).append(i)
	bones = set()
	for path, idxs in paths.items():
		snap = False
		for i in idxs:
			v = series[(path, i)]
			jump, before = abs(v[e] - v[e1]), abs(v[e1] - v[e2])
			if jump > SNAP[1] and jump > SNAP[0] * before:
				snap = True
		if snap:
			for i in idxs:
				series[(path, i)][e] = series[(path, i)][e1]
			bones.add(path.split('"')[1] if '"' in path else path)
	return sorted(bones)


def blend_pose(arm, rig, slot_id, series, groups, frames, which, name, n, blended, n_for=None):
	"""Makes the clip start (which='start') or end ('end') exactly on the first frame of action `name`. Each channel's
	difference to that pose, taken at the clip's first or last frame, is added back with a weight of 1 there that fades
	to 0 over n frames, so the captured motion keeps going underneath. A foot that has to move more than BLEND_STEP lifts
	in an arc (a step) instead of sliding; when both feet step, the farther one goes first. Changes series in place
	(and records the weights in blended); returns what it did, for the report. n_for: optional function bone name -> its
	own blend length (or None for n), such as a weapon arm that must not move before an attachment event."""
	act = bpy.data.actions.get(name)
	if act is None:
		raise SystemExit('No action named "%s" for --%s-pose' % (name, which))
	ref = old_constants(act, slot_id)
	# A bone channel the clip keys and the pose's action doesn't (fingertips curled by hand, say) is at rest in that
	# pose, so the clip ends there too instead of popping to it
	for key in series:
		path, i = key
		bone_path, _, prop = path.rpartition('.')
		if key not in ref and bone_path.startswith('pose.bones[') and bone_path.endswith(']') and prop in REST_VALUE:
			ref[key] = (REST_VALUE[prop][i], '')
	edge = 0 if which == 'start' else frames - 1
	for key, (val, group) in ref.items():
		if key not in series and key[0].startswith('pose.bones['):
			series[key] = [val] * frames
			groups[key] = group

	def u_of(t, bone=''):		# 0 at the clip's first/last frame, 1 at the inner edge of the blend
		nb = (n_for(bone) if n_for else None) or n
		return (t if which == 'start' else frames - 1 - t) / max(1, nb)

	# Feet: how far each IK target has to move, and the part of the blend (along u) in which it steps
	move = {}
	for sd in 'LR':
		path = 'pose.bones["IK_KneeTarget.%s"].location' % sd
		if all((path, i) in ref for i in range(3)):
			d = Vector([ref[(path, i)][0] - series[(path, i)][edge] for i in range(3)])
			d = rig.rest_rot['IK_KneeTarget.' + sd] @ d
			move[sd] = math.hypot(d.x, d.y)
	stepping = sorted((sd for sd in move if move[sd] > BLEND_STEP), key=lambda sd: -move[sd])
	early, late = ((1 - STEP_SHARE, 1.0), (0.0, STEP_SHARE)) if which == 'end' else ((0.0, STEP_SHARE), (1 - STEP_SHARE, 1.0))
	window = {sd: (0.0, 1.0) for sd in 'LR'}
	if len(stepping) == 2:
		window[stepping[0]], window[stepping[1]] = early, late

	def weight(t, bone):
		u = u_of(t, bone)
		if u >= 1.0:
			return 0.0
		side = bone[-1] if bone.startswith(('IK_KneeTarget.', 'IK_KneePole.')) else None
		if side is None:
			return 1.0 - smoother(u)
		lo, hi = window[side]
		return 1.0 - smoother((u - lo) / (hi - lo))

	paths = {}
	for path, idx in series:
		paths.setdefault(path, []).append(idx)
	for path, idxs in paths.items():
		if not all((path, i) in ref for i in idxs):
			continue
		bone = path.split('"')[1] if '"' in path else ''
		ws = [weight(t, bone) for t in range(frames)]
		if path.endswith('rotation_quaternion') and len(idxs) == 4:
			q_edge = Quaternion([series[(path, i)][edge] for i in range(4)])
			delta = Quaternion([ref[(path, i)][0] for i in range(4)]) @ q_edge.inverted()
			if delta.w < 0:
				delta.negate()
			for t in range(frames):
				if ws[t] > 0:
					q = Quaternion().slerp(delta, ws[t]) @ Quaternion([series[(path, i)][t] for i in range(4)])
					q.normalize()
					for i in range(4):
						series[(path, i)][t] = q[i]
		else:
			for i in idxs:
				diff = ref[(path, i)][0] - series[(path, i)][edge]
				if path.endswith('rotation_euler'):
					diff = (diff + math.pi) % (2 * math.pi) - math.pi
				for t in range(frames):
					series[(path, i)][t] += ws[t] * diff
		for t in range(frames):
			key = bone[-1] if bone.startswith(('IK_KneeTarget.', 'IK_KneePole.')) else 'all'
			blended[key][t] = max(blended[key][t], ws[t])
	# Steps: the foot lifts while it moves, highest halfway
	for sd in stepping:
		path = 'pose.bones["IK_KneeTarget.%s"].location' % sd
		h = min(STEP_LIFT[1], STEP_LIFT[0] * move[sd])
		up = rig.rest_rot['IK_KneeTarget.' + sd].inverted() @ Vector((0, 0, 1))
		for t in range(frames):
			w = weight(t, 'IK_KneeTarget.' + sd)
			if 0 < w < 1:
				for i in range(3):
					series[(path, i)][t] += up[i] * h * 4 * w * (1 - w)
	return {'action': name, 'frames': n, 'feet_move': {sd: round(v, 3) for sd, v in move.items()}, 'steps': stepping}


def build_action(arm, rig, args, ch, report):
	slot_id = 'OB' + arm.name
	old = bpy.data.actions.get(args.action)		# None: a new action (a monster's first clips, for example)
	grip = bpy.data.actions.get(args.grip_from) if args.grip_from else old
	if args.grip_from and grip is None:
		raise SystemExit('No action named "%s" for --grip-from' % args.grip_from)
	if grip is None:
		print('NOTE: "%s" is a new action and no --grip-from was given: the fingers stay in their rest pose' % args.action)
	report['new_action'] = old is None
	report['grip_from'] = grip.name if grip else None
	constants = old_constants(old, slot_id) if old else {}
	grip_vals = old_constants(grip, slot_id) if grip else {}
	grip_bones = ('Fingers', 'FingerTips', 'Thumb', 'Index', 'IndexTip')
	for key, (val, group) in grip_vals.items():
		if any(('pose.bones["%s.' % g) in key[0] for g in grip_bones):
			constants[key] = (val, group)

	values = channel_values(rig, ch)
	frames = ch['frames'] + 1

	for sd in 'LR':
		for i, v in enumerate(zip(*foot_target_quats(arm, rig, sd, ch['F'][sd]))):
			values[('pose.bones["IK_KneeTarget.%s"].rotation_quaternion' % sd, i)] = list(v)

	series = {}
	for key in set(constants) | set(values):
		series[key] = list(values[key]) if key in values else [constants[key][0]] * frames
	groups = {key: (constants[key][1] if key in constants else '') for key in series}

	# Start and end poses (one-shots): the difference to the pose fades in or out on top of the captured motion
	blended = {'all': [0.0] * frames, 'L': [0.0] * frames, 'R': [0.0] * frames}
	n_blend = {'start': int(round(args.start_blend * OUT_FPS)) if args.start_pose else 0,
		'end': int(round(args.end_blend * OUT_FPS)) if args.end_pose else 0}
	room = frames - 1
	if n_blend['start'] + n_blend['end'] > room:		# a short clip: the two blends share it
		k = room / (n_blend['start'] + n_blend['end'])
		n_blend = {w: int(v * k) for w, v in n_blend.items()}
	for which, name in (('start', args.start_pose), ('end', args.end_pose)):
		if name:
			report[which + '_pose'] = blend_pose(arm, rig, slot_id, series, groups, frames, which, name, max(1, n_blend[which]), blended)

	new = bpy.data.actions.new(args.action + '.mocap')
	ad = arm.animation_data or arm.animation_data_create()
	ad.action = new
	for path, idx in sorted(series):
		group = groups[(path, idx)] or (path.split('"')[1] if '"' in path else '')
		fc = new.fcurve_ensure_for_datablock(arm, path, index=idx, group_name=group)
		fc.keyframe_points.add(frames)
		co = []
		for t, v in enumerate(series[(path, idx)]):
			co += [float(t), float(v)]
		fc.keyframe_points.foreach_set('co', co)
		for kp in fc.keyframe_points:
			kp.interpolation = 'LINEAR'
		fc.update()
	new.use_frame_range = True
	new.frame_start, new.frame_end = 0, ch['frames']
	new.use_cyclic = args.mode in ('loop', 'idle')
	ad.action_slot = new.slots[slot_id]
	scene = bpy.context.scene

	# Report: frame-to-frame rotation jumps of the keys, and of the evaluated legs (flips)
	def step(a, b):
		return math.degrees(2 * math.acos(min(1.0, abs(a.dot(b)))))
	steps = {}		# bone -> its frame-to-frame turns
	for b in FK_ORDER + ['IK_KneeTarget.L', 'IK_KneeTarget.R']:
		path = 'pose.bones["%s"].rotation_quaternion' % b
		if (path, 0) not in series:
			path = 'pose.bones["%s"].rotation_euler' % b
			qs = [Euler([series[(path, i)][t] for i in range(3)], 'XYZ').to_quaternion() for t in range(frames)]
		else:
			qs = [Quaternion([series[(path, i)][t] for i in range(4)]) for t in range(frames)]
		steps[b] = [step(qs[t], qs[t - 1]) for t in range(1, frames)]

	# Evaluate every frame: the IK reaches the ankle, the foot points where the capture does, the legs don't flip
	miss, foot_miss = 0.0, 0.0
	legs = ['UpperLeg.L', 'LowerLeg.L', 'Foot.L', 'UpperLeg.R', 'LowerLeg.R', 'Foot.R']
	prev = None
	for b in legs:
		steps[b] = []
	for t in range(frames):
		scene.frame_set(t)
		cur = {b: arm.pose.bones[b].matrix.to_quaternion() for b in legs}
		for sd in 'LR':
			got = arm.pose.bones['Foot.' + sd].head
			want = arm.pose.bones['IK_KneeTarget.' + sd].head
			miss = max(miss, (got - want).length)
			if blended[sd][t] == 0.0:		# a pose blend moves the foot away from the capture on purpose
				foot_miss = max(foot_miss, step(cur['Foot.' + sd], Q(ch['F'][sd][t])))
		if prev is not None:
			for b in legs:
				steps[b].append(step(cur[b], prev[b]))
		prev = cur
	report['max_step_deg'] = {b: round(max(v, default=0.0), 1) for b, v in steps.items()}

	# A flip is a turn over FLIP_DEG that is also a spike, FLIP_SPIKE times its neighbours: a fast swing (a run's thighs)
	# turns as much on the frames around it
	def spikes(v):
		for t, x in enumerate(v):
			near = [v[k] for k in (t - 1, t + 1) if 0 <= k < len(v)]
			if x > FLIP_DEG and x > FLIP_SPIKE * max(near, default=0.0):
				return True
		return False
	report['flips'] = sorted(b for b, v in steps.items() if spikes(v))
	report['ik_miss'] = round(miss, 4)
	report['sunk_raised'] = raise_sunk_feet(arm, rig, new, slot_id, 0, frames)
	still = {sd: [ch['planted'][sd][t] and blended[sd][t] == 0.0 for t in range(frames)] for sd in 'LR'}	# steps into a pose lift on purpose
	report['feet_below_ground'], report['planted_feet_above_ground'] = ground_check(arm, rig, 0, frames, still)
	report['foot_miss_deg'] = round(foot_miss, 2)
	if foot_miss > FOOT_MISS_DEG:
		raise SystemExit('The feet came out %.1f degrees off the capture (more than %.1f); nothing was saved. '
			'The rig\'s foot constraint may have changed.' % (foot_miss, FOOT_MISS_DEG))

	# Replace the old action, keeping its name and its fake user (a new action gets a fake user)
	fake = old.use_fake_user if old else True
	if old:
		bpy.data.actions.remove(old)
	new.name = args.action
	new.use_fake_user = fake or True
	new['mocap_take'] = report['take']
	if 'stride_speed' in report:
		new['stride_speed'] = report['stride_speed']
	ad.action = None
	return new


def fix_existing(arm, rig, args):
	"""--existing: plants the feet and blends the start/end poses of an action already in the file, as for a new
	one-shot, keeping the rest of its motion. The motion is read by evaluating the action on every frame of its range;
	channels whose values change are rewritten with a key on every frame, the others keep their keys."""
	slot_id = 'OB' + arm.name
	act = bpy.data.actions.get(args.action)
	if act is None:
		raise SystemExit('No action named "%s" in the file' % args.action)
	slot = act.slots.get(slot_id)
	if slot is None:
		raise SystemExit('"%s" has no slot for %s' % (args.action, arm.name))
	ad = arm.animation_data or arm.animation_data_create()
	shown = (ad.action, ad.action_slot.identifier if ad.action_slot else None)	# put back when done
	ad.action = act
	ad.action_slot = slot
	f0, f1 = int(round(act.frame_range[0])), int(round(act.frame_range[1]))
	frames = f1 - f0 + 1
	bags = [cb for layer in act.layers for strip in layer.strips for cb in strip.channelbags if cb.slot.identifier == slot_id]
	fcs = {(fc.data_path, fc.array_index): fc for cb in bags for fc in cb.fcurves}
	series = {k: [fc.evaluate(f0 + t) for t in range(frames)] for k, fc in fcs.items()}
	before = {k: list(v) for k, v in series.items()}
	groups = {k: (fc.group.name if fc.group else '') for k, fc in fcs.items()}
	report = {'action': args.action, 'existing': True, 'frames': frames - 1}

	# The motion as it plays: ankles where the IK targets are, the feet's and hips' armature transforms
	scene = bpy.context.scene
	ankle = {sd: np.zeros((frames, 3)) for sd in 'LR'}
	foot_rot = {sd: [] for sd in 'LR'}
	hips, hips_rot = np.zeros((frames, 3)), []
	for t in range(frames):
		scene.frame_set(f0 + t)
		pb = arm.pose.bones
		for sd in 'LR':
			ankle[sd][t] = tuple(pb['IK_KneeTarget.' + sd].head)
			foot_rot[sd].append(tuple(pb['Foot.' + sd].matrix.to_quaternion()))
		hips[t] = tuple(pb['Hips'].matrix.translation)
		hips_rot.append(tuple(pb['Hips'].matrix.to_quaternion()))
	foot_rot = {sd: quat_continuity(np.array(v)) for sd, v in foot_rot.items()}
	arm_rot = {'Hips': quat_continuity(np.array(hips_rot))}
	report['feet_below_ground_before'], _ = ground_check(arm, rig, f0, frames, {sd: [False] * frames for sd in 'LR'})

	# Feet: the same planting as a new one-shot
	contacts = {}
	for sd in 'LR':
		c = detect_contacts(ankle[sd], rig.ankle_rest[sd].z, OUT_FPS, sole_height(rig, sd, foot_rot[sd], ankle[sd]))
		ankle[sd], spans = pin_feet(ankle[sd], c, rig.ankle_rest[sd].z, args.flat_feet)
		contacts[sd] = spans
		if args.flat_feet:
			foot_rot[sd], ankle[sd] = plant_feet(rig, sd, foot_rot[sd], ankle[sd], spans, frames, False, 0.0)
	report['contacts'] = {sd: [[int(x), int(y)] for x, y in contacts[sd]] for sd in 'LR'}
	report['sole_lift'] = round(max(keep_soles_up(rig, sd, foot_rot[sd], ankle[sd]) for sd in 'LR'), 3)
	report['hips_drop'] = round(keep_reachable(rig, frames, contacts, hips, arm_rot, ankle, False), 3)
	planted = {sd: [any(x <= t <= y - 1 for x, y in contacts[sd]) for t in range(frames)] for sd in 'LR'}

	# Back to channels: IK targets (place and angle) and the Hips location; the Hips rotation stays
	hips_loc = []
	for t in range(frames):
		M = Matrix.Translation(V(hips[t])) @ Q(arm_rot['Hips'][t]).to_matrix().to_4x4()
		hips_loc.append(tuple((rig.rest['Hips'].inverted() @ M).translation))
	for i in range(3):
		series[('pose.bones["Hips"].location', i)] = [v[i] for v in hips_loc]
	for sd in 'LR':
		locs = [ik_target_loc(rig, sd, hips[t], Q(arm_rot['Hips'][t]), ankle[sd][t]) for t in range(frames)]
		quats = foot_target_quats(arm, rig, sd, foot_rot[sd])
		for i in range(3):
			series[('pose.bones["IK_KneeTarget.%s"].location' % sd, i)] = [v[i] for v in locs]
		for i in range(4):
			series[('pose.bones["IK_KneeTarget.%s"].rotation_quaternion' % sd, i)] = [q[i] for q in quats]
	for key in series:
		groups.setdefault(key, key[0].split('"')[1] if '"' in key[0] else '')

	blended = {'all': [0.0] * frames, 'L': [0.0] * frames, 'R': [0.0] * frames}
	n_blend = {'start': int(round(args.start_blend * OUT_FPS)) if args.start_pose else 0,
		'end': int(round(args.end_blend * OUT_FPS)) if args.end_pose else 0}
	if n_blend['start'] + n_blend['end'] > frames - 1:
		k = (frames - 1) / (n_blend['start'] + n_blend['end'])
		n_blend = {w: int(v * k) for w, v in n_blend.items()}
	for which, name in (('start', args.start_pose), ('end', args.end_pose)):
		if name:
			snapped = unsnap_edge(series, frames, which)
			report[which + '_pose'] = blend_pose(arm, rig, slot_id, series, groups, frames, which, name, max(1, n_blend[which]), blended)
			report[which + '_pose']['unsnapped'] = snapped

	# Write the channels that changed: a key on every frame
	changed = 0
	for key, vals in series.items():
		if key in before and max(abs(a - b) for a, b in zip(vals, before[key])) < 1e-6:
			continue
		changed += 1
		fc = fcs.get(key)
		if fc is None:
			fc = act.fcurve_ensure_for_datablock(arm, key[0], index=key[1], group_name=groups[key])
		fc.keyframe_points.clear()
		fc.keyframe_points.add(frames)
		fc.keyframe_points.foreach_set('co', [x for t in range(frames) for x in (float(f0 + t), float(vals[t]))])
		for kp in fc.keyframe_points:
			kp.interpolation = 'LINEAR'
		fc.update()
	report['channels_rewritten'] = changed
	report['channels_kept'] = len(series) - changed
	report['sunk_raised'] = raise_sunk_feet(arm, rig, act, slot_id, f0, frames)
	still = {sd: [planted[sd][t] and blended[sd][t] == 0.0 for t in range(frames)] for sd in 'LR'}	# steps into a pose lift on purpose
	report['feet_below_ground'], report['planted_feet_above_ground'] = ground_check(arm, rig, f0, frames, still)
	ad.action = shown[0]
	if shown[0] is not None and shown[1] in shown[0].slots:
		ad.action_slot = shown[0].slots[shown[1]]
	return report


def main():
	args = parse_args()
	# The file's own armature: in a monster's file (Goblin.blend) that is the library override, and the linked original
	# from Characters.blend, which has the same name, is only its reference
	arm = next((o for o in bpy.data.objects if o.name == ARMATURE and o.library is None), None)
	if arm is None:
		raise SystemExit('The opened file has no %s of its own' % ARMATURE)
	# The poses are read by playing the frames, so the armature must be in Pose Position while this runs (the file may
	# be saved in Rest Position); the setting is put back before saving.
	pose_position = arm.data.pose_position
	arm.data.pose_position = 'POSE'
	rig = Rig(arm)
	if args.existing:
		report = fix_existing(arm, rig, args)
	else:
		ch, report = retarget(args, arm, rig)
		build_action(arm, rig, args, ch, report)
		report['action'] = args.action
	print('RETARGET ' + json.dumps(report))
	if 'steps_per_foot' in report and 0 < report['steps_per_foot'] < MIN_STEPS:
		print('WARNING: the take has only %d steps per foot, and the first and last are the start and stop: the loop comes from '
			'the steps in between and may still carry some of them. Record 4 or more steps for a steadier loop.' % report['steps_per_foot'])
	if report.get('flips'):
		print('WARNING: these bones jump more than %d degrees in one frame, much more than around it (check them in Blender): %s' % (FLIP_DEG, ', '.join(report['flips'])))
	if args.report:
		with open(args.report, 'w') as f:
			json.dump(report, f, indent=1)
	arm.data.pose_position = pose_position
	if args.in_place:
		bpy.ops.wm.save_mainfile()
	else:
		bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(args.out), copy=True)


if __name__ == '__main__':
	main()
