"""Farming, Fishing, Mounting, Sorcery, Technology and Witchcraft"""
from parts import *


# FARMING: a sickle and grains ------------------------------------------------------------------------------------------------------------------------

def sickle(c, x, y, rot, s, flip=False):
    """x, y is where the blade leaves the handle. The handle goes down, and the blade is a hook over it, wide in its middle, whose tip points to the left"""
    big = s > 20
    back = curve([(0.09, 0.05), (0.42, -0.16), (0.72, -0.56), (0.78, -1.06), (0.5, -1.52), (-0.02, -1.7), (-0.56, -1.52), (-0.95, -1.02)])
    edge = curve([(-0.95, -1.02), (-0.56, -1.24), (-0.1, -1.31), (0.24, -1.16), (0.38, -0.86), (0.32, -0.54), (0.1, -0.28), (-0.09, -0.12)])
    near = [(a[0] * 0.62 + b[0] * 0.38, a[1] * 0.62 + b[1] * 0.38) for a, b in zip(edge, back[::-1])]
    steel = c.poly(xf(back + edge, x, y, rot, s, flip))
    c.piece(steel, STEEL, 4 if big else 1, 1.8 if big else 3, gain=2.6)
    if big:
        # The sharpened side
        c.flat(c.poly(xf(near + edge[::-1], x, y, rot, s, flip)) & steel.grow(-1), STEEL, 4)
        c.flat(c.line(xf(near, x, y, rot, s, flip), 1.2) & steel.grow(-1), STEEL, 1)
    handle = c.poly(xf(curve([(-0.12, 0), (-0.17, 0.3), (-0.12, 0.66), (-0.19, 1.0)]) + curve([(0.19, 1.0), (0.12, 0.66), (0.17, 0.3), (0.12, 0)]), x, y, rot, s, flip))
    if not big:
        handle = c.line(xf([(0, 0), (0, 0.98)], x, y, rot, s, flip), 3.6)
    c.piece(handle, WOOD, int(s * 0.12) if big else 1, 2 if big else 3, gain=3.6)
    if big:
        for i in (0.34, 0.44):
            c.flat(c.line(xf([(-0.3, i), (0.3, i)], x, y, rot, s, flip), 1.4) & handle.grow(-1), WOOD, 0)
        c.piece(c.line(xf([(-0.11, 0.98), (0.11, 0.98)], x, y, rot, s, flip), s * 0.15), WOOD, 3, 2)
    c.piece(c.line(xf([(-0.1, 0.02), (0.1, 0.02)], x, y, rot, s, flip), s * 0.17 if big else 3), GOLD, 3 if big else 1, 2.4 if big else 3)


def wheat(c, points, r, rows, stem=3.0):
    """An ear of wheat at the end of a curved stem. r is the size of the grains"""
    path = curve(points, steps=16)
    c.piece(c.line(path, stem, stem * 0.8), WHEAT, 1, 2)
    end, before = path[-1], path[-6]
    heading = math.degrees(math.atan2(end[1] - before[1], end[0] - before[0])) + 90
    for j in range(rows):
        base = xf([(0, -j * r * 1.35)], *end, heading)[0]
        for side in (-1, 1):
            c.flat(c.line([base, xf([(side * r * (2.3 - j * 0.12), -r * 3.4)], *base, heading)[0]], 1), WHEAT, 1)
        for side in (-1, 1):
            shape = xf([(0, 0.2), (0.45, -0.3), (0.42, -1), (0, -1.6), (-0.42, -1), (-0.45, -0.3)], 0, 0, side * 32, r * 1.05)
            shift = xf([(side * r * 0.42, 0)], *base, heading)[0]
            c.piece(c.blob(xf(shape, *shift, heading)), WHEAT, max(1, int(r * 0.4)), 2.4)
    tip = xf([(0, -rows * r * 1.35)], *end, heading)[0]
    c.piece(c.blob(xf([(0, 0.3), (0.45, -0.4), (0.3, -1.2), (0, -1.7), (-0.3, -1.2), (-0.45, -0.4)], *tip, heading, r)), WHEAT, max(1, int(r * 0.4)), 2.8)


