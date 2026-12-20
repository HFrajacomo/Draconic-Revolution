/*
The AI Editor's page: the sidebar of documents and presets, the tabs of the open document, saving, import and export, and the issues panel
	Documents come from the server annotated with their comments (see model.js), and go back the same way, so comments survive
*/
import {api, query} from "./api.js";
import {Schema} from "./schema.js";
import {h, renderFields, renderField} from "./forms.js";
import {validate} from "./validate.js";
import {isObject, meta, has, clone, setOrdered, setComment} from "./model.js";
import {renderBrainGraph, newGraphUI, hasGraph, selectPath, flushLayout} from "./graph.js";
import {renderNoiseMap} from "./noisemap.js";

const NAME_PATTERN = /^[A-Za-z0-9_][A-Za-z0-9_ \-]*$/;
const RAW_TAB = "$raw";
const GENERAL_TAB = "$general";
const NOISEMAP_TAB = "$noisemap";
const BRAIN_TAB = "brain";

const state = {
	schema: null,
	refs: {},
	documents: [],
	presets: [],
	current: null,		// {mode: "document" | "preset", cls, name, originalName, value, snapshot, tab, slot, description}
	issues: [],
	validateTimer: 0,
	// Documents and presets left with unsaved changes, kept open in memory: key (keyOf) -> the same object as state.current had
	drafts: new Map(),
	draftCounter: 0,
	sidebarDirty: false
};

const $ = id => document.getElementById(id);

// Start -------------------------------------------------------------------------

async function init(){
	try{
		const [schema, refs, documents, presets] = await Promise.all([api("GET", "/api/schema"), api("GET", "/api/refs"),
			api("GET", "/api/documents"), api("GET", "/api/presets")]);
		state.schema = new Schema(schema);
		state.refs = refs;
		state.documents = documents;
		state.presets = presets;
	}
	catch(e){
		$("content").replaceChildren(h("div", {class: "empty error"}, "Can't reach the AI Editor server: " + e.message,
			h("p", {}, "Run DevScripts/AIEditor/run_ai_editor.bat (or python ai_editor.py) and reload this page.")));
		return;
	}

	renderBanner();
	renderSidebar();
	renderToolbar();
	bindKeys();

	if(!(await openFromHash()))
		renderWelcome();
}

function renderBanner(){
	const schema = state.schema;
	const banner = $("banner");

	if(schema.missing)
		banner.replaceChildren(h("span", {}, "⚠ No schema yet. Open the project in Unity: it exports DevScripts/AIEditor/schema/ai_schema.json after compiling ",
			"(or use Editor Tools > AI Editor > Export Schema). Until then, only the Raw JSON tab works."));
	else if(schema.stale)
		banner.replaceChildren(h("span", {}, "⚠ The schema is older than the AI scripts: AI code changed since Unity last exported it. ",
			"Let Unity compile (or use Editor Tools > AI Editor > Export Schema), then "), h("button", {class: "small", onclick: () => location.reload()}, "reload"));
	else{
		banner.replaceChildren();
		banner.hidden = true;
		return;
	}
	banner.hidden = false;
}

function renderWelcome(){
	$("tabs").replaceChildren();
	$("issues").replaceChildren();
	$("content").replaceChildren(h("div", {class: "empty"},
		h("h2", {}, "Draconic Revolution AI Editor"),
		h("p", {}, "Pick an entity, a spawn table or the spawning settings on the left, or create a new one."),
		h("p", {}, "Every element (a body, a terrain vision, a perception, a brain, a state, a rule, a spawn rule…) can be saved as a preset (★) and inserted as a copy into other files."),
		h("p", {class: "muted"}, state.schema.missing ? "" : `Schema exported ${state.schema.raw.generated || "?"} · ${Object.keys(state.schema.classes).length} classes · ${state.schema.raw.kinds.reduce((n, k) => n + k.types.length, 0)} types`)));
	updateTitle();
}

// Sidebar -----------------------------------------------------------------------

