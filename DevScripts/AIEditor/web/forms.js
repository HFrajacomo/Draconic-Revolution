/*
Forms built from the schema: one row per field of a class, nested cards for objects, polymorphic children and arrays
	Every edit changes the document in place and calls ctx.changed(). Structural edits (adding, removing, changing a type) re-render
	ctx: {schema, refs, root, presets, changed(), rerender(), savePreset(slot, value), localRefs()}
*/
import {isObject, meta, keys, has, getComment, setComment, getSelfComment, setSelfComment, removeKey, setOrdered,
	arrayInsert, arrayRemove, arrayMove, clone} from "./model.js";

const openCards = new WeakSet();
const closedCards = new WeakSet();

export function h(tag, attrs = {}, ...children){
	const el = document.createElement(tag);

	for(const [k, v] of Object.entries(attrs || {})){
		if(v === undefined || v === null || v === false)
			continue;
		if(k.startsWith("on"))
			el.addEventListener(k.substring(2), v);
		else if(k === "class")
			el.className = v;
		else if(k === "value")
			el.value = v;
		else if(k === "checked")
			el.checked = !!v;
		else
			el.setAttribute(k, v === true ? "" : v);
	}

	for(const child of children.flat()){
		if(child === null || child === undefined || child === false)
			continue;
		el.append(child instanceof Node ? child : document.createTextNode(String(child)));
	}

	return el;
}

let datalistCounter = 0;

function datalist(options){
	const id = "dl" + (datalistCounter++);
	return [id, h("datalist", {id}, ...[...new Set(options || [])].map(o => h("option", {value: o})))];
}

// Names a ref kind can take, from the server's lists or from the document itself
export function refOptions(ctx, kind){
	const local = ctx.localRefs();

	if(kind in local)
		return local[kind];
	if(kind === "ANIMATOR_STATE"){
		const set = local.ANIMATION_SET_CURRENT;
		return (ctx.refs.ANIMATOR_STATES || {})[set] || [];
	}
	return ctx.refs[kind] || [];
}

// Rows ------------------------------------------------------------------------

/*
Renders every field of a class for obj (or those filter accepts). Keys the schema doesn't know (removed fields) are shown so they can be deleted
*/
export function renderFields(container, obj, cls, ctx, path, filter = null){
	const schema = ctx.schema;
	const fields = schema.fields(cls);
	const known = new Set(fields.map(f => f.key));

	if(schema.classDef(cls) && schema.classDef(cls).polymorphic)
		known.add("type");

	for(const field of fields){
		if(!filter || filter(field))
			container.append(renderField(obj, cls, field, ctx, path));
	}

	for(const key of keys(obj)){
		if(known.has(key))
			continue;
		container.append(h("div", {class: "row unknown"},
			h("label", {title: "Not a field of " + cls + ": the game ignores it"}, key),
			h("code", {}, JSON.stringify(obj[key]).substring(0, 80)),
			h("button", {class: "small danger", title: "Remove this key", onclick: () => {removeKey(obj, key); ctx.changed(); ctx.rerender();}}, "Remove")));
	}
}

function commentInput(obj, key, field, ctx){
	return h("input", {class: "comment", type: "text", value: getComment(obj, key), placeholder: field && field.doc ? "// " + field.doc : "// comment",
		title: "Comment written after this field in the JSON file",
		oninput: e => {setComment(obj, key, e.target.value); ctx.changed();}});
}

// The first line of a card's body: the comment of the card in the file, and its tools that aren't buttons
function cardHeader(comment, ...tools){
	return h("div", {class: "cardhead"}, h("span", {class: "commentlabel"}, "//"), comment, ...tools);
}

// Buttons in a <summary> must not open or close the card
function act(fn){
	return e => {e.preventDefault(); e.stopPropagation(); fn();};
}

function label(field){
	return h("label", {title: field.doc || ""}, field.key, field.optional ? h("span", {class: "opt"}, "optional") : null);
}

