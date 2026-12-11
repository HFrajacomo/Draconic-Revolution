'''
This script checks if a texture tiles without seams.
It takes the image copied to the clipboard, puts it in the middle of a 3x3 grid surrounded by 8 copies of itself and shows the grid
in a new window. Any seam shows up as a line or a break in the pattern where the copies meet.
It needs Pillow (pip install pillow). The window uses tkinter, which comes with Python.

	python "DevScripts/Checks/seam_checker.py" [FILE]
		FILE   Optional. Opens this image instead of the clipboard

Copying the image itself (e.g. Ctrl+C in an image editor) or copying the file in the Explorer both work.

Controls in the window:
	Mouse wheel, + and -   Zoom in and out
	0                      Zoom to fit the window
	Left mouse drag        Moves the view when the grid is bigger than the window
	R or F5                Reloads the image from the clipboard (or the file)
	G                      Shows or hides lines on the borders of the copies
	Esc                    Closes the window

Zooms of 100% or more are scaled by whole numbers with no filtering, so every pixel stays sharp. Transparent pixels are shown over a
checkerboard.
'''

import argparse
import sys
import tkinter as tk
from pathlib import Path

try:
	from PIL import Image, ImageGrab, ImageTk, UnidentifiedImageError
except ImportError:
	print("This script needs Pillow. Install it with: pip install pillow")
	sys.exit(1)

GRID_SIZE = 3
ZOOM_LEVELS = [0.125, 0.25, 0.5, 1, 2, 3, 4, 5, 6, 8, 10, 12, 16, 20, 24, 32, 48, 64]
FIT_MARGIN = 0.85            # Share of the screen the window takes when it opens
MAX_RENDER_SIZE = 12000      # Largest side in pixels of the zoomed grid, so big textures can't be zoomed until memory runs out
CHECKER_COLORS = ((204, 204, 204, 255), (153, 153, 153, 255))
CHECKER_SIZE = 8             # Size in screen pixels of a checkerboard square
BACKGROUND = "#202028"
GRID_LINE_COLOR = "#ff3060"


def make_dpi_aware():
	# Without this, Windows stretches the window on scaled displays and blurs every pixel
	if sys.platform != "win32":
		return
	try:
		import ctypes
		ctypes.windll.shcore.SetProcessDpiAwareness(1)
	except (AttributeError, OSError):
		pass


def load_image(file_path):
	'''Returns (image, error message). One of them is None.'''
	if file_path is not None:
		try:
			return Image.open(file_path).convert("RGBA"), None
		except (OSError, UnidentifiedImageError) as error:
			return None, f"Couldn't open {file_path}: {error}"

	try:
		content = ImageGrab.grabclipboard()
	except OSError as error:
		return None, f"Couldn't read the clipboard: {error}"

	if isinstance(content, Image.Image):
		return content.convert("RGBA"), None

	# Files copied in the Explorer come as a list of paths
	if isinstance(content, list):
		for path in content:
			try:
				return Image.open(path).convert("RGBA"), None
			except (OSError, UnidentifiedImageError):
				continue
		return None, "None of the copied files is an image"

	return None, "There is no image in the clipboard"


def build_grid(image):
	width, height = image.size
	grid = Image.new("RGBA", (width * GRID_SIZE, height * GRID_SIZE))
	for row in range(GRID_SIZE):
		for column in range(GRID_SIZE):
			grid.paste(image, (column * width, row * height))
	return grid


