"""
One command from a video to an action: runs GEM-X, gemx_export.py and retarget_mocap.py in turn.

	python process_take.py walk.mp4 --action "Walk Forward" --mode loop --cycle-length 1.1 --blend C:\\temp\\test.blend
	python process_take.py swing.mp4 --action "Attack 1 - Sword" --mode oneshot --start 2.1 --end 3.4 --duration 1.2 --blend ...
	python process_take.py goblin_walk.mp4 --input Assets\\BlenderFiles\\Goblin.blend --blend C:\\temp\\goblin_test.blend --action "Goblin Walk" --mode loop

Every option after the video that retarget_mocap.py knows is passed to it (see that file).
Before GEM-X runs, the video is checked (resolution, missing frames, frame rate) and a warning is printed if it looks like
a compressed copy instead of the phone's original file.

Options of this script:
	--input FILE                      the .blend the action is made in (default: Assets/BlenderFiles/Characters.blend). A
	                                  monster's file such as Goblin.blend works too: its rig is the player's, and an action
	                                  it doesn't have yet is made new
	--blend FILE                      where the result is saved (required). When it exists already, the action is added to
	                                  it: its other actions are kept and an action of the same name is replaced (--input
	                                  only starts a new file). It is backed up first (to %TEMP%\\mocap_backups). The run
	                                  stops before GEM-X if Blender has this file open
	--video-start, --video-duration   the part of the video GEM-X processes, in seconds (at most 60 s)
	--static-camera                   the phone didn't move
	--work DIR                        where motion.pt, the .npz and the report go (default: next to the video)
	--reuse                           skip GEM-X when the motion.pt is already there (to retry the retarget only)
	--gemx, --blender                 install paths (defaults below)
"""
import argparse
import os
import shutil
import subprocess
import sys
import tempfile
import time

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


def blender_window_with(path):
	"""The title of the Blender window that has this file open, if any (Windows: read the window titles)"""
	if os.name != 'nt':
		print('(open-file check skipped on this OS: make sure %s is closed in Blender)' % os.path.basename(path))
		return None
	try:
		out = subprocess.run(['tasklist', '/v', '/fo', 'csv', '/fi', 'imagename eq blender.exe'],
			capture_output=True, timeout=30).stdout.decode('oem', errors='replace')		# the console's code page
	except Exception as e:
		sys.exit('Could not check whether Blender has %s open (%s): close it and run again' % (os.path.basename(path), e))
	name = os.path.basename(path).lower()
	for line in out.splitlines()[1:]:
		if name in line.lower():
			return line.split('","')[-1].strip('"')
	return None


def backup(path):
	"""Copies a .blend about to be overwritten to %TEMP%\\mocap_backups\\<time>, and returns the copy's path"""
	folder = os.path.join(tempfile.gettempdir(), 'mocap_backups', time.strftime('%Y%m%d-%H%M%S'))
	os.makedirs(folder, exist_ok=True)
	shutil.copy2(path, folder)
	return os.path.join(folder, os.path.basename(path))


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
	ap.add_argument('--input', default=BLEND)
	ap.add_argument('--blend', required=True)
	args, rest = ap.parse_known_args()

	# Which file is read and which is written: settled before GEM-X's minutes, so a mistake costs nothing
	for a in ('--out', '--in-place'):
		if a in rest:
			ap.error('%s is set by --blend here: give the output file as --blend (the same file as --input saves into it)' % a)
	src = os.path.abspath(args.input)
	dst = os.path.abspath(args.blend)
	if not os.path.isfile(src):
		ap.error('--input %s does not exist' % src)
	if not dst.lower().endswith('.blend'):
		ap.error('--blend must be a .blend file')
	# An output that exists already collects the actions: the new one is added to it (its other actions are kept, and an
	# action of the same name is replaced). --input only starts a new output file
	opened = dst if os.path.exists(dst) else src
	in_place = os.path.normcase(opened) == os.path.normcase(dst)
	if in_place and os.path.normcase(opened) != os.path.normcase(src):
		print('%s exists: the action is added to it, keeping its other actions (--input is only used to start a new file)' % dst)
	win = blender_window_with(dst)
	if win:
		sys.exit('Blender has %s open (%s): save and close it, then run again' % (os.path.basename(dst), win))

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

	win = blender_window_with(dst)		# again: GEM-X may have run for minutes since the first check
	if win:
		sys.exit('Blender has %s open (%s): save and close it, then run again with --reuse' % (os.path.basename(dst), win))
	if os.path.exists(dst):
		print('Backed up %s to %s' % (os.path.basename(dst), backup(dst)))
	cmd = [args.blender, '-b', opened, '--python', os.path.join(REPO, 'DevScripts', 'Animations', 'retarget_mocap.py'), '--',
		'--take', take, '--report', report] + rest + (['--in-place'] if in_place else ['--out', dst])
	run(cmd)


if __name__ == '__main__':
	main()
