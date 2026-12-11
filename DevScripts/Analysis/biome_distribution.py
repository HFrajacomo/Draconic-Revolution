'''
This script shows how common each biome is, and lets you change the climate boxes of the biomes to get the chances you want.
It reads the biome profiles in "Resources/World Generation/Biomes", samples random chunks of random worlds and opens an interactive
page with a pair plot per layer: Base, Erosion, Peaks and Valleys, Temperature and Humidity.
It only needs Python itself, with no packages to install.

	python "DevScripts/Analysis/biome_distribution.py"
		--samples 20000      Chunks sampled per layer
		--output page.html   Saves the page to a file and exits. That page can't check new chunks or export
		--no-open            Doesn't open the page in the browser

The page is opened from a server that only this computer can reach, because a plain HTML file can't write to the project.
It runs until Ctrl+C. Nothing is written to the biome profiles until the changes are exported and confirmed on the page, and
only the "climate" of the changed biomes is written. Client and Server need a new build after that, like with any other change to a biome profile.

IMPORTANT: the biome of a chunk is picked by ports of the C# code below, so this script must be updated when they change:
	- WorldGenerator.BiomeValues, SampleClimate and TwoOctaves (including the Underground's biomeValues.followSurface)
	- TerrainShape.SampleSurface, SampleHell and SampleCore (only the values used by the biome selection)
	- TerrainNoise, TerrainSpline.Evaluate and NoiseMaker.Noise2D
	- BiomeLoader.SelectBiome and ClimateBox. These have a second port in the JavaScript of the page (selectBiomes), which must match select_biome
Only the biome of whole chunks is shown. The blending of the biome borders isn't included
'''

import argparse
import base64
import json
import math
import random
import re
import secrets
import sys
import tempfile
import threading
import webbrowser
from array import array
from datetime import datetime
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

WORLD_GENERATION = Path(__file__).resolve().parents[2] / "Assets" / "Resources" / "World Generation"

LAYERS = ["SURFACE", "UNDERGROUND", "HELL", "CORE"]
DIMENSIONS = ["baseNoise", "erosion", "peaksValleys", "temperature", "humidity"]

CHUNK_WIDTH = 16
CHUNK_RANGE = 100000        # Chunks are picked between -CHUNK_RANGE and CHUNK_RANGE
SAMPLES_PER_WORLD = 100
CLIMATE_OFFSET = 19         # Range of the climate offsets of GenerationSeed
RANDOM_SEED = 2016          # The same JSONs always give the same page


class ScriptError(Exception):
    pass

def fail(message):
    raise ScriptError(message)


'''
Reading of the JSONs
'''

# Replaces // and /* */ comments with spaces, ignoring the ones inside strings. Every position stays the same as in the original text
def remove_comments(text):
    result = []
    i = 0

    while i < len(text):
        start = i

        if text[i] == '"':
            i += 1
            while i < len(text) and text[i] != '"':
                i += 2 if text[i] == "\\" else 1
            i += 1
            result.append(text[start:i])
        elif text.startswith("//", i):
            end = text.find("\n", i)
            i = len(text) if end < 0 else end
            result.append(" "*(i - start))
        elif text.startswith("/*", i):
            end = text.find("*/", i + 2)
            i = len(text) if end < 0 else end + 2
            result.append(re.sub(r"[^\n]", " ", text[start:i]))
        else:
            result.append(text[i])
            i += 1

    return "".join(result)

def parse_json(text, file):
    try:
        return json.loads(remove_comments(text.removeprefix("\ufeff")))
    except ValueError as e:
        fail(f"{file} isn't a valid JSON: {e}")

# Keeps the line endings and the byte order mark, so the text can be written back as it was
def read_text(path):
    try:
        return path.read_bytes().decode("utf-8")
    except OSError as e:
        fail(f"Couldn't read {path}: {e.strerror}")
    except ValueError:
        fail(f"{path.name} isn't UTF-8 text")

def read_json(path):
    return parse_json(read_text(path), path.name)

# Missing ranges cover the whole [-1, 1]
def read_range(box, dimension, file, index):
    values = box.get(dimension)

    if not values:
        return [-1, 1]
    if len(values) != 2 or values[0] >= values[1]:
        fail(f"{file}: climate[{index}].{dimension} needs [min, max] with min below max")

    return values

def read_climate(profile, file):
    if not profile.get("climate"):
        fail(f"{file}: climate needs at least one box")

    return [{"ranges": [read_range(box, dimension, file, i) for dimension in DIMENSIONS], "priority": box.get("priority", 0)}
            for i, box in enumerate(profile["climate"])]

def read_biome_list():
    lines = read_text(WORLD_GENERATION / "Biomes" / "BIOME_LIST.txt").removeprefix("\ufeff").splitlines()
    return [line.strip() for line in lines if line and line[0] not in "# "]

# Biomes of each layer, in the order of BIOME_LIST
def read_biomes():
    folder = WORLD_GENERATION / "Biomes"
    biomes = {layer: [] for layer in LAYERS}
    names = read_biome_list()

    for path in sorted(folder.glob("*.json")):
        if path.stem not in names:
            print(f"WARNING: {path.name} isn't in BIOME_LIST, so the game never generates it. Skipped")

    for name in names:
        file = name + ".json"
        profile = read_json(folder / file)

        if profile.get("layer") not in LAYERS:
            fail(f"{file}: layer '{profile.get('layer')}' isn't one of {', '.join(LAYERS)}")

        biomes[profile["layer"]].append({"codename": name, "name": profile.get("name") or name, "boxes": read_climate(profile, file)})

    return biomes


'''
Export. Only the numbers that changed are replaced in the text of a biome profile, so its comments and format stay the same
'''

def format_number(value):
    return f"{value:.4f}".rstrip("0").rstrip(".")

def is_number(value):
    return isinstance(value, (int, float)) and not isinstance(value, bool) and math.isfinite(value)

def check_boxes(boxes, file):
    if not isinstance(boxes, list) or not boxes:
        fail(f"{file}: needs at least one box")

    for i, box in enumerate(boxes):
        if not isinstance(box, dict) or not isinstance(box.get("ranges"), list) or len(box["ranges"]) != len(DIMENSIONS):
            fail(f"{file}: climate[{i}] needs a range per attribute")
        if type(box.get("priority")) is not int or abs(box["priority"]) > 1000000:
            fail(f"{file}: the priority of climate[{i}] must be a whole number")

        for dimension, values in zip(DIMENSIONS, box["ranges"]):
            if not isinstance(values, list) or len(values) != 2 or not all(is_number(value) for value in values):
                fail(f"{file}: climate[{i}].{dimension} needs [min, max]")
            if not -1 <= values[0] < values[1] <= 1:
                fail(f"{file}: climate[{i}].{dimension} needs min below max, both from -1 to 1")

# Start and end of the text of each climate box. "clean" is the text without comments
def find_boxes(clean, file):
    matches = list(re.finditer(r'"climate"\s*:\s*\[', clean))

    if len(matches) != 1:
        fail(f'{file}: expected a single "climate" list, and found {len(matches)}')

    boxes = []
    position = matches[0].end()

    while True:
        position = re.compile(r"[\s,]*").match(clean, position).end()
        if clean[position] == "]":
            return boxes

        end = json.JSONDecoder().raw_decode(clean, position)[1]
        boxes.append((position, end))
        position = end

# Replaces a part of the text. A comment after it in the same line stays in its column when there is room for it
def replace_text(text, start, end, new):
    line_end = text.find("\n", end)
    tail = text[end:] if line_end < 0 else text[end:line_end]
    comment = re.match(r'([^/"]*?)( +)(?=//|/\*)', tail)

    if comment and "\n" not in new:
        spaces = max(1, len(comment[2]) - (len(new) - (end - start)))
        return text[:start] + new + comment[1] + " "*spaces + text[end + comment.end():]

    return text[:start] + new + text[end:]

# Adds a field that the box didn't have, as the first one
def add_field(text, start, field):
    space = re.compile(r"\s*").match(text, start + 1)[0]
    return text[:start+1] + (space or " ") + field + "," + text[start+1:]

# Text of a biome profile with other climate boxes
def write_climate(text, old_boxes, new_boxes, file):
    clean = remove_comments(text)
    places = find_boxes(clean, file)

    if len(places) != len(new_boxes):
        fail(f"{file}: has {len(places)} boxes instead of {len(new_boxes)}")

    # From the end to the start, so the positions of what is still left to change don't move
    for (start, end), old, new in reversed(list(zip(places, old_boxes, new_boxes))):
        edits = []
        missing = []

        if old["priority"] != new["priority"]:
            found = re.compile(r'"priority"\s*:\s*(-?\d+)').search(clean, start, end)
            if found:
                edits.append((*found.span(1), str(new["priority"])))
            else:
                missing.append(f'"priority": {new["priority"]}')

        for dimension, old_range, new_range in zip(DIMENSIONS, old["ranges"], new["ranges"]):
            if old_range == new_range:
                continue

            found = re.compile(rf'"{dimension}"\s*:\s*\[\s*(?:([^\s,\]]+)\s*,\s*([^\s,\]]+)\s*)?\]').search(clean, start, end)
            if found and found[1]:
                edits.extend((*found.span(i+1), format_number(new_range[i])) for i in range(2) if old_range[i] != new_range[i])
            elif found:
                edits.append((found.start(), found.end(), f'"{dimension}": [{format_number(new_range[0])}, {format_number(new_range[1])}]'))
            else:
                missing.append(f'"{dimension}": [{format_number(new_range[0])}, {format_number(new_range[1])}]')

        for edit in sorted(edits, reverse=True):
            text = replace_text(text, *edit)
        for field in missing:
            text = add_field(text, start, field)

    return text

# New text of a biome profile. Fails if the file isn't the one the page loaded, or if anything besides its boxes would change
def prepare_export(change, names):
    name = change.get("codename")
    file = f"{name}.json"

    if name not in names:
        fail(f"{file} isn't in BIOME_LIST")

    check_boxes(change.get("boxes"), file)
    path = WORLD_GENERATION / "Biomes" / file
    old_text = read_text(path)
    old_profile = parse_json(old_text, file)
    old_boxes = read_climate(old_profile, file)

    if old_boxes != change.get("loaded"):
        fail(f"The climate of {file} was changed outside of this page. Reload the page to get the new values. Nothing was exported")

    new_boxes = change["boxes"]
    new_text = write_climate(old_text, old_boxes, new_boxes, file)
    new_profile = parse_json(new_text, file)

    if read_climate(new_profile, file) != new_boxes or {**old_profile, "climate": None} != {**new_profile, "climate": None}:
        fail(f"{file} has a format this script can't edit. Change it by hand. Nothing was exported")

    return path, old_text, new_text