def checkerboard(size):
	# One pixel per square, scaled up with no filter
	columns = -(-size[0] // CHECKER_SIZE)
	rows = -(-size[1] // CHECKER_SIZE)
	small = Image.new("RGBA", (columns, rows))
	small.putdata([CHECKER_COLORS[(x + y) % 2] for y in range(rows) for x in range(columns)])
	board = small.resize((columns * CHECKER_SIZE, rows * CHECKER_SIZE), Image.NEAREST)
	return board.crop((0, 0, size[0], size[1]))


class SeamChecker:
	def __init__(self, root, file_path):
		self.root = root
		self.file_path = file_path
		self.image = None
		self.grid = None
		self.zoom = 1
		self.show_lines = False
		self.photo = None             # Tk drops the image if no reference is kept

		self.canvas = tk.Canvas(root, background=BACKGROUND, highlightthickness=0)
		self.canvas.pack(fill=tk.BOTH, expand=True)

		root.bind("<MouseWheel>", self.on_wheel)
		root.bind("<Button-4>", lambda event: self.step_zoom(1))      # Linux wheel
		root.bind("<Button-5>", lambda event: self.step_zoom(-1))
		root.bind("<plus>", lambda event: self.step_zoom(1))
		root.bind("<equal>", lambda event: self.step_zoom(1))
		root.bind("<KP_Add>", lambda event: self.step_zoom(1))
		root.bind("<minus>", lambda event: self.step_zoom(-1))
		root.bind("<KP_Subtract>", lambda event: self.step_zoom(-1))
		root.bind("0", lambda event: self.fit_to_window())
		root.bind("<r>", lambda event: self.reload())
		root.bind("<R>", lambda event: self.reload())
		root.bind("<F5>", lambda event: self.reload())
		root.bind("<g>", lambda event: self.toggle_lines())
		root.bind("<G>", lambda event: self.toggle_lines())
		root.bind("<Escape>", lambda event: root.destroy())
		self.canvas.bind("<ButtonPress-1>", lambda event: self.canvas.scan_mark(event.x, event.y))
		self.canvas.bind("<B1-Motion>", lambda event: self.canvas.scan_dragto(event.x, event.y, gain=1))
		self.canvas.bind("<Configure>", lambda event: self.center_view())

		self.reload(first=True)

	def reload(self, first=False):
		image, error = load_image(self.file_path)
		if image is None:
			self.image = None
			self.grid = None
			self.show_message(error + "\n\nCopy an image and press R")
			if first:
				self.root.geometry("520x240")
			return

		had_image = self.image is not None
		size_changed = not had_image or self.image.size != image.size
		self.image = image
		self.grid = build_grid(image)
		if first or not had_image:
			# Also after the small "no image" window, which is resized to fit the grid
			self.open_fitted()
		elif size_changed:
			self.fit_to_window()
		else:
			self.render()

	def open_fitted(self):
		screen_width = self.root.winfo_screenwidth() * FIT_MARGIN
		screen_height = self.root.winfo_screenheight() * FIT_MARGIN
		self.zoom = self.best_zoom(screen_width, screen_height)
		width = max(320, int(self.grid.width * self.zoom))
		height = max(240, int(self.grid.height * self.zoom))
		self.root.geometry(f"{width}x{height}")
		self.render()

	def best_zoom(self, width, height):
		fitting = [zoom for zoom in ZOOM_LEVELS if self.grid.width * zoom <= width and self.grid.height * zoom <= height]
		return fitting[-1] if fitting else ZOOM_LEVELS[0]

	def fit_to_window(self):
		if self.grid is None:
			return
		self.zoom = self.best_zoom(self.canvas.winfo_width(), self.canvas.winfo_height())
		self.render()

	def on_wheel(self, event):
		self.step_zoom(1 if event.delta > 0 else -1)

	def step_zoom(self, direction):
		if self.grid is None:
			return
		index = ZOOM_LEVELS.index(self.zoom) + direction
		if not 0 <= index < len(ZOOM_LEVELS):
			return
		if max(self.grid.size) * ZOOM_LEVELS[index] > MAX_RENDER_SIZE:
			return
		self.zoom = ZOOM_LEVELS[index]
		self.render()

	def toggle_lines(self):
		self.show_lines = not self.show_lines
		self.render()

	def render(self):
		if self.grid is None:
			return

		size = (max(1, round(self.grid.width * self.zoom)), max(1, round(self.grid.height * self.zoom)))
		# Downscaling with no filter would drop whole rows of pixels, which can hide a seam or make a fake one
		resample = Image.NEAREST if self.zoom >= 1 else Image.BOX
		scaled = self.grid.resize(size, resample)
		shown = checkerboard(size)
		shown.alpha_composite(scaled)

		self.photo = ImageTk.PhotoImage(shown)
		self.canvas.delete("all")
		self.canvas.create_image(0, 0, image=self.photo, anchor=tk.NW, tags="grid")

		if self.show_lines:
			tile_width = size[0] / GRID_SIZE
			tile_height = size[1] / GRID_SIZE
			for index in range(1, GRID_SIZE):
				x = round(tile_width * index)
				y = round(tile_height * index)
				self.canvas.create_line(x, 0, x, size[1], fill=GRID_LINE_COLOR, dash=(4, 4))
				self.canvas.create_line(0, y, size[0], y, fill=GRID_LINE_COLOR, dash=(4, 4))

		self.center_view()

		width, height = self.image.size
		source = Path(self.file_path).name if self.file_path else "clipboard"
		lines = "on" if self.show_lines else "off"
		self.root.title(f"Seam Checker - {source} - {width}x{height} - {self.zoom * 100:g}% - lines {lines} (G)")

	def center_view(self):
		if self.grid is None:
			return
		# A grid smaller than the window goes in the middle, a bigger one starts with its middle on screen
		size_x = round(self.grid.width * self.zoom)
		size_y = round(self.grid.height * self.zoom)
		view_x = self.canvas.winfo_width()
		view_y = self.canvas.winfo_height()
		# A scroll region that starts before 0 adds an empty margin on the left/top
		left = min(0, (size_x - view_x) // 2)
		top = min(0, (size_y - view_y) // 2)
		self.canvas.configure(scrollregion=(left, top, left + max(size_x, view_x), top + max(size_y, view_y)))
		self.canvas.xview_moveto(max(0, size_x - view_x) / 2 / size_x)
		self.canvas.yview_moveto(max(0, size_y - view_y) / 2 / size_y)

	def show_message(self, text):
		self.photo = None
		self.canvas.delete("all")
		self.canvas.create_text(
			self.canvas.winfo_width() // 2 or 260, self.canvas.winfo_height() // 2 or 120,
			text=text, fill="white", font=("Segoe UI", 12), justify=tk.CENTER, tags="message"
		)
		self.canvas.configure(scrollregion=(0, 0, 0, 0))
		self.root.title("Seam Checker - no image")


def main():
	parser = argparse.ArgumentParser(description="Shows an image in a 3x3 grid of itself to check for seams.")
	parser.add_argument("file", nargs="?", help="Image to open instead of the clipboard")
	args = parser.parse_args()

	make_dpi_aware()
	root = tk.Tk()
	root.configure(background=BACKGROUND)
	SeamChecker(root, args.file)
	root.mainloop()


if __name__ == "__main__":
	main()
