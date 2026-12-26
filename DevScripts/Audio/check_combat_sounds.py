"""
Checks the sounds of attacks and of drawing and putting away weapons (Assets/Resources/Audio/COMBAT_SOUNDS.json, see Game Details/Combat_Sounds.md):
    - every attack is in ATTACK_LIST.txt and is listed once
    - every sound is an SFX_3D of SOUNDS_LIST.json, and its file exists
    - every state of a battle style that hits or draws a slash trail has one AN_SwingSoundBehaviour, in the Third Person style and its -FP copy
    - every battle style that is drawn and put away, and every Carry Style, has one AN_SheatheSoundBehaviour in each of those states, in both files
    - every style those events name has an entry with sounds, and is listed once
    - the swing sounds of monster models name an attack with swing sounds, and their idleSounds, hurtSounds and deathSounds are SFX_3D sounds whose files exist
    - so are playerHurtSounds, playerDeathSounds and dodgeSounds
    - lists the attacks that are silent and the files of sfx_3d/Combat that nothing uses

Exits with 1 if something is wrong.

Usage: python DevScripts/Audio/check_combat_sounds.py
"""
import json
import os
import sys

from check_voxel_sounds import AUDIO, ROOT, SFX, read_json

RESOURCES = os.path.join(ROOT, "Assets", "Resources")
STYLES = os.path.join(RESOURCES, "BattleStyles")
CARRIES = os.path.join(RESOURCES, "CarryStyles")
ENTITIES = os.path.join(RESOURCES, "Entities")
ATTACK_LIST = os.path.join(RESOURCES, "Combat", "Attacks", "ATTACK_LIST.txt")
SHEATHE = "AN_SheatheSoundBehaviour"
# States that draw and put away an item, and whether each one puts it away
SHEATHE_STATES = {"Weapon Unsheathe": False, "Weapon Sheathe": True, "Carry Draw": False, "Carry Stow": True}
SWING, HIT, TRAIL = "AN_SwingSoundBehaviour", "AN_AttackHitBehaviour", "AN_SlashTrailStartBehaviour"


def json_files(folder):
    return [os.path.join(folder, file) for file in sorted(os.listdir(folder)) if file.endswith(".json")]


# Attacks that swing in each state of a battle style. A clip shared by many states only gets the events of the first one
def check_style(path, swinging, errors):
    name = os.path.basename(path)[:-5]
    states = {}
    style = read_json(path)
    # Without it, its events count as the Third Person ones: the local player's swings are silent and its trails follow the wrong model
    if bool(style.get("firstPerson", False)) != name.endswith("-FP"):
        errors.append(f"{name}: firstPerson must be true in -FP styles, and only in them")
    for pair in style.get("overrides", {}).get("data", []):
        events = [(event["type"], json.loads(event["json"])) for event in pair.get("events", [])]
        swings = [data for kind, data in events if kind == SWING]
        hits = [data["attack"] for kind, data in events if kind == HIT]
        where = f"{name}, {pair['state']}"

        if (hits or any(kind == TRAIL for kind, _ in events)) and len(swings) != 1:
            errors.append(f"{where}: has {len(swings)} {SWING} events instead of 1")
        for swing in swings:
            if swing.get("attack") not in swinging:
                errors.append(f"{where}: {swing.get('attack')} has no swing sounds in COMBAT_SOUNDS")
            if hits and swing.get("attack") not in hits:
                errors.append(f"{where}: swings {swing.get('attack')} but lands {hits[0]}")
            if not 0 <= swing.get("normalizedTime", -1) < 1:
                errors.append(f"{where}: normalizedTime must be from 0 to 1")
            states[pair["state"]] = swing.get("attack")
    return name, states


# Names that must be SFX_3D sounds with a file
def check_names(where, names, sounds, used_files, errors):
    for name in names:
        if name not in sounds or sounds[name]["serializedType"] != "SFX_3D":
            errors.append(f"{where}: {name} isn't an SFX_3D of SOUNDS_LIST")
            continue
        used_files.add(sounds[name]["filename"])
        if not os.path.isfile(os.path.join(SFX, sounds[name]["filename"])):
            errors.append(f"{name}: the file {sounds[name]['filename']} doesn't exist in sfx_3d")


# The events that are heard when the item of a battle style or Carry Style is drawn and put away
def check_sheathes(path, listed, errors):
    name = os.path.basename(path)[:-5]
    carry = os.path.dirname(path) == CARRIES
    style = read_json(path)
    if bool(style.get("firstPerson", False)) != name.endswith("-FP"):
        errors.append(f"{name}: firstPerson must be true in -FP styles, and only in them")
    for pair in style.get("overrides", {}).get("data", []):
        events = [json.loads(event["json"]) for event in pair.get("events", []) if event["type"] == SHEATHE]
        where = f"{'Carry Style ' if carry else ''}{name}, {pair['state']}"
        if pair["state"] not in SHEATHE_STATES:
            if events:
                errors.append(f"{where}: {SHEATHE} doesn't belong in this state")
            continue
        if not pair["clip"]:
            continue
        if len(events) != 1:
            errors.append(f"{where}: has {len(events)} {SHEATHE} events instead of 1")
        for event in events:
            if event.get("style") not in listed:
                errors.append(f"{where}: {event.get('style')} isn't in styles of COMBAT_SOUNDS")
            if event.get("sheathe", False) != SHEATHE_STATES[pair["state"]]:
                errors.append(f"{where}: sheathe must be {str(SHEATHE_STATES[pair['state']]).lower()}")
            if event.get("offHand", False) != carry:
                errors.append(f"{where}: offHand must be {str(carry).lower()}")
            if not 0 <= event.get("normalizedTime", -1) < 1:
                errors.append(f"{where}: normalizedTime must be from 0 to 1")


