"""
Checks Characters.blend and the db files against the rules of the character models, and renders previews. Never saves a .blend.

	"C:\\Program Files\\Blender Foundation\\Blender 5.1\\blender.exe" -b Assets/BlenderFiles/Characters.blend --python DevScripts/Characters/check_characters.py -- [--reference <file.blend>] [--renders <folder>] [--only body,heads,poses]

Checks: weights, transforms, UVs (inside the texture, pixel density, overlaps), the joints between models, faces that share a
plane (they flicker), skin showing between strands of hair, the colour code of the masks, and that every db line names a mesh and a texture that exist. Ends with "RESULT: OK".
--reference also checks that the rig and every action match another file, such as a backup.
--renders also writes preview pictures. --only writes just those groups and skips the checks, so several Blenders can share the work.
"""
import bpy, bmesh, math, os, sys
from itertools import product
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, '..', '..'))
MODELS = os.path.join(REPO, 'Assets', 'Resources', 'CharacterModels')
ARGS = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
D, TEX = 28.8, 128
scene, arm = bpy.context.scene, bpy.data.objects['CharacterArmature']
OB = {o.name: o for o in bpy.data.objects if o.type == 'MESH' and o.name.startswith('C3_')}
problems = []
def report(ok, text):
	print('[C3] %-7s %s' % ('ok' if ok else 'PROBLEM', text))
	if not ok: problems.append(text)

# ============================================================ rig and actions against the original
def curves(a):
	out = {}
	for layer in a.layers:
		for strip in layer.strips:
			for bag in strip.channelbags:
				for fc in bag.fcurves: out[(fc.data_path, fc.array_index)] = [tuple(round(x, 5) for k in (p.co, p.handle_left, p.handle_right) for x in k) for p in fc.keyframe_points]
	return out
def rig(o):
	return ({b.name: (b.parent.name if b.parent else None, [round(x, 5) for r in b.matrix_local for x in r], b.use_deform) for b in o.data.bones},
		{b.name: [(c.type, getattr(c, 'subtarget', '')) for c in b.constraints] for b in o.pose.bones},
		sorted((d.data_path, d.array_index, d.driver.expression) for d in o.animation_data.drivers))

def check_source(path):
	mine = {a.name: (tuple(a.frame_range), curves(a)) for a in bpy.data.actions}
	my_rig = rig(arm); known = set(bpy.data.actions), set(bpy.data.objects)
	with bpy.data.libraries.load(os.path.abspath(path), link=False) as (src, dst):
		names = list(src.actions); dst.actions = list(names); dst.objects = ['CharacterArmature']
	theirs = {n: (tuple(a.frame_range), curves(a)) for n, a in zip(names, dst.actions)}
	different = [n for n in theirs if mine.get(n) != theirs[n]]
	report(not different and len(mine) == len(theirs), '%d of %d actions match the reference %s' % (len(theirs) - len(different), len(theirs), different[:5]))
	report(rig(dst.objects[0]) == my_rig, 'bones, rest pose, constraints and drivers match the reference')
	for a in set(bpy.data.actions) - known[0]: bpy.data.actions.remove(a)
	for o in set(bpy.data.objects) - known[1]: bpy.data.objects.remove(o)

