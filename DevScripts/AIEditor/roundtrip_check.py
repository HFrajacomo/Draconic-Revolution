"""
Parses and writes back every AI JSON file of the game, and shows the lines that would change (none expected).
Run: python DevScripts/AIEditor/roundtrip_check.py
"""
import difflib
import glob
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import jsonc

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
PATTERNS = ["Assets/Resources/Entities/*.json", "Assets/Resources/Spawning/*.json", "Assets/Resources/Spawning/Tables/*.json",
            "DevScripts/AIEditor/presets/**/*.json"]

failed = 0
for pattern in PATTERNS:
    for path in sorted(glob.glob(os.path.join(ROOT, pattern), recursive=True)):
        with open(path, encoding="utf-8", newline="") as f:
            text = f.read()
        out = jsonc.format(jsonc.parse(text))
        name = os.path.relpath(path, ROOT)
        if out == text:
            print("same     ", name)
            continue
        failed += 1
        print("DIFFERENT", name)
        for line in difflib.unified_diff(text.splitlines(), out.splitlines(), "original", "written", lineterm="", n=0):
            print("   ", line)
sys.exit(1 if failed else 0)
