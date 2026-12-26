"""
Makes the swing, hit, unsheathe and sheathe sounds of the basic weapons, the sounds of monsters, of players being hurt, of dodging and of items being picked up, from formulas and random numbers only. No recording is used, so they have no license to follow:
    Assets/StreamingAssets/Audio/sfx_3d/Combat/<Weapon>/<weapon>_<swing or hit>_<1 to 3>.ogg
    Assets/StreamingAssets/Audio/sfx_3d/Combat/<Weapon>/<weapon>_<unsheathe or sheathe>.ogg
    Assets/StreamingAssets/Audio/sfx_3d/<folder>/<name>.ogg, for each one of EXTRAS

Every sound has a function below, with its parameters in the SWINGS, HITS, SHEATHES and EXTRAS tables or at the top of the function.
Random seeds are fixed, so the same script always makes the same clips. Change a SEED to get other variations.
Clips are mono, since the game positions them in 3D. All swings have one loudness. Hits are louder, each with its own (HIT_LOUDNESS).

EXISTING CLIPS OF THE SAME NAME ARE OVERWRITTEN. Don't run it over clips that were edited by hand.

Needs ffmpeg in the PATH and a Python with numpy. Blender has one:
    "C:/Program Files/Blender Foundation/Blender 5.1/5.1/python/bin/python.exe" DevScripts/Audio/make_combat_sfx.py

Usage: make_combat_sfx.py [--only sword_hit] [--previews]
    --only      Makes a single set: <weapon>_<swing, hit, unsheathe or sheathe>, or a name of EXTRAS
    --previews  Also writes one file per weapon to DevScripts/Audio/previews, to listen to: its swings, its hits, and both together.
                Also dodge_preview.ogg: each dodge 3 times, in order
"""
import argparse
import os
import subprocess
import sys

import numpy as np

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
SFX = os.path.join(ROOT, "Assets", "StreamingAssets", "Audio", "sfx_3d")
OUTPUT = os.path.join(SFX, "Combat")
PREVIEWS = os.path.join(ROOT, "DevScripts", "Audio", "previews")

RATE = 44100
QUALITY = 6             # Vorbis quality, the same as flac_to_ogg.py
VARIATIONS = 3
SEED = {"unarmed": 11, "sword": 22, "pickaxe": 33, "torch": 44}

# Loudness of the loudest 50 ms of a clip, in dB, weighted like the ear hears it. Most clips are too short for LUFS
SWING_LOUDNESS = -25.0
HIT_LOUDNESS = {"unarmed": -19.0, "sword": -19.0, "pickaxe": -19.0, "torch": -24.0}
SHEATHE_LOUDNESS = {"unarmed": -28.0, "sword": -24.0, "pickaxe": -24.0, "torch": -25.0}
PEAK_LIMIT = -1.5       # Highest peak, in dBFS

# seconds: length. low, high: band of the wind at the fastest point, in Hz. whistle: loudness of the tone of the stick (0 to 1)
# peak: when the swing is fastest (0 to 1). sharpness: higher, the wind is only heard around that moment. flame: loudness of the fire
SWINGS = {
    "unarmed": {"seconds": 0.126, "low": 300, "high": 900, "whistle": 0.05, "peak": 0.50, "sharpness": 2.0, "flame": 0.0},
    "sword": {"seconds": 0.196, "low": 1200, "high": 3500, "whistle": 0.45, "peak": 0.55, "sharpness": 3.0, "flame": 0.0},
    "pickaxe": {"seconds": 0.266, "low": 250, "high": 1000, "whistle": 0.22, "peak": 0.60, "sharpness": 2.4, "flame": 0.0},
    "torch": {"seconds": 0.28, "low": 400, "high": 1500, "whistle": 0.12, "peak": 0.50, "sharpness": 2.0, "flame": 0.8},
}


# ---------------------------------------- Building blocks

def seconds_axis(seconds):
    return np.arange(int(seconds * RATE)) / RATE


def noise(rng, count):
    return rng.standard_normal(count)


# Keeps the frequencies between low and high, with slopes of 12 dB per octave
def band(signal, low, high):
    size = len(signal) * 2
    f = np.maximum(np.fft.rfftfreq(size, 1 / RATE), 1e-3)
    gain = 1 / np.sqrt(1 + (low / f) ** 4) / np.sqrt(1 + (f / high) ** 4)
    return np.fft.irfft(np.fft.rfft(signal, size) * gain, size)[:len(signal)]


# Band-pass filter whose center moves (an array, in Hz). A higher q is a narrower band, which whistles
def moving_band(signal, center, q):
    out = np.empty(len(signal))
    g = np.tan(np.pi * np.minimum(center, RATE * 0.45) / RATE)
    a1 = 1 / (1 + g * (g + 1 / q))
    state1 = state2 = 0.0
    for i in range(len(signal)):
        v3 = signal[i] - state2
        v1 = a1[i] * (state1 + g[i] * v3)
        v2 = state2 + g[i] * v1
        state1 = 2 * v1 - state1
        state2 = 2 * v2 - state2
        out[i] = v1 / q
    return out


def normalize(signal):
    return signal / max(np.max(np.abs(signal)), 1e-9)


# Rises for attack seconds, then falls 60 dB in decay seconds
def envelope(t, decay, attack=0.0005):
    return np.minimum(t / attack, 1) * 10 ** (-3 * np.maximum(t - attack, 0) / decay)


# Fire: a rumble of air that flutters. crackle adds sparse little pops, in pops per second
def fire(rng, count, crackle):
    flutter = np.clip(0.55 + 0.45 * normalize(band(noise(rng, count + 2000), 12, 45))[2000:], 0.05, None)
    roar = normalize(band(noise(rng, count), 220, 1100)) * flutter + 0.35 * normalize(band(noise(rng, count), 1500, 5000)) * flutter ** 2
    return normalize(roar) + crackles(rng, count, crackle)


def crackles(rng, count, per_second):
    out = np.zeros(count)
    for _ in range(rng.poisson(per_second * count / RATE)):
        start = rng.integers(0, count)
        t = seconds_axis(rng.uniform(0.003, 0.012))[:count - start]
        pop = band(noise(rng, len(t)), rng.uniform(1200, 2500), rng.uniform(4000, 9000)) if len(t) > 8 else np.zeros(len(t))
        out[start:start + len(t)] += rng.uniform(0.2, 0.9) ** 2 * normalize(pop) * envelope(t, 0.012)
    return out


# ---------------------------------------- Swings

