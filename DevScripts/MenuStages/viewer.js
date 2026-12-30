/*
Draws the menu stages and the Main Menu designs over them. See pack_menu_stages.py
Unity's axes are left-handed and three.js' are right-handed, so z is negated everywhere something is drawn
*/

// What the page is showing. Kept in the address after the #, so a view can be opened directly
const state = {title: "menu", menu: "bookmarks", theme: "wood", stage: Object.keys(DATA.stages).includes("BASE_Menu_Plains") ? "BASE_Menu_Plains" : Object.keys(DATA.stages)[0],
	language: "en", shape: "16:9", character: "last", ui: "on", hover: ""};		// hover: number of the option drawn as if the cursor was on it
for(const pair of location.hash.slice(1).split("&")){
	const [key, value] = pair.split("=");
	if(key in state && value) state[key] = decodeURIComponent(value);
}
const still = new URLSearchParams(location.hash.slice(1)).has("still") || matchMedia("(prefers-reduced-motion: reduce)").matches;

const BIOME_NAMES = {		// The names that aren't in the game's texts yet. Missing ones use the biome's English name
	"BASE_Plains": {"pt-BR": "Planícies", "es": "Llanuras", "de": "Ebene", "pl": "Równiny"},
	"BASE_Snowy_Forest": {"pt-BR": "Floresta Nevada", "es": "Bosque Nevado", "de": "Verschneiter Wald", "pl": "Zaśnieżony Las"},
	"BASE_Caverns": {"pt-BR": "Cavernas", "es": "Cavernas", "de": "Höhlen", "pl": "Jaskinie"},
	"BASE_Hell_Plains": {"pt-BR": "Planícies Infernais", "es": "Llanuras Infernales", "de": "Höllenebene", "pl": "Piekielne Równiny"}
};
const CHARACTER_NAME = "Rowena";

// Colors of the character: the defaults of character creation (CharacterLook) on a Human
const SKIN = [0.79, 0.59, 0.50], HAIR = [0.54, 0.37, 0.2];
const LOOKS = {
	C3_Skin: [SKIN, SKIN, SKIN],
	C3_Top_Gloves: [SKIN, [0.57, 0.55, 0.275], [0.761, 0.54, 0.286]],
	C3_Pants_Simple: [SKIN, [0.447, 0.49, 0.37], [0.588, 0.43, 0.2]],
	C3_Boots_Simple: [SKIN, [0.478, 0.26, 0.14], [0.388, 0.353, 0.333]],
	C3_Hair_Short_SidePart: [SKIN, HAIR, HAIR],
	face: {skin: SKIN, eyes: [0.7, 0.42, 0.114], second: [0.62, 0.34, 0.28], hair: HAIR}
};

const screenBox = document.getElementById("screen");
const ui = document.getElementById("ui");
const images = {};


// ---- Pictures ----

function loadImage(uri){
	return new Promise((done, fail) => {
		const image = new Image();
		image.onload = () => done(image);
		image.onerror = fail;
		image.src = uri;
	});
}

async function loadPictures(){
	const wanted = {};
	for(const name in DATA.tiles) wanted["tile:" + name] = DATA.tiles[name];
	for(const name in DATA.masks) wanted["mask:" + name] = DATA.masks[name];
	for(const theme in DATA.themes)
		for(const art in DATA.themes[theme].art) wanted[theme + ":" + art] = DATA.themes[theme].art[art];
	await Promise.all(Object.keys(wanted).map(async key => { images[key] = await loadImage(wanted[key]); }));
	await Promise.all([document.fonts.load("40px 'Game Title'"), document.fonts.load("40px 'Game Body'")]);
}

function art(name){
	return images[state.theme + ":" + name] || images["wood:" + name];
}

function color(name){
	return DATA.themes[state.theme].colors[name] || DATA.themes.wood.colors[name];
}

function pixelTexture(source){
	const texture = new THREE.Texture(source);
	texture.magFilter = THREE.NearestFilter;
	texture.minFilter = THREE.LinearMipmapLinearFilter;
	texture.anisotropy = 8;
	texture.encoding = THREE.sRGBEncoding;
	texture.needsUpdate = true;
	return texture;
}


// ---- Blocks to meshes ----

// Each face: its normal, and its corners from the bottom left one, as seen from outside with +x at the right and +z away from the camera
const FACES = [
	{n: [0, 1, 0], c: [[0,1,0],[1,1,0],[1,1,1],[0,1,1]], tile: "tileTop"},
	{n: [0,-1, 0], c: [[0,0,1],[1,0,1],[1,0,0],[0,0,0]], tile: "tileBottom"},
	{n: [0, 0,-1], c: [[0,0,0],[1,0,0],[1,1,0],[0,1,0]], tile: "tileSide"},
	{n: [0, 0, 1], c: [[1,0,1],[0,0,1],[0,1,1],[1,1,1]], tile: "tileSide"},
	{n: [-1,0, 0], c: [[0,0,1],[0,0,0],[0,1,0],[0,1,1]], tile: "tileSide"},
	{n: [1, 0, 0], c: [[1,0,0],[1,0,1],[1,1,1],[1,1,0]], tile: "tileSide"}
];
const UVS = [[0, 0], [1, 0], [1, 1], [0, 1]];
const AO = [0.42, 0.62, 0.82, 1];		// From a corner between three blocks to an open one

class Batch{
	constructor(){ this.position = []; this.normal = []; this.uv = []; this.shade = []; this.glow = []; this.index = []; }

