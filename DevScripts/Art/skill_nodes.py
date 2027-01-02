"""
Draws the nodes of the skill trees (Assets/Resources/UI/Skills/Nodes): the frames of passive (circle) and active (square) nodes, and of Prodigies (star), and
what's behind their icons. They are the same for every skill and in every UI theme. 44x44 pixels (stars are 50x50), shown at 2x, and at 4x on the page that
describes a node.
Also the icons of the Prodigies (Assets/Resources/UI/Skills/Prodigies), 20x20 pixels: what fits in the middle of a star. They're written below as text.

    python DevScripts/Art/skill_nodes.py [output folder]
"""
import os
import sys

import numpy as np
from PIL import Image, ImageDraw

FOLDER = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "Assets", "Resources", "UI", "Skills", "Nodes")
PRODIGY_FOLDER = os.path.join(FOLDER, "..", "Prodigies")
SIZE = 44
STAR_SIZE = 50
STAR_INNER = 0.6  # Distance from the middle to the inner corners, from the one to the points. Higher is a fatter star, with more room for the icon
SMOOTH = 8

# Outline, then from the darkest to the lightest part of the ring
RAMPS = {
    "reached": ("3D2A12", "75572E", "9A7B3F", "BC9C52", "FBE68C"),
    "next": ("5E3512", "D08A2C", "FFC94A", "FFE987", "FFFFFF"),
    "locked": ("16151B", "35333C", "4A4852", "625F69", "86838E"),
}
# How much light a part of the ring needs for each color after the outline
LIGHTS = (-9, -0.35, 0.2, 0.62)


# Every character is a color, and a dot is nothing
ICON_COLORS = {
    "o": "14202E", "a": "2B4C73", "b": "4580B4", "c": "7FBFE0", "d": "CDEFF9", "w": "FFFFFF",
    "k": "1E1A1C", "h": "6B4526", "i": "9C6A3A", "m": "7C8594", "n": "B4BECB", "l": "E8EEF4",
    "r": "3C3A42", "s": "5D5A66", "t": "84808E", "u": "ABA7B4",
}
ICONS = {
    # A breastplate covered in ice
    "deep_armor": """
....................
....................
...ooo........ooo...
..ocbboo....oobbco..
..ocbbbaooooabbbco..
..obbbbbaaaabbbbbo..
..oabbbbbwwbbbbbao..
...oabbcbwwbcbbao...
....obcbcwwcbcbo....
....obbccddccbbo....
....obwwddddwwbo....
....obbccddccbbo....
....oacbcwwcbcao....
....oabcbwwbcbao....
.....oabbwwbbao.....
.....oaabbbbaao.....
......oaaaaaao......
.......oooooo.......
....................
....................
""",
    # A pickaxe over three connected blocks
    "serial_mining": """
....................
.....kkkkkk.........
....knnlllnkk.......
.....kkmnnnlnk......
.......kkmnnlnk.....
........khkmnnk.....
.......khik.kmnk....
......khik..kmnk....
.....khik....kmk....
....khik.....kkk....
...khik.............
...kkk.kkkkk........
.kkkkkkutttskkkkkk..
.kuttskttssktuttsk..
.ktssrktssrkttssrk..
.ktssrkssrrktsssrk..
.kssrrkkkkkkssrrrk..
.kkkkkk....kkkkkkk..
....................
....................
""",
}


def color(text):
    return tuple(int(text[i:i + 2], 16) for i in (0, 2, 4))


def size_of(name):
    return STAR_SIZE if name == "star" else SIZE


def star(size, inset):
    """The corners of a 5-point star whose sides are all inset pixels inside the full one"""
    outer = size / 2 / np.cos(np.radians(18))
    inner = outer * STAR_INNER
    # From the middle to a side, which goes from a point to an inner corner
    a, b = np.array([0, outer]), np.array([inner * np.sin(np.radians(36)), inner * np.cos(np.radians(36))])
    side = abs(a[0] * b[1] - a[1] * b[0]) / np.hypot(*(a - b))
    scale = 1 - inset / side
    # The points reach less above and below the middle than the sides of the picture, so the star is centered by its height
    middle = (size / 2, size / 2 + (outer - outer * np.cos(np.radians(36))) / 2)
    corners = []
    for i in range(10):
        radius = (outer if i % 2 == 0 else inner) * scale
        angle = np.radians(36 * i)
        corners.append(((middle[0] + radius * np.sin(angle)) * SMOOTH, (middle[1] - radius * np.cos(angle)) * SMOOTH))
    return corners


def shape(name, inset):
    size = size_of(name)
    image = Image.new("L", (size * SMOOTH, size * SMOOTH))
    box = (inset * SMOOTH, inset * SMOOTH, (size - inset) * SMOOTH - 1, (size - inset) * SMOOTH - 1)
    draw = ImageDraw.Draw(image)
    if name == "star":
        draw.polygon(star(size, inset), fill=255)
    else:
        (draw.ellipse if name == "circle" else draw.rectangle)(box, fill=255)
    return np.array(image.resize((size, size), Image.BOX)) > 127


def frame(name, ramp):
    size = size_of(name)
    pixels = np.zeros((size, size, 4), "uint8")
    y, x = np.mgrid[0:size, 0:size]
    middle = (size - 1) / 2
    grain = np.random.RandomState(3).rand(size, size) - 0.5
    light = ((middle - x) * 0.52 + (middle - y) * 0.62) / (size / 2) + grain * 0.16
    band = shape(name, 1) & ~shape(name, 3.8)

    pixels[shape(name, 0) & ~shape(name, 4.8)] = (*color(ramp[0]), 255)
    for least, tone in zip(LIGHTS, ramp[1:]):
        pixels[band & (light > least)] = (*color(tone), 255)
    return Image.fromarray(pixels, "RGBA")


def icon(text):
    rows = text.split()
    pixels = np.zeros((len(rows), len(rows[0]), 4), "uint8")
    for y, row in enumerate(rows):
        assert len(row) == len(rows), (y, len(row))
        for x, key in enumerate(row):
            if key != ".":
                pixels[y, x] = (*color(ICON_COLORS[key]), 255)
    return Image.fromarray(pixels, "RGBA")


def main():
    folder = sys.argv[1] if len(sys.argv) > 1 else FOLDER
    prodigy_folder = os.path.join(folder, "Prodigies") if len(sys.argv) > 1 else PRODIGY_FOLDER
    os.makedirs(folder, exist_ok=True)
    os.makedirs(prodigy_folder, exist_ok=True)

    for name, text in ICONS.items():
        icon(text).save(os.path.join(prodigy_folder, name + ".png"))

    for name in ("circle", "square", "star"):
        # White, so the UI gives it a color of the theme
        back = np.zeros((size_of(name), size_of(name), 4), "uint8")
        back[shape(name, 2)] = 255
        Image.fromarray(back, "RGBA").save(os.path.join(folder, name + "_back.png"))
        for state, ramp in RAMPS.items():
            frame(name, ramp).save(os.path.join(folder, f"{name}_{state}.png"))


if __name__ == "__main__":
    main()