function renderSidebar(){
	const side = $("sidebar");
	const current = state.current;
	const scroll = side.scrollTop;
	state.sidebarDirty = isDirty();
	side.replaceChildren();

	for(const doc of state.documents){
		const folder = doc.path.endsWith("/");
		const section = h("section", {},
			h("h3", {}, doc.title, folder ? h("button", {class: "small", title: "Create a new " + doc.class, onclick: () => newDocument(doc)}, "+ New") : null));
		const list = h("ul", {});

		for(const item of doc.items || []){
			const active = current && current.mode === "document" && current.cls === doc.class && current.originalName === item.name;
			list.append(h("li", {class: active ? "active" : "", onclick: () => openDocument(doc.class, item.name, item)},
				h("span", {class: "name"}, item.name),
				unsavedMark(`doc/${doc.class}/${item.name}`),
				!item.listed ? h("span", {class: "badge", title: `Not in ${doc.listFile}: the game doesn't load it. Saving adds it`}, "unlisted") : null,
				!item.exists ? h("span", {class: "badge bad", title: "Listed, but the file doesn't exist"}, "no file") : null));
		}
		// New documents that were never saved
		for(const draft of openDrafts(d => d.mode === "document" && d.cls === doc.class && d.originalName === null)){
			list.append(h("li", {class: draft === current ? "active" : "", onclick: () => openDraft(draft)},
				h("span", {class: "name"}, (isObject(draft.value) && draft.value.name) || draft.name || "new"),
				unsavedMark(keyOf(draft)),
				h("span", {class: "badge", title: "Not saved yet: it has no file"}, "new")));
		}
		section.append(list);
		side.append(section);
	}

	// Presets, grouped by what they can be inserted as
	const section = h("section", {class: "presets"},
		h("h3", {}, "Preset library", state.schema.missing ? null : h("button", {class: "small", title: "Create a new preset", onclick: newPreset}, "+ New")));
	const groups = new Map();

	for(const preset of state.presets){
		if(!groups.has(preset.slot))
			groups.set(preset.slot, []);
		groups.get(preset.slot).push(preset);
	}
	// New presets that were never saved
	for(const draft of openDrafts(d => d.mode === "preset" && d.originalName === null)){
		if(!groups.has(draft.slot))
			groups.set(draft.slot, []);
		groups.get(draft.slot).push({slot: draft.slot, name: draft.name || "new", description: draft.description, draft});
	}

	if(groups.size === 0)
		section.append(h("p", {class: "muted"}, "No presets yet. Use ★ on any element to save one."));

	for(const [slot, presets] of [...groups.entries()].sort((a, b) => label(a[0]).localeCompare(label(b[0])))){
		section.append(h("h4", {}, label(slot)));
		const list = h("ul", {});
		for(const preset of presets){
			if(preset.draft){
				list.append(h("li", {class: preset.draft === current ? "active" : "", title: preset.description || "", onclick: () => openDraft(preset.draft)},
					h("span", {class: "name"}, preset.name), unsavedMark(keyOf(preset.draft)), h("span", {class: "badge", title: "Not saved yet"}, "new")));
				continue;
			}
			const active = current && current.mode === "preset" && current.slot === slot && current.originalName === preset.name;
			list.append(h("li", {class: active ? "active" : "", title: preset.description || "", onclick: () => openPreset(preset)},
				h("span", {class: "name"}, preset.name), unsavedMark(`preset/${slot}/${preset.name}`)));
		}
		section.append(list);
	}

	side.append(section);
	side.scrollTop = scroll;
}

// The ● next to a sidebar entry with unsaved changes (the open document's, or a kept draft's)
function unsavedMark(key){
	const c = state.current;
	const dirty = c && keyOf(c) === key ? isDirty() : (state.drafts.has(key) && isDirtyDoc(state.drafts.get(key)));
	return dirty ? h("span", {class: "unsaved", title: "Unsaved changes: they're kept while you look at other files. Save or Revert it"}, "●") : null;
}

// Drafts for the sidebar, with the open document if it matches too (a new document shows up while it's edited)
function openDrafts(filter){
	const list = [...state.drafts.values()];
	if(state.current && !list.includes(state.current))
		list.push(state.current);
	return list.filter(filter);
}

function label(slot){
	return state.schema.slotLabel(slot);
}

// Opening and creating ---------------------------------------------------------------

function isDirty(){
	return isDirtyDoc(state.current);
}

function isDirtyDoc(c){
	return !!c && (c.originalName === null || JSON.stringify(c.value) !== c.snapshot || (c.mode === "preset" && c.description !== c.savedDescription));
}

// Where a document or preset is kept while another one is open. New ones get a number until they're saved
function keyOf(c){
	if(c.originalName !== null && c.originalName !== undefined)
		return c.mode === "preset" ? `preset/${c.slot}/${c.originalName}` : `doc/${c.cls}/${c.originalName}`;
	if(!c.draftId)
		c.draftId = ++state.draftCounter;
	return `new/${c.draftId}`;
}

// Leaving the open document: kept in memory when it has unsaved changes, so nothing is lost and nothing is asked
function stashCurrent(){
	const c = state.current;
	if(!c)
		return;
	if(isDirtyDoc(c))
		state.drafts.set(keyOf(c), c);
	else
		state.drafts.delete(keyOf(c));
}

function openDraft(draft){
	if(draft === state.current)
		return;
	stashCurrent();
	setCurrent(draft, true);
}

function anyUnsaved(){
	return isDirty() || [...state.drafts.values()].some(isDirtyDoc);
}

function documentType(cls){
	return state.documents.find(d => d.class === cls) || null;
}

// reload: read the file again even when it's open (Revert)
async function openDocument(cls, name, item = null, reload = false){
	const draft = reload ? null : state.drafts.get(`doc/${cls}/${name}`);
	if(draft){
		openDraft(draft);
		return;
	}
	if(!reload && state.current && state.current.mode === "document" && state.current.cls === cls && state.current.originalName === name)
		return;
	stashCurrent();

	if(item && !item.exists){
		if(confirm(`${name} is listed but has no file. Create it?`))
			startNew(documentType(cls), name, true);
		return;
	}

	try{
		const value = await api("GET", "/api/doc?" + query({class: cls, name}));
		setCurrent({mode: "document", cls, name, originalName: name, value});
	}
	catch(e){
		toast(e.message, "error");
	}
}

