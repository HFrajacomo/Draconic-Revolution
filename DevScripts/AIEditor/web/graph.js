/*
The state machine graph of the Brain tab (HierarchicalStateMachineBrain), with an inspector on its right. See Game Details/AI_Editor.md
	States are boxes, parents enclose their children, and every rule with a goto is an arrow labelled with its trigger
	Everything edits the open entity in place and calls ctx.changed(), so checks, Raw JSON and saving follow
	Positions are editor-only: layouts/EntityDefinition/<entity>.json ({states: {name: {x, y}}, anyState: {x, y}}), never the game file
	ui (kept on the open document, so it survives re-renders): {mode, selection, view, layout, layoutFor, pendingLayout}
*/
import {h, renderFields} from "./forms.js";
import {api, query} from "./api.js";
import {isObject, has, removeKey, setOrdered, arrayInsert, arrayRemove, clone, setComment} from "./model.js";

const SVG = "http://www.w3.org/2000/svg";
const W = 176;
const H = 60;
const HEADER = 28;
const PAD = 14;
const ANY_W = 120;
const ANY_H = 34;
const COLUMN_GAP = 210;
const ROW_GAP = 70;
const DRAG_THRESHOLD = 4;
const ANY = "$any";
const BRAIN_CLASS = "HierarchicalStateMachineBrain";

function svg(tag, attrs = {}, ...children){
	const el = document.createElementNS(SVG, tag);
	for(const [k, v] of Object.entries(attrs)){
		if(v === undefined || v === null || v === false)
			continue;
		if(k.startsWith("on"))
			el.addEventListener(k.substring(2), v);
		else
			el.setAttribute(k, v);
	}
	for(const child of children.flat()){
		if(child !== null && child !== undefined && child !== false)
			el.append(child instanceof Node ? child : document.createTextNode(String(child)));
	}
	return el;
}

export function newGraphUI(){
	return {mode: "graph", selection: null, view: null, layout: null, layoutFor: undefined, pendingLayout: false};
}

// True when the Brain tab of this entity can show a graph
export function hasGraph(entity){
	return isObject(entity) && isObject(entity.brain) && entity.brain.type === "StateMachine";
}

/*
Selects what an issue path points at (brain.states[Name]..., .rules[i], anyState[i]). Returns false when the path isn't in the brain's states
*/
export function selectPath(ui, path){
	let m = /\.brain\.states\[([^\]]+)\]\.rules\[(\d+)\]/.exec(path);
	if(m){
		ui.selection = {kind: "rule", owner: m[1], index: parseInt(m[2], 10)};
		return true;
	}
	m = /\.brain\.anyState\[(\d+)\]/.exec(path);
	if(m){
		ui.selection = {kind: "rule", owner: ANY, index: parseInt(m[1], 10)};
		return true;
	}
	m = /\.brain\.states\[([^\]]+)\]/.exec(path);
	if(m){
		ui.selection = {kind: "state", name: m[1]};
		return true;
	}
	return false;
}

// Writes a layout made before the entity had a file (called by app.js after its first save or a rename)
export async function flushLayout(ui, name){
	if(!ui || !ui.layout)
		return;
	ui.layoutFor = name;
	if(!ui.pendingLayout)
		return;
	ui.pendingLayout = false;
	try{
		await api("PUT", "/api/layout", {class: "EntityDefinition", name, layout: ui.layout});
	}
	catch(e){
		// Positions are only a convenience: a failed write loses nothing of the game
	}
}

/*
Renders the tab into body
	opts: {ctx, entity (annotated), ui, entityName (null until saved), issues(): the checks, toast(message, level), onList()}
*/
export function renderBrainGraph(body, opts){
	const graph = new BrainGraph(body, opts);
	graph.start();
	return graph;
}

class BrainGraph{
	constructor(body, opts){
		this.body = body;
		this.opts = opts;
		this.ui = opts.ui;
		this.entity = opts.entity;
		this.brain = opts.entity.brain;
		this.schema = opts.ctx.schema;
		this.redrawQueued = false;
		// Forms in the inspector redraw the graph on every edit
		this.ctx = Object.assign({}, opts.ctx, {changed: () => {opts.ctx.changed(); this.queueRedraw();}});
	}

	async start(){
		const name = this.opts.entityName;
		if(this.ui.layoutFor !== name || !this.ui.layout){
			this.ui.layout = {states: {}, anyState: null};
			this.ui.layoutFor = name;
			this.ui.view = null;
			if(name){
				try{
					const saved = await api("GET", "/api/layout?" + query({class: "EntityDefinition", name}));
					if(isObject(saved) && isObject(saved.states))
						this.ui.layout = {states: saved.states, anyState: isObject(saved.anyState) ? saved.anyState : null};
				}
				catch(e){
					// No layout yet: laid out automatically
				}
			}
		}
		this.build();
	}

	// Data ------------------------------------------------------------------------

	states(){
		if(!Array.isArray(this.brain.states))
			this.brain.states = [];
		return this.brain.states.filter(isObject);
	}

	anyRules(){
		return Array.isArray(this.brain.anyState) ? this.brain.anyState : [];
	}

	byName(){
		const map = new Map();
		for(const s of this.states()){
			if(typeof s.name === "string" && s.name && !map.has(s.name))
				map.set(s.name, s);
		}
		return map;
	}

	// The state's parent, if it exists and doesn't make a loop
	parentOf(s, byName){
		if(!s.parent || !byName.has(s.parent))
			return null;
		const seen = new Set([s.name]);
		for(let p = byName.get(s.parent); p; p = p.parent ? byName.get(p.parent) : null){
			if(seen.has(p.name))
				return null;
			seen.add(p.name);
		}
		return byName.get(s.parent);
	}

	childrenOf(name, byName){
		return this.states().filter(s => s.name && s.name !== name && this.parentOf(s, byName) === byName.get(name));
	}

	descendants(name, byName){
		const out = new Set();
		const walk = n => {
			for(const c of this.childrenOf(n, byName)){
				if(!out.has(c.name)){
					out.add(c.name);
					walk(c.name);
				}
			}
		};
		walk(name);
		return out;
	}

	isInitial(s, byName){
		const parent = this.parentOf(s, byName);
		return parent ? parent.initialChild === s.name : this.brain.initialState === s.name;
	}

	order(cls){
		return this.schema.order(cls);
	}