# Every file is checked before any of them is written. Returns the files and the folder with their backups
def export(changes):
    if not isinstance(changes, list) or not all(isinstance(change, dict) for change in changes):
        fail("The page sent changes that can't be read. Nothing was exported")

    names = read_biome_list()
    files = [file for file in (prepare_export(change, names) for change in changes) if file[1] != file[2]]

    if not files:
        fail("There is nothing to export")

    backup = Path(tempfile.gettempdir()) / "biome_distribution_backup" / datetime.now().strftime("%Y-%m-%d_%H-%M-%S-%f")
    written = []

    try:
        backup.mkdir(parents=True)
        for path, old_text, _ in files:
            (backup / path.name).write_bytes(old_text.encode("utf-8"))
        for path, _, new_text in files:
            path.write_bytes(new_text.encode("utf-8"))
            written.append(path.name)
    except OSError as e:
        fail(f"Couldn't write {e.filename}: {e.strerror}. Already exported: {', '.join(written) or 'nothing'}. The original files are in {backup}")

    print(f"Exported {', '.join(written)}. The original files are in {backup}")
    return written, str(backup)


'''
Port of NoiseMaker.Noise2D and TerrainNoise
'''

GRAD_X = [1.41421, 1.30656, 1, 0.54120, 0, -0.54120, -1, -1.30656, -1.41421, -1.30656, -1, -0.54120, 0, 0.54120, 1, 1.30656]
GRAD_Y = [0, 0.54120, 1, 1.30656, 1.41421, 1.30656, 1, 0.54120, 0, -0.54120, -1, -1.30656, -1.41421, -1.30656, -1, -0.54120]

def fade(t):
    return t*t*t*(t*(t*6 - 15) + 10)

def grad(value, x, y):
    return (-x if value & 1 else x) + (-y if value & 2 else y)

def noise_2d(x, y, perm):
    fx = math.floor(x)
    fy = math.floor(y)
    X = fx & 255
    Y = fy & 255
    x -= fx
    y -= fy
    u = fade(x)
    v = fade(y)
    A = (perm[X] + Y) & 255
    B = (perm[X+1] + Y) & 255

    low = grad(perm[A], x, y)
    low += u*(grad(perm[B], x-1, y) - low)
    high = grad(perm[A+1], x, y-1)
    high += u*(grad(perm[B+1], x-1, y-1) - high)

    return low + v*(high - low)

def perlin_2d(x, y, perm):
    fx = math.floor(x)
    fy = math.floor(y)
    X = fx & 255
    Y = fy & 255
    x -= fx
    y -= fy
    u = fade(x)
    v = fade(y)
    A = perm[X] + Y
    B = perm[X+1] + Y
    a = perm[A & 255] & 15
    b = perm[B & 255] & 15
    c = perm[(A+1) & 255] & 15
    d = perm[(B+1) & 255] & 15

    low = GRAD_X[a]*x + GRAD_Y[a]*y
    low += u*(GRAD_X[b]*(x-1) + GRAD_Y[b]*y - low)
    high = GRAD_X[c]*x + GRAD_Y[c]*(y-1)
    high += u*(GRAD_X[d]*(x-1) + GRAD_Y[d]*(y-1) - high)

    return low + v*(high - low)

def next_octave(x, y):
    return (0.8*x - 0.6*y)*2 + 17.13, (0.6*x + 0.8*y)*2 + 31.71

def fbm(x, y, perm, octaves):
    total = 0
    norm = 0
    amplitude = 1

    for _ in range(octaves):
        total += perlin_2d(x, y, perm)*amplitude
        norm += amplitude
        amplitude *= 0.5
        x, y = next_octave(x, y)

    return total/norm

def ridged(x, y, perm, octaves):
    total = 0
    norm = 0
    amplitude = 1
    weight = 1

    for _ in range(octaves):
        signal = 1 - abs(perlin_2d(x, y, perm))
        signal *= signal*weight
        weight = min(max(signal*2, 0), 1)
        total += signal*amplitude
        norm += amplitude
        amplitude *= 0.5
        x, y = next_octave(x, y)

    return total/norm

def spread(value, gain):
    return 2/(1 + math.exp(-value*gain)) - 1

def field(p, perm, noise):
    return spread(fbm(p[0]*noise["step"], p[1]*noise["step"], perm, noise["octaves"]), noise["spread"])

def warp(p, perm, settings, offset):
    x = p[0]*settings["step"] + offset[0]
    y = p[1]*settings["step"] + offset[1]

    return (p[0] + fbm(x, y, perm, settings["octaves"])*settings["amplitude"],
            p[1] + fbm(x + 71.37, y + 19.73, perm, settings["octaves"])*settings["amplitude"])

def peaks_valleys(w, sharpness):
    pv = 1 - abs(3*abs(w) - 2)
    return math.copysign(1 - max(1 - abs(pv), 0)**sharpness, pv)


'''
Port of TerrainSpline.Evaluate
'''

def evaluate_spline(spline, value):
    if spline.get("mode") == "LEGACY_POWER":
        result = evaluate_power(spline["x"], spline["y"], value)
    else:
        result = evaluate_monotone(spline["x"], spline["y"], value)

    return math.ceil(result) if spline.get("roundUp") else result

def tangent(before, after):
    return 0 if before*after <= 0 else 2*before*after/(before + after)

def evaluate_monotone(x, y, value):
    if value <= x[0]:
        return y[0]
    if value >= x[-1]:
        return y[-1]

    i = 0
    while i < len(x)-2 and value > x[i+1]:
        i += 1

    h = x[i+1] - x[i]
    slope = (y[i+1] - y[i])/h
    m0 = tangent((y[i] - y[i-1])/(x[i] - x[i-1]), slope) if i > 0 else slope
    m1 = tangent(slope, (y[i+2] - y[i+1])/(x[i+2] - x[i+1])) if i+2 < len(x) else slope
    t = (value - x[i])/h
    t2 = t*t
    t3 = t2*t

    return (2*t3 - 3*t2 + 1)*y[i] + (t3 - 2*t2 + t)*h*m0 + (3*t2 - 2*t3)*y[i+1] + (t3 - t2)*h*m1

def evaluate_power(x, y, value):
    i = next((k-1 for k in range(1, len(x)) if x[k] >= value), len(x)-2)
    t = min(max((value - x[i])/(x[i+1] - x[i]), 0), 1)

    return y[i] + (y[i+1] - y[i])*(t*t if y[i] > y[i+1] else t**0.8)


'''
Port of TerrainShape and WorldGenerator.BiomeValues
'''

# Noise maps of a random world. The real ones are also 256 random bytes each
class World:
    def __init__(self, rng):
        self.base, self.erosion, self.peak, self.temperature, self.humidity, self.warp = (self.noise_map(rng) for _ in range(6))
        self.temperature_offset = (rng.random()*CLIMATE_OFFSET, rng.random()*CLIMATE_OFFSET)
        self.humidity_offset = (rng.random()*CLIMATE_OFFSET, rng.random()*CLIMATE_OFFSET)

    def noise_map(self, rng):
        values = list(rng.randbytes(256))
        return values + values[:1]

# Each sampler returns Base, Erosion, Peaks and Valleys, and the position after the base warp
def sample_surface(p, terrain, world):
    q = warp(p, world.warp, terrain["baseWarp"], (13.71, 57.19))
    r = warp(q, world.warp, terrain["localWarp"], (91.37, 7.53))
    erosion = field(q, world.erosion, terrain["erosion"])
    pv = peaks_valleys(field(r, world.peak, terrain["weirdness"]), evaluate_spline(terrain["peaksValleysSharpness"], erosion))

    return field(q, world.base, terrain["baseNoise"]), erosion, pv, q

def sample_hell(p, terrain, world):
    return sample_ridged(p, terrain, world, (151.9, 233.1), (61.83, 181.4), (0, 0))

def sample_core(p, terrain, world):
    return sample_ridged(p, terrain, world, (211.7, 97.31), (33.33, 251.9), (173.1, 141.4))

def sample_ridged(p, terrain, world, warp_offset, local_warp_offset, ridge_offset):
    q = warp(p, world.warp, terrain["warp"], warp_offset)
    r = warp(q, world.warp, terrain["localWarp"], local_warp_offset)
    ridge = terrain["ridge"]
    pv = ridged(r[0]*ridge["step"] + ridge_offset[0], r[1]*ridge["step"] + ridge_offset[1], world.peak, ridge["octaves"])*2 - 1

    return field(q, world.base, terrain["baseNoise"]), field(q, world.erosion, terrain["erosion"]), pv, q

SAMPLERS = {"SURFACE": sample_surface, "HELL": sample_hell, "CORE": sample_core}

def two_octaves(p, perm, noise, offset, gain):
    a = noise_2d(p[0]*noise["step1"] + offset[0], p[1]*noise["step1"] + offset[1], perm)
    b = noise_2d(p[0]*noise["step2"] + offset[0], p[1]*noise["step2"] + offset[1], perm)

    return spread((a + b)/2, gain)

_surface_profile = None

# The Surface profile, read once, for the Underground's followSurface
def surface_profile():
    global _surface_profile

    if _surface_profile is None:
        _surface_profile = read_json(WORLD_GENERATION / "Generation" / "SURFACE.json")

    return _surface_profile

# Temperature and Humidity of a climate. With followTerrainWarp, they're sampled after the base warp of the terrain (warped)
def sample_climate(p, climate, warped, world):
    if climate.get("followTerrainWarp"):
        p = warped

    return (two_octaves(p, world.temperature, climate["temperature"], world.temperature_offset, climate["spread"]),
            two_octaves(p, world.humidity, climate["humidity"], world.humidity_offset, climate["spread"]))