async function openFromHash(){
	const parts = decodeURIComponent(location.hash.substring(1)).split("/");

	if(parts[0] === "doc" && parts.length === 3 && documentType(parts[1])){
		await openDocument(parts[1], parts[2]);
		return !!state.current;
	}
	if(parts[0] === "preset" && parts.length === 3){
		const preset = state.presets.find(p => p.slot === parts[1] && p.name === parts[2]);
		if(preset){
			openPreset(preset);
			return true;
		}
	}
	return false;
}

// restored: a kept draft, which keeps its own tab and its unsaved state
function setCurrent(current, restored = false){
	const schema = state.schema;
	if(current.snapshot === undefined)
		current.snapshot = current.originalName === null ? "" : JSON.stringify(current.value);
	current.tab = current.tab || (schema.missing ? RAW_TAB : GENERAL_TAB);

	// Keep the tab when opening another document of the same kind
	if(!restored && state.current && state.current !== current && state.current.cls === current.cls && state.current.mode === current.mode && !schema.missing)
		current.tab = tabsOf(current).some(t => t.id === state.current.tab) ? state.current.tab : current.tab;

	state.current = current;
	history.replaceState(null, "", current.mode === "document"
		? (current.originalName ? `#doc/${current.cls}/${current.originalName}` : "#")
		: (current.originalName ? `#preset/${current.slot}/${current.originalName}` : "#"));
	renderSidebar();
	renderToolbar();
	renderDocument();
}

async function newDocument(doc){
	const answer = await ask(`New ${doc.class}`, [{key: "name", label: "Name (also the file name)", value: ""}]);
	if(!answer)
		return;
	if(!NAME_PATTERN.test(answer.name)){
		toast("Names use letters, digits, _, - and spaces", "error");
		return;
	}
	if((doc.items || []).some(i => i.name === answer.name && i.exists)){
		toast(`${answer.name} already exists`, "error");
		return;
	}
	startNew(doc, answer.name, false);
}

function startNew(doc, name, force){
	const schema = state.schema;
	const value = schema.missing ? {} : schema.newObject(doc.class);

	if(has(value, "name") || schema.field(doc.class, "name"))
		value.name = name;

	// A useful start for new entities: a MOB with stats and a brain with one state
	if(doc.class === "EntityDefinition" && !schema.missing){
		value.entityType = "MOB";
		const stats = schema.field("EntityDefinition", "stats");
		if(!has(value, "stats") && stats){
			setOrdered(value, "stats", schema.newObject(stats.of), schema.order("EntityDefinition"));
			setComment(value, "stats", stats.doc);
		}
		if(isObject(value.brain) && Array.isArray(value.brain.states) && value.brain.states.length === 0 && schema.classOf("action", "Idle")){
			const idle = schema.newObject("StateDef");
			idle.name = "Idle";
			idle.action = schema.newChild("action", "Idle");
			value.brain.states.push(idle);
			value.brain.initialState = "Idle";
		}
	}

	// A new spawn table covers every region until its noise box is narrowed
	if(doc.class === "SpawnTable" && !schema.missing && Array.isArray(value.noise) && value.noise.length === 0 && schema.classDef("SpawnNoiseBox")){
		const box = schema.newObject("SpawnNoiseBox");
		box.danger = [0, 1];
		box.wildness = [0, 1];
		value.noise.push(box);
	}

	const m = meta(value);
	m.header = `/*\n${name}: ${schema.doc(doc.class) || doc.class}\n*/`;
	m.nl = "\n";
	m.eof = true;

	stashCurrent();
	setCurrent({mode: "document", cls: doc.class, name, originalName: force ? name : null, value, isNew: true, snapshot: force ? "" : undefined});
}

function openPreset(preset, reload = false){
	const draft = reload ? null : state.drafts.get(`preset/${preset.slot}/${preset.name}`);
	if(draft){
		openDraft(draft);
		return;
	}
	if(!reload && state.current && state.current.mode === "preset" && state.current.slot === preset.slot && state.current.originalName === preset.name)
		return;
	stashCurrent();
	setCurrent({mode: "preset", cls: null, slot: preset.slot, name: preset.name, originalName: preset.name,
		value: {value: clone(preset.value)}, description: preset.description || "", savedDescription: preset.description || ""});
}

async function newPreset(){
	const schema = state.schema;
	const answer = await ask("New preset", [
		{key: "slot", label: "What it is", type: "select", options: schema.slots().map(s => [s, label(s)]).sort((a, b) => a[1].localeCompare(b[1]))},
		{key: "name", label: "Name", value: ""}]);
	if(!answer)
		return;
	if(!NAME_PATTERN.test(answer.name)){
		toast("Names use letters, digits, _, - and spaces", "error");
		return;
	}
	const [type, what] = answer.slot.split(":");
	const first = type === "kind" ? schema.kindTypes(what)[0] : null;
	const value = type === "kind" ? (first ? schema.newChild(what, first.name) : {}) : schema.newObject(what);
	stashCurrent();
	setCurrent({mode: "preset", cls: null, slot: answer.slot, name: answer.name, originalName: null, value: {value},
		description: "", savedDescription: ""});
}

// Saving, deleting, import and export ---------------------------------------------------

