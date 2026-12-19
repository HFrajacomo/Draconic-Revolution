/*
Helpers for the annotated JSON the server sends (see jsonc.py): plain values whose objects may carry a "$" key with their comments,
comment columns, blank lines and layout. Changing the data through these keeps that metadata in step
*/
export function isObject(v){
	return v !== null && typeof v === "object" && !Array.isArray(v);
}

export function meta(obj, create = true){
	if(!isObject(obj))
		return {};
	if(!obj.$ && create)
		obj.$ = {};
	return obj.$ || {};
}

export function keys(obj){
	return Object.keys(obj).filter(k => k !== "$");
}

export function has(obj, key){
	return isObject(obj) && Object.prototype.hasOwnProperty.call(obj, key) && key !== "$";
}

export function getComment(obj, key){
	return (meta(obj, false).c || {})[key] || "";
}

export function setComment(obj, key, text){
	const m = meta(obj);

	if(text){
		m.c = m.c || {};
		m.c[key] = text;
	}
	else if(m.c)
		delete m.c[key];
}

export function getSelfComment(obj){
	return (meta(obj, false).self || {}).c || "";
}

export function setSelfComment(obj, text){
	const m = meta(obj);

	if(text){
		m.self = m.self || {};
		m.self.c = text;
	}
	else if(m.self)
		delete m.self.c;
}

// Removes a key and everything the metadata knew about it
export function removeKey(obj, key){
	const m = meta(obj, false);

	delete obj[key];

	for(const part of ["c", "col", "lead", "raw", "ainline", "el"]){
		if(m[part])
			delete m[part][key];
	}

	if(m.blank)
		m.blank = m.blank.filter(k => k !== key);
}

// Sets a key at its place in order (the order of the schema's fields), keeping the order of the others
export function setOrdered(obj, key, value, order){
	if(has(obj, key)){
		obj[key] = value;
		return;
	}

	const position = order.indexOf(key);
	const existing = Object.keys(obj);
	const saved = existing.map(k => [k, obj[k]]);
	let inserted = false;

	for(const k of existing)
		delete obj[k];

	for(const [k, v] of saved){
		if(!inserted && k !== "$" && position >= 0 && order.indexOf(k) > position){
			obj[key] = value;
			inserted = true;
		}
		obj[k] = v;
	}

	if(!inserted)
		obj[key] = value;

	// "$" stays last, it isn't data
	if(obj.$){
		const m = obj.$;
		delete obj.$;
		obj.$ = m;
	}
}

// Per-element metadata of primitive arrays (comments of elements) has to follow the elements around
function elements(obj, key){
	const m = meta(obj, false);
	return m.el ? m.el[key] : null;
}

export function arrayInsert(obj, key, index, value){
	obj[key].splice(index, 0, value);
	const el = elements(obj, key);
	if(el)
		el.splice(index, 0, null);
}

export function arrayRemove(obj, key, index){
	obj[key].splice(index, 1);
	const el = elements(obj, key);
	if(el)
		el.splice(index, 1);
}

export function arrayMove(obj, key, from, to){
	if(to < 0 || to >= obj[key].length)
		return;
	const [value] = obj[key].splice(from, 1);
	obj[key].splice(to, 0, value);
	const el = elements(obj, key);
	if(el && el.length > Math.max(from, to)){
		const [m] = el.splice(from, 1);
		el.splice(to, 0, m);
	}
}

export function clone(value){
	return value === undefined ? undefined : JSON.parse(JSON.stringify(value));
}

// The value without metadata, as the game reads it
export function strip(value){
	if(Array.isArray(value))
		return value.map(strip);
	if(isObject(value)){
		const out = {};
		for(const k of keys(value))
			out[k] = strip(value[k]);
		return out;
	}
	return value;
}
