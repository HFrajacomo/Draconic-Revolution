"""
Tools that draw the skill logos (see skill_logos.py): shapes, the colors of each material, and the shading of the pieces.

A Canvas is a small grid of pixels, where every pixel remembers its material. Shapes are drawn 4 to 8 times bigger and then cut to whole pixels, so there are
no half-transparent edges. Pieces are drawn from back to front, lit from the top left, in few flat tones, with a thin outline in a dark tint of their
own color.
"""
import math
import os
import random
import sys

from PIL import Image, ImageChops, ImageDraw, ImageFilter

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
import ui_grain

LIGHT = (-0.52, -0.62, 0.59)


class Material:
    """outline and tones (from dark to light) of a surface, plus the block its grain comes from and how strong the grain is"""
    def __init__(self, outline, tones, block="BASE_Stone", grain=0.3):
        self.outline = ui_grain.rgb(outline)
        self.tones = [ui_grain.rgb(t) for t in tones.split()]
        self.block, self.grain = block, grain


STEEL = Material("26252D", "6B6970 8F8C90 B1AFB1 CFCDCD EDEBE8", "BASE_Stone", 0.4)
IRON = Material("16151B", "2A2830 38363F 4A4751 625F69 85828A", "BASE_Cobblestone", 0.35)
SILVER = Material("3D3B45", "7E7C83 9A989E B4B3B7 CBCACD E2E1E1", "BASE_Stone", 0.75)
BLUEGRAY = Material("1F2935", "3E5064 536A80 6C859A 8DA5B6 BACBD6", "BASE_Stone", 0.5)
WOOD = Material("331C17", "56342C 704334 8B563F A66C4C C4906A", "BASE_Wood_Log_Side", 0.5)
DARKWOOD = Material("23130F", "3A211B 482A20 5C3829 744A35 936349", "BASE_Wood_Log_Side", 0.4)
GOLD = Material("3D2A12", "75572E 9A7B3F BC9C52 D9C068 FBE68C", "BASE_Moonstone", 0.5)
LEATHER = Material("2C1718", "4A2A28 623A34 7B4C40 95614F B58068", "BASE_Gravel", 0.6)
CLOTH = Material("3A1018", "651C27 862A2E A83A37 C5544A DE8068", "BASE_Hell_Marble", 0.35)
BLOOD = Material("34060F", "620D18 87151E AC2427 CC4038 F2897A", "BASE_Hell_Marble", 0.22)
PURPLE = Material("241040", "432068 623595 8453B8 A97CD4 DDC2F4", "BASE_Moonstone", 0.35)
VIOLET = Material("2C0E3A", "541A70 772A98 9A47BB BD74D8 E7B9F4", "BASE_Moonstone", 0.35)
GLASS = Material("3B505C", "7C9AA3 9DB9BF BCD3D5 D7E7E6 F6FCFA", "BASE_Limestone", 0.15)
YELLOW = Material("6B4510", "B07A22 D9A332 F4C945 FFE36E FFF6BE", "BASE_Limestone", 0.12)
GREEN = Material("16301F", "28522F 38723B 53924A 7AB35C B2D989", "BASE_Limestone", 0.35)
WITHERED = Material("2A2018", "4A3B2C 63503A 7E684A 9C855F BFAA80", "BASE_Gravel", 0.5)
WHEAT = Material("553714", "8C6428 B5862F D7AA45 EDCB70 FBE7A6", "BASE_Limestone", 0.3)
WHITE = Material("353446", "A3A2AE C0BFC8 DAD9DE EFEFF1 FFFFFF", "BASE_Limestone", 0.15)
SHADOW_RIM = ui_grain.rgb("8F62C6")    # Of small black magic, which would be lost on dark slots with the rim of the big one
SHADOW = Material("5B3A86", "0B0811 130F1C 1D162A 2C213F 48346A", "BASE_Gabbro", 0.4)
BLUE = Material("0E1C38", "1C3661 294F85 3E6EA8 6799CB A7D0EA", "BASE_Limestone", 0.25)
HALO = Material("4F86B8", "6FA9D6 8FC3E6 AED9F1 CDEBF8 EFFBFF", "BASE_Limestone", 0.08)
PAPER = Material("5E4C2A", "A98A62 C3A67E DAC09A EAD6B4 F8ECD2", "BASE_Limestone", 0.3)
EARTH = Material("2B1B14", "4A3325 5F4430 77573D 91704F AF8D68", "BASE_Dirt", 0.7)
WATER = Material("17395A", "28598A 3A79AE 5A9FCB 8FCBE3 DDF6FB", "BASE_Limestone", 0.2)
FISH = Material("1E333A", "3D626A 55828A 76A5A8 A3C9C4 DBEDE2", "BASE_Limestone", 0.25)
FIRE = Material("6E1B1E", "A53537 C7453A EA7C3F FFB54C FFE987 FFF9D6", "BASE_Hell_Marble", 0.12)
STEW = Material("5A2410", "8E3F18 B25A22 D07C34 E7A552 F8D58A", "BASE_Gravel", 0.4)
STEAM = Material("8C8A93", "ABAAB1 C0BFC5 D3D3D7 E4E4E6 F5F5F5", "BASE_Limestone", 0.12)
AIR = Material("4F6670", "93AEB8 B5CBD2 D3E2E5 EAF3F4 FFFFFF", "BASE_Limestone", 0.12)
RED = Material("4A0E12", "94141F BE232C DE3F3D F4796D FFDCD2", "BASE_Moonstone", 0.25)
MAGNET = Material("3A0D12", "7A1A22 A3262B C63A37 DD5C4E F5A48E", "BASE_Limestone", 0.25)
CYAN = Material("1D4A5C", "3D8ECB 5EA0CA 94D2E3 C2EEF5 F0FEFF", "BASE_Limestone", 0.15)


