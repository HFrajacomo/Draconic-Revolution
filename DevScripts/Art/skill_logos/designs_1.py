"""Alchemy, Artificing, Bloodmancy, Combat and Construction"""
from parts import *


# ALCHEMY: a round flask with a violet liquid ---------------------------------------------------------------------------------------------------------

def flask(c, x, y, r, rot=0, level=0.0, cork=True, surface=None):
    """
    level is where the liquid ends, from the middle of the flask. It stays horizontal when the flask is turned. When it's poured, surface has the points
    of the top of the liquid instead, from left to right. Returns the middle of its mouth
    """
    big = r > 20
    wall = r * 0.11 if big else 1.0
    neck, top = r * 0.31, -r * 1.72

    def shape(inset):
        return c.circle(x, y, r - inset) | c.poly(xf([(-neck + inset, top), (neck - inset, top), (neck - inset, -r * 0.4), (-neck + inset, -r * 0.4)], x, y, rot))

    glass = shape(0)
    inside = shape(wall)
    if cork:
        w = neck * 0.86
        c.piece(c.poly(xf([(-w * 1.15, top - r * 0.38), (w * 1.15, top - r * 0.38), (w, top + 1), (-w, top + 1)], x, y, rot)), WOOD, 3 if big else 1)
    c.piece(glass, GLASS, 4 if big else 1, 3)
    c.flat(inside, GLASS, 2)
    surface = surface or [(0, y + level), (c.size, y + level)]
    liquid = inside & c.poly(surface + [(surface[-1][0], c.size), (surface[0][0], c.size)])
    # The part that is in the neck
    c.piece(liquid, VIOLET, 5 if big else 1, 1.6, False)
    c.ball(x, y, r - wall, VIOLET, liquid, outline=False, gain=3.6 if big else 3)
    # The surface of the liquid, lighter
    thick = r * 0.09 if big else 1
    c.flat(liquid - c.poly([(px, py + thick) for px, py in surface] + [(surface[-1][0] + 9, c.size), (surface[0][0], c.size)]), VIOLET, 4 if big else 3)
    lip = c.poly(xf([(-neck * 1.4, top - r * 0.05), (neck * 1.4, top - r * 0.05), (neck * 1.4, top + r * 0.14), (-neck * 1.4, top + r * 0.14)], x, y, rot))
    c.piece(lip, GLASS, 2 if big else 1, 3)
    if big:
        c.flat(c.line(arc(x, y, r * 0.76, 188, 238), r * 0.1, r * 0.05), GLASS, 4)
        c.flat(c.line(arc(x, y, r * 0.76, 170, 178), r * 0.09), GLASS, 4)
        c.flat(c.line(arc(x, y, r * 0.8, 30, 70), r * 0.05), VIOLET, 3)
    return xf([(0, top)], x, y, rot)[0]


def bubbles(c, places):
    for x, y, r in places:
        c.piece(c.circle(x, y, r), VIOLET, 2, 3)
        c.flat(c.circle(x - r * 0.3, y - r * 0.35, max(0.6, r * 0.25)), VIOLET, 4)


@logo("ALCHEMY", "B", "big")
def alchemy_b(c):
    stream = curve([(126, 84), (134, 90), (136, 106), (135, 136)])
    c.piece(c.circle(126, 143, 27, 7) | c.circle(110, 146, 10, 4), VIOLET, 5)
    c.flat(c.circle(130, 141, 14, 3), VIOLET, 3)
    c.piece(c.line(stream, 13, 9), VIOLET, 5)
    c.flat(c.line([(p[0] - 2, p[1] + 3) for p in stream[2:-4]], 2), VIOLET, 4)
    flask(c, 58, 62, 44, 105, cork=False, surface=[(0, 58), (84, 58)] + curve([(84, 58), (100, 62), (116, 70), (134, 81)]))
    bubbles(c, [(50, 74, 5), (66, 84, 4), (38, 66, 3), (74, 66, 3), (112, 128, 3), (150, 126, 4), (151, 112, 2.5), (118, 116, 2.5)])


