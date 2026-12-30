"""Cooking, Crafting and Enchanting"""
from parts import *


# COOKING: a cooking pot ------------------------------------------------------------------------------------------------------------------------------

def cauldron(c, x, y, r):
    """x, y is the middle of its belly"""
    big = r > 20
    top = y - r * 0.62
    for side in (-1, 1):
        c.piece(c.line(xf([(side * 0.55, 0.6), (side * 0.72, 1.02)], x, y, 0, r), r * 0.2, r * 0.13), IRON, 3 if big else 1, 1)
    body = c.blob(xf([(-0.72, -0.62), (-0.98, -0.2), (-1.0, 0.2), (-0.72, 0.66), (0, 0.86), (0.72, 0.66), (1.0, 0.2), (0.98, -0.2), (0.72, -0.62), (0, -0.7)], x, y, 0, r))
    c.piece(body, IRON, int(r * 0.6), 2, gain=4)
    if big:
        c.flat(c.line(arc(x, y - r * 0.02, r * 0.82, 160, 205), r * 0.1, r * 0.03), IRON, 4)
        for side in (-1, 1):
            c.piece(c.circle(x + side * r * 0.99, y - r * 0.2, r * 0.17) - c.circle(x + side * r * 0.99, y - r * 0.2, r * 0.08), IRON, 2, 3)
        c.piece(c.circle(x, top, r * 0.86, r * 0.22), IRON, 4, 3)
        hole = c.circle(x, top - r * 0.01, r * 0.74, r * 0.155)
        c.flat(hole, IRON, 0)
        stew = hole & c.circle(x, top + r * 0.05, r * 0.72, r * 0.14)
        c.piece(stew, STEW, 3, 2, rough=1.5)
        for i, s in ((-0.4, 0.06), (-0.1, 0.09), (0.28, 0.07), (0.5, 0.05)):
            c.piece(c.circle(x + i * r, top + r * 0.03, r * s, r * s * 0.7), STEW, 2, 4)


@logo("COOKING", "C", "big")
def cooking_c(c):
    c.piece(c.line([(84, 10), (92, 134)], 6), DARKWOOD, 3, 1)
    for x, y, r in ((36, 148, 9), (54, 152, 9), (74, 154, 10), (94, 154, 9), (112, 151, 9), (128, 147, 8)):
        c.piece(c.circle(x, y, r, r * 0.72), SILVER, 4, 2)
    c.piece(c.line([(48, 146), (110, 132)], 9), DARKWOOD, 4), c.piece(c.line([(52, 132), (112, 146)], 9), WOOD, 4)
    fire(c, [(80, 146, 40, 46, 0.1), (58, 146, 26, 32, -0.2), (102, 146, 26, 34, 0.2)])
    c.piece(c.line([(78, 20), (18, 152)], 7), WOOD, 3), c.piece(c.line([(82, 20), (142, 152)], 7), WOOD, 3, 1.4)
    for i in range(5):
        c.piece(c.circle(80, 27 + i * 6, 2.6, 4) - c.circle(80, 27 + i * 6, 0.8, 1.8), STEEL, 1, 3)
    c.flat(c.line(arc(80, 76, 26, 200, 340, 24), 3), IRON, 1), c.flat(c.line(arc(80, 75, 26, 200, 340, 24), 1.4), IRON, 4)
    cauldron(c, 80, 88, 31)
    c.piece(c.line([(66, 22), (94, 15)], 6), LEATHER, 2), c.piece(c.line([(66, 15), (94, 22)], 6), LEATHER, 2)


@logo("COOKING", "C", "small")
def cooking_c_small(c):
    c.piece(c.line([(16, 3), (3, 30)], 2.6), WOOD, 1, 3), c.piece(c.line([(16, 3), (29, 30)], 2.6), WOOD, 1, 2)
    c.piece(c.line([(13, 1.5), (19, 1.5)], 3), LEATHER, 1)
    c.dots("o o o o o", 16, 5, IRON)
    c.dots("""
        .....o....o.....
        ....o1o..o1o.o..
        .oo.o12oo121o1o.
        o1ooo1232123121o
        o12112343343211o
        .o1223444443221o
        ..oooooooooooo..""", 8, 25, FIRE)
    c.dots("""
        ...oooooooo...
        .oo33333322oo.
        o332222222221o
        oo1111111111oo
        o443222221111o
        o443222221110o
        o433222221110o
        .o3322222110o.
        ..o33222110o..
        ...oooooooo...""", 9, 13, IRON)
    c.dots("34323323", 12, 15, STEW)