"""
Wind around a stick: its tone rises with the speed of the swing divided by the thickness of the stick, and its loudness rises much faster than the speed.
So a swing is noise through a band that goes up and down with the speed, plus a narrower band that whistles
"""
def swing(p, rng):
    t = seconds_axis(p["seconds"] * rng.uniform(0.93, 1.07))
    count = len(t)
    pitch = rng.uniform(0.9, 1.1)
    peak = p["peak"] + rng.uniform(-0.05, 0.05)
    # The swing's progress, bent so the fastest point falls on peak
    progress = (np.arange(count) / count) ** (np.log(0.5) / np.log(peak))
    speed = np.sin(np.pi * progress)
    height = 0.4 + 0.6 * speed

    center = np.sqrt(p["low"] * p["high"]) * pitch * height
    width = center[count // 2] / ((p["high"] - p["low"]) * pitch)
    air = moving_band(moving_band(noise(rng, count), center, max(width, 0.5)), center, max(width, 0.5))
    whistle = moving_band(moving_band(noise(rng, count), center * 1.15, 12), center * 1.15, 12)
    # Small gusts, so it isn't perfectly smooth
    gusts = 1 + 0.25 * normalize(band(noise(rng, count + 2000), 15, 60))[2000:]
    out = (normalize(air) + p["whistle"] * normalize(whistle)) * speed ** p["sharpness"] * gusts

    if p["flame"] > 0:
        out = normalize(out) + p["flame"] * fire(rng, count, 45) * speed ** 1.2
    return out


# ---------------------------------------- Hits

"""
Clean computed tones sound fake: a real blow is irregular, and different every time. So nothing here is hit by a single clean click:
    - contact is the blow: many tiny contacts at random moments, as two rough surfaces make
    - material is a thing that is struck: dozens of random tones. Wood and stone lose them quickly, flesh at once
    - metal_body is the same for metal, which keeps ringing
    - crunch and brush are grains and rubbing, for flesh and cloth
    - At last, everything goes through the same bit of air (space), which glues the layers together
"""

# A blow made of tiny contacts, most of them at the start. hardness: from 0 (soft and dull) to 1 (hard and bright)
def contact(rng, hardness, spread=0.004, count=60):
    out = np.zeros(int(0.045 * RATE))
    for i in range(count):
        start = 0 if i == 0 else int(min(rng.exponential(spread), 0.04) * RATE)
        width = max(int(rng.uniform(0.6, 1.6) * (0.0016 * (1 - hardness) + 0.00006) * RATE), 2)
        pulse = np.sin(np.linspace(0, np.pi, width + 2)) * (1.0 if i == 0 else 0.7 * rng.pareto(2.5) * rng.choice([-1, 1]))
        part = pulse[:len(out) - start]
        out[start:start + len(part)] += np.clip(part, -1.2, 1.2)
    return normalize(out)


"""
Something struck by a blow: count random tones between low and high (Hz). Each one rings for some cycles (about 5 for flesh, 25 for wood, 40 for stone)
before it's gone, so high ones die first. dark: the frequency from which tones get weaker
"""
def material(rng, blow, seconds, low, high, count, cycles, dark):
    t = seconds_axis(seconds)
    out = np.zeros(len(t))
    for i in range(count):
        # Spread evenly, then moved at random, so there are no big holes
        frequency = low * (high / low) ** ((i + rng.uniform(0, 1)) / count)
        level = rng.uniform(0.3, 1.0) / (1 + (frequency / dark) ** 1.5)
        decay = 2.2 * cycles * rng.uniform(0.6, 1.4) / frequency
        # Struck harder than it can hold, it starts a little sharp and settles
        phase = 2 * np.pi * frequency * (t + 0.0008 * (1 - np.exp(-t / 0.01)))
        out += level * np.sin(phase) * 10 ** (-3 * t / decay)
    return normalize(convolve(blow, out, len(t)))


# Many small grains breaking, dense at first and then sparse
def crunch(rng, seconds, low, high, count):
    out = np.zeros(int(seconds * RATE))
    for _ in range(count):
        start = int(min(rng.exponential(seconds * 0.22), seconds * 0.9) * RATE)
        t = seconds_axis(rng.uniform(0.002, 0.014))
        center = low * (high / low) ** rng.uniform(0, 1)
        grain = band(noise(rng, len(t)), center * 0.7, center * 1.4) * 10 ** (-3 * t / t[-1])
        part = grain[:len(out) - start] * min(rng.pareto(2.0) + 0.2, 3)
        out[start:start + len(part)] += part * np.exp(-start / RATE / (seconds * 0.4))
    return normalize(out)


# Cloth or skin rubbing: noise whose loudness jumps around
def brush(rng, seconds, low, high):
    count = int(seconds * RATE)
    jumps = np.abs(band(noise(rng, count + 2000), 8, 90))[2000:]
    return normalize(band(noise(rng, count), low, high) * jumps * np.sin(np.linspace(0, np.pi, count)) ** 0.7)


# The heavy part of a blow on something soft: air and mass pushed away. Its tone falls, and it's rough
def thud(rng, seconds, start, end):
    t = seconds_axis(seconds)
    wobble = 1 + 0.12 * normalize(band(noise(rng, len(t) + 2000), 15, 90))[2000:]
    frequency = (end + (start - end) * np.exp(-t / 0.018)) * wobble
    tone = np.sin(2 * np.pi * np.cumsum(frequency) / RATE)
    rough = normalize(band(noise(rng, len(t)), start * 0.5, start * 2.2))
    return normalize((tone + 0.8 * rough) * np.minimum(t / 0.002, 1) * 10 ** (-3 * t / seconds))


# Adds layers, each a (signal, loudness, start in seconds), cut to a length
def mix(seconds, layers):
    out = np.zeros(int(seconds * RATE))
    for signal, level, start in layers:
        first = int(start * RATE)
        part = signal[:len(out) - first]
        out[first:first + len(part)] += level * part
    return out


def convolve(a, b, count):
    size = 1 << int(np.ceil(np.log2(len(a) + len(b))))
    return np.fft.irfft(np.fft.rfft(a, size) * np.fft.rfft(b, size), size)[:count]


"""
How a piece of metal rings. tones are its main ones, as (frequency, loudness). A real piece also has dozens of weak ones between them (crowd), up to 13 kHz.
Every tone starts with a loud part that dies at once (the clang) and leaves a quiet part that lasts (the ring). High tones die sooner
    blow: the strike it will be hit with (see strike). Tones where it's strong are lowered, or one of them would whistle over the others
    held: tones below this (Hz) are damped by the hand. bright: tones above this get weaker
    seconds: how long a 1 kHz tone takes to fall 60 dB. tail: loudness of the ring compared to the clang (0 to 1)
"""
def metal_body(rng, blow, tones, crowd, crowd_low, seconds, tail, held=900, bright=6000):
    t = seconds_axis(1.0)
    size = 1 << 14
    power = np.abs(np.fft.rfft(blow, size))
    power /= np.median(power)
    weak = [(crowd_low * (13000 / crowd_low) ** rng.uniform(0, 1), 0.30 * rng.uniform(0.2, 1.0)) for _ in range(crowd)]
    out = np.zeros(len(t))
    for frequency, level in tones + weak:
        frequency *= rng.uniform(0.985, 1.015)
        level *= rng.uniform(0.5, 1.0) / (1 + (frequency / bright) ** 2)      # Depends on where it's struck
        level /= (power[int(frequency / RATE * size)] + 0.15) ** 0.85
        decay = seconds * (1000 / frequency) ** 0.45 * rng.uniform(0.75, 1.25)
        # The hand that holds it damps the lowest tones, or one of them would whistle alone at the end
        decay /= 1 + (held / frequency) ** 2
        clang = np.sin(2 * np.pi * frequency * t) * 10 ** (-3 * t / (decay * 0.22))
        # Two tones slightly out of tune, so the ring wavers
        ringing = np.sin(2 * np.pi * frequency * t) + 0.6 * np.sin(2 * np.pi * frequency * rng.uniform(1.001, 1.005) * t)
        out += level * ((1 - tail) * clang + tail * ringing * 10 ** (-3 * t / decay))
    return out


# Lowers any tone that holds more than share of the ring, until none does. A tone that rings alone sounds like a whistle
def balance_tones(signal, share):
    size = len(signal) * 2
    start = int(0.05 * RATE)
    frequencies = np.fft.rfftfreq(size, 1 / RATE)
    for _ in range(40):
        power = np.abs(np.fft.rfft(signal[start:], size)) ** 2
        strongest = frequencies[np.argmax(power)]
        near = np.abs(frequencies / strongest - 1) < 0.02
        if np.sum(power[near]) <= share * np.sum(power):
            break
        signal = np.fft.irfft(np.fft.rfft(signal, size) * (1 - 0.2 * np.exp(-((frequencies / strongest - 1) / 0.02) ** 2)), size)[:len(signal)]
    return signal


# The blow that sets the metal ringing: a hard contact that bounces a few times within some milliseconds
def strike(rng, hardness, bounces):
    layers = [(contact(rng, hardness, 0.0025), 1.0, 0.0)]
    start = 0.0
    for i in range(bounces):
        start += rng.uniform(0.004, 0.013)
        layers.append((contact(rng, hardness * rng.uniform(0.85, 1.0), 0.002, 25), rng.uniform(0.25, 0.6) / (i + 1), start))
    return mix(0.09, layers)


# The air around the hit: a few early echoes and a short dark tail
def space(rng, signal, level):
    t = seconds_axis(0.16)
    air = band(noise(rng, len(t)), 200, 4500) * 10 ** (-3 * t / 0.22) * np.minimum(t / 0.012, 1)
    air /= np.sqrt(np.sum(air ** 2))
    for _ in range(5):
        air[int(rng.uniform(0.003, 0.03) * RATE)] += rng.uniform(-0.35, 0.35)
    return signal + level * convolve(signal, air, len(signal))


"""
Long thin blade that slices: a "shing". The edge slides along what it cuts, a hiss that rises and sets the blade ringing high.
The blow itself is only a light tick, with no thud under it
"""
def sword_hit(rng):
    seconds = 0.45
    bar = 345 * rng.uniform(0.94, 1.08)
    tones = [(bar * r, l) for r, l in ((8.933, 0.6), (13.34, 0.9), (18.64, 1.0), (24.81, 0.8), (31.87, 0.5))]
    blow = strike(rng, 0.99, 1)
    body = metal_body(rng, blow, tones, crowd=60, crowd_low=2200, seconds=1.3, tail=0.55, held=2200, bright=9000)
    metal = normalize(convolve(blow, body, int(seconds * RATE)))

    length = rng.uniform(0.14, 0.18)
    t = seconds_axis(length)
    rise = 3000 * (8500 / 3000) ** (t / length)
    hiss = moving_band(noise(rng, len(t)), rise * rng.uniform(0.92, 1.08), 2.2) * np.minimum(t / 0.018, 1) * (1 - t / length) ** 0.8
    slide = normalize(convolve(hiss, body, int(seconds * RATE)))
    ringing = balance_tones(normalize(balance_tones(metal, 0.2)) + 1.1 * normalize(balance_tones(slide, 0.2)), 0.2)
    # Last, since the echoes can bring a tone back up
    return balance_tones(space(rng, mix(seconds, [
        (normalize(ringing), 1.0, 0.0),
        (normalize(hiss), 0.40, 0.0),
        (normalize(blow), 0.18, 0.0),
    ]), 0.05), 0.2)


# Short thick head: lower and duller, so it clanks more than it rings. A stony crack and the wooden handle are heard too
def pickaxe_hit(rng):
    seconds = 0.60
    size = rng.uniform(0.92, 1.08)
    tones = [(f * size, l) for f, l in ((392, 0.5), (741, 0.8), (1163, 1.0), (1712, 0.9), (2389, 0.7), (3170, 0.5), (4080, 0.35))]
    blow = strike(rng, 0.93, 2)
    body = metal_body(rng, blow, tones, crowd=45, crowd_low=500, seconds=1.1, tail=0.28)
    metal = normalize(balance_tones(convolve(blow, body, int(seconds * RATE)), 0.2))
    return balance_tones(space(rng, mix(seconds, [
        (np.tanh(2.2 * metal), 1.0, 0.0),
        (material(rng, contact(rng, 0.9), 0.15, 520 * size, 6000, 40, 22, 1800), 0.50, 0.0),
        (material(rng, contact(rng, 0.75), 0.14, 210 * size, 2600, 22, 16, 700), 0.35, 0.002),
        (thud(rng, 0.17, 170, 75), 0.38, 0.0),
    ]), 0.20), 0.2)


# Fist on a body: a heavy thud, flesh that gives in, the slap of skin and the brush of cloth. Saturation makes it punch
def unarmed_hit(rng):
    size = rng.uniform(0.9, 1.12)
    blow = mix(0.30, [
        (thud(rng, 0.20, 190 * size, 72 * size), 1.0, 0.0),
        (material(rng, contact(rng, 0.45, 0.006), 0.20, 110 * size, 1500, 45, 5, 420), 0.9, 0.0),
        (material(rng, contact(rng, 0.85, 0.003), 0.08, 700 * size, 5000, 50, 7, 2200), 1.2, 0.0),
        (crunch(rng, 0.10, 350, 3000, 70), 0.8, 0.002),
    ])
    cloth = mix(0.30, [(brush(rng, 0.17, 900, 7000), 1.0, 0.004)])
    return space(rng, normalize(np.tanh(2.2 * blow)) + 0.12 * cloth, 0.14)


"""
Fire that flares up with the blow and dies: a soft "whoomp" of gas. Each band of the roar swells on its own, slowly, since quick changes sound grainy.
A few faint pops are left at the end
"""
def flare(rng, seconds):
    t = seconds_axis(seconds)
    count = len(t)
    out = np.zeros(count)
    for low, high, level, flutter, fall in ((80, 220, 1.0, 5, 2.0), (220, 520, 0.8, 7, 2.2), (520, 1200, 0.35, 9, 2.6), (1200, 3000, 0.08, 11, 3.0)):
        swell = normalize(band(noise(rng, count + 16000), flutter * 0.4, flutter))[16000:]
        out += level * normalize(band(noise(rng, count), low, high)) * (1 + 0.4 * swell) * 10 ** (-fall * t / seconds)
    out *= np.sin(np.minimum(t / rng.uniform(0.05, 0.07), 1) * np.pi / 2) ** 2

    pops = np.zeros(count)
    for _ in range(rng.integers(2, 5)):
        start = int(rng.uniform(0.10, seconds * 0.7) * RATE)
        pop = material(rng, contact(rng, 0.8, 0.0004, 3), 0.02, rng.uniform(700, 1500), 4500, 10, 6, 2500)
        part = pop[:count - start]
        pops[start:start + len(part)] += rng.uniform(0.3, 1.0) * part
    return normalize(out) + 0.10 * pops


# A thick stick knocking on something soft, and the flame that flares up with the blow
def torch_hit(rng):
    seconds = 0.36
    size = rng.uniform(0.9, 1.1)
    knock = mix(seconds, [
        (material(rng, contact(rng, 0.55, 0.0015, 15), 0.18, 165 * size, 1800, 24, 12, 450), 1.0, 0.0),
        (thud(rng, 0.14, 180 * size, 80 * size), 0.6, 0.0),
    ])
    return space(rng, normalize(np.tanh(1.2 * knock)) + 0.55 * mix(seconds, [(flare(rng, seconds), 1.0, 0.0)]), 0.03)


HITS = {"unarmed": unarmed_hit, "sword": sword_hit, "pickaxe": pickaxe_hit, "torch": torch_hit}


# ---------------------------------------- Unsheathing and sheathing

"""
One version of each. The events of the battle styles start them so that these moments match the animation (see Game Details/Combat_Sounds.md):
    the smack of the fists, the sword and the pickaxe landing on the belt, and the torch's fire catching and going out
"""
UNARMED_SMACK = 0.16
SWORD_LANDS = 0.28
PICKAXE_LANDS = 0.16
TORCH_CATCHES = 0.46
TORCH_LANDS = 0.08


# Something dragged against leather or cloth: rubbing whose tone moves from start to end (Hz)
def rub(rng, seconds, start, end, q=0.9):
    t = seconds_axis(seconds)
    jumps = np.abs(band(noise(rng, len(t) + 2000), 6, 40))[2000:]
    sound = moving_band(noise(rng, len(t)), start * (end / start) ** (t / seconds), q)
    return normalize(sound * (0.4 + normalize(jumps)) * np.sin(np.linspace(0, np.pi, len(t))) ** 0.8)


# A blade sliding along its edge: the hiss from start to end (Hz), and the blade ringing with it
def blade_slide(rng, seconds, total, start, end, ring):
    bar = 345 * rng.uniform(0.97, 1.03)
    tones = [(bar * r, l) for r, l in ((8.933, 0.6), (13.34, 0.9), (18.64, 1.0), (24.81, 0.8), (31.87, 0.5))]
    blow = strike(rng, 0.99, 0)
    body = metal_body(rng, blow, tones, crowd=60, crowd_low=2200, seconds=ring, tail=0.5, held=2200, bright=8000)
    t = seconds_axis(seconds)
    hiss = moving_band(noise(rng, len(t)), start * (end / start) ** (t / seconds), 2.0)
    hiss = normalize(hiss * np.sin(np.linspace(0, np.pi, len(t)) ** 0.9) ** 0.8)
    return hiss, normalize(balance_tones(convolve(hiss, body, int(total * RATE)), 0.15))


# A sleeve moving through the air: the same wind as a swing, but low, slow and dark. Its tone goes from start to end (Hz), loudest at peak (0 to 1)
def sleeve(rng, seconds, start, end, peak):
    t = seconds_axis(seconds)
    progress = (t / seconds) ** (np.log(0.5) / np.log(peak))
    wind = moving_band(moving_band(noise(rng, len(t)), start * (end / start) ** (t / seconds), 0.8), start * (end / start) ** (t / seconds), 0.8)
    return normalize(wind * np.sin(np.pi * progress) ** 1.6)


# The arms come up and a fist lands on the palm: a muffled, smaller version of the punch
def unarmed_unsheathe(rng):
    smack = np.tanh(1.6 * mix(0.18, [
        (thud(rng, 0.14, 210, 95), 1.0, 0.0),
        (material(rng, contact(rng, 0.45, 0.005), 0.14, 150, 1500, 45, 5, 480), 0.9, 0.0),
        (material(rng, contact(rng, 0.7, 0.003), 0.05, 600, 3000, 40, 6, 1300), 0.6, 0.0),
    ]))
    return space(rng, mix(0.34, [
        (sleeve(rng, 0.20, 260, 800, 0.65), 0.40, 0.0),
        (normalize(smack), 1.0, UNARMED_SMACK),
    ]), 0.05)


# The arms fall: a low breath of air, and the hands patting the sides
def unarmed_sheathe(rng):
    pat = mix(0.14, [
        (thud(rng, 0.11, 150, 80), 1.0, 0.0),
        (material(rng, contact(rng, 0.3, 0.006), 0.10, 130, 900, 35, 4, 380), 0.8, 0.0),
    ])
    return mix(0.36, [
        (sleeve(rng, 0.26, 750, 260, 0.45), 0.75, 0.0),
        (normalize(pat), 0.70, 0.17),
        (normalize(pat), 0.35, 0.195),
    ])


# The "shing" of a blade leaving: a rising slide that lets go into a short ring
def sword_unsheathe(rng):
    hiss, ringing = blade_slide(rng, 0.27, 0.55, 2400, 7500, 1.1)
    return balance_tones(space(rng, mix(0.55, [
        (rub(rng, 0.12, 700, 1400), 0.20, 0.0),
        (hiss, 0.50, 0.0),
        (ringing, 0.90, 0.0),
    ]), 0.04), 0.15)


# The draw played the other way: the blade rushes in, faster and louder until the guard stops it with a solid clack, which cuts the ring short
def sword_sheathe(rng):
    hiss, ringing = blade_slide(rng, SWORD_LANDS, 0.46, 2600, 5200, 0.9)
    t = seconds_axis(0.46)
    rush = np.minimum(t / SWORD_LANDS, 1) ** 1.6 * np.where(t < SWORD_LANDS, 1, 10 ** (-3 * np.maximum(t - SWORD_LANDS, 0) / 0.09))
    blow = strike(rng, 0.9, 1)
    guard = [(f, l) for f, l in ((610, 0.7), (985, 1.0), (1530, 1.0), (2260, 0.8), (3180, 0.5))]
    body = metal_body(rng, blow, guard, crowd=45, crowd_low=700, seconds=0.45, tail=0.15, held=500, bright=4000)
    clack = normalize(balance_tones(convolve(blow, body, int(0.16 * RATE)), 0.2))
    return balance_tones(space(rng, mix(0.46, [
        (hiss * rush[:len(hiss)], 0.22, 0.0),
        (normalize(ringing * rush), 0.55, 0.0),
        (clack, 0.80, SWORD_LANDS),
        (material(rng, contact(rng, 0.7), 0.13, 200, 2200, 26, 14, 700), 0.80, SWORD_LANDS),
        (thud(rng, 0.10, 170, 90), 0.40, SWORD_LANDS),
    ]), 0.04), 0.2)


# The head of the pickaxe, touched lightly: a dull clink. seconds: how long it rings
def clink(rng, seconds, hardness):
    tones = [(392, 0.6), (741, 0.9), (1163, 1.0), (1712, 0.8), (2389, 0.5), (3170, 0.3)]
    blow = strike(rng, hardness, 1)
    return normalize(balance_tones(convolve(blow, metal_body(rng, blow, tones, crowd=40, crowd_low=500, seconds=seconds, tail=0.25, bright=3500), int(0.3 * RATE)), 0.2))


def pickaxe_unsheathe(rng):
    return balance_tones(space(rng, mix(0.45, [
        (rub(rng, 0.22, 500, 1300), 0.60, 0.0),
        (material(rng, contact(rng, 0.6), 0.10, 230, 2000, 22, 14, 700), 0.35, 0.03),
        (clink(rng, 0.7, 0.85), 0.75, 0.17),
    ]), 0.05), 0.2)


def pickaxe_sheathe(rng):
    return balance_tones(space(rng, mix(0.42, [
        (rub(rng, 0.17, 1200, 500), 0.50, 0.0),
        (material(rng, contact(rng, 0.65), 0.15, 190, 2200, 26, 16, 650), 1.0, PICKAXE_LANDS),
        (thud(rng, 0.13, 160, 80), 0.45, PICKAXE_LANDS),
        (clink(rng, 0.6, 0.85), 0.55, PICKAXE_LANDS + 0.004),
    ]), 0.05), 0.2)


# The knock of the torch's stick on something soft
def stick(rng):
    return material(rng, contact(rng, 0.5, 0.0015, 15), 0.14, 180, 1700, 24, 12, 500)


def torch_unsheathe(rng):
    return mix(0.84, [
        (rub(rng, 0.22, 500, 1200), 0.30, 0.0),
        (stick(rng), 0.30, 0.02),
        (rub(rng, 0.34, 350, 1500, 0.6), 0.14, 0.16),       # The fire draws breath before it catches
        (flare(rng, 0.38), 1.0, TORCH_CATCHES - 0.02),
    ])


# The fire is smothered: air that hisses and falls, under the knock of the stick landing
def torch_sheathe(rng):
    t = seconds_axis(0.32)
    smother = moving_band(noise(rng, len(t)), 2600 * (500 / 2600) ** (t / t[-1]), 0.7) * np.minimum(t / 0.03, 1) * 10 ** (-2.2 * t / t[-1])
    return space(rng, mix(0.36, [
        (normalize(smother), 0.55, 0.0),
        (stick(rng), 1.0, TORCH_LANDS),
        (thud(rng, 0.10, 170, 90), 0.4, TORCH_LANDS),
    ]), 0.03)


SHEATHES = {
    "unsheathe": {"unarmed": unarmed_unsheathe, "sword": sword_unsheathe, "pickaxe": pickaxe_unsheathe, "torch": torch_unsheathe},
    "sheathe": {"unarmed": unarmed_sheathe, "sword": sword_sheathe, "pickaxe": pickaxe_sheathe, "torch": torch_sheathe},
}


# ---------------------------------------- Monsters

# A bubble that pops: a short tone that rises as it closes. Big bubbles are low and last longer. frequency: where it starts (Hz). rise: how much it goes up
def bubble(rng, frequency, rise=0.8):
    seconds = min(28 / frequency, 0.20) * rng.uniform(0.8, 1.2)
    t = seconds_axis(seconds)
    pitch = frequency * (1 + rise * (t / seconds) ** 1.5)
    tone = np.sin(2 * np.pi * np.cumsum(pitch) / RATE)
    tone += 0.25 * np.sin(4 * np.pi * np.cumsum(pitch) / RATE)
    return tone * np.minimum(t / (1.5 / frequency), 1) * 10 ** (-2.2 * t / seconds)


"""
Something wet and sticky being squeezed: low noise through a mouth that opens and closes (from low to high, in Hz), in uneven pulls
    pulls: how many of them there are per second
"""
def squelch(rng, seconds, low, high, pulls):
    count = int(seconds * RATE)
    shape = normalize(band(noise(rng, count + 8000), pulls * 0.5, pulls))[8000:]
    center = low * (high / low) ** (0.5 + 0.5 * shape)
    wet = moving_band(band(noise(rng, count), 80, 1600), center, 3.5)
    stick = np.clip(0.55 + 0.9 * normalize(band(noise(rng, count + 8000), pulls, pulls * 3))[8000:], 0.04, None)
    return normalize(np.tanh(2 * normalize(wet * stick)) * np.sin(np.linspace(0, np.pi, count)) ** 0.6)


# Many bubbles whose size goes from start to end (Hz), between two moments
def gurgle(rng, seconds, first, last, count, start, end):
    layers = []
    for i in range(count):
        progress = (i + rng.uniform(0, 0.8)) / count
        frequency = start * (end / start) ** progress * rng.uniform(0.75, 1.3)
        layers.append((bubble(rng, frequency, rng.uniform(0.4, 1.1)), rng.uniform(0.45, 1.0), first + (last - first) * progress))
    return normalize(mix(seconds, layers))


# A thin arm that throws: a rising swoosh, fastest when the rock leaves the hand
THROW = {"seconds": 0.25, "low": 450, "high": 1500, "whistle": 0.15, "peak": 0.62, "sharpness": 2.4, "flame": 0.0}


def goblin_throw(rng):
    return swing(THROW, rng)


# Jelly slapping on a body, and the bubbles inside it sinking
def slime_attack(rng):
    seconds = 0.46
    slap = np.tanh(1.8 * mix(seconds, [
        (thud(rng, 0.13, 180, 80), 1.0, 0.0),
        (material(rng, contact(rng, 0.5, 0.006), 0.12, 160, 1700, 45, 4, 550), 1.0, 0.0),
    ]))
    return space(rng, mix(seconds, [
        (normalize(slap), 1.0, 0.0),
        (squelch(rng, 0.36, 220, 1000, 11), 0.60, 0.02),
        (gurgle(rng, seconds, 0.05, 0.36, 9, 620, 230), 0.75, 0.0),
    ]), 0.04)


# One big lazy bubble with a sticky tail
def slime_idle_1(rng):
    seconds = 0.36
    return space(rng, mix(seconds, [
        (bubble(rng, 165, 1.3), 1.0, 0.03),
        (bubble(rng, 390, 0.9), 0.35, 0.19),
        (squelch(rng, 0.26, 200, 750, 9), 0.35, 0.0),
    ]), 0.04)


# Jelly that settles: a slow squish with a few small bubbles
def slime_idle_2(rng):
    seconds = 0.52
    return space(rng, mix(seconds, [
        (squelch(rng, 0.46, 180, 850, 7), 0.80, 0.0),
        (gurgle(rng, seconds, 0.12, 0.42, 4, 330, 520), 0.65, 0.0),
    ]), 0.04)


"""
Goo recorded up close, like foley hands in slime: hundreds of tiny films that stretch and snap, too short to have a pitch of their own
    amount: how many snap at each moment (an array from 0 to 1, as long as the sound). per_second: how many at 1
    low, high: their size, in Hz. Most are near low
"""
def goo(rng, amount, per_second, low, high):
    count = len(amount)
    # They come in uneven bunches, not at a steady rate
    bunches = np.exp(1.1 * normalize_power(band(noise(rng, count + 8000), 6, 45)[8000:]))
    chance = amount * bunches * per_second / RATE
    out = np.zeros(count + RATE // 10)
    for start in np.nonzero(rng.random(count) < chance)[0]:
        frequency = low * (high / low) ** (rng.random() ** 1.6)
        t = seconds_axis(rng.uniform(5.0, 9.0) / frequency)
        snap = np.sin(2 * np.pi * frequency * t * (1 + rng.uniform(0, 0.25) * t / t[-1]) + rng.uniform(0, 6.28)) * np.exp(-5 * t / t[-1])
        snap *= np.sin(np.minimum(t / (1.5 / frequency), 1) * np.pi / 2) ** 2
        # A few big ones, many small ones
        out[start:start + len(t)] += snap * amount[start] * rng.random() ** 2.5
    return normalize(out[:count])


def normalize_power(signal):
    return signal / (np.sqrt(np.mean(signal ** 2)) + 1e-12)


# Evens out the quick flutter of a noise (what makes it sound grainy), and keeps its slow swells
def smooth_flutter(signal):
    window = np.hanning(int(0.012 * RATE))
    level = np.sqrt(np.convolve(signal ** 2, window / window.sum(), "same"))
    return signal / (level + 0.05 * np.max(level))


"""
Thick goo squeezed through itself: dull noise that swells slowly, through hollows that open and close at random
    low, high: how far the hollows go, in Hz. pulls: how many times per second they change. q: how hollow it sounds
"""
def squish(rng, amount, low, high, pulls=9, q=3.6):
    count = len(amount)
    swell = np.clip(0.75 + 0.30 * normalize_power(band(noise(rng, count + 8000), 3, 11)[8000:]), 0.15, None)
    source = band(noise(rng, count), 150, 1600)
    out = np.zeros(count)
    for level in (1.0, 0.8, 0.6):
        shape = np.clip(normalize_power(band(noise(rng, count + 8000), pulls * 0.4, pulls)[8000:]) / 3.2, -0.5, 0.5)
        center = low * (high / low) ** (0.5 + shape)
        out += level * smooth_flutter(moving_band(source, center, q))
    return normalize(smooth_flutter(out) * swell * amount)


# How strong a movement of the goo is over time: rises until peak (0 to 1), then falls
def push(seconds, peak, rise=1.0, fall=1.6):
    x = np.linspace(0, 1, int(seconds * RATE))
    return np.where(x < peak, (x / peak) ** rise, ((1 - x) / (1 - peak)) ** fall)


# Something that touches goo: only its wet surface, with no weight behind it
def dab(rng, seconds):
    t = seconds_axis(seconds)
    skin = normalize(band(noise(rng, len(t)), 350, 1400) * np.minimum(t / 0.006, 1) * np.exp(-t / 0.012))
    return normalize(0.5 * skin + goo(rng, np.exp(-t / 0.035), 400, 400, 1300))


# The weapon sinks into the goo: one thick squelch
def slime_hurt_1(rng):
    seconds = 0.40
    return space(rng, mix(seconds, [
        (dab(rng, 0.08), 0.35, 0.0),
        (squish(rng, push(0.36, 0.22, 0.7, 1.2), 260, 1100, 9), 1.0, 0.0),
        (goo(rng, push(0.36, 0.30, 0.7, 1.2), 170, 300, 900), 0.26, 0.01),
    ]), 0.04)


# Two quick squelches, the second wetter, as the goo is torn
def slime_hurt_2(rng):
    seconds = 0.40
    return space(rng, mix(seconds, [
        (dab(rng, 0.07), 0.40, 0.0),
        (squish(rng, push(0.19, 0.30, 0.8, 1.0), 300, 1150, 13), 0.80, 0.0),
        (squish(rng, push(0.23, 0.35, 0.8, 1.2), 360, 1500, 12), 0.90, 0.145),
        (goo(rng, push(0.37, 0.50, 0.6, 1.1), 210, 330, 1100), 0.28, 0.01),
    ]), 0.04)


# Squeezed slowly, then the goo stretches and lets go in a sticky pull
def slime_hurt_3(rng):
    seconds = 0.44
    return space(rng, mix(seconds, [
        (squish(rng, push(0.26, 0.45, 0.8, 1.2), 230, 900, 8), 0.75, 0.0),
        (squish(rng, push(0.27, 0.72, 1.3, 0.7), 340, 1500, 10, 4.2), 1.0, 0.14),
        (goo(rng, push(0.40, 0.75, 1.0, 0.7), 220, 310, 1000), 0.30, 0.02),
    ]), 0.04)


# The whole body gives in: a long, thick squelch that spreads, and strings of goo that keep snapping as it settles
def slime_death(rng):
    seconds = 1.20
    settle = push(1.10, 0.12, 0.7, 1.7)
    return space(rng, mix(seconds, [
        (dab(rng, 0.10), 0.35, 0.0),
        (squish(rng, push(0.45, 0.20, 0.7, 1.2), 260, 1300, 9), 1.0, 0.0),
        (squish(rng, push(0.42, 0.35, 0.9, 1.2), 220, 1000, 8), 0.75, 0.27),
        (squish(rng, push(0.45, 0.35, 0.9, 1.3), 190, 800, 6), 0.45, 0.58),
        (goo(rng, settle, 160, 270, 900), 0.28, 0.02),
    ]), 0.05)


"""
A player character is hurt: the blow as its own body takes it, made like unarmed_hit (rough contacts that shake a material), but duller and closer.
No voice nor breath, so it fits every character. Tones never slide: that's what makes old games' hits
    hardness: how sharp the contact is. weight, skin: loudness of the deep part and of the slap on the surface
"""
def body_blow(rng, hardness, weight, skin):
    blow = mix(0.26, [
        (thud(rng, 0.13, 98, 88), 0.35 * weight, 0.0),
        (material(rng, contact(rng, hardness, 0.006), 0.22, 130, 1500, 60, 9, 650), 1.0 * weight, 0.0),
        (material(rng, contact(rng, hardness + 0.3, 0.004), 0.09, 500, 3400, 50, 9, 1500), skin, 0.0),
        (crunch(rng, 0.13, 280, 2200, 110), 0.9, 0.002),
    ])
    return normalize(np.tanh(2.0 * blow))


"""
Flesh and bone: a blow that goes deep, with a short, dull crack inside it
    cracks: (start in seconds, loudness) of each one. low, high: their range in Hz
"""
def bone_blow(rng, hardness, weight, skin, cracks, low, high, seconds):
    layers = [(body_blow(rng, hardness, weight, skin), 1.0, 0.0)]
    for start, level in cracks:
        crack = material(rng, contact(rng, 0.95, 0.0015, 25), 0.045, low, high, 30, 7, 1500)
        layers.append((crack, level * rng.uniform(0.85, 1.15), start + rng.uniform(-0.003, 0.003)))
    layers.append((squish(rng, push(0.16, 0.20), 220, 800), 0.30, 0.020))
    return space(rng, mix(seconds, layers), 0.12)


# Lower and heavier, as on the ribs: the crack comes later and in two parts
def player_hurt_1(rng):
    return bone_blow(rng, 0.40, 1.1, 0.55, ((0.018, 0.55), (0.046, 0.38)), 430, 2400, 0.34)


# Sharper and quicker, as on an arm: more slap, and a tighter crack
def player_hurt_2(rng):
    return bone_blow(rng, 0.52, 0.9, 0.85, ((0.008, 0.50), (0.017, 0.45), (0.029, 0.28), (0.052, 0.15)), 650, 3300, 0.30)


# The one the other two are based on
def player_hurt_3(rng):
    return bone_blow(rng, 0.45, 1.0, 0.7, ((0.012, 0.55), (0.024, 0.40), (0.041, 0.22)), 550, 3000, 0.32)


"""
Dodges: only the air a body moves, soft and dark. No steps, thuds nor cloth, and no grain
    A single band of noise that sweeps in pitch sounds like an old game. So a gust is many fixed bands that swell smoothly, each at its own moment:
    the low ones are the body, long and early, and the high ones are the edge of the wind, short and faint
"""
# peak: when it's strongest (0 to 1). low, high: its range in Hz. dark: how many dB the highest band is below the lowest
def gust(rng, seconds, peak, low, high, dark=9, bands=10):
    count = int(seconds * RATE)
    x = np.arange(count) / count
    out = np.zeros(count)
    for i in range(bands):
        place = i / (bands - 1)
        center = low * (high / low) ** place * rng.uniform(0.93, 1.07)
        width = 0.26 * (1 - 0.4 * place) * rng.uniform(0.9, 1.1)
        moment = peak + rng.uniform(-0.05, 0.05)
        # Rises quicker than it fades, as air that keeps moving after the body
        swell = np.exp(-((x - moment) / np.where(x < moment, width * 0.8, width * 1.25)) ** 2)
        # Slow changes only: quick ones are heard as grain
        drift = 1 + 0.25 * normalize(band(noise(rng, count + 16000), 4, 11))[16000:]
        air = band(band(noise(rng, count), center * 0.7, center * 1.35), center * 0.7, center * 1.35)
        out += air / np.sqrt(np.mean(air ** 2)) * swell * drift * 10 ** (-dark * place / 20)
    return normalize(out * np.sin(np.pi * x) ** 0.8)


# Slip aside: one soft, quick gust
def dodge_1(rng):
    return space(rng, mix(0.32, [(gust(rng, 0.27, 0.40, 300, 2000), 1.0, 0.0)]), 0.06)


# Lean away and back: a gust, and a fainter, lower one that follows it
def dodge_2(rng):
    return space(rng, mix(0.42, [
        (gust(rng, 0.24, 0.42, 340, 2200), 1.0, 0.0),
        (gust(rng, 0.26, 0.40, 260, 1500), 0.55, 0.14),
    ]), 0.06)


# A wide move: a longer, deeper gust with a thin wind on top
def dodge_3(rng):
    return space(rng, mix(0.46, [
        (gust(rng, 0.42, 0.42, 220, 1500), 1.0, 0.0),
        (gust(rng, 0.24, 0.48, 900, 2400, 8, 5), 0.30, 0.07),
    ]), 0.06)


"""
Items being picked up. They're heard often, so they're short, light and quiet, with nothing low in them: a low start is a thud
"""
"""
A cute pop of the lips: round, with a tiny jump up in pitch that ends before it can be heard as a slide
    frequency: where it starts, in Hz. jump: how much it goes up (0.3: 30%). seconds: how long it rings. snap: loudness of the lips opening
    attack: seconds the lips take to open. Longer is softer
    body: loudness of the 2nd, 3rd and 4th harmonics, which is how full it sounds. mouth: (Hz, loudness) of the hollow behind the lips, which stays still
    air: loudness of the breath that comes out with it
"""
def lip_pop(rng, frequency, jump, seconds, snap, attack, body, mouth, air):
    t = seconds_axis(seconds)
    phase = 2 * np.pi * np.cumsum(frequency * (1 + jump * (1 - np.exp(-t / 0.010)))) / RATE
    tone = np.sin(phase)
    for i, level in enumerate(body):
        # High harmonics are gone sooner, as in anything soft
        tone += level * np.sin((i + 2) * phase) * np.exp(-(i + 1) * 3 * t / seconds)
    tone = normalize(tone * np.exp(-6.5 * t / seconds))
    hollow = np.sin(2 * np.pi * mouth[0] * t) * np.exp(-t / 0.009)
    lips = normalize(band(noise(rng, len(t) + 4000), frequency, frequency * 3.5)[4000:] * np.exp(-t / 0.0022))
    breath = normalize(band(noise(rng, len(t) + 4000), 500, 1800)[4000:] * np.exp(-((t - 0.022) / 0.016) ** 2))
    return normalize((tone + mouth[1] * hollow + snap * lips) * np.sin(np.minimum(t / attack, 1) * np.pi / 2) + air * breath)


# Pressed lips, very short and snappy: "pup"
def pickup_lips_6(rng):
    return space(rng, mix(0.09, [(lip_pop(rng, 600, 0.75, 0.052, 0.45, 0.0008, (0.25, 0.10), (1400, 0.20), 0.0), 1.0, 0.0)]), 0.03)


# File name: (folder of sfx_3d, function, loudness in dB, seed)
EXTRAS = {
    "goblin_throw": ("Combat/Goblin", goblin_throw, -25.0, 55),
    "slime_attack": ("Combat/Slime", slime_attack, -21.0, 66),
    "slime_idle_1": ("Combat/Slime", slime_idle_1, -27.0, 67),
    "slime_idle_2": ("Combat/Slime", slime_idle_2, -27.0, 68),
    "slime_hurt_1": ("Combat/Slime", slime_hurt_1, -23.0, 69),
    "slime_hurt_2": ("Combat/Slime", slime_hurt_2, -23.0, 70),
    "slime_hurt_3": ("Combat/Slime", slime_hurt_3, -23.0, 71),
    "slime_death": ("Combat/Slime", slime_death, -21.0, 72),
    "player_hurt_1": ("Combat/Player", player_hurt_1, -22.0, 77),
    "player_hurt_2": ("Combat/Player", player_hurt_2, -22.0, 78),
    "player_hurt_3": ("Combat/Player", player_hurt_3, -22.0, 79),
    "dodge_1": ("Combat/Dodge", dodge_1, -25.0, 81),
    "dodge_2": ("Combat/Dodge", dodge_2, -25.0, 82),
    "dodge_3": ("Combat/Dodge", dodge_3, -25.0, 83),
    "pickup_lips_6": ("Items", pickup_lips_6, -27.0, 116),
}


# ---------------------------------------- Finishing and writing

# Curve of the ear used by LUFS (ITU-R BS.1770)
def ear_weight(signal):
    size = len(signal) * 2
    z = np.exp(-2j * np.pi * np.fft.rfftfreq(size, 1 / RATE) / 48000)
    shelf = (1.53512485958697 - 2.69169618940638 * z + 1.19839281085285 * z ** 2) / (1 - 1.69065929318241 * z + 0.73248077421585 * z ** 2)
    high = (1 - 2 * z + z ** 2) / (1 - 1.99004745483398 * z + 0.99007225036621 * z ** 2)
    return np.fft.irfft(np.fft.rfft(signal, size) * shelf * high, size)[:len(signal)]


def loudness(signal):
    window = int(0.05 * RATE)
    power = np.convolve(ear_weight(signal) ** 2, np.ones(window) / window)
    return 10 * np.log10(np.max(power) + 1e-12)


# Removes the rumble under lowest (Hz), fades the ends to silence and sets the loudness. Rounds off peaks above PEAK_LIMIT
def finish(signal, target, lowest):
    limit = 10 ** (PEAK_LIMIT / 20)
    signal = band(band(signal, lowest, 18000), lowest, 18000)
    fade_in, fade_out = int(0.0007 * RATE), int(len(signal) * 0.2)
    signal[:fade_in] *= np.linspace(0, 1, fade_in)
    signal[-fade_out:] *= np.cos(np.linspace(0, np.pi / 2, fade_out)) ** 2
    signal *= 10 ** ((target - loudness(signal)) / 20)

    knee = limit * 0.7
    over = np.abs(signal) > knee
    signal[over] = np.sign(signal[over]) * (knee + (limit - knee) * np.tanh((np.abs(signal[over]) - knee) / (limit - knee)))
    return signal


def write(path, signal):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    command = ["ffmpeg", "-v", "error", "-y", "-f", "f32le", "-ar", str(RATE), "-ac", "1", "-i", "-", "-c:a", "libvorbis", "-q:a", str(QUALITY),
               "-fflags", "+bitexact", "-flags:a", "+bitexact", path]
    result = subprocess.run(command, input=signal.astype(np.float32).tobytes(), capture_output=True)
    if result.returncode != 0:
        raise RuntimeError(f"ffmpeg failed: {result.stderr.decode(errors='replace').strip()}")


def make(weapon, kind, number):
    if kind in SHEATHES:
        rng = np.random.default_rng([SEED[weapon], 2 + list(SHEATHES).index(kind), number])
        return finish(SHEATHES[kind][weapon](rng), SHEATHE_LOUDNESS[weapon], 65)
    rng = np.random.default_rng([SEED[weapon], kind == "hit", number])
    if kind == "swing":
        return finish(swing(SWINGS[weapon], rng), SWING_LOUDNESS, 30)
    return finish(HITS[weapon](rng), HIT_LOUDNESS[weapon], 65)


def make_extra(name):
    _, function, target, seed = EXTRAS[name]
    return finish(function(np.random.default_rng(seed)), target, 65)


# Every swing, every hit, then each swing with its hit landing just after the fastest point
def preview(weapon, swings, hits):
    pause = np.zeros(int(0.45 * RATE))
    parts = [pause]
    for clip in swings + hits:
        parts += [clip, pause]
    for swing_clip, hit_clip in zip(swings, hits):
        start = int(len(swing_clip) * (SWINGS[weapon]["peak"] + 0.1))
        both = np.zeros(start + max(len(hit_clip), len(swing_clip)))
        both[:len(swing_clip)] += swing_clip
        both[start:start + len(hit_clip)] += hit_clip
        parts += [both, pause]
    return np.clip(np.concatenate(parts), -1, 1)


def main():
    sets = [f"{weapon}_{kind}" for weapon in SWINGS for kind in ("swing", "hit", *SHEATHES)] + list(EXTRAS)
    parser = argparse.ArgumentParser(description="Makes the swing, hit, unsheathe and sheathe sounds of the basic weapons, and those of EXTRAS")
    parser.add_argument("--only", choices=sets)
    parser.add_argument("--previews", action="store_true")
    args = parser.parse_args()

    for weapon in SWINGS:
        # Swings and hits are always made for the previews, so skip weapons that aren't wanted
        if args.only and not args.only.startswith(weapon + "_"):
            continue
        clips = {}
        for kind in ("swing", "hit"):
            clips[kind] = [make(weapon, kind, i + 1) for i in range(VARIATIONS)]
            if args.only not in (None, f"{weapon}_{kind}"):
                continue
            for i, clip in enumerate(clips[kind]):
                name = f"{weapon}_{kind}_{i + 1}"
                write(os.path.join(OUTPUT, weapon.capitalize(), f"{name}.ogg"), clip)
                print(f"{name:<18} {len(clip) / RATE:.2f} s  loudness {loudness(clip):6.1f} dB  peak {20 * np.log10(np.max(np.abs(clip))):6.1f} dBFS")
        for kind in SHEATHES:
            if args.only in (None, f"{weapon}_{kind}"):
                clip = make(weapon, kind, 1)
                name = f"{weapon}_{kind}"
                write(os.path.join(OUTPUT, weapon.capitalize(), f"{name}.ogg"), clip)
                print(f"{name:<18} {len(clip) / RATE:.2f} s  loudness {loudness(clip):6.1f} dB  peak {20 * np.log10(np.max(np.abs(clip))):6.1f} dBFS")
        if args.previews and (args.only is None or args.only.startswith(weapon)):
            write(os.path.join(PREVIEWS, f"{weapon}_preview.ogg"), preview(weapon, clips["swing"], clips["hit"]))

    for name, (folder, *_) in EXTRAS.items():
        if args.only in (None, name):
            clip = make_extra(name)
            write(os.path.join(SFX, folder, f"{name}.ogg"), clip)
            print(f"{name:<18} {len(clip) / RATE:.2f} s  loudness {loudness(clip):6.1f} dB  peak {20 * np.log10(np.max(np.abs(clip))):6.1f} dBFS")

    for group in ("dodge",):
        if not args.previews or not (args.only or group).startswith(group):
            continue
        parts = [np.zeros(int(0.3 * RATE))]
        for name in (name for name in EXTRAS if name.startswith(group)):
            parts += [make_extra(name), np.zeros(int(0.45 * RATE))] * 3 + [np.zeros(int(0.8 * RATE))]
        write(os.path.join(PREVIEWS, f"{group}_preview.ogg"), np.concatenate(parts))
    return 0


if __name__ == "__main__":
    sys.exit(main())