@logo("ALCHEMY", "B", "small")
def alchemy_b_small(c):
    c.piece(c.circle(25, 29, 6, 2), VIOLET, 1)
    c.piece(c.line([(25, 16), (27, 19), (27, 28)], 3.2), VIOLET, 1, 3)
    flask(c, 11, 12, 9, 105, cork=False, surface=[(0, 11), (17, 11), (21, 13), (28, 17)])
    c.dots("4", 9, 15, VIOLET), c.dots("4", 14, 17, VIOLET), c.dots("4 4", 4, 9, GLASS), c.dots("3", 21, 24, VIOLET), c.dots("4", 27, 22, VIOLET)


# ARTIFICING: a purple orb and yellow stars -----------------------------------------------------------------------------------------------------------

def star(c, x, y, r, rot=0, points=5, inner=0.45):
    big = r > 6
    outline = [polar(x, y, r if i % 2 == 0 else r * inner, rot - 90 + i * 180 / points) for i in range(points * 2)]
    c.piece(c.poly(outline), YELLOW, max(2, int(r * 0.45)) if big else 1, 3, gain=4)


def orb(c, x, y, r):
    c.ball(x, y, r, PURPLE, gain=4.2)
    if r > 20:
        inside = c.circle(x, y, r - 2)
        # A slow swirl of aura inside of it
        c.flat(c.line(curve(xf([(-0.62, 0.32), (-0.2, 0.52), (0.35, 0.32), (0.45, -0.1), (0.1, -0.3), (-0.2, -0.05), (0.05, 0.12)], x, y, 0, r)), r * 0.16, r * 0.04) & inside,
               PURPLE, 3)
        c.flat(c.line(curve(xf([(-0.25, 0.8), (0.4, 0.68), (0.78, 0.25), (0.78, -0.2)], x, y, 0, r)), r * 0.05, r * 0.1) & inside, PURPLE, 2)
        c.flat(c.blob(xf([(-0.62, -0.3), (-0.38, -0.66), (-0.12, -0.74), (-0.3, -0.5), (-0.5, -0.22)], x, y, 0, r)), PURPLE, 4)
        for i, j in ((0.2, -0.55), (-0.45, 0.1), (0.6, 0.05), (0.15, 0.62), (-0.1, 0.3)):
            c.flat(c.poly([polar(x + i * r, y + j * r, 3 if k % 2 == 0 else 1, k * 45) for k in range(8)]), YELLOW, 4)


SMALL_STAR = "..o.. .o4o. o444o .o3o. ..o.."


@logo("ARTIFICING", "B", "big")
def artificing_b(c):
    # The back claw, the stand and then the claws in front of the orb
    c.piece(c.line(curve([(80, 118), (80, 108), (80, 96)]), 12), GOLD, 4, 1)
    orb(c, 80, 74, 40)
    c.piece(c.circle(80, 146, 36, 8) | c.rect(44, 141, 116, 147), GOLD, 5)
    c.piece(c.circle(80, 140, 26, 6), GOLD, 4, 3)
    c.piece(c.poly([(70, 138), (74, 126), (70, 118), (90, 118), (86, 126), (90, 138)]), GOLD, 5)
    for flip in (False, True):
        claw = xf([(0, 42), (22, 40), (42, 22), (47, -2), (36, -20), (38, -4), (32, 14), (16, 27), (0, 30)], 80, 80, 0, 1, flip)
        c.piece(c.blob(claw), GOLD, 5, 2 if flip else 1)
    c.piece(c.blob(xf([(-9, 40), (-5, 22), (0, 8), (5, 22), (9, 40)], 80, 80)), GOLD, 5, 3)
    c.piece(c.circle(80, 118, 7), BLOOD, 5)
    star(c, 80, 17, 15)
    star(c, 34, 30, 12, -14)
    star(c, 126, 30, 12, 14)
    star(c, 12, 62, 7, -10)
    star(c, 148, 62, 7, 10)


@logo("ARTIFICING", "B", "small")
def artificing_b_small(c):
    orb(c, 16, 15, 8)
    c.dots("44. 4..", 12, 10, PURPLE)
    c.dots("""
        oo................oo
        o4o..............o3o
        o3o..............o2o
        o33o............o22o
        .o33o....oo....o22o.
        .o333oooo44oooo221o.
        ..oo33333442222oo...
        ....ooo333321ooo....
        ......oo3322oo......
        ......oo4422oo......
        ....oo44332211oo....
        ...o444333222111o...
        ...oooooooooooooo...""", 6, 14, GOLD)
    c.dots(SMALL_STAR, 2, 3, YELLOW), c.dots(SMALL_STAR, 25, 3, YELLOW), c.dots(SMALL_STAR, 14, 0, YELLOW)