# ============================================================ meshes
def check_meshes():
	bones = {b.name for b in arm.data.bones if b.use_deform}
	for name, ob in sorted(OB.items()):
		me = ob.data; groups = {g.index: g.name for g in ob.vertex_groups}; bad = []
		if set(groups.values()) - bones: bad.append('unknown bones %s' % (set(groups.values()) - bones))
		w = [[g.weight for g in v.groups if g.weight > 0] for v in me.vertices]
		if any(len(x) > 4 or abs(sum(x) - 1) > 1e-3 for x in w): bad.append('weights')
		if any(abs(x) > 1e-6 for x in ob.location) or any(abs(x - 1) > 1e-6 for x in ob.scale): bad.append('transforms not applied')
		if len(me.materials) != 1: bad.append('%d materials' % len(me.materials))
		uv = me.uv_layers[0].data
		if any(not (-1e-6 <= c <= 1 + 1e-6) for l in uv for c in l.uv): bad.append('UVs outside the texture')
		rects = {}
		for p in me.polygons:
			q = [Vector(uv[l].uv) * TEX for l in p.loop_indices]; v = [me.vertices[me.loops[l].vertex_index].co for l in p.loop_indices]
			if name != 'C3_Face':
				for k in range(len(q)):
					a, b = (q[k] - q[k - 1]).length, (v[k] - v[k - 1]).length * D
					if abs(a - b) > 0.65: bad.append('pixel density (%.1f px for %.1f)' % (a, b))
			r = tuple(round(f(c[i] for c in q)) for f in (min, max) for i in (0, 1)); rects.setdefault(r, []).append(p.index)
		if inside_out(ob): bad.append('faces that look inwards')
		keys = list(rects)
		if ob.data.get('c3_texture') != 'C3_Skin':		# skin shares its pixels between left and right, and its buried ends
			cross = sum(1 for i, a in enumerate(keys) for b in keys[:i] if min(a[2], b[2]) > max(a[0], b[0]) and min(a[3], b[3]) > max(a[1], b[1])
				and not (a[0] == b[0] and a[1] == b[1]))
			if cross: bad.append('%d overlapping UV faces' % cross)
		report(not bad, '%-24s %3d vertices, %4d triangles %s' % (name, len(me.vertices), sum(len(p.vertices) - 2 for p in me.polygons), sorted(set(bad))[:4] or ''))

# ============================================================ colour code and db files
def pixels(name):
	im = bpy.data.images.load(os.path.join(MODELS, 'Textures', name + '.png'), check_existing=False); im.colorspace_settings.name = 'Non-Color'
	p = [round(c * 255) for c in im.pixels[:]]; size = tuple(im.size); bpy.data.images.remove(im)
	return size, [tuple(p[i:i + 4]) for i in range(0, len(p), 4)]

