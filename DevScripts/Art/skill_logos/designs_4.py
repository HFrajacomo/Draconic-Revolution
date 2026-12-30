"""Smithing, Thievery and Transmuting"""
from parts import *


# SMITHING: an anvil ----------------------------------------------------------------------------------------------------------------------------------

def anvil(c, x, y, s):
    """Seen from the side, with its horn on the left. s is half of the width of its body"""
    def at(points):
        return c.poly(xf(points, x, y, 0, s))

    foot = at([(-0.62, 0.62), (-0.55, 0.42)] + curve([(-0.45, 0.4), (-0.2, 0.22), (-0.17, 0.0), (-0.3, -0.16)]) + curve([(0.6, -0.16), (0.42, 0.0), (0.44, 0.22), (0.7, 0.4)]) + [(0.8, 0.42), (0.87, 0.62)])
    c.piece(foot, IRON, int(s * 0.2), 2.4, gain=3.6)
    c.piece(at([(-0.68, 0.5), (0.93, 0.5), (0.93, 0.66), (-0.68, 0.66)]), IRON, 3, 2.6)
    horn = at(curve([(-0.5, -0.55), (-0.9, -0.55), (-1.38, -0.46)]) + curve([(-1.38, -0.46), (-1.08, -0.3), (-0.74, -0.19), (-0.42, -0.1)]))
    c.piece(horn, IRON, int(s * 0.16), 2.6, gain=4)
    c.piece(at([(-0.52, -0.5), (1.08, -0.5), (1.08, -0.3), (0.86, -0.1), (-0.52, -0.1)]), IRON, 4, 2.6)
    c.piece(at([(-0.6, -0.62), (1.14, -0.62), (1.14, -0.46), (-0.6, -0.46)]), STEEL, 3, 2)
    c.flat(at([(-0.56, -0.6), (1.1, -0.6), (1.1, -0.56), (-0.56, -0.56)]), STEEL, 4)
    c.flat(at([(0.8, -0.62), (0.94, -0.62), (0.94, -0.56), (0.8, -0.56)]), IRON, 0)


SMALL_ANVIL = """
    oooooooooooooooooooooooooo
    o444444444444444444444444o
    .oo33333332222222222222221
    ...oo43332222222222221111o
    .....ooo4322222222211ooooo
    ........oo3222222110......
    ..........o322221o........
    ..........o322221o........
    ..........o322221o........
    .........o33222110o.......
    .......oo3332222110oo.....
    ......o44333222221110o....
    ......o32222222111100o....
    ......oooooooooooooooo...."""


def hammer(c, x, y, rot, s):
    """x, y is the middle of its head. The handle goes down before it's turned"""
    big = s > 12
    handle = c.line(xf([(0, 0), (0, 3.1)], x, y, rot, s), 0.36 * s if big else 3, 0.46 * s if big else 3)
    c.piece(handle, WOOD, 4 if big else 1, 2, gain=3.6)
    if big:
        c.piece(c.line(xf([(0, 2.3), (0, 3.05)], x, y, rot, s), 0.5 * s), LEATHER, 4)
    c.piece(c.poly(xf([(-0.9, -0.45), (0.9, -0.45), (0.9, 0.45), (-0.9, 0.45)], x, y, rot, s)), STEEL, 5 if big else 1, 2 if big else 3)
    if big:
        for side in (-1, 1):
            c.piece(c.poly(xf([(side * 0.8, -0.58), (side * 1.15, -0.58), (side * 1.15, 0.58), (side * 0.8, 0.58)], x, y, rot, s)), STEEL, 3, 2.4)
        c.piece(c.poly(xf([(-0.26, -0.53), (0.26, -0.53), (0.26, 0.53), (-0.26, 0.53)], x, y, rot, s)), GOLD, 3, 2.4)


def sparks(c, x, y, r, seed=1):
    burst = c.poly([polar(x, y, r if i % 2 == 0 else r * 0.38, i * 22.5 + 8) for i in range(16)])
    c.flat(burst, FIRE, 3, True)
    c.flat(c.poly([polar(x, y, r * 0.6 if i % 2 == 0 else r * 0.24, i * 22.5 + 8) for i in range(16)]), FIRE, 5)


@logo("SMITHING", "B", "big")
def smithing_b(c):
    anvil(c, 80, 118, 56)
    # A blade being forged
    c.piece(c.poly([(38, 77), (112, 77), (124, 80), (112, 84), (38, 84)]), FIRE, 3, 3)
    c.piece(c.line([(26, 80), (40, 80)], 5), IRON, 2)
    hammer(c, 82, 44, -38, 20)
    sparks(c, 72, 72, 19)
    for x, y, r in ((40, 58, 5), (52, 40, 4), (28, 40, 3), (108, 62, 4), (124, 66, 3), (18, 62, 3), (40, 24, 3), (56, 18, 2.4)):
        c.flat(c.poly([polar(x, y, r if k % 2 == 0 else r * 0.4, k * 45) for k in range(8)]), FIRE, 3 if r > 3 else 2)


@logo("SMITHING", "B", "small")
def smithing_b_small(c):
    c.dots(SMALL_ANVIL, 3, 18, IRON)
    c.dots("444444444444444444444444", 4, 19, STEEL)
    hammer(c, 17, 8, -42, 5)
    c.dots("3.4.3 .454. 45554 .454.", 9, 14, FIRE)
    c.dots("4", 6, 12, FIRE), c.dots("3", 3, 14, FIRE), c.dots("4", 7, 7, FIRE), c.dots("3", 18, 15, FIRE), c.dots("3", 4, 9, FIRE)


# THIEVERY: two daggers -------------------------------------------------------------------------------------------------------------------------------