	quad(corners, normal, uvs, shades, glow){
		const first = this.position.length / 3;
		for(let i = 0; i < 4; i++){
			this.position.push(corners[i][0], corners[i][1], -corners[i][2]);
			this.normal.push(normal[0], normal[1], -normal[2]);
			this.uv.push(uvs[i][0], uvs[i][1]);
			this.shade.push(...(Array.isArray(shades[i]) ? shades[i] : [shades[i], shades[i], shades[i]]));
			this.glow.push(glow);
		}
		// The diagonal goes between the most even corners, or the shades show it
		if(!Array.isArray(shades[0]) && shades[0] + shades[2] < shades[1] + shades[3]) this.index.push(first + 1, first + 2, first + 3, first + 1, first + 3, first);
		else this.index.push(first, first + 1, first + 2, first, first + 2, first + 3);
	}

	geometry(){
		const g = new THREE.BufferGeometry();
		g.setAttribute("position", new THREE.Float32BufferAttribute(this.position, 3));
		g.setAttribute("normal", new THREE.Float32BufferAttribute(this.normal, 3));
		g.setAttribute("uv", new THREE.Float32BufferAttribute(this.uv, 2));
		g.setAttribute("color", new THREE.Float32BufferAttribute(this.shade, 3));
		g.setAttribute("glow", new THREE.Float32BufferAttribute(this.glow, 1));
		g.setIndex(this.index);
		return g;
	}
}

// Light of blocks like lava, from 0 to 15, losing one level for each block of air
function spreadLight(stage, info){
	const levels = new Uint8Array(stage.blocks.length);
	let front = [];
	for(let i = 0; i < stage.blocks.length; i++){
		// The low 4 bits are the light, and the high ones the last state that has it. Torches that are out have a higher one
		const luminosity = info[stage.blocks[i]].luminosity, light = stage.states[i] <= luminosity >> 4 ? luminosity & 15 : 0;
		if(light > 0){ levels[i] = light; front.push(i); }
	}
	const H = HEIGHT, D = stage.sizeZ * HEIGHT;
	while(front.length){
		const next = [];
		for(const i of front){
			const y = i % H, z = Math.floor(i / H) % stage.sizeZ, x = Math.floor(i / D);
			for(const f of FACES){
				if(!stage.inside(x + f.n[0], y + f.n[1], z + f.n[2])) continue;
				const j = i + f.n[0] * D + f.n[1] + f.n[2] * H;
				if(info[stage.blocks[j]].opaque || levels[j] >= levels[i] - 1) continue;
				levels[j] = levels[i] - 1;
				next.push(j);
			}
		}
		front = next;
	}
	return levels;
}

function buildBatches(stage){
	const info = stage.names.map(name => {
		const v = DATA.voxels[name];
		return Object.assign({name, air: name === "BASE_Air", opaque: name !== "BASE_Air" && !v.transparent && !v.object && !v.liquid}, v);
	});
	const levels = spreadLight(stage, info);
	const lightAt = (x, y, z) => stage.inside(x, y, z) ? levels[stage.index(x, y, z)] : 0;
	const solid = (x, y, z) => { const v = info[stage.get(x, y, z)]; return v.opaque || v.shaderIndex === 4; };
	const batches = {}, objects = [];
	const batch = key => batches[key] || (batches[key] = new Batch());

	for(let x = 0; x < stage.sizeX; x++) for(let z = 0; z < stage.sizeZ; z++) for(let y = 0; y < HEIGHT; y++){
		const code = stage.get(x, y, z);
		if(code === 0) continue;
		const v = info[code];
		const blockState = stage.states[stage.index(x, y, z)];
		if(v.object){ objects.push({x, y, z, state: blockState, tile: v.tile}); continue; }

		const axis = v.needsRotation ? [0, 1, 2, 0][(blockState >> 1) & 3] : 0;		// 0 up, 1 along x, 2 along z
		for(const f of FACES){
			const [nx, ny, nz] = f.n;
			// The sides and the bottom of the land are never seen
			if(!stage.inside(x + nx, y + ny, z + nz)) continue;
			const other = info[stage.get(x + nx, y + ny, z + nz)];
			if(other.opaque || (v.seamless && other.name === v.name) || (v.liquid && !other.air)) continue;

			const lower = v.liquid && info[stage.get(x, y + 1, z)].air ? 0.86 : 1;
			const corners = f.c.map(c => [x - 0.5 + c[0], y - 0.5 + (c[1] ? lower : 0), z - 0.5 + c[2]]);
			const shades = f.c.map(c => {
				if(v.liquid) return 1;
				// The three blocks around the corner, in the layer the face looks at
				const side = [0, 1, 2].filter(a => f.n[a] === 0).map(a => { const d = [0, 0, 0]; d[a] = c[a] ? 1 : -1; return d; });
				const at = (a, b) => solid(x + nx + a[0] + b[0], y + ny + a[1] + b[1], z + nz + a[2] + b[2]) ? 1 : 0;
				const s1 = at(side[0], [0, 0, 0]), s2 = at(side[1], [0, 0, 0]);
				return AO[s1 && s2 ? 0 : 3 - s1 - s2 - at(side[0], side[1])];
			});

			let tile = v.liquid || v.shaderIndex === 5 ? v.name : v[f.tile], turn = 0;		// Liquids and ice have no picture: their shaders draw them
			if(axis){
				const end = axis === 1 ? nx !== 0 : nz !== 0;
				tile = end ? v.tileTop : v.tileSide;
				if(!end && (axis === 1 || nx === 0)) turn = 1;
			}
			else if(v.naturallyRotated && ny !== 0) turn = Math.floor(hash2(x, z, y) * 4);
			const uvs = [0, 1, 2, 3].map(i => UVS[(i + turn) & 3]);
			// Liquids use world positions, so their picture goes on from block to block
			batch(tile).quad(corners, f.n, v.liquid ? corners.map(c => [c[0], c[2]]) : uvs, shades, lightAt(x + nx, y + ny, z + nz) / 15);
		}
	}
	return {batches, objects, lightAt};
}

