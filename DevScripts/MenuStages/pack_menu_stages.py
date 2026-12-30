"""
Menu Stage viewer: draws the menu stages (Assets/Resources/UI/Stages/BASE_Menu_*.json) and the Main Menu over them in a browser, without Unity.

	python DevScripts/MenuStages/pack_menu_stages.py              writes the page to the temporary folder and opens it
	python DevScripts/MenuStages/pack_menu_stages.py <out.html>   writes it there and doesn't open it

Run it again after changing a stage. It needs an internet connection, because the page loads three.js from cdnjs.
The blocks are the ones the game builds (see stage.js). Light, sky, fog, liquids and torches are only an approximation of HDRP's.

Everything is packed in one HTML file: the stages, the structures and voxels they use, their textures, the UI themes, the fonts,
the texts of the menu in every language, and the character (models.json, made by export_models.py).
"""
import base64, glob, json, os, re, sys, tempfile, webbrowser

HERE = os.path.dirname(os.path.abspath(__file__))
RES = os.path.normpath(os.path.join(HERE, '..', '..', 'Assets', 'Resources'))
WORLD = os.path.join(RES, 'World Generation')
THEMES = ['wood', 'leather', 'steel', 'gold', 'crimson', 'ink']
ART = ['book', 'button', 'button_hover', 'button_pressed', 'tab', 'tab_hover', 'tab_open', 'tooltip']
MENU_KEYS = ['menu.main.singleplayer', 'menu.main.multiplayer', 'menu.main.options', 'menu.main.exit']
# Liquids have no texture: their shaders draw them
OBJECT = {'shaderIndex': 3, 'object': True}

_TOKEN = re.compile(r'"(?:\\.|[^"\\])*"|//[^\n]*|/\*.*?\*/', re.S)

def load(path, text=None):
	"""JSON of the game: with comments, commas before a closing bracket, a BOM, and sections after '--->'"""
	if text is None: text = open(path, encoding='utf-8-sig').read()
	text = _TOKEN.sub(lambda m: m.group() if m.group()[0] == '"' else ' ', text.split('--->')[0])
	try: return json.loads(re.sub(r',(\s*[}\]])', r'\1', text))
	except json.JSONDecodeError as e: raise SystemExit('%s: %s' % (path, e))

def lines(path):
	return [l.strip() for l in open(path, encoding='utf-8-sig') if l.strip() and not l.strip().startswith('#')]

def uri(path, mime='image/png'):
	return 'data:%s;base64,%s' % (mime, base64.b64encode(open(path, 'rb').read()).decode())


class Pack:
	def __init__(self):
		blocks = os.path.join(RES, 'Voxels', 'Blocks')
		objects = os.path.join(RES, 'Voxels', 'Objects')
		self.voxels, self.tiles = {}, {}
		# Lines with no JSON are only textures, and don't take a code
		self.block_codes = [n for n in lines(os.path.join(blocks, 'BLOCK_LIST.txt')) if os.path.exists(os.path.join(blocks, n + '.json'))]
		self.object_codes = lines(os.path.join(objects, 'OBJECT_LIST.txt'))
		self.folders = {n: blocks for n in self.block_codes} | {n: objects for n in self.object_codes}

	def voxel(self, name):
		if name in self.voxels: return
		if name not in self.folders: raise SystemExit('Unknown voxel %s' % name)
		folder = self.folders[name]
		v = load(os.path.join(folder, name + '.json'))
		out = {k: v.get(k, 0) for k in ('shaderIndex', 'transparent', 'seamless', 'liquid', 'luminosity', 'needsRotation', 'naturallyRotated')}
		if folder.endswith('Objects'):
			out |= OBJECT | {'tile': name}
			self.tile(folder, name)
		for side in ('tileTop', 'tileSide', 'tileBottom'):
			if v.get(side):
				out[side] = v[side]
				self.tile(folder, v[side])
		self.voxels[name] = out

	def tile(self, folder, name):
		self.tiles[name] = uri(os.path.join(folder, name + '.png'))

	def by_code(self, code):
		return self.block_codes[code] if code < 32768 else self.object_codes[65535 - code]

	def structure(self, name, palettes):
		s = load(os.path.join(WORLD, 'Structures', 'Standalone', name + '.json'))
		size = s['sizeX'] * s['sizeY'] * s['sizeZ']
		codes = self.unpack(s['blockdata_raw'], palettes['blocks'], s)
		states = self.unpack(s['statedata_raw'], palettes['states'], s)
		assert len(codes) == len(states) == size, name
		palette = sorted(set(codes))
		names = [self.by_code(c) for c in palette]
		for n in names: self.voxel(n)
		return {k: s.get(k, 0) for k in ('sizeX', 'sizeY', 'sizeZ', 'offsetX', 'offsetZ', 'type', 'overwriteBlocks')} | {
			'palette': names, 'blocks': [palette.index(c) for c in codes], 'states': [0 if c > 255 else c for c in states]}

	@staticmethod
	def unpack(raw, palette, s):
		"""The blocks of the palette are followed by how many there are. Written y first, then x, then z (see Compression.cs)"""
		flat, i = [], 0
		while i < len(raw):
			if raw[i] in palette:
				flat += [raw[i]] * raw[i+1]
				i += 2
			else:
				flat.append(raw[i])
				i += 1
		sx, sy, sz = s['sizeX'], s['sizeY'], s['sizeZ']
		return [flat[(y * sx + x) * sz + z] for x in range(sx) for y in range(sy) for z in range(sz)]