# CRAFTING: a chisel and a paint brush ----------------------------------------------------------------------------------------------------------------

def chisel(c, x, y, rot, length):
    """x, y is its middle. The blade points up before it's turned"""
    big = length > 40
    s = length / 100 if big else length / 100 * 1.35
    top, end = -length / 2, length / 2
    collar = top + length * 0.44
    handle = xf([(-5 * s, collar), (5 * s, collar), (8.5 * s, collar + length * 0.12), (7 * s, end - length * 0.1), (8 * s, end), (-8 * s, end), (-7 * s, end - length * 0.1), (-8.5 * s, collar + length * 0.12)], x, y, rot)
    edge = [(-8 * s, top + length * 0.07), (8 * s, top)]
    c.piece(c.poly(xf([(-4 * s, collar), (4 * s, collar), (4 * s, top + length * 0.3), (8 * s, top + length * 0.22), edge[1], edge[0], (-8 * s, top + length * 0.22), (-4 * s, top + length * 0.3)], x, y, rot)),
            STEEL, 3 if big else 1, 2 if big else 3)
    if big:
        c.flat(c.poly(xf([(-7 * s, top + length * 0.16), (7 * s, top + length * 0.11), (7 * s, top + 2 * s), (-7 * s, top + length * 0.085)], x, y, rot)), STEEL, 4)
    c.piece(c.poly(handle), WOOD, int(7 * s) if big else 1, 2, gain=3.6)
    if big:
        for at in (0.62, 0.92):
            c.flat(c.line(xf([(-9 * s, top + length * at), (9 * s, top + length * at)], x, y, rot), 2) & c.poly(handle).grow(-1), WOOD, 0)
    c.piece(c.line(xf([(-4.6 * s, collar), (4.6 * s, collar)], x, y, rot), 6 * s if big else 2.4), GOLD, 2 if big else 1)


def brush(c, x, y, rot, length, paint):
    big = length > 40
    s = length / 100 if big else length / 100 * 1.35
    top, end = -length / 2, length / 2
    collar = top + length * 0.3
    c.piece(c.poly(xf([(-4.5 * s, collar), (4.5 * s, collar), (6.5 * s, collar + length * 0.18), (2.2 * s, end), (-2.2 * s, end), (-6.5 * s, collar + length * 0.18)], x, y, rot)), DARKWOOD if big else WOOD, int(6 * s) if big else 1, 3)
    hair = c.poly(xf(curve([(-5 * s, collar), (-9 * s, top + length * 0.18), (-6 * s, top + length * 0.08), (0, top), (6.5 * s, top + length * 0.08), (9 * s, top + length * 0.18), (5 * s, collar)]), x, y, rot))
    if big:
        c.piece(hair, WHEAT, 5, 2)
        dip = c.poly(xf([(-20, top - 9), (20, top - 9), (20, top + length * 0.16), (5 * s, top + length * 0.18), (1 * s, top + length * 0.16), (-4 * s, top + length * 0.2), (-20, top + length * 0.17)], x, y, rot))
        c.piece(hair & dip, paint, 5, 2.4)
        c.outline(hair, WHEAT)
        c.outline(hair & dip, paint)
    else:
        c.piece(hair, paint, 1, 2)
    c.piece(c.poly(xf([(-5.4 * s, collar - 5 * s), (5.4 * s, collar - 5 * s), (4.8 * s, collar + 5 * s), (-4.8 * s, collar + 5 * s)], x, y, rot)), GOLD, 3 if big else 1, 2.6)