export function renderField(obj, cls, field, ctx, path){
	const key = field.key;
	const fieldPath = path + "." + key;

	if(!has(obj, key)){
		if(!field.optional && field.type !== "child" && field.type !== "object" && !field.array)
			return renderMissing(obj, cls, field, ctx, true, fieldPath);
		return renderMissing(obj, cls, field, ctx, !field.optional, fieldPath);
	}

	if(field.type === "child" && !field.array)
		return renderChildField(obj, cls, field, ctx, fieldPath);
	if(field.type === "child" && field.array)
		return renderArrayField(obj, cls, field, ctx, fieldPath);
	if(field.type === "object" && !field.array)
		return renderObjectField(obj, cls, field, ctx, fieldPath);
	if(field.type === "object" && field.array)
		return renderArrayField(obj, cls, field, ctx, fieldPath);

	const row = h("div", {class: "row", "data-path": fieldPath},
		label(field),
		h("div", {class: "input"}, renderInput(obj, key, field, ctx)),
		commentInput(obj, key, field, ctx),
		field.optional ? h("button", {class: "small", title: "Leave this key out of the file", onclick: () => {removeKey(obj, key); ctx.changed(); ctx.rerender();}}, "Unset") : null);
	return row;
}

function renderMissing(obj, cls, field, ctx, required, path){
	return h("div", {class: "row missing" + (required ? " required" : ""), "data-path": path},
		label(field),
		h("span", {class: "notset"}, required ? "missing" : "not set"),
		h("span", {class: "doc"}, field.doc || ""),
		h("button", {class: "small", onclick: () => {
			setOrdered(obj, field.key, ctx.schema.newValue(field), ctx.schema.order(cls));
			if(field.doc)
				setComment(obj, field.key, field.doc);
			ctx.changed();
			ctx.rerender();
		}}, required ? "Add" : "Set"));
}

// Inputs of primitive fields ----------------------------------------------------

function renderInput(obj, key, field, ctx){
	const value = obj[key];
	const commit = v => {obj[key] = v; ctx.changed();};

	if(field.type === "vector3" || field.type === "vector2"){
		const axes = field.type === "vector3" ? ["x", "y", "z"] : ["x", "y"];
		if(!isObject(value))
			obj[key] = Object.fromEntries(axes.map(a => [a, 0]));
		return h("span", {class: "vector"}, ...axes.map(a => h("span", {class: "axis"}, a,
			h("input", {type: "number", step: "any", value: obj[key][a] ?? 0, oninput: e => {obj[key][a] = toNumber(e.target.value, "float"); ctx.changed();}}))));
	}

	if(field.array)
		return renderPrimitiveArray(obj, key, field, ctx);

	return primitiveInput(value, field, ctx, commit);
}

function toNumber(text, type){
	if(text === "" || text === "-")
		return 0;
	const n = type === "int" ? parseInt(text, 10) : parseFloat(text);
	return Number.isFinite(n) ? n : 0;
}

function primitiveInput(value, field, ctx, commit){
	const type = field.type;

	if(type === "bool")
		return h("input", {type: "checkbox", checked: !!value, onchange: e => commit(e.target.checked)});

	if(type === "int" || type === "float")
		return h("input", {type: "number", step: type === "int" ? "1" : "any", value: value ?? 0, oninput: e => commit(toNumber(e.target.value, type))});

	if(field.values){
		const options = [...field.values];
		if(field.optional || !options.includes(value))
			options.unshift("");
		if(value && !options.includes(value))
			options.push(value);
		return h("select", {onchange: e => commit(e.target.value)},
			...options.map(o => h("option", {value: o, selected: o === value ? true : null}, o === "" ? "(none)" : o)));
	}

	if(field.color || (type === "string" && /Colou?r$/.test(field.key) && !field.ref))
		return colorInput(value, commit);

	if(field.ref){
		const [id, list] = datalist(refOptions(ctx, field.ref));
		return h("span", {class: "ref"}, h("input", {type: "text", list: id, value: value ?? "", class: "refinput",
			oninput: e => commit(e.target.value), onchange: () => ctx.rerender()}), list);
	}

	return h("input", {type: "text", value: value ?? "", oninput: e => commit(e.target.value),
		onchange: field.key === "name" ? () => ctx.rerender() : null});
}

const HEX_COLOR = /^#[0-9A-Fa-f]{6}$/;