# BLOODMANCY: drops of blood --------------------------------------------------------------------------------------------------------------------------


@logo("BLOODMANCY", "C", "big")
def bloodmancy_c(c):
    c.piece(c.circle(80, 80, 61) - c.circle(80, 80, 56), BLOOD, 2, 1)
    c.piece(c.circle(80, 80, 47) - c.circle(80, 80, 44.5), BLOOD, 2, 1, outline=False)
    for i in range(8):
        angle = i * 45 - 90
        x, y = polar(80, 80, 59, angle)
        # Their tips point away from the middle
        drop(c, x, y, 10 if i % 2 == 0 else 7, BLOOD, angle + 90)
    drop(c, 80, 88, 25, BLOOD)


@logo("BLOODMANCY", "C", "small")
def bloodmancy_c_small(c):
    c.flat(c.circle(16, 16, 13) - c.circle(16, 16, 11.8), BLOOD, 1)
    for i in range(6):
        x, y = polar(16, 16, 12.3, i * 60 - 90)
        drop(c, x, y, 2.6, BLOOD, i * 60)
    drop(c, 16, 18, 5.6, BLOOD)


# COMBAT: a sword and a shield ------------------------------------------------------------------------------------------------------------------------

def round_shield(c, x, y, r):
    big = r > 20
    c.piece(c.circle(x, y, r), STEEL, 5 if big else 1, 2)
    inner = c.circle(x, y, r * 0.86 if big else r - 2)
    c.piece(inner, CLOTH, 4 if big else 1, 2, gain=2)
    if big:
        # Quarters of two colors, with planks under the paint
        for a, b in ((-1, -1), (1, 1)):
            c.flat((inner.grow(-1)) & c.rect(min(x, x + a * r), min(y, y + b * r), max(x, x + a * r), max(y, y + b * r)), WHEAT, 2)
        for i in (-0.55, -0.28, 0.28, 0.55):
            c.flat(c.rect(x + i * r - 0.5, y - r, x + i * r + 0.5, y + r) & inner.grow(-1), LEATHER, 0)
        c.outline(inner, CLOTH)
        for i in range(12):
            px, py = polar(x, y, r * 0.93, i * 30 + 15)
            c.flat(c.circle(px, py, 1.6), STEEL, 0), c.flat(c.circle(px - 0.5, py - 0.5, 0.8), STEEL, 4)
        c.piece(c.line([(x - r * 0.84, y), (x + r * 0.84, y)], r * 0.13) | c.line([(x, y - r * 0.84), (x, y + r * 0.84)], r * 0.13), STEEL, 3, 2)
    c.ball(x, y, r * 0.3, STEEL, gain=4)


@logo("COMBAT", "A", "big")
def combat_a(c):
    sword(c, 80, 127, 0, 124, 9)
    round_shield(c, 80, 74, 43)


@logo("COMBAT", "A", "small")
def combat_a_small(c):
    sword(c, 16, 25, 0, 25, 2.6)
    round_shield(c, 16, 14, 8.5)
    c.dots("44 4.", 11, 9, CLOTH)


# CONSTRUCTION: silver bricks with gold mortar --------------------------------------------------------------------------------------------------------

def bricks(c, shapes, gap, seed=1):
    """Bricks over the mortar that joins them, which shows between and a bit around them"""
    mortar = c.blank()
    for shape in shapes:
        mortar |= shape.grow(gap)
    c.piece(mortar, GOLD, 3 if c.size > 32 else 1, 2, rough=1)
    tones = random.Random(seed)
    for shape in shapes:
        c.piece(shape, SILVER, 3 if c.size > 32 else 1, tones.choice((1.6, 2, 2, 2.5)), rough=0.8 if c.size > 32 else 0)


