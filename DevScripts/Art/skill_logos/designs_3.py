"""Leadership, Mining, Musicality and Naturalism"""
from parts import *


# LEADERSHIP: a flag in the wind ----------------------------------------------------------------------------------------------------------------------

def wave(x, x0, length, height):
    """How far down the cloth is at x. It moves more the further it is from the pole"""
    t = (x - x0) / length
    return math.sin(t * math.pi * 2.3 + 0.4) * height * (0.25 + 0.75 * min(1, max(0, t)))


def cloth(c, shape, material, x0, length, tone=2.0, strength=1.5):
    """Cloth with the folds of its wave"""
    def fold(x, y):
        t = (x - x0) / length + (y % 1000) * 0.0012
        return tone - math.cos(t * math.pi * 2.3 + 0.4) * strength * (0.4 + 0.6 * min(1, t))
    shade(c, shape, material, fold)


@logo("LEADERSHIP", "B", "big")
def leadership_b(c):
    c.piece(c.line([(80, 12), (80, 157)], 7), WOOD, 3, 1.6)
    left = curve([(38, 28), (34, 58), (42, 90), (36, 124), (46, 142)])
    right = curve([(122, 28), (130, 58), (124, 90), (134, 116), (130, 140)])
    ends = [(112, 126), (100, 150), (84, 130), (66, 154)]
    banner = c.poly(left + ends[::-1] + right[::-1])

    def folds(x, y):
        return 2.1 + math.cos((x + math.sin(y / 17) * 6) / 9.5) * (0.35 + max(0, y - 28) / 90)
    shade(c, banner, BLUE, folds)
    c.flat((banner.grow(-4) - banner.grow(-7)) & c.rect(0, 34, 160, 160), GOLD, 3)
    # A sun
    for i in range(12):
        a = i * 30
        c.piece(c.poly([polar(82, 78, 12, a - 13), polar(82, 78, 27 if i % 2 == 0 else 21, a), polar(82, 78, 12, a + 13)]), GOLD, 2, 3)
    c.ball(82, 78, 12.5, GOLD, tone=2.6)
    c.piece(c.line([(24, 25), (136, 25)], 7), WOOD, 3)
    for x in (22, 138):
        c.piece(c.circle(x, 25, 6), GOLD, 4, 2.6)
    for x in (42, 58, 74, 88, 104, 119):
        c.piece(c.line([(x, 20), (x, 31)], 5), GOLD, 2)
    c.piece(c.poly([(80, 0), (87, 11), (80, 21), (73, 11)]), GOLD, 3, 3)


@logo("LEADERSHIP", "B", "small")
def leadership_b_small(c):
    c.piece(c.line([(16, 2), (16, 31)], 2.6), WOOD, 1, 3)
    c.dots("""
        oooooooooooooooooo
        o4322234322234321o
        o4322234322234321o
        o4322234322234321o
        .o432234322234321o
        .o432234322234321o
        .o432234322234321o
        o43222343222343210
        o4322234322234321o
        o4322234322234321o
        .o43222343222332o.
        .o4322ooo322232o..
        .o432o...o3222o...
        .o43o....o322o....
        .o3o......o2o.....
        ..o........o......""", 7, 6, BLUE)
    c.dots("""
        ...4...
        .4.4.4.
        ..444..
        4444333
        ..433..
        .3.3.3.
        ...3...""", 13, 9, GOLD)
    c.piece(c.line([(5, 5), (27, 5)], 3), WOOD, 1, 3)
    c.dots("oo o4 o3 oo", 3, 3, GOLD), c.dots("oo 4o 3o oo", 27, 3, GOLD), c.dots(".oo. o44o o43o .oo.", 14, 0, GOLD)


# MINING: a pickaxe -----------------------------------------------------------------------------------------------------------------------------------

