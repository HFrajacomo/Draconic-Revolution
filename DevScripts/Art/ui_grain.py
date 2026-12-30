"""
Gives the pictures of the UI themes the surface of the game's blocks (see Game Details/Journal_UI.md, Art).

    python DevScripts/Art/ui_grain.py                        every theme, into Assets/Resources/UI/Themes
    python DevScripts/Art/ui_grain.py <theme>                one theme
    python DevScripts/Art/ui_grain.py <theme> <folder>       one theme into another folder, to look at it first

The shapes are the flat pictures of DevScripts/Art/ui_flat/<theme>, which are never written. To change the shape of a piece, draw over the flat one.
Every color of a flat picture belongs to a material of its theme (MATERIALS), which has a new base color and the grain of a block's texture.
Transparent pixels are never touched, so shapes and sizes stay the same. The exceptions are the pictures that stretch (tabs, buttons, tooltip), which
grow from 18x18 to 44x44: the same borders of 6 pixels, around a middle of 32x32 that repeats.
Pictures that aren't in ui_flat have no grain, and are drawn by hand in the theme's folder: background, figure, figure_guides, equip_* and the ones of
the action slots, which are the same in every theme.
"""
import os
import random
import sys

from PIL import Image

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
THEMES = os.path.join(ROOT, "Assets", "Resources", "UI", "Themes")
FLAT = os.path.join(ROOT, "DevScripts", "Art", "ui_flat")
BLOCKS = os.path.join(ROOT, "Assets", "Resources", "Voxels", "Blocks")
TILE = 32           # Pixels of a block's texture
BORDER = 6          # Pixels of the borders of the pictures that stretch
COVER = 11          # Pixels of the cover around the pages of the book
OUTLINE_GRAIN = 0.3 # Thin edges have less grain, so shapes stay clear
STRETCHING = ("tab", "tab_hover", "tab_open", "button", "button_hover", "button_pressed", "tooltip")
# Pictures that hold items. Their middle is calmer, so the edges of the icons stay clear
SLOTS = ("slot", "slot_hover", "slot_locked", "slot_refused", "hotbar", "portrait_frame")


def rgb(text):
    return tuple(int(text[i:i + 2], 16) for i in (0, 2, 4))


class Material:
    """
    old, new    Main color of today's pictures that use it, and the color it becomes. Its lights and shades change with it
    block       Texture the grain comes from
    grain       How strong the grain is. 1 is as strong as in the block
    colors      Every color of today's pictures that is made of it
    outlines    The ones of its thin edges
    wood        Its grain runs along the piece
    paper       In the book, it's also aged
    """
    def __init__(self, old, new, block, grain, colors, outlines="", wood=False, paper=False):
        self.block, self.grain, self.wood, self.paper = block, grain, wood, paper
        change = [n / o for n, o in zip(rgb(new), rgb(old))]
        self.colors = {}    # Today's color: (new color, strength of the grain)

        for color in colors.split():
            self.colors[rgb(color)] = ([c * k for c, k in zip(rgb(color), change)], grain)
        for color in outlines.split():
            self.colors[rgb(color)] = ([c * k for c, k in zip(rgb(color), change)], grain * OUTLINE_GRAIN)


# Materials that more than one theme has
WOOD = [
    Material("804A3D", "7A4E36", "BASE_Wood_Log_Side", 0.4, "804A3D 753F36 89513A 996147 AD7350 9B6148 B6805D", "522F30 603A32", wood=True),
    Material("AA714F", "9A6A45", "BASE_Wood_Log_Side", 0.6, "AA714F B17D59 A16F59 CC9A6F", wood=True),
]
METAL = [
    Material("877E7E", "7D7A78", "BASE_Cobblestone", 0.9, "877E7E 767176 59575F", "3D3B45"),
    Material("ACACAC", "A6A3A0", "BASE_Stone", 0.5, "ACACAC E5E5E5"),
]
GOLD = Material("B39C5E", "A28C52", "BASE_Moonstone", 0.7, "B39C5E 957D4E CEBE6A B9A15E 836A44 FFE987")
PAPER = Material("EFD6B4", "CDB08A", "BASE_Limestone", 0.35, "EFD6B4 E4CDB0 E2CBAD F0D7B9 EED6B7 E6D3BB D0B594 B99680 C6AD8F F0E6DB", "917255 5E4C2A", paper=True)
RED = Material("A53537", "8E3A38", "BASE_Hell_Marble", 0.42, "A53537 C7453A 682C3C E18D67", "4D1E31")
DARK = Material("221F2A", "24212A", "BASE_Gabbro", 0.3, "221F2A", "202020")
SAND = Material("EDCF96", "DDBE88", "BASE_Limestone", 0.12, "EDCF96 F6D494 C5A887 F0CD8E F2D196 E9CE96")
# The lit frame of the slot under the cursor
LIT_FRAME = Material("B39C5E", "B39C5E", "BASE_Moonstone", 0, "B39C5E 836A44 FFE987")