def palettes(pack):
	source = open(os.path.join(HERE, '..', '..', 'Assets', 'Scripts', 'Persist', 'Data', 'Compression.cs'), encoding='utf-8-sig').read()
	start = source.index('structureArray =')
	names = re.findall(r'GetBlockID\("(\w+)"\)', source[start:source.index('};', start)])
	return {'blocks': {pack.block_codes.index(n) for n in names}, 'states': {0, 1, 65535}}

def ambience(name):
	a = load(os.path.join(WORLD, 'Ambience', name + '.json'))
	fog = a['fog']
	return {'horizon': a['sky']['horizonTint']['day'], 'zenith': a['sky']['zenithTint']['day'], 'surface': a['isSurface'], 'sun': a['sun']['color'], 'lux': a['sun']['intensity']['day'],
		'cycle': a['sun']['mode'] == 'CYCLE', 'sunRotation': a['sun']['rotation'],
		'fog': {'color': fog['albedo'], 'light': fog['ambientLight']['day'] * (1 - a['caveDarkness'] * (not a['isSurface'])),
			'distance': fog['attenuation']['day'], 'base': fog['baseHeight'], 'top': fog['maximumHeight']}}

def main():
	pack = Pack()
	pal = palettes(pack)
	data = {'stages': {}, 'structures': {}, 'ambiences': {}, 'biomes': {}, 'themes': {}, 'texts': {}, 'faces': {}}

	for path in sorted(glob.glob(os.path.join(RES, 'UI', 'Stages', 'BASE_Menu_*.json'))):
		stage = load(path)
		data['stages'][os.path.basename(path)[:-5]] = stage
		for part in ('terrain', 'ceiling'):
			for item in stage.get(part, {}).get('layers', []) + stage.get(part, {}).get('patches', []) + stage.get(part, {}).get('bands', []): pack.voxel(item['voxel'])
		if 'liquid' in stage:
			pack.voxel(stage['liquid']['voxel'])
			for part in ('shore', 'cover'):
				if part in stage['liquid']: pack.voxel(stage['liquid'][part]['voxel'])
		for b in stage.get('blocks', []): pack.voxel(b['voxel'])
		for s in stage.get('structures', []):
			if s['name'] not in data['structures']: data['structures'][s['name']] = pack.structure(s['name'], pal)
		if 'grass' in stage: pack.tile(os.path.join(RES, 'Voxels', 'Blocks'), 'BASE_Grass_Blade')
		biome = load(os.path.join(WORLD, 'Biomes', stage['biome'] + '.json'))
		data['ambiences'][biome['ambience']] = ambience(biome['ambience'])
		data['biomes'][stage['biome']] = {'name': biome['name'], 'ambience': biome['ambience'], 'grass': [biome.get('grassBaseColor'), biome.get('grassTipColor')]}

	pack.voxel('BASE_Air')
	data['voxels'], data['tiles'] = pack.voxels, pack.tiles

	for theme in THEMES:
		folder = os.path.join(RES, 'UI', 'Themes', theme)
		data['themes'][theme] = {'colors': load(os.path.join(folder, 'THEME.json')),
			'art': {a: uri(os.path.join(folder, a + '.png')) for a in ART if os.path.exists(os.path.join(folder, a + '.png'))}}

	for language in lines(os.path.join(RES, 'Localization', 'LANGUAGE_LIST.txt')):
		texts = load(os.path.join(RES, 'Localization', language, 'ui.json'))
		data['texts'][language] = [texts[k] for k in MENU_KEYS]

	data['models'] = load(os.path.join(HERE, 'models.json'))
	folder = os.path.join(RES, 'CharacterModels', 'Textures')
	data['masks'] = {p['texture']: uri(os.path.join(folder, p['texture'] + '.png')) for p in data['models']['parts']}

	page = open(os.path.join(HERE, 'viewer.html'), encoding='utf-8').read()
	for name in ('stage.js', 'viewer.js'):
		page = page.replace('/*{%s}*/' % name, open(os.path.join(HERE, name), encoding='utf-8').read())
	for font, path in (('title', 'Jacquard24/Jacquard24-Regular.ttf'), ('body', 'Jersey15/Jersey15-Regular.ttf')):
		page = page.replace('{font:%s}' % font, uri(os.path.join(RES, 'Fonts', *path.split('/')), 'font/ttf'))
	page = page.replace('"{data}"', json.dumps(data, separators=(',', ':'), ensure_ascii=False).replace('</', '<\\/'))

	out = sys.argv[1] if len(sys.argv) > 1 else os.path.join(tempfile.gettempdir(), 'menu_stages.html')
	with open(out, 'w', encoding='utf-8', newline='\n') as f: f.write(page)
	print('%s (%d KB): %s' % (out, os.path.getsize(out) // 1024, ', '.join(data['stages'])))
	if len(sys.argv) < 2: webbrowser.open('file:///' + out.replace('\\', '/'))

if __name__ == '__main__':
	main()
