/*
Live checks of the open document. The game's loaders stay the authority: these mirror their errors (PostDeserialize and friends)
	so mistakes show up before Unity loads the file
	Generic checks come from the schema (missing keys, unknown keys, types, enum values, names that must exist)
	Specific checks below repeat the loaders' own rules. When a loader gets a new rule, add it here too
	Each issue: {level: "error" | "warning" | "info", path, message}
*/
import {isObject, keys, has} from "./model.js";

const MAX_PERCEPTIONS = 32;
const MAX_STATES = 256;
const SHORT_MIN = -32768;
const SHORT_MAX = 32767;
const USHORT_MAX = 65535;
const LIGHT_MAX = 15;
const CHUNK_DEPTH = 256;
const PATH_LIMITS = {searchRadiusHorizontal: 64, searchRadiusVertical: 32, maxSearchNodes: 65536};
const WANDER_SNAP_MARGIN = 2;
const COLOR = /^#[0-9A-Fa-f]{6}$/;
const TIME = /^([01]\d|2[0-3]):[0-5]\d$/;
const STAT_BARS = ["health", "poise", "mana", "power", "sanity", "protection", "physicalDefense", "magicalDefense"];

/*
doc: the document's value. cls: its class. info: {fileName, refs, localRefs}
*/
export function validate(doc, cls, schema, info){
	const issues = [];
	const report = (level, path, message) => issues.push({level, path, message});

	if(!isObject(doc)){
		report("error", "", "The document isn't a JSON object");
		return issues;
	}

	if(schema.classDef(cls))
		walk(doc, cls, cls, schema, info, report);

	if(cls === "EntityDefinition")
		checkEntity(doc, schema, info, report);
	else if(cls === "SpawnTable")
		checkSpawnTable(doc, info, report);
	else if(cls === "SpawningConfig")
		checkSpawningConfig(doc, report);
	else if(cls === "AttackDefinition")
		checkAttack(doc, report);
	else if(cls === "FactionConfig")
		checkFactions(doc, report);
	else if(cls === "CombatConfig")
		checkCombatConfig(doc, report);

	if(info.fileName && has(doc, "name") && doc.name !== info.fileName)
		report("error", cls + ".name", `name is ${doc.name || "empty"}, but the file is ${info.fileName}.json: they must match`);

	// The generic and the specific checks can both catch a mistake: one message per place is enough
	const seen = new Set();
	return issues.filter(i => {
		const id = i.level + " " + i.path;
		if(seen.has(id))
			return false;
		seen.add(id);
		return true;
	});
}

// Generic, from the schema ---------------------------------------------------------

function walk(obj, cls, path, schema, info, report){
	const def = schema.classDef(cls);
	if(!def)
		return;
	const known = new Set(def.fields.map(f => f.key));

	if(def.polymorphic)
		known.add("type");

	for(const key of keys(obj)){
		if(!known.has(key))
			report("warning", path + "." + key, `${key} isn't a field of ${cls}: the game ignores it (and warns when loading)`);
	}

	for(const field of def.fields){
		const at = path + "." + field.key;

		if(!has(obj, field.key)){
			if(field.optional)
				continue;
			if(field.type === "child" && !field.array)
				report("error", at, `${field.key} is missing`);
			else if(field.type === "object" || field.array)
				report("warning", at, `${field.key} is missing: the game reads it as empty`);
			else
				report("info", at, `${field.key} is left out: the game reads it as ${JSON.stringify(field.default ?? defaultOf(field))}`);
			continue;
		}

		checkValue(obj[field.key], field, at, schema, info, report);
	}
}

function defaultOf(field){
	if(field.type === "bool")
		return false;
	if(field.type === "string")
		return "";
	if(field.type === "int" || field.type === "float")
		return 0;
	return null;
}

function checkValue(value, field, path, schema, info, report){
	if(field.array){
		if(!Array.isArray(value)){
			report("error", path, `${field.key} must be a list`);
			return;
		}
		value.forEach((element, i) => checkElement(element, field, `${path}[${elementName(element, i)}]`, schema, info, report));
		return;
	}
	checkElement(value, field, path, schema, info, report);
}

function checkElement(value, field, path, schema, info, report){
	switch(field.type){
		case "child":
			checkChild(value, field.of, path, schema, info, report);
			return;
		case "object":
			if(!isObject(value))
				report("error", path, `${field.key} must be an object`);
			else
				walk(value, field.of, path, schema, info, report);
			return;
		case "int":
		case "float":
			if(typeof value !== "number")
				report("error", path, `${field.key} must be a number`);
			else if(field.type === "int" && !Number.isInteger(value))
				report("error", path, `${field.key} must be a whole number`);
			return;
		case "bool":
			if(typeof value !== "boolean")
				report("error", path, `${field.key} must be true or false`);
			return;
		case "vector2":
		case "vector3":
			if(!isObject(value) || ["x", "y", ...(field.type === "vector3" ? ["z"] : [])].some(a => typeof value[a] !== "number"))
				report("error", path, `${field.key} must be {"x": …, "y": …${field.type === "vector3" ? ", \"z\": …" : ""}}`);
			return;
		case "string":
			if(typeof value !== "string"){
				report("error", path, `${field.key} must be text`);
				return;
			}
			if(field.values && field.values.length && value !== "" && !field.values.includes(value))
				report("error", path, `${value} isn't one of ${field.values.join(", ")}`);
			else if(field.values && field.values.length && value === "" && !field.optional && !field.array)
				report("error", path, `${field.key} is empty: use one of ${field.values.join(", ")}`);
			if(field.ref && value !== "")
				checkRef(value, field.ref, path, info, report);
			return;
	}
}

