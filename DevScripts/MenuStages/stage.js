/*
Builds the blocks of a menu stage from its JSON (Assets/Resources/UI/Stages/). Nothing here draws anything.
The Client builds the same stages in C#, so both must give the same blocks: whole numbers are 32 bits, the other ones are doubles, and only
+ - * / and floor are used on them. Change both together.

Coordinates are blocks: whole numbers at the center of the block. x and z go from 0 to size * 16 - 1, and y from 0 to HEIGHT - 1.
The order is terrain, liquid, ceiling, structures, blocks and grass, so what comes later is placed over what was there.
*/
const CHUNK = 16;
const HEIGHT = 64;			// Stages are low. The chunks of the game have 256

// From 0 to 1, always the same for the same column and seed
function hash2(x, z, seed){
	let h = (Math.imul(x, 374761393) + Math.imul(z, 668265263) + Math.imul(seed, 1274126177)) | 0;
	h = Math.imul(h ^ (h >>> 13), 1274126177);
	return ((h ^ (h >>> 16)) >>> 0) / 4294967296;
}

// Smooth noise from 0 to 1. scale is the distance between its points, in blocks
function noise2(x, z, scale, seed){
	const fx = x / scale, fz = z / scale;
	const x0 = Math.floor(fx), z0 = Math.floor(fz);
	const tx = smooth(fx - x0), tz = smooth(fz - z0);
	const a = hash2(x0, z0, seed), b = hash2(x0 + 1, z0, seed);
	const c = hash2(x0, z0 + 1, seed), d = hash2(x0 + 1, z0 + 1, seed);
	const near = a + (b - a) * tx, far = c + (d - c) * tx;
	return near + (far - near) * tz;
}

function smooth(t){
	return t * t * (3 - 2 * t);
}

function clamp01(t){
	return t < 0 ? 0 : t > 1 ? 1 : t;
}

class Stage{
	constructor(json, voxels, structures){
		this.json = json;
		this.voxels = voxels;
		this.structures = structures;
		this.sizeX = (json.size ? json.size[0] : 1) * CHUNK;
		this.sizeZ = (json.size ? json.size[1] : 1) * CHUNK;
		this.names = ["BASE_Air"];
		this.codes = {"BASE_Air": 0};
		this.blocks = new Uint16Array(this.sizeX * this.sizeZ * HEIGHT);
		this.states = new Uint8Array(this.blocks.length);
		this.ground = new Int16Array(this.sizeX * this.sizeZ).fill(-1);
		this.grass = [];

		if(json.terrain) this.buildTerrain(json.terrain);
		if(json.liquid) this.buildLiquid(json.liquid);
		if(json.ceiling) this.buildCeiling(json.ceiling);
		for(const s of json.structures || []) this.placeStructure(s);
		for(const b of json.blocks || []) this.placeBox(b);
		if(json.grass) this.growGrass(json.grass);
	}

	code(name){
		if(!(name in this.voxels)) throw new Error("Unknown voxel " + name);
		if(!(name in this.codes)){
			this.codes[name] = this.names.length;
			this.names.push(name);
		}
		return this.codes[name];
	}

	inside(x, y, z){
		return x >= 0 && x < this.sizeX && z >= 0 && z < this.sizeZ && y >= 0 && y < HEIGHT;
	}

	index(x, y, z){
		return (x * this.sizeZ + z) * HEIGHT + y;
	}

	get(x, y, z){
		return this.inside(x, y, z) ? this.blocks[this.index(x, y, z)] : 0;
	}

	set(x, y, z, code, state){
		if(!this.inside(x, y, z)) return;
		this.blocks[this.index(x, y, z)] = code;
		this.states[this.index(x, y, z)] = state || 0;
	}

