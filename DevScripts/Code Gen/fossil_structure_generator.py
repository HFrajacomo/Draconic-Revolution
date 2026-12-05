"""
Generates the huge fish and ray fossils of the BASE_Greater_Bone_Formation group (Assets/Resources/World Generation/Structures/Standalone/).

Every fossil is drawn out of BASE_Bone with lines and curves, in free coordinates (X along the body, Y up, Z across), and then cropped
to the bones, so the lowest bone layer is the bottom of the structure. There's no randomness, so running this again gives the same files.
Each fossil is checked before it's written:
    - its size is within MIN_SIZE and MAX_SIZE (X, Y, Z)
    - its bones are one piece (26-connected), so no voxel floats apart
    - its encoded blocks decode back to the same voxels

The structures still need to be registered in STRUCTURE_LIST.txt and spawned by a group in STRUCTUREGROUPS.json.

Usage: python "DevScripts/Code Gen/fossil_structure_generator.py" [--preview]
    --preview: only prints the layers, without writing the files
"""
import math
import os
import sys

sys.dont_write_bytecode = True
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import patch_structure_generator as patches

MIN_SIZE = (12, 8, 12)      # X, Y, Z
MAX_SIZE = (21, 14, 21)
BONE = "BASE_Bone"


def r(value):
    return int(math.floor(value + 0.5))


# A set of bone voxels in free coordinates. Every drawing tool gives 26-connected voxels
class Grid:
    def __init__(self):
        self.voxels = set()

    def set(self, x, y, z):
        self.voxels.add((r(x), r(y), r(z)))

    # Steps of at most one voxel on every axis, so the line has no gaps
    def line(self, a, b):
        steps = max(1, int(math.ceil(max(abs(b[i] - a[i]) for i in range(3)))))

        for i in range(steps + 1):
            t = i / steps
            self.set(*(a[k] + (b[k] - a[k]) * t for k in range(3)))

    def polyline(self, points):
        for a, b in zip(points, points[1:]):
            self.line(a, b)

    # f(t) for t from 0 to 1
    def curve(self, f, samples=64):
        self.polyline([f(i / samples) for i in range(samples + 1)])

    def circle(self, center, radius, axis_u, axis_v, samples=24):
        self.curve(lambda t: add(center, scale(axis_u, radius * math.cos(2 * math.pi * t)), scale(axis_v, radius * math.sin(2 * math.pi * t))), samples)

    # Mirrors every voxel to the other side of Z, for symmetric bodies drawn on one side (z and width-1-z)
    def mirror_z(self, width):
        self.voxels |= {(x, y, width - 1 - z) for x, y, z in self.voxels}


def add(*vectors):
    return tuple(sum(v[i] for v in vectors) for i in range(3))


def scale(v, s):
    return tuple(c * s for c in v)


def normalize(v):
    length = math.sqrt(sum(c * c for c in v))
    return tuple(c / length for c in v)


UP = (0.0, 1.0, 0.0)


# Horizontal tangent and its outward normal (to the right of the tangent) of a path at t
def horizontal_frame(path, t):
    a, b = path(max(0.0, t - 0.01)), path(min(1.0, t + 0.01))
    tangent = normalize((b[0] - a[0], 0.0, b[2] - a[2]))
    normal = (tangent[2], 0.0, -tangent[0])
    return tangent, normal


'''
Fossils
'''

# Rounded diamond disc with fin rays, wingtips curving up and a whip tail arching up with a barb
def stingray():
    g = Grid()
    cz = 7
    length = 14

    def half_width(x):
        return 7.0 * math.sin(math.pi * (x + 0.5) / length) ** 0.8

    def lift(dz):
        return 4.6 * (abs(dz) / 7.0) ** 2

    # Rim of the disc, closed at the snout and at the back
    for side in (-1, 1):
        g.polyline([(x, lift(half_width(x)), cz + side * half_width(x)) for x in range(length)])
    for x in (0, length - 1):
        w = half_width(x)
        g.line((x, lift(w), cz - w), (x, lift(w), cz + w))

    # Fin rays, following the curve of the wings
    for x in range(1, length - 1, 2):
        w = half_width(x)
        for side in (-1, 1):
            g.curve(lambda t, x=x, w=w, side=side: (x, lift(t * w), cz + side * t * w), 16)

    # Spine with vertebra knobs, eye sockets and pelvic fins
    g.line((0, 1, cz), (length - 1, 1, cz))
    for x in range(2, length - 1, 2):
        g.set(x, 2, cz)
    g.set(3, 1, cz - 2)
    g.set(3, 1, cz + 2)
    g.line((12, 1, cz), (14, 0, cz - 3))
    g.line((12, 1, cz), (14, 0, cz + 3))

    # Tail, arching up, with the barb pointing back
    tail = lambda t: (13 + 7 * t, 1 + 6 * t ** 1.6, cz)
    g.curve(tail)
    barb = tail(0.45)
    g.line(barb, (barb[0] + 2.5, barb[1] + 2.2, cz + 1))

    return g