def grain(c, x, y, r, rot):
    c.piece(c.circle(x, y, r * 0.6, r, rot), WHEAT, max(1, int(r * 0.6)), 2.6)
    c.flat(c.line(xf([(0, -r * 0.6), (0, r * 0.6)], x, y, rot), 1), WHEAT, 0)


def ear(c, x, y, rot, rows):
    """A small ear of wheat, that grows up from x, y before it's turned"""
    shape, places = c.blank(), []
    for j in range(rows):
        for side in (-1, 1):
            places.append((*xf([(side * 1.7, -j * 2.5)], x, y, rot)[0], side))
    places.append((*xf([(0, -rows * 2.5)], x, y, rot)[0], 1))
    for px, py, side in places:
        shape |= c.circle(px, py, 2.2)
    c.flat(shape, WHEAT, 0, True)
    for px, py, side in places:
        c.flat(c.circle(px - 0.2, py - 0.2, 1.1), WHEAT, 4 if side < 0 else 3)


@logo("FARMING", "D", "big")
def farming_d(c):
    wheat(c, [(140, 152), (116, 122), (90, 94), (72, 78)], 10, 4, 4)
    sickle(c, 62, 102, 40, 57)


@logo("FARMING", "D", "small")
def farming_d_small(c):
    c.piece(c.line([(28, 30), (13, 15)], 2.6), WHEAT, 1, 3)
    ear(c, 14, 16, -45, 4)
    sickle(c, 12, 20, 40, 11.5)


# FISHING: a fish caught by a fishing rod -------------------------------------------------------------------------------------------------------------

def fish(c, x, y, rot, s):
    """A simple fish, whose mouth is on the left before it's turned. s is half of its length, without the tail"""
    big = s > 20

    def at(points):
        return c.poly(xf(points, x, y, rot, s))

    c.piece(at(curve([(0.66, -0.06), (0.98, -0.36), (1.32, -0.5)]) + curve([(1.32, -0.5), (1.16, 0), (1.32, 0.5)]) + curve([(1.32, 0.5), (0.98, 0.36), (0.66, 0.06)])), FISH, 4 if big else 1, 1.4 if big else 2)
    c.piece(at(curve([(-0.3, -0.4), (0.02, -0.76), (0.42, -0.7)]) + [(0.5, -0.24)]), FISH, 3 if big else 1, 1.2)
    back = curve([(-1, 0.02), (-0.72, -0.32), (-0.2, -0.5), (0.4, -0.34), (0.86, -0.08)])
    belly = curve([(0.86, 0.08), (0.4, 0.34), (-0.2, 0.48), (-0.72, 0.34), (-1, 0.06)])
    body = at(back + belly)
    c.piece(body, FISH, int(s * 0.3) if big else 2, 2.2, gain=3.4)
    light = at(curve([(-1, 0.1), (-0.5, 0.2), (0.1, 0.18), (0.9, 0.02)]) + [(0.9, 0.7), (-1, 0.7)]) & body
    c.flat(light, FISH, 4)
    if big:
        c.flat(at(curve([(-1, 0.3), (-0.2, 0.38), (0.5, 0.24), (0.86, 0.1)]) + [(0.9, 0.7), (-1, 0.7)]) & body, FISH, 3)
        c.flat(c.line(xf(curve([(-0.42, -0.36), (-0.3, -0.02), (-0.42, 0.34)]), x, y, rot, s), 2.4) & body, FISH, 0)
        c.piece(at(curve([(-0.14, 0.08), (0.16, 0.06), (0.36, 0.26)]) + curve([(0.36, 0.26), (0.08, 0.3), (-0.14, 0.16)])), FISH, 2, 1.4)
        c.flat(c.line(xf(curve([(-0.98, 0.08), (-0.84, 0.13), (-0.72, 0.1)]), x, y, rot, s), 1.8) & body, FISH, 0)
    c.outline(body, FISH)
    ex, ey = xf([(-0.63, -0.1)], x, y, rot, s)[0]
    if big:
        c.flat(c.circle(ex, ey, s * 0.12), WHITE, 4, True), c.flat(c.circle(ex, ey, s * 0.066), SHADOW, 0)
    else:
        c.flat(c.rect(int(ex), int(ey), int(ex) + 1, int(ey) + 1), SHADOW, 0)
    return xf([(-0.96, 0.06)], x, y, rot, s)[0]