def check_colours():
	"""Generated masks: one channel per pixel, never cut out, and the plain surface of each channel is exactly 255."""
	used = {}
	for ob in OB.values():
		if not ob.data.get('c3_texture'): continue
		spots = used.setdefault(ob.data['c3_texture'], set()); uv = ob.data.uv_layers[0].data
		for p in ob.data.polygons:
			q = [uv[l].uv * TEX for l in p.loop_indices]; x, y = [c.x for c in q], [c.y for c in q]
			spots.update((i, j) for i in range(round(min(x)), round(max(x))) for j in range(round(min(y)), round(max(y))))
	for name, spots in sorted(used.items()):
		size, px = pixels(name); bad = []
		if size != (TEX, TEX): bad.append('size %s' % (size,))
		if any(sum(1 for c in q[:3] if c) != 1 or q[3] != 255 for q in px): bad.append('pixels with no channel, several channels or transparency')
		shares = []
		for k, ch in enumerate('RGB'):
			v = [px[j * TEX + i][k] for i, j in spots if px[j * TEX + i][k]]
			if not v: continue
			shares.append('%s: %d%% at 255' % (ch, 100 * v.count(255) // len(v)))
			if v.count(255) * 2 < len(v): bad.append('%s is mostly darker than 255' % ch)
		report(not bad, 'colour code of %-24s %s %s' % (name, ', '.join(shares), '; '.join(bad)))

def check_db():
	columns = dict(clothes_db=5, legs_db=5, boots_db=5, essentials_db=5, faces_db=5, hair_db=6, addons_db=7, hats_db=7); bad, lines, sizes = [], 0, {}
	for db, count in columns.items():
		with open(os.path.join(MODELS, db + '.txt'), 'rb') as f: raw = f.read()
		if raw.replace(b'\r\n', b'').count(b'\n'): bad.append(db + ': lines must end with CRLF')
		for line in raw.decode('utf-8').split('\r\n'):
			if not line or line[0] == '#': continue
			e = line.split('\t'); lines += 1
			if len(e) != count: bad.append('%s: %d columns in "%s"' % (db, len(e), line)); continue
			if e[1] != '-' and e[1] not in bpy.data.objects: bad.append('%s: no mesh %s' % (db, e[1]))
			if e[3] == '-': continue
			if not os.path.exists(os.path.join(MODELS, 'Textures', e[3] + '.png')): bad.append('%s: no texture %s' % (db, e[3])); continue
			if e[3] not in sizes: sizes[e[3]] = pixels(e[3])[0]
			w, h = sizes[e[3]]
			if h != TEX or w % TEX or (db != 'faces_db' and w != TEX): bad.append('%s: %s is %dx%d' % (db, e[3], w, h))
	report(not bad, 'db files: %d models %s' % (lines, '; '.join(sorted(set(bad)))))

# ============================================================ connected surfaces
LOOSE = ('C3_Head', 'C3_Torso', 'C3_Legs', 'C3_Feet', 'C3_Top_Gloves', 'C3_Pants_Simple', 'C3_Boots_Simple')
def inside_out(ob):
	"""Faces whose front looks at the middle of their own block."""
	me = ob.data; at = me.attributes.get('c3_box'); groups = {}
	if at is None: return False
	for p in me.polygons: groups.setdefault(at.data[p.index].value, []).append(p)
	for ps in groups.values():
		ids = {i for p in ps for i in p.vertices}; c = sum((me.vertices[i].co for i in ids), Vector()) / len(ids)
		if any(p.area > 1e-5 and p.normal.dot(p.center - c) < -1e-4 for p in ps): return True
	return False

def check_connected():
	"""Neighbouring blocks share the edges of the polygon where they meet. An edge used by a single face is a block that only
	touches its neighbour, or a hole. They are only allowed around the joints with other models."""
	for n in LOOSE:
		me = OB[n].data; count = {}
		for p in me.polygons:
			for e in p.edge_keys: count[e] = count.get(e, 0) + 1
		ring = lambda v: any((v.co - Vector(q)).length < 1e-3 for q in RING_POINTS)
		bad = [e for e, k in count.items() if k == 1 and not (ring(me.vertices[e[0]]) and ring(me.vertices[e[1]]))]
		report(not bad, 'connected %-18s %d open edges %s' % (n, len(bad), [tuple(round(c, 2) for c in me.vertices[e[0]].co) for e in bad[:3]] if bad else ''))

# ============================================================ joints between models
JOINTS = (('neck', ('C3_Head',), ('C3_Torso', 'C3_Top_Gloves'), 4), ('hips', ('C3_Torso', 'C3_Top_Gloves'), ('C3_Legs', 'C3_Pants_Simple'), 6),
	('ankles', ('C3_Legs', 'C3_Pants_Simple'), ('C3_Feet', 'C3_Boots_Simple'), 8))
RING_POINTS = [tuple(v.co) for joint in JOINTS for v in OB[joint[1][0]].data.vertices if any((v.co - w.co).length < 1e-4 for w in OB[joint[2][0]].data.vertices)]
def check_joints():
	"""Two models that meet share the vertices of their joint: same places and same weights, so no pose can open it."""
	def rings(n):
		names = {g.index: g.name for g in OB[n].vertex_groups}
		return {(tuple(round(c, 4) + 0.0 for c in v.co), tuple(sorted((names[g.group], round(g.weight, 3)) for g in v.groups))) for v in OB[n].data.vertices}
	for joint, above, below, count in JOINTS:
		bad = ['%s + %s share %d of %d' % (a, b, len(rings(a) & rings(b)), count) for a, b in product(above, below) if len(rings(a) & rings(b)) != count]
		report(not bad, 'joint %-8s %d shared vertices %s' % (joint, count, '; '.join(bad)))

# ============================================================ flickering planes
def boxes_of(ob):
	"""Every box as the planes of its hull (point, normal). The generator numbers the boxes in the c3_box face attribute."""
	me = ob.data; at = me.attributes.get('c3_box'); groups = {}
	if at is None: return []
	for p in me.polygons: groups.setdefault(at.data[p.index].value, set()).update(p.vertices)
	out = []
	for ids in groups.values():
		bm = bmesh.new()
		for i in ids: bm.verts.new(me.vertices[i].co)
		bmesh.ops.convex_hull(bm, input=bm.verts); c = sum((v.co for v in bm.verts), Vector()) / len(ids); planes = []
		for f in bm.faces:
			f.normal_update(); n = f.normal if f.normal.dot(f.verts[0].co - c) > 0 else -f.normal; planes.append((f.verts[0].co.copy(), n.copy()))
		bm.free(); out.append(planes)
	return out
def buried(p, boxes): return any(all((p - o).dot(n) < -1e-4 for o, n in planes) for planes in boxes)

def within(p, poly, n):
	"""p is inside a convex polygon, seen along its normal, and not just on its edge."""
	return all((b - a).length < 1e-6 or (b - a).normalized().cross(p - a).dot(n) > 0.002 for a, b in zip(poly, poly[1:] + poly[:1]))

def flicker(names):
	faces, boxes = [], []
	for n in names:
		me = OB[n].data
		boxes += boxes_of(OB[n]); at = me.attributes.get('c3_box')
		for p in me.polygons: faces.append((n, at.data[p.index].value if at else p.index, [me.vertices[i].co for i in p.vertices], p.normal.copy(), p.center.copy()))
	found = {}
	for i, (na, ba, va, nn, ca) in enumerate(faces):
		for nb, bb, vb, nm, cb in faces[:i]:
			if nn.dot(nm) < 0.9995 or abs((ca - cb).dot(nn)) > 0.003: continue
			e1 = (va[1] - va[0]).normalized(); e2 = nn.cross(e1)
			box = lambda vs: (min(v.dot(e1) for v in vs), max(v.dot(e1) for v in vs), min(v.dot(e2) for v in vs), max(v.dot(e2) for v in vs))
			a, b = box(va), box(vb); x0, x1, y0, y1 = max(a[0], b[0]), min(a[1], b[1]), max(a[2], b[2]), min(a[3], b[3])
			if x1 - x0 < 0.004 or y1 - y0 < 0.004: continue
			seen = [1 for u, v in product((0.1, 0.3, 0.5, 0.7, 0.9), repeat=2)
				if within(e1 * (x0 + (x1 - x0) * u) + e2 * (y0 + (y1 - y0) * v), va, nn) and within(e1 * (x0 + (x1 - x0) * u) + e2 * (y0 + (y1 - y0) * v), vb, nn) and not buried(e1 * (x0 + (x1 - x0) * u) + e2 * (y0 + (y1 - y0) * v) + nn * (ca.dot(nn) + 0.004), boxes)]
			if seen: found[tuple(sorted(('%s[%d]' % (na, ba), '%s[%d]' % (nb, bb))))] = 1
	return found

def check_flicker():
	found = {}
	for t, l, f in product(('C3_Torso', 'C3_Top_Gloves'), ('C3_Legs', 'C3_Pants_Simple'), ('C3_Feet', 'C3_Boots_Simple')): found.update(flicker(['C3_Head', 'C3_Face', t, l, f]))
	for h, a in product(('C3_Hair_Short_SidePart', 'C3_Hair_Long_Straight'), ('C3_Ears_Human', 'C3_Ears_Elven', 'C3_Ears_Orcish', 'C3_Horns_Dragonling')): found.update(flicker(['C3_Head', 'C3_Face', 'C3_Top_Gloves', h, a]))
	report(not found, 'faces on the same plane: %d %s' % (len(found), '; '.join(' + '.join(k) for k in list(found)[:12])))

# ============================================================ skin between strands of hair
SLIT, RAY_STEP = 1.3, 0.2			# in pixels: narrower skin with hair on both sides is a gap, and how close together the rays are
def check_hair():
	"""Looks at the head from many sides. A thin line of skin with hair on both sides is a gap between two pieces of hair. The
	forehead between the tips of the fringe and the neck under the hair are meant to show."""
	meant = lambda p: p.z < 3.42 or (p.y < -0.30 and abs(p.x) < 0.33)
	from mathutils.bvhtree import BVHTree
	for hair in ('C3_Hair_Short_SidePart', 'C3_Hair_Long_Straight'):
		verts, polys, skin = [], [], []
		for n in ('C3_Head', 'C3_Face', 'C3_Ears_Human', hair):
			me = OB[n].data; k = len(verts); verts += [v.co.copy() for v in me.vertices]
			for p in me.polygons: polys.append([k + i for i in p.vertices]); skin.append(n != hair)
		tree = BVHTree.FromPolygons(verts, polys); bad = {}
		mid = Vector((0, 0.017, 3.45 + 10 / D)); nx, nz = int(34 / RAY_STEP), int(30 / RAY_STEP)
		for angle, up in product(range(0, 360, 30), (0.0, 0.35)):
			a = math.radians(angle); back = Vector((math.sin(a), -math.cos(a), up)).normalized(); x = Vector((0, 0, 1)).cross(back).normalized(); y = back.cross(x)
			seen = []
			for j in range(nz):
				row = []
				for i in range(nx):
					hit = tree.ray_cast(mid + back * 3 + x * ((i - nx / 2) * RAY_STEP / D) + y * ((j - nz / 2) * RAY_STEP / D), -back)
					row.append(None if hit[2] is None else (hit[0] if skin[hit[2]] else False))
				seen.append(row)
			for line in seen + [list(c) for c in zip(*seen)]:
				run = []; before = None
				for h in line:
					if isinstance(h, Vector): run.append(h); continue
					if run and before is False and h is False and len(run) * RAY_STEP < SLIT and not meant(run[len(run) // 2]): bad.setdefault((angle, up), []).append(run[0])
					run = []; before = h
		bad = {k: v for k, v in bad.items() if len(v) * RAY_STEP > SLIT}		# shorter ones are the corners of bigger patches of skin
		report(not bad, 'hair without gaps %-24s %s' % (hair, '; '.join('from %d deg%s: %d, at %s' % (k[0], ' above' if k[1] else '', len(v), tuple(round(c, 2) for c in v[len(v) // 2])) for k, v in bad.items())))

# ============================================================ pictures
DRESSED = ('C3_Top_Gloves', 'C3_Pants_Simple', 'C3_Boots_Simple')
BARE = ('C3_Torso', 'C3_Legs', 'C3_Feet')
def show(clothes=DRESSED, hair='C3_Hair_Short_SidePart', addon='C3_Ears_Human', extra=('C3_Head', 'C3_Face')):
	keep = set(clothes) | {hair, addon} | set(extra)
	for n, o in OB.items(): o.hide_render = n not in keep
def pose(action=None, frame=0):
	arm.animation_data.action = bpy.data.actions[action] if action else None
	if action and arm.animation_data.action.slots: arm.animation_data.action_slot = arm.animation_data.action.slots[0]
	if not action:
		for b in arm.pose.bones: b.matrix_basis.identity()
	scene.frame_set(int(round(frame)))

def setup():
	for c in bpy.data.collections: c.hide_render = False
	w = bpy.data.worlds.new('preview'); scene.world = w; w.use_nodes = True
	bg = w.node_tree.nodes['Background']; bg.inputs[0].default_value = (0.42, 0.47, 0.52, 1); bg.inputs[1].default_value = 0.9
	for e, r in ((2.8, (48, 0, -35)), (0.5, (70, 0, 150))):
		l = bpy.data.lights.new('sun', 'SUN'); l.energy = e; o = bpy.data.objects.new('sun', l); o.rotation_euler = [math.radians(x) for x in r]; scene.collection.objects.link(o)
	cd = bpy.data.cameras.new('preview'); cam = bpy.data.objects.new('preview', cd); scene.collection.objects.link(cam); scene.camera = cam
	cd.type = 'ORTHO'; cd.ortho_scale = 4.7
	scene.render.engine = 'BLENDER_EEVEE'; scene.view_settings.view_transform = 'Standard'
	return cam

def shot(cam, path, angle=30, centre=(0, 0, 2.12), scale=4.7, size=(480, 720), up=0.16):
	r = math.radians(angle); d = Vector((math.sin(r), -math.cos(r), up)).normalized()
	cam.data.type = 'ORTHO'; cam.data.ortho_scale = scale
	cam.location = Vector(centre) + d * 14; cam.rotation_euler = (-d).to_track_quat('-Z', 'Y').to_euler()
	scene.render.resolution_x, scene.render.resolution_y = size; scene.render.filepath = path; bpy.ops.render.render(write_still=True)

def renders(folder, groups):
	os.makedirs(folder, exist_ok=True); cam = setup(); out = lambda n: os.path.join(folder, n + '.png')
	pose()
	if 'body' in groups: render_body(cam, out)
	if 'heads' in groups: render_heads(cam, out)
	if 'poses' in groups: render_poses(cam, out)

def render_body(cam, out):
	for n, a in (('front', 0), ('quarter', 35), ('side', 90), ('back', 180)):
		show(); shot(cam, out('dressed_' + n), a, up=0.12)
		show(BARE); shot(cam, out('bare_' + n), a, up=0.12)
	top, pants, boots = DRESSED; torso, legs, feet = BARE
	for n, c in (('top', (top, legs, feet)), ('pants', (torso, pants, feet)), ('boots', (torso, legs, boots)), ('top_pants', (top, pants, feet))): show(c); shot(cam, out('mix_' + n))

def render_heads(cam, out):
	face = OB['C3_Face'].data; first = face.materials[0]
	heads = dict(centre=(0, 0, 3.75), scale=1.75, size=(480, 480))
	for hair in ('Short_SidePart', 'Long_Straight', None):
		for a in ('Ears_Human', 'Ears_Elven', 'Ears_Orcish', 'Horns_Dragonling'):
			show(hair='C3_Hair_%s' % hair, addon='C3_' + a); shot(cam, out('head_%s_%s' % (hair, a)), 35, **heads)
	show()
	for m in [m for m in bpy.data.materials if m.name.startswith('C3_Face_')]: face.materials[0] = m; shot(cam, out('head_' + m.name[3:]), 0, **heads)
	face.materials[0] = first; show(hair='C3_Hair_Long_Straight'); shot(cam, out('long_back'), 150); shot(cam, out('long_front'), 20)

def render_poses(cam, out):
	show()
	for n, act, t in (('run', 'Run Forward', 0.25), ('sword', 'Attack 1 - Sword', 0.35), ('idle', 'Idle', 0), ('unarmed', 'Idle - Unarmed', 0), ('punch', 'Attack 1 - Unarmed', 0.4), ('death', 'Player Fallen', 0.5)):
		a, b = bpy.data.actions[act].frame_range; pose(act, a + (b - a) * t); hips = arm.pose.bones['Hips'].head
		for v, ang in (('a', 35), ('b', -60)): shot(cam, out('pose_%s_%s' % (n, v)), ang, centre=(hips.x, hips.y, hips.z + 0.1), up=0.6 if n == 'death' else 0.2,
			size=(720, 720) if n == 'death' else (480, 720))
	cam.data.type = 'PERSP'; cam.data.sensor_fit = 'VERTICAL'; cam.data.angle = math.radians(60); cam.data.clip_start = 0.01
	cam.location = (0, 0, 3.8); cam.rotation_euler = (math.radians(90), 0, math.pi)
	show(extra=(), hair=None, addon=None, clothes=(DRESSED[0],)); scene.render.resolution_x, scene.render.resolution_y = 800, 450
	for n, act in (('unarmed', 'Idle - Unarmed -FP'), ('sword', 'Idle - Sword -FP'), ('torch', 'Idle - Torch -FP')):
		pose(act, 0); scene.render.filepath = out('fp_' + n); bpy.ops.render.render(write_still=True)

GROUPS = ('body', 'heads', 'poses')
only = ARGS[ARGS.index('--only') + 1].split(',') if '--only' in ARGS else None
if only is None:
	if '--reference' in ARGS: check_source(ARGS[ARGS.index('--reference') + 1])
	check_meshes(); check_connected(); check_joints(); check_colours(); check_db(); check_flicker(); check_hair()
	print('[C3] RESULT: %s' % ('OK' if not problems else '%d PROBLEM(S)' % len(problems)))
if '--renders' in ARGS: renders(ARGS[ARGS.index('--renders') + 1], only or GROUPS)
