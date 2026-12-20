/*
Exact copy of the game's SpawnRegions (Assets/Scripts/AI/Spawning/SpawnRegions.cs): which spawn table each region of a layer takes
	KEEP IN STEP: any change to SpawnRegions.cs (hash, octaves, sampling point, selection) must be made here too, or the noise map lies
	Integer math uses Math.imul and >>> 0 like C#'s uint, and every float step goes through Math.fround like C#'s float,
	so noise values match the game bit for bit
*/
const f = Math.fround;

const SECOND_OCTAVE_WEIGHT = f(0.35);
const SECOND_OCTAVE_FREQUENCY = f(2.7);
const AXIS_DANGER = 0;
const AXIS_WILDNESS = 1;

// Enum orders of SpawnCategory and ChunkDepthID
export const CATEGORIES = ["HOSTILE", "PASSIVE", "AMBIENT", "AQUATIC"];
export const LAYERS = ["CORE", "HELL", "UNDERGROUND", "SURFACE"];
// Chunk.chunkWidth
const CHUNK_WIDTH = 16;

function rotl(h, bits){
	return ((h << bits) | (h >>> (32 - bits))) >>> 0;
}

function lattice(seed, x, z, channel){
	let h = Math.imul(seed, 0x9E3779B1) >>> 0;
	h = (h ^ (Math.imul(x, 0x85EBCA77) >>> 0)) >>> 0;
	h = rotl(h, 13);
	h = (h ^ (Math.imul(z, 0xC2B2AE3D) >>> 0)) >>> 0;
	h = rotl(h, 17);
	h = (h ^ (Math.imul(channel, 0x27D4EB2F) >>> 0)) >>> 0;
	h = (h ^ (h >>> 16)) >>> 0;
	h = Math.imul(h, 0x7FEB352D) >>> 0;
	h = (h ^ (h >>> 15)) >>> 0;
	h = Math.imul(h, 0x846CA68B) >>> 0;
	h = (h ^ (h >>> 16)) >>> 0;

	return f(f(h & 0xFFFFFF) / f(0xFFFFFF));
}

function smooth(t){
	return f(f(t * t) * f(f(3) - f(f(2) * t)));
}

function valueNoise(seed, x, z, channel){
	const x0 = Math.floor(x) | 0;
	const z0 = Math.floor(z) | 0;
	const tx = smooth(f(x - x0));
	const tz = smooth(f(z - z0));
	const a = lattice(seed, x0, z0, channel);
	const b = lattice(seed, x0 + 1, z0, channel);
	const c = lattice(seed, x0, z0 + 1, channel);
	const d = lattice(seed, x0 + 1, z0 + 1, channel);
	const bottom = f(a + f(f(b - a) * tx));
	const top = f(c + f(f(d - c) * tx));

	return f(bottom + f(f(top - bottom) * tz));
}

function sample(seed, x, z, category, axis){
	const channel = category * 2 + axis;
	let value = valueNoise(seed, x, z, channel * 2);
	value = f(value + f(SECOND_OCTAVE_WEIGHT * valueNoise(seed, f(x * SECOND_OCTAVE_FREQUENCY), f(z * SECOND_OCTAVE_FREQUENCY), channel * 2 + 1)));

	return f(value / f(f(1) + SECOND_OCTAVE_WEIGHT));
}

// The noise values of a region (SpawnRegions.GetNoise). noiseScale: the category's, from SPAWNING.json
export function getNoise(seed, categoryIndex, noiseScale, regionX, regionZ){
	const scale = f(noiseScale);
	const px = f(f(regionX + 0.5) / scale);
	const pz = f(f(regionZ + 0.5) / scale);

	return {
		danger: sample(seed | 0, px, pz, categoryIndex, AXIS_DANGER),
		wildness: sample(seed | 0, px, pz, categoryIndex, AXIS_WILDNESS)
	};
}

// SpawnNoiseBox: the top of a range is inclusive at 1
function inRange(range, value){
	return value >= f(range[0]) && (value < f(range[1]) || (f(range[1]) >= 1 && value <= 1));
}

function outside(range, value){
	if(value < f(range[0]))
		return f(f(range[0]) - value);
	if(value > f(range[1]))
		return f(value - f(range[1]));
	return 0;
}

function validRange(range){
	return Array.isArray(range) && range.length === 2 && typeof range[0] === "number" && typeof range[1] === "number";
}

/*
The table picked for noise values (SpawnRegions.Select): the highest priority box holding them, else the nearest box
	candidates: the tables of one layer and category, in SPAWN_TABLE_LIST.txt order. Returns {table, inside} or null
*/
export function select(candidates, danger, wildness){
	let best = null;
	let nearest = null;
	let bestPriority = -Infinity;
	let nearestDistance = Infinity;

	for(const table of candidates){
		for(const box of Array.isArray(table.noise) ? table.noise : []){
			if(!box || !validRange(box.danger) || !validRange(box.wildness))
				continue;

			if(inRange(box.danger, danger) && inRange(box.wildness, wildness)){
				const priority = typeof box.priority === "number" ? box.priority : 0;
				if(priority > bestPriority){
					bestPriority = priority;
					best = table;
				}
			}
			else if(best === null){
				const dx = outside(box.danger, danger);
				const dy = outside(box.wildness, wildness);
				const distance = f(f(dx * dx) + f(dy * dy));

				if(distance < nearestDistance){
					nearestDistance = distance;
					nearest = table;
				}
			}
		}
	}

	if(best)
		return {table: best, inside: true};
	return nearest ? {table: nearest, inside: false} : null;
}

// Blocks per side of a region (SpawningConfig.GetRegionBlocks)
export function regionBlocks(config){
	return (config && typeof config.regionChunks === "number" ? config.regionChunks : 32) * CHUNK_WIDTH;
}

// The category's noiseScale in SPAWNING.json, or null when the category isn't configured (then nothing spawns in it)
export function noiseScaleOf(config, category){
	const entry = (config && Array.isArray(config.categories) ? config.categories : []).find(c => c && c.name === category);
	return entry && typeof entry.noiseScale === "number" ? entry.noiseScale : null;
}
