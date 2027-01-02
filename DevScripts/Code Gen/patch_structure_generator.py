"""
Generates the irregular Dirt and Gravel patch structures (Assets/Resources/World Generation/Structures/Standalone/).

Each patch is a solid core of the given size with a ragged fringe of the same block around it, so it isn't a box:
    - Box: the core plus 1 voxel on every side
    - Fringe: voxels that touch a face of the core are filled by chance. Edges and corners of the box never are, so the shape stays round
    - Some corner voxels of the core are cut away, so the core isn't a clean box either

Every patch has its own fixed seed, so running this again gives the same files. Change a seed to get another shape.
The structures still need to be registered in STRUCTURE_LIST.txt and spawned by a group in STRUCTUREGROUPS.json.

Usage: python "DevScripts/Code Gen/patch_structure_generator.py" [--preview]
    --preview: only prints the layers, without writing the files
"""
import json
import os
import random
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
BLOCKS_DIR = os.path.join(ROOT, "Assets", "Resources", "Voxels", "Blocks")
OUTPUT_DIR = os.path.join(ROOT, "Assets", "Resources", "World Generation", "Structures", "Standalone")

# Blocks that the structure compression writes as (code, count) runs. Any other block is written once per voxel
# Must match Compression.structureArray
STRUCTURE_PALETTE = ["BASE_Air", "BASE_Grass", "BASE_Dirt", "BASE_Stone", "BASE_Iron_Ore_Block", "BASE_Water", "BASE_Leaves",
                     "BASE_Coal_Ore_Block", "BASE_Copper_Ore_Block", "BASE_Tin_Ore_Block", "BASE_Aluminium_Ore_Block",
                     "BASE_Magnetite_Ore_Block", "BASE_Emerium_Ore_Block", "BASE_Gold_Ore_Block", "BASE_Cobalt_Ore_Block", "BASE_Ardite_Ore_Block", "BASE_Grandium_Ore_Block",
                     "BASE_Steonyx_Ore_Block", "BASE_Gravel", "BASE_Bone", "BASE_Pine_Leaves", "BASE_Silverwood_Leaves",
                     "BASE_Beach_Log", "BASE_Beach_Leaves", "BASE_Desert_Log", "BASE_Desert_Leaves"]

SIDE_CHANCE = 0.6       # Chance of a fringe voxel on the sides of the core
CAP_CHANCE = 0.45       # Chance of a fringe voxel over and under the core
CORNER_CUT_CHANCE = 0.5 # Chance of cutting away a corner voxel of the core

DIRT_OVERWRITE = ["BASE_Stone", "BASE_Gabbro", "BASE_Limestone", "BASE_Grass"]
GRAVEL_OVERWRITE = ["BASE_Stone", "BASE_Gabbro", "BASE_Limestone", "BASE_Dirt"]

# name, block, core size (x, y, z), overwritten blocks, seed
PATCHES = [
    ("BASE_DirtPatchTall", "BASE_Dirt", (2, 4, 2), DIRT_OVERWRITE, 1101),
    ("BASE_DirtPatchLarge", "BASE_Dirt", (3, 3, 5), DIRT_OVERWRITE, 1102),
    ("BASE_DirtPatchFlat", "BASE_Dirt", (4, 1, 2), DIRT_OVERWRITE, 1103),
    ("BASE_GravelPatchTall", "BASE_Gravel", (2, 4, 2), GRAVEL_OVERWRITE, 2101),
    ("BASE_GravelPatchLarge", "BASE_Gravel", (3, 3, 5), GRAVEL_OVERWRITE, 2102),
    ("BASE_GravelPatchFlat", "BASE_Gravel", (4, 1, 2), GRAVEL_OVERWRITE, 2103),
]


# Block IDs are the positions of the BLOCK_LIST entries that have a JSON (see VoxelLoader.LoadVoxels)
def load_block_ids():
    ids = {}

    with open(os.path.join(BLOCKS_DIR, "BLOCK_LIST.txt"), encoding="utf-8-sig") as file:
        for line in file.read().replace("\r", "").split("\n"):
            if len(line) == 0 or line[0] == "#" or line[0] == " ":
                continue
            if os.path.isfile(os.path.join(BLOCKS_DIR, line + ".json")):
                ids[line] = len(ids)

    return ids