function buildGrass(stage, colors){
	const b = new Batch();
	const linear = hex => { const c = new THREE.Color(hex).convertSRGBToLinear(); return [c.r, c.g, c.b]; };
	const low = linear(colors[0]), high = linear(colors[1]);
	// The blades only fill the lower half of the picture, so the color of their tips is reached there
	const tip = low.map((c, i) => c + (high[i] - c) * 2);
	for(const [x, y, z] of stage.grass){
		const cx = x + (hash2(x, z, 1) - 0.5) * 0.3, cz = z + (hash2(x, z, 2) - 0.5) * 0.3;
		const start = hash2(x, z, 3) * Math.PI, jitter = 0.85 + hash2(x, z, 4) * 0.3;
		for(let q = 0; q < 3; q++){
			const dx = Math.cos(start + q * Math.PI / 3) * 0.5, dz = Math.sin(start + q * Math.PI / 3) * 0.5;
			b.quad([[cx - dx, y - 0.5, cz - dz], [cx + dx, y - 0.5, cz + dz], [cx + dx, y + 0.5, cz + dz], [cx - dx, y + 0.5, cz - dz]],
				[0, 1, 0], UVS, [low, low, tip, tip].map(c => c.map(v => v * jitter)), 0);
		}
	}
	return b.geometry();
}


// ---- Materials ----

// Fog of the stages: it hides more with every block. The one of the Client also gets thinner high over the ground
THREE.ShaderChunk.fog_fragment = `#ifdef USE_FOG
	gl_FragColor.rgb = mix(gl_FragColor.rgb, fogColor, 1.0 - exp(-max(0.0, fogDepth - fogNear) / fogFar));
#endif`;
const clock = {value: 0};

/*
Light of the Client's blocks (VoxelLightIntensity.hlsl), over the sun and sky of three.js. glow is the voxel light of the face, from 0 to 1:
	it makes the surface glow in its own color
	below the Surface, it's also how much of the other lights the surface shows. Where there is none, only a trace of them is left
Torches are the only blocks with a realtime light: 7.16 candela at 2800 K, up to 12 blocks away. Legacy lights of three.js are 0.265 for each lux
*/
const MAX_TORCHES = 32;
const world = {torches: {value: Array.from({length: MAX_TORCHES}, () => new THREE.Vector3())}, torchCount: {value: 0}, below: {value: 0}};

// options: level is a uniform with the voxel light, for models without the glow attribute. sway moves the top of grass
function gameLight(material, options = {}){
	material.onBeforeCompile = shader => {
		Object.assign(shader.uniforms, world, {time: clock}, options.level ? {level: options.level} : {});
		shader.vertexShader = `varying float vGlow; varying vec3 vPlace; varying vec3 vFacing; uniform float time;
			${options.level ? "uniform float level;" : "attribute float glow;"}\n` + shader.vertexShader.replace("#include <begin_vertex>", `#include <begin_vertex>
			vGlow = ${options.level ? "level" : "glow"};
			vPlace = (modelMatrix * vec4(position, 1.0)).xyz;
			vFacing = mat3(modelMatrix) * normal;
			${options.sway ? "transformed.x += uv.y * 0.16 * sin(time * 1.3 + position.x * 0.35 + position.z * 0.2);" : ""}`);
		// Both sides of leaves and grass get the light of the front one
		shader.fragmentShader = `varying float vGlow; varying vec3 vPlace; varying vec3 vFacing;
			uniform vec3 torches[${MAX_TORCHES}]; uniform int torchCount; uniform float below;\n` + shader.fragmentShader.replace("#include <aomap_fragment>", `#include <aomap_fragment>
			float extra = clamp((pow(0.8, 15.0 * (1.0 - max(0.0, vGlow - 1.0 / 15.0))) - 0.0352) / 0.9648, 0.0, 1.0);
			float shown = mix(1.0, mix(0.11, 1.0, extra), below);
			vec3 torchLight = vec3(0.0);
			for(int i = 0; i < ${MAX_TORCHES}; i++){
				if(i >= torchCount) break;
				vec3 way = torches[i] - vPlace;
				float d = length(way), reach = 1.0 - pow(min(1.0, d / 12.0), 4.0);
				torchLight += vec3(1.0, 0.56, 0.24) * 7.16 * 0.265 * reach * reach * max(0.0, dot(way / d, normalize(vFacing))) / max(d * d, 0.01);
			}
			reflectedLight.directDiffuse *= shown;
			reflectedLight.indirectDiffuse *= mix(1.0, 0.012, below);
			reflectedLight.indirectDiffuse += diffuseColor.rgb * (torchLight * shown + extra * 0.5);`).replaceAll("( gl_FrontFacing )", "( true )");
	};
	material.customProgramCacheKey = () => (options.level ? "level" : "glow") + (options.sway ? "sway" : "");
	return material;
}

function landMaterial(map, options, sway){
	return gameLight(new THREE.MeshLambertMaterial(Object.assign({map, vertexColors: true}, options)), {sway});
}