# x and z are the position of the corner of the chunk
def biome_values(x, z, layer, profile, world):
    p = (x + CHUNK_WIDTH//2, z + CHUNK_WIDTH//2)

    if layer == "UNDERGROUND":
        v = profile["biomeValues"]
        erosion = two_octaves(p, world.erosion, v["erosion"], (0, 0), v["spread"])
        pv = two_octaves(p, world.peak, v["peaksValleys"], (0, 0), v["spread"])

        # Base, Temperature and Humidity of the Surface above, so cave biomes can follow the surface biomes
        if v.get("followSurface"):
            surface = surface_profile()
            base, _, _, warped = sample_surface(p, surface["terrain"], world)
            return (base, erosion, pv) + sample_climate(p, surface["climate"], warped, world)

        base = two_octaves(p, world.base, v["baseNoise"], (0, 0), v["spread"])
        return (base, erosion, pv) + sample_climate(p, profile["climate"], p, world)

    base, erosion, pv, warped = SAMPLERS[layer](p, profile["terrain"], world)
    return (base, erosion, pv) + sample_climate(p, profile["climate"], warped, world)


'''
Port of BiomeLoader.SelectBiome
'''

def contains(box, values):
    for value, (low, high) in zip(values, box["ranges"]):
        if value < low or (value >= high and high < 1):
            return False
    return True

def squared_distance(box, values):
    return sum(max(low - value, value - high, 0)**2 for value, (low, high) in zip(values, box["ranges"]))

# Returns the index of the biome, and if a box contains the values. If none does, the biome with the nearest box wins
def select_biome(biomes, values):
    best = -1
    best_priority = -math.inf

    for i, biome in enumerate(biomes):
        for box in biome["boxes"]:
            if box["priority"] > best_priority and contains(box, values):
                best = i
                best_priority = box["priority"]

    if best >= 0:
        return best, True

    return min(range(len(biomes)), key=lambda i: min(squared_distance(box, values) for box in biomes[i]["boxes"])), False


'''
Sampling
'''

# The 5 values of random chunks of a layer, one chunk after the other. Each number of "check" gives other chunks
def sample_layer(layer, samples, check=0):
    file = layer + ".json"
    profile = read_json(WORLD_GENERATION / "Generation" / file)
    rng = random.Random(f"{RANDOM_SEED} {layer} {check}")
    values = array("f")

    try:
        for i in range(samples):
            if i % SAMPLES_PER_WORLD == 0:
                world = World(rng)

            x = rng.randint(-CHUNK_RANGE, CHUNK_RANGE)*CHUNK_WIDTH
            z = rng.randint(-CHUNK_RANGE, CHUNK_RANGE)*CHUNK_WIDTH
            values.extend(biome_values(x, z, layer, profile, world))
    except KeyError as e:
        fail(f"{file}: {e} is missing. If the field was renamed, this script needs the same change")

    return values

def print_shares(layer, biomes, values):
    samples = len(values)//len(DIMENSIONS)
    picks = [select_biome(biomes, values[i*len(DIMENSIONS):(i+1)*len(DIMENSIONS)]) for i in range(samples)]
    counts = [sum(code == i for code, _ in picks) for i in range(len(biomes))]

    print(f"\n{layer}: {sum(not inside for _, inside in picks)/samples:.1%} of the chunks are outside every climate box")

    for i in sorted(range(len(biomes)), key=lambda i: -counts[i]):
        print(f"    {biomes[i]['name']:<22}{counts[i]/samples:>7.1%}")

# The page reads the values as little endian
def encode(values):
    values = array("f", values)

    if sys.byteorder == "big":
        values.byteswap()

    return base64.b64encode(values.tobytes()).decode("ascii")


'''
Page and server
'''

def build_page(biomes, values, has_server):
    data = {
        "server": has_server,
        "date": datetime.now().strftime("%Y-%m-%d %H:%M"),
        "layers": [{"name": layer, "biomes": biomes[layer], "values": encode(values[layer])} for layer in values if biomes[layer]]
    }

    return PAGE.replace("__DATA__", json.dumps(data).replace("<", "\\u003c"))

class PageServer(ThreadingHTTPServer):
    def __init__(self, values, samples):
        super().__init__(("127.0.0.1", 0), PageHandler)
        self.values = values
        self.samples = samples
        self.checks = 0
        self.lock = threading.Lock()
        # Other websites can't guess the address, so they can't export anything
        self.root = f"/{secrets.token_urlsafe(24)}/"
        self.address = f"http://127.0.0.1:{self.server_port}{self.root}"

class PageHandler(BaseHTTPRequestHandler):
    def do_GET(self):
        if self.path != self.server.root:
            return self.reply(404, "text/plain", "Not found")

        # The biomes are read again, so reloading the page gets the changes made to the files
        try:
            with self.server.lock:
                page = build_page(read_biomes(), self.server.values, True)
        except ScriptError as e:
            return self.reply(500, "text/plain", f"ERROR: {e}")

        self.reply(200, "text/html", page)

    def do_POST(self):
        actions = {self.server.root + "check": self.check, self.server.root + "export": self.export}

        if self.path not in actions:
            return self.reply(404, "text/plain", "Not found")

        try:
            data = json.loads(self.rfile.read(int(self.headers.get("Content-Length", 0))))
            with self.server.lock:
                result = actions[self.path](data)
        except ScriptError as e:
            result = {"error": str(e)}
        except (ValueError, AttributeError):
            return self.reply(400, "text/plain", "Bad request")

        self.reply(200, "application/json", json.dumps(result))

    # Other random chunks of a layer. The page picks their biomes with its own boxes
    def check(self, data):
        layer = data.get("layer")

        if layer not in self.server.values:
            fail(f"The layer '{layer}' doesn't exist")

        self.server.checks += 1
        self.server.values[layer] = sample_layer(layer, self.server.samples, self.server.checks)
        return {"values": encode(self.server.values[layer])}

    def export(self, data):
        files, backup = export(data.get("changes"))
        return {"files": files, "backup": backup}

    def reply(self, status, kind, text):
        body = text.encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", kind + "; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.wfile.write(body)

    # Keeps the console clean
    def log_message(self, *args):
        pass

def main():
    parser = argparse.ArgumentParser(description="Shows how common each biome is, and edits the climate boxes of the biomes")
    parser.add_argument("--samples", type=int, default=20000, help="chunks sampled per layer")
    parser.add_argument("--output", type=Path, help="saves the page to a file and exits. That page can't check new chunks or export")
    parser.add_argument("--no-open", action="store_true", help="doesn't open the page in the browser")
    args = parser.parse_args()

    if args.samples <= 0:
        fail("--samples must be above 0")

    biomes = read_biomes()
    values = {}

    for layer in LAYERS:
        if not biomes[layer]:
            print(f"WARNING: {layer} has no biomes. Skipped")
            continue

        values[layer] = sample_layer(layer, args.samples)
        print_shares(layer, biomes[layer], values[layer])

    if not values:
        fail("BIOME_LIST has no biomes")

    if args.output:
        try:
            args.output.write_text(build_page(biomes, values, False), encoding="utf-8")
        except OSError as e:
            fail(f"Couldn't write {args.output}: {e.strerror}")

        address = args.output.resolve().as_uri()
        print(f"\nPage saved to {args.output.resolve()}")
    else:
        server = PageServer(values, args.samples)
        address = server.address
        print(f"\nThe page is at {address}\nPress Ctrl+C here to stop", flush=True)

    if not args.no_open:
        webbrowser.open(address)

    if not args.output:
        try:
            server.serve_forever()
        except KeyboardInterrupt:
            print("Stopped")


PAGE = r'''<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>Biome distribution</title>
<style>
:root{
	color-scheme: light dark;
	--page: #f9f9f9; --surface: #ffffff; --text: #191919; --muted: #666666; --grid: #e7e7e7; --axis: #c2c2c2; --rest: #d4d4d4;
	--c0: #257de0; --c1: #f47230; --c2: #00b894; --c3: #f2a600; --c4: #ee7fac; --c5: #008a17; --c6: #6a4ce2; --c7: #ec4647;
}
@media (prefers-color-scheme: dark){
	:root{
		--page: #0b0b0b; --surface: #191919; --text: #efefef; --muted: #9c9c9c; --grid: #303030; --axis: #474747; --rest: #3d3d3d;
		--c0: #338ced; --c1: #e76624; --c2: #00a888; --c3: #d28e05; --c4: #e24d8b; --c5: #0aac23; --c6: #9887ef; --c7: #eb6263;
	}
}
*{ box-sizing: border-box; }
body{ margin: 0 auto; padding: 0 24px 24px; max-width: 1840px; background: var(--page); color: var(--text); font: 14px/1.45 system-ui, -apple-system, "Segoe UI", sans-serif; }
h1{ margin: 24px 0 0; font-size: 22px; font-weight: 600; }
h2{ margin: 0 0 4px; font-size: 16px; font-weight: 600; }
p{ margin: 0 0 12px; color: var(--muted); max-width: 100ch; }
button, input, select{ font: inherit; color: inherit; }
button{ cursor: pointer; padding: 6px 12px; border: 1px solid var(--axis); border-radius: 6px; background: var(--surface); }
button:hover:enabled{ border-color: var(--muted); }
button[aria-pressed=true], button.main:enabled{ background: var(--text); border-color: var(--text); color: var(--page); }
button:disabled{ opacity: 0.45; cursor: default; }
input[type=number], select{ padding: 3px 6px; border: 1px solid var(--axis); border-radius: 4px; background: var(--page); }
input[type=number]{ width: 68px; text-align: right; font-variant-numeric: tabular-nums; }
:focus-visible{ outline: 2px solid var(--c0); outline-offset: 1px; }
[hidden]{ display: none !important; }
.row{ display: flex; flex-wrap: wrap; align-items: center; gap: 8px; }
.row label{ display: flex; align-items: center; gap: 6px; }
.gap{ width: 8px; }
#bar{ position: sticky; top: 0; z-index: 1; padding: 10px 0; margin-bottom: 8px; background: var(--page); border-bottom: 1px solid var(--grid); }
#status{ min-height: 20px; margin-top: 6px; color: var(--muted); }
#status.error{ color: var(--text); font-weight: 600; }
#layout{ display: grid; grid-template-columns: minmax(0, 1fr) 420px; gap: 16px; align-items: start; }
#side{ position: sticky; top: calc(var(--bar) + 8px); max-height: calc(100vh - var(--bar) - 16px); overflow-y: auto; }
@media (max-width: 1350px){
	#layout{ grid-template-columns: minmax(0, 1fr); }
	#side{ position: static; max-height: none; }
}
.card{ background: var(--surface); border: 1px solid var(--grid); border-radius: 8px; padding: 16px; margin-bottom: 16px; overflow-x: auto; }
table{ border-collapse: collapse; }
th{ font-weight: 400; color: var(--muted); text-align: left; padding: 4px 12px 4px 0; white-space: nowrap; }
td{ padding: 2px 12px 2px 0; white-space: nowrap; }
.number{ text-align: right; font-variant-numeric: tabular-nums; }
#shares{ width: 100%; }
#shares .bar{ width: 100%; }
#shares .track{ display: flex; gap: 2px; height: 14px; }
#shares .track div{ height: 100%; }
#shares .track div:last-child{ border-radius: 0 4px 4px 0; }
#shares button{ display: flex; align-items: center; gap: 8px; width: 100%; padding: 3px 8px; border-color: transparent; background: none; text-align: left; }
#shares button:hover{ background: var(--page); }
#shares button[aria-pressed=true]{ border-color: var(--axis); background: var(--page); color: inherit; font-weight: 600; }
#shares tr.off{ opacity: 0.45; }
.swatch{ flex: none; display: inline-block; width: 12px; height: 12px; border-radius: 3px; }
.block{ margin-top: 12px; padding-top: 12px; border-top: 1px solid var(--grid); }
.block table{ width: 100%; margin-top: 6px; }
.block td, .block th{ padding-right: 8px; }
.block td:last-child, .block th:last-child{ padding-right: 0; }
.block .name{ display: flex; align-items: center; gap: 8px; }
.block .title{ font-weight: 600; }
.block .note{ margin-top: 6px; color: var(--muted); font-size: 13px; }
.block .row{ flex-wrap: nowrap; }
.block select{ min-width: 0; flex: 1; }
.push{ margin-left: auto; }
#plot{ display: grid; grid-template-columns: 24px repeat(5, minmax(160px, 1fr)); gap: 8px; min-width: 880px; }
#plot .column{ text-align: center; font-weight: 600; }
#plot .side{ display: flex; align-items: center; justify-content: center; writing-mode: vertical-rl; transform: rotate(180deg); font-weight: 600; }
#plot canvas{ display: block; width: 100%; aspect-ratio: 1; touch-action: none; }
#tooltip{ position: fixed; z-index: 2; display: none; pointer-events: none; padding: 8px 10px; max-width: 340px; border: 1px solid var(--axis); border-radius: 6px; background: var(--surface); box-shadow: 0 4px 16px rgba(0, 0, 0, 0.18); font-size: 12px; }
#tooltip .title{ display: flex; align-items: center; gap: 6px; font-weight: 600; font-size: 13px; }
#tooltip .line{ display: flex; align-items: center; gap: 6px; }
#tooltip .line b{ min-width: 48px; font-weight: 600; font-variant-numeric: tabular-nums; }
#tooltip .line span:last-child{ color: var(--muted); }
#tooltip .key{ flex: none; width: 12px; height: 3px; border-radius: 1px; }
#tooltip .note{ margin-top: 4px; color: var(--muted); }
summary{ cursor: pointer; font-weight: 600; }
details table{ margin-top: 8px; }
dialog{ max-width: 760px; max-height: 80vh; padding: 20px; border: 1px solid var(--axis); border-radius: 8px; background: var(--surface); color: var(--text); }
dialog::backdrop{ background: rgba(0, 0, 0, 0.5); }
dialog table{ margin-bottom: 16px; }
</style>
</head>
<body>
<h1>Biome distribution</h1>
<p id="subtitle"></p>
<div id="bar">
	<div class="row">
		<span id="tabs" class="row"></span>
		<span class="gap"></span>
		<button id="all">Show every biome</button>
		<label><input type="checkbox" id="gaps"> Only points outside every box</label>
		<span class="push"></span>
		<button id="fit" class="main">Fit boxes</button>
		<button id="stop" hidden>Stop</button>
		<label><input type="checkbox" id="priorities"> May change priorities</label>
		<button id="check">Check again</button>
		<span class="gap"></span>
		<button id="undo">Undo</button>
		<button id="reset">Reset layer</button>
		<button id="export">Export...</button>
	</div>
	<div id="status" role="status"></div>
</div>

<div id="layout">
	<div id="main">
		<div class="card">
			<h2>Share of the layer</h2>
			<p id="summary"></p>
			<table id="shares"></table>
		</div>

		<div class="card">
			<h2>Climate values</h2>
			<p>Below the diagonal: sampled chunks, colored by their biome. Diagonal: share of each biome along the value, over a gray strip with how often the value happens.
			Faded columns have too few chunks to trust. Above the diagonal: climate boxes. Hover anything for its values.
			<br>Drag over a diagonal plot to set the chances of that range. Click a biome above and drag the edges of its boxes to change them.</p>
			<div id="plot"></div>
		</div>

		<div class="card">
			<details>
				<summary>Climate boxes as a table</summary>
				<table id="boxes"></table>
			</details>
		</div>
	</div>

	<div id="side">
		<div class="card">
			<h2>Wanted chances</h2>
			<p>Chance of each biome when an attribute is in a range. Empty fields have no preference. "Fit boxes" changes the boxes to get close to them.</p>
			<button id="add">Add a range</button>
			<div id="targets"></div>
		</div>
		<div class="card">
			<h2>Boxes of the highlighted biomes</h2>
			<p id="editorHint">Click a biome in the list to edit its boxes.</p>
			<div id="editor"></div>
		</div>
	</div>
</div>

<dialog id="dialog">
	<h2>Export to the biome profiles</h2>
	<p id="dialogText"></p>
	<table id="changes"></table>
	<div class="row">
		<button id="confirm" class="main">Write the files</button>
		<button id="cancel">Cancel</button>
	</div>
</dialog>
<div id="tooltip"></div>

<script>
const DATA = __DATA__;
const DIMENSIONS = ["Base", "Erosion", "Peaks and Valleys", "Temperature", "Humidity"];
const D = DIMENSIONS.length;
const COLORS = 8;			// Later biomes of a layer reuse the colors with stripes, triangles and dashed boxes
const MAX_POINTS = 5000;	// Per plot. The samples are in random order, so any part of them is a fair sample
const BINS = 40;
const STRIP = 0.2;			// Height of the strip with how often the values happen, as a share of the plot
const FEW = 100;			// Ranges with fewer chunks than this have too much noise to trust
const SNAP = 0.05;			// Step of the dragged values
const GRAB = 6;				// Distance in pixels to grab the edge of a box

// Solver. Chances and shares are from 0 to 1, and their errors are squared
const STEPS = [0.05, 0.1, 0.2, 0.4];
const MIN_WIDTH = 0.1;			// Of the ranges it makes
const SEAM = 0.15;				// Edges of two boxes closer than this can move together, so it doesn't open a gap between them
const GAP_COST = 0.3;			// Of the chunks that are no longer inside any box
const SHARE_COST = 0.3;			// Of the changes to the shares of the biomes without wanted chances, and to the ones of the others outside the wanted ranges
const MOVE_COST = 0.0005;		// Of each 1 that an edge moves
const PRIORITY_COST = 0.0005;	// Of each 1 that a priority changes
const MIN_GAIN = 0.00001;

const $ = id => document.getElementById(id);
const selected = new Set();
const locked = new Set();	// Biome objects
const cells = [];
let layer, theme, points = [], drag, fitting = false, stopped = false;
let live = {shares: [], targets: [], editor: []};	// Functions that update the values shown on the page without rebuilding it

const decode = text => new Float32Array(Uint8Array.from(atob(text), c => c.charCodeAt(0)).buffer);
const round = v => Math.round(v*10000)/10000 + 0;
const clamp = (v, low, high) => Math.min(high, Math.max(low, v));
const copy = boxes => boxes.map(box => ({ranges: box.ranges.map(r => [...r]), priority: box.priority}));

for(const l of DATA.layers){
	l.values = decode(l.values);
	l.title = l.name[0] + l.name.slice(1).toLowerCase();
	l.targets = [];
	l.history = [];
	for(const biome of l.biomes)
		biome.loaded = copy(biome.boxes);
}

/* Biome selection */

function contains(ranges, values, at){
	for(let d=0; d < D; d++){
		const v = values[at+d], high = ranges[d][1];
		if(v < ranges[d][0] || (v >= high && high < 1)) return false;
	}
	return true;
}

function squaredDistance(ranges, values, at){
	let total = 0;
	for(let d=0; d < D; d++){
		const v = values[at+d], distance = Math.max(ranges[d][0] - v, v - ranges[d][1], 0);
		total += distance*distance;
	}
	return total;
}

// Port of BiomeLoader.SelectBiome. Must match select_biome of the Python script
function selectBiomes(l){
	const n = l.values.length/D;
	l.flat = l.biomes.flatMap((biome, b) => biome.boxes.map(box => ({b, box})));
	l.codes = new Uint8Array(n);
	l.outside = new Uint8Array(n);
	l.inside = l.flat.map(() => 0);
	l.wins = l.flat.map(() => 0);
	l.count = l.biomes.map(() => 0);
	l.outsideCount = l.biomes.map(() => 0);
	l.bins = DIMENSIONS.map(() => Array.from({length: BINS}, () => l.biomes.map(() => 0)));

	for(let i=0; i < n; i++){
		let best = -1, priority = -Infinity, nearest = Infinity;
		for(let j=0; j < l.flat.length; j++){
			const box = l.flat[j].box;
			if(!contains(box.ranges, l.values, i*D)) continue;
			l.inside[j]++;
			if(box.priority > priority){ best = j; priority = box.priority; }
		}
		if(best < 0){
			l.outside[i] = 1;
			for(let j=0; j < l.flat.length; j++){
				const distance = squaredDistance(l.flat[j].box.ranges, l.values, i*D);
				if(distance < nearest){ best = j; nearest = distance; }
			}
		}
		else l.wins[best]++;

		const b = l.flat[best].b;
		l.codes[i] = b;
		l.count[b]++;
		l.outsideCount[b] += l.outside[i];
		for(let d=0; d < D; d++)
			l.bins[d][clamp(Math.floor((l.values[i*D+d]+1)/2*BINS), 0, BINS-1)][b]++;
	}
}

// Chunks with an attribute in a range, like the one of a climate box
function inRange(v, low, high){ return v >= low && (v < high || high >= 1); }

function countRange(l, d, low, high){
	const counts = l.biomes.map(() => 0);
	let total = 0;
	for(let i=0; i < l.codes.length; i++){
		if(!inRange(l.values[i*D+d], low, high)) continue;
		counts[l.codes[i]]++;
		total++;
	}
	return {counts, total};
}

function value(l, i, d){ return l.values[i*D+d]; }
function percent(part, total){
	const p = total ? part/total*100 : 0;
	return p > 0 && p < 0.1 ? "<0.1%" : p.toFixed(1) + "%";
}
function rangeText(r){ return r[0] + " to " + r[1]; }
function isOn(biome){ return selected.size == 0 || selected.has(biome); }
function isStriped(biome){ return biome >= COLORS; }
function color(biome){ return theme["c" + biome%COLORS]; }

function element(tag, parent, text, className){
	const e = document.createElement(tag);
	if(text !== undefined) e.textContent = text;
	if(className) e.className = className;
	if(parent) parent.append(e);
	return e;
}

function numberField(parent, label, step, onCommit){
	const input = element("input", parent);
	input.type = "number";
	input.step = step;
	input.setAttribute("aria-label", label);
	input.onchange = () => onCommit(input);
	return input;
}

function cssFill(biome){
	const c = `var(--c${biome%COLORS})`;
	return isStriped(biome) ? `repeating-linear-gradient(45deg, ${c} 0 3px, var(--surface) 3px 5px)` : c;
}

function swatch(parent, biome){ element("span", parent, "", "swatch").style.background = cssFill(biome); }

function status(text, isError){
	$("status").textContent = text;
	$("status").className = isError ? "error" : "";
}

/* Table with the shares, which is also the legend */

function buildShares(){
	const l = layer;
	const order = l.biomes.map((_, i) => i).sort((a, b) => l.count[b] - l.count[a]);
	live.shares = [];

	$("shares").replaceChildren();
	const header = element("tr", $("shares"));
	for(const [text, name] of [["Biome"], [""], ["Share", "number"], ["In the files", "number"], ["Outside every box", "number"], ["Boxes", "number"], ["Lock"]])
		element("th", header, text, name);

	for(const b of order){
		const row = element("tr", $("shares")), biome = l.biomes[b];
		const button = element("button", element("td", row));
		swatch(button, b);
		element("span", button, biome.name);
		button.onclick = () => { selected.has(b) ? selected.delete(b) : selected.add(b); buildEditor(); refresh(); };

		const track = element("div", element("td", row, undefined, "bar"), undefined, "track");
		const bars = [1, 0.4].map(opacity => {
			const bar = element("div", track);
			bar.style.background = cssFill(b);
			bar.style.opacity = opacity;
			return bar;
		});
		const [share, before, outside] = [0, 0, 0].map(() => element("td", row, "", "number"));
		element("td", row, biome.boxes.length, "number");

		const lock = element("input", element("td", row));
		lock.type = "checkbox";
		lock.title = "\"Fit boxes\" never changes the boxes of locked biomes";
		lock.setAttribute("aria-label", "Lock " + biome.name);
		lock.checked = locked.has(biome);
		lock.onchange = () => lock.checked ? locked.add(biome) : locked.delete(biome);

		live.shares.push(() => {
			const total = l.codes.length, most = Math.max(...l.count);
			[l.count[b] - l.outsideCount[b], l.outsideCount[b]].forEach((part, i) => {
				bars[i].style.width = part/most*100 + "%";
				bars[i].hidden = part == 0;
			});
			share.textContent = percent(l.count[b], total);
			before.textContent = percent(l.countBefore[b], total);
			outside.textContent = percent(l.outsideCount[b], total);
			row.className = isOn(b) ? "" : "off";
			button.setAttribute("aria-pressed", selected.has(b));
		});
	}

	live.shares.push(() => {
		const outside = l.outside.reduce((a, b) => a+b, 0);
		$("summary").textContent = (outside ? `${percent(outside, l.codes.length)} of the chunks are outside every climate box and get the biome of the nearest one: the lighter end of each bar.`
			: "Every chunk is inside a climate box.") + " Click biomes to highlight them and edit their boxes.";
		$("boxes").replaceChildren();
		const boxHeader = element("tr", $("boxes"));
		for(const text of ["Biome", ...DIMENSIONS, "Priority"])
			element("th", boxHeader, text);
		for(const {b, box} of l.flat){
			const row = element("tr", $("boxes"));
			element("td", row, l.biomes[b].name);
			box.ranges.forEach(r => element("td", row, rangeText(r)));
			element("td", row, box.priority);
		}
	});
}

// Shares the boxes of the files would have with the same chunks
function measureFiles(l){
	const current = l.biomes.map(biome => biome.boxes);
	l.biomes.forEach(biome => biome.boxes = biome.loaded);
	selectBiomes(l);
	l.countBefore = l.count;
	l.biomes.forEach((biome, b) => biome.boxes = current[b]);
	selectBiomes(l);
}

/* Wanted chances */

function addTarget(d, low, high){
	layer.targets.push({d, low, high, wanted: {}});
	buildTargets();
	refresh();
	$("targets").lastChild.scrollIntoView({block: "nearest"});
}

function buildTargets(){
	const l = layer;
	live.targets = [];
	$("targets").replaceChildren();

	for(const target of l.targets){
		const block = element("div", $("targets"), undefined, "block"), head = element("div", block, undefined, "row");
		const attribute = element("select", head);
		attribute.setAttribute("aria-label", "Attribute");
		DIMENSIONS.forEach((name, d) => element("option", attribute, name).value = d);
		attribute.value = target.d;
		attribute.onchange = () => { target.d = Number(attribute.value); refresh(); };

		const commit = () => {
			const low = round(lowField.valueAsNumber), high = round(highField.valueAsNumber);
			if(low >= -1 && high <= 1 && low < high){ target.low = low; target.high = high; status(""); }
			else status("The range needs its start below its end, both from -1 to 1", true);
			refresh();
		};
		const lowField = numberField(head, "Start of the range", SNAP, commit);
		element("span", head, "to");
		const highField = numberField(head, "End of the range", SNAP, commit);
		const remove = element("button", head, "Remove", "push");
		remove.onclick = () => { l.targets.splice(l.targets.indexOf(target), 1); buildTargets(); refresh(); };

		const table = element("table", block), header = element("tr", table);
		for(const [text, name] of [["Biome"], ["Now", "number"], ["Wanted %", "number"], ["Off by", "number"]])
			element("th", header, text, name);

		const rows = l.biomes.map((biome, b) => {
			const row = element("tr", table), name = element("div", element("td", row), undefined, "name");
			swatch(name, b);
			element("span", name, biome.name);
			const now = element("td", row, "", "number");
			const wanted = numberField(element("td", row, undefined, "number"), `Wanted chance of ${biome.name}`, 1, () => {
				const chance = wanted.valueAsNumber;
				if(Number.isNaN(chance)) delete target.wanted[b];
				else target.wanted[b] = clamp(chance, 0, 100);
				refresh();
			});
			wanted.min = 0;
			wanted.max = 100;
			return {now, wanted, off: element("td", row, "", "number")};
		});
		const note = element("div", block, "", "note");

		live.targets.push(() => {
			const {counts, total} = countRange(l, target.d, target.low, target.high);
			lowField.value = target.low;
			highField.value = target.high;
			rows.forEach((row, b) => {
				const wanted = target.wanted[b];
				row.now.textContent = percent(counts[b], total);
				row.wanted.value = wanted ?? "";
				row.off.textContent = wanted === undefined || !total ? "" : (counts[b]/total*100 - wanted).toFixed(1);
			});
			note.textContent = `${percent(total, l.codes.length)} of the chunks are in this range. Wanted in total: ${round(wantedTotal(target))}%.`
				+ (wantedTotal(target) > 100 ? " This is above 100%, so it can't be fitted." : "")
				+ (total < FEW ? ` Only ${total} chunks are in this range, which is too few to trust.` : "");
		});
	}
}

function wantedTotal(target){ return Object.values(target.wanted).reduce((a, b) => a+b, 0); }
function hasWanted(target){ return Object.keys(target.wanted).length > 0; }

// Biggest difference between a wanted chance and the one the boxes give
function worstError(l){
	let worst = 0;
	for(const target of l.targets){
		const {counts, total} = countRange(l, target.d, target.low, target.high);
		for(const b in target.wanted)
			worst = Math.max(worst, Math.abs((total ? counts[b]/total*100 : 0) - target.wanted[b]));
	}
	return worst;
}
function errorText(l){ return l.targets.some(hasWanted) ? ` The wanted chance that is farthest is off by ${worstError(l).toFixed(1)} points.` : ""; }

/* Box editor */

function buildEditor(){
	const l = layer;
	live.editor = [];
	$("editor").replaceChildren();
	$("editorHint").hidden = selected.size > 0;

	l.flat.forEach(({b, box}, j) => {
		if(!selected.has(b)) return;

		const biome = l.biomes[b], block = element("div", $("editor"), undefined, "block"), head = element("div", block, undefined, "name");
		swatch(head, b);
		element("span", head, biome.name + (biome.boxes.length > 1 ? `, box ${biome.boxes.indexOf(box)+1}` : ""), "title");

		const table = element("table", block), header = element("tr", table);
		for(const [text, name] of [["Attribute"], ["Min", "number"], ["Max", "number"], ["Chunks", "number"]])
			element("th", header, text, name);

		DIMENSIONS.forEach((name, d) => {
			const row = element("tr", table);
			element("td", row, name);
			const fields = ["Min", "Max"].map((side, s) => numberField(element("td", row, undefined, "number"), `${side} ${name} of ${biome.name}`, SNAP, input => {
				const range = [...l.flat[j].box.ranges[d]];
				range[s] = round(input.valueAsNumber);
				if(range[0] >= -1 && range[1] <= 1 && range[0] < range[1]) edit(() => l.flat[j].box.ranges[d] = range);
				else{ status("Min must be below max, both from -1 to 1", true); refresh(); }
			}));
			const chunks = element("td", row, "", "number");
			live.editor.push(() => {
				const range = l.flat[j].box.ranges[d];
				fields.forEach((field, s) => field.value = range[s]);
				chunks.textContent = percent(countRange(l, d, ...range).total, l.codes.length);
			});
		});

		const row = element("tr", table);
		element("td", row, "Priority");
		const priority = numberField(element("td", row, undefined, "number"), `Priority of ${biome.name}`, 1, input => {
			if(Number.isInteger(input.valueAsNumber)) edit(() => l.flat[j].box.priority = input.valueAsNumber);
			else{ status("The priority must be a whole number", true); refresh(); }
		});
		const note = element("div", block, "", "note");
		live.editor.push(() => {
			priority.value = l.flat[j].box.priority;
			note.textContent = `${percent(l.inside[j], l.codes.length)} of the chunks are inside this box, and it wins ${percent(l.wins[j], l.codes.length)}.`;
		});
	});
}

/* Changes to the boxes */

function snapshot(){ return JSON.stringify(layer.biomes.map(biome => biome.boxes)); }

function edit(change){
	const before = snapshot();
	change();
	if(snapshot() != before) layer.history.push(before);
	status("");
	update();
}

function isChanged(l){ return l.biomes.some(isBiomeChanged); }
function isBiomeChanged(biome){ return JSON.stringify(biome.boxes) != JSON.stringify(biome.loaded); }

/* Pair plot */

function buildPlot(){
	element("div", $("plot"));
	DIMENSIONS.forEach(name => element("div", $("plot"), name, "column"));

	for(let y=0; y < D; y++){
		element("div", $("plot"), DIMENSIONS[y], "side");
		for(let x=0; x < D; x++){
			const canvas = element("canvas", $("plot"));
			const kind = x == y ? "share" : x < y ? "points" : "boxes";
			const cell = {canvas, x, y, kind, context: canvas.getContext("2d")};
			canvas.setAttribute("role", "img");
			canvas.setAttribute("aria-label", kind == "share" ? `Share of each biome along ${DIMENSIONS[x]}` : `${kind == "points" ? "Chunks" : "Climate boxes"}: ${DIMENSIONS[x]} and ${DIMENSIONS[y]}`);
			canvas.onpointerdown = e => startDrag(cell, e);
			canvas.onpointermove = e => drag ? moveDrag(e) : hover(cell, e);
			canvas.onpointerup = canvas.onpointercancel = endDrag;
			canvas.onpointerleave = () => { if(!drag){ hideTooltip(); draw(cell); } };
			cells.push(cell);
		}
	}
	new ResizeObserver(() => cells.forEach(c => draw(c))).observe($("plot"));
}

// Margins hold the tick labels
const MARGIN = {left: 32, right: 6, top: 6, bottom: 18};
function px(cell, v){ return MARGIN.left + (v+1)/2*cell.width; }
function py(cell, v){ return MARGIN.top + (1-v)/2*cell.height; }
function shareHeight(cell){ return cell.height*(1-STRIP) - 4; }

// Position and values under the pointer
function pointer(cell, e){
	const bounds = cell.canvas.getBoundingClientRect(), x = e.clientX - bounds.left, y = e.clientY - bounds.top;
	return {x, y, vx: (x - MARGIN.left)/cell.width*2 - 1, vy: 1 - (y - MARGIN.top)/cell.height*2};
}

function pickPoints(){
	const l = layer, off = [], on = [];
	for(let i=0; i < l.codes.length && on.length < MAX_POINTS; i++){
		if($("gaps").checked && !l.outside[i]) continue;
		if(isOn(l.codes[i])) on.push(i);
		else if(off.length < MAX_POINTS) off.push(i);
	}
	points = [...off, ...on];
}

function draw(cell, hovered){
	const {canvas, context: c} = cell;
	const ratio = window.devicePixelRatio || 1, size = canvas.clientWidth;
	if(!size) return;
	if(canvas.width != Math.round(size*ratio)) canvas.width = canvas.height = Math.round(size*ratio);

	cell.width = size - MARGIN.left - MARGIN.right;
	cell.height = size - MARGIN.top - MARGIN.bottom;
	c.setTransform(ratio, 0, 0, ratio, 0, 0);
	c.clearRect(0, 0, size, size);
	c.font = "10px system-ui, sans-serif";
	c.lineWidth = 1;

	const share = cell.kind == "share";
	for(const v of [-1, -0.5, 0, 0.5, 1]){
		const x = Math.round(px(cell, v)) + 0.5, y = Math.round(py(cell, v)) + 0.5;
		c.strokeStyle = v == -1 ? theme.axis : theme.grid;
		c.beginPath();
		c.moveTo(x, MARGIN.top); c.lineTo(x, MARGIN.top + cell.height);
		if(!share || v == -1){ c.moveTo(MARGIN.left, y); c.lineTo(MARGIN.left + cell.width, y); }
		c.stroke();
		if(v % 1) continue;
		c.fillStyle = theme.muted;
		c.textAlign = v == 1 ? "right" : "center"; c.textBaseline = "top";
		c.fillText(v, x + (v == 1 ? 4 : 0), MARGIN.top + cell.height + 5);
		if(share) continue;
		c.textAlign = "right"; c.textBaseline = "middle";
		c.fillText(v, MARGIN.left - 5, y);
	}

	if(share) drawShare(cell, hovered);
	else if(cell.kind == "points") drawPoints(cell, hovered);
	else drawBoxes(cell, hovered);
}

function drawPoint(c, x, y, striped, radius){
	c.beginPath();
	if(striped){
		const r = radius*1.6;
		c.moveTo(x, y-r); c.lineTo(x+r, y+r*0.8); c.lineTo(x-r, y+r*0.8); c.closePath();
	}
	else c.arc(x, y, radius, 0, Math.PI*2);
	c.fill();
}

function drawPoints(cell, hovered){
	const c = cell.context, l = layer;
	for(const i of points){
		const b = l.codes[i];
		c.fillStyle = isOn(b) ? color(b) : theme.rest;
		drawPoint(c, px(cell, value(l, i, cell.x)), py(cell, value(l, i, cell.y)), isStriped(b), 1.5);
	}
	if(hovered !== undefined){
		const x = px(cell, value(l, hovered, cell.x)), y = py(cell, value(l, hovered, cell.y)), b = l.codes[hovered];
		c.fillStyle = theme.surface; drawPoint(c, x, y, isStriped(b), 7);
		c.fillStyle = isOn(b) ? color(b) : theme.muted; drawPoint(c, x, y, isStriped(b), 5);
	}
}

// Biggest boxes first, so the small ones stay on top
function boxesOf(cell){
	const list = layer.flat.map(({b, box}) => {
		const x = box.ranges[cell.x], y = box.ranges[cell.y];
		return {b, box, x, y, area: (x[1]-x[0])*(y[1]-y[0])};
	});
	return list.sort((p, q) => isOn(p.b) - isOn(q.b) || q.area - p.area);
}

function drawBoxes(cell, hovered){
	const c = cell.context;
	for(const {b, box, x, y} of boxesOf(cell)){
		const on = isOn(b), strong = box === hovered;
		const left = px(cell, x[0]) + 1.5, top = py(cell, y[1]) + 1.5;
		const width = px(cell, x[1]) - left - 1.5, height = py(cell, y[0]) - top - 1.5;

		c.fillStyle = c.strokeStyle = on ? color(b) : theme.rest;
		c.globalAlpha = strong ? 0.35 : on ? 0.08 : 0;
		c.fillRect(left, top, width, height);
		c.globalAlpha = 1;
		c.lineWidth = strong ? 3 : on ? 1.5 : 1;
		c.setLineDash(isStriped(b) ? [5, 3] : []);
		c.strokeRect(left, top, width, height);
	}
	c.setLineDash([]);
}

function stripes(c, fill){
	const tile = document.createElement("canvas"), ratio = window.devicePixelRatio || 1;
	tile.width = tile.height = 6;
	const t = tile.getContext("2d");
	t.fillStyle = theme.surface; t.fillRect(0, 0, 6, 6);
	t.strokeStyle = fill; t.lineWidth = 2.8;
	t.beginPath();
	for(const o of [-6, 0, 6]){ t.moveTo(o-1, 7); t.lineTo(o+7, -1); }
	t.stroke();
	const pattern = c.createPattern(tile, "repeat");
	pattern.setTransform(new DOMMatrix().scale(1/ratio));
	return pattern;
}

function drawShare(cell, hovered){
	const c = cell.context, l = layer, bins = l.bins[cell.x];
	const totals = bins.map(bin => bin.reduce((a, b) => a+b, 0)), most = Math.max(...totals);
	const fills = l.biomes.map((_, b) => !isOn(b) ? theme.rest : isStriped(b) ? stripes(c, color(b)) : color(b));
	const bottom = MARGIN.top + cell.height, strip = cell.height*STRIP, height = shareHeight(cell);

	c.fillStyle = theme.muted;
	c.textAlign = "right"; c.textBaseline = "middle";
	for(const share of [0, 0.5, 1])
		c.fillText(share*100 + "%", MARGIN.left - 4, MARGIN.top + (1-share)*height + (share == 1 ? 3 : 0));

	bins.forEach((bin, i) => {
		if(totals[i] == 0) return;
		const x = MARGIN.left + i/BINS*cell.width, width = cell.width/BINS;
		let y = MARGIN.top + height;

		c.globalAlpha = totals[i] < FEW ? 0.3 : 1;
		bin.forEach((count, b) => {
			const h = count/totals[i]*height;
			if(h == 0) return;
			c.fillStyle = fills[b];
			c.fillRect(x, y-h, width + (totals[i] < FEW ? 0 : 0.5), h > 2 && isOn(b) ? h-1 : h);
			y -= h;
		});
		c.globalAlpha = 1;
		c.fillStyle = theme.axis;
		c.fillRect(x, bottom - totals[i]/most*strip, width+0.5, totals[i]/most*strip);

		if(i === hovered){
			c.strokeStyle = theme.text;
			c.strokeRect(x, MARGIN.top, width, cell.height);
		}
	});

	// Ranges with wanted chances, and the one being dragged
	const ranges = l.targets.filter(t => t.d == cell.x).map(t => [t.low, t.high]);
	if(drag && drag.cell == cell && drag.range) ranges.push(drag.range);
	c.strokeStyle = theme.text;
	c.lineWidth = 2;
	for(const [low, high] of ranges)
		c.strokeRect(px(cell, low), MARGIN.top, px(cell, high) - px(cell, low), cell.height);
}

/* Dragging: edges of the boxes of highlighted biomes, or a range over a diagonal plot */

function findEdge(cell, x, y){
	for(const {b, box, x: rx, y: ry} of boxesOf(cell).reverse()){
		if(!selected.has(b)) continue;
		const left = px(cell, rx[0]), right = px(cell, rx[1]), top = py(cell, ry[1]), bottom = py(cell, ry[0]);
		if(x < left-GRAB || x > right+GRAB || y < top-GRAB || y > bottom+GRAB) continue;

		const sides = {x: Math.abs(x-left) <= GRAB ? 0 : Math.abs(x-right) <= GRAB ? 1 : -1, y: Math.abs(y-bottom) <= GRAB ? 0 : Math.abs(y-top) <= GRAB ? 1 : -1};
		if(sides.x >= 0 || sides.y >= 0) return {box, ...sides};
	}
}

function cursorOf(edge){
	if(!edge) return "default";
	if(edge.x >= 0 && edge.y >= 0) return edge.x == edge.y ? "nesw-resize" : "nwse-resize";
	return edge.x >= 0 ? "ew-resize" : "ns-resize";
}

function snap(v){ return round(clamp(Math.round(v/SNAP)*SNAP, -1, 1)); }

function startDrag(cell, e){
	if(fitting || e.button != 0) return;
	const p = pointer(cell, e);

	if(cell.kind == "share"){
		if(p.vx < -1 || p.vx > 1) return;
		drag = {cell, start: p.vx};
	}
	else if(cell.kind == "boxes"){
		const edge = findEdge(cell, p.x, p.y);
		if(!edge) return;
		drag = {cell, edge, before: snapshot()};
	}
	else return;

	cell.canvas.setPointerCapture(e.pointerId);
	e.preventDefault();
}

function moveDrag(e){
	const {cell, edge, start} = drag, p = pointer(cell, e);
	$("tooltip").replaceChildren();

	if(edge){
		for(const [axis, v] of [["x", p.vx], ["y", p.vy]]){
			const side = edge[axis], range = edge.box.ranges[cell[axis]];
			if(side < 0) continue;
			const moved = snap(v);
			if(side == 0 ? moved < range[1] : moved > range[0]) range[side] = moved;
			tipLine(rangeText(range), DIMENSIONS[cell[axis]]);
		}
		scheduleUpdate();
	}
	else{
		const range = [snap(Math.min(start, p.vx)), snap(Math.max(start, p.vx))];
		drag.range = range[0] < range[1] ? range : undefined;
		if(drag.range) tipLine(rangeText(range), DIMENSIONS[cell.x]);
		draw(cell);
	}
	placeTooltip(e);
}

function endDrag(){
	if(!drag) return;
	const {cell, before, range} = drag;
	drag = undefined;
	hideTooltip();

	if(range) addTarget(cell.x, ...range);
	else if(before && before != snapshot()){
		layer.history.push(before);
		status("");
		update();
	}
	else draw(cell);
}

/* Tooltips */

function hover(cell, e){
	const {x, y, vx, vy} = pointer(cell, e), l = layer, tip = $("tooltip");
	let hit;
	tip.replaceChildren();

	if(cell.kind == "points"){
		let nearest = 12*12;
		for(const i of points){
			if(!isOn(l.codes[i])) continue;
			const dx = px(cell, value(l, i, cell.x)) - x, dy = py(cell, value(l, i, cell.y)) - y;
			if(dx*dx + dy*dy < nearest){ nearest = dx*dx + dy*dy; hit = i; }
		}
		if(hit !== undefined){
			tipTitle(l.codes[hit]);
			DIMENSIONS.forEach((name, d) => tipLine(value(l, hit, d).toFixed(2), name));
			if(l.outside[hit]) element("div", tip, "Outside every box: this is the nearest one", "note");
		}
	}
	else if(cell.kind == "boxes"){
		const edge = fitting ? undefined : findEdge(cell, x, y);
		const under = boxesOf(cell).filter(p => isOn(p.b) && vx >= p.x[0] && vx <= p.x[1] && vy >= p.y[0] && vy <= p.y[1]).reverse();
		const first = edge ? l.flat.find(f => f.box == edge.box) : under[0];
		cell.canvas.style.cursor = cursorOf(edge);
		if(first){
			hit = first.box;
			tipTitle(first.b);
			hit.ranges.forEach((r, d) => tipLine(rangeText(r), DIMENSIONS[d]));
			tipLine(hit.priority, "Priority");
			const others = [...new Set(under.map(p => p.b))].filter(b => b != first.b).map(b => l.biomes[b].name);
			if(others.length) element("div", tip, "Also here: " + others.join(", "), "note");
			if(edge) element("div", tip, "Drag to move this edge", "note");
		}
	}
	else if(vx >= -1 && vx < 1){
		const bin = Math.floor((vx+1)/2*BINS), counts = l.bins[cell.x][bin], total = counts.reduce((a, b) => a+b, 0);
		hit = bin;
		cell.canvas.style.cursor = "col-resize";
		element("div", tip, `${DIMENSIONS[cell.x]} ${(bin/BINS*2-1).toFixed(2)} to ${((bin+1)/BINS*2-1).toFixed(2)}`, "title");
		counts.map((n, b) => [n, b]).filter(p => p[0]).sort((p, q) => q[0]-p[0]).forEach(([n, b]) => tipLine(percent(n, total), l.biomes[b].name, b));
		element("div", tip, `${percent(total, l.codes.length)} of the chunks are in this range`, "note");
	}

	if(hit === undefined) hideTooltip();
	else placeTooltip(e);
	draw(cell, hit);
}

function placeTooltip(e){
	const tip = $("tooltip");
	if(!tip.hasChildNodes()) return hideTooltip();
	tip.style.display = "block";
	const w = tip.offsetWidth, h = tip.offsetHeight;
	tip.style.left = (e.clientX + 16 + w > innerWidth ? Math.max(4, e.clientX - 16 - w) : e.clientX + 16) + "px";
	tip.style.top = Math.max(4, Math.min(e.clientY + 16, innerHeight - h - 4)) + "px";
}
function hideTooltip(){ $("tooltip").style.display = "none"; }
function tipTitle(b){
	const title = element("div", $("tooltip"), undefined, "title");
	swatch(title, b);
	element("span", title, layer.biomes[b].name);
}
function tipLine(strong, text, biome){
	const line = element("div", $("tooltip"), undefined, "line");
	if(biome !== undefined) element("span", line, "", "key").style.background = cssFill(biome);
	element("b", line, strong);
	element("span", line, text);
}

/*
Solver. The model keeps the biome of every chunk up to date while boxes change, and can take the last changes back,
so trying a change only costs the chunks it affects
*/

function createModel(l, targets){
	const v = l.values, n = v.length/D;
	const boxes = l.flat.map(({b, box}) => ({b, ranges: box.ranges.map(r => [...r]), priority: box.priority}));
	const start = boxes.map(box => ({ranges: box.ranges.map(r => [...r]), priority: box.priority}));
	const member = boxes.map(box => Uint8Array.from({length: n}, (_, i) => contains(box.ranges, v, i*D)));
	const winner = new Int16Array(n), outside = new Uint8Array(n), distance = new Float64Array(n);
	const inTarget = targets.map(t => Uint8Array.from({length: n}, (_, i) => inRange(v[i*D+t.d], t.low, t.high)));
	const totals = inTarget.map(list => list.reduce((a, b) => a+b, 0));
	const counts = targets.map(() => l.biomes.map(() => 0)), shares = l.biomes.map(() => 0);
	const free = l.biomes.map((_, b) => !targets.some(t => b in t.wanted));
	const isElsewhere = Uint8Array.from({length: n}, (_, i) => !inTarget.some(list => list[i])), elsewhere = l.biomes.map(() => 0);
	let gaps = 0, journal = [];

	function add(i, sign){
		const b = boxes[winner[i]].b;
		shares[b] += sign;
		elsewhere[b] += sign*isElsewhere[i];
		gaps += sign*outside[i];
		for(let t=0; t < counts.length; t++)
			if(inTarget[t][i]) counts[t][b] += sign;
	}
	function assign(i, j, isOutside, d){
		add(i, -1);
		winner[i] = j; outside[i] = isOutside; distance[i] = d;
		add(i, 1);
	}
	function set(i, j, isOutside, d){
		journal.push(i, winner[i], outside[i], distance[i]);
		assign(i, j, isOutside, d);
	}
	// The first box of the list wins ties
	function beats(j, k){ return boxes[j].priority > boxes[k].priority || (boxes[j].priority == boxes[k].priority && j < k); }
	function find(i){
		let best = -1, nearest = Infinity;
		for(let j=0; j < boxes.length; j++)
			if(member[j][i] && (best < 0 || beats(j, best))) best = j;
		if(best >= 0) return [best, 0, 0];
		for(let j=0; j < boxes.length; j++){
			const d = squaredDistance(boxes[j].ranges, v, i*D);
			if(d < nearest){ best = j; nearest = d; }
		}
		return [best, 1, nearest];
	}

	for(let i=0; i < n; i++){
		[winner[i], outside[i], distance[i]] = find(i);
		add(i, 1);
	}
	const firstShares = [...shares], firstElsewhere = [...elsewhere], firstGaps = gaps;

	// Changes a box and returns what "undo" needs
	function change(j, ranges, priority){
		const box = boxes[j], mine = member[j], flips = [], old = {j, ranges: box.ranges, priority: box.priority, flips, journal: []};
		journal = old.journal;
		box.ranges = ranges;

		if(priority != box.priority){
			box.priority = priority;
			for(let i=0; i < n; i++){
				if(!mine[i]) continue;
				const [best] = find(i);
				if(best != winner[i]) set(i, best, 0, 0);
			}
		}
		for(let i=0; i < n; i++){
			const now = contains(ranges, v, i*D) ? 1 : 0;
			if(now != mine[i]){
				mine[i] = now;
				flips.push(i);
				if(now){ if(outside[i] || beats(j, winner[i])) set(i, j, 0, 0); }
				else if(winner[i] == j) set(i, ...find(i));
			}
			else if(outside[i]){
				const d = squaredDistance(ranges, v, i*D);
				if(winner[i] == j){
					if(d < distance[i]) set(i, j, 1, d);
					else if(d > distance[i]) set(i, ...find(i));
				}
				else if(d < distance[i] || (d == distance[i] && j < winner[i])) set(i, j, 1, d);
			}
		}
		return old;
	}
	function undo(old){
		for(let k=old.journal.length-4; k >= 0; k -= 4)
			assign(old.journal[k], old.journal[k+1], old.journal[k+2], old.journal[k+3]);
		for(const i of old.flips) member[old.j][i] ^= 1;
		boxes[old.j].ranges = old.ranges;
		boxes[old.j].priority = old.priority;
	}
	function cost(){
		let total = GAP_COST*Math.max(0, gaps - firstGaps)/n;
		targets.forEach((t, k) => {
			for(const b in t.wanted){
				const error = (totals[k] ? counts[k][b]/totals[k] : 0) - t.wanted[b]/100;
				total += error*error;
			}
		});
		shares.forEach((share, b) => {
			const moved = (free[b] ? share - firstShares[b] : elsewhere[b] - firstElsewhere[b])/n;
			total += SHARE_COST*moved*moved;
		});
		boxes.forEach((box, j) => {
			for(let d=0; d < D; d++)
				total += MOVE_COST*(Math.abs(box.ranges[d][0] - start[j].ranges[d][0]) + Math.abs(box.ranges[d][1] - start[j].ranges[d][1]));
			total += PRIORITY_COST*Math.abs(box.priority - start[j].priority);
		});
		return total;
	}
	return {boxes, change, undo, cost, winner};
}

// Every change the solver can try from the current boxes. Each one is a list of [box, ranges, priority]
function listMoves(l, boxes, usePriorities, maxPriority){
	const moves = [], isFree = box => !locked.has(l.biomes[box.b]);
	const signed = [...STEPS, ...STEPS.map(s => -s)];

	// Returns nothing if the range would be too small
	function withRange(box, d, low, high){
		low = round(clamp(low, -1, 1));
		high = round(clamp(high, -1, 1));
		const old = box.ranges[d];
		if(high - low < Math.min(MIN_WIDTH, old[1] - old[0]) - 0.00001 || (low == old[0] && high == old[1])) return;
		return box.ranges.map((r, k) => k == d ? [low, high] : r);
	}

	boxes.forEach((box, j) => {
		if(!isFree(box)) return;
		for(let d=0; d < D; d++){
			const [low, high] = box.ranges[d];
			for(const step of signed){
				const options = [[low + step, high], [low, high + step]];
				if(low > -1 && high < 1) options.push([low + step, high + step]);
				for(const option of options){
					const ranges = withRange(box, d, ...option);
					if(ranges) moves.push([[j, ranges, box.priority]]);
				}
			}
			if(high >= 1) continue;

			// Seams with the boxes that start around the end of this one
			boxes.forEach((other, k) => {
				if(other.b == box.b || !isFree(other) || other.ranges[d][0] <= -1 || Math.abs(other.ranges[d][0] - high) > SEAM) return;
				for(const step of signed){
					const ranges = withRange(box, d, low, high + step), otherRanges = withRange(other, d, high + step, other.ranges[d][1]);
					if(ranges && otherRanges) moves.push([[j, ranges, box.priority], [k, otherRanges, other.priority]]);
				}
			});
		}
		if(!usePriorities) return;
		for(let priority=0; priority <= maxPriority; priority++)
			if(priority != box.priority) moves.push([[j, box.ranges, priority]]);
	});
	return moves;
}

async function fit(){
	const l = layer, targets = l.targets.filter(hasWanted);
	if(!targets.length) return status("Set at least one wanted chance first. Drag over a diagonal plot, or use \"Add a range\"", true);
	if(targets.some(t => wantedTotal(t) > 100)) return status("A range has wanted chances above 100% in total", true);
	if(l.biomes.every(biome => locked.has(biome))) return status("Every biome is locked", true);

	const few = targets.some(t => countRange(l, t.d, t.low, t.high).total < FEW) ? " A range has too few chunks to trust its chances." : "";
	const before = snapshot(), usePriorities = $("priorities").checked;
	setFitting(true);
	status("Fitting...");
	await pause();

	const model = createModel(l, targets), maxPriority = Math.max(...model.boxes.map(box => box.priority)) + 1;
	let cost = model.cost(), steps = 0, shown = performance.now();

	while(!stopped){
		let best, bestCost = cost - MIN_GAIN;
		for(const move of listMoves(l, model.boxes, usePriorities, maxPriority)){
			const done = move.map(part => model.change(...part)), moveCost = model.cost();
			done.reverse().forEach(model.undo);
			if(moveCost < bestCost){ best = move; bestCost = moveCost; }
			if(performance.now() - shown > 40){
				await pause();
				shown = performance.now();
				if(stopped) break;
			}
		}
		if(!best || stopped) break;

		best.forEach(part => model.change(...part));
		cost = bestCost;
		steps++;
		model.boxes.forEach((box, j) => {
			l.flat[j].box.ranges = box.ranges.map(r => [...r]);
			l.flat[j].box.priority = box.priority;
		});
		update();
		status(`Fitting... ${steps} changes so far.${errorText(l)}`);
	}

	const text = stopped ? `Stopped after ${steps} changes.` : steps ? `Done after ${steps} changes.` : "No change gets closer to the wanted chances.";
	if(snapshot() != before) l.history.push(before);
	setFitting(false);
	updateAndSort();
	status(text + errorText(l) + few + (steps ? " \"Check again\" tests the boxes with other chunks." : ""));
}

function pause(){
	return new Promise(resolve => {
		const channel = new MessageChannel();
		channel.port1.onmessage = resolve;
		channel.port2.postMessage(0);
	});
}

// Nothing but the Stop button works while the solver runs
function setFitting(on){
	fitting = on;
	stopped = false;
	$("stop").hidden = !on;
	$("fit").hidden = on;
	$("main").inert = $("side").inert = on;
	for(const b of $("tabs").children) b.disabled = on;
	$("priorities").disabled = on;
}

/* Server */

async function post(action, data){
	let response;
	try{
		response = await fetch(action, {method: "POST", body: JSON.stringify(data)});
	}
	catch{
		throw new Error("The script isn't running anymore. Run it again to check or export");
	}
	if(!response.ok) throw new Error("The script refused the request");
	const result = await response.json();
	if(result.error) throw new Error(result.error);
	return result;
}

async function checkAgain(){
	const l = layer;
	setFitting(true);
	$("stop").hidden = true;
	status("Sampling other chunks...");

	try{
		l.values = decode((await post("check", {layer: l.name})).values);
		measureFiles(l);
		setFitting(false);
		buildShares();
		refresh();
		status(`Checked with ${l.codes.length.toLocaleString("en-US")} other random chunks.${errorText(l)}`);
	}
	catch(e){
		setFitting(false);
		refresh();
		status(e.message, true);
	}
}

function openExport(){
	const biomes = DATA.layers.flatMap(l => l.biomes).filter(isBiomeChanged);
	$("dialogText").textContent = `${biomes.length == 1 ? "1 biome profile" : biomes.length + " biome profiles"} will change, and only in the climate boxes. The original files are copied to the temp folder first. `
		+ "The game needs a new Client and Server build to use them, and chunks that were already generated keep their biomes.";
	$("changes").replaceChildren();
	const header = element("tr", $("changes"));
	for(const text of ["Biome", "Box", "Value", "Now in the file", "New"])
		element("th", header, text);

	for(const biome of biomes){
		biome.boxes.forEach((box, i) => {
			const old = biome.loaded[i];
			const rows = DIMENSIONS.map((name, d) => [name, rangeText(old.ranges[d]), rangeText(box.ranges[d])]);
			rows.push(["Priority", String(old.priority), String(box.priority)]);
			for(const [name, before, after] of rows){
				if(before == after) continue;
				const row = element("tr", $("changes"));
				for(const text of [biome.name, i+1, name, before, after])
					element("td", row, text);
			}
		});
	}
	$("dialog").showModal();
}

async function confirmExport(){
	const biomes = DATA.layers.flatMap(l => l.biomes).filter(isBiomeChanged);
	$("dialog").close();
	try{
		const result = await post("export", {changes: biomes.map(({codename, loaded, boxes}) => ({codename, loaded, boxes}))});
		biomes.forEach(biome => biome.loaded = copy(biome.boxes));
		DATA.layers.forEach(measureFiles);
		refresh();
		status(`Exported ${result.files.join(", ")}. The original files are in ${result.backup}`);
	}
	catch(e){ status(e.message, true); }
}

/* State */

function readTheme(){
	const style = getComputedStyle(document.documentElement);
	theme = {};
	for(const name of ["surface", "text", "muted", "grid", "axis", "rest", ...Array.from({length: COLORS}, (_, i) => "c" + i)])
		theme[name] = style.getPropertyValue("--" + name).trim();
}

// Shows the current state
function refresh(){
	$("all").disabled = selected.size == 0;
	$("undo").disabled = fitting || !layer.history.length;
	$("reset").disabled = fitting || !isChanged(layer);
	$("check").disabled = fitting || !DATA.server;
	$("export").disabled = fitting || !DATA.server || !DATA.layers.some(isChanged);
	pickPoints();
	Object.values(live).flat().forEach(show => show());
	cells.forEach(c => draw(c));
}

// Picks the biomes again after the boxes change
function update(){
	selectBiomes(layer);
	refresh();
}

// Also sorts the biomes by their new shares. Edits by hand don't, so the list doesn't move while a value is being changed
function updateAndSort(){
	selectBiomes(layer);
	buildShares();
	refresh();
}

let scheduled = false;
function scheduleUpdate(){
	if(scheduled) return;
	scheduled = true;
	requestAnimationFrame(() => { scheduled = false; update(); });
}

// The layer is kept in the address, so reloading the page stays on it
function openLayer(name){
	layer = DATA.layers.find(l => l.name == name) || DATA.layers[0];
	selected.clear();
	history.replaceState(null, "", "#" + layer.name);
	for(const tab of $("tabs").children)
		tab.setAttribute("aria-pressed", tab.textContent == layer.title);
	status("");
	buildShares();
	buildTargets();
	buildEditor();
	refresh();
}

$("subtitle").textContent = `${(DATA.layers[0].values.length/D).toLocaleString("en-US")} random chunks per layer, picked over many random worlds. Read from the biome profiles on ${DATA.date}.`
	+ (DATA.server ? "" : " This is a saved page: run the script without --output to check again or export.");
DATA.layers.forEach(l => {
	measureFiles(l);
	element("button", $("tabs"), l.title).onclick = () => openLayer(l.name);
});
$("all").onclick = () => { selected.clear(); buildEditor(); refresh(); };
$("gaps").onchange = refresh;
$("add").onclick = () => addTarget(3, -0.2, 0.2);
$("fit").onclick = fit;
$("stop").onclick = () => stopped = true;
$("check").onclick = checkAgain;
$("undo").onclick = () => {
	JSON.parse(layer.history.pop()).forEach((boxes, b) => layer.biomes[b].boxes = boxes);
	status("");
	updateAndSort();
};
$("reset").onclick = () => {
	edit(() => layer.biomes.forEach(biome => biome.boxes = copy(biome.loaded)));
	updateAndSort();
};
$("export").onclick = openExport;
$("confirm").onclick = confirmExport;
$("cancel").onclick = () => $("dialog").close();
matchMedia("(prefers-color-scheme: dark)").onchange = () => { readTheme(); refresh(); };
addEventListener("beforeunload", e => { if(DATA.server && DATA.layers.some(isChanged)) e.preventDefault(); });
new ResizeObserver(() => document.body.style.setProperty("--bar", $("bar").offsetHeight + "px")).observe($("bar"));
readTheme();
buildPlot();
openLayer(location.hash.slice(1));
</script>
</body>
</html>
'''


if __name__ == "__main__":
    try:
        main()
    except ScriptError as e:
        sys.exit(f"ERROR: {e}")