function checkChild(value, kind, path, schema, info, report){
	if(!isObject(value)){
		report("error", path, "must be an object with a \"type\"");
		return;
	}
	if(!value.type){
		report("error", path, `has no "type" (one of ${schema.kindTypes(kind).map(t => t.name).join(", ")})`);
		return;
	}
	const cls = schema.classOf(kind, value.type);
	if(!cls){
		const label = schema.kinds[kind] ? schema.kinds[kind].label : kind;
		report("error", path + ".type", `${value.type} isn't ${/^[aeiou]/i.test(label) ? "an" : "a"} ${label} type`);
		return;
	}
	walk(value, cls, path, schema, info, report);
}

function checkRef(value, kind, path, info, report){
	const local = info.localRefs || {};
	const refs = info.refs || {};

	if(kind in local){
		if(!local[kind].includes(value))
			report("error", path, `${refLabel(kind)} ${value} doesn't exist in this file`);
		return;
	}

	switch(kind){
		case "VOXEL":
		case "BIOME":
		case "ENTITY":
		case "MOB":
		case "ATTACK":
		case "FACTION":
		case "ITEM":
		case "TRAIL":
		case "SOUND":
			if(refs[kind] && !refs[kind].includes(value))
				report("error", path, `${value} isn't a ${refLabel(kind)}`);
			return;
		case "RESOURCE":
			if(refs.RESOURCE && !refs.RESOURCE.includes(value))
				report("warning", path, `Resources/${value} wasn't found (paths have no extension)`);
			return;
		case "ANIMATION_SET":
			if(refs.ANIMATION_SET && !refs.ANIMATION_SET.includes(value))
				report("warning", path, `${value} isn't an animation set of Resources/Animations`);
			return;
		case "ANIMATOR_STATE":{
			const states = (refs.ANIMATOR_STATES || {})[local.ANIMATION_SET_CURRENT];
			if(states && states.length && !states.includes(value))
				report("warning", path, `${value} isn't a state of the ${local.ANIMATION_SET_CURRENT} animation set`);
			return;
		}
	}
}

function refLabel(kind){
	return {STATE: "state", PERCEPTION: "perception", STANCE: "stance", EXPRESSION: "expression", VOXEL: "voxel of BLOCK_LIST or OBJECT_LIST",
		BIOME: "biome of BIOME_LIST", ENTITY: "entity of ENTITY_LIST", MOB: "MOB of ENTITY_LIST", ATTACK: "attack of ATTACK_LIST",
		FACTION: "faction of FACTIONS.json", ITEM: "item of ITEM_LIST", TRAIL: "slash trail of VFX/Trails/TRAIL_LIST",
		SOUND: "SFX_3D sound of SOUNDS_LIST.json"}[kind] || kind.toLowerCase();
}

function elementName(value, i){
	return isObject(value) && typeof value.name === "string" && value.name ? value.name : String(i);
}

// Every polymorphic element of a kind anywhere under value, with its path
function collect(value, path, predicate, out = []){
	if(Array.isArray(value))
		value.forEach((v, i) => collect(v, `${path}[${elementName(v, i)}]`, predicate, out));
	else if(isObject(value)){
		if(predicate(value))
			out.push([value, path]);
		for(const k of keys(value))
			collect(value[k], path + "." + k, predicate, out);
	}
	return out;
}

function number(v, fallback = 0){
	return typeof v === "number" ? v : fallback;
}

// Entities ----------------------------------------------------------------------