function lavaMaterial(){
	return new THREE.ShaderMaterial({
		fog: true,
		uniforms: Object.assign(THREE.UniformsUtils.clone(THREE.UniformsLib.fog), {time: clock}),
		vertexShader: `varying vec2 vPlace; varying float fogDepth;
			void main(){ vPlace = uv; vec4 mvPosition = modelViewMatrix * vec4(position, 1.0); fogDepth = -mvPosition.z; gl_Position = projectionMatrix * mvPosition; }`,
		fragmentShader: `varying vec2 vPlace; varying float fogDepth; uniform float time; uniform vec3 fogColor; uniform float fogNear; uniform float fogFar;
			float hash(vec2 p){ p = fract(p * vec2(0.1031, 0.1030)); p += dot(p, p.yx + 33.33); return fract((p.x + p.y) * p.x); }
			float noise(vec2 p){ vec2 i = floor(p), f = fract(p); f = f * f * (3.0 - 2.0 * f);
				return mix(mix(hash(i), hash(i + vec2(1, 0)), f.x), mix(hash(i + vec2(0, 1)), hash(i + vec2(1, 1)), f.x), f.y); }
			void main(){
				vec2 p = floor(vPlace * 32.0) / 32.0;		// 32 texels for each block, like the other textures
				float n = noise(p * 1.3 + time * 0.05) * 0.6 + noise(p * 3.1 - time * 0.04) * 0.4;
				float hot = smoothstep(0.42, 0.72, n);
				gl_FragColor = vec4(mix(vec3(0.62, 0.05, 0.01), vec3(1.0, 0.42, 0.06), hot), 1.0);
				#include <encodings_fragment>
				#ifdef USE_FOG
					gl_FragColor.rgb = mix(gl_FragColor.rgb, pow(fogColor, vec3(1.0 / 2.2)), 0.6 * (1.0 - exp(-max(0.0, fogDepth - fogNear) / fogFar)));
				#endif
			}`
	});
}

function waterMaterial(){
	return gameLight(new THREE.MeshPhongMaterial({color: 0x2f7da6, transparent: true, opacity: 0.72, shininess: 90}));
}

function iceMaterial(){
	return gameLight(new THREE.MeshPhongMaterial({color: 0x9fd2ea, transparent: true, opacity: 0.82, shininess: 120, specular: 0x446677}));
}

/*
Fog where the character stands. HDRP's gets thinner with the height, and the stage has the one of its real place in the world (light.height).
Its color is the sky's on the Surface, and what the sky light of the ambience leaves of it below. Thin fog, like the Core's, leaves the sky black
*/
function fogOf(json, ambience, surface){
	const fog = ambience.fog, layer = ["CORE", "HELL", "UNDERGROUND", "SURFACE"].indexOf(json.layer);
	const over = Math.max(0, layer * 256 + json.light.height - fog.base);
	const distance = fog.distance * Math.exp(over / ((fog.top - fog.base) * 0.144765));
	const color = fog.color.map((c, i) => surface ? c * 0.55 + ambience.horizon[i] * 0.45 : c * Math.min(1, fog.light * 5.5) * Math.min(1, 100 / distance));
	return {color, distance};
}

// The sky fades into the fog at the horizon, where the land ends
function buildSky(ambience, fog, surface){
	const linear = c => new THREE.Color(c[0], c[1], c[2]).convertSRGBToLinear();
	const sky = new THREE.Mesh(new THREE.SphereGeometry(400, 32, 24), new THREE.ShaderMaterial({
		side: THREE.BackSide, depthWrite: false,
		uniforms: {low: {value: linear(fog.color)}, middle: {value: linear(ambience.horizon)}, high: {value: linear(ambience.zenith)}},
		vertexShader: "varying vec3 vWay; void main(){ vWay = position; gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0); }",
		fragmentShader: `varying vec3 vWay; uniform vec3 low, middle, high;
			void main(){
				float h = normalize(vWay).y;
				vec3 sky = mix(middle, high, smoothstep(0.05, 0.75, h));
				gl_FragColor = vec4(mix(low, sky, smoothstep(0.0, ${surface ? "0.30" : "0.55"}, h)), 1.0);
				#include <encodings_fragment>
			}`
	}));
	sky.renderOrder = -1;
	return sky;
}


// ---- The character ----

function unpack(text, Type){
	const raw = atob(text), bytes = new Uint8Array(raw.length);
	for(let i = 0; i < raw.length; i++) bytes[i] = raw.charCodeAt(i);
	return new Type(bytes.buffer);
}

// Turns the triangles of a model of models.json around, as its z is negated
function readModel(model, units){
	const turned = (list, size) => {
		const out = new Float32Array(list.length);
		for(let i = 0; i < list.length / size; i++){
			const from = i - i % 3 + 2 - i % 3;
			for(let k = 0; k < size; k++) out[i * size + k] = list[from * size + k];
		}
		return out;
	};
	const frames = model.frames.map(f => {
		const points = turned(unpack(f, Int16Array), 3);
		for(let i = 0; i < points.length; i++) points[i] *= (i % 3 === 2 ? -1 : 1) / units;
		return points;
	});
	const geometry = new THREE.BufferGeometry();
	geometry.setAttribute("position", new THREE.BufferAttribute(frames[0].slice(), 3));
	geometry.setAttribute("uv", new THREE.BufferAttribute(turned(unpack(model.uv, Float32Array), 2), 2));
	geometry.computeVertexNormals();
	return {geometry, frames};
}

// Paints a mask with the colors of the character. frame is only for faces: 0 has the eyes open and 1 closed
function paintMask(name, frame){
	const image = images["mask:" + name], face = name.startsWith("C3_Face");
	const canvas = document.createElement("canvas"), width = face ? 128 : image.width, height = face ? 128 : image.height;
	canvas.width = width; canvas.height = height;
	const context = canvas.getContext("2d");
	const wide = image.width >= image.height;
	context.drawImage(image, face && wide ? -128 * frame : 0, face && !wide ? -128 * frame : 0);
	const pixels = context.getImageData(0, 0, width, height), d = pixels.data;
	for(let i = 0; i < d.length; i += 4){
		const [r, g, b] = [d[i], d[i+1], d[i+2]];
		if(face){
			const L = LOOKS.face;
			const paint = r === g && g === b ? null : r && b && !g ? [L.hair, r] : r ? [L.skin, r] : g ? [L.second, g] : [L.eyes, b];
			if(paint) for(let k = 0; k < 3; k++) d[i+k] = paint[0][k] * paint[1];
		}
		else{
			const look = LOOKS[name];
			for(let k = 0; k < 3; k++) d[i+k] = Math.min(255, look[0][k] * r + look[1][k] * g + look[2][k] * b);
		}
		d[i+3] = 255;
	}
	context.putImageData(pixels, 0, 0);
	const texture = pixelTexture(canvas);
	texture.minFilter = THREE.LinearFilter;
	texture.generateMipmaps = false;
	return texture;
}