	// Height of the top block of a column, for the ground and, upside down, for the ceiling
	surface(t, x, z, down){
		let h = t.height;

		if(t.roughness) h += (noise2(x, z, t.roughness.scale, t.seed) * 2 - 1) * t.roughness.height;

		for(const hill of t.hills || []){
			const dx = (x - hill.at[0]) / hill.radius, dz = (z - hill.at[1]) / hill.radius;
			const d = dx * dx + dz * dz;
			if(d < 1) h += (down ? -1 : 1) * hill.height * (1 - d) * (1 - d);
		}

		// The rim rises towards the left, right and far edges, but not towards the camera's
		if(t.rim){
			const edge = Math.min(x, this.sizeX - 1 - x, this.sizeZ - 1 - z);
			if(edge < t.rim.width) h += (down ? -1 : 1) * t.rim.height * smooth(1 - edge / t.rim.width);
		}

		for(const flat of t.flats || []){
			const dx = (x - flat.at[0]) / flat.radius, dz = (z - flat.at[1]) / flat.radius;
			const d = dx * dx + dz * dz;		// 1 at the end of the flat ground, and 4 where it has blended with the rest
			h += (flat.height - h) * (1 - smooth(clamp01((d - 1) / 3)));
		}

		return Math.floor(h + 0.5);
	}

	// Name of the block at a depth under the surface
	layerAt(t, depth){
		for(const layer of t.layers){
			if(layer.depth === undefined || depth < layer.depth) return layer.voxel;
			depth -= layer.depth;
		}
		return t.layers[t.layers.length - 1].voxel;
	}

	// The first patch of a column, which takes the place of the first layer
	patchAt(t, x, z){
		const patches = t.patches || [];
		for(let i = 0; i < patches.length; i++)
			if(noise2(x, z, patches[i].scale, t.seed + 101 * (i + 1)) < patches[i].amount) return patches[i].voxel;
		return null;
	}

	buildTerrain(t){
		for(let x = 0; x < this.sizeX; x++){
			for(let z = 0; z < this.sizeZ; z++){
				const top = Math.max(0, Math.min(HEIGHT - 1, this.surface(t, x, z, false)));
				const patch = this.patchAt(t, x, z);
				for(let y = top; y >= 0; y--){
					const depth = top - y;
					const first = t.layers[0].depth === undefined || depth < t.layers[0].depth;
					this.set(x, y, z, this.code(patch && first ? patch : this.layerAt(t, depth)));
				}
				// Bands follow heights instead of the ground. The top block is never part of one
				for(const band of t.bands || [])
					for(let y = Math.max(0, band.bottom); y <= Math.min(band.top, top - 1); y++) this.set(x, y, z, this.code(band.voxel));
				this.ground[x * this.sizeZ + z] = top;
			}
		}
	}

	buildLiquid(l){
		const liquid = this.code(l.voxel);
		const wet = (x, z) => x >= 0 && z >= 0 && x < this.sizeX && z < this.sizeZ && this.ground[x * this.sizeZ + z] < l.level;

		for(let x = 0; x < this.sizeX; x++){
			for(let z = 0; z < this.sizeZ; z++){
				const top = this.ground[x * this.sizeZ + z];

				if(l.shore && top <= l.level + l.shore.above){
					// Blocks to the liquid. The width changes along the shore, so its edge looks natural
					const width = l.shore.width * (0.5 + noise2(x, z, 3, 77));
					const reach = Math.ceil(width);
					let near = wet(x, z);
					for(let dx = -reach; dx <= reach && !near; dx++)
						for(let dz = -reach; dz <= reach && !near; dz++)
							near = dx * dx + dz * dz <= width * width && wet(x + dx, z + dz);
					if(near)
						for(let y = top; y > top - 3; y--) if(y >= 0) this.set(x, y, z, this.code(l.shore.voxel));
				}

				for(let y = top + 1; y <= l.level; y++) this.set(x, y, z, liquid);
				if(l.cover && top < l.level && noise2(x, z, l.cover.scale, 78) < l.cover.amount) this.set(x, l.level, z, this.code(l.cover.voxel));
			}
		}
	}

