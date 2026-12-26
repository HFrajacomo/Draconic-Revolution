"""
Checks the sounds of items being picked up (Assets/Resources/Audio/ITEM_SOUNDS.json, see Game Details/Item_Sounds.md):
    - every sound is an SFX_3D of SOUNDS_LIST.json, and its file exists
    - the settings are inside their ranges
    - lists the files of sfx_3d/Items that nothing uses

Exits with 1 if something is wrong.

Usage: python DevScripts/Audio/check_item_sounds.py
"""
import os
import sys

from check_combat_sounds import check_names
from check_voxel_sounds import AUDIO, SFX, read_json


def main():
    errors, used_files = [], set()
    sounds = {sound["name"]: sound for sound in read_json(os.path.join(AUDIO, "SOUNDS_LIST.json"))["data"]}
    settings = read_json(os.path.join(AUDIO, "ITEM_SOUNDS.json"))

    check_names("pickupSounds", settings["pickupSounds"], sounds, used_files, errors)
    print(f"Pickup: {', '.join(settings['pickupSounds']) or 'NONE (silent)'}")

    if not 0 <= settings["pickupVolume"] <= 5:
        errors.append("pickupVolume must be from 0 to 5")
    if not 0.1 <= settings["minPitch"] <= settings["maxPitch"] <= 3:
        errors.append("needs 0.1 <= minPitch <= maxPitch <= 3")
    if settings["minRepeatSeconds"] < 0:
        errors.append("minRepeatSeconds can't be negative")
    if not 1 <= settings["maxVoices"] <= 64:
        errors.append("maxVoices must be from 1 to 64")

    for name, sound in sounds.items():
        if sound["filename"].startswith("Items/") and not os.path.isfile(os.path.join(SFX, sound["filename"])):
            errors.append(f"{name}: the file {sound['filename']} doesn't exist in sfx_3d")
    for file in sorted(os.listdir(os.path.join(SFX, "Items"))):
        if file.endswith(".ogg") and f"Items/{file}" not in used_files:
            print(f"Unused file: Items/{file}")

    for error in errors:
        print("ERROR:", error)
    print("OK" if not errors else f"{len(errors)} error(s)")
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main())