const actorLevel = {value: 0};		// Voxel light where the character stands

function buildCharacter(){
	const group = new THREE.Group();
	group.parts = DATA.models.parts.map(p => {
		const part = readModel(p, DATA.models.units);
		part.maps = p.name === "C3_Face" ? [paintMask(p.texture, 0), paintMask(p.texture, 1)] : [paintMask(p.texture, 0)];
		part.mesh = new THREE.Mesh(part.geometry, gameLight(new THREE.MeshLambertMaterial({map: part.maps[0]}), {level: actorLevel}));
		part.mesh.castShadow = part.mesh.receiveShadow = true;
		part.mesh.frustumCulled = false;
		group.add(part.mesh);
		return part;
	});
	return group;
}

function poseCharacter(group, seconds){
	const count = group.parts[0].frames.length, at = seconds * DATA.models.fps % count;
	const a = Math.floor(at), b = (a + 1) % count, t = at - a;
	for(const part of group.parts){
		const to = part.geometry.attributes.position, from = part.frames[a], next = part.frames[b];
		for(let i = 0; i < from.length; i++) to.array[i] = from[i] + (next[i] - from[i]) * t;
		to.needsUpdate = true;
		part.geometry.computeVertexNormals();
		if(part.maps.length > 1) part.mesh.material.map = part.maps[seconds % 4.2 > 4.05 ? 1 : 0];
	}
}


// ---- Scenes ----

let renderer = null, character = null, scene = null, camera = null, crystal = null;
const scenes = {}, textures = {};

function tileTexture(name){
	return textures[name] || (textures[name] = pixelTexture(images["tile:" + name]));
}

// A torch on the side of a block, with its flame. Its state is the side where that block is: 0 X+, 1 Z-, 2 X-, 3 Z+
function buildTorch(s, o){
	const group = new THREE.Group(), [dx, dz] = [[1, 0], [0, -1], [-1, 0], [0, 1]][o.state & 3];
	const stick = new THREE.Mesh(new THREE.BoxGeometry(0.12, 0.62, 0.12), gameLight(new THREE.MeshLambertMaterial({color: 0x6b4526}), {level: {value: 11 / 15}}));
	stick.position.set(o.x + dx * 0.34, o.y + 0.08, -(o.z + dz * 0.34));
	stick.rotation.set(dz * 0.42, 0, dx * -0.42);
	stick.rotation.z *= -1; stick.rotation.x *= -1;
	group.add(stick);
	if(o.state > 3) return group;
	const at = new THREE.Vector3(o.x + dx * 0.2, o.y + 0.55, -(o.z + dz * 0.2));
	for(const [size, tint, up] of [[0.15, 0xff8a1c, 0], [0.09, 0xffe08a, -0.03]]){
		const flame = new THREE.Mesh(new THREE.ConeGeometry(size * 0.62, size * 1.9, 5), new THREE.MeshBasicMaterial({color: tint, fog: false}));
		flame.position.copy(at);
		flame.position.y += up;
		flame.renderOrder = up ? 2 : 1;
		group.add(flame);
	}
	s.torches.push(at);
	return group;
}

