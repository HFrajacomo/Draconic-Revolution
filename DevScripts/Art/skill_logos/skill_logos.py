"""
Draws the logos of the 21 skills, in two sizes, and saves them in the game (Assets/Resources/UI/Skills). The letter of each design is the one it had when it was
chosen between others. It also decides the small irregularities of its surfaces, so a new letter changes the picture.

    python DevScripts/Art/skill_logos/skill_logos.py                        every logo
    python DevScripts/Art/skill_logos/skill_logos.py ALCHEMY COMBAT         only the ones of these skills
    python DevScripts/Art/skill_logos/skill_logos.py ALCHEMY --sheet a.png  also a picture with all of them side by side, to look at

Logos   320x320, shown faded behind the open journal. Drawn on a grid of 160x160 and doubled, with the grain of the game's blocks over it
Icons   32x32, an icon with flat colors. It's drawn on its own, not made from the big one

Skills have the names of SkillType.cs. The tools that draw are in pixel_tools.py, and the designs are in the designs_*.py files.
"""
import importlib
import os
import sys
from concurrent.futures import ProcessPoolExecutor

from PIL import Image

FOLDER = os.path.dirname(os.path.abspath(__file__))
OUTPUT = os.path.join(FOLDER, "..", "..", "..", "Assets", "Resources", "UI", "Skills")
sys.path.insert(0, FOLDER)
from pixel_tools import Canvas
from registry import LOGOS

SKILLS = ("ALCHEMY ARTIFICING BLOODMANCY CRAFTING COMBAT CONSTRUCTION COOKING ENCHANTING FARMING FISHING LEADERSHIP MINING MOUNTING MUSICALITY "
          "NATURALISM SMITHING SORCERY THIEVERY TECHNOLOGY TRANSMUTING WITCHCRAFT").split()
SIZES = {"big": (160, 2, "Logos"), "small": (32, 1, "Icons")}     # Pixels of the grid, how much they're enlarged, and the folder they go to

for file in sorted(os.listdir(FOLDER)):
    if file.startswith("designs_") and file.endswith(".py"):
        importlib.import_module(file[:-3])


def draw(key):
    skill, design, size = key
    grid, scale, folder = SIZES[size]
    canvas = Canvas(grid, seed="/".join(key))
    LOGOS[key](canvas)
    canvas.image(scale).save(os.path.join(OUTPUT, folder, f"{skill}.png"))


def sheet(skills, path):
    """Every logo on the color of the paper: the big one, the small one 5 times bigger, and at its real size on the slots of the six themes"""
    columns = min(7, len(skills))
    result = Image.new("RGB", (columns * 330, (len(skills) + columns - 1) // columns * 500), (205, 176, 138))
    slots = [(0xDD, 0xBE, 0x88), (0x66, 0x52, 0x2A), (0xA3, 0xBC, 0xD1), (0x26, 0x4E, 0x3F), (0x7D, 0x16, 0x28), (0x1B, 0x38, 0x65)]
    for number, skill in enumerate(skills):
        x, y = number % columns * 330, number // columns * 500
        big, small = (Image.open(os.path.join(OUTPUT, SIZES[size][2], f"{skill}.png")) for size in ("big", "small"))
        result.paste(big, (x + 5, y + 5), big)
        large = small.resize((160, 160), Image.NEAREST)
        result.paste(large, (x + 5, y + 332), large)
        for i, color in enumerate(slots):
            result.paste(color, (x + 175 + i % 3 * 50, y + 340 + i // 3 * 50, x + 215 + i % 3 * 50, y + 380 + i // 3 * 50))
            result.paste(small, (x + 179 + i % 3 * 50, y + 344 + i // 3 * 50), small)
    result.save(path)


def main():
    arguments = sys.argv[1:]
    path = arguments.pop(arguments.index("--sheet") + 1) if "--sheet" in arguments else None
    skills = [a for a in arguments if a != "--sheet"] or SKILLS

    if any(s not in SKILLS for s in skills):
        sys.exit(f"The skills are: {' '.join(SKILLS)}")

    keys = [k for k in LOGOS if k[0] in skills]
    if len(keys) != len(skills) * len(SIZES):
        sys.exit("Every skill needs exactly one design in each size")
    for _, _, folder in SIZES.values():
        os.makedirs(os.path.join(OUTPUT, folder), exist_ok=True)
    with ProcessPoolExecutor() as pool:
        list(pool.map(draw, keys))
    print(f"{len(keys)} pictures")
    if path:
        sheet(skills, path)


if __name__ == "__main__":
    main()