# Points ----------------------------------------------------------------------------------------------------------------------------------------------

def xf(points, x=0, y=0, rot=0, s=1, flip=False):
    """Moves points: mirrored, scaled, turned (degrees, clockwise) and then moved"""
    c, n = math.cos(math.radians(rot)), math.sin(math.radians(rot))
    result = []
    for px, py in points:
        px, py = (-px if flip else px) * s, py * s
        result.append((x + px * c - py * n, y + px * n + py * c))
    return result


def curve(points, closed=False, steps=10):
    """A smooth line through all the points"""
    n, result = len(points), []
    for i in range(n if closed else n - 1):
        if closed:
            p = [points[(i + k - 1) % n] for k in range(4)]
        else:
            p = [points[max(0, min(n - 1, i + k - 1))] for k in range(4)]
        for j in range(steps):
            t = j / steps
            result.append(tuple(0.5 * (2 * p[1][a] + (p[2][a] - p[0][a]) * t + (2 * p[0][a] - 5 * p[1][a] + 4 * p[2][a] - p[3][a]) * t * t
                          + (3 * p[1][a] - p[0][a] - 3 * p[2][a] + p[3][a]) * t ** 3) for a in (0, 1)))
    return result if closed else result + [points[-1]]


def arc(cx, cy, r, start, end, ry=None, rot=0, steps=60):
    """Points of an arc. 0 degrees is right and 90 is down"""
    points = [(r * math.cos(math.radians(start + (end - start) * i / steps)), (ry or r) * math.sin(math.radians(start + (end - start) * i / steps)))
              for i in range(steps + 1)]
    return xf(points, cx, cy, rot)


def polar(cx, cy, r, angle):
    return cx + r * math.cos(math.radians(angle)), cy + r * math.sin(math.radians(angle))


# Canvas ----------------------------------------------------------------------------------------------------------------------------------------------