// A "#RRGGBB" string: a color picker and the text, kept in step
function colorInput(value, commit){
	const text = h("input", {type: "text", class: "colortext", value: value ?? "", placeholder: "#RRGGBB", maxlength: "7", spellcheck: "false"});
	const picker = h("input", {type: "color", class: "colorpick", title: "Pick a color", value: HEX_COLOR.test(value || "") ? value.toLowerCase() : "#000000"});

	picker.addEventListener("input", () => {
		const hex = picker.value.toUpperCase();
		text.value = hex;
		commit(hex);
	});
	text.addEventListener("input", () => {
		if(HEX_COLOR.test(text.value))
			picker.value = text.value.toLowerCase();
		commit(text.value);
	});
	return h("span", {class: "color"}, picker, text);
}

/*
A button that opens a menu of the types of a kind, each with its description ([AIDoc] of its class) under its name, plus a filter box
	Used everywhere a type is chosen (changing an element's type, adding to a list), so every option is explained before picking it
	onPick(name) is called with the chosen type. label replaces the current type's name on the button
*/
export function typePicker(ctx, kind, current, onPick, label = null){
	const schema = ctx.schema;
	const entry = current ? schema.typeEntry(kind, current) : null;
	const text = label || (current ? current + (entry ? "" : " (unknown)") : "(pick a type)");
	const button = h("button", {type: "button", class: "typepick" + (label ? " small" : "") + (current && !entry ? " unknown" : ""),
		title: entry ? schema.doc(entry.class) : "Pick a " + kindLabel(schema, kind) + " type"}, text, h("span", {class: "caret"}, "▾"));

	button.addEventListener("click", e => {
		e.preventDefault();
		e.stopPropagation();
		const open = document.querySelector(".typemenu");
		closeMenus();
		if(!open || open.anchor !== button)
			openTypeMenu(button, ctx, kind, current, onPick);
	});
	return button;
}

function kindLabel(schema, kind){
	return schema.kinds[kind] ? schema.kinds[kind].label : kind;
}

function openTypeMenu(anchor, ctx, kind, current, onPick){
	const schema = ctx.schema;
	const filter = h("input", {type: "text", class: "menufilter", placeholder: "Filter by name or description…", autocomplete: "off"});
	const list = h("ul", {});
	const items = [];

	for(const t of schema.kindTypes(kind)){
		const doc = schema.doc(t.class);
		const tag = t.durative === true ? h("span", {class: "tag", title: "Runs over many ticks: only a state's action can be durative"}, "durative")
			: t.durative === false ? h("span", {class: "tag", title: "Finishes at once: rules can fire it"}, "instant") : null;
		const li = h("li", {class: t.name === current ? "current" : "", title: doc, onclick: e => {
			e.stopPropagation();
			closeMenus();
			if(t.name !== current)
				onPick(t.name);
		}}, h("span", {class: "tname"}, t.name, tag), h("span", {class: "tdoc"}, doc || "No description yet ([AIDoc] missing on " + t.class + ")"));
		items.push([li, (t.name + " " + doc).toLowerCase()]);
		list.append(li);
	}

	filter.addEventListener("input", () => {
		const f = filter.value.trim().toLowerCase();
		for(const [li, text] of items)
			li.hidden = !!f && !text.includes(f);
	});
	filter.addEventListener("keydown", e => {
		if(e.key === "Escape")
			closeMenus();
		else if(e.key === "Enter"){
			e.preventDefault();
			const first = items.find(([li]) => !li.hidden);
			if(first)
				first[0].click();
		}
	});

	const menu = h("div", {class: "typemenu"}, h("div", {class: "menuhead"}, kindLabel(schema, kind) + " types"), filter, list);
	menu.anchor = anchor;
	menu.addEventListener("click", e => e.stopPropagation());
	document.body.append(menu);

	// Below the button, or above it when there's no room
	const r = anchor.getBoundingClientRect();
	const width = Math.min(460, window.innerWidth - 16);
	menu.style.width = width + "px";
	menu.style.left = Math.max(8, Math.min(r.left, window.innerWidth - width - 8)) + "px";
	if(r.bottom + 380 > window.innerHeight && r.top > window.innerHeight - r.bottom)
		menu.style.bottom = (window.innerHeight - r.top + 2) + "px";
	else
		menu.style.top = (r.bottom + 2) + "px";

	filter.focus();
}