def pickaxe(c, x, y, rot, s, gem=None):
    """x, y is where its head and its handle meet. s is half of the width of the head"""
    big = s > 20

    def at(points):
        return c.poly(xf(points, x, y, rot, s))

    handle = c.line(xf([(0, -0.22), (0, 1.75)], x, y, rot, s), 0.17 * s if big else 3, 0.21 * s if big else 3)
    c.piece(handle, WOOD, 4 if big else 1, 2, gain=3.6)
    if big:
        grip = c.line(xf([(0, 1.25), (0, 1.62)], x, y, rot, s), 0.23 * s)
        c.piece(grip, LEATHER, 4)
        for i in range(4):
            c.flat(c.line(xf([(-0.2, 1.3 + i * 0.1), (0.2, 1.24 + i * 0.1)], x, y, rot, s), 1.2) & grip.grow(-1), LEATHER, 0)
    top = curve([(-1, 0.42), (-0.62, 0.02), (-0.26, -0.17), (0, -0.21), (0.26, -0.17), (0.62, 0.02), (1, 0.42)])
    middle = curve([(-1, 0.42), (-0.6, 0.1), (-0.25, -0.03), (0, -0.05), (0.25, -0.03), (0.6, 0.1), (1, 0.42)])
    bottom = curve([(-1, 0.42), (-0.55, 0.22), (-0.22, 0.12), (0, 0.11), (0.22, 0.12), (0.55, 0.22), (1, 0.42)])
    upper, lower = at(top + middle[::-1]), at(middle + bottom[::-1])
    head = at(top + bottom[::-1])
    if big:
        a = lit(rot - 90)
        c.flat(head, STEEL, 2), c.flat(upper, STEEL, a), c.flat(lower, STEEL, 1 if a > 2 else 3)
        c.outline(head, STEEL)
        c.piece(at([(-0.2, -0.27), (0.2, -0.27), (0.2, 0.2), (-0.2, 0.2)]), STEEL, 3, 2)
        c.piece(at([(-0.25, -0.31), (0.25, -0.31), (0.25, -0.2), (-0.25, -0.2)]), GOLD, 2), c.piece(at([(-0.25, 0.14), (0.25, 0.14), (0.25, 0.25), (-0.25, 0.25)]), GOLD, 2)
        if gem:
            c.piece(at([(0, -0.17), (0.13, -0.03), (0, 0.12), (-0.13, -0.03)]), gem, 3, 2.6)
    else:
        c.piece(at([(px, py - 0.06) for px, py in top] + [(px, py + 0.08) for px, py in bottom[::-1]]), STEEL, 1, 3)
        if gem:
            c.piece(c.circle(*xf([(0, -0.02)], x, y, rot, s)[0], 2.6), gem, 1, 3)


def rock(c, points, depth=8, tone=2.0):
    c.piece(c.poly(points), SILVER, depth, tone, rough=0.9, gain=4)


@logo("MINING", "B", "big")
def mining_b(c):
    rock(c, [(4, 156), (10, 128), (26, 110), (48, 104), (66, 112), (92, 116), (118, 128), (134, 156)], 10)
    c.piece(c.poly([(4, 156), (10, 128), (24, 124), (40, 134), (44, 156)]), SILVER, 5, 1.4, rough=0.9)
    c.piece(c.poly([(74, 156), (82, 136), (98, 130), (118, 136), (132, 156)]), SILVER, 5, 1.6, rough=0.9)
    # Cracks from the hit, and the gold it finds
    for points in ([(58, 108), (56, 118), (62, 126), (58, 138), (64, 150)], [(56, 118), (48, 124), (46, 132)], [(62, 126), (72, 130), (76, 140)]):
        c.flat(c.line(points, 2.6, 1), SILVER, 0), c.flat(c.line(points, 1.2, 0.8), IRON, 0)
    for x, y, r in ((26, 116, 7), (36, 146, 8), (94, 146, 8), (84, 122, 5), (112, 134, 6), (20, 140, 5), (70, 146, 5)):
        c.piece(c.poly([(x - r, y + 1), (x - r * 0.4, y - r * 0.8), (x + r * 0.6, y - r * 0.7), (x + r, y + r * 0.2), (x + r * 0.2, y + r * 0.8)]), YELLOW, 3, 2)
    pickaxe(c, 92, 66, -30, 50)
    for x, y, r in ((30, 92, 4), (78, 102, 3.5), (42, 80, 3)):
        rock(c, [(x - r, y), (x, y - r), (x + r, y - 1), (x + r * 0.6, y + r)], 2, 2.4)