@logo("CRAFTING", "C", "big")
def crafting_c(c):
    # Each half of the ring is what one of the tools leaves behind
    carved = c.poly(arc(80, 80, 66, 100, 282) + arc(80, 80, 49, 282, 100))
    c.piece(carved, WOOD, 5, 2)
    for i in range(9):
        a = 116 + i * 18
        c.flat(c.line([polar(80, 80, 53, a), polar(80, 80, 62, a + 8)], 3, 1.4), WOOD, 0)
        c.flat(c.line([polar(80, 80, 53, a + 3), polar(80, 80, 61, a + 11)], 1), WOOD, 4)
    c.piece(c.poly(ribbon(arc(80, 80, 57, -78, 102), [3, 9, 8, 9.5, 8, 9])), BLUE, 6, 2.2, gain=4)
    for a, r in ((-60, 61), (-20, 54), (15, 61), (55, 54)):
        c.flat(c.line(arc(80, 80, r, a, a + 24), 1.4), BLUE, 3)
    brush(c, 88, 104, 134, 116, BLUE)
    chisel(c, 72, 56, -46, 116)


@logo("CRAFTING", "C", "small")
def crafting_c_small(c):
    # The two halves of the ring leave a gap where the tools point
    c.piece(c.poly(arc(16, 16, 15.4, 75, 215) + arc(16, 16, 12, 215, 75)), WOOD, 1, 3)
    c.piece(c.poly(arc(16, 16, 15.4, -105, 35) + arc(16, 16, 12, 35, -105)), BLUE, 1, 3)
    chisel(c, 12.5, 11.5, -45, 24)
    brush(c, 19.5, 20.5, 135, 24, BLUE)


# ENCHANTING: a book with a faint blue glow -----------------------------------------------------------------------------------------------------------

RUNES = [[[(0, -1), (0, 1)], [(0, -1), (0.65, -0.45), (0, 0.05)]], [[(-0.5, 1), (-0.5, -1), (0.5, 1), (0.5, -1)]], [[(-0.6, -0.6), (0, -1), (0.6, -0.6)], [(0, -1), (0, 1)]],
         [[(-0.5, -1), (0.5, 0), (-0.5, 1)], [(0.5, -1), (0.5, 0)]], [[(0, -1), (0.6, -0.2), (0, 0.6), (-0.6, -0.2), (0, -1)], [(0, 0.6), (0, 1)]], [[(-0.5, -1), (-0.5, 1)], [(-0.5, -0.1), (0.5, -0.8)], [(-0.5, -0.1), (0.5, 0.9)]]]


def rune(c, which, x, y, r, width=2.4, rot=0, glow=True):
    shape = c.blank()
    for stroke in RUNES[which]:
        shape |= c.line(xf(stroke, x, y, rot, r), width)
    if glow:
        c.flat(shape.grow(1.6), CYAN, 0)
    c.flat(shape, CYAN, 4)


def halo(c, shape, steps, start=1):
    """A faint glow around a shape: flat rings, brighter near it"""
    for i, distance in enumerate(steps):
        c.glow(shape.grow(distance), HALO, start + i, 90 + i * 55)


def closed_book(c, x, y, w, h, rot=0):
    """Seen from the front, with its pages on the right and below. Returns its shape"""
    def at(points):
        return c.poly(xf(points, x, y, rot))

    t = w * 0.13
    back = at([(-w / 2 + t, -h / 2 + t), (w / 2 + t, -h / 2 + t), (w / 2 + t, h / 2 + t), (-w / 2 + t, h / 2 + t)])
    front = at([(-w / 2, -h / 2), (w / 2, -h / 2), (w / 2, h / 2), (-w / 2, h / 2)])
    return front, back