function getScene(name){
	if(scenes[name]) return scenes[name];
	const json = DATA.stages[name];
	const started = performance.now();
	const stage = new Stage(json, DATA.voxels, DATA.structures);
	const {batches, objects, lightAt} = buildBatches(stage);
	const s = new THREE.Scene();
	const [ax, ay, az] = [json.actor[0], json.actor[1] + 0.25, json.actor[2]].map(Math.round);
	s.torches = [];
	s.actorLevel = Math.max(lightAt(ax, ay, az), lightAt(ax, ay + 1, az)) / 15;
	const linear = c => new THREE.Color(c[0], c[1], c[2]).convertSRGBToLinear();
	const ambience = DATA.ambiences[DATA.biomes[json.biome].ambience], surface = json.layer === "SURFACE";

	for(const tile in batches){
		const voxel = DATA.voxels[tile];
		const leaves = Object.values(DATA.voxels).some(v => v.shaderIndex === 4 && v.tileTop === tile);
		const material = voxel && voxel.liquid ? (tile === "BASE_Lava" ? lavaMaterial() : waterMaterial())
			: voxel && voxel.shaderIndex === 5 ? iceMaterial()
			: landMaterial(tileTexture(tile), leaves ? {alphaTest: 0.4, side: THREE.DoubleSide} : {}, false);
		const mesh = new THREE.Mesh(batches[tile].geometry(), material);
		mesh.receiveShadow = true;
		mesh.castShadow = !(voxel && voxel.liquid);
		if(leaves) mesh.customDepthMaterial = new THREE.MeshDepthMaterial({depthPacking: THREE.RGBADepthPacking, map: tileTexture(tile), alphaTest: 0.4});
		s.add(mesh);
	}

	for(const o of objects){
		if(o.tile === "BASE_Torch"){ s.add(buildTorch(s, o)); continue; }
		if(!crystal) crystal = readModel(DATA.models.crystal, DATA.models.units).geometry;
		const glow = pixelTexture(images["tile:" + o.tile]);
		const mesh = new THREE.Mesh(crystal, gameLight(new THREE.MeshLambertMaterial({map: glow}), {level: {value: lightAt(o.x, o.y, o.z) / 15}}));
		const out = [[1,0,0],[-1,0,0],[0,0,1],[0,0,-1],[0,1,0],[0,-1,0]][o.state];
		const way = new THREE.Vector3(out[0], out[1], -out[2]);
		mesh.scale.set(1.17, 1.7, 1.17);
		mesh.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), way);
		mesh.position.set(o.x, o.y, -o.z).addScaledVector(way, -0.5);
		mesh.castShadow = true;
		s.add(mesh);
	}

	if(stage.grass.length){
		const material = landMaterial(tileTexture("BASE_Grass_Blade"), {alphaTest: 0.5, side: THREE.DoubleSide}, true);
		const mesh = new THREE.Mesh(buildGrass(stage, DATA.biomes[json.biome].grass), material);
		mesh.receiveShadow = true;
		s.add(mesh);
	}

	const air = fogOf(json, ambience, surface), fog = linear(air.color);
	s.fog = new THREE.Fog(fog, 0, air.distance);
	s.background = fog;
	s.add(buildSky(ambience, air, surface));

	// The sky lights everything a little, except below the Surface, where only a trace of it is left
	const ground = surface ? new THREE.Color(0.32, 0.30, 0.27) : fog;
	const skyLight = surface ? linear(ambience.horizon).lerp(new THREE.Color(1, 1, 1), 0.65) : fog.clone().lerp(new THREE.Color(1, 1, 1), 0.25);
	s.add(new THREE.HemisphereLight(skyLight, ground, 0.75));

	if(ambience.lux > 0){
		// The sun of the Surface goes from behind the camera (04:00) to in front of it (20:00), over the character at noon (see AmbientPreset.SunRotationX)
		const [up, way] = (ambience.cycle ? [(json.light.time - 240) * 0.1875, 0] : ambience.sunRotation).map(d => d * Math.PI / 180);
		const sun = new THREE.DirectionalLight(linear(ambience.sun), ambience.lux * (surface ? 0.31 : 0.265));
		const middle = new THREE.Vector3(stage.sizeX / 2, 12, -stage.sizeZ / 2);
		sun.position.copy(middle).add(new THREE.Vector3(-Math.sin(way) * Math.cos(up), Math.sin(up), Math.cos(way) * Math.cos(up)).multiplyScalar(80));
		sun.target.position.copy(middle);
		sun.castShadow = true;
		sun.shadow.mapSize.set(4096, 4096);
		sun.shadow.bias = -0.0004;
		sun.shadow.normalBias = 0.04;
		Object.assign(sun.shadow.camera, {left: -38, right: 38, top: 38, bottom: -38, near: 1, far: 170});
		s.add(sun, sun.target);
	}

	console.log(name + ": " + Math.round(performance.now() - started) + " ms, " + Object.values(batches).reduce((n, b) => n + b.index.length / 6, 0) + " faces");
	return scenes[name] = s;
}

// The same framing as MenuStageHandler.FrameCamera: the target is drawn at targetScreen
function frameCamera(json, aspect){
	const c = json.camera, up = -c.pitch * Math.PI / 180, yaw = c.yaw * Math.PI / 180;
	const half = c.distance * Math.tan(c.fieldOfView * Math.PI / 360);
	const forward = new THREE.Vector3(Math.sin(yaw) * Math.cos(up), Math.sin(up), -Math.cos(yaw) * Math.cos(up));
	const right = new THREE.Vector3(Math.cos(yaw), 0, Math.sin(yaw));
	const top = new THREE.Vector3().crossVectors(right, forward);
	const target = new THREE.Vector3(c.target[0], c.target[1], -c.target[2]);
	camera.fov = c.fieldOfView;
	camera.aspect = aspect;
	camera.position.copy(target).addScaledVector(forward, -c.distance)
		.addScaledVector(right, -(c.targetScreen[0] * 2 - 1) * half * aspect).addScaledVector(top, -(c.targetScreen[1] * 2 - 1) * half);
	camera.lookAt(camera.position.clone().add(forward));
	camera.updateProjectionMatrix();
}

function showStage(){
	if(!renderer) return;
	const json = DATA.stages[state.stage];
	const next = getScene(state.stage);
	if(scene) scene.remove(character);
	scene = next;
	world.below.value = json.layer === "SURFACE" ? 0 : 1;
	world.torchCount.value = Math.min(MAX_TORCHES, next.torches.length);
	next.torches.slice(0, MAX_TORCHES).forEach((at, i) => world.torches.value[i].copy(at));
	actorLevel.value = next.actorLevel;
	character.position.set(json.actor[0], json.actor[1], -json.actor[2]);
	character.visible = state.character === "last";
	scene.add(character);
	resize();
}

let visible = true, last = 0;
function draw(time){
	if(!still) requestAnimationFrame(draw);
	if(!renderer || !visible || (!still && time - last < 30)) return;
	last = time;
	clock.value = still ? 1 : time / 1000;
	poseCharacter(character, clock.value);
	renderer.render(scene, camera);
}


// ---- The Main Menu, in the units of the game's 1920x1080 canvas ----

function add(parent, tag, className, place, style){
	const element = document.createElement(tag);
	element.className = className || "";
	for(const key in place) element.style[key] = place[key] + "px";
	Object.assign(element.style, style || {});
	parent.appendChild(element);
	return element;
}

function text(parent, className, words, size, ink, place, style){
	const element = add(parent, "div", className, place, Object.assign({fontSize: size + "px", color: ink}, style));
	element.textContent = words;
	return element;
}

// The closed journal, cut from the corners of the open one's picture
function journal(parent, place, width, height){
	const box = add(parent, "div", "", Object.assign({width, height}, place));
	const picture = art("book"), cut = 80, bw = picture.width * 2, bh = picture.height * 2;
	add(box, "div", "", {left: 0, top: 14, width, height}, {background: color("shadow")});
	for(const [x, y, w, h, bx, by] of [
		[0, 0, width - cut, height - cut, 0, 0], [width - cut, 0, cut, height - cut, bw - cut, 0],
		[0, height - cut, width - cut, cut, 0, bh - cut], [width - cut, height - cut, cut, cut, bw - cut, bh - cut]])
		add(box, "div", "", {left: x, top: y, width: w, height: h}, {background: `url(${picture.src}) ${-bx}px ${-by}px / ${bw}px ${bh}px no-repeat`});
	return box;
}