class Canvas:
    def __init__(self, size, seed=0):
        self.size = size
        self.UP = 4 if size > 32 else 8     # How much bigger shapes are drawn before they're cut to pixels
        self.colors = {}        # (x, y): (material, color)
        self.faint = {}         # (x, y): opacity of the pixels of a glow. Only big logos have them
        self.random = random.Random(seed)

    # Shapes: big pictures that can be joined (|), cut (-) and crossed (&)
    def blank(self):
        return Shape(self, Image.new("L", (self.size * self.UP,) * 2))

    def poly(self, points):
        shape = self.blank()
        ImageDraw.Draw(shape.image).polygon([(x * self.UP, y * self.UP) for x, y in points], fill=255)
        return shape

    def blob(self, points):
        return self.poly(curve(points, True))

    def circle(self, cx, cy, r, ry=None, rot=0):
        return self.poly(arc(cx, cy, r, 0, 360, ry, rot, 90))

    def rect(self, x0, y0, x1, y1):
        return self.poly([(x0, y0), (x1, y0), (x1, y1), (x0, y1)])

    def line(self, points, width, end=None):
        """A thick line. With an end, its width changes along the way"""
        shape = self.blank()
        draw = ImageDraw.Draw(shape.image)
        end = width if end is None else end
        lengths = [math.dist(a, b) for a, b in zip(points, points[1:])]
        total, done = sum(lengths) or 1, 0
        for (a, b), length in zip(zip(points, points[1:]), lengths):
            steps = max(1, int(length * 3))
            for i in range(steps + 1):
                t = i / steps
                r = (width + (end - width) * (done + length * t) / total) / 2 * self.UP
                x, y = (a[0] + (b[0] - a[0]) * t) * self.UP, (a[1] + (b[1] - a[1]) * t) * self.UP
                draw.ellipse((x - r, y - r, x + r, y + r), fill=255)
            done += length
        return shape

    # Painting
    def put(self, pixels, material, tone):
        for p in pixels:
            self.colors[p] = (material, material.tones[max(0, min(len(material.tones) - 1, tone))])

    def outline(self, shape, material, color=None):
        pixels = shape.pixels()
        for x, y in pixels:
            if not all(n in pixels for n in ((x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1))):
                self.colors[(x, y)] = (material, color or (SHADOW_RIM if material is SHADOW and self.size == 32 else material.outline))

    def flat(self, shape, material, tone=2, outline=False):
        """One flat tone"""
        self.put(shape.pixels(), material, tone)
        if outline:
            self.outline(shape, material)

    def glow(self, shape, material, tone, opacity):
        """Light with one flat tone. Big logos let the paper show through it"""
        pixels = shape.pixels()
        self.put(pixels, material, tone)
        if self.size > 32:
            for p in pixels:
                self.faint[p] = (material, opacity)

    def piece(self, shape, material, depth=None, tone=2, outline=True, gain=3.2, rough=0.0):
        """A piece with volume. depth is how many pixels its rounded edges take"""
        depth = depth or max(2, self.size // 20)
        pixels = shape.pixels()
        height = self.height(pixels, depth)
        wobble = ui_grain.Noise(2.5, self.random.random())
        for x, y in pixels:
            dx = (height(x + 1, y) - height(x - 1, y)) / 2
            dy = (height(x, y + 1) - height(x, y - 1)) / 2
            lit = (-dx * LIGHT[0] - dy * LIGHT[1] + LIGHT[2]) / math.sqrt(dx * dx + dy * dy + 1)
            value = tone + (lit - LIGHT[2]) * gain + (wobble.at(x, y) - 0.5) * rough
            self.put([(x, y)], material, round(value))
        if outline:
            self.outline(shape, material)

    def ball(self, cx, cy, r, material, clip=None, tone=2.1, outline=True, gain=3.4):
        """A sphere, or the part of it inside clip"""
        shape = self.circle(cx, cy, r)
        pixels = (shape & clip if clip else shape).pixels()
        for x, y in pixels:
            nx, ny = (x + 0.5 - cx) / r, (y + 0.5 - cy) / r
            nz = math.sqrt(max(0, 1 - nx * nx - ny * ny))
            lit = nx * LIGHT[0] + ny * LIGHT[1] + nz * LIGHT[2]
            self.put([(x, y)], material, round(tone + (lit - 0.55) * gain))
        if outline:
            self.outline(shape & clip if clip else shape, material)

    def dots(self, text, x, y, material):
        """Pixels drawn by hand: every digit of text is a tone, "o" is the outline and dots are empty"""
        for j, row in enumerate(text.split()):
            for i, c in enumerate(row):
                if c == "o":
                    self.colors[(x + i, y + j)] = (material, material.outline)
                elif c != ".":
                    self.put([(x + i, y + j)], material, int(c))

    def height(self, pixels, depth):
        """Rounded height of a shape: 0 out of it, growing for depth pixels towards its middle"""
        size = self.size + 8
        image = Image.new("L", (size, size))
        for x, y in pixels:
            if -4 <= x < self.size + 4 and -4 <= y < self.size + 4:
                image.putpixel((x + 4, y + 4), 255)
        total = Image.new("F", (size, size))
        levels = []
        for i in range(depth):
            levels.append(image.point(lambda v: 1 if v else 0, "L"))
            if i % 2:
                image = image.filter(ImageFilter.MinFilter(3))
            else:
                image = min_plus(image)
        steps = [math.sqrt(1 - (1 - i / depth) ** 2) * depth for i in range(depth + 1)]
        data = [0.0] * (size * size)
        for i, level in enumerate(levels):
            grow = steps[i + 1] - steps[i]
            for k, v in enumerate(level.tobytes()):
                if v:
                    data[k] += grow
        # Blurred by hand, as Pillow only blurs whole numbers
        scale = 250 / depth
        total = Image.new("L", (size, size))
        total.putdata([min(255, int(v * scale)) for v in data])
        blurred = total.filter(ImageFilter.GaussianBlur(max(0.6, depth / 4.5))).tobytes()
        return lambda x, y: blurred[(y + 4) * size + x + 4] / scale if -4 <= x < size - 4 and -4 <= y < size - 4 else 0

    # Result
    def image(self, scale=1):
        """The finished picture. When it's scaled, every pixel becomes a square with the grain of a block over it"""
        result = Image.new("RGBA", (self.size * scale,) * 2)
        grains = {}
        for (x, y), (material, color) in self.colors.items():
            if not (0 <= x < self.size and 0 <= y < self.size):
                continue
            if scale == 1:
                result.putpixel((x, y), color + (255,))
                continue
            grain = grains.setdefault(material.block, None) or ui_grain.load_grain(material.block)
            glow, opacity = self.faint.get((x, y), (None, 255))
            opacity = opacity if glow is material else 255
            grains[material.block] = grain
            for j in range(scale):
                for i in range(scale):
                    px, py = x * scale + i, y * scale + j
                    g = grain[py % ui_grain.TILE][px % ui_grain.TILE]
                    result.putpixel((px, py), tuple(max(0, min(255, round(c + v * material.grain))) for c, v in zip(color, g)) + (opacity,))
        return result


def moved(image, x, y):
    """The picture moved, with nothing in the space it leaves"""
    result = Image.new("L", image.size)
    result.paste(image, (x, y))
    return result


def min_plus(image):
    """Takes one pixel off the edges of a shape, but not off its corners"""
    result = image
    for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
        result = ImageChops.darker(result, ImageChops.offset(image, dx, dy))
    return result


class Shape:
    def __init__(self, canvas, image):
        self.canvas, self.image, self.cache = canvas, image, None

    def __or__(self, other):
        return Shape(self.canvas, ImageChops.lighter(self.image, other.image))

    def __and__(self, other):
        return Shape(self.canvas, ImageChops.darker(self.image, other.image))

    def __sub__(self, other):
        return Shape(self.canvas, ImageChops.subtract(self.image, other.image))

    def pixels(self):
        if self.cache is None:
            size = self.canvas.size
            data = self.image.resize((size, size), Image.BOX).tobytes()
            self.cache = {(i % size, i // size) for i, v in enumerate(data) if v >= 128}
        return self.cache

    def grow(self, distance):
        """The same shape, distance pixels bigger (or smaller, when negative), with round corners"""
        left, image = abs(distance) * self.canvas.UP, self.image
        join = ImageChops.lighter if distance > 0 else ImageChops.darker
        while left >= 1:
            # Joined with copies of itself moved in every direction, a bit at a time so thin shapes get no holes
            step = min(left, self.canvas.UP * 3)
            result = image
            for i in range(32):
                x, y = polar(0, 0, step, i * 11.25)
                result = join(result, moved(image, round(x), round(y)))
            image = result
            left -= step
        return Shape(self.canvas, image)