# Voxels indexed by [x][y][z]: True where the block is
def build_shape(core, seed):
    rng = random.Random(seed)
    cx, cy, cz = core
    sx, sy, sz = cx+2, cy+2, cz+2
    voxels = [[[False]*sz for _ in range(sy)] for _ in range(sx)]

    def in_core(x, y, z):
        return 1 <= x <= cx and 1 <= y <= cy and 1 <= z <= cz

    for x in range(sx):
        for y in range(sy):
            for z in range(sz):
                if in_core(x, y, z):
                    voxels[x][y][z] = True
                    continue

                outside = (x < 1 or x > cx) + (y < 1 or y > cy) + (z < 1 or z > cz)

                # Only voxels that touch a face of the core, never the edges or corners of the box
                if outside != 1:
                    continue

                chance = CAP_CHANCE if (y < 1 or y > cy) else SIDE_CHANCE
                voxels[x][y][z] = rng.random() < chance

    # Corners of the core. On thin cores the corners touch each other, and two cut corners that touch would cut a whole row
    corners = sorted({(x, y, z) for x in (1, cx) for y in (1, cy) for z in (1, cz)})
    cut = set()

    for corner in corners:
        if sum(size >= 2 for size in core) < 2:
            break
        if any(sum(abs(a-b) for a, b in zip(corner, other)) == 1 for other in cut):
            continue
        if rng.random() < CORNER_CUT_CHANCE:
            cut.add(corner)
            voxels[corner[0]][corner[1]][corner[2]] = False

    # Fringe voxels that only touched a cut corner would float apart from the patch
    for x in range(sx):
        for y in range(sy):
            for z in range(sz):
                if not voxels[x][y][z] or in_core(x, y, z):
                    continue

                touches = False
                for dx, dy, dz in ((1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1)):
                    nx, ny, nz = x+dx, y+dy, z+dz
                    if 0 <= nx < sx and 0 <= ny < sy and 0 <= nz < sz and in_core(nx, ny, nz) and voxels[nx][ny][nz]:
                        touches = True

                if not touches:
                    voxels[x][y][z] = False

    return voxels


def encode_blocks(voxels, block_id, palette_ids):
    sx, sy, sz = len(voxels), len(voxels[0]), len(voxels[0][0])
    sequence = []

    # Same order DecompressStructJob reads them in: Y, then X, then Z
    for y in range(sy):
        for x in range(sx):
            for z in range(sz):
                sequence.append(block_id if voxels[x][y][z] else 0)

    output = []
    i = 0

    while i < len(sequence):
        code = sequence[i]

        if code not in palette_ids:
            output.append(code)
            i += 1
            continue

        count = 1
        while i+count < len(sequence) and sequence[i+count] == code and count < 65535:
            count += 1

        output += [code, count]
        i += count

    return output


def preview(name, voxels, char):
    sx, sy, sz = len(voxels), len(voxels[0]), len(voxels[0][0])
    print(f"{name} ({sx}x{sy}x{sz}), layers from the bottom up, X down and Z across:")

    for y in range(sy):
        print(f"  y={y}")
        for x in range(sx):
            print("    " + "".join(char if voxels[x][y][z] else "." for z in range(sz)))
    print()


def to_json(name, voxels, block_id, palette_ids, overwrite):
    sx, sy, sz = len(voxels), len(voxels[0]), len(voxels[0][0])
    total = sx*sy*sz

    lines = [
        "{",
        f"\t\"name\": \"{name}\",",
        f"\t\"blockdata_raw\": [{','.join(str(v) for v in encode_blocks(voxels, block_id, palette_ids))}],",
        f"\t\"hpdata_raw\": [0,{total}],",
        f"\t\"statedata_raw\": [0,{total}],",
        f"\t\"sizeX\": {sx},",
        f"\t\"sizeY\": {sy},",
        f"\t\"sizeZ\": {sz},",
        "\t\"offsetX\": 0,",
        "\t\"offsetZ\": 0,",
        "\t\"considerAir\": false,",
        "\t\"needsBase\": false,",
        "\t\"randomStates\": false,",
        "\t\"crossLayer\": false,",
        "\t\"belowGround\": true,",
        "\t\"type\": 2,",
        f"\t\"overwriteBlocks\": [{', '.join(json.dumps(b) for b in overwrite)}]",
        "}",
        "",
    ]

    return "\n".join(lines)


def main():
    only_preview = "--preview" in sys.argv
    ids = load_block_ids()
    palette_ids = {ids[name] for name in STRUCTURE_PALETTE}

    assert ids["BASE_Air"] == 0, "BASE_Air must be the block 0"

    for name, block, core, overwrite, seed in PATCHES:
        for b in overwrite:
            assert b in ids, f"{name}: {b} isn't registered in BLOCK_LIST"

        voxels = build_shape(core, seed)
        preview(name, voxels, "D" if block == "BASE_Dirt" else "G")

        if only_preview:
            continue

        with open(os.path.join(OUTPUT_DIR, name + ".json"), "w", encoding="utf-8", newline="\n") as file:
            file.write(to_json(name, voxels, ids[block], palette_ids, overwrite))


if __name__ == "__main__":
    main()
