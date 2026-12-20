/*
The schema Unity exports (AISchemaExporter): document types, the kinds of the AITypeRegistry with their classes, and every class's fields
	Builds new values (with the [AIDoc] text as their comments) for what the editor adds
*/
import {meta, setComment} from "./model.js";

export class Schema{
	constructor(raw){
		this.raw = raw;
		this.missing = !!raw.missing;
		this.stale = !!raw.stale;
		this.documents = raw.documents || [];
		this.classes = raw.classes || {};
		this.kinds = {};

		for(const kind of raw.kinds || [])
			this.kinds[kind.kind] = kind;
	}

	classDef(cls){
		return this.classes[cls] || null;
	}

	fields(cls){
		const def = this.classDef(cls);
		return def ? def.fields : [];
	}

	order(cls){
		const order = this.fields(cls).map(f => f.key);
		return this.classDef(cls) && this.classDef(cls).polymorphic ? ["type", ...order] : order;
	}

	field(cls, key){
		return this.fields(cls).find(f => f.key === key) || null;
	}

	doc(cls){
		const def = this.classDef(cls);
		return def ? def.doc : "";
	}

	kindTypes(kind){
		return this.kinds[kind] ? this.kinds[kind].types : [];
	}

	// Class of the "type" of an element of a kind
	classOf(kind, typeName){
		const entry = this.kindTypes(kind).find(t => t.name === typeName);
		return entry ? entry.class : null;
	}

	typeEntry(kind, typeName){
		return this.kindTypes(kind).find(t => t.name === typeName) || null;
	}

	// Every slot a preset can be saved for: kind:<kind> and class:<class>
	slots(){
		const slots = Object.keys(this.kinds).map(k => "kind:" + k);
		for(const cls of Object.keys(this.classes)){
			if(!this.classes[cls].polymorphic)
				slots.push("class:" + cls);
		}
		return slots;
	}

	slotLabel(slot){
		const [type, name] = slot.split(":");
		if(type === "kind")
			return (this.kinds[name] ? this.kinds[name].label : name) + " (any type)";
		return name;
	}

	// New value of a field: its default, a new object, or a new child of the kind's first type
	newValue(field){
		if(field.array)
			return Array.isArray(field.default) ? JSON.parse(JSON.stringify(field.default)) : [];
		if(field.type === "object")
			return this.newObject(field.of);
		if(field.type === "child"){
			const first = this.kindTypes(field.of)[0];
			return first ? this.newChild(field.of, first.name) : {};
		}
		if(field.type === "vector3")
			return field.default ? {...field.default, $: {inline: true}} : {x: 0, y: 0, z: 0, $: {inline: true}};
		if(field.type === "vector2")
			return field.default ? {...field.default, $: {inline: true}} : {x: 0, y: 0, $: {inline: true}};
		if(field.values && field.values.length && !field.optional && !field.default)
			return field.values[0];
		if(field.type === "string")
			return field.default || "";
		if(field.type === "bool")
			return !!field.default;
		if(field.type === "int" || field.type === "float")
			return typeof field.default === "number" ? field.default : 0;
		return field.default === undefined ? null : field.default;
	}

	// New object of a class with its required fields, each commented with its [AIDoc]
	newObject(cls, withOptional = false){
		const obj = {};

		for(const field of this.fields(cls)){
			if(field.optional && !withOptional)
				continue;
			obj[field.key] = this.newValue(field);
			if(field.doc)
				setComment(obj, field.key, field.doc);
		}

		if(Object.keys(obj).length === 0)
			meta(obj).inline = true;

		return obj;
	}

	newChild(kind, typeName){
		const cls = this.classOf(kind, typeName);
		const obj = {type: typeName};
		const rest = this.newObject(cls);

		for(const k of Object.keys(rest))
			obj[k] = rest[k];

		if(this.fields(cls).filter(f => !f.optional).length === 0)
			meta(obj).inline = true;
		else if(this.doc(cls))
			setComment(obj, "type", this.doc(cls));

		return obj;
	}
}
