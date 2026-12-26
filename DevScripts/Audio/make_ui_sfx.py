"""
Makes the click sounds of menus from formulas and random numbers only. No recording is used.
Writes ui_confirm.ogg and ui_back.ogg to Assets/StreamingAssets/Audio/sfx_clip (see Game Details/UI_Sounds.md), overwriting them.

They are electronic on purpose, like the menus of current games: they don't imitate any object. What keeps them from sounding like an old or cartoon game:
    - no bare tone: every note is a rich synth sound (pluck, fm) whose brightness closes much faster than its loudness
    - no pitch that slides, and no little melodies
    - each ear gets a slightly different version, plus a short echo, so they're wide instead of a dot in the middle (stereo, echo)
Clips are stereo, since menus have no position in the world. Random seeds are fixed.

Needs ffmpeg in the PATH and a Python with numpy. Blender has one:
    "C:/Program Files/Blender Foundation/Blender 5.1/5.1/python/bin/python.exe" DevScripts/Audio/make_ui_sfx.py
"""
import os
import subprocess
import sys

import numpy as np

from make_combat_sfx import QUALITY, RATE, band, convolve, ear_weight, mix, noise, normalize, seconds_axis

OUTPUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "Assets", "StreamingAssets", "Audio", "sfx_clip")
LOUDNESS = -26.0        # Loudest 50 ms of both ears, in dB, weighted like the ear hears it


"""
A synth pluck: a few saw waves slightly out of tune, behind a filter that closes quickly
    opened, closed: highest frequency that passes at the start and at the end, in Hz. close: seconds the filter takes to close
    decay: seconds until it's 60 dB quieter. detune: how far apart the saws are (0.004: 0.4%)
"""
def pluck(rng, frequency, seconds, opened, closed, close, decay, detune=0.004, voices=3, attack=0.0015):
    t = seconds_axis(seconds)
    cutoff = closed + (opened - closed) * np.exp(-t / close)
    out = np.zeros(len(t))
    for _ in range(voices):
        tone = frequency * (1 + rng.uniform(-detune, detune))
        start = rng.uniform(0, 1)
        for harmonic in range(1, int(min(opened * 2.5, 16000) / frequency) + 1):
            # Each harmonic gets quieter as the filter passes below it
            out += np.sin(2 * np.pi * harmonic * (tone * t + start)) / harmonic / np.sqrt(1 + (harmonic * tone / cutoff) ** 6)
    return normalize(out * np.minimum(t / attack, 1) * 10 ** (-3 * t / decay))


"""
Frequency modulation: one wave bends another, which makes glassy and digital sounds
    ratio: frequency of the wave that bends, compared to the note. Whole numbers are musical, others metallic
    index: how much it bends at the start, which is how bright it is. dull: seconds until that is gone
"""
def fm(rng, frequency, seconds, ratio, index, dull, decay, attack=0.001):
    t = seconds_axis(seconds)
    frequency *= 1 + rng.uniform(-0.002, 0.002)
    bend = index * np.exp(-t / dull) * np.sin(2 * np.pi * frequency * ratio * t + rng.uniform(0, 0.6))
    return normalize(np.sin(2 * np.pi * frequency * t + bend) * np.minimum(t / attack, 1) * 10 ** (-3 * t / decay))


# Builds a sound for the center and a quieter one for each ear. The random numbers differ, so the detune and the phases do too
# Without a shared center, the ears cancel each other on a single speaker
def stereo(rng, build, width=0.45):
    center = normalize(build(rng))
    return np.array([normalize(center + width * normalize(build(rng))) for _ in range(2)])


# A smooth, bright electronic echo, different in each ear. low: it has nothing under it, in Hz, so it never gets muddy
def echo(rng, ears, seconds, level, low=500, high=7000):
    t = seconds_axis(seconds)
    total = ears.shape[1] + len(t)
    out = np.concatenate([ears, np.zeros((2, len(t)))], axis=1)
    for i in range(2):
        tail = band(noise(rng, len(t) + 4000), low, high)[4000:] * 10 ** (-3 * t / seconds) * np.minimum(t / 0.015, 1)
        out[i] += level * convolve(ears[i], tail / np.sqrt(np.sum(tail ** 2)), total)
    return out