def dagger(c, x, y, rot, length, w):
    """x, y is the middle of its guard. The blade points up before it's turned"""
    big = w > 4
    side = curve([(-w * 0.75, 0), (-w * 0.62, -length * 0.2), (-w, -length * 0.55), (0, -length)])
    blade(c, [(0, 0)] + side, [(0, 0)] + [(-px, py) for px, py in side], x, y, rot)
    if big:
        c.flat(c.line(xf([(0, -w), (0, -length * 0.6)], x, y, rot), 2.6, 1.4), STEEL, 0)
    grip = length * 0.5 if big else length * 0.42
    handle = c.line(xf([(0, 0), (0, grip)], x, y, rot), w * 0.95 if big else 3)
    c.piece(handle, SHADOW if not big else LEATHER, 3 if big else 1, 1.6 if big else 3)
    if big:
        for i in range(1, 6):
            c.flat(c.line(xf([(-w, i * grip / 6 + 1.6), (w, i * grip / 6 - 1.6)], x, y, rot), 1.3) & handle.grow(-1), LEATHER, 0)
        c.piece(c.circle(*xf([(0, grip + w * 0.4)], x, y, rot)[0], w * 0.68), IRON, 4, 3)
        c.piece(c.circle(*xf([(0, grip + w * 0.4)], x, y, rot)[0], w * 0.32), BLOOD, 2, 3)
    guard = c.line(xf(curve([(-w * 1.9, w * 0.5), (-w * 0.9, 0), (w * 0.9, 0), (w * 1.9, w * 0.5)] if big else [(-w * 1.6, 0), (w * 1.6, 0)]), x, y, rot), w * 0.62 if big else 3)
    c.piece(guard, IRON if big else GOLD, 3 if big else 1, 3)


@logo("THIEVERY", "B", "big")
def thievery_b(c):
    dagger(c, 52, 98, 10, 94, 12)
    dagger(c, 108, 62, 190, 94, 12)


@logo("THIEVERY", "B", "small")
def thievery_b_small(c):
    dagger(c, 9.5, 20.5, 8, 19, 3)
    dagger(c, 22.5, 11.5, 188, 19, 3)


# TRANSMUTING: a white circle with straight lines inside ----------------------------------------------------------------------------------------------

class Lines:
    """White lines with a single dark edge around all of them, so they can be seen on paper. Small ones are on a dark disc, as their edges would touch"""
    def __init__(self, c, width):
        self.c, self.width, self.shape = c, width, c.blank()

    def circle(self, x, y, r, width=None):
        w = (width or self.width) / 2
        self.shape |= self.c.circle(x, y, r + w) - self.c.circle(x, y, r - w)

    def polygon(self, x, y, r, sides, rot=0, width=None):
        points = [polar(x, y, r, rot - 90 + i * 360 / sides) for i in range(sides)]
        for a, b in zip(points, points[1:] + points[:1]):
            self.line(a, b, width)

    def line(self, a, b, width=None):
        self.shape |= self.c.line([a, b], width or self.width)

    def clear(self, x, y, r):
        """Empties a circle, to draw another one inside"""
        self.shape -= self.c.circle(x, y, r)

    def paint(self):
        c, big = self.c, self.c.size > 32
        if big:
            c.flat(self.shape.grow(1.5), WHITE, 0)
            c.outline(self.shape.grow(1.5), WHITE)
            c.piece(self.shape, WHITE, 2, 3, False)
        else:
            c.flat(c.circle(16, 16, 16), BLUEGRAY, 0, True)
            c.flat(self.shape, WHITE, 4)


@logo("TRANSMUTING", "C", "big")
def transmuting_c(c):
    lines = Lines(c, 3.6)
    lines.circle(80, 80, 74), lines.circle(80, 80, 52, 2.2)
    lines.polygon(80, 80, 74, 4, 0), lines.polygon(80, 80, 74, 4, 45)
    for i in range(4):
        lines.line(polar(80, 80, 73, i * 45), polar(80, 80, 73, i * 45 + 180), 1.8)
    lines.clear(80, 80, 28), lines.circle(80, 80, 28, 3.4)
    lines.polygon(80, 80, 27, 3, 0, 2.6), lines.circle(80, 80, 13, 2.2)
    lines.paint()


def octagram(c, ground, square, diamond, ring):
    """The circle of the design C in 32 pixels: every pixel is placed by its distance to the middle, so its eight sides are the same"""
    middle = 15.5
    for x in range(32):
        for y in range(32):
            dx, dy = abs(x - middle), abs(y - middle)
            far, r = dx + dy, math.hypot(dx, dy)
            if r > 16:
                continue
            on_square, on_diamond = max(dx, dy) == 9.5, far == 14
            inside = (max(dx, dy) < 9.5) + (far < 14)
            put = None
            if r > 15:
                put = (BLUEGRAY, None)
            elif r > 13.7:
                put = ring
            elif r < 6.1:
                put = square if r > 5 else (BLUEGRAY, None) if far > 3 else (WHITE, 4) if far > 1 else (CYAN, 3)
            elif on_diamond:
                put = diamond
            elif on_square:
                put = square
            elif min(dx, dy) == 0.5 and r < 13 and ground:
                put = (BLUEGRAY, 2)
            elif ground:
                put = (BLUEGRAY, max(0, inside - 1)) if inside else (BLUEGRAY, None)
            if put:
                material, tone = put
                c.colors[(x, y)] = (material, material.outline if tone is None else material.tones[tone])


@logo("TRANSMUTING", "C", "small")
def transmuting_c_small(c):
    octagram(c, True, (WHITE, 4), (WHITE, 1), (WHITE, 4))