function closeMenus(){
	for(const menu of document.querySelectorAll(".typemenu"))
		menu.remove();
}

// Menus close on a click elsewhere, Escape, or when the form scrolls under them
document.addEventListener("click", closeMenus);
document.addEventListener("keydown", e => {
	if(e.key === "Escape")
		closeMenus();
});
document.addEventListener("scroll", e => {
	if(!(e.target instanceof Element && e.target.closest(".typemenu")))
		closeMenus();
}, true);

// Arrays of strings and numbers: chips with an add box. Enum arrays are checkboxes
function renderPrimitiveArray(obj, key, field, ctx){
	if(!Array.isArray(obj[key]))
		obj[key] = [];
	const array = obj[key];

	if(field.values && field.type === "string"){
		return h("span", {class: "checks"}, ...field.values.map(v => h("label", {class: "check"},
			h("input", {type: "checkbox", checked: array.includes(v), onchange: e => {
				const i = array.indexOf(v);
				if(e.target.checked && i < 0)
					arrayInsert(obj, key, array.length, v);
				else if(!e.target.checked && i >= 0)
					arrayRemove(obj, key, i);
				ctx.changed();
			}}), v)));
	}

	if(field.type === "int" || field.type === "float"){
		return h("span", {class: "numbers"},
			...array.map((v, i) => h("span", {class: "chip"},
				h("input", {type: "number", step: field.type === "int" ? "1" : "any", value: v, oninput: e => {array[i] = toNumber(e.target.value, field.type); ctx.changed();}}),
				h("button", {class: "x", title: "Remove", onclick: () => {arrayRemove(obj, key, i); ctx.changed(); ctx.rerender();}}, "×"))),
			h("button", {class: "small", onclick: () => {arrayInsert(obj, key, array.length, 0); ctx.changed(); ctx.rerender();}}, "+"));
	}

	const [id, list] = datalist(field.ref ? refOptions(ctx, field.ref) : []);
	const input = h("input", {type: "text", list: id, placeholder: "add…", class: "chipadd", onkeydown: e => {
		if(e.key === "Enter" && e.target.value.trim()){
			arrayInsert(obj, key, array.length, e.target.value.trim());
			ctx.changed();
			ctx.rerender();
		}
	}, onchange: e => {
		if(e.target.value.trim() && (refOptions(ctx, field.ref || "").includes(e.target.value.trim()))){
			arrayInsert(obj, key, array.length, e.target.value.trim());
			ctx.changed();
			ctx.rerender();
		}
	}});

	return h("span", {class: "chips"},
		...array.map((v, i) => h("span", {class: "chip"}, String(v),
			h("button", {class: "x", title: "Remove", onclick: () => {arrayRemove(obj, key, i); ctx.changed(); ctx.rerender();}}, "×"))),
		input, list);
}

// Objects and children ----------------------------------------------------------

function cardOpen(value, defaultOpen){
	if(openCards.has(value))
		return true;
	if(closedCards.has(value))
		return false;
	return defaultOpen;
}

function toggle(value, details){
	details.addEventListener("toggle", () => {
		if(details.open){
			openCards.add(value);
			closedCards.delete(value);
		}
		else{
			closedCards.add(value);
			openCards.delete(value);
		}
	});
}

function presetMenu(ctx, slot, onPick){
	const presets = ctx.presets.filter(p => p.slot === slot);
	if(presets.length === 0)
		return null;
	return h("select", {class: "small preset", title: "Insert a copy of a preset", onchange: e => {
		const preset = presets.find(p => p.name === e.target.value);
		if(preset)
			onPick(clone(preset.value));
	}}, h("option", {value: ""}, "★ preset…"), ...presets.map(p => h("option", {value: p.name, title: p.description}, p.name)));
}