def slot(color, colors):
    """Slots of a dark color, which stays the same: the edges of the item icons were checked against it"""
    return Material(color, color, "BASE_Limestone", 0.12, colors)


# "all" is used by every picture. "slots" is looked at first in the pictures that hold items
MATERIALS = {
    "wood": {
        "all": WOOD + METAL + [PAPER, RED, DARK],
        "slots": [SAND, LIT_FRAME],
    },
    "leather": {
        "all": [
            Material("704740", "6E493C", "BASE_Gravel", 1.0, "704740 623A3A 7B5247 6F4B43 7D5952 987263 937266", "533535 3D2427"),
            GOLD, PAPER, RED, DARK,
        ] + WOOD,
        "slots": [slot("66522A", "66522A 69552F 7D663A 80683C 4E3F24 64512D"), SAND, LIT_FRAME],
    },
    "steel": {
        "all": [
            Material("DFCFC3", "BBAEA3", "BASE_Limestone", 0.3, "DFCFC3 CFBBAF B1A095 C2B5AE B19E95 E1D4C7 DCCABF DECEC2 F5F5F6", paper=True),
            Material("877E7E", "7D7A7A", "BASE_Stone", 0.8, "877E7E 767176 81787B ACACAC E5E5E5 8A8889 AFAAAA 989A9D 8B8282", "59575F 3D3B45"),
            Material("615B5E", "5F5B5F", "BASE_Stone", 0.6, "615B5E 6C6262"),
            Material("484349", "45434A", "BASE_Stone", 0.45, "484349 45414B 4B434B 2D2932", "202020"),
            RED, DARK,
        ],
        "slots": [Material("B0CAE0", "A3BCD1", "BASE_Limestone", 0.12, "B0CAE0 B4CDE1 8DA4CE C4D9EA 81B4D4 C0D7E8"), SAND, LIT_FRAME],
    },
    "gold": {
        "all": [
            GOLD,
            Material("745A36", "6F5836", "BASE_Moonstone", 0.6, "745A36 83693E 977E4C AC9856 AA9362", "4B3C20 392713"),
            Material("704740", "6E493C", "BASE_Gravel", 1.0, "704740 7B5247 6F4B43 937266 623A3A", "533535 3D2427"),
            PAPER, RED, DARK,
        ] + WOOD,
        "slots": [slot("264E3F", "264E3F 234C42 213D36 356854 396F59"), SAND, LIT_FRAME],
    },
    "crimson": {
        "all": [
            Material("7B3347", "743646", "BASE_Silverwood_Log_Side", 1.2, "7B3347 682C3C 7E3847 944151 904150 A84D59 753143 803146", "4D1E31 3D2427"),
            GOLD, PAPER, RED, DARK,
            Material("704740", "6E493C", "BASE_Gravel", 1.0, "704740 937266", "533535"),
        ],
        "slots": [slot("7D1628", "7D1628 7E1929 561822 911F33 8D1F31"), SAND, LIT_FRAME],
    },
    "ink": {
        "all": [
            Material("1B222E", "1D232D", "BASE_Gabbro", 0.16, "1B222E 1A212E 19202A 141721 1D2429 1F2930 202130 40505A 262D3C 0E141B 253038", paper=True),
            Material("2D2932", "2F2B33", "BASE_Gravel", 0.7, "2D2932 484349 2B2834 332B34 45424B 48454F 7F7D7F", "171719 1C1C1C 202020"),
            DARK, RED,
        ] + METAL,
        "slots": [slot("1B3865", "1B3865 0E141B 0E449E"), slot("682C3C", "682C3C 7B3347 904150 A84D59"), LIT_FRAME],
    },
}


def load_grain(block):
    """How far each pixel of a block's texture is from its average color"""
    image = Image.open(os.path.join(BLOCKS, block + ".png")).convert("RGB")
    pixels = [[image.getpixel((x, y)) for x in range(TILE)] for y in range(TILE)]
    average = [sum(p[i] for row in pixels for p in row) / (TILE * TILE) for i in range(3)]

    return [[tuple(p[i] - average[i] for i in range(3)) for p in row] for row in pixels]


