"""
Balances the ambient loops in Assets/StreamingAssets/Audio/ambience_clip and ambience_3d, so all have the same loudness

Every clip gets a single gain (no compression), so it keeps its character. The volumes of Resources/Audio/AMBIENT_SOUNDS.json then mean the same
for every sound. Loudness is the integrated LUFS of the whole clip (EBU R128), measured by ffmpeg.

Clips already at the target (within --tolerance) are skipped, so it's safe to run again after adding or replacing clips.
Changed clips are first copied to DevScripts/Audio/backups/<date>/. To undo, copy them back.
A clip is only replaced if its new version has the right loudness and duration.

Needs ffmpeg in the PATH.

Usage: python DevScripts/Audio/balance_ambience.py [--dry-run] [--target -24] [--tolerance 0.5] [--quality 6]
    --dry-run    Only shows the loudness of each clip and the gain it would get
    --target     Loudness every clip gets, in LUFS
    --tolerance  Biggest difference from the target, in dB, that is left as it is
    --quality    Vorbis quality of the new files, from 0 to 10 (6 is the default of flac_to_ogg.py)
"""
import argparse
import glob
import os
import re
import shutil
import subprocess
import sys
import tempfile
import time

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
AUDIO = os.path.join(ROOT, "Assets", "StreamingAssets", "Audio")
FOLDERS = ["ambience_clip", "ambience_3d"]
BACKUPS = os.path.join(ROOT, "DevScripts", "Audio", "backups")

# Highest peak a clip may reach, in dBFS
PEAK_LIMIT = -1.0
# Biggest differences between a new clip and what was asked, in dB and seconds
RESULT_TOLERANCE = 0.5
DURATION_TOLERANCE = 0.05


def run(command):
    result = subprocess.run(command, capture_output=True)
    if result.returncode != 0:
        raise RuntimeError(f"ffmpeg failed: {result.stderr.decode(errors='replace').strip()}")
    return result


# Returns the loudness (LUFS), the peak (dBFS) and the duration (seconds) of a clip
def measure(path):
    text = run(["ffmpeg", "-hide_banner", "-nostats", "-i", path, "-af", "ebur128=peak=sample", "-f", "null", "-"]).stderr.decode(errors="replace")
    summary = text[text.rindex("Summary:"):]
    loudness = float(re.search(r"I:\s+(-?[\d.]+|-inf) LUFS", summary).group(1))
    peak = float(re.search(r"Peak:\s+(-?[\d.]+|-inf) dBFS", summary).group(1))
    hours, minutes, seconds = re.search(r"Duration: (\d+):(\d+):([\d.]+)", text).groups()
    return loudness, peak, int(hours) * 3600 + int(minutes) * 60 + float(seconds)


def main():
    parser = argparse.ArgumentParser(description="Balances the ambient loops to the same loudness")
    parser.add_argument("--dry-run", action="store_true")
    parser.add_argument("--target", type=float, default=-24)
    parser.add_argument("--tolerance", type=float, default=0.5)
    parser.add_argument("--quality", type=float, default=6)
    args = parser.parse_args()

    if shutil.which("ffmpeg") is None:
        print("ERROR: ffmpeg isn't in the PATH")
        return 1

    backup = os.path.join(BACKUPS, time.strftime("%Y-%m-%d_%H-%M-%S"))
    changed = 0
    errors = 0
    print(f"Target: {args.target:.1f} LUFS\n")

    with tempfile.TemporaryDirectory() as temp:
        for clip in sorted(c for folder in FOLDERS for c in glob.glob(os.path.join(AUDIO, folder, "*.ogg"))):
            name = os.path.relpath(clip, AUDIO)
            loudness, peak, duration = measure(clip)
            gain = args.target - loudness
            info = f"{name:<42} {loudness:7.1f} LUFS"

            if abs(gain) <= args.tolerance:
                print(f"{info}  already balanced")
                continue
            if peak + gain > PEAK_LIMIT:
                print(f"{info}  ERROR: needs {gain:+.1f} dB, which would distort it (peak at {peak + gain:.1f} dB)")
                errors += 1
                continue

            print(f"{info}  {gain:+.1f} dB")
            if args.dry_run:
                changed += 1
                continue

            output = os.path.join(temp, "balanced.ogg")
            run(["ffmpeg", "-v", "error", "-y", "-i", clip, "-map_metadata", "0", "-map", "0:a", "-af", f"volume={gain:.3f}dB",
                 "-c:a", "libvorbis", "-q:a", str(args.quality), output])
            new_loudness, _, new_duration = measure(output)

            if abs(new_loudness - args.target) > RESULT_TOLERANCE or abs(new_duration - duration) > DURATION_TOLERANCE:
                print(f"    ERROR: the new clip has {new_loudness:.1f} LUFS and {new_duration:.2f} s (was {duration:.2f} s). It was kept as it was")
                errors += 1
                continue

            saved = os.path.join(backup, name)
            os.makedirs(os.path.dirname(saved), exist_ok=True)
            shutil.copy2(clip, saved)
            shutil.copyfile(output, clip)
            changed += 1

    print(f"\n{changed} clip(s) {'would be ' if args.dry_run else ''}changed, {errors} error(s)")
    if changed > 0 and not args.dry_run:
        print(f"The previous versions are in {os.path.relpath(backup, ROOT)}")
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main())