function checkEntity(d, schema, info, report){
	const type = d.entityType;
	const isMob = type === "MOB";
	const movement = Array.isArray(d.movement) ? d.movement.filter(isObject) : [];
	const walk = movement.find(m => m.type === "Walk");
	const jump = movement.find(m => m.type === "Jump");
	const fall = movement.find(m => m.type === "Fall");
	const body = isObject(d.body) ? d.body : null;

	if(!has(d, "brain"))
		report("error", "EntityDefinition.brain", "Every entity needs a brain");

	if(type === "PLAYER" && has(d, "onUnload"))
		report("error", "EntityDefinition.onUnload", "Players are saved in their own files, so they can't have onUnload");
	if(type === "PLAYER"){
		for(const [, p] of collect(d.brain, "EntityDefinition.brain", v => v.type === "Attack"))
			report("error", p, "Players attack through the AN_AttackHitBehaviour events of their battle style, not the Attack action");
	}
	if(isMob && !has(d, "stats"))
		report("error", "EntityDefinition.stats", "MOBs need stats");
	if(!isMob && has(d, "stats"))
		report("error", "EntityDefinition.stats", "Only MOBs have stats");
	if(!isMob && has(d, "death"))
		report("error", "EntityDefinition.death", "Only MOBs die with a death animation, so only they have a death block");
	if(isObject(d.death)){
		for(const field of ["fallSeconds", "corpseSeconds", "sinkSeconds", "sinkDepth"]){
			if(has(d.death, field) && number(d.death[field]) < 0)
				report("error", "EntityDefinition.death." + field, field + " can't be negative");
		}
	}
	// Attack overrides (AttackOverride.PostDeserialize, EntityDefinition.PostDeserialize)
	const overrides = Array.isArray(d.attackOverrides) ? d.attackOverrides : [];
	if(!isMob && overrides.length > 0)
		report("error", "EntityDefinition.attackOverrides", "Only MOBs attack through Attack actions, so only they have attackOverrides");
	if(overrides.length > 0){
		const usedAttacks = new Set();
		for(const [a] of collect(d.brain, "EntityDefinition.brain", v => v.type === "Attack"))
			usedAttacks.add(a.attack);
		for(const [t] of collect(d.brain, "EntityDefinition.brain", v => v.type === "TargetInRange"))
			if(t.attackReady)
				usedAttacks.add(t.attackReady);

		const seenOverrides = new Set();
		overrides.forEach((o, i) => {
			const at = `EntityDefinition.attackOverrides[${elementName(o, i)}]`;
			if(!isObject(o))
				return;
			if(!o.attack){
				report("error", at + ".attack", `Override ${i} has no attack`);
				return;
			}
			if(seenOverrides.has(o.attack))
				report("error", at + ".attack", `${o.attack} is overridden twice`);
			seenOverrides.add(o.attack);
			if(!o.attackType && !o.element)
				report("error", at, `It changes nothing: give it an attackType, an element or both`);
			if(!usedAttacks.has(o.attack))
				report("warning", at + ".attack", `No Attack action or TargetInRange attackReady of the brain uses ${o.attack}`);
		});
	}
	if(isMob && isObject(d.model) && d.model.animatorController && (!d.model.deathAnimation || !d.model.fallenAnimation))
		report("warning", "EntityDefinition.model", "No deathAnimation or fallenAnimation: its MOBs keep their last pose when they die");
	if(!isMob && has(d, "spawnCategory") && d.spawnCategory)
		report("error", "EntityDefinition.spawnCategory", "Only MOBs spawn naturally, so only they have a spawnCategory");
	if(number(d.activationRadius) < 0 || number(d.separationRadius) < 0)
		report("error", "EntityDefinition.activationRadius", "activationRadius and separationRadius can't be negative");
	if(Array.isArray(d.hitbox) || (isObject(d.hitbox) && ["x", "y", "z"].some(a => number(d.hitbox[a]) <= 0)))
		report("warning", "EntityDefinition.hitbox", "Every side of the hitbox should be bigger than 0");

	// Perceptions
	const perceptions = Array.isArray(d.perception) ? d.perception : [];
	if(perceptions.length > MAX_PERCEPTIONS)
		report("error", "EntityDefinition.perception", `At most ${MAX_PERCEPTIONS} perceptions`);
	const seenPerceptions = new Set();
	perceptions.forEach((p, i) => {
		const at = `EntityDefinition.perception[${elementName(p, i)}]`;
		if(!isObject(p))
			return;
		if(!p.name)
			report("error", at, `Perception ${i} has no name`);
		else if(seenPerceptions.has(p.name))
			report("error", at, `Perception ${p.name} is declared twice`);
		seenPerceptions.add(p.name);
		if(number(p.range) <= 0)
			report("error", at + ".range", "range must be bigger than 0");
		if(p.tracksTarget && number(p.memorySeconds) <= 0)
			report("error", at + ".memorySeconds", "tracksTarget needs a memorySeconds bigger than 0");
		if(!Array.isArray(p.targets) || p.targets.length === 0)
			report("error", at + ".targets", "A perception needs at least one target");
		for(const [, fp] of collect(p.filters, at + ".filters", v => v.type === "MergeableStack"))
			if(type !== "DROP")
				report("error", fp, "MergeableStack only works on DROPs");
	});

	// Movement
	const seenMovement = new Set();
	movement.forEach((m, i) => {
		const at = `EntityDefinition.movement[${i}]`;
		if(seenMovement.has(m.type))
			report("error", at, `Movement ${m.type} is declared twice`);
		seenMovement.add(m.type);
		if(m.type === "Walk" && number(m.runMultiplier) < 0)
			report("error", at + ".runMultiplier", "runMultiplier can't be negative");
		if(m.type === "Jump" && number(m.height) < 1)
			report("error", at + ".height", "height must be at least 1");
		if(m.type === "Fall" && number(m.maxHeight) < 1)
			report("error", at + ".maxHeight", "maxHeight must be at least 1");
	});

	// Body
	if(body && body.type === "WalkerBody"){
		const at = "EntityDefinition.body";
		if(!walk)
			report("error", at, "A WalkerBody needs a Walk movement");
		if(!has(d, "terrainVision"))
			report("error", at, "A WalkerBody needs a terrainVision");
		if(number(body.gravity) <= 0 || number(body.maxFallSpeed) <= 0)
			report("error", at + ".gravity", "gravity and maxFallSpeed must be bigger than 0");
		if(number(body.acceleration) <= 0 || number(body.drag) <= 0)
			report("error", at + ".acceleration", "acceleration and drag must be bigger than 0 (players use 2.4 and 3.5)");
		if(number(body.stopMomentum) <= 0 || number(body.stopMomentum) >= 1)
			report("error", at + ".stopMomentum", "stopMomentum must be bigger than 0 and smaller than 1 (players use 0.3)");
	}
	if(body && body.type === "ProjectileBody" && !has(d, "terrainVision"))
		report("error", "EntityDefinition.body", "A ProjectileBody needs a terrainVision");

	// Terrain vision
	const vision = isObject(d.terrainVision) ? d.terrainVision : null;
	if(vision && vision.type === "Box"){
		const at = "EntityDefinition.terrainVision";
		const hitbox = isObject(d.hitbox) ? d.hitbox : {x: 0, y: 0, z: 0};
		const neededH = Math.ceil(Math.max(number(hitbox.x), number(hitbox.z)) * 0.5) + 1;
		const neededUp = Math.ceil(number(hitbox.y)) + (jump ? number(jump.height) : 0);
		const neededDown = (fall ? number(fall.maxHeight) : 0) + 1;
		const neededV = Math.max(neededUp, neededDown);
		if(number(vision.radiusHorizontal) < 0 || number(vision.radiusVertical) < 0)
			report("error", at, "The radii can't be negative");
		else if(walk && (number(vision.radiusHorizontal) < neededH || number(vision.radiusVertical) < neededV))
			report("error", at, `A walking body needs a terrainVision of at least ${neededH} horizontally and ${neededV} vertically (hitbox, Jump height and Fall maxHeight)`);
	}

	// Pathing
	if(isObject(d.pathing)){
		const p = d.pathing;
		const at = "EntityDefinition.pathing";
		for(const [key, max] of Object.entries(PATH_LIMITS)){
			if(number(p[key]) < 1 || number(p[key]) > max)
				report("error", at + "." + key, `${key} must be between 1 and ${max}`);
		}
		if(!walk)
			report("error", at, "An entity needs a Walk movement to find paths");
		if(number(p.liquidCost) < 0)
			report("error", at + ".liquidCost", "liquidCost can't be negative");
	}

	// Actions that only some entities can use
	for(const [action, at] of collect(d.brain, "EntityDefinition.brain", v => typeof v.type === "string" && schema.classOf("action", v.type))){
		if((action.type === "ClearOwner" || action.type === "MergeStack") && type !== "DROP")
			report("error", at, `${action.type} only works on DROPs`);
		if(action.type === "PickupItem" && type !== "PLAYER")
			report("error", at, "PickupItem only works on PLAYERs");
		if(action.type === "Wander" || action.type === "GoToEntity"){
			if(!isMob || !body || body.type !== "WalkerBody")
				report("error", at, `Only MOBs with a WalkerBody can use ${action.type}`);
			if(!has(d, "pathing"))
				report("error", at, `${action.type} needs a pathing profile`);
		}
		if(action.type === "Wander" && number(action.strideDistance) <= WANDER_SNAP_MARGIN)
			report("error", at + ".strideDistance", `strideDistance must be bigger than ${WANDER_SNAP_MARGIN}`);
	}

	if(isObject(d.stats))
		checkStats(d.stats, report);
	if(isObject(d.brain) && d.brain.type === "StateMachine")
		checkStateMachine(d.brain, schema, report);
	if(isObject(d.model))
		checkModel(d.model, d.brain, report);
}

