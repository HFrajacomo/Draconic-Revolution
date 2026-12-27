'''
Paints the face textures of character creation (Assets/Resources/CharacterModels/Textures/C3_Face_*.png). Needs Pillow.
	python DevScripts/Characters/paint_faces.py              paints the faces that don't exist yet
	python DevScripts/Characters/paint_faces.py --overwrite  paints all of them again, losing changes made by hand to the PNGs
	--out <folder>                                           writes them somewhere else, to try something

To change a face, edit its drawing below. Each letter is one square of 5x5 texels, which is one pixel of the body's textures,
so faces, skin and clothes all have pixels of the same size.
A drawing is 18 squares wide. Its middle is between the 9th and the 10th, and the number before each row is its height
on the head: 0 is the chin, 16 and up is under the fringe. The left of the drawing is the left of the picture.
The nose is part of the head's model, and covers the two middle squares and half of the next ones from 6 to 11.

Each face has two frames: eyes open, and the blink. The blink is the open face with its own rows drawn over it.
'''

import os
import sys
from PIL import Image

FRAME = 128
SQUARE = 5
COLUMNS = 18
LEFT = 64 - SQUARE * COLUMNS // 2		# first texel of a row
BOTTOM = 24								# texels under row 0

# The colour code of the Face shader (SOPs/add_new_character_model.md)
COLOURS = {
	'.': (255, 0, 0),		# skin
	's': (222, 0, 0),		# skin, light shadow: lids, cheeks
	'd': (170, 0, 0),		# skin, dark shadow: mouth, creases
	'B': (0, 0, 255),		# eye colour (the face's primary)
	'b': (0, 0, 150),		# eye colour, dark
	'L': (0, 255, 0),		# the face's secondary colour: lips, freckles
	'H': (255, 0, 255),		# hair colour: brows
	'h': (170, 0, 170),		# hair colour, dark
	'W': (240, 240, 240),	# white of the eyes, teeth
	'g': (200, 200, 200),	# white in the shadow of the lid
	'*': (255, 255, 255),	# shine in the eyes
	'K': (44, 44, 44),		# lashes
}

FACES = {
	# Round open eyes and a small smile
	'Gentle': (
		{
			15: '...HHHH....HHHH...',
			13: '...KKKK....KKKK...',
			12: '....g*b....*bg....',
			11: '....WBb....BbW....',
			10: '....WBB....BBW....',
			4:  '......d....d......',
			3:  '.......LLLL.......',
		},
		{
			13: '..................',
			12: '....sss....sss....',
			11: '...K..........K...',
			10: '....KKK....KKK....',
		}),
	# Tall eyes, freckles and an open smile
	'Cheerful': (
		{
			15: '....HHH....HHH....',
			14: '...H..........H...',
			13: '....KKK....KKK....',
			12: '...Kg*b....*bgK...',
			11: '....WBb....BbW....',
			10: '....WBB....BBW....',
			8:  '...L.L......L.L...',
			7:  '....L........L....',
			4:  '.....dWWWWWWd.....',
			3:  '......dddddd......',
		},
		{
			13: '..................',
			12: '....sss....sss....',
			11: '....KKK....KKK....',
			10: '...K..........K...',
		}),
	# Heavy slanted brows, narrow eyes and a straight mouth
	'Stern': (
		{
			15: '..HHHH......HHHH..',
			14: '....hHHH..HHHh....',
			13: '...KKKK....KKKK...',
			12: '....gbb....bbg....',
			11: '....WBb....BbW....',
			10: '....sss....sss....',
			4:  '......dddddd......',
			2:  '.......ssss.......',
		},
		{
			13: '..................',
			12: '....sss....sss....',
			11: '...KKKK....KKKK...',
			10: '..................',
		}),
	# Half closed eyes with shadows under them
	'Weary': (
		{
			15: '....HHH....HHH....',
			14: '..HH..........HH..',
			13: '....sss....sss....',
			12: '...KKKK....KKKK...',
			11: '....gbb....bbg....',
			10: '....WBb....BbW....',
			9:  '....dd......dd....',
			4:  '......dddddd......',
			3:  '.......LLLL.......',
		},
		{
			12: '....sss....sss....',
			11: '....sss....sss....',
			10: '...KKKK....KKKK...',
		}),
}


def paint(image, frame, rows):
	for height, row in rows.items():
		if len(row) != COLUMNS:
			raise ValueError('Row %d has %d squares instead of %d: "%s"' % (height, len(row), COLUMNS, row))
		top = FRAME - BOTTOM - SQUARE * (height + 1)
		for column, letter in enumerate(row):
			left = frame * FRAME + LEFT + SQUARE * column
			image.paste(COLOURS[letter] + (255,), (left, top, left + SQUARE, top + SQUARE))


def main():
	arguments = sys.argv[1:]
	folder = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'Assets', 'Resources', 'CharacterModels', 'Textures')
	if '--out' in arguments:
		folder = arguments[arguments.index('--out') + 1]

	for name, (opened, blink) in FACES.items():
		path = os.path.join(folder, 'C3_Face_%s.png' % name)
		if os.path.exists(path) and '--overwrite' not in arguments:
			print('Kept %s (--overwrite paints it again)' % os.path.basename(path))
			continue
		image = Image.new('RGBA', (2 * FRAME, FRAME), COLOURS['.'] + (255,))
		paint(image, 0, opened)
		paint(image, 1, {**opened, **blink})
		image.save(path)
		print('Painted %s' % os.path.basename(path))


if __name__ == '__main__':
	main()