	setKey(obj, cls, key, value){
		if(value === null || value === undefined || value === "")
			removeKey(obj, key);
		else{
			setOrdered(obj, key, value, this.order(cls));
			const field = this.schema.field(cls, key);
			if(field && field.doc && !(obj.$ && obj.$.c && obj.$.c[key]))
				setComment(obj, key, field.doc);
		}
	}

	// Layout --------------------------------------------------------------------------

	pos(name){
		return this.ui.layout.states[name];
	}

	setPos(name, x, y){
		this.ui.layout.states[name] = {x: Math.round(x), y: Math.round(y)};
	}

	anyPos(){
		if(!this.ui.layout.anyState){
			const boxes = [...this.boxes.values()];
			const minX = boxes.length ? Math.min(...boxes.map(b => b.x)) : 0;
			const minY = boxes.length ? Math.min(...boxes.map(b => b.y)) : 0;
			this.ui.layout.anyState = {x: minX, y: minY - ANY_H - 50};
		}
		return this.ui.layout.anyState;
	}

	// Gives a position to every state without one. all: lays out everything again
	ensureLayout(all){
		const byName = this.byName();
		const missing = this.states().filter(s => s.name && (all || !this.pos(s.name)));
		if(missing.length === 0)
			return;

		if(all || Object.keys(this.ui.layout.states).length === 0){
			if(all)
				this.ui.layout = {states: {}, anyState: null};
			this.autoLayout(byName);
		}
		else{
			// New states go in a column to the right of everything
			const known = this.states().filter(s => s.name && this.pos(s.name)).map(s => this.pos(s.name));
			const x = Math.max(...known.map(p => p.x)) + W + COLUMN_GAP;
			let y = Math.min(...known.map(p => p.y));
			for(const s of missing){
				const parent = this.parentOf(s, byName);
				const pp = parent ? this.pos(parent.name) : null;
				if(pp)
					this.setPos(s.name, pp.x + PAD, pp.y + HEADER + 10);
				else{
					this.setPos(s.name, x, y);
					y += H + ROW_GAP;
				}
			}
		}
		this.saveLayout();
	}

	/*
	Layered layout: columns follow the arrows from the initial state (breadth first), each state ordered by its neighbours
		Parents are laid out as one unit holding their children, laid out the same way inside it
	*/
	autoLayout(byName){
		const edges = [];
		for(const s of this.states()){
			for(const r of Array.isArray(s.rules) ? s.rules : []){
				if(isObject(r) && r.goto && byName.has(r.goto))
					edges.push([s.name, r.goto]);
			}
		}

		const layoutGroup = (members, start, ox, oy) => {
			// The unit of a state inside this group: itself or the ancestor that is a member
			const memberSet = new Set(members.map(m => m.name));
			const unitOf = name => {
				for(let s = byName.get(name); s; s = this.parentOf(s, byName)){
					if(memberSet.has(s.name))
						return s.name;
				}
				return null;
			};

			// Sizes first: a parent's unit is its children's layout
			const sizes = new Map();
			const inner = new Map();
			for(const m of members){
				const kids = this.childrenOf(m.name, byName);
				if(kids.length){
					const result = layoutGroup(kids, m.initialChild, 0, 0);
					inner.set(m.name, result);
					sizes.set(m.name, {w: Math.max(W, result.w + 2 * PAD), h: result.h + HEADER + PAD + 6});
				}
				else
					sizes.set(m.name, {w: W, h: H});
			}

			// Columns by breadth-first distance from the start
			const column = new Map();
			const queue = [];
			const first = members.find(m => m.name === start) || members[0];
			if(first){
				column.set(first.name, 0);
				queue.push(first.name);
			}
			const visit = () => {
				while(queue.length){
					const name = queue.shift();
					for(const [a, b] of edges){
						const ua = unitOf(a), ub = unitOf(b);
						if(ua === name && ub && !column.has(ub)){
							column.set(ub, column.get(name) + 1);
							queue.push(ub);
						}
					}
				}
			};
			visit();
			for(const m of members){
				if(!column.has(m.name)){
					column.set(m.name, (Math.max(-1, ...column.values())) + 1);
					queue.push(m.name);
					visit();
				}
			}

			// Rows: ordered by the average row of the units pointing at them
			const columns = [];
			for(const m of members){
				const c = column.get(m.name);
				(columns[c] = columns[c] || []).push(m.name);
			}
			const rowOf = new Map();
			let x = ox;
			let maxH = 0;
			const placed = [];
			for(const col of columns){
				if(!col)
					continue;
				col.sort((a, b) => {
					const score = n => {
						const rows = edges.filter(([p, q]) => unitOf(q) === n && rowOf.has(unitOf(p))).map(([p]) => rowOf.get(unitOf(p)));
						return rows.length ? rows.reduce((s, v) => s + v, 0) / rows.length : Infinity;
					};
					return score(a) - score(b);
				});
				let y = oy;
				let colW = 0;
				col.forEach((name, i) => {
					rowOf.set(name, i);
					const size = sizes.get(name);
					placed.push({name, x, y, inner: inner.get(name) || null});
					y += size.h + ROW_GAP;
					colW = Math.max(colW, size.w);
				});
				maxH = Math.max(maxH, y - ROW_GAP - oy);
				x += colW + COLUMN_GAP;
			}

			return {w: Math.max(0, x - COLUMN_GAP - ox), h: maxH, placed};
		};

		// Positions: a parent's own spot is its top left, its children inside under its header
		const apply = (p, dx, dy) => {
			this.setPos(p.name, p.x + dx, p.y + dy);
			if(p.inner){
				for(const child of p.inner.placed)
					apply(child, p.x + dx + PAD, p.y + dy + HEADER + 6);
			}
		};
		const top = this.states().filter(s => s.name && !this.parentOf(s, byName));
		for(const p of layoutGroup(top, this.brain.initialState, 0, 0).placed)
			apply(p, 0, 0);
		// States inside a parent loop belong to no group: a row under everything
		let loose = 0;
		for(const s of this.states()){
			if(s.name && !this.pos(s.name))
				this.setPos(s.name, (loose++) * (W + 30), -2 * (H + ROW_GAP));
		}
		this.ui.layout.anyState = {x: 0, y: -ANY_H - 60};
	}

	saveLayout(){
		const name = this.opts.entityName;
		clearTimeout(this.ui.saveTimer);
		if(!name){
			this.ui.pendingLayout = true;
			return;
		}
		const layout = this.ui.layout;
		this.ui.saveTimer = setTimeout(() => {
			api("PUT", "/api/layout", {class: "EntityDefinition", name, layout}).catch(() => {});
		}, 400);
	}