function checkStats(s, report){
	const at = "EntityDefinition.stats";
	for(const key of keys(s)){
		const v = s[key];
		if(typeof v !== "number" || key === "damageReductionMultiplier")
			continue;
		if(STAT_BARS.includes(key)){
			if(v < 0 || v > USHORT_MAX)
				report("error", at + "." + key, `${key} must be between 0 and ${USHORT_MAX}`);
		}
		else if(v < SHORT_MIN || v > SHORT_MAX)
			report("error", at + "." + key, `${key} must be between ${SHORT_MIN} and ${SHORT_MAX}`);
	}
	if(has(s, "health") && s.health === 0)
		report("error", at + ".health", "health must be bigger than 0");
	if(!has(s, "health") && 20 * number(s.vitality) + 20 <= 0)
		report("error", at + ".vitality", "The health derived from vitality (20 × vitality + 20) must be bigger than 0");
	if(has(s, "damageReductionMultiplier") && number(s.damageReductionMultiplier) < 0)
		report("error", at + ".damageReductionMultiplier", "damageReductionMultiplier can't be negative");
}

function checkStateMachine(brain, schema, report){
	const at = "EntityDefinition.brain";
	const states = Array.isArray(brain.states) ? brain.states.filter(isObject) : [];
	const byName = new Map();

	if(states.length === 0){
		report("error", at + ".states", "The state machine has no states");
		return;
	}

	states.forEach((s, i) => {
		const sp = `${at}.states[${elementName(s, i)}]`;
		if(!s.name)
			report("error", sp, `State ${i} has no name`);
		else if(byName.has(s.name))
			report("error", sp, `State ${s.name} is declared twice`);
		else
			byName.set(s.name, s);
	});

	if(brain.initialState && !byName.has(brain.initialState))
		report("error", at + ".initialState", `State ${brain.initialState} doesn't exist`);
	if(!brain.initialState)
		report("warning", at + ".initialState", `No initialState: it starts in ${states[0].name || "the first state"}`);

	// Death isn't a brain state any more: every MOB dies by itself (AbstractAI.TickDeath), tuned by the entity's death block
	if(has(brain, "deathState"))
		report("warning", at + ".deathState", "deathState is no longer used: MOBs die by themselves (the entity's death block and the model's deathAnimation)");

	for(const s of states){
		const sp = `${at}.states[${s.name || "?"}]`;

		// Parents: must exist and not loop
		const visited = new Set([s.name]);
		for(let p = s.parent; p; p = byName.has(p) ? byName.get(p).parent : null){
			if(!byName.has(p)){
				report("error", sp + ".parent", `State ${p} doesn't exist`);
				break;
			}
			if(visited.has(p)){
				report("error", sp + ".parent", `The parents of state ${s.name} form a loop`);
				break;
			}
			visited.add(p);
		}

		if(s.initialChild){
			const child = byName.get(s.initialChild);
			if(!child)
				report("error", sp + ".initialChild", `State ${s.initialChild} doesn't exist`);
			else if(child.parent !== s.name)
				report("error", sp + ".initialChild", `initialChild ${s.initialChild} of ${s.name} isn't its child`);
		}

		if(isObject(s.action) && s.action.type){
			const entry = schema.typeEntry("action", s.action.type);
			if(entry && entry.durative === false)
				report("warning", sp + ".action", `${s.action.type} is instant: a state's action normally runs over time (it finishes at once)`);
		}

		checkRules(s.rules, sp + ".rules", byName, schema, report);
	}

	checkRules(brain.anyState, at + ".anyState", byName, schema, report);

	// initialChild chains must end
	for(const s of states){
		const seen = new Set();
		for(let c = s; c && c.initialChild; c = byName.get(c.initialChild)){
			if(seen.has(c.name)){
				report("error", `${at}.states[${s.name}].initialChild`, "The initialChild chain forms a loop");
				break;
			}
			seen.add(c.name);
		}
	}
}

