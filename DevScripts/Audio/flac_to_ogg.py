"""
Converts every .flac in Assets/StreamingAssets (and its subfolders) to .ogg (Vorbis), the only format AudioManager loads

Each .ogg is written next to its .flac, with the same name, sample rate and channels.
A .flac that already has an .ogg is skipped (use --force to convert it again).
The .flac files are kept, unless --delete-source is used. A .flac is only deleted if its .ogg has the same duration,
so it's safe to convert first, listen to the results and then run again with --delete-source.

Needs ffmpeg and ffprobe in the PATH.

Usage: python DevScripts/Audio/flac_to_ogg.py [--quality 6] [--force] [--delete-source] [--dry-run]
    --quality        Vorbis quality, from 0 to 10. 6 is ~192 kbps (like the current SFX) and 9 is ~320 kbps
    --force          Converts again the files that already have an .ogg, overwriting it
    --delete-source  Deletes each .flac (and its .meta) that has a matching .ogg
    --dry-run        Only lists what would be done
"""
import argparse
import os
import shutil
import subprocess
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
FOLDER = os.path.join(ROOT, "Assets", "StreamingAssets")

# Biggest difference, in seconds, between the durations of a .flac and its .ogg
DURATION_TOLERANCE = 0.05


def find_flacs():
    flacs = []

    for folder, _, files in os.walk(FOLDER):
        for name in files:
            if name.lower().endswith(".flac"):
                flacs.append(os.path.join(folder, name))

    return sorted(flacs)


def convert(flac, ogg, quality):
    """Writes to a temporary file first, so a failed conversion never leaves a broken .ogg. Unity ignores .tmp files"""
    temp = ogg + ".tmp"
    command = [
        "ffmpeg", "-nostdin", "-hide_banner", "-loglevel", "error", "-y",
        "-i", flac,
        "-map", "0:a:0",  # Only the audio: cover art would become a video stream in the .ogg
        "-c:a", "libvorbis", "-q:a", str(quality),
        "-f", "ogg", temp,
    ]

    try:
        result = subprocess.run(command, capture_output=True, text=True, encoding="utf-8", errors="replace")

        if result.returncode != 0:
            return result.stderr.strip() or "ffmpeg failed"

        os.replace(temp, ogg)
        return None
    finally:
        if os.path.exists(temp):
            os.remove(temp)


def get_duration(path):
    command = ["ffprobe", "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", path]
    result = subprocess.run(command, capture_output=True, text=True, encoding="utf-8", errors="replace")

    try:
        return float(result.stdout.strip())
    except ValueError:
        return None


def same_duration(flac, ogg):
    flac_duration = get_duration(flac)
    ogg_duration = get_duration(ogg)

    if flac_duration is None or ogg_duration is None:
        return False

    return abs(flac_duration - ogg_duration) <= DURATION_TOLERANCE


def delete_source(flac):
    os.remove(flac)

    if os.path.exists(flac + ".meta"):
        os.remove(flac + ".meta")


def parse_args():
    parser = argparse.ArgumentParser(description="Converts every .flac in Assets/StreamingAssets to .ogg")
    parser.add_argument("--quality", type=float, default=6, help="Vorbis quality, from 0 to 10 (default: 6, ~192 kbps)")
    parser.add_argument("--force", action="store_true", help="convert again the files that already have an .ogg")
    parser.add_argument("--delete-source", action="store_true", help="delete each .flac that has a matching .ogg")
    parser.add_argument("--dry-run", action="store_true", help="only list what would be done")
    args = parser.parse_args()

    if not 0 <= args.quality <= 10:
        parser.error("--quality must be from 0 to 10")

    return args


def main():
    args = parse_args()

    for tool in ("ffmpeg", "ffprobe"):
        if shutil.which(tool) is None:
            sys.exit(f"{tool} was not found in the PATH")

    converted = skipped = deleted = 0
    problems = []

    for flac in find_flacs():
        ogg = os.path.splitext(flac)[0] + ".ogg"
        name = os.path.relpath(flac, FOLDER)

        if os.path.exists(ogg) and not args.force:
            print(f"SKIP     {name} (already has an .ogg)")
            skipped += 1
        else:
            print(f"CONVERT  {name}")

            if not args.dry_run:
                error = convert(flac, ogg, args.quality)

                if error is not None:
                    problems.append(f"{name}: {error}")
                    continue

            converted += 1

        if args.delete_source:
            # In a dry run the .ogg may not exist yet, so there is nothing to compare
            if not args.dry_run and not same_duration(flac, ogg):
                problems.append(f"{name}: kept, because its .ogg has a different duration")
                continue

            print(f"DELETE   {name}")

            if not args.dry_run:
                delete_source(flac)

            deleted += 1

    prefix = "[Dry run] " if args.dry_run else ""
    print(f"\n{prefix}Converted: {converted} | Skipped: {skipped} | Deleted .flac: {deleted} | Problems: {len(problems)}")

    for problem in problems:
        print(f"PROBLEM  {problem}")

    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
