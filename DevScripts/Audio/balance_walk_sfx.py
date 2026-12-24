"""
Balances the walk sounds of every material in Assets/StreamingAssets/Audio/sfx_3d/Material-Based, so all are as loud as the grass_walk clips

Every *_walk_*.ogg gets a single gain (no compression), so it keeps its character. The grass_walk clips are the reference and never change.
The target is the average loudness of the grass_walk clips. Loudness is measured like LUFS (ITU-R BS.1770: K-weighted, so it follows the ear),
in the loudest 400 ms of the clip. Normal LUFS tools can't measure clips this short.

Clips already at the target (within --tolerance) are skipped, so it's safe to run again after adding or replacing clips.
Changed clips are first copied to DevScripts/Audio/backups/<date>/. To undo, copy them back.
A clip is only replaced if its new version has the right loudness and duration.

The game also multiplies walk sounds by the walkVolume of each profile (Resources/Audio/VOXEL_SOUND_PROFILES.json).
Balanced clips only sound equally loud in-game if every profile has the same walkVolume, so the script warns when they differ.

Needs ffmpeg in the PATH.

Usage: python DevScripts/Audio/balance_walk_sfx.py [--dry-run] [--tolerance 0.5] [--quality 6]
    --dry-run    Only shows the loudness of each clip and the gain it would get
    --tolerance  Biggest difference from the target, in dB, that is left as it is
    --quality    Vorbis quality of the new files, from 0 to 10 (6 is the default of flac_to_ogg.py)
"""
import argparse
import array
import glob
import json
import math
import os
import re
import shutil
import subprocess
import sys
import tempfile
import time

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
FOLDER = os.path.join(ROOT, "Assets", "StreamingAssets", "Audio", "sfx_3d", "Material-Based")
PROFILES = os.path.join(ROOT, "Assets", "Resources", "Audio", "VOXEL_SOUND_PROFILES.json")
BACKUPS = os.path.join(ROOT, "DevScripts", "Audio", "backups")
REFERENCE = "grass_walk_"

RATE = 48000
CHANNELS = 2
WINDOW = int(RATE * 0.4)
# K-weighting filters of BS.1770 at 48 kHz: (b0, b1, b2, a1, a2)
K_FILTERS = [
    (1.53512485958697, -2.69169618940638, 1.19839281085285, -1.69065929318241, 0.73248077421585),
    (1.0, -2.0, 1.0, -1.99004745483398, 0.99007225036621),
]
# Highest peak a clip may reach, in dBFS
PEAK_LIMIT = -1.0
# Biggest differences between a new clip and what was asked, in dB and seconds
RESULT_TOLERANCE = 0.5
DURATION_TOLERANCE = 0.05


def run(command):
    result = subprocess.run(command, capture_output=True)
    if result.returncode != 0:
        raise RuntimeError(f"ffmpeg failed: {result.stderr.decode(errors='replace').strip()}")
    return result.stdout


def to_db(value, factor):
    return factor * math.log10(value) if value > 0 else -math.inf


# Returns the loudness (LUFS), the peak (dBFS) and the duration (seconds) of a clip
def measure(path):
    raw = run(["ffmpeg", "-v", "error", "-i", path, "-f", "f32le", "-ar", str(RATE), "-ac", str(CHANNELS), "-"])
    samples = array.array("f")
    samples.frombytes(raw)
    count = len(samples) // CHANNELS
    if count == 0:
        raise RuntimeError(f"{path} has no audio")

    energy = [0.0] * count
    for channel in range(CHANNELS):
        signal = samples[channel::CHANNELS]
        for b0, b1, b2, a1, a2 in K_FILTERS:
            x1 = x2 = y1 = y2 = 0.0
            filtered = []
            for x in signal:
                y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2
                x2, x1, y2, y1 = x1, x, y1, y
                filtered.append(y)
            signal = filtered
        for i, y in enumerate(signal):
            energy[i] += y * y

    # Energy of the loudest window. Shorter clips count as followed by silence
    current = loudest = sum(energy[:WINDOW])
    for i in range(WINDOW, count):
        current += energy[i] - energy[i - WINDOW]
        loudest = max(loudest, current)

    return to_db(loudest / WINDOW, 10) - 0.691, to_db(max(abs(s) for s in samples), 20), count / RATE


def write_balanced(source, target_path, gain, quality):
    run(["ffmpeg", "-v", "error", "-y", "-i", source, "-map_metadata", "0", "-af", f"volume={gain:.3f}dB",
         "-c:a", "libvorbis", "-q:a", str(quality), target_path])


def warn_walk_volumes():
    if not os.path.isfile(PROFILES):
        return
    with open(PROFILES, encoding="utf-8-sig") as file:
        text = file.read()
    text = re.sub(r"//.*?$", "", text, flags=re.M)
    text = re.sub(r"/\*.*?\*/", "", text, flags=re.S)
    volumes = {p["name"]: p.get("walkVolume", 1) for p in json.loads(text)["profiles"]}
    if len(set(volumes.values())) > 1:
        print("\nWARNING: the walkVolume of the profiles differs, so balanced clips won't sound equally loud in-game:")
        print("    " + ", ".join(f"{name} {volume}" for name, volume in volumes.items()))
        print("    Give them all the same walkVolume in VOXEL_SOUND_PROFILES.json")


def main():
    parser = argparse.ArgumentParser(description="Balances the walk sounds of every material to the loudness of grass_walk")
    parser.add_argument("--dry-run", action="store_true")
    parser.add_argument("--tolerance", type=float, default=0.5)
    parser.add_argument("--quality", type=float, default=6)
    args = parser.parse_args()

    if shutil.which("ffmpeg") is None:
        print("ERROR: ffmpeg isn't in the PATH")
        return 1

    clips = sorted(glob.glob(os.path.join(FOLDER, "*", "*_walk_*.ogg")))
    references = [c for c in clips if os.path.basename(c).startswith(REFERENCE)]
    if not references:
        print(f"ERROR: there are no {REFERENCE}*.ogg files in {FOLDER}")
        return 1

    levels = {clip: measure(clip) for clip in clips}
    # Average of the energies, not of the dB values
    target = 10 * math.log10(sum(10 ** (levels[r][0] / 10) for r in references) / len(references))
    print(f"Target: {target:.1f} LUFS (average of {len(references)} {REFERENCE}* clips)\n")

    backup = os.path.join(BACKUPS, time.strftime("%Y-%m-%d_%H-%M-%S"))
    changed = 0
    errors = 0

    with tempfile.TemporaryDirectory() as temp:
        for clip in clips:
            name = os.path.relpath(clip, FOLDER)
            loudness, peak, duration = levels[clip]
            gain = target - loudness
            info = f"{name:<42} {loudness:7.1f} LUFS"

            if clip in references:
                print(f"{info}  reference")
                continue
            if math.isinf(loudness):
                print(f"{info}  ERROR: the clip is silent")
                errors += 1
                continue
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
            write_balanced(clip, output, gain, args.quality)
            new_loudness, _, new_duration = measure(output)

            if abs(new_loudness - target) > RESULT_TOLERANCE or abs(new_duration - duration) > DURATION_TOLERANCE:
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
    warn_walk_volumes()
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main())