	// Boxes (world coordinates). A parent encloses its own spot and its children
	computeBoxes(){
		const byName = this.byName();
		const boxes = new Map();
		const depth = new Map();

		const boxOf = (s, d) => {
			if(boxes.has(s.name))
				return boxes.get(s.name);
			const p = this.pos(s.name) || {x: 0, y: 0};
			const kids = this.childrenOf(s.name, byName);
			let box;
			depth.set(s.name, d);
			if(kids.length === 0)
				box = {x: p.x, y: p.y, w: W, h: H, parent: false};
			else{
				let minX = p.x, minY = p.y, maxX = p.x + W, maxY = p.y + HEADER;
				for(const k of kids){
					const b = boxOf(k, d + 1);
					minX = Math.min(minX, b.x - PAD);
					minY = Math.min(minY, b.y - HEADER - 6);
					maxX = Math.max(maxX, b.x + b.w + PAD);
					maxY = Math.max(maxY, b.y + b.h + PAD);
				}
				box = {x: minX, y: minY, w: maxX - minX, h: maxY - minY, parent: true};
			}
			boxes.set(s.name, box);
			return box;
		};

		for(const s of this.states()){
			if(s.name && !this.parentOf(s, byName))
				boxOf(s, 0);
		}
		// States inside a parent loop are drawn on their own
		for(const s of this.states()){
			if(s.name && !boxes.has(s.name))
				boxOf(s, 0);
		}

		this.boxes = boxes;
		this.depth = depth;
		this.byNameCache = byName;
	}

	// Rendering ----------------------------------------------------------------------

	build(){
		this.ensureLayout(false);
		this.computeBoxes();

		this.svgEl = svg("svg", {class: "graph-svg", tabindex: "0"});
		this.root = svg("g", {});
		this.svgEl.append(svg("defs", {},
			svg("marker", {id: "gArrow", viewBox: "0 0 10 10", refX: "9", refY: "5", markerWidth: "8", markerHeight: "8", orient: "auto-start-reverse"},
				svg("path", {d: "M0,0 L10,5 L0,10 z", class: "g-arrowhead"})),
			svg("marker", {id: "gArrowSel", viewBox: "0 0 10 10", refX: "9", refY: "5", markerWidth: "8", markerHeight: "8", orient: "auto-start-reverse"},
				svg("path", {d: "M0,0 L10,5 L0,10 z", class: "g-arrowhead sel"}))));
		this.svgEl.append(this.root);
		this.bindCanvas();

		this.inspector = h("aside", {class: "graph-inspector"});
		this.stage = h("div", {class: "graph-stage"}, this.svgEl);

		const states = this.states();
		const initial = h("select", {class: "small", title: "State entered when spawned or loaded (initialState)", onchange: e => {
			this.setKey(this.brain, BRAIN_CLASS, "initialState", e.target.value);
			this.ctx.changed();
			this.redraw();
		}}, h("option", {value: ""}, "(none)"), ...states.filter(s => s.name && !s.parent).map(s =>
			h("option", {value: s.name, selected: this.brain.initialState === s.name ? true : null}, s.name)));
		this.initialSelect = initial;

		const strip = h("div", {class: "graph-strip"},
			h("label", {}, "initialState ", initial),
			h("button", {class: "small", title: "Adds a state (or double-click the canvas)", onclick: () => this.createState()}, "+ State"),
			h("button", {class: "small", title: "Lays every state out again", onclick: () => {
				if(!confirm("Lay every state out again? Your positions are replaced."))
					return;
				this.ensureLayout(true);
				this.ui.view = null;
				this.redraw();
				this.fit();
			}}, "Re-layout"),
			h("button", {class: "small", onclick: () => this.fit()}, "Fit"),
			h("span", {class: "spacer"}),
			h("span", {class: "muted"}, "Drag the ● of a state onto another to add a rule · drop a state on another to nest it · right-click for more"),
			h("button", {class: "small", title: "The brain as a form (Phase A)", onclick: () => this.opts.onList()}, "List"));

		this.body.replaceChildren(h("div", {class: "graph"}, strip, h("div", {class: "graph-main"}, this.stage, this.inspector)));

		this.redraw();
		if(!this.ui.view)
			requestAnimationFrame(() => this.fit());
		else
			this.applyView();
		this.renderInspector();
	}

	queueRedraw(){
		if(this.redrawQueued)
			return;
		this.redrawQueued = true;
		requestAnimationFrame(() => {
			this.redrawQueued = false;
			if(this.svgEl.isConnected)
				this.redraw();
		});
	}

	applyView(){
		const v = this.ui.view || {x: 40, y: 40, zoom: 1};
		this.root.setAttribute("transform", `translate(${v.x} ${v.y}) scale(${v.zoom})`);
	}

	fit(){
		const rect = this.svgEl.getBoundingClientRect();
		const boxes = [...this.boxes.values()];
		if(this.anyRules().length)
			boxes.push(this.anyBox());
		if(boxes.length === 0 || rect.width === 0){
			this.ui.view = {x: 40, y: 40, zoom: 1};
			this.applyView();
			return;
		}
		const minX = Math.min(...boxes.map(b => b.x)) - 60;
		const minY = Math.min(...boxes.map(b => b.y)) - 60;
		const maxX = Math.max(...boxes.map(b => b.x + b.w)) + 60;
		const maxY = Math.max(...boxes.map(b => b.y + b.h)) + 60;
		const zoom = Math.min(1.4, Math.max(0.2, Math.min(rect.width / (maxX - minX), rect.height / (maxY - minY))));
		this.ui.view = {zoom, x: (rect.width - (maxX - minX) * zoom) / 2 - minX * zoom, y: (rect.height - (maxY - minY) * zoom) / 2 - minY * zoom};
		this.applyView();
	}

	anyBox(){
		const p = this.anyPos();
		return {x: p.x, y: p.y, w: ANY_W, h: ANY_H};
	}