@logo("MINING", "B", "small")
def mining_b_small(c):
    pickaxe(c, 18.6, 15.4, -28, 11)
    c.dots("""
        .......ooooo...........
        ....ooo44332oo.........
        ..oo4443o322221ooo.....
        .o443332o22221222oo....
        o44333322o2211222211o..
        o43333222o22112222110o.
        o33332222o221122221100o
        ooooooooooooooooooooooo""", 1, 24, SILVER)
    c.dots(".44. 4433 .33.", 3, 27, YELLOW), c.dots("44. 433", 15, 28, YELLOW)


# MUSICALITY: two musical notes -----------------------------------------------------------------------------------------------------------------------

def note_head(c, x, y, r, material):
    c.piece(c.circle(x, y, r * 1.2, r * 0.86, -22), material, max(1, int(r * 0.6)), 2, gain=3.6)
    if r > 8:
        c.flat(c.line(arc(x, y, r * 0.75, 185, 245, r * 0.5, -22), r * 0.16, r * 0.08), material, 4)


def note(c, x, y, r, height, material, rot=0):
    """A note with a flag. x, y is the middle of its head"""
    big = r > 8
    base = [(r * 1.0, -r * 0.2), (r * 1.0, -height)]
    flag = curve([(1.0, -height / r), (1.25, -height / r + 0.9), (2.3, -height / r + 1.7), (2.35, -height / r + 3.0), (1.9, -height / r + 3.9)]) + \
        curve([(1.9, -height / r + 3.9), (2.0, -height / r + 3.0), (1.65, -height / r + 2.3), (1.0, -height / r + 1.8)])
    c.piece(c.poly(xf(flag, x, y, rot, r)), material, 3 if big else 1, 2)
    c.piece(c.line(xf(base, x, y, rot), r * 0.34 if big else 2.4), material, 2 if big else 1, 2.2)
    note_head(c, x, y, r, material)


@logo("MUSICALITY", "C", "big")
def musicality_c(c):
    def y_at(x):
        return 92 + math.sin((x - 4) / 152 * math.pi * 2.1) * 17

    xs = range(4, 157, 4)
    # The ends of the ribbon fold behind it
    c.piece(c.poly([(4, 70), (4, 128), (20, 140), (26, 120), (26, 80)]), PAPER, 4, 0.6), c.piece(c.poly([(156, 60), (156, 118), (142, 134), (134, 118), (134, 66)]), PAPER, 4, 0.6)
    band = c.poly([(x, y_at(x) - 32) for x in xs] + [(x, y_at(x) + 32) for x in list(xs)[::-1]])
    shade(c, band, PAPER, lambda x, y: 2.7 - math.cos((x - 4) / 152 * math.pi * 2.1) * 0.9)
    for i in range(5):
        c.flat(c.line([(x, y_at(x) - 20 + i * 10) for x in xs], 1.5) & band.grow(-1), LEATHER, 1)
    note(c, 42, y_at(42) + 14, 13, 80, CLOTH, 0)
    note(c, 104, y_at(104) + 2, 13, 78, CLOTH, 0)


