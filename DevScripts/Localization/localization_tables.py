'''
Reads the game's translation tables (Assets/Resources/Localization), for localization_check.py and localization_review.py
It reads them the same way as the game's LocalizationTable.cs: a flat JSON object of "key": "text", with // and /* */ comments
Changes nothing.

	languages = load_languages()          # in LANGUAGE_LIST.txt order, English first in the list file
	languages[0].code, .name, .tables     # .tables: {"ui": [Entry, ...], "character": [...]}
	entry.key, entry.text, entry.line, entry.section, entry.note

A "// comment" after a blank line (or right after the opening {) names a section, like "// Main menu".
A "// comment" right above an entry is a note about that entry, like "// {0} = seconds left".

Content keeps its English name in its own files, not in an en table, and the game falls back to it (Localization.GetOr).
So English also gets four tables read from the content:
	items    item.<codename>.name from Resources/Items/ITEM_LIST.txt and each item's JSON "name"
	models   model.<type>.<name>.name from the first column of Resources/CharacterModels/*_db.txt
	biomes   biome.<codename>.name from each JSON "name" of BIOME_LIST.txt, only of the biomes with "startingBiome": true (no other is shown)
	recipes  recipe.<codename>.name from each JSON "name" of Crafting/RECIPE_LIST.txt, only of the recipes with one (the others show their item's name)
Their entries have .source set to the file the English text comes from.
'''

import os
import re

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
LOCALIZATION_DIR = os.path.join(ROOT, "Assets", "Resources", "Localization")
LANGUAGE_LIST = os.path.join(LOCALIZATION_DIR, "LANGUAGE_LIST.txt")
LANGUAGE_FILE = "LANGUAGE.json"
ENGLISH = "en"
PLACEHOLDER = re.compile(r"\{(\d+)[^}]*\}")
RESOURCES_DIR = os.path.join(ROOT, "Assets", "Resources")
ITEM_SECTIONS = [("BLOCK", "Blocks"), ("ORE", "Ores"), ("MATERIAL", "Materials"), ("WEAPON", "Weapons and tools"), ("CARRY", "Carried items"), ("CONTAINER", "Containers")]
# (ModelType in lowercase, database file, section title). ADDON and ESSENTIAL models are never shown by name
MODEL_DATABASES = [("clothes", "clothes_db", "Clothes"), ("legs", "legs_db", "Legs"), ("footgear", "boots_db", "Boots"),
	("headgear", "hats_db", "Hats"), ("hair", "hair_db", "Hair"), ("face", "faces_db", "Faces")]


class Entry:
	def __init__(self, key, text, line, section, note, source=None):
		self.key = key
		self.text = text
		self.line = line
		self.section = section
		self.note = note
		self.source = source   # set for content: the file its English text comes from


class Language:
	def __init__(self, code):
		self.code = code
		self.name = code
		self.fallback = ""
		self.culture = ""
		self.tables = {}     # table name -> [Entry] in file order
		self.errors = []     # "file (line N): problem"

	def texts(self):
		'''Every key of every table -> its Entry'''
		result = {}
		for entries in self.tables.values():
			for entry in entries:
				result.setdefault(entry.key, entry)
		return result


def placeholders(text):
	'''The {0} {1}... a text uses, as a sorted string like "{0}{1}", or "none"'''
	numbers = sorted({int(m.group(1)) for m in PLACEHOLDER.finditer(text)})
	return "".join("{%d}" % n for n in numbers) or "none"