function renderObjectField(obj, cls, field, ctx, path){
	const value = obj[field.key];
	const slot = "class:" + field.of;
	const details = h("details", {class: "card", open: cardOpen(value, true), "data-path": path});
	toggle(value, details);

	details.append(h("summary", {},
		h("span", {class: "key", title: field.doc}, field.key),
		h("span", {class: "summary"}, summarize(value, field.of, ctx)),
		h("span", {class: "tools"},
			h("button", {class: "small", title: "Save a copy in the preset library", onclick: act(() => ctx.savePreset(slot, value))}, "★ Save"),
			field.optional ? h("button", {class: "small danger", onclick: act(() => {removeKey(obj, field.key); ctx.changed(); ctx.rerender();})}, "Unset") : null)));

	const body = h("div", {class: "fields"});
	body.append(cardHeader(commentInput(obj, field.key, field, ctx), presetMenu(ctx, slot, v => {obj[field.key] = v; ctx.changed(); ctx.rerender();})));
	if(isObject(value))
		renderFields(body, value, field.of, ctx, path);
	details.append(body);
	return details;
}

// A polymorphic element: a type picker and the fields of the picked class
function renderChild(value, kind, ctx, path, onReplace){
	const schema = ctx.schema;
	const typeName = isObject(value) ? value.type : undefined;
	const cls = schema.classOf(kind, typeName);
	const body = h("div", {class: "fields"});

	const picker = typePicker(ctx, kind, typeName, picked => {
		const fresh = schema.newChild(kind, picked);
		// Values of fields the two types share are kept
		for(const k of keys(fresh)){
			if(k !== "type" && has(value, k) && schema.field(schema.classOf(kind, picked), k))
				fresh[k] = value[k];
		}
		onReplace(fresh);
	});

	if(cls){
		body.append(h("div", {class: "classdoc"}, schema.doc(cls)));
		body.append(h("div", {class: "row"}, h("label", {}, "type"), h("div", {class: "input"}, picker), commentInput(value, "type", {doc: schema.doc(cls)}, ctx)));
		renderFields(body, value, cls, ctx, path);
	}
	else
		body.append(h("div", {class: "row"}, h("label", {}, "type"), h("div", {class: "input"}, picker)));

	return body;
}

function renderChildField(obj, cls, field, ctx, path){
	const value = obj[field.key];
	const slot = "kind:" + field.of;
	const details = h("details", {class: "card child", open: cardOpen(value, true), "data-path": path});
	toggle(value, details);

	details.append(h("summary", {},
		h("span", {class: "key", title: field.doc}, field.key),
		h("span", {class: "summary"}, summarize(value, null, ctx, field.of)),
		h("span", {class: "tools"},
			h("button", {class: "small", title: "Save a copy in the preset library", onclick: act(() => ctx.savePreset(slot, value))}, "★ Save"),
			field.optional ? h("button", {class: "small danger", onclick: act(() => {removeKey(obj, field.key); ctx.changed(); ctx.rerender();})}, "Unset") : null)));

	const child = renderChild(value, field.of, ctx, path, fresh => {obj[field.key] = fresh; ctx.changed(); ctx.rerender();});
	child.prepend(cardHeader(commentInput(obj, field.key, field, ctx), presetMenu(ctx, slot, v => {obj[field.key] = v; ctx.changed(); ctx.rerender();})));
	details.append(child);
	return details;
}