function nine(element, name){
	element.style.borderImage = `url(${art(name).src}) 6 fill / 12px`;
}

// The options change their look with the cursor and while pressed
function interactive(element, look){
	const refresh = (hover, down) => look(hover, down);
	element.addEventListener("pointerenter", () => refresh(true, false));
	element.addEventListener("pointerleave", () => refresh(document.activeElement === element && element.matches(":focus-visible"), false));
	element.addEventListener("pointerdown", () => refresh(true, true));
	element.addEventListener("pointerup", () => refresh(true, false));
	element.addEventListener("focus", () => { if(element.matches(":focus-visible")) refresh(true, false); });
	element.addEventListener("blur", () => refresh(false, false));
	refresh(false, false);
}

// A ribbon with a cut end, drawn with the colors of the theme's tabs, like the bookmark.png and bookmark_hover.png of the themes. width and height are in pixels of the art, which are 2 units
const ribbons = {};
function ribbon(name, width, height){
	const key = state.theme + name + width + "x" + height;
	if(ribbons[key]) return ribbons[key];
	const source = document.createElement("canvas"), canvas = document.createElement("canvas");
	source.width = source.height = 18;
	source.getContext("2d").drawImage(art(name), 0, 0);
	const pixels = source.getContext("2d").getImageData(0, 0, 18, 18).data;
	const at = (x, y) => pixels.slice((y * 18 + x) * 4, (y * 18 + x) * 4 + 3);
	const edge = at(8, 0), light = at(8, 1), fill = at(8, 8), dark = at(8, 16);
	canvas.width = width; canvas.height = height;
	const context = canvas.getContext("2d");
	const middle = (height - 1) / 2, depth = 11;
	const start = y => Math.round((1 - Math.abs(y - middle) / middle) * depth);		// First pixel of each row, which makes the cut
	for(let y = 0; y < height; y++) for(let x = start(y); x < width; x++){
		const cut = x - start(y);
		const c = y === 0 || y === height - 1 || cut <= 1 ? edge : y === 1 || (cut === 2 && y < middle) ? light : y === height - 2 || (cut === 2) ? dark : fill;
		context.fillStyle = `rgb(${c[0]},${c[1]},${c[2]})`;
		context.fillRect(x, y, 1, 1);
	}
	// A seam along both sides, like the stitches of the covers
	context.fillStyle = `rgba(${light[0]},${light[1]},${light[2]},0.55)`;
	for(let x = depth + 6; x < width; x += 6){ context.fillRect(x, 4, 3, 1); context.fillRect(x, height - 5, 3, 1); }
	return ribbons[key] = canvas.toDataURL();
}

function heading(parent, size, ink, outlined, place, width, align){
	const lines = ["Draconic", "Revolution"];
	lines.forEach((line, i) => text(parent, "title" + (outlined ? " outlined" : ""), line, size, ink,
		Object.assign({}, place, {top: place.top + i * size * 0.8, width}), {textAlign: align}));
}

// A thin line with a diamond in the middle, like the ones on the corners of the pages
function divider(parent, left, top, width){
	add(parent, "div", "", {left, top, width, height: 2}, {background: color("line")});
	add(parent, "div", "", {left: left + width / 2 - 7, top: top - 6, width: 14, height: 14}, {background: color("alert"), transform: "rotate(45deg)"});
}

const MENUS = {
	journal(words, titled){
		const width = 520, row = 96, start = titled ? 258 : 60, height = start + row * words.length + 60;
		const page = journal(ui, {right: 90, top: (ui.clientHeight - height) / 2}, width, height);
		if(titled){
			heading(page, 98, color("text"), false, {left: 0, top: 58}, width, "center");
			divider(page, 64, 240, width - 128);
		}
		words.forEach((word, i) => {
			const option = add(page, "button", "body", {left: 52, top: start + i * row, width: width - 104, height: row});
			const label = text(option, "", word, 60, color("text"), {left: 26, top: 17});
			if(i < words.length - 1) add(option, "div", "", {left: 0, top: row - 2, width: width - 104, height: 2}, {background: color("line")});
			interactive(option, hover => {
				option.style.background = hover ? color("highlight") : "none";
				label.style.transform = hover ? "translateX(14px)" : "none";
			});
		});
	},

	bookmarks(words, titled){
		const row = 118, top = (ui.clientHeight - row * words.length + (titled ? 200 : 0)) / 2 + 8;
		if(titled) heading(ui, 138, "#F0E6DB", true, {right: 56, top: top - 262}, 560, "right");
		words.forEach((word, i) => {
			const option = add(ui, "button", "body", {right: -90, top: top + i * row, width: 560, height: 92}, {transition: still ? "" : "transform 0.12s"});
			text(option, "", word, 60, color("light_text"), {left: 62, top: 15});
			interactive(option, (hover, down) => {
				option.style.background = `url(${ribbon(hover ? "tab_hover" : "tab", 280, 46)}) 0 0 / 560px 92px no-repeat`;
				option.style.transform = hover ? "translateX(" + (down ? -54 : -66) + "px)" : "none";
			});
		});
	},

	buttons(words, titled){
		const row = 112, top = (ui.clientHeight - row * words.length + (titled ? 200 : 0)) / 2 + 8;
		if(titled) heading(ui, 122, "#F0E6DB", true, {right: 90, top: top - 236}, 480, "center");
		words.forEach((word, i) => {
			const option = add(ui, "button", "body nine", {right: 90, top: top + i * row, width: 480, height: 88});
			const label = text(option, "", word, 56, color("light_text"), {left: 0, width: 456, top: 11}, {textAlign: "center"});
			interactive(option, (hover, down) => {
				nine(option, down ? "button_pressed" : hover ? "button_hover" : "button");
				label.style.top = (down ? 13 : 11) + "px";
			});
		});
	}
};

