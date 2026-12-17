"""
One command from a video to an action: runs GEM-X, gemx_export.py and retarget_mocap.py in turn.

	python process_take.py walk.mp4 --action "Walk Forward" --mode loop --cycle-length 1.1 --out C:\\temp\\test.blend
	python process_take.py swing.mp4 --action "Attack 1 - Sword" --mode oneshot --start 2.1 --end 3.4 --duration 1.2 --out ...

Every option after the video that retarget_mocap.py knows is passed to it (see that file).
Before GEM-X runs, the video is checked (resolution, missing frames, frame rate) and a warning is printed if it looks like
a compressed copy instead of the phone's original file.

Options of this script:
	--video-start, --video-duration   the part of the video GEM-X processes, in seconds (at most 60 s)
	--static-camera                   the phone didn't move
	--work DIR                        where motion.pt, the .npz and the report go (default: next to the video)
	--reuse                           skip GEM-X when the motion.pt is already there (to retry the retarget only)
	--gemx, --blender, --blend        install paths (defaults below)
"""
import argparse
import os
import subprocess
import sys

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
GEMX = r'C:\Users\Henrique\Tools\gem-x'
BLENDER = r'C:\Program Files\Blender Foundation\Blender 5.1\blender.exe'
BLEND = os.path.join(REPO, 'Assets', 'BlenderFiles', 'Characters.blend')
FFMPEG_DIR = r'C:\ffmpeg\ffmpeg-7.0.2-essentials_build\bin'


def run(cmd, env=None, cwd=None):
	print('>', ' '.join('"%s"' % c if ' ' in c else c for c in cmd), flush=True)
	r = subprocess.run(cmd, env=env, cwd=cwd)
	if r.returncode != 0:
		sys.exit(r.returncode)


def check_video(video, start=None, duration=None):
	"""Warns when the video looks too degraded for good capture: low resolution, missing frames or a low frame rate"""
	probe = os.path.join(FFMPEG_DIR, 'ffprobe.exe')
	if not os.path.exists(probe):
		print('(video check skipped: no ffprobe at %s)' % probe)
		return
	r = subprocess.run([probe, '-v', 'error', '-select_streams', 'v:0', '-show_entries', 'stream=width,height:frame=pts_time',
		'-of', 'csv=p=0', video], capture_output=True, text=True)
	if r.returncode != 0:
		print('(video check skipped: ffprobe could not read the video)')
		return
	size, times = None, []
	for line in r.stdout.split():
		parts = [x for x in line.split(',') if x]
		if len(parts) == 2 and size is None:
			size = (int(parts[0]), int(parts[1]))
		elif len(parts) == 1:
			try:
				times.append(float(parts[0]))
			except ValueError:
				pass
	if start is not None:
		times = [t for t in times if t >= start]
	if duration is not None and times:
		times = [t for t in times if t <= times[0] + duration]
	problems = []
	if size and min(size) < 720:
		problems.append('it is only %dx%d (aim for 1080p)' % size)
	if len(times) > 10:
		gaps = sorted(b - a for a, b in zip(times, times[1:]) if b > a)
		median = gaps[len(gaps) // 2]
		missing = sum(1 for g in gaps if g > 1.5 * median)
		fps = (len(times) - 1) / (times[-1] - times[0])
		if missing > 0.03 * len(gaps):
			problems.append('%d of %d frames come after a gap (dropped frames or a variable frame rate)' % (missing, len(gaps)))
		if fps < 25:
			problems.append('it averages %.1f frames per second (aim for a constant 30)' % fps)
	if problems:
		print('WARNING: this video looks like a compressed copy, which makes the motion shaky:')
		for p in problems:
			print('   - ' + p)
		print('   Use the phone\'s original file (copied by cable, or shared in original quality, never through a messaging app),')
		print('   recorded at 1080p with a constant 30 fps (auto / smooth frame rate off). See RECORDING.md.')
	else:
		print('Video check: OK')


def main():
	ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
	ap.add_argument('video')
	ap.add_argument('--video-start', type=float, default=None)
	ap.add_argument('--video-duration', type=float, default=None)
	ap.add_argument('--static-camera', action='store_true')
	ap.add_argument('--work', default=None)
	ap.add_argument('--reuse', action='store_true')
	ap.add_argument('--gemx', default=GEMX)
	ap.add_argument('--blender', default=BLENDER)
	ap.add_argument('--blend', default=BLEND)
	args, rest = ap.parse_known_args()

	# Check the retarget's own options now, so a typo fails before GEM-X's minutes, not after them.
	modes = ('loop', 'idle', 'oneshot')
	for i, a in enumerate(rest):
		if a == '--mode' and i + 1 < len(rest):
			rest[i + 1] = rest[i + 1].lower().replace('-', '').replace('_', '')
			if rest[i + 1] not in modes:
				ap.error('--mode must be one of: ' + ', '.join(modes))
	if '--mode' not in rest or '--action' not in rest:
		ap.error('--action and --mode are required')

	video = os.path.abspath(args.video)
	stem = os.path.splitext(os.path.basename(video))[0]
	work = os.path.abspath(args.work or os.path.dirname(video))
	os.makedirs(work, exist_ok=True)
	motion = os.path.join(work, stem + '_motion.pt')
	take = os.path.join(work, stem + '.npz')
	report = os.path.join(work, stem + '_report.json')

	env = dict(os.environ)
	env['PATH'] = os.path.join(args.gemx, '.venv', 'Scripts') + os.pathsep + FFMPEG_DIR + os.pathsep + env.get('PATH', '')
	py = os.path.join(args.gemx, '.venv', 'Scripts', 'python.exe')
	soma = os.path.join(args.gemx, 'assets', 'soma')

	if not (args.reuse and os.path.exists(motion)):
		check_video(video, args.video_start, args.video_duration)
		cmd = [os.path.join(args.gemx, '.venv', 'Scripts', 'gem-infer.exe'), 'motion-video', '--task', 'body', '--input', video,
			'--config', os.path.join('docs', 'configs', 'body_video_native77.yaml'), '--device', 'cuda',
			'--postprocess', '--soma-assets', soma, '--output', motion]
		if args.video_start is not None:
			cmd += ['--start', str(args.video_start)]
		if args.video_duration is not None:
			cmd += ['--duration', str(args.video_duration)]
		if args.static_camera:
			cmd += ['--camera-mode', 'static']
		run(cmd, env=env, cwd=args.gemx)

	run([py, os.path.join(REPO, 'DevScripts', 'Animations', 'gemx_export.py'), motion, take, '--soma-assets', soma], env=env, cwd=args.gemx)

	cmd = [args.blender, '-b', args.blend, '--python', os.path.join(REPO, 'DevScripts', 'Animations', 'retarget_mocap.py'), '--',
		'--take', take, '--report', report] + rest
	run(cmd)


if __name__ == '__main__':
	main()