	buildCeiling(t){
		for(let x = 0; x < this.sizeX; x++){
			for(let z = 0; z < this.sizeZ; z++){
				const bottom = this.surface(t, x, z, true);
				const patch = this.patchAt(t, x, z);
				for(let y = Math.max(0, bottom); y <= t.top; y++){
					if(this.get(x, y, z)) continue;
					const depth = y - bottom;
					const first = t.layers[0].depth === undefined || depth < t.layers[0].depth;
					this.set(x, y, z, this.code(patch && first ? patch : this.layerAt(t, depth)));
				}
			}
		}
	}

	/*
	A structure of the world. Its pivot (the trunk of a tree) goes at "at". With no y it stands on the ground.
	What it can replace is what its file says: trees only air, and veins only their rocks. Bones replace anything
	*/
	placeStructure(p){
		const s = this.structures[p.name];
		if(!s) throw new Error("Unknown structure " + p.name);

		const rotation = p.rotation || 0;
		const pivoted = s.offsetX !== 0 || s.offsetZ !== 0;
		const sizeX = rotation & 1 ? s.sizeZ : s.sizeX, sizeZ = rotation & 1 ? s.sizeX : s.sizeZ;
		const pivot = !pivoted ? [0, 0] : [
			[s.offsetX, s.offsetZ], [s.sizeZ - 1 - s.offsetZ, s.offsetX],
			[s.sizeX - 1 - s.offsetX, s.sizeZ - 1 - s.offsetZ], [s.offsetZ, s.sizeX - 1 - s.offsetX]
		][rotation];
		const px = p.at[0], pz = p.at[p.at.length - 1];
		if(!this.inside(px, 0, pz)) throw new Error(p.name + " is outside of the stage");
		const py = p.at.length === 3 ? p.at[1] : this.ground[px * this.sizeZ + pz] + 1 + (p.raise || 0);

		for(let x = 0; x < sizeX; x++){
			for(let z = 0; z < sizeZ; z++){
				const sx = [x, z, s.sizeX - 1 - x, s.sizeX - 1 - z][rotation];
				const sz = [z, s.sizeZ - 1 - x, s.sizeZ - 1 - z, x][rotation];
				for(let y = 0; y < s.sizeY; y++){
					const i = (sx * s.sizeY + y) * s.sizeZ + sz;
					const name = s.palette[s.blocks[i]];
					if(name === "BASE_Air") continue;

					const wx = px - pivot[0] + x, wy = py + y, wz = pz - pivot[1] + z;
					const old = this.names[this.get(wx, wy, wz)];
					if(s.type === 1 && old !== "BASE_Air") continue;
					if(s.type === 2 && !s.overwriteBlocks.includes(old)) continue;

					let state = s.states[i];
					if(this.voxels[name].needsRotation && rotation & 1){		// Same as BlockAxis.Turn
						const axis = (state >> 1) & 3;
						if(axis === 1 || axis === 2) state = (state & ~6) | ((3 - axis) << 1);
					}
					this.set(wx, wy, wz, this.code(name), state);
				}
			}
		}
	}

	placeBox(b){
		const code = this.code(b.voxel);
		for(let x = Math.min(b.from[0], b.to[0]); x <= Math.max(b.from[0], b.to[0]); x++)
			for(let y = Math.min(b.from[1], b.to[1]); y <= Math.max(b.from[1], b.to[1]); y++)
				for(let z = Math.min(b.from[2], b.to[2]); z <= Math.max(b.from[2], b.to[2]); z++)
					this.set(x, y, z, code, b.state);
	}

	growGrass(g){
		const [ax, , az] = this.json.actor, clear = g.clear || 0;
		for(let x = 0; x < this.sizeX; x++){
			for(let z = 0; z < this.sizeZ; z++){
				const y = this.ground[x * this.sizeZ + z];
				if(!g.on.includes(this.names[this.get(x, y, z)]) || this.get(x, y + 1, z) !== 0) continue;
				if((x - ax) * (x - ax) + (z - az) * (z - az) < clear * clear) continue;
				if(hash2(x, z, 9001) >= g.density) continue;
				this.grass.push([x, y + 1, z]);
			}
		}
	}
}