# Puts a sound in one place between the ears (-1 left, 1 right)
def pan(signal, place):
    return np.array([signal * np.sqrt((1 - place) / 2), signal * np.sqrt((1 + place) / 2)])


# Back, cancel, no. A hologram: tiny digital grains that jump between the ears, then hold
def ui_back(rng):
    out = np.zeros((2, int(0.13 * RATE)))
    for i, (frequency, place, level) in enumerate(((1760, -0.7, 0.45), (1320, 0.7, 0.60), (880, 0.0, 1.0))):
        grain = fm(rng, frequency, 0.016 if i < 2 else 0.080, 1.5, 3.0, 0.005 if i < 2 else 0.010, 0.05 if i < 2 else 0.085)
        grain[-150:] *= np.linspace(1, 0, 150)
        start = int(0.017 * i * RATE)
        out[:, start:start + len(grain)] += level * pan(grain, place)
    return echo(rng, out, 0.20, 0.22)


# Confirm, and every neutral button. The soft chord of a console menu: warm, with no hard start
def ui_confirm(rng):
    notes = ((349.2, 1.0), (523.3, 0.8), (784.0, 0.5))
    build = lambda rng: mix(0.30, [(pluck(rng, frequency, 0.29, 2300, 420, 0.030, 0.30, 0.005, 3, 0.006), level, 0.0) for frequency, level in notes])
    return echo(rng, stereo(rng, build), 0.40, 0.30, 500, 5000)


# (function, seed). The function has the name of the sound and its file
SOUNDS = [(ui_confirm, 405), (ui_back, 404)]


def loudness(ears):
    window = int(0.05 * RATE)
    power = sum(np.convolve(ear_weight(ear) ** 2, np.ones(window) / window) for ear in ears) / len(ears)
    return 10 * np.log10(np.max(power) + 1e-12)


# Cuts what's under 70 Hz, removes the silence at the end, fades the edges and sets the loudness
def finish(ears):
    ears = np.array([band(ear, 70, 16000) for ear in ears])
    heard = np.nonzero(np.max(np.abs(ears), axis=0) > np.max(np.abs(ears)) * 0.002)[0][-1]
    ears = ears[:, :heard + 1]
    fade_in, fade_out = int(0.0006 * RATE), int(ears.shape[1] * 0.25)
    ears[:, :fade_in] *= np.linspace(0, 1, fade_in)
    ears[:, -fade_out:] *= np.cos(np.linspace(0, np.pi / 2, fade_out)) ** 2
    return ears * 10 ** ((LOUDNESS - loudness(ears)) / 20)


def write(path, ears):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    command = ["ffmpeg", "-v", "error", "-y", "-f", "f32le", "-ar", str(RATE), "-ac", "2", "-i", "-", "-c:a", "libvorbis", "-q:a", str(QUALITY),
               "-fflags", "+bitexact", "-flags:a", "+bitexact", path]
    result = subprocess.run(command, input=np.clip(ears, -1, 1).T.astype(np.float32).tobytes(), capture_output=True)
    if result.returncode != 0:
        raise RuntimeError(f"ffmpeg failed: {result.stderr.decode(errors='replace').strip()}")


def main():
    for function, seed in SOUNDS:
        clip = finish(function(np.random.default_rng(seed)))
        write(os.path.join(OUTPUT, f"{function.__name__}.ogg"), clip)
        print(f"{function.__name__:<12} {clip.shape[1] / RATE:.2f} s  loudness {loudness(clip):6.1f} dB  peak {20 * np.log10(np.max(np.abs(clip))):6.1f} dBFS")
    return 0


if __name__ == "__main__":
    sys.exit(main())