def main():
    errors = []
    sounds = {sound["name"]: sound for sound in read_json(os.path.join(AUDIO, "SOUNDS_LIST.json"))["data"]}
    with open(ATTACK_LIST, encoding="utf-8-sig") as file:
        attacks = [line.strip() for line in file if line.strip() and line[0] not in "# "]

    listed, swinging, used_files = set(), set(), set()
    for entry in read_json(os.path.join(AUDIO, "COMBAT_SOUNDS.json"))["attacks"]:
        attack = entry["attack"]
        if attack not in attacks:
            errors.append(f"{attack} isn't in ATTACK_LIST.txt")
        if attack in listed:
            errors.append(f"{attack} is listed twice")
        listed.add(attack)
        if entry["swingSounds"]:
            swinging.add(attack)

        for key in ("swingVolume", "hitVolume", "voxelHitVolume"):
            if not 0 <= entry[key] <= 5:
                errors.append(f"{attack}.{key} must be from 0 to 5")
        for key in ("swingSounds", "hitSounds"):
            for name in entry[key]:
                if name not in sounds:
                    errors.append(f"{attack}.{key}: {name} isn't in SOUNDS_LIST")
                    continue
                if sounds[name]["serializedType"] != "SFX_3D":
                    errors.append(f"{attack}.{key}: {name} must be an SFX_3D")
                filename = sounds[name]["filename"]
                used_files.add(filename)
                if not os.path.isfile(os.path.join(SFX, filename)):
                    errors.append(f"{name}: the file {filename} doesn't exist in sfx_3d")
        print(f"{attack}: {len(entry['swingSounds'])} swings, {len(entry['hitSounds'])} hits")

    settings = read_json(os.path.join(AUDIO, "COMBAT_SOUNDS.json"))
    for key, volume in (("playerHurtSounds", "playerHurtVolume"), ("playerDeathSounds", "playerDeathVolume"), ("dodgeSounds", "dodgeVolume")):
        check_names(key, settings[key], sounds, used_files, errors)
        if not 0 <= settings[volume] <= 5:
            errors.append(f"{volume} must be from 0 to 5")

    sheathes = set()
    for entry in read_json(os.path.join(AUDIO, "COMBAT_SOUNDS.json"))["styles"]:
        style = entry["style"]
        if style in sheathes:
            errors.append(f"{style} is listed twice")
        sheathes.add(style)
        if not 0 <= entry["volume"] <= 5:
            errors.append(f"{style}.volume must be from 0 to 5")
        for key in ("unsheatheSound", "sheatheSound"):
            name = entry[key]
            if not name:
                continue
            if name not in sounds or sounds[name]["serializedType"] != "SFX_3D":
                errors.append(f"{style}.{key}: {name} isn't an SFX_3D of SOUNDS_LIST")
                continue
            used_files.add(sounds[name]["filename"])
            if not os.path.isfile(os.path.join(SFX, sounds[name]["filename"])):
                errors.append(f"{name}: the file {sounds[name]['filename']} doesn't exist in sfx_3d")
        print(f"{style}: {entry['unsheatheSound'] or 'silent'}, {entry['sheatheSound'] or 'silent'}")
    for path in json_files(STYLES) + json_files(CARRIES):
        check_sheathes(path, sheathes, errors)

    styles = dict(check_style(path, swinging, errors) for path in json_files(STYLES))
    for name, states in styles.items():
        if not name.endswith("-FP") and states != styles.get(name + "-FP", {}):
            errors.append(f"{name} and {name}-FP don't swing the same attacks in the same states")
        if states:
            print(f"{name}: {', '.join(states)}")

    for path in json_files(ENTITIES):
        for swing in read_json(path).get("model", {}).get("swingSounds", []):
            name = os.path.basename(path)[:-5]
            if swing["attack"] not in swinging:
                errors.append(f"{name}: {swing['attack']} has no swing sounds in COMBAT_SOUNDS")
            print(f"{name}: {swing['state']}")
        model = read_json(path).get("model", {})
        if model:
            hurts = model.get("hurtSounds", [])
            check_names(f"{os.path.basename(path)[:-5]}.hurtSounds", hurts, sounds, used_files, errors)
            print(f"{os.path.basename(path)[:-5]}: hurt sounds {', '.join(hurts) or 'NONE (silent)'}")
            deaths = model.get("deathSounds", [])
            check_names(f"{os.path.basename(path)[:-5]}.deathSounds", deaths, sounds, used_files, errors)
            print(f"{os.path.basename(path)[:-5]}: death sounds {', '.join(deaths) or 'none (its hurt sounds)'}")
        idle = model.get("idleSounds")
        if idle:
            name = os.path.basename(path)[:-5]
            for sound in idle["sounds"]:
                if sound not in sounds or sounds[sound]["serializedType"] != "SFX_3D":
                    errors.append(f"{name}: the idle sound {sound} isn't an SFX_3D of SOUNDS_LIST")
                    continue
                used_files.add(sounds[sound]["filename"])
                if not os.path.isfile(os.path.join(SFX, sounds[sound]["filename"])):
                    errors.append(f"{sound}: the file {sounds[sound]['filename']} doesn't exist in sfx_3d")
            if not 0 < idle["minSeconds"] <= idle["maxSeconds"]:
                errors.append(f"{name}: idleSounds needs 0 < minSeconds <= maxSeconds")
            print(f"{name}: idle sounds {', '.join(idle['sounds'])}")

    print(f"Silent attacks: {', '.join(attack for attack in attacks if attack not in listed)}")

    for folder, _, files in os.walk(os.path.join(SFX, "Combat")):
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
