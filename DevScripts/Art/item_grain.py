"""
Gives the textures of held items, and of the torch on walls, the surface of the game's blocks (see SOPs/add_new_item.md, Held Model).

    python DevScripts/Art/item_grain.py                      every texture, into Assets/Resources
    python DevScripts/Art/item_grain.py <folder>             every texture into another folder, to look at them first

The details are drawn in the flat textures of DevScripts/Art/item_flat, which are never written. To change a detail, draw over the flat one.
Every color of a flat texture belongs to a material of its item (ITEMS), which has a new base color and the grain of a block's texture. The alpha is never
changed: it marks the metal that the item can color (0) and everything else (255).
"""
import os
import sys

from PIL import Image

from ui_grain import Material, Noise, ROOT, TILE, load_grain

FLAT = os.path.join(ROOT, "DevScripts", "Art", "item_flat")
RESOURCES = os.path.join(ROOT, "Assets", "Resources")
# Folder of the flat textures: folder of the game's, inside Resources
FOLDERS = {
    "ItemModels": os.path.join("ItemModels", "Textures"),
    "Voxels": os.path.join("Voxels", "Objects"),
}
METAL_HUE = 0.45    # The metal stays almost gray, so the item's _Color gives it the right color


class ItemMaterial(Material):
    """
    The same as in ui_grain.py (old and new color, block, grain, colors), and:
    turned      The grain is turned by 90 degrees. The length of blades and handles goes down the texture, and the streaks of Stone go across it
    wear        How much darker and lighter its patches of wear are. 0 has none
    hue         How much of the block's own colors the grain has. 0 is a gray grain
    """
    def __init__(self, old, new, block, grain, colors, turned=False, wear=0, hue=1):
        super().__init__(old, new, block, grain, colors, wood=turned)
        self.wear, self.hue = wear, hue


def metal(old, new, grain, colors, turned=False, wear=0):
    return ItemMaterial(old, new, "BASE_Stone", grain, colors, turned, wear, METAL_HUE)


# Between bright and worn steel. The edge is the lightest part
SWORD = [
    metal("CBCBCB", "BAB7B8", 0.75, "CBCBCB CECECE C2C2C2 B6B6B6", turned=True, wear=0.022),
    metal("D8D8D8", "D1CECF", 0.38, "D8D8D8", turned=True),
    metal("8C8C8C", "838082", 0.65, "8C8C8C 838383 868686 6B6B6B 616161 595959 585858 575757", wear=0.02),
    ItemMaterial("262626", "2B2725", "BASE_Gravel", 0.55, "262626 0E0E0E 313131"),
]
# Bright steel, on a brown handle
PICKAXE = [
    metal("CBCBCB", "CBC9CA", 0.55, "CBCBCB C4C4C4 C2C2C2 BABABA B1B1B1 ADADAD"),
    ItemMaterial("46241B", "4C3529", "BASE_Wood_Log_Side", 0.55, "46241B"),
    ItemMaterial("552F25", "594032", "BASE_Wood_Log_Side", 0.55, "552F25"),
    ItemMaterial("61392E", "664B3B", "BASE_Wood_Log_Side", 0.55, "61392E"),
    ItemMaterial("431C12", "443026", "BASE_Wood_Log_Side", 0.55, "431C12"),
    ItemMaterial("3A211B", "352A25", "BASE_Gravel", 0.55, "3A211B 23130F"),
]
# Wood, collar of old gold, bands and wall plate, coal and embers
TORCH = [
    ItemMaterial("684F36", "60503F", "BASE_Wood_Log_Side", 0.55, "543F2D 684F36 745A36"),
    ItemMaterial("B39C5E", "A28C52", "BASE_Moonstone", 0.55, "836A44 9D854E 8D7344 957D4E B9A15E BAAD7E"),
    metal("767176", "767274", 0.9, "767176 877E7E 8E8679 48453F", wear=0.04),
    ItemMaterial("202130", "27262A", "BASE_Gabbro", 0.8, "202130", hue=0.25),
    ItemMaterial("C7453A", "C04A3C", "BASE_Hell_Marble", 0.15, "C7453A A53537 EA7C3F"),
]

ITEMS = {
    "ItemModels/BASE_Bastard_Sword": SWORD,
    "ItemModels/BASE_Pickaxe": PICKAXE,
    "ItemModels/BASE_Torch": TORCH,
    "Voxels/BASE_Torch": TORCH,
}


def paint(item):
    materials = ITEMS[item]
    image = Image.open(os.path.join(FLAT, item + ".png")).convert("RGBA")
    grains = {m.block: load_grain(m.block) for m in materials}
    large, small = Noise(5, 7), Noise(2, 9)
    missing = set()

    for y in range(image.height):
        for x in range(image.width):
            pixel = image.getpixel((x, y))
            material = next((m for m in materials if pixel[:3] in m.colors), None)

            if material is None:
                missing.add("%02X%02X%02X" % pixel[:3])
                continue

            color, strength = material.colors[pixel[:3]]
            gx, gy = x % TILE, y % TILE

            if material.wood:
                gx, gy = gy, gx

            grain = grains[material.block][gy][gx]
            gray = sum(grain) / 3
            # Few steps with ragged borders, like the patches of the blocks
            patch = large.at(x, y) * 0.7 + small.at(x, y) * 0.3
            light = 1 + max(-2, min(1, round((patch - 0.55) * 6))) * material.wear
            painted = [(c + (gray + (g - gray) * material.hue) * strength) * light for c, g in zip(color, grain)]
            image.putpixel((x, y), tuple(max(0, min(255, round(p))) for p in painted) + (pixel[3],))

    if missing:
        print(f"  {item}: colors without a material, left as they are: {' '.join(sorted(missing))}")
    return image


def main():
    if len(sys.argv) > 2:
        sys.exit("Usage: item_grain.py [output folder]")

    output = sys.argv[1] if len(sys.argv) == 2 else RESOURCES

    for item in ITEMS:
        folder, name = item.split("/")
        path = os.path.join(output, FOLDERS[folder], name + ".png")
        os.makedirs(os.path.dirname(path), exist_ok=True)
        paint(item).save(path)
        print(item)


if __name__ == "__main__":
    main()
