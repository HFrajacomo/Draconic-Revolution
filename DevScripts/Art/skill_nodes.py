"""
Draws the nodes of the skill trees (Assets/Resources/UI/Skills/Nodes): the frames of passive (circle) and active (square) nodes and what's behind their icons.
They are the same for every skill and in every UI theme. 44x44 pixels, shown at 2x, and at 4x on the page that describes a node.

    python DevScripts/Art/skill_nodes.py [output folder]
"""
import os
import sys

import numpy as np
from PIL import Image, ImageDraw

FOLDER = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "Assets", "Resources", "UI", "Skills", "Nodes")
SIZE = 44
SMOOTH = 8

# Outline, then from the darkest to the lightest part of the ring
RAMPS = {
    "reached": ("3D2A12", "75572E", "9A7B3F", "BC9C52", "FBE68C"),
    "next": ("5E3512", "D08A2C", "FFC94A", "FFE987", "FFFFFF"),
    "locked": ("16151B", "35333C", "4A4852", "625F69", "86838E"),
}
# How much light a part of the ring needs for each color after the outline
LIGHTS = (-9, -0.35, 0.2, 0.62)


def color(text):
    return tuple(int(text[i:i + 2], 16) for i in (0, 2, 4))


def shape(name, inset):
    image = Image.new("L", (SIZE * SMOOTH, SIZE * SMOOTH))
    box = (inset * SMOOTH, inset * SMOOTH, (SIZE - inset) * SMOOTH - 1, (SIZE - inset) * SMOOTH - 1)
    draw = ImageDraw.Draw(image)
    (draw.ellipse if name == "circle" else draw.rectangle)(box, fill=255)
    return np.array(image.resize((SIZE, SIZE), Image.BOX)) > 127


def frame(name, ramp):
    pixels = np.zeros((SIZE, SIZE, 4), "uint8")
    y, x = np.mgrid[0:SIZE, 0:SIZE]
    middle = (SIZE - 1) / 2
    grain = np.random.RandomState(3).rand(SIZE, SIZE) - 0.5
    light = ((middle - x) * 0.52 + (middle - y) * 0.62) / (SIZE / 2) + grain * 0.16
    band = shape(name, 1) & ~shape(name, 3.8)

    pixels[shape(name, 0) & ~shape(name, 4.8)] = (*color(ramp[0]), 255)
    for least, tone in zip(LIGHTS, ramp[1:]):
        pixels[band & (light > least)] = (*color(tone), 255)
    return Image.fromarray(pixels, "RGBA")


def main():
    folder = sys.argv[1] if len(sys.argv) > 1 else FOLDER
    os.makedirs(folder, exist_ok=True)

    for name in ("circle", "square"):
        # White, so the UI gives it a color of the theme
        back = np.zeros((SIZE, SIZE, 4), "uint8")
        back[shape(name, 2)] = 255
        Image.fromarray(back, "RGBA").save(os.path.join(folder, name + "_back.png"))
        for state, ramp in RAMPS.items():
            frame(name, ramp).save(os.path.join(folder, f"{name}_{state}.png"))


if __name__ == "__main__":
    main()