def parse_table(text, file):
	'''Returns ([Entry], [errors]), like LocalizationTable.Parse in the game'''
	entries, errors, seen = [], [], set()
	pos, line, n = 0, 1, len(text)
	section, note = "", ""
	blank_before = True

	if text.startswith("\ufeff"):
		pos = 1

	def error(message):
		errors.append("%s (line %d): %s" % (file, line, message))

	def skip_blank():
		nonlocal pos, line, section, note, blank_before
		newlines = 0
		while pos < n:
			c = text[pos]
			if c == "\n":
				line += 1
				newlines += 1
				if newlines >= 2:
					blank_before = True
				pos += 1
			elif c.isspace():
				pos += 1
			elif text.startswith("//", pos):
				end = text.find("\n", pos)
				end = n if end < 0 else end
				comment = text[pos + 2:end].strip()
				if blank_before:
					section, note = comment, ""
				else:
					note = comment
				blank_before = False
				newlines = 0
				pos = end
			elif text.startswith("/*", pos):
				end = text.find("*/", pos + 2)
				if end < 0:
					error("a /* comment is never closed")
					pos = n
					return
				line += text.count("\n", pos, end)
				pos = end + 2
			else:
				return

	def read_string():
		nonlocal pos, line
		if pos >= n or text[pos] != '"':
			error('expected a text in "quotes"')
			return None
		pos += 1
		out = []
		while True:
			if pos >= n:
				error('a text is never closed with "')
				return None
			c = text[pos]
			if c == '"':
				pos += 1
				return "".join(out)
			if c == "\n":
				error("a text can't span lines: write \\n for a line break")
				return None
			if c != "\\":
				out.append(c)
				pos += 1
				continue
			pos += 1
			if pos >= n:
				continue
			c = text[pos]
			pos += 1
			simple = {"n": "\n", "t": "\t", "r": "", '"': '"', "\\": "\\", "/": "/"}
			if c in simple:
				out.append(simple[c])
			elif c == "u" and re.fullmatch(r"[0-9a-fA-F]{4}", text[pos:pos + 4] or ""):
				out.append(chr(int(text[pos:pos + 4], 16)))
				pos += 4
			else:
				error("unknown escape \\" + c)

	skip_blank()
	if pos >= n or text[pos] != "{":
		error("expected {")
		return entries, errors
	pos += 1
	blank_before = True

	while True:
		skip_blank()
		if pos >= n:
			error("the file ends before its closing }")
			return entries, errors
		if text[pos] == "}":
			return entries, errors
		entry_line = line
		key = read_string()
		if key is None:
			return entries, errors
		skip_blank()
		if pos >= n or text[pos] != ":":
			error("expected :")
			return entries, errors
		pos += 1
		skip_blank()
		value = read_string()
		if value is None:
			return entries, errors
		if key in seen:
			error('key "%s" appears twice, the second one is ignored' % key)
		else:
			seen.add(key)
			entries.append(Entry(key, value, entry_line, section, note))
		note = ""
		blank_before = False
		skip_blank()
		if pos < n and text[pos] == ",":
			pos += 1
		elif pos >= n or text[pos] != "}":
			error("expected , or } after a text")
			return entries, errors


def list_codes():
	with open(LANGUAGE_LIST, encoding="utf-8-sig") as f:
		return [l.strip() for l in f.read().replace("\r", "").split("\n") if l and l[0] not in "# "]


def load_language(code):
	language = Language(code)
	folder = os.path.join(LOCALIZATION_DIR, code)
	if not os.path.isdir(folder):
		language.errors.append('LANGUAGE_LIST names "%s", but there is no folder Localization/%s/' % (code, code))
		return language
	for name in sorted(os.listdir(folder)):
		if not name.endswith(".json"):
			continue
		with open(os.path.join(folder, name), encoding="utf-8-sig") as f:
			text = f.read().replace("\r", "")
		entries, errors = parse_table(text, code + "/" + name)
		language.errors += errors
		if name == LANGUAGE_FILE:
			for entry in entries:
				if entry.key in ("name", "fallback", "culture"):
					setattr(language, entry.key, entry.text)
				else:
					language.errors.append('%s/%s: unknown field "%s"' % (code, name, entry.key))
		else:
			language.tables[name[:-5]] = entries
	return language


def key_name(name):
	'''Same as Localization.KeyName: "<No Top>" -> "no_top", "Chaotic Evil" -> "chaotic_evil"'''
	out, pending = [], False
	for c in name.lower():
		if c.isalnum():
			if pending and out:
				out.append("_")
			out.append(c)
			pending = False
		else:
			pending = True
	return "".join(out)