function checkRules(rules, path, byName, schema, report){
	if(!Array.isArray(rules))
		return;
	rules.forEach((r, i) => {
		const rp = `${path}[${i}]`;
		if(!isObject(r))
			return;
		if(!has(r, "trigger"))
			report("error", rp, "The rule has no trigger");
		if(r.goto && !byName.has(r.goto))
			report("error", rp + ".goto", `State ${r.goto} doesn't exist`);
		if(!r.goto && !has(r, "action"))
			report("warning", rp, "The rule has no action and no goto: it does nothing");
		if(isObject(r.action) && r.action.type){
			const entry = schema.typeEntry("action", r.action.type);
			if(entry && entry.durative)
				report("error", rp + ".action", `Rules can only fire instant actions. Put ${r.action.type} in a state and goto it`);
		}
		if(number(r.cooldownSeconds) < 0)
			report("error", rp + ".cooldownSeconds", "cooldownSeconds can't be negative");
		if(isObject(r.trigger) && r.trigger.type === "TargetInRange"){
			const min = number(r.trigger.minDistance);
			if(min < 0 || min > number(r.trigger.distance))
				report("error", rp + ".trigger.minDistance", "minDistance must be between 0 and distance");
		}
	});
}

function checkModel(m, brain, report){
	const at = "EntityDefinition.model";
	if(!m.modelPath)
		report("error", at + ".modelPath", "A model needs a modelPath");
	if(m.isTransparent === true && !m.material)
		report("error", at + ".material", "isTransparent needs a material, whose transparent variant is its path + Transparent");

	for(const key of keys(m)){
		if(key.endsWith("Color") && typeof m[key] === "string" && m[key] !== "" && !COLOR.test(m[key]))
			report("error", at + "." + key, `${m[key]} isn't a color. Use #RRGGBB`);
	}

	const expressions = Array.isArray(m.expressions) ? m.expressions.filter(isObject) : [];
	if(m.faceTexture){
		if(!isObject(m.faceRect) || number(m.faceRect.size) <= 0)
			report("error", at + ".faceRect", "A faceTexture needs a faceRect with a size");
		if(expressions.length === 0)
			report("error", at + ".expressions", "A faceTexture needs at least one expression");
	}
	const seenExpressions = new Set();
	expressions.forEach((e, i) => {
		const ep = `${at}.expressions[${elementName(e, i)}]`;
		if(!e.name)
			report("error", ep, "An expression has no name");
		else if(seenExpressions.has(e.name))
			report("error", ep, `Expression ${e.name} is declared twice`);
		seenExpressions.add(e.name);
		if(number(e.frame) < 0)
			report("error", ep + ".frame", `Expression ${e.name} has a negative frame`);
	});

	const stances = Array.isArray(m.stances) ? m.stances.filter(isObject) : [];
	const seenStances = new Set();
	stances.forEach((s, i) => {
		const sp = `${at}.stances[${elementName(s, i)}]`;
		if(!s.name)
			report("error", sp, "A stance has no name");
		else if(seenStances.has(s.name))
			report("error", sp, `Stance ${s.name} is declared twice`);
		seenStances.add(s.name);
		if(!s.idle || !s.move)
			report("error", sp, `Stance ${s.name} needs an idle and a move animator state`);
		if(has(s, "moveAnimationSpeed") && number(s.moveAnimationSpeed) <= 0)
			report("error", sp + ".moveAnimationSpeed", `Stance ${s.name} needs a moveAnimationSpeed bigger than 0`);
	});
	if(m.animatorController && stances.length === 0)
		report("error", at + ".stances", "An animatorController needs at least one stance");

	const trails = Array.isArray(m.trails) ? m.trails : [];
	trails.forEach((t, i) => {
		const tp = `${at}.trails[${i}]`;
		if(!isObject(t)){
			report("error", tp, `Trail ${i} is empty`);
			return;
		}
		if(!t.state)
			report("error", tp + ".state", `Trail ${i} needs the animator state it's drawn in`);
		if(number(t.start) < 0 || number(t.end) > 1 || number(t.start) >= number(t.end))
			report("error", tp, `Trail ${i} needs 0 <= start < end <= 1`);
		if(!t.anchor)
			report("error", tp + ".anchor", `Trail ${i} needs the anchor whose bone it follows`);
		const tip = isObject(t.tipOffset) ? t.tipOffset : {};
		if(number(tip.x) === 0 && number(tip.y) === 0 && number(tip.z) === 0)
			report("error", tp + ".tipOffset", `Trail ${i} needs a tipOffset`);
		if(!t.profile)
			report("error", tp + ".profile", `Trail ${i} needs a profile (Resources/VFX/Trails)`);
	});

	const swings = Array.isArray(m.swingSounds) ? m.swingSounds : [];
	swings.forEach((s, i) => {
		const sp = `${at}.swingSounds[${i}]`;
		if(!isObject(s)){
			report("error", sp, `Swing sound ${i} is empty`);
			return;
		}
		if(!s.state)
			report("error", sp + ".state", `Swing sound ${i} needs the animator state it's heard in`);
		if(number(s.time) < 0 || number(s.time) >= 1)
			report("error", sp + ".time", `Swing sound ${i} needs 0 <= time < 1`);
		if(!s.attack)
			report("error", sp + ".attack", `Swing sound ${i} needs the attack whose swing is heard`);
	});

	if(m.hurtVolume !== undefined && (number(m.hurtVolume) < 0 || number(m.hurtVolume) > 5))
		report("warning", at + ".hurtVolume", "hurtVolume goes from 0 to 5");
	if(m.deathVolume !== undefined && (number(m.deathVolume) < 0 || number(m.deathVolume) > 5))
		report("warning", at + ".deathVolume", "deathVolume goes from 0 to 5");

	const idle = m.idleSounds;
	if(isObject(idle) && Array.isArray(idle.sounds) && idle.sounds.length > 0){
		if(!(number(idle.minSeconds) > 0) || !(number(idle.maxSeconds) >= number(idle.minSeconds)))
			report("error", at + ".idleSounds", "idleSounds needs 0 < minSeconds <= maxSeconds");
		if(idle.volume !== undefined && (number(idle.volume) < 0 || number(idle.volume) > 5))
			report("warning", at + ".idleSounds.volume", "idleSounds: the volume goes from 0 to 5");
	}

	const states = isObject(brain) && Array.isArray(brain.states) ? brain.states : [];
	if(states.length > MAX_STATES)
		report("error", "EntityDefinition.brain.states", `Entities with a model can have at most ${MAX_STATES} brain states (they're sent to clients in one byte)`);
}