// Arrays of objects or children: cards that can be added, duplicated, moved and deleted
function renderArrayField(obj, cls, field, ctx, path){
	if(!Array.isArray(obj[field.key]))
		obj[field.key] = [];
	const array = obj[field.key];
	const isChild = field.type === "child";
	const slot = (isChild ? "kind:" : "class:") + field.of;
	const details = h("details", {class: "card list", open: cardOpen(array, true), "data-path": path});
	toggle(array, details);

	details.append(h("summary", {},
		h("span", {class: "key", title: field.doc}, field.key),
		h("span", {class: "summary"}, `${array.length} ${array.length === 1 ? "element" : "elements"}`),
		field.optional ? h("span", {class: "tools"}, h("button", {class: "small danger", onclick: act(() => {removeKey(obj, field.key); ctx.changed(); ctx.rerender();})}, "Unset")) : null));

	const body = h("div", {class: "elements"});
	body.append(cardHeader(commentInput(obj, field.key, field, ctx)));

	array.forEach((value, i) => {
		const elementPath = `${path}[${elementName(value, i)}]`;
		const card = h("details", {class: "card element", open: cardOpen(value, false), "data-path": elementPath});
		toggle(value, card);

		card.append(h("summary", {},
			h("span", {class: "index"}, String(i)),
			h("span", {class: "summary"}, summarize(value, isChild ? null : field.of, ctx, isChild ? field.of : null)),
			getSelfComment(value) ? h("span", {class: "selfcomment"}, "// " + getSelfComment(value)) : null,
			h("span", {class: "tools"},
				h("button", {class: "small", title: "Move up", onclick: act(() => {arrayMove(obj, field.key, i, i - 1); ctx.changed(); ctx.rerender();})}, "▲"),
				h("button", {class: "small", title: "Move down", onclick: act(() => {arrayMove(obj, field.key, i, i + 1); ctx.changed(); ctx.rerender();})}, "▼"),
				h("button", {class: "small", title: "Duplicate", onclick: act(() => {arrayInsert(obj, field.key, i + 1, clone(value)); ctx.changed(); ctx.rerender();})}, "⧉"),
				h("button", {class: "small", title: "Save a copy in the preset library", onclick: act(() => ctx.savePreset(slot, value))}, "★"),
				h("button", {class: "small danger", title: "Delete", onclick: act(() => {arrayRemove(obj, field.key, i); ctx.changed(); ctx.rerender();})}, "✕"))));

		const selfComment = h("input", {class: "comment", type: "text", value: getSelfComment(value), placeholder: "// comment written after this element",
			oninput: e => {setSelfComment(value, e.target.value); ctx.changed();}});

		if(isChild){
			const child = renderChild(value, field.of, ctx, elementPath, fresh => {
				const m = isObject(value) && value.$ ? value.$.self : null;
				if(m)
					fresh.$ = Object.assign(fresh.$ || {}, {self: m});
				array[i] = fresh;
				ctx.changed();
				ctx.rerender();
			});
			child.prepend(cardHeader(selfComment));
			card.append(child);
		}
		else{
			const fields = h("div", {class: "fields"});
			fields.append(cardHeader(selfComment));
			if(isObject(value))
				renderFields(fields, value, field.of, ctx, elementPath);
			card.append(fields);
		}

		body.append(card);
	});

	// Adding: a new element (of a type, for children) or a copy of a preset
	const add = h("div", {class: "add"});
	const insert = v => {arrayInsert(obj, field.key, array.length, v); openCards.add(v); ctx.changed(); ctx.rerender();};

	if(isChild){
		add.append(typePicker(ctx, field.of, null, picked => insert(ctx.schema.newChild(field.of, picked)), "+ Add…"));
	}
	else
		add.append(h("button", {class: "small", onclick: () => insert(ctx.schema.newObject(field.of))}, "+ Add " + field.of));

	const menu = presetMenu(ctx, slot, insert);
	if(menu)
		add.append(menu);

	body.append(add);
	details.append(body);
	return details;
}

function elementName(value, i){
	if(isObject(value) && typeof value.name === "string" && value.name)
		return value.name;
	return String(i);
}

// One-line description of an object for card headers
export function summarize(value, cls, ctx, kind){
	if(!isObject(value))
		return "";
	const parts = [];

	if(value.name)
		parts.push(value.name);
	if(value.type)
		parts.push(value.type);
	if(isObject(value.trigger))
		parts.push("when " + (value.trigger.type || "?") + (value.trigger.perception ? " (" + value.trigger.perception + ")" : ""));
	if(isObject(value.action) && !value.name)
		parts.push("do " + (value.action.type || "?"));
	if(value.goto)
		parts.push("→ " + value.goto);
	if(value.entity)
		parts.push(value.entity + (value.placement ? " · " + value.placement : ""));
	if(Array.isArray(value.danger))
		parts.push("danger " + value.danger.join("–"));
	if(parts.length === 0 && cls === null && kind)
		parts.push("(no type)");
	return parts.join("  ");
}