async function save(){
	const c = state.current;
	if(!c)
		return;

	if(c.mode === "preset")
		return savePresetEdit();

	const doc = documentType(c.cls);
	const single = !doc.path.endsWith("/");
	const name = single ? c.name : (c.value.name || "").trim();

	if(!single && !NAME_PATTERN.test(name)){
		toast("The name must be set (letters, digits, _, - and spaces): it's the file's name", "error");
		return;
	}

	const errors = state.issues.filter(i => i.level === "error").length;
	if(errors && !confirm(`${errors} error${errors === 1 ? "" : "s"}: the game won't load this file as it is. Save anyway?`))
		return;

	if(c.originalName && c.originalName !== name){
		const what = doc.appendOnly ? `It keeps its line (and ID) in ${doc.listFile}.` : `Its line in ${doc.listFile} is renamed too.`;
		if(!confirm(`Rename ${c.originalName}.json to ${name}.json? ${what}\nOther files that name ${c.originalName} (spawn tables, presets) aren't changed.`))
			return;
	}

	const draftKey = keyOf(c);
	try{
		const result = await api("PUT", "/api/doc", {class: c.cls, name, originalName: c.originalName, value: c.value});
		state.drafts.delete(draftKey);
		// A layout made before the entity had a file, or kept under its old name, is written under the saved name
		if(c.cls === "EntityDefinition" && c.graph)
			await flushLayout(c.graph, name);
		c.name = name;
		c.originalName = name;
		c.isNew = false;
		c.snapshot = JSON.stringify(c.value);
		toast(["Saved " + result.saved, ...(result.notes || [])].join(" · "), "ok");
		await reloadLists();
		setCurrent(c);
	}
	catch(e){
		if(/already exists/.test(e.message) && !c.originalName && confirm(`${name}.json already exists. Replace it?`)){
			c.originalName = name;
			return save();
		}
		toast(e.message, "error");
	}
}

async function savePresetEdit(){
	const c = state.current;
	const name = (c.name || "").trim();

	if(!NAME_PATTERN.test(name)){
		toast("The preset needs a name (letters, digits, _, - and spaces)", "error");
		return;
	}

	const draftKey = keyOf(c);
	try{
		await api("PUT", "/api/presets", {slot: c.slot, name, description: c.description, value: c.value.value});
		state.drafts.delete(draftKey);
		if(c.originalName && c.originalName !== name)
			await api("DELETE", "/api/presets?" + query({slot: c.slot, name: c.originalName}));
		c.originalName = name;
		c.snapshot = JSON.stringify(c.value);
		c.savedDescription = c.description;
		toast("Saved preset " + name, "ok");
		await reloadLists();
		setCurrent(c);
	}
	catch(e){
		toast(e.message, "error");
	}
}

async function reloadLists(){
	const [documents, presets, refs] = await Promise.all([api("GET", "/api/documents"), api("GET", "/api/presets"), api("GET", "/api/refs")]);
	state.documents = documents;
	state.presets = presets;
	state.refs = refs;
}

async function revert(){
	const c = state.current;
	if(!c || !c.originalName || c.isNew)
		return;
	if(isDirty() && !confirm("Throw away the changes since the last save?"))
		return;
	c.snapshot = JSON.stringify(c.value);
	state.drafts.delete(keyOf(c));
	if(c.mode === "document")
		await openDocument(c.cls, c.originalName, null, true);
	else{
		const preset = state.presets.find(p => p.slot === c.slot && p.name === c.originalName);
		if(preset)
			openPreset(preset, true);
	}
}

async function remove(){
	const c = state.current;
	if(!c || !c.originalName)
		return;

	try{
		if(c.mode === "preset"){
			if(!confirm(`Delete the preset ${c.originalName}? Files it was inserted into keep their copies.`))
				return;
			await api("DELETE", "/api/presets?" + query({slot: c.slot, name: c.originalName}));
		}
		else{
			const doc = documentType(c.cls);
			if(doc.appendOnly){
				toast(`${doc.listFile} is append only: an entry's position is its ID (saved in worlds), so it can't be removed. Rename and reuse it instead`, "error");
				return;
			}
			if(!confirm(`Delete ${c.originalName}.json and remove it from ${doc.listFile}? A backup is kept in DevScripts/AIEditor/.backups`))
				return;
			await api("DELETE", "/api/doc?" + query({class: c.cls, name: c.originalName}));
		}
		toast("Deleted " + c.originalName, "ok");
		state.drafts.delete(keyOf(c));
		state.current = null;
		history.replaceState(null, "", "#");
		await reloadLists();
		renderSidebar();
		renderToolbar();
		renderWelcome();
	}
	catch(e){
		toast(e.message, "error");
	}
}

async function exportCurrent(){
	const c = state.current;
	if(!c)
		return;

	try{
		let value = c.value;
		let name = c.mode === "document" ? (c.value.name || c.name) : c.name;

		// Presets are exported as preset files, which import back into the library
		if(c.mode === "preset")
			value = {slot: c.slot, description: c.description, value: c.value.value, $: {nl: "\n", eof: true,
				header: "/*\nAI Editor preset: " + name + " (" + c.slot + ")\n*/"}};

		const {text} = await api("POST", "/api/format", {value});
		const link = h("a", {href: URL.createObjectURL(new Blob([text], {type: "application/json"})), download: (name || "export") + ".json"});
		document.body.append(link);
		link.click();
		link.remove();
		setTimeout(() => URL.revokeObjectURL(link.href), 1000);
	}
	catch(e){
		toast(e.message, "error");
	}
}