	// Issues by state name and by rule ("owner#index"), the worst level of each
	issueMaps(){
		const states = new Map();
		const rules = new Map();
		const rank = {error: 2, warning: 1};
		const put = (map, key, level) => {
			if(!rank[level])
				return;
			if(!map.has(key) || rank[map.get(key)] < rank[level])
				map.set(key, level);
		};
		for(const issue of this.opts.issues()){
			let m = /\.brain\.states\[([^\]]+)\]\.rules\[(\d+)\]/.exec(issue.path);
			if(m){
				put(rules, m[1] + "#" + m[2], issue.level);
				continue;
			}
			m = /\.brain\.anyState\[(\d+)\]/.exec(issue.path);
			if(m){
				put(rules, ANY + "#" + m[1], issue.level);
				continue;
			}
			m = /\.brain\.states\[([^\]]+)\]/.exec(issue.path);
			if(m)
				put(states, m[1], issue.level);
		}
		return {states, rules};
	}

	redraw(){
		this.computeBoxes();
		const byName = this.byNameCache;
		const sel = this.ui.selection;
		const issues = this.issueMaps();
		const layers = {parents: svg("g", {}), edges: svg("g", {}), nodes: svg("g", {}), overlay: svg("g", {})};
		this.overlay = layers.overlay;

		// Nodes: outer parents first, so children are drawn over them
		const ordered = this.states().filter(s => s.name && this.boxes.has(s.name))
			.sort((a, b) => (this.depth.get(a.name) || 0) - (this.depth.get(b.name) || 0));
		for(const s of ordered)
			(this.boxes.get(s.name).parent ? layers.parents : layers.nodes).append(this.nodeShape(s, byName, issues, sel));

		if(this.anyRules().length || (sel && sel.owner === ANY))
			layers.nodes.append(this.anyShape(sel));

		// Rules with a goto
		const edges = [];
		const collect = (ownerName, rules) => rules.forEach((r, i) => {
			if(isObject(r) && r.goto)
				edges.push({owner: ownerName, index: i, rule: r});
		});
		for(const s of this.states()){
			if(s.name)
				collect(s.name, Array.isArray(s.rules) ? s.rules : []);
		}
		collect(ANY, this.anyRules());

		const pairCount = new Map();
		const pairIndex = new Map();
		const pairKey = e => [e.owner, e.rule.goto].sort().join("\u0000");
		for(const e of edges)
			pairCount.set(pairKey(e), (pairCount.get(pairKey(e)) || 0) + 1);
		for(const e of edges){
			const key = pairKey(e);
			const i = pairIndex.get(key) || 0;
			pairIndex.set(key, i + 1);
			layers.edges.append(this.edgeShape(e, i, pairCount.get(key), issues, sel));
		}

		this.root.replaceChildren(layers.parents, layers.edges, layers.nodes, layers.overlay);
		this.refreshStrip();
	}

	refreshStrip(){
		if(!this.initialSelect)
			return;
		const current = this.brain.initialState || "";
		const names = this.states().filter(s => s.name && !s.parent).map(s => s.name);
		this.initialSelect.replaceChildren(h("option", {value: ""}, "(none)"),
			...names.map(n => h("option", {value: n, selected: n === current ? true : null}, n)));
		if(current && !names.includes(current))
			this.initialSelect.append(h("option", {value: current, selected: true}, current + " (missing)"));
	}

	nodeShape(s, byName, issues, sel){
		const box = this.boxes.get(s.name);
		const selected = sel && sel.kind === "state" && sel.name === s.name;
		const level = issues.states.get(s.name);
		const action = isObject(s.action) ? (s.action.type || "?") : "no action";
		const stay = (Array.isArray(s.rules) ? s.rules : []).filter(r => isObject(r) && !r.goto);
		const looks = [s.animation, s.expression].filter(Boolean).join(" · ");
		const g = svg("g", {class: "g-node" + (box.parent ? " parent" : "") + (selected ? " selected" : "") + (level ? " " + level : ""),
			"data-kind": "node", "data-name": s.name});
		const initial = this.isInitial(s, byName);

		g.append(svg("rect", {x: box.x, y: box.y, width: box.w, height: box.h, rx: 6, class: "g-box", "data-kind": "node", "data-name": s.name}));
		if(box.parent){
			g.append(svg("text", {x: box.x + 10, y: box.y + 18, class: "g-name", "data-kind": "node", "data-name": s.name},
				(initial ? "▶ " : "") + s.name, svg("tspan", {class: "g-sub"}, "  " + action)));
		}
		else{
			g.append(svg("text", {x: box.x + 10, y: box.y + 19, class: "g-name", "data-kind": "node", "data-name": s.name}, (initial ? "▶ " : "") + s.name));
			g.append(svg("text", {x: box.x + 10, y: box.y + 36, class: "g-sub", "data-kind": "node", "data-name": s.name}, action));
			g.append(svg("text", {x: box.x + 10, y: box.y + 51, class: "g-sub dim", "data-kind": "node", "data-name": s.name}, looks || "inherits stance and face"));
		}
		if(stay.length){
			g.append(svg("text", {x: box.x + box.w - 8, y: box.y + (box.parent ? 18 : 51), class: "g-stay", "text-anchor": "end", "data-kind": "node", "data-name": s.name},
				`+${stay.length}`, svg("title", {}, "Rules that don't change state: " + stay.map(r => (isObject(r.trigger) ? r.trigger.type : "?") + (isObject(r.action) ? " → " + r.action.type : "")).join(", "))));
		}
		// Handle to drag new rules from
		g.append(svg("circle", {cx: box.x + box.w, cy: box.y + (box.parent ? HEADER / 2 : box.h / 2), r: 6, class: "g-port", "data-kind": "port", "data-name": s.name},
			svg("title", {}, "Drag onto a state to add a rule that goes there")));
		return g;
	}

	anyShape(sel){
		const b = this.anyBox();
		const selected = sel && sel.kind === "any";
		const g = svg("g", {class: "g-node any" + (selected ? " selected" : ""), "data-kind": "any"});
		g.append(svg("rect", {x: b.x, y: b.y, width: b.w, height: b.h, rx: 17, class: "g-box", "data-kind": "any"}));
		g.append(svg("text", {x: b.x + b.w / 2, y: b.y + 21, class: "g-name", "text-anchor": "middle", "data-kind": "any"}, "Any state"));
		g.append(svg("circle", {cx: b.x + b.w, cy: b.y + b.h / 2, r: 6, class: "g-port", "data-kind": "port", "data-name": ANY},
			svg("title", {}, "Drag onto a state to add an anyState rule")));
		return g;
	}

	boxFor(name){
		return name === ANY ? this.anyBox() : this.boxes.get(name);
	}

	edgeGeometry(e, i, n){
		const from = this.boxFor(e.owner);
		const to = this.boxes.get(e.rule.goto);
		const center = b => ({x: b.x + b.w / 2, y: b.y + b.h / 2});

		// Missing target: a short red stub
		if(!to){
			const s = {x: from.x + from.w, y: from.y + from.h / 2 + i * 12};
			return {d: `M${s.x},${s.y} L${s.x + 70},${s.y}`, label: {x: s.x + 74, y: s.y + 4}, head: {x: s.x + 70, y: s.y}, missing: true};
		}

		// A goto to itself: a loop over the top right corner
		if(e.owner === e.rule.goto){
			const k = 1 + i * 0.5;
			const sx = from.x + from.w - 40, sy = from.y;
			const ex = from.x + from.w, ey = from.y + 22;
			return {d: `M${sx},${sy} C${sx + 10},${sy - 50 * k} ${ex + 50 * k},${ey - 10} ${ex},${ey}`,
				label: {x: ex + 14 * k, y: sy - 24 * k}, head: {x: ex, y: ey}};
		}

		const contains = (outer, inner) => inner.x >= outer.x && inner.y >= outer.y && inner.x + inner.w <= outer.x + outer.w && inner.y + inner.h <= outer.y + outer.h;
		if(contains(to, from) || contains(from, to)){
			// Into or out of an enclosing parent: through the parent's header
			const inner = contains(to, from) ? from : to;
			const outer = contains(to, from) ? to : from;
			const ix = inner.x + inner.w / 2 + (i - (n - 1) / 2) * 18;
			const top = {x: ix, y: inner.y};
			const header = {x: ix, y: outer.y + HEADER - 4};
			const [s, t] = contains(to, from) ? [top, header] : [header, top];
			const c = {x: ix + 40, y: (s.y + t.y) / 2};
			return {d: `M${s.x},${s.y} Q${c.x},${c.y} ${t.x},${t.y}`, label: {x: c.x - 10, y: c.y}, head: t};
		}

		const a = center(from), b = center(to);
		// Arrows between the same two states curve apart; the normal follows the sorted pair, so both directions share it
		const [p, q] = e.owner < e.rule.goto ? [a, b] : [b, a];
		const len = Math.hypot(q.x - p.x, q.y - p.y) || 1;
		const nx = -(q.y - p.y) / len, ny = (q.x - p.x) / len;
		const offset = (i - (n - 1) / 2) * 34;
		const c = {x: (a.x + b.x) / 2 + nx * offset, y: (a.y + b.y) / 2 + ny * offset};
		const s = clip(from, c, a);
		const t = clip(to, c, b);
		const mid = {x: 0.25 * s.x + 0.5 * c.x + 0.25 * t.x, y: 0.25 * s.y + 0.5 * c.y + 0.25 * t.y};
		return {d: `M${s.x},${s.y} Q${c.x},${c.y} ${t.x},${t.y}`, label: mid, head: t};
	}

	edgeShape(e, i, n, issues, sel){
		const geo = this.edgeGeometry(e, i, n);
		const key = e.owner + "#" + e.index;
		const selected = sel && sel.kind === "rule" && sel.owner === e.owner && sel.index === e.index;
		const level = geo.missing ? "error" : issues.rules.get(key);
		const trigger = isObject(e.rule.trigger) ? (e.rule.trigger.type || "?") : "no trigger";
		const action = isObject(e.rule.action) ? " / " + (e.rule.action.type || "?") : "";
		const data = {"data-kind": "edge", "data-owner": e.owner, "data-index": String(e.index)};
		const g = svg("g", {class: "g-edge" + (selected ? " selected" : "") + (level ? " " + level : ""), ...data});

		g.append(svg("path", {d: geo.d, class: "g-hit", ...data}));
		g.append(svg("path", {d: geo.d, class: "g-line", "marker-end": selected ? "url(#gArrowSel)" : "url(#gArrow)", ...data}));
		g.append(svg("text", {x: geo.label.x, y: geo.label.y, class: "g-label", "text-anchor": geo.missing ? "start" : "middle", ...data},
			geo.missing ? `${trigger} → ${e.rule.goto} (missing)` : trigger + action));
		// The head can be dragged onto another state
		g.append(svg("circle", {cx: geo.head.x, cy: geo.head.y, r: 6, class: "g-head", "data-kind": "head", "data-owner": e.owner, "data-index": String(e.index)},
			svg("title", {}, "Drag onto another state to change where this rule goes")));
		return g;
	}

	// Pointer ---------------------------------------------------------------------------

	toWorld(ev){
		const r = this.svgEl.getBoundingClientRect();
		const v = this.ui.view || {x: 0, y: 0, zoom: 1};
		return {x: (ev.clientX - r.left - v.x) / v.zoom, y: (ev.clientY - r.top - v.y) / v.zoom};
	}

	// The deepest state under a point, skipping some (the dragged state and its children)
	stateAt(point, skip = new Set()){
		let best = null;
		let bestArea = Infinity;
		for(const [name, b] of this.boxes){
			if(skip.has(name))
				continue;
			if(point.x >= b.x && point.x <= b.x + b.w && point.y >= b.y && point.y <= b.y + b.h && b.w * b.h < bestArea){
				best = name;
				bestArea = b.w * b.h;
			}
		}
		return best;
	}

	bindCanvas(){
		const el = this.svgEl;

		el.addEventListener("wheel", ev => {
			ev.preventDefault();
			const v = this.ui.view || {x: 0, y: 0, zoom: 1};
			const r = el.getBoundingClientRect();
			const mx = ev.clientX - r.left, my = ev.clientY - r.top;
			const zoom = Math.min(2.5, Math.max(0.15, v.zoom * (ev.deltaY > 0 ? 0.9 : 1.1)));
			this.ui.view = {zoom, x: mx - (mx - v.x) * zoom / v.zoom, y: my - (my - v.y) * zoom / v.zoom};
			this.applyView();
		}, {passive: false});

		el.addEventListener("dblclick", ev => {
			if(ev.target.closest(".g-node, .g-edge"))
				return;
			const p = this.toWorld(ev);
			this.createState(p.x - W / 2, p.y - H / 2);
		});

		el.addEventListener("contextmenu", ev => {
			const target = ev.target.closest("[data-kind]");
			if(!target || target.dataset.kind !== "node")
				return;
			ev.preventDefault();
			this.select({kind: "state", name: target.dataset.name});
			this.contextMenu(ev, target.dataset.name);
		});

		el.addEventListener("keydown", ev => {
			if(ev.key !== "Delete" && ev.key !== "Backspace")
				return;
			const sel = this.ui.selection;
			if(sel && sel.kind === "state"){
				ev.preventDefault();
				this.deleteState(sel.name);
			}
			else if(sel && sel.kind === "rule"){
				ev.preventDefault();
				this.deleteRule(sel.owner, sel.index);
			}
		});

		el.addEventListener("pointerdown", ev => {
			if(ev.button !== 0)
				return;
			el.focus({preventScroll: true});
			const target = ev.target.closest("[data-kind]");
			const kind = target ? target.dataset.kind : "bg";

			if(kind === "port")
				return this.dragConnect(ev, target.dataset.name);
			if(kind === "head")
				return this.dragReconnect(ev, target.dataset.owner, parseInt(target.dataset.index, 10));
			if(kind === "node")
				return this.dragNode(ev, target.dataset.name);
			if(kind === "any")
				return this.dragAny(ev);
			if(kind === "edge"){
				this.select({kind: "rule", owner: target.dataset.owner, index: parseInt(target.dataset.index, 10)});
				return;
			}
			this.dragPan(ev);
		});
	}

	// Window listeners: the graph is redrawn while dragging
	track(onMove, onUp){
		const move = ev => onMove(ev);
		const up = ev => {
			window.removeEventListener("pointermove", move);
			window.removeEventListener("pointerup", up);
			onUp(ev);
		};
		window.addEventListener("pointermove", move);
		window.addEventListener("pointerup", up);
	}

	dragPan(ev){
		const start = {x: ev.clientX, y: ev.clientY, view: Object.assign({x: 0, y: 0, zoom: 1}, this.ui.view)};
		let moved = false;
		this.track(e => {
			if(Math.abs(e.clientX - start.x) + Math.abs(e.clientY - start.y) > DRAG_THRESHOLD)
				moved = true;
			this.ui.view = {zoom: start.view.zoom, x: start.view.x + e.clientX - start.x, y: start.view.y + e.clientY - start.y};
			this.applyView();
		}, () => {
			if(!moved)
				this.select(null);
		});
	}

	dragAny(ev){
		const start = this.toWorld(ev);
		const origin = Object.assign({}, this.anyPos());
		let moved = false;
		this.track(e => {
			const p = this.toWorld(e);
			if(!moved && Math.hypot(p.x - start.x, p.y - start.y) * (this.ui.view ? this.ui.view.zoom : 1) < DRAG_THRESHOLD)
				return;
			moved = true;
			this.ui.layout.anyState = {x: Math.round(origin.x + p.x - start.x), y: Math.round(origin.y + p.y - start.y)};
			this.redraw();
		}, () => {
			if(moved)
				this.saveLayout();
			else
				this.select({kind: "any"});
		});
	}

	// Moves a state (with its children). Released over another state: becomes its child. Out of its parent: unparented
	dragNode(ev, name){
		const byName = this.byName();
		const state = byName.get(name);
		if(!state)
			return;
		const start = this.toWorld(ev);
		const moving = [name, ...this.descendants(name, byName)];
		const origins = new Map(moving.map(n => [n, Object.assign({x: 0, y: 0}, this.pos(n))]));
		const skip = new Set(moving);
		let moved = false;
		let dropTarget = null;

		this.track(e => {
			const p = this.toWorld(e);
			if(!moved && Math.hypot(p.x - start.x, p.y - start.y) * (this.ui.view ? this.ui.view.zoom : 1) < DRAG_THRESHOLD)
				return;
			moved = true;
			for(const n of moving){
				const o = origins.get(n);
				this.setPos(n, o.x + p.x - start.x, o.y + p.y - start.y);
			}
			this.redraw();
			dropTarget = this.stateAt(p, skip);
			if(dropTarget){
				const b = this.boxes.get(dropTarget);
				this.overlay.replaceChildren(svg("rect", {x: b.x - 3, y: b.y - 3, width: b.w + 6, height: b.h + 6, rx: 8, class: "g-drop"}));
			}
		}, e => {
			if(!moved){
				this.select({kind: "state", name});
				return;
			}
			const current = this.parentOf(state, byName);
			if(dropTarget && (!current || dropTarget !== current.name)){
				if(this.descendants(name, byName).has(dropTarget)){
					this.opts.toast("A state can't be inside its own child", "error");
				}
				else{
					this.setKey(state, "StateDef", "parent", dropTarget);
					// Below the parent's header, so its name stays readable
					const pp = this.pos(dropTarget);
					const own = this.pos(name);
					const dy = pp && own ? pp.y + HEADER + 6 - own.y : 0;
					if(dy > 0){
						for(const n of moving){
							const p = this.pos(n);
							this.setPos(n, p.x, p.y + dy);
						}
					}
					this.opts.toast(`${name} is now inside ${dropTarget}`, "ok");
				}
				this.ctx.changed();
			}
			else if(!dropTarget && current){
				this.setKey(state, "StateDef", "parent", null);
				if(current.initialChild === name)
					this.setKey(current, "StateDef", "initialChild", null);
				this.opts.toast(`${name} is no longer inside ${current.name}`, "ok");
				this.ctx.changed();
			}
			this.saveLayout();
			this.select({kind: "state", name});
		});
	}

	// A line from a state's handle; released on a state, it becomes a rule that goes there
	dragConnect(ev, from){
		ev.stopPropagation();
		const fromBox = this.boxFor(from);
		const s = {x: fromBox.x + fromBox.w, y: fromBox.y + (from === ANY ? fromBox.h / 2 : (fromBox.parent ? HEADER / 2 : fromBox.h / 2))};
		this.track(e => {
			const p = this.toWorld(e);
			const target = this.stateAt(p);
			const shapes = [svg("path", {d: `M${s.x},${s.y} L${p.x},${p.y}`, class: "g-temp", "marker-end": "url(#gArrowSel)"})];
			if(target){
				const b = this.boxes.get(target);
				shapes.push(svg("rect", {x: b.x - 3, y: b.y - 3, width: b.w + 6, height: b.h + 6, rx: 8, class: "g-drop"}));
			}
			this.overlay.replaceChildren(...shapes);
		}, e => {
			this.overlay.replaceChildren();
			const target = this.stateAt(this.toWorld(e));
			if(target)
				this.addRule(from, target);
		});
	}

	dragReconnect(ev, owner, index){
		ev.stopPropagation();
		const rule = this.ruleOf(owner, index);
		if(!rule)
			return;
		this.select({kind: "rule", owner, index});
		this.track(e => {
			const p = this.toWorld(e);
			const target = this.stateAt(p);
			const shapes = [svg("circle", {cx: p.x, cy: p.y, r: 6, class: "g-head live"})];
			if(target){
				const b = this.boxes.get(target);
				shapes.push(svg("rect", {x: b.x - 3, y: b.y - 3, width: b.w + 6, height: b.h + 6, rx: 8, class: "g-drop"}));
			}
			this.overlay.replaceChildren(...shapes);
		}, e => {
			this.overlay.replaceChildren();
			const target = this.stateAt(this.toWorld(e));
			if(target && target !== rule.goto){
				this.setKey(rule, "TriggerRule", "goto", target);
				this.ctx.changed();
				this.redraw();
				this.renderInspector();
			}
		});
	}

	// Edits -----------------------------------------------------------------------------

	ruleOf(owner, index){
		const list = owner === ANY ? this.anyRules() : ((this.byName().get(owner) || {}).rules || []);
		return isObject(list[index]) ? list[index] : null;
	}

	uniqueName(base){
		const names = new Set(this.states().map(s => s.name));
		let i = 1;
		while(names.has(`${base} ${i}`))
			i++;
		return `${base} ${i}`;
	}

	createState(x, y){
		const state = this.schema.newObject("StateDef");
		const name = this.uniqueName("State");
		state.name = name;
		if(!Array.isArray(this.brain.states))
			this.brain.states = [];
		arrayInsert(this.brain, "states", this.brain.states.length, state);

		if(x === undefined){
			// The middle of the visible canvas
			const r = this.svgEl.getBoundingClientRect();
			const v = this.ui.view || {x: 0, y: 0, zoom: 1};
			x = (r.width / 2 - v.x) / v.zoom - W / 2;
			y = (r.height / 2 - v.y) / v.zoom - H / 2;
		}
		this.setPos(name, x, y);
		if(!this.brain.initialState)
			this.setKey(this.brain, BRAIN_CLASS, "initialState", name);
		this.saveLayout();
		this.ctx.changed();
		this.select({kind: "state", name});
	}

	addRule(from, to){
		const rule = this.schema.newObject("TriggerRule");
		this.setKey(rule, "TriggerRule", "goto", to);
		let owner = from, index;
		if(from === ANY){
			if(!Array.isArray(this.brain.anyState))
				setOrdered(this.brain, "anyState", [], this.order(BRAIN_CLASS));
			index = this.brain.anyState.length;
			arrayInsert(this.brain, "anyState", index, rule);
		}
		else{
			const state = this.byName().get(from);
			if(!Array.isArray(state.rules))
				this.setKey(state, "StateDef", "rules", []);
			index = state.rules.length;
			arrayInsert(state, "rules", index, rule);
		}
		this.ctx.changed();
		this.opts.toast(`Added a rule from ${from === ANY ? "Any state" : from} to ${to}: pick its trigger in the inspector`, "ok");
		this.select({kind: "rule", owner, index});
	}

	renameState(oldName, newName){
		newName = (newName || "").trim();
		if(newName === oldName)
			return true;
		if(!newName){
			this.opts.toast("A state needs a name", "error");
			return false;
		}
		if(this.states().some(s => s.name === newName)){
			this.opts.toast(`There's already a state called ${newName}`, "error");
			return false;
		}

		const fixRules = rules => {
			for(const r of Array.isArray(rules) ? rules : []){
				if(isObject(r) && r.goto === oldName)
					r.goto = newName;
			}
		};
		for(const s of this.states()){
			if(s.name === oldName)
				s.name = newName;
			if(s.parent === oldName)
				s.parent = newName;
			if(s.initialChild === oldName)
				s.initialChild = newName;
			fixRules(s.rules);
		}
		fixRules(this.brain.anyState);
		if(this.brain.initialState === oldName)
			this.brain.initialState = newName;

		if(this.ui.layout.states[oldName]){
			this.ui.layout.states[newName] = this.ui.layout.states[oldName];
			delete this.ui.layout.states[oldName];
			this.saveLayout();
		}
		this.ctx.changed();
		this.select({kind: "state", name: newName});
		return true;
	}

	deleteState(name){
		const byName = this.byName();
		const state = byName.get(name);
		if(!state)
			return;
		const parent = this.parentOf(state, byName);
		const kids = this.childrenOf(name, byName);
		const incoming = [];
		for(const s of this.states()){
			(Array.isArray(s.rules) ? s.rules : []).forEach((r, i) => {
				if(isObject(r) && r.goto === name && s.name !== name)
					incoming.push([s, i]);
			});
		}
		const anyIncoming = this.anyRules().map((r, i) => [r, i]).filter(([r]) => isObject(r) && r.goto === name);

		const changes = [];
		if(incoming.length + anyIncoming.length)
			changes.push(`${incoming.length + anyIncoming.length} rule(s) that go to ${name} are removed`);
		if(kids.length)
			changes.push(`${kids.map(k => k.name).join(", ")} move to ${parent ? parent.name : "the top level"}`);
		if(this.brain.initialState === name)
			changes.push("initialState is cleared");
		if(parent && parent.initialChild === name)
			changes.push(`${parent.name}'s initialChild is cleared`);
		if(!confirm(`Delete the state ${name}?` + (changes.length ? "\n\n- " + changes.join("\n- ") : "")))
			return;

		// Rules that go to it, from the last so indexes stay right
		for(const [s, i] of incoming.reverse())
			arrayRemove(s, "rules", i);
		for(const [, i] of anyIncoming.reverse())
			arrayRemove(this.brain, "anyState", i);
		for(const k of kids)
			this.setKey(k, "StateDef", "parent", parent ? parent.name : null);
		if(this.brain.initialState === name)
			this.setKey(this.brain, BRAIN_CLASS, "initialState", null);
		if(parent && parent.initialChild === name)
			this.setKey(parent, "StateDef", "initialChild", null);

		arrayRemove(this.brain, "states", this.brain.states.indexOf(state));
		delete this.ui.layout.states[name];
		this.saveLayout();
		this.ctx.changed();
		this.select(null);
	}

	deleteRule(owner, index){
		if(!confirm("Delete this rule?"))
			return;
		if(owner === ANY)
			arrayRemove(this.brain, "anyState", index);
		else
			arrayRemove(this.byName().get(owner), "rules", index);
		this.ctx.changed();
		this.select(owner === ANY ? null : {kind: "state", name: owner});
	}

	duplicateState(name){
		const state = this.byName().get(name);
		if(!state)
			return;
		const copy = clone(state);
		copy.name = this.uniqueName(name);
		removeKey(copy, "initialChild");
		arrayInsert(this.brain, "states", this.brain.states.indexOf(state) + 1, copy);
		const p = this.pos(name) || {x: 0, y: 0};
		this.setPos(copy.name, p.x + 30, p.y + 30);
		this.saveLayout();
		this.ctx.changed();
		this.select({kind: "state", name: copy.name});
	}

	setInitial(name){
		const byName = this.byName();
		const state = byName.get(name);
		const parent = state ? this.parentOf(state, byName) : null;
		if(parent)
			this.setKey(parent, "StateDef", "initialChild", name);
		else
			this.setKey(this.brain, BRAIN_CLASS, "initialState", name);
		this.ctx.changed();
		this.redraw();
		this.renderInspector();
	}

	contextMenu(ev, name){
		document.querySelectorAll(".g-menu").forEach(m => m.remove());
		const byName = this.byName();
		const state = byName.get(name);
		const parent = state ? this.parentOf(state, byName) : null;
		const item = (text, fn) => h("li", {onclick: () => {menu.remove(); fn();}}, text);
		const menu = h("ul", {class: "g-menu", style: `left:${ev.clientX}px;top:${ev.clientY}px`},
			item(parent ? `Set as ${parent.name}'s initialChild` : "Set as initialState", () => this.setInitial(name)),
			item("Rename…", () => {
				const answer = prompt("New name of " + name, name);
				if(answer !== null)
					this.renameState(name, answer);
			}),
			item("Duplicate", () => this.duplicateState(name)),
			item("★ Save as preset", () => this.ctx.savePreset("class:StateDef", state)),
			parent ? item(`Take out of ${parent.name}`, () => {
				this.setKey(state, "StateDef", "parent", null);
				if(parent.initialChild === name)
					this.setKey(parent, "StateDef", "initialChild", null);
				this.ctx.changed();
				this.redraw();
			}) : null,
			item("Delete", () => this.deleteState(name)));
		document.body.append(menu);
		const close = e => {
			if(!menu.contains(e.target)){
				menu.remove();
				window.removeEventListener("pointerdown", close, true);
			}
		};
		window.addEventListener("pointerdown", close, true);
	}

	// Selection and inspector -------------------------------------------------------------

	select(selection){
		this.ui.selection = selection;
		this.redraw();
		this.renderInspector();
	}

	renderInspector(){
		const sel = this.ui.selection;
		const box = this.inspector;
		const ctx = Object.assign({}, this.ctx, {rerender: () => {this.opts.ctx.rerender();}});

		if(sel && sel.kind === "state"){
			const state = this.byName().get(sel.name);
			if(state){
				const path = `EntityDefinition.brain.states[${state.name}]`;
				const nameInput = h("input", {type: "text", value: state.name, title: "Renaming also renames every goto, parent, initialChild and initialState that names it",
					onchange: e => {
						if(!this.renameState(sel.name, e.target.value))
							e.target.value = sel.name;
					}});
				const fields = h("div", {class: "fields"});
				renderFields(fields, state, "StateDef", ctx, path, f => f.key !== "name");
				box.replaceChildren(
					h("div", {class: "gi-head"}, h("span", {class: "muted"}, "State"), nameInput),
					h("div", {class: "gi-tools"},
						h("button", {class: "small", onclick: () => this.setInitial(state.name)}, "Set initial"),
						h("button", {class: "small", onclick: () => this.duplicateState(state.name)}, "Duplicate"),
						h("button", {class: "small", onclick: () => this.ctx.savePreset("class:StateDef", state)}, "★"),
						h("button", {class: "small danger", onclick: () => this.deleteState(state.name)}, "Delete")),
					h("div", {class: "classdoc"}, this.schema.doc("StateDef")),
					fields);
				return;
			}
		}

		if(sel && sel.kind === "rule"){
			const rule = this.ruleOf(sel.owner, sel.index);
			if(rule){
				const path = sel.owner === ANY ? `EntityDefinition.brain.anyState[${sel.index}]` : `EntityDefinition.brain.states[${sel.owner}].rules[${sel.index}]`;
				const fields = h("div", {class: "fields"});
				renderFields(fields, rule, "TriggerRule", ctx, path);
				box.replaceChildren(
					h("div", {class: "gi-head"}, h("span", {class: "muted"}, "Rule"),
						h("strong", {}, `${sel.owner === ANY ? "Any state" : sel.owner} → ${rule.goto || "(stays)"}`)),
					h("div", {class: "gi-tools"},
						sel.owner !== ANY ? h("button", {class: "small", onclick: () => this.select({kind: "state", name: sel.owner})}, "← " + sel.owner) : null,
						h("button", {class: "small", onclick: () => this.ctx.savePreset("class:TriggerRule", rule)}, "★"),
						h("button", {class: "small danger", onclick: () => this.deleteRule(sel.owner, sel.index)}, "Delete")),
					h("div", {class: "classdoc"}, this.schema.doc("TriggerRule")),
					fields);
				return;
			}
		}

		// Nothing (or Any state) selected: the brain's own fields
		const fields = h("div", {class: "fields"});
		renderFields(fields, this.brain, BRAIN_CLASS, ctx, "EntityDefinition.brain",
			f => f.key !== "states" && f.key !== "initialState" && (sel && sel.kind === "any" ? f.key === "anyState" : true));
		box.replaceChildren(
			h("div", {class: "gi-head"}, h("strong", {}, sel && sel.kind === "any" ? "Any state rules" : "Brain")),
			h("div", {class: "classdoc"}, sel && sel.kind === "any" ? "Rules that apply in every state" : "Click a state or an arrow to edit it. Double-click the canvas to add a state."),
			fields);
	}
}

// Where the line from a box's centre towards a point leaves the box
function clip(box, toward, center){
	const dx = toward.x - center.x;
	const dy = toward.y - center.y;
	if(dx === 0 && dy === 0)
		return center;
	const tx = dx !== 0 ? (box.w / 2) / Math.abs(dx) : Infinity;
	const ty = dy !== 0 ? (box.h / 2) / Math.abs(dy) : Infinity;
	const t = Math.min(tx, ty, 1);
	return {x: center.x + dx * t, y: center.y + dy * t};
}
