"""
Character models: give every unweighted vertex the weights of its nearest weighted vertex, in place.

	"C:\\Program Files\\Blender Foundation\\Blender 5.1\\blender.exe" -b Assets/BlenderFiles/Characters.blend --python DevScripts/Characters/fill_unweighted.py

Use it after adding geometry by hand (new vertices start without weights, so in the game they would stay behind when
the bones move). For each mesh parented to the armature, each unweighted vertex copies the weights of the closest
weighted vertex it is connected to through the mesh edges (so an ear takes its weights from the ear, not from a nearby
part of another island); a vertex on an island with no weights at all falls back to the nearest weighted vertex in space.
Geometry, UVs and existing weights are not touched. Close the file in Blender first: this script saves it.
"""
import bpy, heapq

def weights_of(ob):
	names = {g.index: g.name for g in ob.vertex_groups}
	return [{names[g.group]: g.weight for g in v.groups if g.weight > 0} for v in ob.data.vertices]

total = 0
for ob in bpy.data.objects:
	if ob.type != 'MESH' or ob.parent is None or ob.parent.type != 'ARMATURE': continue
	me = ob.data
	ws = weights_of(ob)
	todo = [i for i, w in enumerate(ws) if not w]
	if not todo:
		print('[C2] %-24s no unweighted vertices' % ob.name); continue
	# multi-source Dijkstra from every weighted vertex along the edges: each vertex learns its closest weighted source
	adj = [[] for _ in me.vertices]
	for e in me.edges:
		a, b = e.vertices
		d = (me.vertices[a].co - me.vertices[b].co).length
		adj[a].append((b, d)); adj[b].append((a, d))
	dist = [float('inf')] * len(me.vertices); src = [None] * len(me.vertices)
	heap = []
	for i, w in enumerate(ws):
		if w: dist[i] = 0.0; src[i] = i; heap.append((0.0, i))
	heapq.heapify(heap)
	while heap:
		d, i = heapq.heappop(heap)
		if d > dist[i]: continue
		for j, l in adj[i]:
			if d + l < dist[j]:
				dist[j] = d + l; src[j] = src[i]; heapq.heappush(heap, (d + l, j))
	weighted = [i for i, w in enumerate(ws) if w]
	via_space = 0
	for i in todo:
		s = src[i]
		if s is None:			# island with no weights: nearest weighted vertex in space
			co = me.vertices[i].co
			s = min(weighted, key=lambda j: (me.vertices[j].co - co).length_squared); via_space += 1
		for bone, wt in ws[s].items():
			g = ob.vertex_groups.get(bone) or ob.vertex_groups.new(name=bone)
			g.add([i], wt, 'REPLACE')
	total += len(todo)
	after = sum(1 for w in weights_of(ob) if not w)
	print('[C2] %-24s weighted %d vertices (%d through the mesh, %d by distance); still unweighted: %d'
		% (ob.name, len(todo), len(todo) - via_space, via_space, after))

bpy.context.preferences.filepaths.save_version = 0		# no .blend1 backups inside Assets/
bpy.ops.wm.save_mainfile()
print('[C2] done: %d vertices weighted; saved %s' % (total, bpy.data.filepath))
