"""Pieces that more than one logo has"""
import math
import random

from pixel_tools import *
from registry import logo


def lit(angle):
    """Tone of a flat face that looks towards this angle (0 is right, 90 is down): 4 when it looks at the light, 1 when it looks away"""
    facing = math.cos(math.radians(angle - 230))
    return 4 if facing > 0.5 else 3 if facing > 0 else 2 if facing > -0.6 else 1


def blade(c, points_left, points_right, x, y, rot, material=STEEL):
    """A blade with two flat faces, whose middle line goes up before it's turned"""
    left, right = c.poly(xf(points_left, x, y, rot)), c.poly(xf(points_right, x, y, rot))
    a, b = lit(180 + rot), lit(rot)
    c.flat(left, material, a), c.flat(right, material, b if b != a else b - 1)
    c.outline(left | right, material)


def sword(c, x, y, rot, length, w):
    """The middle of the guard is at x, y, and w is half of the width of the blade"""
    big = w > 4
    tip = w * 1.9
    grip = w * 3.3 if big else w * 2.4
    blade(c, [(0, 0), (-w, 0), (-w * 0.86, -length + tip), (0, -length)], [(0, 0), (w, 0), (w * 0.86, -length + tip), (0, -length)], x, y, rot)
    if big:
        c.flat(c.line(xf([(0, -w), (0, -length * 0.62)], x, y, rot), w * 0.42, w * 0.3), STEEL, 0)
    handle = c.line(xf([(0, 0), (0, grip)], x, y, rot), w * 1.05, w * 0.9)
    c.piece(handle, LEATHER, 3 if big else 1)
    if big:
        for i in range(1, 5):
            c.flat(c.line(xf([(-w * 0.5, i * grip / 5 + w * 0.12), (w * 0.5, i * grip / 5 - w * 0.2)], x, y, rot), 1.2) & handle, LEATHER, 0)
    c.piece(c.circle(*xf([(0, grip + w * 0.4)], x, y, rot)[0], w * 0.75 if big else 1.6), GOLD, 4 if big else 1)
    guard = c.line(xf(curve([(-w * 2.7, -w * 0.45), (-w * 1.3, 0), (w * 1.3, 0), (w * 2.7, -w * 0.45)]), x, y, rot), w * 0.85 if big else 3)
    if big:
        guard |= c.circle(*xf([(-w * 2.7, -w * 0.45)], x, y, rot)[0], w * 0.6) | c.circle(*xf([(w * 2.7, -w * 0.45)], x, y, rot)[0], w * 0.6)
    c.piece(guard, GOLD, 3 if big else 1)


def drop(c, x, y, r, material, rot=0):
    """A drop whose round part is at x, y. Its tip points up before it's turned"""
    right = [(0, -2.05), (0.2, -1.5), (0.6, -0.85), (0.93, -0.3), (1, 0.12), (0.72, 0.72), (0, 1)]
    shape = c.poly(xf(curve(right) + curve([(-px, py) for px, py in right[::-1]]), x, y, rot, r))
    c.piece(shape, material, max(2, int(r * 0.55)), 2, gain=3.6)
    if r > 12:
        c.flat(c.blob(xf([(-0.62, -0.1), (-0.42, -0.5), (-0.24, -0.72), (-0.3, -0.35), (-0.45, 0.12)], x, y, rot, r)), material, 4)
        c.flat(c.circle(x - 0.5 * r, y + 0.36 * r, r * 0.07), material, 4)
        c.flat(c.line(arc(x, y, r * 0.78, 25, 80), r * 0.05, r * 0.1), material, 3)
    elif r > 4:
        c.flat(c.circle(x - r * 0.35, y - r * 0.15, max(0.8, r * 0.16)), material, 4)


def tongue(x, y, w, h, lean=0.0):
    """A flame standing on x, y"""
    return [(x + px * w, y + py * h) for px, py in curve([(-0.5, -0.12), (-0.42, -0.4), (-0.16 + lean * 0.4, -0.68), (0.02 + lean, -1)])
            + curve([(0.02 + lean, -1), (0.2 + lean * 0.6, -0.72), (0.46, -0.42), (0.5, -0.14), (0.26, 0), (-0.26, 0), (-0.5, -0.12)])]


def fire(c, tongues, layers=((1, 1), (0.72, 2), (0.46, 3), (0.24, 4))):
    """Flames of several tongues: x, y, width, height and lean of each. Every layer is smaller and brighter than the one around it"""
    for i, (scale, tone) in enumerate(layers):
        shape = c.blank()
        for x, y, w, h, lean in tongues:
            shape |= c.poly(tongue(x, y - (1 - scale) * h * 0.05, w * scale, h * scale, lean))
        c.flat(shape, FIRE, tone, outline=i == 0)


def ribbon(points, widths):
    """The outline of a body that follows a line. widths are its half widths along the way"""
    left, right = [], []
    for i, (x, y) in enumerate(points):
        a, b = points[max(0, i - 1)], points[min(len(points) - 1, i + 1)]
        length = math.dist(a, b) or 1
        nx, ny = (b[1] - a[1]) / length, -(b[0] - a[0]) / length
        at = i / (len(points) - 1) * (len(widths) - 1)
        k = min(int(at), len(widths) - 2)
        t = at - k
        t = t * t * (3 - 2 * t)
        w = widths[k] * (1 - t) + widths[k + 1] * t
        left.append((x + nx * w, y + ny * w))
        right.append((x - nx * w, y - ny * w))
    return left + right[::-1]


def shade(c, shape, material, tone, outline=True):
    """Paints a shape with the tone that the function gives for every pixel"""
    for x, y in shape.pixels():
        c.put([(x, y)], material, round(tone(x, y)))
    if outline:
        c.outline(shape, material)


def leaf(c, x, y, rot, length, width, material, bend=0.0, veins=True):
    """A leaf that grows up from x, y before it's turned"""
    spine = curve([(0, 0), (bend * 0.35, -0.35), (bend, -0.7), (bend * 2.1, -1)])
    spine = xf(spine, x, y, rot, length)
    widths = [0.02, 0.62, 1, 0.78, 0.4, 0.02]
    both = ribbon(spine, [w * width / 2 for w in widths])
    half = len(spine)
    whole = c.poly(both)
    c.piece(whole, material, max(2, int(width * 0.3)), 2.2, gain=2.6)
    side = c.poly(both[half:] + spine)
    dark = side if lit(rot) < lit(rot + 180) else c.poly(both[:half] + spine[::-1])
    for p in dark.pixels():
        if p in c.colors and c.colors[p][1] in material.tones:
            c.put([p], material, material.tones.index(c.colors[p][1]) - 1)
    c.outline(whole, material)
    if veins and length > 20:
        c.flat(c.line(spine[:-3], 1.6, 1), material, 4)
        for i in range(1, 5):
            at = spine[int(len(spine) * i / 5.5)]
            for sign in (-1, 1):
                end = xf([(sign * width * 0.3 * (1 - i * 0.13), -length * 0.13)], *at, rot)[0]
                c.flat(c.line([at, end], 1) & whole.grow(-1.5), material, 3 if sign < 0 else 1)
