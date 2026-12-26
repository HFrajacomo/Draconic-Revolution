"""
Checks the sound profiles of voxels (Assets/Resources/Audio/VOXEL_SOUND_PROFILES.json):
    - every "soundProfile" of a block or object names a profile that exists
    - every sound of a profile is an SFX_3D of SOUNDS_LIST.json, and its file exists
    - lists the voxels of each profile, the silent voxels and the files of Material-Based that no profile uses

Exits with 1 if something is wrong.

Usage: python DevScripts/Audio/check_voxel_sounds.py
"""
import json
import os
import re
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
AUDIO = os.path.join(ROOT, "Assets", "Resources", "Audio")
VOXELS = os.path.join(ROOT, "Assets", "Resources", "Voxels")
SFX = os.path.join(ROOT, "Assets", "StreamingAssets", "Audio", "sfx_3d")
SOUND_LISTS = ["walkSounds", "wetWalkSounds", "hitSounds", "breakSounds", "placeSounds", "fellSounds"]


def read_json(path, section=None):
    with open(path, encoding="utf-8-sig") as file:
        text = file.read()
    if section is not None:
        text = text.split(section)[0]
    # Same as JsonFormatter.RemoveComments
    text = re.sub(r"//.*?$", "", text, flags=re.M)
    text = re.sub(r"/\*.*?\*/", "", text, flags=re.S)
    return json.loads(text)


def main():
    errors = []
    sounds = {}
    for sound in read_json(os.path.join(AUDIO, "SOUNDS_LIST.json"))["data"]:
        if sound["name"] in sounds:
            errors.append(f"SOUNDS_LIST has {sound['name']} twice")
        sounds[sound["name"]] = sound

    voxels = {}
    used_files = set()
    for profile in read_json(os.path.join(AUDIO, "VOXEL_SOUND_PROFILES.json"))["profiles"]:
        if profile["name"] in voxels:
            errors.append(f"There are two profiles named {profile['name']}")
        voxels[profile["name"]] = []
        for key in SOUND_LISTS:
            for name in profile.get(key, []):
                if name not in sounds:
                    errors.append(f"{profile['name']}.{key}: {name} isn't in SOUNDS_LIST")
                    continue
                if sounds[name]["serializedType"] != "SFX_3D":
                    errors.append(f"{profile['name']}.{key}: {name} must be an SFX_3D")
                filename = sounds[name]["filename"]
                used_files.add(filename)
                if not os.path.isfile(os.path.join(SFX, filename)):
                    errors.append(f"{name}: the file {filename} doesn't exist in sfx_3d")

    silent = []
    for folder in ("Blocks", "Objects"):
        for file in sorted(os.listdir(os.path.join(VOXELS, folder))):
            if not file.endswith(".json"):
                continue
            name = read_json(os.path.join(VOXELS, folder, file), "--->Behaviours").get("soundProfile", "")
            if name == "":
                silent.append(file[:-5])
            elif name not in voxels:
                errors.append(f"{file}: there is no profile named {name}")
            else:
                voxels[name].append(file[:-5])

    for name, users in voxels.items():
        print(f"{name} ({len(users)}): {', '.join(users)}")
    print(f"Silent ({len(silent)}): {', '.join(silent)}")

    for folder, _, files in os.walk(os.path.join(SFX, "Material-Based")):
        for file in files:
            path = os.path.relpath(os.path.join(folder, file), SFX).replace(os.sep, "/")
            if file.endswith(".ogg") and path not in used_files:
                print(f"Unused file: {path}")

    for error in errors:
        print("ERROR:", error)
    print("OK" if not errors else f"{len(errors)} error(s)")
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main())
