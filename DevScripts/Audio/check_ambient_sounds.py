"""
Checks the ambient sounds (Assets/Resources/Audio/AMBIENT_SOUNDS.json):
    - every "sound" is an AMBIENCE_CLIP or AMBIENCE_3D of SOUNDS_LIST.json
    - the file of every ambience of SOUNDS_LIST.json exists, and every file of its folders is registered
    - every block of naturalBlocks is in BLOCK_LIST.txt and has a JSON
    - every Anchor of "anchors" is in ANCHOR_LIST.txt and has a JSON, and every biome of oceanBiomes is in BIOME_LIST.txt
    - lists the ambiences no section uses, and the solid blocks that aren't natural, to review them

Exits with 1 if something is wrong.

Usage: python DevScripts/Audio/check_ambient_sounds.py
"""
import os
import sys

from check_voxel_sounds import AUDIO, ROOT, VOXELS, read_json

STREAMING = os.path.join(ROOT, "Assets", "StreamingAssets", "Audio")
FOLDERS = {"AMBIENCE_CLIP": "ambience_clip", "AMBIENCE_3D": "ambience_3d"}

RESOURCES = os.path.join(ROOT, "Assets", "Resources")
ANCHORS = os.path.join(RESOURCES, "Particles", "Anchors")


def read_list(*path):
    with open(os.path.join(*path), encoding="utf-8-sig") as file:
        return [line.strip() for line in file if line.strip() and not line.startswith("#")]


def main():
    errors = []
    ambiences = {s["name"]: s for s in read_json(os.path.join(AUDIO, "SOUNDS_LIST.json"))["data"] if s["serializedType"] in FOLDERS}
    settings = read_json(os.path.join(AUDIO, "AMBIENT_SOUNDS.json"))
    used = set()

    for section, values in settings.items():
        name = values.get("sound", "")
        if name == "":
            continue
        used.add(name)
        if name not in ambiences:
            errors.append(f"{section}: {name} isn't an AMBIENCE_CLIP or AMBIENCE_3D of SOUNDS_LIST")
        else:
            print(f"{section}: {name} ({ambiences[name]['serializedType']})")

    print(f"Not used by any section: {', '.join(n for n in ambiences if n not in used) or 'none'}")

    registered = {(FOLDERS[s["serializedType"]], s["filename"]) for s in ambiences.values()}
    for folder, filename in sorted(registered):
        if not os.path.isfile(os.path.join(STREAMING, folder, filename)):
            errors.append(f"The file {filename} doesn't exist in {folder}")
    for folder in FOLDERS.values():
        for file in sorted(os.listdir(os.path.join(STREAMING, folder))):
            if file.endswith(".ogg") and (folder, file) not in registered:
                errors.append(f"{folder}/{file} isn't in SOUNDS_LIST")

    anchors = read_list(ANCHORS, "ANCHOR_LIST.txt")
    for section, values in settings.items():
        if "anchors" not in values:
            continue
        if not values["anchors"]:
            errors.append(f"{section}: it has no anchors, so it's always silent")
        for anchor in values["anchors"]:
            if anchor not in anchors or not os.path.isfile(os.path.join(ANCHORS, f"{anchor}.json")):
                errors.append(f"{section}: {anchor} isn't an Anchor")
    biomes = read_list(RESOURCES, "World Generation", "Biomes", "BIOME_LIST.txt")
    for biome in settings["anchorBehaviour"]["oceanBiomes"]:
        if biome not in biomes:
            errors.append(f"oceanBiomes: {biome} isn't in BIOME_LIST")

    blocks = read_list(VOXELS, "Blocks", "BLOCK_LIST.txt")
    natural = settings["caveDetection"]["naturalBlocks"]

    def json_path(block):
        return os.path.join(VOXELS, "Blocks", f"{block}.json")

    for block in natural:
        if block not in blocks or not os.path.isfile(json_path(block)):
            errors.append(f"naturalBlocks: {block} isn't a block")
    others = [b for b in blocks if b not in natural and os.path.isfile(json_path(b)) and read_json(json_path(b), "--->Behaviours").get("solid")]
    print(f"Solid blocks that aren't natural: {', '.join(others)}")

    for error in errors:
        print("ERROR:", error)
    print("OK" if not errors else f"{len(errors)} error(s)")
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main())