function importFile(){
	const input = $("importFile");
	input.value = "";
	input.onchange = async () => {
		const file = input.files[0];
		if(!file)
			return;
		try{
			const value = await api("POST", "/api/parse", {text: await file.text()});
			await openImported(value, file.name.replace(/\.json$/i, ""));
		}
		catch(e){
			toast(`${file.name}: ${e.message}`, "error");
		}
	};
	input.click();
}

// Guesses what an imported file is from its keys, and asks when it can't
async function openImported(value, fileName){
	if(has(value, "slot") && has(value, "value")){
		stashCurrent();
		setCurrent({mode: "preset", cls: null, slot: value.slot, name: fileName, originalName: null, value: {value: value.value},
			description: value.description || "", savedDescription: ""});
		toast("Imported as a new preset: save it to add it to the library", "ok");
		return;
	}

	let cls = null;
	if(has(value, "entityType") || has(value, "brain"))
		cls = "EntityDefinition";
	else if(has(value, "noise") && has(value, "rules"))
		cls = "SpawnTable";
	else if(has(value, "cellChunks") || has(value, "categories"))
		cls = "SpawningConfig";

	if(!cls || !documentType(cls)){
		const answer = await ask("What is this file?", [{key: "cls", label: "Document type", type: "select",
			options: state.documents.map(d => [d.class, d.title])}]);
		if(!answer)
			return;
		cls = answer.cls;
	}

	const doc = documentType(cls);
	const single = !doc.path.endsWith("/");
	const name = single ? doc.items[0].name : (typeof value.name === "string" && value.name ? value.name : fileName);
	const exists = (doc.items || []).some(i => i.name === name && i.exists);

	if(!single && !has(value, "name"))
		value.name = name;

	if(exists && !confirm(`${name} already exists. Saving the import replaces it (a backup is kept). Continue?`))
		return;

	stashCurrent();
	const kept = state.drafts.get(`doc/${cls}/${name}`);
	if(kept && isDirtyDoc(kept) && !confirm(`${name} has unsaved changes, which the import replaces. Continue?`))
		return;
	state.drafts.delete(`doc/${cls}/${name}`);
	setCurrent({mode: "document", cls, name, originalName: exists ? name : null, value, isNew: !exists, snapshot: ""});
	renderToolbar();
	toast(`Imported ${fileName} as ${doc.title}: check it and save`, "ok");
}

// The document -----------------------------------------------------------------

function tabsOf(c){
	const schema = state.schema;
	const tabs = [];

	if(schema.missing)
		return [{id: RAW_TAB, label: "Raw JSON"}];

	if(c.mode === "preset")
		return [{id: GENERAL_TAB, label: label(c.slot)}, {id: RAW_TAB, label: "Raw JSON"}];

	tabs.push({id: GENERAL_TAB, label: "General"});
	for(const field of schema.fields(c.cls)){
		if(isComplex(field))
			tabs.push({id: field.key, label: field.key, field, missing: !has(c.value, field.key)});
	}
	if(c.cls === "SpawnTable" || c.cls === "SpawningConfig")
		tabs.push({id: NOISEMAP_TAB, label: "Noise map"});
	tabs.push({id: RAW_TAB, label: "Raw JSON"});
	return tabs;
}

// The graph's own state (mode, selection, view, positions) lives on the open document, so it survives re-renders
function graphUI(c){
	if(!c.graph)
		c.graph = newGraphUI();
	return c.graph;
}

function isGraphTab(c){
	return c && c.mode === "document" && c.cls === "EntityDefinition" && c.tab === BRAIN_TAB && hasGraph(c.value) && graphUI(c).mode === "graph";
}

function isComplex(field){
	return field.type === "object" || field.type === "child";
}

function makeCtx(){
	const c = state.current;
	return {
		schema: state.schema,
		refs: state.refs,
		root: c.value,
		presets: state.presets,
		changed: onChanged,
		rerender: renderContent,
		savePreset: saveAsPreset,
		localRefs: () => localRefs(c)
	};
}

// Names defined inside the open entity, for its references
function localRefs(c){
	if(!c || c.mode !== "document" || c.cls !== "EntityDefinition")
		return {};
	const v = c.value;
	const names = list => (Array.isArray(list) ? list : []).filter(x => isObject(x) && x.name).map(x => x.name);
	const brain = isObject(v.brain) ? v.brain : {};
	const model = isObject(v.model) ? v.model : {};
	return {
		STATE: names(brain.states),
		PERCEPTION: names(v.perception),
		STANCE: names(model.stances),
		EXPRESSION: names(model.expressions),
		ANIMATION_SET_CURRENT: model.animatorController || ""
	};
}

function renderDocument(){
	renderTabs();
	renderContent();
	scheduleValidation(0);
	updateTitle();
}