# Wide triangular wings, banking so one wingtip rises high, with horn-like head fins and a short tail
def manta():
    g = Grid()
    cz = 10

    def y_at(z):
        return 4 + 0.4 * (z - cz)

    def p(x, z):
        return (x, y_at(z), z)

    for side in (-1, 1):
        leading = lambda t, side=side: p(3 + 5 * t ** 1.5, cz + side * (1 + 9 * t))
        trailing = lambda t, side=side: p(8 + 4 * t ** 0.7, cz + side * (10 - 9 * t))
        g.curve(leading)
        g.curve(trailing)

        # Wing rays from the body to the edges of the wing, all on the plane of the wing
        rays = 7
        for k in range(1, rays):
            s = k / rays
            outer = leading(2 * s) if s < 0.5 else trailing(2 * s - 1)
            g.line(p(3 + 9 * s, cz + side), outer)

        # Body sides and head fins
        g.line(p(2, cz + side), p(12, cz + side))
        g.line(p(2, cz + 2 * side), (0, y_at(cz + 2 * side) + 1, cz + 3 * side))

    # Spine with vertebra knobs and the tail
    g.line(p(1, cz), p(13, cz))
    for x in range(2, 13, 2):
        g.set(x, y_at(cz) + 1, cz)
    g.line(p(13, cz), (15, y_at(cz) - 1, cz))

    return g


# Upright fish with an open-jawed skull, rib cage, dorsal spines, splayed pectoral fins and a forked tail. Drawn on one side and mirrored
def fish():
    g = Grid()
    width = 12
    c = 5

    def ys(x):
        return 6 + 0.7 * math.sin(math.pi * (x - 4) / 11)

    # Spine, two voxels wide once mirrored
    g.curve(lambda t: (4 + 12 * t, ys(4 + 12 * t), c))

    # Skull: back plate, cranium and open jaws, on the middle and on the side plates
    upper_jaw = lambda x: 7 + 0.25 * (4 - x)
    lower_jaw = lambda x: 5 - 0.75 * (4 - x)

    for z in (c, c - 2):
        g.polyline([(4, 4, z), (4, 10, z), (1, 10, z), (0, 9, z), (0, upper_jaw(0), z), (4, upper_jaw(4), z)])
        g.line((4, lower_jaw(4), z), (0, lower_jaw(0), z))

        # Teeth
        for x in (1, 2, 3):
            g.line((x, upper_jaw(x), z), (x, upper_jaw(x) - 1, z))
            g.line((x, lower_jaw(x), z), (x, lower_jaw(x) + 1, z))

    for corner in ((4, 10), (4, 4), (0, 9), (0, lower_jaw(0))):
        g.line((corner[0], corner[1], c), (corner[0], corner[1], c - 2))

    g.circle((2.5, 8.6, c - 2), 1.0, (1, 0, 0), (0, 1, 0))

    # Ribs bulging out and curling back in at the belly, shorter towards the tail
    for i, x in enumerate(range(6, 15, 2)):
        s = 1 - 0.12 * i
        top = ys(x)
        g.curve(lambda t, x=x, s=s, top=top: (x, top - (top - 1.5) * s * (1 - math.cos(0.8 * math.pi * t)) / 2, c - 4 * s * math.sin(0.8 * math.pi * t)), 24)

    # Dorsal spines and the top of the dorsal fin
    tips = []
    for i, x in enumerate(range(6, 15, 2)):
        tip = (x + 1, ys(x) + 1 + 5 - 0.7 * i, c)
        g.line((x, ys(x) + 1, c), tip)
        tips.append(tip)
    g.polyline(tips)

    # Pectoral fins splayed sideways, and the anal fin
    g.line((5, ys(5) - 2, c - 2), (8, 3, 0))
    g.line((5, ys(5) - 2, c - 2), (7, 2, 1))
    g.line((14, ys(14) - 1, c), (15, 2, c))
    g.line((13, ys(13) - 1, c), (14, 2, c))

    # Forked tail
    root = (16, ys(16), c)
    for end in ((20, 12, c), (20, 0, c), (19, 10, c), (19, 2, c)):
        g.line(root, end)
    g.line((17, ys(17), c), (20, 10, c))
    g.line((17, ys(17), c), (20, 2, c))

    g.mirror_z(width)
    return g