@logo("CONSTRUCTION", "C", "big")
def construction_c(c):
    def at(u, v, z):
        """u goes back to the right and v back to the left, from the near corner"""
        return 80 + (u - v) * 0.87, 122 + 26 - (u + v) * 0.42 - z

    def box(u0, u1, v0, v1, z0, z1, material, tone=2.0, depth=3):
        right = c.poly([at(u0, v0, z0), at(u1, v0, z0), at(u1, v0, z1), at(u0, v0, z1)])
        left = c.poly([at(u0, v0, z0), at(u0, v1, z0), at(u0, v1, z1), at(u0, v0, z1)])
        top = c.poly([at(u0, v0, z1), at(u1, v0, z1), at(u1, v1, z1), at(u0, v1, z1)])
        edges = material is SILVER
        c.piece(right, material, depth, tone - 1.2, edges, 2.4, 0.8)
        c.piece(left, material, depth, tone + 0.2, edges, 2.4, 0.8)
        c.piece(top, material, depth, tone + 1.7, edges, 2, 0.8)

    T, H, M = 20, 14, 4             # Thickness of the wall, and heights of the bricks and the mortar
    ends = [(82, 82), (82, 82), (82, 62), (62, 41), (41, 41), (41, 20)]
    tones = random.Random(4)
    for k, (right, left) in enumerate(ends):
        z = k * (H + M)
        first = k % 2 == 0
        # The mortar between the bricks of this row shows in the gaps
        box(1, right - 1, 1, T - 1, z, z + H, GOLD, 2, 1)
        if left > T:
            box(1, T - 1, 1, left - 1, z, z + H, GOLD, 2, 1)
        # Bricks as (start, end) along each arm. The corner brick takes turns between the arms
        for along, end in ((("v", left), ("u", right)) if first else (("u", right), ("v", left))):
            owns = (along == "u") == first
            cuts = []
            s = 0 if owns else T + 3
            while s < end - 4:
                e = min(end, s + 38)
                cuts.append((s, e))
                s = e + 3
            for s, e in reversed(cuts):
                args = (s, e, 0, T) if along == "u" else (0, T, s, e)
                box(*args, z, z + H, SILVER, tones.choice((1.7, 2, 2.3)))
        if k + 1 < len(ends):
            r, l = min(right, ends[k + 1][0]), min(left, ends[k + 1][1])
            if l > T:
                box(1.5, T - 1.5, T, l, z + H, z + H + M, GOLD, 2, 1)
            box(1.5, max(T, r), 1.5, T - 1.5, z + H, z + H + M, GOLD, 2, 1)


@logo("CONSTRUCTION", "C", "small")
def construction_c_small(c):
    def side(points, tone, lines):
        shape = c.poly(points)
        c.flat(shape, SILVER, tone)
        for a, b in lines:
            c.flat(c.line([a, b], 1) & shape, GOLD, 3 if tone > 2 else 1)
        return shape

    left = side([(2, 13), (8, 16), (8, 10), (16, 14), (16, 31), (2, 24)], 3,
                [((1, 18.2), (16, 25.4)), ((1, 12.7), (16, 19.9)), ((9, 24), (9, 28)), ((5, 14), (5, 20)), ((12, 18), (12, 24)), ((12, 12), (12, 17))])
    right = side([(16, 14), (20, 12), (20, 4), (25, 2), (25, 8), (30, 6), (30, 24), (16, 31)], 1,
                 [((16, 25.4), (31, 18.2)), ((16, 19.9), (31, 12.7)), ((16, 14.4), (31, 7.2)), ((23, 24), (23, 28)), ((20, 18), (20, 23)), ((26, 14), (26, 19)), ((23, 11), (23, 16))])
    for points in ([(8, 10), (13, 7.5), (20, 11), (20, 12), (16, 14)], [(2, 13), (6, 11), (8, 12), (8, 16)], [(16, 4), (21, 1.5), (25, 2.5), (20, 5)], [(25, 7), (28, 5), (30, 6), (26, 8)]):
        c.flat(c.poly(points), SILVER, 4)
    c.flat(c.poly([(16, 4), (20, 5), (20, 11), (16, 9)]), SILVER, 3)
    c.outline(c.poly([(1, 12.5), (6, 10), (8, 11), (8, 9.5), (13, 7), (15.5, 8), (15.5, 3.5), (21, 1), (25.5, 2), (25.5, 6), (28, 4.5), (31, 6), (31, 24.4), (16, 32), (1, 24.6)]), SILVER)