class Noise:
    """Smooth random numbers from 0 to 1, with a new one every "cell" pixels"""
    def __init__(self, cell, seed):
        self.cell, self.seed, self.points = cell, seed, {}

    def point(self, x, y):
        if (x, y) not in self.points:
            self.points[(x, y)] = random.Random(f"{self.seed}/{x}/{y}").random()
        return self.points[(x, y)]

    def at(self, x, y):
        ix, fx = divmod(x / self.cell, 1)
        iy, fy = divmod(y / self.cell, 1)
        fx, fy = fx * fx * (3 - 2 * fx), fy * fy * (3 - 2 * fy)
        top = self.point(ix, iy) * (1 - fx) + self.point(ix + 1, iy) * fx
        bottom = self.point(ix, iy + 1) * (1 - fx) + self.point(ix + 1, iy + 1) * fx
        return top * (1 - fy) + bottom * fy


def age_paper(width, height):
    """
    How bright every pixel of the old paper of the book is (1 is the same). It's calm in the middle of the pages, where the texts are, and darker and
    rougher at their edges, also where both pages meet
    """
    large, medium, ragged, fine = Noise(46, 1), Noise(15, 2), Noise(7, 3), Noise(3, 4)
    age = []

    for y in range(height):
        row = []
        for x in range(width):
            edge = min(x - COVER, width - 1 - COVER - x, y - COVER, height - 1 - COVER - y, abs(x - width / 2))
            edge += (ragged.at(x, y) - 0.5) * 16 + (fine.at(x, y) - 0.5) * 6
            # Few steps with ragged borders, like the patches of the blocks. More steps would look like a gradient
            stain = large.at(x, y) * 0.6 + medium.at(x, y) * 0.4 + (ragged.at(x, y) - 0.5) * 0.16 + (fine.at(x, y) - 0.5) * 0.12
            value = 1 + max(-2, min(1, round((stain - 0.52) * 6))) * 0.028
            value -= 0.17 if edge < 3 else 0.115 if edge < 8 else 0.065 if edge < 16 else 0.03 if edge < 28 else 0
            row.append(value)
        age.append(row)

    # Short fibers, along the page
    fibers = random.Random(5)
    for _ in range(width * height // 420):
        x, y, change = fibers.randrange(width - 6), fibers.randrange(height), fibers.choice([-0.05, -0.035, 0.035])
        for i in range(fibers.randrange(2, 6)):
            age[y][x + i] += change
    return age


def stretch(image):
    """Grows a picture that stretches: its borders are kept, and its middle, which has a single color, becomes a whole tile"""
    size = BORDER * 2 + TILE
    source = [i if i < BORDER else BORDER if i < BORDER + TILE else i - size + image.width for i in range(size)]
    result = Image.new("RGBA", (size, size))

    for y in range(size):
        for x in range(size):
            result.putpixel((x, y), image.getpixel((source[x], source[y])))
    return result


def paint(name, theme):
    image = Image.open(os.path.join(FLAT, theme, name + ".png")).convert("RGBA")

    if name in STRETCHING:
        image = stretch(image)

    width, height = image.size
    offset = BORDER if name in STRETCHING else 0
    age = age_paper(width, height) if name == "book" else None
    materials = (MATERIALS[theme]["slots"] if name in SLOTS else []) + MATERIALS[theme]["all"]
    grains = {m.block: load_grain(m.block) for m in materials}
    missing = set()
    painted = []

    for y in range(height):
        for x in range(width):
            pixel = image.getpixel((x, y))
            material = next((m for m in materials if pixel[:3] in m.colors), None)

            if pixel[3] == 0 or material is None:
                if pixel[3] != 0:
                    missing.add("%02X%02X%02X" % pixel[:3])
                painted.append(pixel)
                continue

            color, strength = material.colors[pixel[:3]]
            gx, gy = (x - offset) % TILE, (y - offset) % TILE

            # The wood of the textures goes up. It only does here in the sides of the cover
            if material.wood and not (name == "book" and (x < COVER or x >= width - COVER)):
                gx, gy = gy, gx

            grain = grains[material.block][gy][gx]
            light = age[y][x] if age and material.paper else 1
            painted.append(tuple(max(0, min(255, round((c + g * strength) * light))) for c, g in zip(color, grain)) + (pixel[3],))

    if missing:
        print(f"  {name}: colors without a material, left as they are: {' '.join(sorted(missing))}")

    result = Image.new("RGBA", image.size)
    result.putdata(painted)
    return result


def main():
    themes = sys.argv[1:2] or list(MATERIALS)

    if len(sys.argv) > 3 or themes[0] not in MATERIALS:
        sys.exit(f"Usage: ui_grain.py [{'|'.join(MATERIALS)}] [output folder]")

    for theme in themes:
        output = sys.argv[2] if len(sys.argv) == 3 else os.path.join(THEMES, theme)
        files = sorted(f for f in os.listdir(os.path.join(FLAT, theme)) if f.endswith(".png"))
        os.makedirs(output, exist_ok=True)
        print(f"{theme}: {len(files)} pictures")

        for file in files:
            paint(file[:-4], theme).save(os.path.join(output, file))


if __name__ == "__main__":
    main()