// Spawning ----------------------------------------------------------------------

function isRange(v){
	return Array.isArray(v) && v.length === 2 && v.every(x => typeof x === "number" && x >= 0 && x <= 1) && v[0] <= v[1];
}

function checkSpawnTable(t, info, report){
	const refs = info.refs || {};
	const noise = Array.isArray(t.noise) ? t.noise : [];

	if(!t.category)
		report("error", "SpawnTable.category", "category is empty: use HOSTILE, PASSIVE, AMBIENT or AQUATIC");
	if(!t.layer)
		report("error", "SpawnTable.layer", "layer is empty: use SURFACE, UNDERGROUND, HELL or CORE");

	if(noise.length === 0)
		report("error", "SpawnTable.noise", "noise needs at least one box");
	noise.forEach((box, i) => {
		if(isObject(box) && (!isRange(box.danger) || !isRange(box.wildness)))
			report("error", `SpawnTable.noise[${i}]`, "danger and wildness must be [min, max] between 0 and 1, with min <= max");
	});

	const rules = Array.isArray(t.rules) ? t.rules : [];
	if(rules.length === 0)
		report("info", "SpawnTable.rules", "The table has no rules: nothing spawns in its regions");

	rules.forEach((r, i) => {
		const at = `SpawnTable.rules[${i}]`;
		if(!isObject(r))
			return;
		const categories = refs.MOB_CATEGORY || {};
		if(r.entity && refs.ENTITY && !refs.ENTITY.includes(r.entity))
			report("error", at + ".entity", `${r.entity} isn't an entity of ENTITY_LIST`);
		else if(r.entity && refs.MOB && !refs.MOB.includes(r.entity))
			report("error", at + ".entity", `${r.entity} isn't a MOB. Only MOBs spawn naturally`);
		else if(r.entity && r.entity in categories){
			if(!categories[r.entity])
				report("error", at + ".entity", `${r.entity} has no spawnCategory, so it can't spawn naturally`);
			else if(t.category && categories[r.entity] !== t.category)
				report("error", at + ".entity", `${r.entity} is ${categories[r.entity]}, but the table is ${t.category}`);
		}
		if(number(r.weight) < 1)
			report("error", at + ".weight", "weight must be at least 1");
		if(number(r.groupMin) < 1 || number(r.groupMax) < number(r.groupMin))
			report("error", at + ".groupMin", "groupMin must be at least 1 and groupMax at least groupMin");
		if(number(r.capPerCell) < 0)
			report("error", at + ".capPerCell", "capPerCell can't be negative (0 means no cap of its own)");
		if(r.placement === "SURFACE" && t.layer && t.layer !== "SURFACE")
			report("error", at + ".placement", "SURFACE placement only works in tables of the SURFACE layer");

		for(const [c, cp] of collect(r.conditions, at + ".conditions", v => typeof v.type === "string"))
			checkCondition(c, cp, report);

		// Top-level Height conditions must overlap
		const top = (Array.isArray(r.conditions) ? r.conditions : []).filter(c => isObject(c) && c.type === "Height");
		if(top.length > 1 && Math.max(...top.map(c => number(c.min))) > Math.min(...top.map(c => number(c.max, CHUNK_DEPTH - 1))))
			report("error", at + ".conditions", "Its Height conditions don't overlap");
	});
}

