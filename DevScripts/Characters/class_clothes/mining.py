"""
Clothes of the Mining skill. Plain work clothes: cloth in the primary colour, leather in the secondary, and nothing but stitching, patches and belts.
Each look has a top, legs, boots and a hat, in a male (M) and a female (F) cut. See _garments.py.
"""
def new(slot, look, sex, colour):
	p = Part('C3_%s_Mining_%s_%s' % (slot, look, sex), 'C3_%s_Mining_%s_%s' % (slot, look, sex)); CLASS_CLOTHES.append((p, colour)); return p
X = Vector((1, 0, 0)); FRONT, BACK = Vector((0, -1, 0)), Vector((0, 1, 0))

def paint_mining(b, face, i, j, W, H):
	t = b.tag; wall = face in FACES[:4]; side = face in ('left', 'right'); mid = abs(i + 0.5 - W / 2); s = fray(b, face, i, j)
	if t == 'strap': return s * (0.84 if wall and j == H - 1 else 1)
	if t == 'belt' and wall:
		if face == 'front' and mid < 2.5 and (mid > 1.5 or j in (0, H - 1)): return 0.55		# a plain buckle
		return s * (0.82 if j in (0, H - 1) else 1)
	if t == 'rope': return s * (0.72 if (i + j * 2) % 4 == 0 else 1)
	if t.startswith('vest'):
		if not wall: return s
		if face == 'front' and i == 1 and j % 3 != 2: s *= 0.78
		if side and i == W // 2: s *= 0.84
		if t == 'vest_hem' and j >= H - 2: s *= 0.80 if j == H - 1 else (0.78 if i % 3 != 2 else 1)
		return s
	if t == 'pad': return s * (0.78 if wall and j == H - 1 else 0.82 if wall and j == H - 3 and i % 3 != 2 else 1)
	if t == 'sleeve_roll' and wall: return s * (0.84 if j == H - 1 or (j + i // 5) % 3 == 1 else 1)
	if t == 'short_sleeve' and wall: return s * (0.82 if j == H - 1 else 0.8 if j == H - 3 and i % 3 != 2 else 0.88 if (i + j // 3) % 6 == 0 and j > 2 else 1)
	if t in ('skirt', 'skirt_hem') and wall:
		run = (i + int(b.c.x * D)) % 7
		if run == 0 or (run == 3 and t == 'skirt_hem'): s *= 0.86									# pleats
		if t == 'skirt_hem': s *= 0.80 if j == H - 1 else (0.80 if j == H - 3 and i % 3 != 2 else 1)
		return s
	if t == 'skirt_band' and wall: return s * (0.8 if j == H - 1 else 1)
	if t == 'trouser_roll' and wall: return s * (0.82 if j in (H - 1, 2) else 1)
	if t in ('neckline', 'neck_edge'): return s * (0.82 if wall and j == H - 1 else 1)
	if t == 'bare_calf': return 1.0
	if t.startswith('hat_'): return paint_hat(b, face, i, j, W, H, s)
	return shade(b, face, i, j, W, H)

def paint_plain_legs(b, face, i, j, W, H):
	if b.tag == 'trouser_low' and face == 'front' and 1 <= j <= 7: return fray(b, face, i, j)
	return paint_mining(b, face, i, j, W, H)

def paint_shoe(b, face, i, j, W, H):
	if b.tag == 'boot_front' and face == 'top': return 0.8 if j == H - 2 else 1.0		# one fold instead of laces
	return paint_mining(b, face, i, j, W, H)

def paint_hat(b, face, i, j, W, H, s):
	t = b.tag; wall = face in FACES[:4]; mid = abs(i + 0.5 - W / 2)
	if t == 'hat_band' and wall: return s * (0.80 if j == H - 1 else 0.80 if j == 0 else 0.9 if (i * 2 + j) % 9 == 0 else 1)
	if t == 'hat_cap':																	# four pieces of leather sewn together
		return s * (0.74 if (face in ('front', 'back', 'top') and abs(b.c.x) < 1e-3 and mid < 1) or (face == 'left' and i == W // 2) else 1)
	if t == 'hat_brim': return s * (0.82 if j == H - 1 else 1)
	return s

# ============================================================ the looks
for SEX, F in (('M', False), ('F', True)):
	# -------------------------------- Vest: an open leather vest and a wide belt over a shirt
	p = new('Top', 'Vest', SEX, 'Primary'); p.shade = paint_mining
	cloth, t1, t2 = shirt(p, F, (hang(2.20, 21.0, 13.4, 0.004), hang(1.95, 23.8, 15.2, 0.006)))
	arms(p, F, t1, t2, 'rolled')
	end = 2.16 if F else 2.06; o = (5.6, 5.0, 3.6, 2.6, 2.4, 3.4) if F else (6.0, 5.6, 4.6, 4.0, 3.8, 4.6)
	yoke = Ring(3.338, 14.0, 13.6, 'UpperTorso', y=0.008 + 0.4 * P); top_ = Ring(3.250, t1.w + 2.0, t1.d + 3.2, SHOULDER, y=0.5 * P)		# deeper at the back, where the shoulders push the shirt
	rows = []
	for ring, x in zip([yoke, top_, cloth.ring(2.92, 2.4), cloth.ring(2.72, 2.4), cloth.ring(2.47, 2.4), cloth.ring(end, 2.6)], o):
		near = Cloth(Ring(ring.z + 0.001, ring.w, ring.d, ring.weights, y=ring.y), Ring(ring.z - 0.001, ring.w, ring.d, ring.weights, y=ring.y))
		rows.append({(-1, -1): near.at(x, ring.z), (1, -1): (ring.corner(1, -1), ring.weights_at(1)), (-1, 1): near.at(0, ring.z, back=True), (1, 1): (ring.corner(1, 1), ring.weights_at(1))})
	for n, tag in enumerate(('vest_shoulder', 'vest', 'vest', 'vest_waist', 'vest_hem')):
		patch = ('right',) + (('top',) if n == 0 else ()) + (('bottom',) if n == 4 else ())
		p.join(tag, rows[n], rows[n + 1], ch=SECONDARY, patch=patch, skip=tuple(k for k in ENDS if k not in patch))
	belt(p, 'belt', cloth, 2.53, 2.40, 3.8)

	p = new('Legs', 'Vest', SEX, 'Pants'); p.shade = paint_plain_legs
	if F: trousers(p, 0.8, ('trouser_low', 'trouser_low'), [shin(0.78, 9.6)])
	else: trousers(p, 1.5, ('trouser_low', 'trouser_low', 'trouser_end'), [shin(0.78, 10.8), shin(0.42, 10.0)])

	p = new('Boots', 'Vest', SEX, 'Boots'); p.shade = paint_mining
	e = 1.6 if F else 2.1; k = 0.5 if F else 0; z = 1.02 if F else 0.94
	footwear(p, e, ('roll_top', 'roll', 'roll_under', 'shaft', 'shaft_low'), [shin(z, 12.2 - k), shin(z - 0.005, 13.4 - k), shin(z - 0.15, 13.0 - k), shin(z - 0.155, 12.0 - k), shin(0.30, 10.6 - k)])

	p = new('Hat', 'Vest', SEX, 'Secondary'); p.shade = paint_mining			# a round leather cap
	skull(p, ('hat_cap', 'hat_cap', 'hat_cap'), (HEAD[0].grown(1.6, 3.4), HEAD[1].grown(2.6, 2.8), HEAD[2].grown(2.9).but(z=19.4, zb=19.4), HEAD[2].grown(2.9).but(z=18.0, zb=17.0)), ch=SECONDARY, bottom='skip')
	band = HEAD[2].but(z=18.0, zb=17.0)
	skull(p, ('hat_step', 'hat_band'), (band.grown(2.9), band.grown(3.6).but(z=17.7, zb=16.7), HEAD[2].grown(3.5).but(z=15.9, zb=14.4)), ch=SECONDARY, top='skip', bottom='patch')
	if not F: p.add('hat_brim', 'Neck', (15, 3.4, 1.2), (0, HEAD_FRONT - 4.6 * P, HEAD_Z + 16.6 * P), ch=SECONDARY, patch=('back',))
	p.hairline = HEAD_Z + 15.8 * P

	# -------------------------------- Hauler: a collarless shirt, a leather shoulder with a strap, and a rope for a belt
	p = new('Top', 'Hauler', SEX, 'Primary'); p.shade = paint_mining
	cloth, t1, t2 = shirt(p, F, (hang(2.20, 21.4, 13.6, 0.004), hang(1.92, 24.0, 15.4, 0.006)), collar=False)
	arms(p, F, t1, t2, 'short')
	p.along('pad', 'UpperArm.L', (10.8, 11.4), -0.5, 5.4, end=(11.4, 12.0), weights={'UpperArm.L': 0.8, 'Shoulder.L': 0.2}, ch=SECONDARY)
	a, b_ = shoulder(cloth.rings, 7.9), shoulder(cloth.rings, 7.9, True); tilt = Vector((.75, 0, -.63)); r = -cloth.ring(2.52).w / 2 + 1.5
	strap(p, 'strap', [cloth.at(r, 2.52) + (tilt, FRONT), cloth.at(-3.2, 2.72) + (tilt, FRONT), cloth.at(3.0, 2.97) + (tilt, FRONT), a + (Vector((.85, 0, -.5)), Vector((.3, -.7, .6))),
		b_ + (Vector((.85, 0, -.5)), Vector((.3, .7, .6))), cloth.at(3.0, 2.97, back=True) + (tilt, BACK), cloth.at(-3.2, 2.72, back=True) + (tilt, BACK), cloth.at(r, 2.52, back=True) + (tilt, BACK)], 3.0, both=False)
	belt(p, 'rope', cloth, 2.51, 2.43, 1.8)
	c, w_ = cloth.at(3.4, 2.34, 1.0); p.add('rope', w_, (1.8, 1.8, 6.5), c, ch=SECONDARY)

	p = new('Legs', 'Hauler', SEX, 'Pants'); p.shade = paint_plain_legs
	trousers(p, 0.8 if F else 1.5, ('trouser_low', 'roll_top', 'trouser_roll', 'roll_under', 'bare_calf'), [shin(0.84, 9.8 if F else 10.6), shin(0.835, 10.6 if F else 11.4), shin(0.70, 10.4 if F else 11.2), shin(0.695, 8.9)], low_ch=[None] * 4 + [SKIN], tight=F)
	if F: skirt(p, 1.42)

	p = new('Boots', 'Hauler', SEX, 'Boots'); p.shade = paint_shoe
	footwear(p, 1.5 if F else 1.9, ('shaft_low',), [shin(0.37, 10.2 - k)])

	p = new('Hat', 'Hauler', SEX, 'Primary'); p.shade = paint_mining			# a headband that leaves the hair free
	a, b_ = HEAD[2].but(z=18.4, zb=17.6).grown(2.9), HEAD[2].but(z=15.4, zb=14.2).grown(2.9)
	# its edges slope down to the head, so it isn't a brim without hair under it
	skull(p, ('hat_roll', 'hat_band', 'hat_roll'), (HEAD[2].but(z=19.8, zb=19.0).grown(-0.4), a, b_, HEAD[2].but(z=14.4, zb=13.0).grown(-0.1)), top='patch', bottom='patch')
	p.add('hat_knot', 'Neck', (3.4, 2.2, 3), (0, HEAD_Y + 13.6 * P, HEAD_Z + 15.8 * P))
	p.add('hat_tail', 'Neck', (2.4, 1.2, 6 if F else 4), (1.5 * P, HEAD_Y + 14.2 * P, HEAD_Z + (12.0 if F else 13.0) * P), low=(3.0, 0.9), both=True)
	p.hairline = HEAD_Z + 40 * P														# over every hair: it flattens nothing