def load_item_names():
	'''[Entry] item.<codename>.name, English from each item's JSON, grouped by tooltipType'''
	items = []
	folder = os.path.join(RESOURCES_DIR, "Items")
	with open(os.path.join(folder, "ITEM_LIST.txt"), encoding="utf-8-sig") as f:
		names = [l.strip() for l in f.read().replace("\r", "").split("\n") if l and l[0] not in "# "]
	for name in names:
		path = os.path.join(folder, name + ".json")
		if not os.path.isfile(path):
			continue
		with open(path, encoding="utf-8-sig") as f:
			text = f.read().split("--->")[0]
		fields = {}
		for field in ("codename", "name", "tooltipType"):
			m = re.search(r'"%s"\s*:\s*"([^"]*)"' % field, text)
			fields[field] = m.group(1) if m else ""
		items.append(fields)
	entries = []
	for tooltip, title in ITEM_SECTIONS:
		for item in items:
			if item["tooltipType"] == tooltip:
				entries.append(Entry("item.%s.name" % item["codename"], item["name"], 1, title, "", "Items/%s.json" % item["codename"]))
	return entries


def load_model_names():
	'''[Entry] model.<type>.<name>.name, English from the model databases'''
	entries, seen = [], set()
	for model_type, database, title in MODEL_DATABASES:
		path = os.path.join(RESOURCES_DIR, "CharacterModels", database + ".txt")
		with open(path, encoding="utf-8-sig") as f:
			lines = f.read().replace("\r", "").split("\n")
		for number, line in enumerate(lines, 1):
			if not line or line[0] == "#":
				continue
			name = line.split("\t")[0]
			key = "model.%s.%s.name" % (model_type, key_name(name))
			if key not in seen:
				seen.add(key)
				entries.append(Entry(key, name, number, title, "", "CharacterModels/%s.txt" % database))
	return entries


def load_biome_names():
	'''[Entry] biome.<codename>.name, English from the JSON of every biome where a world can start'''
	entries = []
	folder = os.path.join(RESOURCES_DIR, "World Generation", "Biomes")
	with open(os.path.join(folder, "BIOME_LIST.txt"), encoding="utf-8-sig") as f:
		codenames = [l.strip() for l in f.read().replace("\r", "").split("\n") if l and l[0] not in "# "]
	for codename in codenames:
		path = os.path.join(folder, codename + ".json")
		if not os.path.isfile(path):
			continue
		with open(path, encoding="utf-8-sig") as f:
			text = f.read()
		name = re.search(r'"name"\s*:\s*"([^"]*)"', text)
		if name and re.search(r'"startingBiome"\s*:\s*true', text):
			entries.append(Entry("biome.%s.name" % codename, name.group(1), 1, "Biomes where a world can start", "", "World Generation/Biomes/%s.json" % codename))
	return entries


def load_recipe_names():
	'''[Entry] recipe.<codename>.name, English from the JSON of every crafting recipe with a name of its own'''
	entries = []
	folder = os.path.join(RESOURCES_DIR, "Crafting")
	with open(os.path.join(folder, "RECIPE_LIST.txt"), encoding="utf-8-sig") as f:
		codenames = [l.strip() for l in f.read().replace("\r", "").split("\n") if l and l[0] not in "# "]
	for codename in codenames:
		path = os.path.join(folder, codename + ".json")
		if not os.path.isfile(path):
			continue
		with open(path, encoding="utf-8-sig") as f:
			name = re.search(r'"name"\s*:\s*"([^"]*)"', f.read())
		if name and name.group(1):
			entries.append(Entry("recipe.%s.name" % codename, name.group(1), 1, "Crafting recipes", "", "Crafting/%s.json" % codename))
	return entries


def load_languages():
	languages = [load_language(code) for code in list_codes()]
	for language in languages:
		if language.code == ENGLISH:
			language.tables.setdefault("items", load_item_names())
			language.tables.setdefault("models", load_model_names())
			language.tables.setdefault("biomes", load_biome_names())
			language.tables.setdefault("recipes", load_recipe_names())
	return languages