def book(c, x, y, w, h, rot=0):
    front, back = closed_book(c, x, y, w, h, rot)
    t = w * 0.13

    def at(points):
        return c.poly(xf(points, x, y, rot))

    c.piece(back, BLUE, 3, 1)
    pages = at([(-w / 2 + t, h / 2 - 2), (w / 2 - 2, h / 2 - 2), (w / 2 - 2, -h / 2 + t), (w / 2 + t - 4, -h / 2 + t + 3), (w / 2 + t - 4, h / 2 + t - 4), (-w / 2 + t, h / 2 + t - 4)])
    c.flat(pages, PAPER, 3)
    for i in (0.3, 0.55, 0.8):
        c.flat(c.line(xf([(-w / 2 + t, h / 2 + (t - 4) * i), (w / 2 + (t - 4) * i, h / 2 + (t - 4) * i), (w / 2 + (t - 4) * i, -h / 2 + t)], x, y, rot), 1) & pages, PAPER, 0)
    c.outline(pages, PAPER)
    c.piece(front, BLUE, 4, 2)
    # The spine, a gold line around the cover and its corners
    c.piece(at([(-w / 2, -h / 2), (-w / 2 + w * 0.13, -h / 2), (-w / 2 + w * 0.13, h / 2), (-w / 2, h / 2)]), BLUE, 4, 1.6)
    for i in (-0.36, 0.0, 0.36):
        c.piece(at([(-w / 2 - 1, h * i - 3), (-w / 2 + w * 0.13, h * i - 3), (-w / 2 + w * 0.13, h * i + 3), (-w / 2 - 1, h * i + 3)]), GOLD, 2, 2.4)
    a, b, d = -w / 2 + w * 0.2, w / 2 - w * 0.07, h / 2 - w * 0.07
    c.flat(at([(a, -d), (b, -d), (b, d), (a, d)]) - at([(a + 2, -d + 2), (b - 2, -d + 2), (b - 2, d - 2), (a + 2, d - 2)]), GOLD, 2)
    k = w * 0.2
    for sy in (-1, 1):
        c.piece(at([(w / 2, sy * h / 2), (w / 2 - k, sy * h / 2), (w / 2, sy * (h / 2 - k))]), GOLD, 3, 3)


@logo("ENCHANTING", "C", "big")
def enchanting_c(c):
    def wisp(points, width, front):
        body = c.poly(ribbon(curve(points), [0.5, width * 0.5, width * 0.8, width, width * 0.55]))
        head = points[-1]
        body |= c.circle(*head, width * 1.15)
        c.glow(body.grow(2.4), HALO, 1, 110)
        c.piece(body, CYAN, 5, 3)
        for dx in (-0.4, 0.4):
            c.flat(c.circle(head[0] + dx * width, head[1] - width * 0.1, width * 0.2, width * 0.32), CYAN, 0)

    wisp([(140, 134), (152, 96), (140, 52), (112, 26), (78, 18)], 7, False)
    front, back = closed_book(c, 78, 80, 66, 86, 16)
    halo(c, front | back, (12, 8, 4))
    book(c, 78, 80, 66, 86, 16)
    rune(c, 5, 83, 82, 15, 3.4, 16)
    wisp([(18, 28), (8, 66), (18, 108), (48, 138), (90, 142)], 8, True)
    wisp([(116, 152), (138, 146), (148, 128), (144, 110)], 5, True)
    for x, y in ((34, 20), (136, 24), (24, 142), (52, 8), (10, 122)):
        c.flat(c.poly([polar(x, y, 4 if k % 2 == 0 else 1.2, k * 45) for k in range(8)]), CYAN, 1)


@logo("ENCHANTING", "C", "small")
def enchanting_c_small(c):
    def at(points):
        return c.poly(xf(points, 16, 16, 14))

    shape = at([(-7, -9), (8, -9), (8, 10), (-7, 10)])
    halo(c, shape, (1.4,), 1)
    c.flat(at([(-6, 7), (8, 7), (8, 10), (-6, 10)]) | at([(5, -8), (8, -8), (8, 10), (5, 10)]), PAPER, 3)
    c.outline(shape, BLUE)
    c.flat(at([(-7, -9), (6, -9), (6, 7.6), (-7, 7.6)]), BLUE, 2, True)
    c.flat(at([(-5.6, -8), (-4.4, -8), (-4.4, 6.8), (-5.6, 6.8)]), GOLD, 3)
    c.dots("4..4 4.4. 44.. 4.4. 4..4", 15, 13, CYAN)
    # Two wisps that chase each other
    for flip in (False, True):
        points = [(x if not flip else 32 - x, y if not flip else 32 - y) for x, y in ((4.5, 5), (2.2, 12), (2.6, 19), (6, 26))]
        c.piece(c.poly(ribbon(curve(points), [0.5, 0.9, 1.6, 1.9])) | c.circle(*points[-1], 2.8), CYAN, 1, 4)
        c.dots("0.0", round(points[-1][0]) - 2 + flip, round(points[-1][1]) - 1, CYAN)
