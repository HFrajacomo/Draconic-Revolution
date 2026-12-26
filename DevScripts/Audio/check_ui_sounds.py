"""
Checks the click sounds of the menus (Assets/Resources/Audio/UI_SOUNDS.json, see Game Details/UI_Sounds.md):
    - every sound is an SFX_CLIP of SOUNDS_LIST.json, and its file exists
    - the volumes are inside their range
    - every name of backButtons is an object of the Menu scene

Exits with 1 if something is wrong.

Usage: python DevScripts/Audio/check_ui_sounds.py
"""
import os
import re
import sys

from check_voxel_sounds import AUDIO, SFX, read_json

CLIPS = os.path.join(SFX, "..", "sfx_clip")
MENU = os.path.join(AUDIO, "..", "..", "Scenes", "Menu.unity")


def main():
    errors = []
    sounds = {sound["name"]: sound for sound in read_json(os.path.join(AUDIO, "SOUNDS_LIST.json"))["data"]}
    settings = read_json(os.path.join(AUDIO, "UI_SOUNDS.json"))

    for kind in ("confirm", "back"):
        name = settings[f"{kind}Sound"]
        print(f"{kind}: {name or 'NONE (silent)'}")
        if name and (name not in sounds or sounds[name]["serializedType"] != "SFX_CLIP"):
            errors.append(f"{kind}Sound: {name} isn't an SFX_CLIP of SOUNDS_LIST.json")
        elif name and not os.path.isfile(os.path.join(CLIPS, sounds[name]["filename"])):
            errors.append(f"{kind}Sound: the file {sounds[name]['filename']} doesn't exist in sfx_clip")
        if not 0 <= settings[f"{kind}Volume"] <= 5:
            errors.append(f"{kind}Volume must be from 0 to 5")

    with open(MENU, encoding="utf-8") as file:
        names = re.findall(r"^  m_Name: (.+?)\r?$", file.read(), re.MULTILINE)
    for button in settings["backButtons"]:
        print(f"{button}: {names.count(button)} in the Menu scene")
        if button not in names:
            errors.append(f"backButtons: no object of the Menu scene is called {button}")

    for error in errors:
        print("ERROR:", error)
    print("OK" if not errors else f"{len(errors)} error(s)")
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main())