function renderTabs(){
	const c = state.current;
	const nav = $("tabs");
	nav.replaceChildren(...tabsOf(c).map(t => h("button", {
		class: "tab" + (t.id === c.tab ? " active" : "") + (t.missing ? " unset" : ""),
		title: t.field ? t.field.doc : "",
		onclick: () => {c.tab = t.id; renderTabs(); renderContent();}
	}, t.label, h("span", {class: "count", "data-tab": t.id}))));
	updateTabCounts();
}

function renderContent(){
	const c = state.current;
	const content = $("content");
	if(!c)
		return;
	const scroll = content.scrollTop;
	const ctx = makeCtx();
	const body = h("div", {class: "form"});

	if(c.tab === RAW_TAB)
		renderRaw(body);
	else if(c.mode === "preset")
		renderPresetForm(body, ctx);
	else if(c.tab === GENERAL_TAB){
		body.append(headerEditor(c));
		renderFields(body, c.value, c.cls, ctx, c.cls, f => !isComplex(f));
	}
	else if(c.tab === NOISEMAP_TAB){
		body.classList.add("wide");
		renderNoiseMap(body, {cls: c.cls, value: c.value, originalName: c.originalName, ctx});
	}
	else if(isGraphTab(c)){
		body.classList.add("wide");
		state.graph = renderBrainGraph(body, {
			ctx,
			entity: c.value,
			ui: graphUI(c),
			entityName: c.originalName || null,
			issues: () => state.issues,
			toast,
			onList: () => {graphUI(c).mode = "list"; renderContent();}
		});
	}
	else{
		const field = state.schema.field(c.cls, c.tab);
		if(field){
			if(c.tab === BRAIN_TAB && c.cls === "EntityDefinition" && hasGraph(c.value))
				body.append(h("div", {class: "graph-strip"}, h("span", {class: "spacer"}),
					h("button", {class: "small", title: "The brain as a graph", onclick: () => {graphUI(c).mode = "graph"; renderContent();}}, "Graph")));
			body.append(renderField(c.value, c.cls, field, ctx, c.cls));
		}
	}

	if(!isGraphTab(c))
		state.graph = null;
	content.replaceChildren(body);
	content.scrollTop = scroll;
	renderTabsState();
}

// Tabs show "unset" until their key is added
function renderTabsState(){
	const c = state.current;
	for(const t of tabsOf(c)){
		const button = [...$("tabs").children].find(b => b.querySelector(`[data-tab="${t.id}"]`));
		if(button)
			button.classList.toggle("unset", !!t.missing);
	}
}

function headerEditor(c){
	const m = meta(c.value);
	return h("div", {class: "header"},
		h("label", {title: "The /* */ comment at the top of the file"}, "File header comment"),
		h("textarea", {rows: Math.min(10, Math.max(3, (m.header || "").split("\n").length)), spellcheck: "false", value: m.header || "",
			oninput: e => {meta(c.value).header = e.target.value; onChanged();},
			onchange: e => {
				const text = e.target.value.trim();
				// It must stay a comment, or the file can't be read
				if(text && !text.startsWith("/*") && !text.startsWith("//")){
					meta(c.value).header = "/*\n" + text + "\n*/";
					e.target.value = meta(c.value).header;
					onChanged();
				}
			}}));
}

function renderPresetForm(body, ctx){
	const c = state.current;
	const [type, what] = c.slot.split(":");
	const field = type === "kind"
		? {key: "value", type: "child", of: what, doc: state.schema.kinds[what] ? state.schema.kinds[what].doc : ""}
		: {key: "value", type: "object", of: what, doc: state.schema.doc(what)};

	body.append(h("div", {class: "row"}, h("label", {}, "name"), h("div", {class: "input"},
		h("input", {type: "text", value: c.name, oninput: e => {c.name = e.target.value; onChanged();}}))));
	body.append(h("div", {class: "row"}, h("label", {}, "description"), h("div", {class: "input wide"},
		h("input", {type: "text", value: c.description, placeholder: "Shown in the preset library", oninput: e => {c.description = e.target.value; onChanged();}}))));
	body.append(h("p", {class: "muted"}, `Inserted as a copy wherever a ${label(c.slot)} goes (★ preset… menus). Editing it doesn't change the files it was inserted into.`));
	body.append(renderField(c.value, null, field, ctx, "preset"));
}

async function renderRaw(body){
	const c = state.current;
	const area = h("textarea", {class: "raw", spellcheck: "false", value: "Formatting…"});
	const apply = h("button", {onclick: async () => {
		try{
			const parsed = await api("POST", "/api/parse", {text: area.value});
			if(c.mode === "preset"){
				c.value.value = has(parsed, "value") && has(parsed, "slot") ? parsed.value : parsed;
			}
			else
				c.value = parsed;
			onChanged();
			toast("Applied the raw JSON", "ok");
			renderDocument();
		}
		catch(e){
			toast(e.message, "error");
		}
	}}, "Apply changes");

	body.append(h("p", {class: "muted"}, "The file exactly as it will be saved. Edit it here and Apply, or use the other tabs."), area, h("div", {class: "add"}, apply));

	try{
		const value = c.mode === "preset" ? c.value.value : c.value;
		const {text} = await api("POST", "/api/format", {value: isObject(value) ? value : {value}});
		area.value = text;
	}
	catch(e){
		area.value = "";
		toast(e.message, "error");
	}
}