function checkCondition(c, at, report){
	switch(c.type){
		case "Any":
			if(!Array.isArray(c.conditions) || c.conditions.length === 0)
				report("error", at, "Any has no conditions");
			break;
		case "Not":
			if(!isObject(c.condition))
				report("error", at, "Not has no condition");
			break;
		case "Biome":
			if(!Array.isArray(c.biomes) || c.biomes.length === 0)
				report("error", at, "biomes is empty");
			break;
		case "GroundBlock":
			if(!Array.isArray(c.blocks) || c.blocks.length === 0)
				report("error", at, "blocks is empty");
			break;
		case "Height":{
			const min = number(c.min), max = number(c.max);
			if(min < 0 || max > CHUNK_DEPTH - 1 || min > max)
				report("error", at, `min and max must be between 0 and ${CHUNK_DEPTH - 1}, with min <= max`);
			break;
		}
		case "Light":{
			const pairs = [[number(c.naturalMin), number(c.naturalMax, LIGHT_MAX)], [number(c.extraMin), number(c.extraMax, LIGHT_MAX)]];
			if(pairs.some(([a, b]) => a < 0 || b > LIGHT_MAX || a > b))
				report("error", at, `Light ranges go from 0 to ${LIGHT_MAX}, with min <= max`);
			break;
		}
		case "TimeOfDay":
			if(!c.from || !c.to)
				report("error", at, "from and to are needed, as \"HH:MM\"");
			else if(!TIME.test(c.from) || !TIME.test(c.to))
				report("error", at, `${TIME.test(c.from) ? c.to : c.from} isn't a time. Use "HH:MM", from 00:00 to 23:59`);
			else if(c.from === c.to)
				report("error", at, "from and to are the same time");
			break;
	}
}

// Combat ----------------------------------------------------------------------------

function checkAttack(a, report){
	const at = "AttackDefinition";
	const delivery = isObject(a.delivery) ? a.delivery : null;
	const effects = Array.isArray(a.effects) ? a.effects : [];

	if(!Array.isArray(a.targets) || a.targets.length === 0)
		report("error", at + ".targets", "targets needs at least one EntityType: it would hit nothing");
	if(Array.isArray(a.relations) && a.relations.includes("SELF"))
		report("error", at + ".relations", "SELF isn't a relation: use hitSelf for the attacker itself");
	if(number(a.cooldownSeconds) < 0)
		report("error", at + ".cooldownSeconds", "cooldownSeconds can't be negative");
	if(number(a.releaseSeconds) < 0 || number(a.releaseSeconds) > number(a.cooldownSeconds))
		report("error", at + ".releaseSeconds", "releaseSeconds must be between 0 and cooldownSeconds");
	if(a.voxelDamage !== undefined && a.voxelDamage !== "" && a.voxelDamage !== "FALLBACK" && a.voxelDamage !== "NEVER")
		report("error", at + ".voxelDamage", "voxelDamage must be FALLBACK or NEVER");
	if(!delivery)
		report("error", at + ".delivery", "The attack has no delivery");
	else if(delivery.type === "Melee"){
		if(number(delivery.reach) <= 0)
			report("error", at + ".delivery.reach", "reach must be bigger than 0");
		if(number(delivery.angle) <= 0 || number(delivery.angle) > 360)
			report("error", at + ".delivery.angle", "angle must be bigger than 0 and at most 360");
		if(number(delivery.height) < 0)
			report("error", at + ".delivery.height", "height can't be negative");
		if(number(delivery.maxTargets) < 0)
			report("error", at + ".delivery.maxTargets", "maxTargets can't be negative (0: no limit)");
	}
	else if(delivery.type === "Projectile"){
		const dp = at + ".delivery";
		const range = number(delivery.throwRange);
		if(number(delivery.speed) < 0 || range < 0 || (number(delivery.speed) > 0) === (range > 0))
			report("error", dp + ".speed", "A projectile needs either speed or throwRange, bigger than 0");
		if(range > 0 && number(delivery.gravity) <= 0)
			report("error", dp + ".gravity", "throwRange needs gravity, or it would never land");
		// Left out, launchOffset is 0.5
		if(range > 0 && range <= (delivery.launchOffset === undefined ? 0.5 : number(delivery.launchOffset)))
			report("error", dp + ".throwRange", "throwRange must be bigger than launchOffset");
		if(range > 0 && delivery.aimArc)
			report("error", dp + ".aimArc", "aimArc needs a speed, not a throwRange");
		if(delivery.rangeAttribute && (range <= 0 || number(delivery.rangeStep) <= 0 || number(delivery.rangePerStep) <= 0))
			report("error", dp + ".rangeAttribute", "rangeAttribute needs throwRange, rangeStep and rangePerStep, all bigger than 0");
		if(number(delivery.gravity) < 0)
			report("error", dp + ".gravity", "gravity can't be negative (0: flies straight)");
		if(number(delivery.radius) < 0)
			report("error", dp + ".radius", "radius can't be negative");
		if(number(delivery.maxDistance) <= 0)
			report("error", dp + ".maxDistance", "maxDistance must be bigger than 0");
		if(number(delivery.maxTargets) < 0)
			report("error", dp + ".maxTargets", "maxTargets can't be negative (0: no limit)");
		if(number(delivery.launchOffset) < 0)
			report("error", dp + ".launchOffset", "launchOffset can't be negative");
		if([delivery.item, delivery.texture, delivery.prefab, delivery.thrownItem].filter(v => !!v).length !== 1)
			report("error", dp, "A projectile needs exactly one of item, texture, prefab or thrownItem: it's how clients draw it");
		if(number(delivery.gravity) > 0 && number(delivery.speed) > 0){
			const reach = number(delivery.speed) * number(delivery.speed) / number(delivery.gravity);
			if(reach < number(delivery.maxDistance) * 0.25)
				report("info", dp, `On flat ground it reaches only about ${reach.toFixed(1)} blocks (speed\u00b2 / gravity)`);
		}
	}
	if(effects.length === 0)
		report("error", at + ".effects", "The attack has no effects: it would do nothing");

	effects.forEach((e, i) => {
		const ep = `${at}.effects[${i}]`;
		if(!isObject(e))
			return;
		if((e.type === "Damage" || e.type === "Heal") && (!Array.isArray(e.terms) || e.terms.length === 0))
			report("error", ep + ".terms", `A ${e.type} effect needs at least one term: its amount would always be 0`);
		if(e.type === "Damage" && number(e.poise) < 0)
			report("error", ep + ".poise", "poise can't be negative");
		if(e.type === "Knockback" && number(e.force) === 0 && number(e.up) === 0)
			report("warning", ep, "force and up are both 0: it pushes nothing");
	});
}