# Fish lying on its side in a death curl: the ribs of the upper side arch over the spine, the dorsal spines lie flat, the head is turned back
def curled_fish():
    g = Grid()
    cx, cz = 8, 8

    def path(t):
        a = math.radians(-100 + 210 * t)
        radius = 6.5 - 1.5 * t
        return (cx + radius * math.cos(a), 1, cz + radius * math.sin(a))

    def frame(t):
        tangent, _ = horizontal_frame(path, t)
        a = math.radians(-100 + 210 * t)
        return tangent, (math.cos(a), 0.0, math.sin(a))     # Outward normal, pointing away from the curl

    g.curve(path, 96)

    # Ribs: the upper side arches up and in over the spine, the lower side lies flat on the ground
    for i in range(2, 9):
        t = i / 10
        s = math.sin(math.pi * (t - 0.1) / 0.8)
        spine = path(t)
        _, normal = frame(t)
        inward = scale(normal, -1)
        g.curve(lambda u, spine=spine, inward=inward, s=s: add(spine, scale(UP, 5.6 * s * math.sin(0.7 * math.pi * u)), scale(inward, 3 * s * (1 - math.cos(0.7 * math.pi * u)))), 24)
        g.line(add(spine, (0, -1, 0)), add(spine, (0, -1, 0), scale(inward, 2.5 * s)))

    # Dorsal spines lying flat, outwards, with the edge of the dorsal fin
    tips = []
    for i in range(3, 16, 2):
        t = i / 20
        _, normal = frame(t)
        tip = add(path(t), scale(normal, 2.5))
        g.line(path(t), tip)
        tips.append(tip)
    g.polyline(tips)

    # Skull at the head end, pointing back along the path, on its side: outlines on the ground layer and two layers up
    tangent, normal = frame(0)
    back = scale(tangent, -1)
    head = path(0)

    def local(u, v, y):
        return add(head, scale(back, u), scale(normal, v), (0, y - 1, 0))

    for y in (1, 3):
        g.polyline([local(0, -1.5, y), local(0, 1.5, y), local(3, 1.5, y), local(4.5, 0.8, y)])
        g.line(local(0, -1.5, y), local(4, -3, y))
    for u, v in ((0, 1.5), (0, -1.5), (4.5, 0.8), (4, -3)):
        g.line(local(u, v, 1), local(u, v, 3))
    g.circle(local(2, 0.4, 3), 0.9, back, normal)

    # Tail fin fanned at the other end
    tangent, normal = frame(1)
    end = path(1)
    for spread in (-2.5, 0, 2.5):
        g.line(end, add(end, scale(tangent, 3), scale(normal, spread)))
    g.line(add(end, scale(tangent, 3), scale(normal, -2.5)), add(end, scale(tangent, 3), scale(normal, 2.5)))

    return g


# Serpent fish winding across the ground, its spine rising out of it in humps, with paired ribs and a skull with open jaws
def eel():
    g = Grid()

    def path(t):
        return (3 + 16 * t, 7.5 * max(0.0, math.sin(3 * math.pi * t + 0.6)), 10 + 7.5 * math.sin(2 * math.pi * t))

    g.curve(path, 160)

    # Paired ribs, shorter towards the tail. Ribs above the ground droop down by one voxel
    for i in range(1, 24):
        t = i / 24
        spine = path(t)
        _, normal = horizontal_frame(path, t)
        length = 2.2 * (1 - t) + 0.6
        droop = -1 if spine[1] >= 1 else 0

        for side in (-1, 1):
            g.line(spine, add(spine, scale(normal, side * length), (0, droop, 0)))

    # Skull pointing back from the head, side outlines on both sides of the spine
    tangent, normal = horizontal_frame(path, 0)
    back = scale(tangent, -1)
    head = path(0)

    def local(u, v, w):
        return add(head, scale(back, u), scale(UP, v), scale(normal, w))

    for w in (-1, 1):
        g.polyline([local(0, -1, w), local(0, 1, w), local(3, 1, w), local(4, 0, w), local(0.5, -0.2, w)])
        g.line(local(0, -1, w), local(3.5, -2.5, w))
        g.set(*local(2.5, -1.6, w))
    for u, v in ((0, 1), (0, -1), (4, 0)):
        g.line(local(u, v, -1), local(u, v, 1))

    return g