@logo("MUSICALITY", "C", "small")
def musicality_c_small(c):
    def y_at(x):
        return 19 + math.sin(x / 32 * math.pi * 2) * 3

    band = c.poly([(x, y_at(x) - 6.6) for x in range(33)] + [(x, y_at(x) + 6.6) for x in range(32, -1, -1)])
    shade(c, band, PAPER, lambda x, y: 3 - math.cos(x / 32 * math.pi * 2) * 0.9)
    for i in (-3, 0, 3):
        c.flat(c.line([(x, y_at(x) + i) for x in range(1, 32)], 1) & band.grow(-0.6), PAPER, 0)
    tall = """
        ....ooo...
        ....o3oo..
        ....o333o.
        ....o3o33o
        ....o3oo3o
        ....o3o.o.
        ....o3o...
        ....o3o...
        ....o3o...
        ....o3o...
        .oooo3o...
        o44333o...
        o43333o...
        o33322o...
        .oooo....."""
    c.dots(tall, 4, 10, CLOTH), c.dots(tall, 18, 2, CLOTH)


# NATURALISM: a green plant ---------------------------------------------------------------------------------------------------------------------------


@logo("NATURALISM", "C", "big")
def naturalism_c(c):
    # Roots first, then the ground line, then the two sides of the plant
    for points, w, material in (([(80, 96), (72, 112), (54, 122), (40, 142)], 6, GREEN), ([(80, 96), (78, 118), (66, 134), (64, 156)], 6, GREEN), ([(66, 116), (44, 114), (26, 124)], 4, GREEN),
                                ([(82, 96), (90, 112), (108, 120), (120, 140)], 6, WITHERED), ([(82, 96), (84, 120), (94, 136), (92, 156)], 6, WITHERED), ([(98, 116), (118, 112), (136, 122)], 4, WITHERED)):
        c.piece(c.line(curve(points), w, 1.6), material, 2, 1.8)
    c.piece(c.line(curve([(78, 100), (77, 76), (79, 50), (78, 22)]), 5), GREEN, 2, 2.6), c.piece(c.line(curve([(83, 100), (82, 76), (84, 50), (82, 22)]), 5), WITHERED, 2, 1.8)
    leaf(c, 77, 82, -66, 62, 32, GREEN, -0.14), leaf(c, 78, 56, -46, 54, 27, GREEN, -0.14), leaf(c, 79, 32, -20, 34, 16, GREEN, -0.1)
    # The withered side hangs, with bites on its leaves
    for x, y, rot, size, w, bend in ((83, 80, 86, 58, 26, 0.2), (84, 54, 66, 52, 23, 0.24), (82, 30, 36, 32, 14, 0.2)):
        leaf(c, x, y, rot, size, w, WITHERED, bend)
    c.piece(c.blob([(46, 98), (62, 93), (80, 91), (98, 93), (114, 98), (98, 103), (80, 104), (62, 103)]), EARTH, 3, 2, rough=1.4)
    leaf(c, 134, 100, 130, 20, 9, WITHERED, 0.1)


@logo("NATURALISM", "C", "small")
def naturalism_c_small(c):
    for points, material in (([(15, 19), (12, 24), (8, 25), (5, 30)], GREEN), ([(15, 20), (14, 26), (13, 31)], GREEN), ([(17, 19), (20, 24), (24, 25), (27, 30)], WITHERED), ([(17, 20), (18, 26), (19, 31)], WITHERED)):
        c.flat(c.line(points, 1.6, 1.2), material, 1)
    c.piece(c.line([(16, 19), (16, 5)], 3), GREEN, 1, 3)
    c.flat(c.rect(16, 5, 17, 19), WITHERED, 2)
    leaf(c, 15, 17, -66, 14, 8, GREEN, -0.1), leaf(c, 15, 10, -40, 12, 7, GREEN, -0.1)
    leaf(c, 17, 17, 80, 13, 7, WITHERED, 0.2), leaf(c, 17, 10, 56, 12, 6, WITHERED, 0.22)
    c.piece(c.line([(10, 20), (22, 20)], 3), EARTH, 1, 2)