async function saveAsPreset(slot, value){
	const answer = await ask("Save as preset: " + label(slot), [
		{key: "name", label: "Name", value: isObject(value) && typeof value.name === "string" ? value.name : (isObject(value) && value.type) || ""},
		{key: "description", label: "Description", value: ""}]);
	if(!answer)
		return;
	if(!NAME_PATTERN.test(answer.name)){
		toast("Names use letters, digits, _, - and spaces", "error");
		return;
	}
	if(state.presets.some(p => p.slot === slot && p.name === answer.name) && !confirm(`The preset ${answer.name} already exists. Replace it?`))
		return;
	try{
		await api("PUT", "/api/presets", {slot, name: answer.name, description: answer.description, value: clone(value)});
		state.presets = await api("GET", "/api/presets");
		toast("Saved preset " + answer.name, "ok");
		renderSidebar();
		renderContent();
	}
	catch(e){
		toast(e.message, "error");
	}
}

// Changes and validation ---------------------------------------------------------

function onChanged(){
	updateTitle();
	scheduleValidation(200);
}

function scheduleValidation(delay){
	clearTimeout(state.validateTimer);
	state.validateTimer = setTimeout(runValidation, delay);
}

function runValidation(){
	const c = state.current;
	if(!c || state.schema.missing){
		state.issues = [];
		renderIssues();
		return;
	}

	if(c.mode === "preset"){
		const [type, what] = c.slot.split(":");
		const holder = {value: c.value.value};
		const cls = "$preset";
		const schema = Object.create(state.schema);
		schema.classes = {...state.schema.classes, [cls]: {doc: "", polymorphic: false,
			fields: [type === "kind" ? {key: "value", type: "child", of: what} : {key: "value", type: "object", of: what}]}};
		state.issues = validate(holder, cls, schema, {refs: state.refs, localRefs: {}})
			.filter(i => !/doesn't exist in this file/.test(i.message))
			.map(i => ({...i, path: i.path.replace(/^\$preset\.value/, "preset.value")}));
	}
	else
		state.issues = validate(c.value, c.cls, state.schema, {refs: state.refs, localRefs: localRefs(c)});

	renderIssues();
	updateTabCounts();
	// The graph outlines states and arrows with issues
	if(state.graph && isGraphTab(c))
		state.graph.queueRedraw();
}

function renderIssues(){
	const panel = $("issues");
	const issues = state.issues;
	const counts = {error: 0, warning: 0, info: 0};
	for(const i of issues)
		counts[i.level]++;

	const showInfo = panel.dataset.info === "1";
	const header = h("div", {class: "issueshead"},
		h("strong", {}, "Checks"),
		h("span", {class: "pill error"}, `${counts.error} errors`),
		h("span", {class: "pill warning"}, `${counts.warning} warnings`),
		h("label", {class: "check", title: "Keys left out, which the game reads as their defaults"},
			h("input", {type: "checkbox", checked: showInfo, onchange: e => {panel.dataset.info = e.target.checked ? "1" : "0"; renderIssues();}}), `${counts.info} notes`));

	const list = h("ul", {});
	for(const issue of issues){
		if(issue.level === "info" && !showInfo)
			continue;
		list.append(h("li", {class: issue.level, title: issue.path, onclick: () => jumpTo(issue.path)},
			h("span", {class: "where"}, shortPath(issue.path)), h("span", {class: "what"}, issue.message)));
	}
	if(issues.length === 0)
		list.append(h("li", {class: "ok"}, "No problems found. The game's loader has the last word: check Unity's console after loading."));

	panel.replaceChildren(header, list);
}

function shortPath(path){
	return path.replace(/^(EntityDefinition|SpawnTable|SpawningConfig|preset)\.?/, "") || "(file)";
}

function updateTabCounts(){
	const c = state.current;
	if(!c)
		return;
	const counts = {};
	for(const issue of state.issues){
		if(issue.level !== "error")
			continue;
		const tab = tabOfPath(issue.path);
		counts[tab] = (counts[tab] || 0) + 1;
	}
	for(const span of document.querySelectorAll("#tabs .count")){
		const n = counts[span.dataset.tab] || 0;
		span.textContent = n ? String(n) : "";
	}
}

function tabOfPath(path){
	const c = state.current;
	if(c.mode === "preset")
		return GENERAL_TAB;
	const key = path.split(".")[1];
	const name = key ? key.replace(/\[.*$/, "") : "";
	const field = state.schema.field(c.cls, name);
	return field && isComplex(field) ? name : GENERAL_TAB;
}

// Shows the place an issue is about: its tab, its card (opened) and its row
function jumpTo(path){
	const c = state.current;
	const tab = tabOfPath(path);

	// In the brain graph: select the state or rule (its form opens in the inspector)
	if(tab === BRAIN_TAB && c.cls === "EntityDefinition" && hasGraph(c.value) && graphUI(c).mode === "graph" && selectPath(graphUI(c), path)){
		c.tab = tab;
		renderTabs();
		renderContent();
		return;
	}

	if(c.tab !== tab){
		c.tab = tab;
		renderTabs();
		renderContent();
	}

	// The issue's own row, or the closest card around it
	let target = null;
	for(let p = path; p;){
		target = document.querySelector(`#content [data-path="${CSS.escape(p)}"]`);
		const parent = p.replace(/(\.[^.[\]]+|\[[^\]]*\])$/, "");
		if(target || parent === p)
			break;
		p = parent;
	}
	if(!target)
		return;

	for(let el = target; el; el = el.parentElement){
		if(el.tagName === "DETAILS")
			el.open = true;
	}
	target.scrollIntoView({block: "center", behavior: "smooth"});
	target.classList.remove("flash");
	void target.offsetWidth;
	target.classList.add("flash");
}

// Toolbar, title, dialogs ------------------------------------------------------------

function renderToolbar(){
	const c = state.current;
	const bar = $("toolbar");
	const dirty = isDirty();
	const appendOnly = c && c.mode === "document" && documentType(c.cls) && documentType(c.cls).appendOnly;
	const single = c && c.mode === "document" && documentType(c.cls) && !documentType(c.cls).path.endsWith("/");

	bar.replaceChildren(
		h("span", {class: "doctitle"}, c ? (c.mode === "preset" ? "Preset · " + label(c.slot) + " · " : (documentType(c.cls) ? documentType(c.cls).title : c.cls) + " · ") : "",
			c ? h("strong", {}, (c.mode === "document" && c.value && c.value.name) || c.name || "new") : null,
			dirty ? h("span", {class: "dirty", title: "Unsaved changes"}, " ●") : null),
		h("span", {class: "spacer"}),
		h("button", {onclick: importFile, title: "Open a JSON file from your computer"}, "Import"),
		h("button", {onclick: exportCurrent, disabled: !c, title: "Download the file as it would be saved"}, "Export"),
		h("button", {onclick: revert, disabled: !c || !c.originalName || c.isNew || !dirty}, "Revert"),
		h("button", {class: "danger", onclick: remove, disabled: !c || !c.originalName || c.isNew || single || appendOnly,
			title: appendOnly ? "Entities can't be deleted: their position in ENTITY_LIST.txt is their ID" : "Delete the file"}, "Delete"),
		h("button", {class: "primary", onclick: save, disabled: !c || (!dirty && !c.isNew), title: "Ctrl+S"}, "Save"));
}

function updateTitle(){
	const c = state.current;
	document.title = (isDirty() ? "● " : "") + (c ? (c.name || "new") + " · " : "") + "AI Editor";
	const dot = document.querySelector("#toolbar .dirty");
	if(!!dot !== isDirty())
		renderToolbar();
	if(state.sidebarDirty !== isDirty())
		renderSidebar();
}

function bindKeys(){
	window.addEventListener("keydown", e => {
		if((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "s"){
			e.preventDefault();
			// Inputs commit on change: blur first so the last edit counts
			if(document.activeElement && document.activeElement.blur)
				document.activeElement.blur();
			save();
		}
	});
	window.addEventListener("beforeunload", e => {
		if(anyUnsaved()){
			e.preventDefault();
			e.returnValue = "";
		}
	});
	window.addEventListener("hashchange", async () => {
		const c = state.current;
		const wanted = decodeURIComponent(location.hash.substring(1));
		const now = c ? (c.mode === "document" ? `doc/${c.cls}/${c.originalName}` : `preset/${c.slot}/${c.originalName}`) : "";
		if(wanted && wanted !== now)
			await openFromHash();
	});
}

// A small form in a <dialog>. fields: [{key, label, value, type: "text" | "select", options: [[value, label]]}]. Resolves to the values or null
function ask(title, fields){
	return new Promise(resolve => {
		const dialog = $("dialog");
		const inputs = {};
		const form = h("form", {method: "dialog"},
			h("h3", {}, title),
			...fields.map(f => {
				const input = f.type === "select"
					? h("select", {}, ...f.options.map(([v, l]) => h("option", {value: v}, l)))
					: h("input", {type: "text", value: f.value || "", autocomplete: "off"});
				inputs[f.key] = input;
				return h("label", {class: "field"}, h("span", {}, f.label), input);
			}),
			h("div", {class: "buttons"},
				h("button", {value: "cancel", type: "button", onclick: () => {resolve(null); dialog.close();}}, "Cancel"),
				h("button", {class: "primary", value: "ok", type: "submit"}, "OK")));

		form.addEventListener("submit", e => {
			e.preventDefault();
			const values = {};
			for(const [k, input] of Object.entries(inputs))
				values[k] = input.value.trim();
			// Resolved before closing: the close event resolves to null for Escape
			resolve(values);
			dialog.close();
		});
		dialog.onclose = () => resolve(null);
		dialog.replaceChildren(form);
		dialog.showModal();
		const first = Object.values(inputs)[0];
		if(first)
			first.focus();
	});
}

function toast(message, level = "ok"){
	const box = h("div", {class: "toast " + level}, message);
	$("toasts").append(box);
	setTimeout(() => box.classList.add("gone"), level === "error" ? 9000 : 4000);
	setTimeout(() => box.remove(), level === "error" ? 9600 : 4600);
}

init();
