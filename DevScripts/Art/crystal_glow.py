"""
Makes the Aura Crystals glow (see Game Details/Chunk_Renderer.md, Solid Objects).

    python DevScripts/Art/crystal_glow.py                    every crystal, into Assets/Resources
    python DevScripts/Art/crystal_glow.py <folder>           every crystal into another folder, to look at them first

Writes the glow into the alpha of the -PBR texture of each crystal: 255 doesn't glow and 0 glows the most. Red, green and blue are never changed.
The lighter a pixel of the crystal's texture is, the more it glows, so run this again after drawing over one of them.
The brightness of every crystal at once is VOXEL_GLOW_INTENSITY, in ShaderLoader.cs.
"""
import os
import sys

from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
OBJECTS = os.path.join(ROOT, "Assets", "Resources", "Voxels", "Objects")

# How much each crystal glows, from 0 (nothing) to 1. The glow has the crystal's own color, so light crystals need less to look as bright as dark ones
STRENGTH = {
    "BASE_AquaCrystal": 1.0,
    "BASE_CastusCrystal": 0.7,
    "BASE_IgnisCrystal": 1.0,
    "BASE_MagiaCrystal": 0.85,
    "BASE_RuinaCrystal": 1.0,       # Dark gray: the faintest one, even at the most
    "BASE_SolumCrystal": 0.65,
    "BASE_VentusCrystal": 0.65,
}
DARKEST = 0.35      # Glow of the darkest pixel of a crystal, compared to its lightest one


def brightness(pixel):
    return 0.2126 * pixel[0] + 0.7152 * pixel[1] + 0.0722 * pixel[2]


def glow_alpha(albedo, strength):
    """The alpha of the -PBR texture, made from the texture of the crystal"""
    width, height = albedo.size
    values = [[brightness(albedo.getpixel((x, y))) for x in range(width)] for y in range(height)]
    low = min(min(row) for row in values)
    high = max(max(row) for row in values)
    alpha = Image.new("L", albedo.size)

    for y in range(height):
        for x in range(width):
            light = (values[y][x] - low) / (high - low) if high > low else 1
            glow = strength * (DARKEST + (1 - DARKEST) * light)
            alpha.putpixel((x, y), round(255 * (1 - glow)))

    return alpha


def main():
    output = sys.argv[1] if len(sys.argv) > 1 else OBJECTS
    os.makedirs(output, exist_ok=True)

    for name, strength in STRENGTH.items():
        albedo = Image.open(os.path.join(OBJECTS, name + ".png")).convert("RGB")
        pbr = Image.open(os.path.join(OBJECTS, name + "-PBR.png")).convert("RGB")

        if albedo.size != pbr.size:
            sys.exit(f"{name}: the texture is {albedo.size} and its -PBR is {pbr.size}. They must have the same size")

        pbr.putalpha(glow_alpha(albedo, strength))
        pbr.save(os.path.join(output, name + "-PBR.png"))
        print(f"{name}: alpha from {pbr.getchannel('A').getextrema()[0]} to {pbr.getchannel('A').getextrema()[1]}")


if __name__ == "__main__":
    main()
