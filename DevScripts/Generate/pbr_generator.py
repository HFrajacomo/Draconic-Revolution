'''
This script generates the "-PBR" texture of a voxel texture.
It looks for the given filename in "Assets/Resources/Voxels/Blocks" and "Assets/Resources/Voxels/Objects", converts the image to grayscale
and multiplies every pixel of the Red, Green and Blue channels by the given multipliers. The result is saved next to the original
texture with the same name plus a "-PBR" suffix, as an RGB image like the other PBR textures.
It needs Pillow (pip install pillow).

The channels of a PBR texture mean, per pixel:
	Red     Base smoothness
	Green   Color multiplier on rain
	Blue    Added smoothness in rain

	python "DevScripts/Generate/pbr_generator.py" <FILENAME> <RED> <GREEN> <BLUE>
		FILENAME   Name of the texture without the extension, e.g. BASE_Coconut_Log
		RED        Value from 0 to 1 for the Red channel (base smoothness)
		GREEN      Value from 0 to 1 for the Green channel (color multiplier on rain)
		BLUE       Value from 0 to 1 for the Blue channel (added smoothness in rain)

	By default a value is multiplied by the grayscale of each pixel. A value ending in "b" (bypass), like 0.5b, ignores the grayscale
	and fills every pixel of that channel with the value itself (0.5b = 128 everywhere).

	Example: python "DevScripts/Generate/pbr_generator.py" BASE_Coconut_Log 0 0.4 0.2b

An existing "-PBR" texture is overwritten in place, which keeps its .meta file (and GUID). New textures get their .meta from Unity
the next time the editor imports them.
'''

import argparse
import sys
from pathlib import Path

try:
	from PIL import Image
except ImportError:
	print("This script needs Pillow. Install it with: pip install pillow")
	sys.exit(1)

VOXELS = Path(__file__).resolve().parents[2] / "Assets" / "Resources" / "Voxels"
SEARCH_FOLDERS = [VOXELS / "Blocks", VOXELS / "Objects"]
PBR_SUFFIX = "-PBR"

SYNTAX = f'''Syntax:
	python "DevScripts/Generate/pbr_generator.py" <FILENAME> <RED> <GREEN> <BLUE>

	FILENAME   Name of the texture without the extension (looked up in Voxels/Blocks and Voxels/Objects)
	RED        Value from 0 to 1 for the Red channel:   base smoothness per pixel
	GREEN      Value from 0 to 1 for the Green channel: color multiplier on rain per pixel
	BLUE       Value from 0 to 1 for the Blue channel:  added smoothness in rain per pixel

	By default a value is multiplied by the grayscale of each pixel of the texture.
	Add a "b" (bypass) at the end of a value, like 0.5b, to ignore the grayscale and fill every
	pixel of that channel with the value itself (0.5b = 128 everywhere).

	Output: <FILENAME>{PBR_SUFFIX}.png, saved next to the original texture

Examples:
	python "DevScripts/Generate/pbr_generator.py" BASE_Coconut_Log 0 0.4 0.2
	python "DevScripts/Generate/pbr_generator.py" BASE_Coconut_Log 0.1b 0.4 0b'''


class SyntaxArgumentParser(argparse.ArgumentParser):
	# Prints the specific error followed by the full syntax message
	def error(self, message):
		print(f"Error: {message}\n")
		print(SYNTAX)
		sys.exit(2)


# Returns (value, bypass). A trailing "b" means bypass: fill the channel with the value instead of multiplying the grayscale
def channel_value(value):
	text = value.strip()
	bypass = text.lower().endswith("b")
	if bypass:
		text = text[:-1]

	try:
		number = float(text)
	except ValueError:
		raise argparse.ArgumentTypeError(f"'{value}' is not a number (optionally followed by 'b')")

	if number < 0 or number > 1:
		raise argparse.ArgumentTypeError(f"{value} is not between 0 and 1")
	return number, bypass


def clean_filename(filename):
	if filename.lower().endswith(".png"):
		filename = filename[:-4]
	if filename.endswith(PBR_SUFFIX):
		filename = filename[:-len(PBR_SUFFIX)]
	return filename


def find_source(filename):
	matches = [folder / f"{filename}.png" for folder in SEARCH_FOLDERS if (folder / f"{filename}.png").is_file()]

	if len(matches) == 0:
		searched = "\n".join(f"\t{folder}" for folder in SEARCH_FOLDERS)
		print(f"Error: {filename}.png was not found in:\n{searched}")
		sys.exit(1)
	if len(matches) > 1:
		found = "\n".join(f"\t{path}" for path in matches)
		print(f"Error: {filename}.png exists in more than one folder, so it's not clear which one to use:\n{found}")
		sys.exit(1)

	return matches[0]


def build_channel(gray, value, bypass):
	if bypass:
		return Image.new("L", gray.size, round(value * 255))
	return gray.point(lambda v: min(255, round(v * value)))


def generate_pbr(source, red, green, blue):
	gray = Image.open(source).convert("L")
	channels = [build_channel(gray, value, bypass) for value, bypass in (red, green, blue)]
	return Image.merge("RGB", channels)


def main():
	if len(sys.argv) == 1:
		print(SYNTAX)
		sys.exit(0)

	parser = SyntaxArgumentParser(add_help=False)
	parser.add_argument("filename")
	parser.add_argument("red", type=channel_value)
	parser.add_argument("green", type=channel_value)
	parser.add_argument("blue", type=channel_value)
	args = parser.parse_args()

	filename = clean_filename(args.filename)
	source = find_source(filename)
	output = source.with_name(f"{filename}{PBR_SUFFIX}.png")
	existed = output.is_file()

	pbr = generate_pbr(source, args.red, args.green, args.blue)
	pbr.save(output)

	print(f"{'Overwrote' if existed else 'Created'}: {output}")
	for name, band in zip(("R", "G", "B"), pbr.split()):
		low, high = band.getextrema()
		print(f"\t{name}: {low} - {high}")


if __name__ == "__main__":
	main()