function buildUI(){
	ui.textContent = "";
	if(state.ui !== "on") return;
	const biome = DATA.stages[state.stage].biome;
	const place = (BIOME_NAMES[biome] || {})[state.language] || DATA.biomes[biome].name;

	if(state.title === "sky"){
		text(ui, "title outlined", "Draconic", 230, "#F0E6DB", {left: 84, top: 34});
		text(ui, "title outlined", "Revolution", 230, "#F0E6DB", {left: 176, top: 206});
	}
	else if(state.title === "sign"){
		const width = 640, height = 234;
		const sign = journal(ui, {left: 52, bottom: 70}, width, height);
		text(sign, "title", "Draconic Revolution", 78, color("text"), {left: 0, top: 44, width}, {textAlign: "center"});
		divider(sign, 60, 136, width - 120);
		text(sign, "body", state.character === "last" ? CHARACTER_NAME + "  ·  " + place : place, 40, color("label"), {left: 0, top: 148, width}, {textAlign: "center"});
	}
	MENUS[state.menu](DATA.texts[state.language], state.title === "menu");
	if(state.hover) ui.querySelectorAll("button")[state.hover - 1].dispatchEvent(new PointerEvent("pointerenter"));
}


// ---- Page ----

const SHAPES = {"16:9": 16 / 9, "16:10": 16 / 10, "21:9": 21 / 9};

// The canvas of the menus is always 1920 units wide, and everything shrinks when that leaves less than 1080 of height
function resize(){
	const aspect = SHAPES[state.shape], width = screenBox.clientWidth;
	screenBox.style.aspectRatio = aspect;
	const shrink = Math.min(1, 1920 / aspect / 1080);
	ui.style.width = 1920 / shrink + "px";
	ui.style.height = 1920 / aspect / shrink + "px";
	ui.style.transform = `scale(${width / 1920 * shrink})`;
	if(renderer){
		renderer.setPixelRatio(Math.min(2, devicePixelRatio));
		renderer.setSize(width, width / aspect, false);
		frameCamera(DATA.stages[state.stage], aspect);
	}
	buildUI();
}

const OPTIONS = {
	title: ["Title", {sky: "A: Sky", menu: "B: Menu heading", sign: "C: Sign"}],
	menu: ["Side menu", {journal: "Journal page", bookmarks: "Bookmarks", buttons: "Buttons only"}],
	stage: ["Biome", Object.fromEntries(Object.keys(DATA.stages).map(s => [s, DATA.biomes[DATA.stages[s].biome].name]))],
	theme: ["UI theme", {wood: "Wood", leather: "Leather", steel: "Steel", gold: "Gold", crimson: "Crimson", ink: "Ink"}],
	language: ["Language", {"en": "English", "pt-BR": "Português", "es": "Español", "de": "Deutsch", "pl": "Polski"}],
	shape: ["Screen", {"16:9": "16:9", "16:10": "16:10", "21:9": "21:9"}],
	character: ["Session", {last: "Last character", first: "First run"}],
	ui: ["Menu", {on: "Shown", off: "Hidden"}]
};

function buildControls(){
	const controls = document.getElementById("controls");
	for(const key in OPTIONS){
		const set = document.createElement("fieldset"), legend = document.createElement("legend"), row = document.createElement("div");
		legend.textContent = OPTIONS[key][0];
		row.className = "set";
		for(const value in OPTIONS[key][1]){
			const button = document.createElement("button");
			button.type = "button";
			button.textContent = OPTIONS[key][1][value];
			button.setAttribute("aria-pressed", state[key] === value);
			button.onclick = () => {
				state[key] = value;
				for(const b of row.children) b.setAttribute("aria-pressed", b === button);
				apply(key);
			};
			row.appendChild(button);
		}
		set.append(legend, row);
		controls.appendChild(set);
	}
}

function apply(key){
	// A first run always starts in the Plains
	if(key === "character" && state.character === "first" && state.stage !== "BASE_Menu_Plains" && DATA.stages.BASE_Menu_Plains){
		document.querySelectorAll("#controls fieldset")[2].querySelectorAll("button")[Object.keys(DATA.stages).indexOf("BASE_Menu_Plains")].click();
		return;
	}
	if(key === "stage" || key === "character") showStage();
	else resize();
	if(still) draw(0);
}

async function start(){
	buildControls();
	await loadPictures();
	try{
		renderer = new THREE.WebGLRenderer({antialias: true});
		renderer.outputEncoding = THREE.sRGBEncoding;
		renderer.shadowMap.enabled = true;
		renderer.shadowMap.type = THREE.PCFSoftShadowMap;
		screenBox.insertBefore(renderer.domElement, ui);
		camera = new THREE.PerspectiveCamera(35, 16 / 9, 0.1, 900);
		character = buildCharacter();
		showStage();
	}
	catch(error){
		console.error(error);
		renderer = null;
		resize();
		const failed = document.createElement("div");
		failed.id = "failed";
		failed.textContent = "The land couldn't be drawn: " + error.message;
		screenBox.appendChild(failed);
	}
	addEventListener("resize", () => { resize(); if(still) draw(0); });
	new IntersectionObserver(entries => { visible = entries[0].isIntersecting; }).observe(screenBox);
	if(still) draw(0);
	else requestAnimationFrame(draw);
	document.documentElement.dataset.ready = "1";
}

start();