FOSSILS = [
    ("BASE_FossilStingray", stingray),
    ("BASE_FossilManta", manta),
    ("BASE_FossilFish", fish),
    ("BASE_FossilCurledFish", curled_fish),
    ("BASE_FossilEel", eel),
]


'''
Output
'''

# Voxels indexed by [x][y][z], cropped to the bones
def crop(grid):
    lows = [min(v[i] for v in grid.voxels) for i in range(3)]
    highs = [max(v[i] for v in grid.voxels) for i in range(3)]
    sx, sy, sz = (highs[i] - lows[i] + 1 for i in range(3))
    voxels = [[[False] * sz for _ in range(sy)] for _ in range(sx)]

    for x, y, z in grid.voxels:
        voxels[x - lows[0]][y - lows[1]][z - lows[2]] = True

    return voxels


def is_one_piece(voxels):
    sx, sy, sz = len(voxels), len(voxels[0]), len(voxels[0][0])
    bones = {(x, y, z) for x in range(sx) for y in range(sy) for z in range(sz) if voxels[x][y][z]}
    start = next(iter(bones))
    seen = {start}
    stack = [start]

    while stack:
        x, y, z = stack.pop()
        for dx in (-1, 0, 1):
            for dy in (-1, 0, 1):
                for dz in (-1, 0, 1):
                    n = (x + dx, y + dy, z + dz)
                    if n in bones and n not in seen:
                        seen.add(n)
                        stack.append(n)

    return len(seen) == len(bones)


# Reverse of patch_structure_generator.encode_blocks: palette blocks are (code, count) runs, other blocks are single codes
def decode_blocks(data, palette_ids):
    sequence = []
    i = 0

    while i < len(data):
        if data[i] in palette_ids:
            sequence += [data[i]] * data[i + 1]
            i += 2
        else:
            sequence.append(data[i])
            i += 1

    return sequence


def check(name, voxels, encoded, bone_id, palette_ids):
    sx, sy, sz = len(voxels), len(voxels[0]), len(voxels[0][0])
    size = (sx, sy, sz)

    for i, axis in enumerate("XYZ"):
        assert MIN_SIZE[i] <= size[i] <= MAX_SIZE[i], f"{name}: size {axis} is {size[i]}, out of {MIN_SIZE[i]} to {MAX_SIZE[i]}"

    assert is_one_piece(voxels), f"{name}: its bones aren't one piece"

    expected = [bone_id if voxels[x][y][z] else 0 for y in range(sy) for x in range(sx) for z in range(sz)]
    assert decode_blocks(encoded, palette_ids) == expected, f"{name}: the encoded blocks don't decode back to the same voxels"


def to_json(name, voxels, encoded):
    sx, sy, sz = len(voxels), len(voxels[0]), len(voxels[0][0])
    total = sx * sy * sz

    lines = [
        "{",
        f"\t\"name\": \"{name}\",",
        f"\t\"blockdata_raw\": [{','.join(str(v) for v in encoded)}],",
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
        "\t\"type\": 0,",
        "\t\"overwriteBlocks\": []",
        "}",
        "",
    ]

    return "\n".join(lines)


def main():
    only_preview = "--preview" in sys.argv
    ids = patches.load_block_ids()
    palette_ids = {ids[name] for name in patches.STRUCTURE_PALETTE}

    assert ids["BASE_Air"] == 0, "BASE_Air must be the block 0"
    assert BONE in ids, f"{BONE} isn't registered in BLOCK_LIST"

    for name, build in FOSSILS:
        voxels = crop(build())
        encoded = patches.encode_blocks(voxels, ids[BONE], palette_ids)

        patches.preview(name, voxels, "#")
        check(name, voxels, encoded, ids[BONE], palette_ids)

        if only_preview:
            continue

        with open(os.path.join(patches.OUTPUT_DIR, name + ".json"), "w", encoding="utf-8", newline="\n") as file:
            file.write(to_json(name, voxels, encoded))


if __name__ == "__main__":
    main()