def rod(c, points, width, side=1):
    path = curve(points, steps=16)
    big = width > 3
    c.piece(c.line(path, width, width * 0.4 if big else 1.8), WOOD, 2 if big else 1, 2.4 if big else 3)
    grip = path[:max(3, len(path) // 4)]
    c.piece(c.line(grip, width * 1.5), LEATHER, 3 if big else 1, 2)
    if big:
        for i in range(1, 6):
            c.piece(c.circle(*path[len(grip) + i * (len(path) - len(grip)) // 6], 2.6), GOLD, 1, 3)
        x, y = path[len(grip) + 1]
        x, y = x + 8 * side, y + 6
        c.piece(c.circle(x, y, 9), STEEL, 4), c.piece(c.circle(x, y, 4), GOLD, 2, 3), c.flat(c.line([(x, y), (x + 9 * side, y + 7)], 2.4), IRON, 1)


def thread(c, points):
    path = curve(points, steps=14)
    c.flat(c.line(path, 1.4 if c.size > 32 else 1), STEAM, 4)
    if c.size > 32:
        c.flat(c.line([(x + 1, y) for x, y in path], 0.9), STEAM, 0)


def hook(c, x, y, s, flip=False):
    """Its curve is around x, y"""
    c.piece(c.line(xf(curve([(0, -1.5), (0, -0.3), (-0.4, 0.45), (-1.1, 0.4), (-1.3, -0.3)]), x, y, 0, s, flip), s * 0.42, s * 0.24), STEEL, 1, 3)


@logo("FISHING", "D", "big")
def fishing_d(c):
    rod(c, [(14, 152), (28, 100), (52, 44), (82, 16), (110, 16)], 7)
    thread(c, [(110, 17), (110, 34), (110, 54)])
    fish(c, 109, 94, 90, 40)
    hook(c, 110, 58, 7, True)
    for x, y in ((90, 146), (126, 150), (138, 130), (82, 124)):
        drop(c, x, y, 3.6, WATER)


@logo("FISHING", "D", "small")
def fishing_d_small(c):
    rod(c, [(2, 30), (5, 18), (10, 7), (16, 2.6), (22, 3)], 2.8)
    c.flat(c.rect(22, 4, 23, 11), STEAM, 4)
    fish(c, 22.5, 19, 90, 8.6)


# MOUNTING: a saddle, seen from its left side ---------------------------------------------------------------------------------------------------------

def stirrup(c, x, y, s, length):
    """Hangs from x, y"""
    big = s > 20
    c.piece(c.line([(x, y), (x, y + length)], s * 0.13 if big else 2.4), LEATHER, 2 if big else 1, 1 if big else 2)
    if big:
        c.piece(c.rect(x - s * 0.1, y + length * 0.42, x + s * 0.1, y + length * 0.42 + s * 0.16) - c.rect(x - s * 0.04, y + length * 0.42 + s * 0.05, x + s * 0.04, y + length * 0.42 + s * 0.11), GOLD, 1, 3)
    top, w, h = y + length, s * 0.25, s * 0.42
    outside = c.poly([(x - w * 0.3, top)] + curve([(x - w * 0.3, top), (x - w * 0.9, top + h * 0.45), (x - w, top + h)]) + [(x + w, top + h)] + curve([(x + w, top + h), (x + w * 0.9, top + h * 0.45), (x + w * 0.3, top)]))
    if big:
        inside = c.poly([(x, top + h * 0.16), (x - w * 0.62, top + h * 0.5), (x - w * 0.7, top + h * 0.76), (x + w * 0.7, top + h * 0.76), (x + w * 0.62, top + h * 0.5)])
        c.piece(outside - inside, STEEL, 2, 2.4)
    else:
        px, py = round(x), round(top)
        c.dots("..oo.. .o44o. o4oo3o o4..2o o4444o oooooo", px - 3, py, STEEL)


def saddle(c, x, y, s, seat=CLOTH, blanket=None, trim=GOLD, iron=False):
    """x, y is the middle of its seat. Its front is on the left"""
    big = s > 20

    def at(points):
        return c.poly(xf(points, x, y, 0, s))

    if blanket:
        cloth = at(curve([(-1.0, 0.02), (-0.4, -0.12), (0.4, -0.12), (1.06, 0.02)]) + [(1.12, 0.78), (0.5, 0.86), (-0.5, 0.86), (-1.08, 0.78)])
        if big:
            for i in range(17):
                px = x + (-1.03 + i * 0.13) * s
                c.piece(c.line([(px, y + s * 0.78), (px, y + s * (0.98 - abs(i - 8) * 0.006))], s * 0.06), trim, 1, 2.4)
        c.piece(cloth, blanket, int(s * 0.12) if big else 1, 2, gain=2.6)
        if big:
            c.flat((cloth.grow(-s * 0.06) - cloth.grow(-s * 0.13)) & at([(-2, 0.1), (2, 0.1), (2, 2), (-2, 2)]), trim, 3)
        else:
            c.flat(at([(-1.0, 0.62), (1.02, 0.62), (1.02, 0.7), (-1.0, 0.7)]).grow(0.3) & cloth.grow(-1), trim, 3)
    # The strap that goes under the horse, the flap over it and the stirrup over both
    if big:
        c.piece(c.line(xf([(0.34, 0.2), (0.34, 1.12)], x, y, 0, s), s * 0.17), LEATHER, 2, 1)
        c.piece(at([(0.22, 0.98), (0.46, 0.98), (0.46, 1.18), (0.22, 1.18)]) - at([(0.29, 1.04), (0.39, 1.04), (0.39, 1.12), (0.29, 1.12)]), GOLD, 1, 3)
    flap = at(curve([(-0.62, -0.1), (-0.78, 0.24), (-0.66, 0.62), (-0.3, 0.82), (0.12, 0.74), (0.32, 0.42), (0.42, -0.06)]))
    c.piece(flap, LEATHER, int(s * 0.14) if big else 1, 2, gain=3.4)
    if big:
        ring = flap.grow(-s * 0.07)
        edge = [p for p in ring.pixels() if any(n not in ring.pixels() for n in ((p[0] + 1, p[1]), (p[0] - 1, p[1]), (p[0], p[1] + 1), (p[0], p[1] - 1)))]
        c.put([p for p in edge if (p[0] + p[1]) % 4 < 2 and p[1] > y + s * 0.1], WHEAT, 3)
    skirt = at(curve([(-0.86, -0.28), (-0.92, 0.0), (-0.8, 0.2), (-0.3, 0.22), (0.4, 0.2), (0.94, 0.26), (1.04, 0.08), (1.0, -0.3)]))
    c.piece(skirt, LEATHER, int(s * 0.1) if big else 1, 1.4 if big else 2, gain=3.4)
    # The seat, high at both ends
    top = curve([(-0.94, -0.62), (-0.76, -0.7), (-0.58, -0.44), (-0.26, -0.22), (0.12, -0.2), (0.48, -0.36), (0.74, -0.74), (0.96, -0.86), (1.08, -0.74)])
    under = curve([(1.08, -0.74), (1.02, -0.36), (0.88, -0.08), (0.4, 0.06), (-0.3, 0.06), (-0.78, -0.02), (-0.92, -0.3), (-0.94, -0.62)])
    whole = at(top + under)
    c.piece(whole, LEATHER, int(s * 0.14) if big else 1, 2.4, gain=3.4)
    cushion = at(curve([(-0.62, -0.36), (-0.26, -0.15), (0.12, -0.13), (0.5, -0.28), (0.78, -0.62)]) + curve([(0.78, -0.62), (0.8, -0.3), (0.5, -0.06), (0.0, -0.02), (-0.4, -0.04), (-0.62, -0.18), (-0.62, -0.36)])) & whole
    if big:
        c.piece(cushion, seat, 4, 2.4, gain=3)
    else:
        c.flat(cushion.grow(0.5) & whole.grow(-1), seat, 2)
        c.flat(cushion.grow(0.5) & whole.grow(-1) & c.rect(0, 0, 32, y - s * 0.1), seat, 3)
    metal = STEEL if iron else trim
    if big:
        c.piece(c.line(xf(curve([(0.7, -0.68), (0.9, -0.82), (1.06, -0.72), (1.0, -0.36)]), x, y, 0, s), s * 0.09), metal, 2, 2.4)
        c.piece(c.line(xf(curve([(-0.94, -0.3), (-0.95, -0.6), (-0.78, -0.68), (-0.64, -0.5)]), x, y, 0, s), s * 0.09), metal, 2, 2.4)
        c.piece(c.circle(x - s * 0.84, y - s * 0.76, s * 0.12), metal, 4, 2.6)
        for i in (-0.7, 0.7):
            c.piece(c.circle(x + i * s, y + s * 0.1, s * 0.055), metal, 1, 3)
    else:
        c.piece(c.circle(x - s * 0.84, y - s * 0.68, 1.8), metal, 1, 3), c.piece(c.circle(x + s * 0.94, y - s * 0.72, 1.8), metal, 1, 3)
    stirrup(c, x - s * 0.16, y + s * 0.1, s, s * 0.74 if big else s * 0.62)


@logo("MOUNTING", "D", "big")
def mounting_d(c):
    saddle(c, 76, 68, 66)


@logo("MOUNTING", "D", "small")
def mounting_d_small(c):
    saddle(c, 15, 13, 13.6)


def horseshoe(c, x, y, r, width):
    big = r > 20
    a, b = 122, 418
    shape = c.poly(arc(x, y, r, a, b, r * 1.08) + arc(x, y, r - width, b - 6, a + 6, (r - width) * 1.1))
    for angle in (a + 4, b - 4):
        shape |= c.circle(x + (r - width * 0.5) * math.cos(math.radians(angle)), y + (r - width * 0.5) * 1.08 * math.sin(math.radians(angle)), width * 0.62)
    c.piece(shape, STEEL, int(width * 0.4) if big else 1, 2 if big else 3, gain=3.6)
    if big:
        middle = r - width * 0.5
        c.flat(c.line(arc(x, y, middle, 140, 400, middle * 1.09), 3), STEEL, 0)
        for i in range(8):
            t = 150 + i * 34.3
            c.flat(c.circle(x + middle * math.cos(math.radians(t)), y + middle * 1.09 * math.sin(math.radians(t)), 3), IRON, 0)


# SORCERY: five colored orbs connected to each other -------------------------------------------------------------------------------------------------

def orb(c, x, y, r, material):
    """A plain ball with a light on it"""
    big = c.size > 32
    if not big:
        c.flat(c.circle(x, y, r), material, 2, True), c.flat(c.circle(x - r * 0.12, y - r * 0.12, r * 0.5), material, 3)
        c.flat(c.circle(x - r * 0.26, y - r * 0.26, r * 0.26), material, 5)
        return
    c.ball(x, y, r, material, tone=2.9 if material in (AIR, WHITE) else 2.2, gain=3)
    c.flat(c.circle(x - r * 0.38, y - r * 0.42, r * 0.24, r * 0.15, -42), material, 5)
    c.flat(c.line(arc(x, y, r * 0.78, 20, 75), r * 0.05, r * 0.1), material, 3)


def band(c, paths, width):
    """Bands of light. Each path is its points and the material of each of its halves"""
    big = c.size > 32
    halves = []
    for points, first, second in paths:
        middle = len(points) // 2
        halves += [(points[:middle + 1], first), (points[middle:], second)]
    for part, material in halves:
        c.colors.update({p: (material, material.outline) for p in c.line(part, width).pixels()})
    for core, tone in ((width - 2.4, 2), (width * 0.42, 5)) if big else ((width - 2, 4),):
        for part, material in halves:
            c.flat(c.line(part, core), material, tone)


def around(x, y, distance, r, materials, start=-90):
    """Orbs in a circle"""
    return [(*polar(x, y, distance, start + i * 360 / len(materials)), r, material) for i, material in enumerate(materials)]


def circle_of_light(c, orbs, x, y, distance, width):
    """The orbs are on a circle that joins them"""
    step = 360 / len(orbs)
    band(c, [(arc(x, y, distance, -90 + i * step, -90 + (i + 1) * step), orbs[i][3], orbs[(i + 1) % len(orbs)][3]) for i in range(len(orbs))], width)
    for each in orbs:
        orb(c, *each)


ORBS = (RED, CYAN, PURPLE, WHITE, GREEN)


@logo("SORCERY", "O", "big")
def sorcery_o(c):
    circle_of_light(c, around(80, 83, 56, 21, ORBS), 80, 83, 56, 9)


@logo("SORCERY", "O", "small")
def sorcery_o_small(c):
    circle_of_light(c, around(16, 16.8, 11.2, 4.6, ORBS), 16, 16.8, 11.2, 3.4)


# TECHNOLOGY: blue-gray gears and magnets -------------------------------------------------------------------------------------------------------------

def gear_shape(c, x, y, r, teeth, rot=0):
    """Wide teeth with cut corners"""
    outline, step, root = [], 360 / teeth, r * 0.79
    for i in range(teeth):
        a = rot + i * step
        outline += [polar(x, y, root, a - step * 0.31), polar(x, y, r * 0.95, a - step * 0.22), polar(x, y, r, a - step * 0.16), polar(x, y, r, a + step * 0.16), polar(x, y, r * 0.95, a + step * 0.22), polar(x, y, root, a + step * 0.31)]
    return c.poly(outline) | c.circle(x, y, root)


def gear(c, x, y, r, teeth, rot=0, clip=None):
    """A thick gear: teeth around a rim, a sunken plate with round holes, and a hub"""
    big = r > 16

    def cut(shape):
        return shape & clip if clip else shape

    hole = c.circle(x, y, r * 0.15 if big else max(1.4, r * 0.2))
    c.piece(cut(gear_shape(c, x, y, r, teeth, rot) - hole), BLUEGRAY, max(3, int(r * 0.08)) if big else 1, 2.2 if big else 3, gain=3.8)
    if big:
        c.piece(cut(c.circle(x, y, r * 0.62) - hole), BLUEGRAY, 2, 0.9)
        for i in range(5):
            px, py = polar(x, y, r * 0.44, rot + i * 72 - 90)
            c.flat(cut(c.circle(px, py, r * 0.105)), IRON, 0, True), c.flat(cut(c.line(arc(px, py, r * 0.1, 20, 110), 1.2)), BLUEGRAY, 3)
        c.piece(cut(c.circle(x, y, r * 0.27) - hole), BLUEGRAY, 3, 3)
        for i in range(teeth):
            c.piece(cut(c.circle(*polar(x, y, r * 0.705, rot + i * 360 / teeth), max(1.4, r * 0.03))), STEEL, 1, 3)
    elif r > 9:
        c.flat(cut(c.circle(x, y, r * 0.58) - c.circle(x, y, r * 0.4)), BLUEGRAY, 0)


def horseshoe(c, x, y, rot, r, width, leg):
    """A magnet whose bend is around x, y and whose legs go down before it's turned"""
    big = c.size > 32

    def part(top, bottom):
        far = r + width
        return c.poly(xf([(-far, top), (far, top), (far, bottom), (-far, bottom)], x, y, rot))

    body = c.line(xf([(-r, leg + width)] + arc(0, 0, r, 180, 360) + [(r, leg + width)], x, y, rot), width) & part(-r - width, leg)
    tip = leg - width * (0.8 if big else 0.9)
    c.piece(body, MAGNET, int(width * 0.36) if big else 1, 2 if big else 2.6, gain=3.4)
    if big:
        c.flat(c.line(xf(arc(0, 0, r + width * 0.18, 200, 285), x, y, rot), width * 0.13), MAGNET, 4)
    c.piece(body & part(tip, leg), STEEL, int(width * 0.3) if big else 1, 2.4 if big else 3)


def force(c, points, width=3.0):
    """A line of the force of a magnet"""
    line = c.line(points, width)
    # Darker on icons, where it has no outline and must show on light slots
    c.flat(line, CYAN, 2 if c.size > 32 else 1, c.size > 32)
    if c.size > 32:
        c.flat(c.line(points, width * 0.35), CYAN, 4)


@logo("TECHNOLOGY", "H", "big")
def technology_h(c):
    # A gear with a magnet in its middle
    c.piece(gear_shape(c, 80, 80, 77, 10, 18), BLUEGRAY, 6, 2.2, gain=3.8)
    for i in range(10):
        c.piece(c.circle(*polar(80, 80, 56, i * 36), 2.6), STEEL, 1, 3)
    c.piece(c.circle(80, 80, 50), IRON, 4, 0.8)
    for r in (7, 14):
        force(c, arc(80, 101, r, 10, 170), 3.2)
    horseshoe(c, 80, 72, 0, 22, 17, 28)


@logo("TECHNOLOGY", "H", "small")
def technology_h_small(c):
    c.piece(gear_shape(c, 16, 16, 15.8, 8, 22.5), BLUEGRAY, 1, 3)
    c.flat(c.circle(16, 16, 10), IRON, 0, True)
    horseshoe(c, 16, 14, 0, 4.6, 4, 7.6)
    c.dots("4..4 .44.", 14, 22, CYAN)


# WITCHCRAFT: black magic of the moon -----------------------------------------------------------------------------------------------------------------


@logo("WITCHCRAFT", "E", "big")
def witchcraft_e(c):
    # An eclipse: flames of a violet light around a black moon
    def flames(r, reach, width, shift=0):
        shape = c.circle(80, 80, r)
        for i in range(14):
            a = i * 360 / 14 + shift
            size = reach * (1 if i % 2 == 0 else 0.62)
            shape |= c.poly(ribbon(curve([polar(80, 80, r * 0.8, a), polar(80, 80, r + size * 0.45, a + 7), polar(80, 80, r + size, a + 2)]), [width, width * 0.7, 0.3]))
        return shape

    c.flat(flames(53, 25, 9), PURPLE, 0, True), c.flat(flames(51, 19, 7), PURPLE, 2), c.flat(flames(50, 12, 5), VIOLET, 3), c.flat(c.circle(80, 80, 50.5), VIOLET, 4)
    c.ball(80, 80, 46, SHADOW, tone=1.2, gain=4.4)
    for x, y, r in ((62, 62, 9), (96, 58, 6), (98, 96, 11), (58, 98, 6), (78, 84, 5), (76, 112, 5), (112, 76, 4), (46, 78, 4)):
        c.flat(c.circle(x, y, r), SHADOW, 0), c.flat(c.line(arc(x, y, r - 0.6, 10, 130), 1.4), SHADOW, 4)
    c.flat(c.circle(80, 80, 48.5) - c.circle(84, 85, 48), VIOLET, 4)


@logo("WITCHCRAFT", "E", "small")
def witchcraft_e_small(c):
    def flames(r, reach, width):
        shape = c.circle(16, 16, r)
        for i in range(8):
            shape |= c.poly([polar(16, 16, r * 0.8, i * 45 - width), polar(16, 16, r + reach, i * 45), polar(16, 16, r * 0.8, i * 45 + width)])
        return shape

    c.flat(flames(11.4, 5, 17), PURPLE, 2, True), c.flat(flames(10.4, 3, 11), VIOLET, 3)
    c.flat(c.circle(16, 16, 9.2), SHADOW, 1), c.outline(c.circle(16, 16, 9.2), VIOLET, VIOLET.tones[4])
    c.dots("33 3.", 12, 17, SHADOW), c.dots("333 3.. 3..", 18, 18, SHADOW), c.dots("3", 19, 11, SHADOW), c.dots("3", 14, 21, SHADOW)