function checkFactions(f, report){
	const at = "FactionConfig";
	const factions = Array.isArray(f.factions) ? f.factions : [];
	const known = new Set();

	factions.forEach((name, i) => {
		if(known.has(name))
			report("error", `${at}.factions[${i}]`, `Faction ${name} is declared twice`);
		known.add(name);
	});

	(Array.isArray(f.relations) ? f.relations : []).forEach((r, i) => {
		const rp = `${at}.relations[${i}]`;
		if(!isObject(r))
			return;
		for(const key of ["from", "to"]){
			if(!known.has(r[key]))
				report("error", `${rp}.${key}`, `Faction ${r[key] || "(empty)"} isn't in factions`);
		}
		if(r.from === r.to && r.relation !== "ALLY")
			report("warning", rp, "A faction is ALLY to itself unless this relation changes it");
	});
}

function checkCombatConfig(c, report){
	const at = "CombatConfig";

	if(!(number(c.playerRespawnSeconds) > 0))
		report("error", at + ".playerRespawnSeconds", "playerRespawnSeconds must be more than 0");
	if(number(c.poiseRegenDelaySeconds) < 0 || number(c.poiseRegenPerSecond) < 0 || number(c.staggerSeconds) < 0)
		report("error", at, "poiseRegenDelaySeconds, poiseRegenPerSecond and staggerSeconds can't be negative");

	const barTimes = ["enemyBarDistance", "enemyBarHurtSeconds", "enemyBarFadeSeconds", "damageTrailDelaySeconds", "damageTrailSeconds", "poiseHideSeconds"];

	for(const field of barTimes){
		if(number(c[field]) < 0)
			report("error", at + "." + field, field + " can't be negative");
	}
	if(number(c.lowHealthFraction) < 0 || number(c.lowHealthFraction) > 1)
		report("error", at + ".lowHealthFraction", "lowHealthFraction must be between 0 and 1");
	if(number(c.voxelNonBreakMultiplier) < 0 || number(c.voxelNonBreakMultiplier) > 1)
		report("error", at + ".voxelNonBreakMultiplier", "voxelNonBreakMultiplier must be between 0 and 1");
	if(number(c.voxelMissingLevelMultiplier) < 0 || number(c.voxelMissingLevelMultiplier) > 1)
		report("error", at + ".voxelMissingLevelMultiplier", "voxelMissingLevelMultiplier must be between 0 and 1");

	for(const field of ["deathFallSeconds", "corpseSeconds", "sinkSeconds", "sinkExtraDepth"]){
		if(number(c[field]) < 0)
			report("error", at + "." + field, field + " can't be negative");
	}
}

function checkSpawningConfig(s, report){
	const at = "SpawningConfig";
	const cell = number(s.cellChunks);
	const region = number(s.regionChunks);

	if(cell < 1)
		report("error", at + ".cellChunks", "cellChunks must be at least 1");
	else if(region % cell !== 0 || region < cell)
		report("error", at + ".regionChunks", "regionChunks must be a multiple of cellChunks, so cells never cross regions");
	if(number(s.blendBlocks) < 0 || number(s.blendBlocks) > region * 16 / 2)
		report("error", at + ".blendBlocks", "blendBlocks must be between 0 and half the size of a region");
	if(number(s.maxAttemptsPerTick) < 1)
		report("error", at + ".maxAttemptsPerTick", "maxAttemptsPerTick must be at least 1");
	if(number(s.minPlayerDistance) < 0 || number(s.groupRadius) < 0)
		report("error", at + ".minPlayerDistance", "minPlayerDistance and groupRadius can't be negative");
	if(number(s.playerRadiusCells) < 0)
		report("error", at + ".playerRadiusCells", "playerRadiusCells can't be negative (0 spawns only in the player's own cell)");

	const seen = new Set();
	(Array.isArray(s.categories) ? s.categories : []).forEach((c, i) => {
		const cp = `${at}.categories[${elementName(c, i)}]`;
		if(!isObject(c))
			return;
		if(seen.has(c.name))
			report("error", cp, `Category ${c.name} is declared twice`);
		seen.add(c.name);
		if(number(c.capPerCell) < 0 || number(c.attemptsPerCellPerMinute) < 0)
			report("error", cp, "capPerCell and attemptsPerCellPerMinute can't be negative");
		if(number(c.noiseScale) <= 0)
			report("error", cp + ".noiseScale", "noiseScale must be bigger than 0");
	});
}
