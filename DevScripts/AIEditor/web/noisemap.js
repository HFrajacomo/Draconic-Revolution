/*
The "Noise map" tab of spawn tables (editable) and of the spawning settings (read only), see Game Details/AI_Editor.md
	Chart: the danger × wildness square of one layer and category. The background is the table the game would pick at each point
	(spawnnoise.select), hatched where no box holds the point and the nearest box wins. Every table's boxes are outlined; the open
	table's can be moved and resized (snapped to 0.01)
	World preview: the regions around 0,0 for a seed, coloured by the table each takes (spawnnoise.getNoise + select, like SpawnRegions)
	The open document's unsaved values are used together with the other tables as they are on disk
*/
import {h} from "./forms.js";
import {api, query} from "./api.js";
import {isObject, strip, arrayInsert, arrayRemove} from "./model.js";
import {CATEGORIES, LAYERS, getNoise, select, regionBlocks, noiseScaleOf} from "./spawnnoise.js";

const SVG = "http://www.w3.org/2000/svg";
const CHART = 400;
const PAD = 30;
const RASTER = 100;
const PREVIEW = 512;
const SNAP = 0.01;
const SEED_KEY = "aieditor.noiseSeed";

// Preview view per session: centre region and regions across
const view = {cx: 0, cz: 0, span: 64, layer: "SURFACE", category: "HOSTILE"};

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
		if(child !== null && child !== undefined)
			el.append(child instanceof Node ? child : document.createTextNode(String(child)));
	}
	return el;
}

function snap(v){
	return Math.min(1, Math.max(0, Math.round(v / SNAP) * SNAP));
}

function round2(v){
	return Math.round(v * 100) / 100;
}

// Stable colour of a table: its position among the candidates
function colorOf(index, alpha = 1){
	const hue = (index * 137.508 + 200) % 360;
	return `hsla(${hue.toFixed(0)}, 55%, 55%, ${alpha})`;
}

/*
Renders the tab into body
	opts: {cls: "SpawnTable" | "SpawningConfig", value (the open document, annotated), originalName, ctx}
*/
export async function renderNoiseMap(body, opts){
	const wrap = h("div", {class: "noisemap"}, h("p", {class: "muted"}, "Loading the spawn tables…"));
	body.append(wrap);

	let tables, config;
	try{
		[tables, config] = await Promise.all([
			api("GET", "/api/spawntables"),
			opts.cls === "SpawningConfig" ? Promise.resolve(null) : api("GET", "/api/doc?" + query({class: "SpawningConfig", name: "SPAWNING"})).then(strip)
		]);
	}
	catch(e){
		wrap.replaceChildren(h("p", {class: "empty error"}, "Can't load the spawn tables or SPAWNING.json: " + e.message));
		return;
	}

	new NoiseMap(wrap, opts, tables, config).render();
}

class NoiseMap{
	constructor(wrap, opts, tables, config){
		this.wrap = wrap;
		this.opts = opts;
		this.ctx = opts.ctx;
		this.diskTables = tables;
		this.diskConfig = config;
		this.editable = opts.cls === "SpawnTable";
		this.seed = parseInt(localStorage.getItem(SEED_KEY) || "0", 10) || 0;
		this.selectedBox = -1;
	}

	// The settings in use: the open SPAWNING.json, or the one on disk
	config(){
		return this.opts.cls === "SpawningConfig" ? strip(this.opts.value) : this.diskConfig;
	}

	// The open table (annotated, edited in place)
	table(){
		return this.editable ? this.opts.value : null;
	}

	layer(){
		const t = this.table();
		return t ? t.layer : view.layer;
	}

	category(){
		const t = this.table();
		return t ? t.category : view.category;
	}

	// Tables of the layer and category, in list order, with the open table's unsaved values in place of its file
	candidates(){
		const open = this.table();
		const openName = open ? (this.opts.originalName || open.name) : null;
		const list = [];
		let placed = false;

		for(const t of this.diskTables){
			if(!isObject(t))
				continue;
			if(open && (t.name === openName || t.name === open.name)){
				if(!placed){
					list.push(Object.assign(strip(open), {$open: true}));
					placed = true;
				}
				continue;
			}
			list.push(t);
		}
		// A new table is appended to the list when saved
		if(open && !placed)
			list.push(Object.assign(strip(open), {$open: true}));

		return list.filter(t => t.layer === this.layer() && t.category === this.category());
	}

	render(){
		const layer = this.layer();
		const category = this.category();
		const head = h("div", {class: "nm-head"});

		if(this.editable){
			head.append(h("span", {}, "Layer ", h("strong", {}, layer || "?"), " · category ", h("strong", {}, category || "?"),
				h("span", {class: "muted"}, " (set in General)")));
		}
		else{
			head.append(
				h("label", {}, "Layer ", h("select", {class: "small", onchange: e => {view.layer = e.target.value; this.render();}},
					...LAYERS.map(l => h("option", {value: l, selected: l === view.layer ? true : null}, l)))),
				h("label", {}, "Category ", h("select", {class: "small", onchange: e => {view.category = e.target.value; this.render();}},
					...CATEGORIES.map(c => h("option", {value: c, selected: c === view.category ? true : null}, c)))));
		}

		head.append(h("label", {title: "The world's seed: the preview shows the regions the game gives this world"}, "Seed ",
			h("input", {type: "number", step: "1", value: String(this.seed), onchange: e => {
				this.seed = parseInt(e.target.value, 10) || 0;
				localStorage.setItem(SEED_KEY, String(this.seed));
				this.drawPreview();
			}})));

		this.wrap.replaceChildren(head);

		if(!LAYERS.includes(layer) || !CATEGORIES.includes(category)){
			this.wrap.append(h("p", {class: "empty error"}, "The table needs a valid layer and category (General tab) to be drawn."));
			return;
		}

		this.chartBox = h("div", {class: "nm-chart"});
		this.boxList = h("div", {class: "nm-boxes"});
		this.previewBox = h("div", {class: "nm-preview"});
		this.legend = h("div", {class: "nm-legend"});
		this.tooltip = h("div", {class: "nm-tip muted"}, "Hover a region");

		this.wrap.append(h("div", {class: "nm-panels"},
			h("section", {}, h("h4", {}, "Noise boxes (danger × wildness)"), this.chartBox, this.boxList),
			h("section", {}, h("h4", {}, "World preview"), this.previewBox, this.tooltip, this.legend)));

		this.drawChart();
		this.drawPreview();
	}

	// Chart -----------------------------------------------------------------------

	drawChart(){
		const list = this.candidates();
		const size = CHART + PAD;
		const canvas = h("canvas", {width: RASTER, height: RASTER, class: "nm-raster"});
		const g = canvas.getContext("2d");
		const hatch = this.hatchPattern(g);

		// Background: the table picked at each cell's centre (x: danger, y: wildness from the bottom)
		for(let i = 0; i < RASTER; i++){
			for(let j = 0; j < RASTER; j++){
				const danger = (i + 0.5) / RASTER;
				const wildness = 1 - (j + 0.5) / RASTER;
				const picked = select(list, danger, wildness);
				if(!picked)
					continue;
				const index = list.indexOf(picked.table);
				g.fillStyle = colorOf(index, picked.inside ? 0.55 : 0.28);
				g.fillRect(i, j, 1, 1);
				if(!picked.inside){
					g.fillStyle = hatch;
					g.fillRect(i, j, 1, 1);
				}
			}
		}

		canvas.style.left = PAD + "px";
		canvas.style.width = CHART + "px";
		canvas.style.height = CHART + "px";

		const overlay = svg("svg", {width: size, height: size + 4, class: "nm-svg"});
		this.overlay = overlay;

		// Axes
		overlay.append(svg("rect", {x: PAD, y: 0, width: CHART, height: CHART, class: "nm-frame"}));
		for(const t of [0, 0.25, 0.5, 0.75, 1]){
			overlay.append(svg("text", {x: PAD + t * CHART, y: CHART + 14, class: "nm-axis", "text-anchor": "middle"}, String(t)));
			overlay.append(svg("text", {x: PAD - 4, y: CHART - t * CHART + 4, class: "nm-axis", "text-anchor": "end"}, String(t)));
		}
		overlay.append(svg("text", {x: PAD + CHART / 2, y: CHART + 27, class: "nm-axis", "text-anchor": "middle"}, "danger →"));
		overlay.append(svg("text", {x: 9, y: CHART / 2, class: "nm-axis", "text-anchor": "middle", transform: `rotate(-90 9 ${CHART / 2})`}, "wildness →"));

		// Boxes of every table; the open one's last, on top
		const order = [...list.keys()].sort((a, b) => (list[a].$open ? 1 : 0) - (list[b].$open ? 1 : 0));
		for(const index of order){
			const t = list[index];
			(Array.isArray(t.noise) ? t.noise : []).forEach((box, b) => {
				if(!box || !Array.isArray(box.danger) || !Array.isArray(box.wildness))
					return;
				overlay.append(this.boxShape(t, index, box, b));
			});
		}

		this.chartBox.replaceChildren(h("div", {class: "nm-stack", style: `width:${size}px;height:${size + 4}px`}, canvas, overlay));
		this.drawBoxList(list);
	}

	hatchPattern(g){
		const tile = document.createElement("canvas");
		tile.width = tile.height = 4;
		const t = tile.getContext("2d");
		t.fillStyle = "rgba(0, 0, 0, 0.35)";
		t.fillRect(0, 3, 1, 1);
		t.fillRect(1, 2, 1, 1);
		t.fillRect(2, 1, 1, 1);
		t.fillRect(3, 0, 1, 1);
		return g.createPattern(tile, "repeat");
	}

	toChart(danger, wildness){
		return [PAD + danger * CHART, (1 - wildness) * CHART];
	}

	boxShape(t, index, box, b){
		const [x0, y1] = this.toChart(box.danger[0], box.wildness[0]);
		const [x1, y0] = this.toChart(box.danger[1], box.wildness[1]);
		const open = !!t.$open && this.editable;
		const selected = open && b === this.selectedBox;
		const group = svg("g", {class: "nm-box" + (open ? " open" : "") + (selected ? " selected" : "")});
		const priority = typeof box.priority === "number" && box.priority !== 0 ? ` (p${box.priority})` : "";

		group.append(svg("rect", {x: x0, y: y0, width: Math.max(1, x1 - x0), height: Math.max(1, y1 - y0), stroke: colorOf(index), fill: "transparent",
			onpointerdown: open ? e => this.startDrag(e, b, "move") : null},
			svg("title", {}, `${t.name}: danger [${box.danger.join(", ")}], wildness [${box.wildness.join(", ")}]${priority}`)));
		group.append(svg("text", {x: x0 + 4, y: y0 + 13, class: "nm-label"}, t.name + priority));

		if(open){
			const handles = {nw: [x0, y0], n: [(x0 + x1) / 2, y0], ne: [x1, y0], e: [x1, (y0 + y1) / 2],
				se: [x1, y1], s: [(x0 + x1) / 2, y1], sw: [x0, y1], w: [x0, (y0 + y1) / 2]};
			for(const [edge, [hx, hy]] of Object.entries(handles))
				group.append(svg("rect", {x: hx - 4, y: hy - 4, width: 8, height: 8, class: "nm-handle " + edge,
					onpointerdown: e => this.startDrag(e, b, edge)}));
		}
		return group;
	}

	// Moves (edge "move") or resizes a box of the open table. Writes the arrays in place, so their comments stay
	startDrag(e, b, edge){
		e.preventDefault();
		e.stopPropagation();
		const box = this.table().noise[b];
		const start = {x: e.clientX, y: e.clientY, d: [...box.danger], w: [...box.wildness]};
		// The chart is redrawn while dragging, so the listeners live on the window
		this.selectedBox = b;

		const move = ev => {
			const dd = (ev.clientX - start.x) / CHART;
			const dw = -(ev.clientY - start.y) / CHART;
			let [d0, d1] = start.d;
			let [w0, w1] = start.w;

			if(edge === "move"){
				const sd = Math.min(Math.max(dd, -d0), 1 - d1);
				const sw = Math.min(Math.max(dw, -w0), 1 - w1);
				d0 += sd; d1 += sd; w0 += sw; w1 += sw;
			}
			else{
				if(edge.includes("w")) d0 = Math.min(d0 + dd, d1);
				if(edge.includes("e")) d1 = Math.max(d1 + dd, d0);
				if(edge.includes("s")) w0 = Math.min(w0 + dw, w1);
				if(edge.includes("n")) w1 = Math.max(w1 + dw, w0);
			}

			box.danger[0] = round2(snap(d0));
			box.danger[1] = round2(snap(d1));
			box.wildness[0] = round2(snap(w0));
			box.wildness[1] = round2(snap(w1));
			this.drawChart();
		};
		const up = () => {
			window.removeEventListener("pointermove", move);
			window.removeEventListener("pointerup", up);
			this.ctx.changed();
			this.drawChart();
			this.drawPreview();
		};
		window.addEventListener("pointermove", move);
		window.addEventListener("pointerup", up);
	}

	drawBoxList(list){
		const open = this.table();
		if(!open){
			const lines = list.map((t, i) => h("div", {class: "nm-boxrow"}, h("span", {class: "swatch", style: `background:${colorOf(i)}`}), t.name,
				h("span", {class: "muted"}, ` · ${(t.noise || []).length} box${(t.noise || []).length === 1 ? "" : "es"}`)));
			this.boxList.replaceChildren(...(lines.length ? lines : [h("p", {class: "muted"}, "No tables of this layer and category: nothing of it spawns there.")]));
			return;
		}

		if(!Array.isArray(open.noise))
			open.noise = [];
		const rows = open.noise.map((box, b) => h("div", {class: "nm-boxrow" + (b === this.selectedBox ? " selected" : "")},
			h("span", {class: "muted"}, `Box ${b}`),
			h("span", {}, `danger [${(box.danger || []).join(", ")}] · wildness [${(box.wildness || []).join(", ")}]`),
			h("label", {}, "priority ", h("input", {type: "number", step: "1", value: String(box.priority ?? 0), oninput: e => {
				box.priority = parseInt(e.target.value, 10) || 0;
				this.ctx.changed();
				this.drawChart();
				this.drawPreview();
			}})),
			h("button", {class: "small danger", title: "Delete this box", onclick: () => {
				arrayRemove(open, "noise", b);
				this.selectedBox = -1;
				this.ctx.changed();
				this.drawChart();
				this.drawPreview();
			}}, "✕")));

		const add = h("button", {class: "small", onclick: () => {
			const box = this.ctx.schema.newObject("SpawnNoiseBox");
			box.danger = [0.4, 0.6];
			box.wildness = [0.4, 0.6];
			box.priority = 0;
			arrayInsert(open, "noise", open.noise.length, box);
			this.selectedBox = open.noise.length - 1;
			this.ctx.changed();
			this.drawChart();
			this.drawPreview();
		}}, "+ Box");

		this.boxList.replaceChildren(...rows, h("div", {class: "add"}, add,
			h("span", {class: "muted"}, "Drag a bold box to move it, its squares to resize it. Hatched areas take the nearest box.")));
	}

	// World preview -------------------------------------------------------------------

	drawPreview(){
		const list = this.candidates();
		const config = this.config();
		const category = this.category();
		const scale = noiseScaleOf(config, category);
		const canvas = h("canvas", {width: PREVIEW, height: PREVIEW, class: "nm-map"});
		const g = canvas.getContext("2d");
		const cell = PREVIEW / view.span;
		const half = Math.floor(view.span / 2);
		const counts = new Map();
		const categoryIndex = CATEGORIES.indexOf(category);
		const grid = [];

		g.fillStyle = "#12141a";
		g.fillRect(0, 0, PREVIEW, PREVIEW);

		if(scale === null || list.length === 0){
			this.previewBox.replaceChildren(canvas, h("p", {class: "muted"}, scale === null
				? `SPAWNING.json has no ${category} category: nothing of it spawns.` : "No tables of this layer and category."));
			this.legend.replaceChildren();
			return;
		}

		// Rows go north (+z) up
		for(let row = 0; row < view.span; row++){
			const rz = view.cz + half - 1 - row;
			for(let col = 0; col < view.span; col++){
				const rx = view.cx - half + col;
				const noise = getNoise(this.seed, categoryIndex, scale, rx, rz);
				const picked = select(list, noise.danger, noise.wildness);
				const index = picked ? list.indexOf(picked.table) : -1;
				grid.push(index);
				counts.set(index, (counts.get(index) || 0) + 1);
				if(index < 0)
					continue;
				const open = !!list[index].$open;
				g.fillStyle = colorOf(index, !this.editable || open ? 0.95 : 0.4);
				g.fillRect(col * cell, row * cell, Math.ceil(cell), Math.ceil(cell));
			}
		}

		// Region lines when they're big enough, and the 0,0 region
		if(cell >= 6){
			g.strokeStyle = "rgba(0, 0, 0, 0.25)";
			g.lineWidth = 1;
			for(let i = 1; i < view.span; i++){
				g.beginPath(); g.moveTo(i * cell + 0.5, 0); g.lineTo(i * cell + 0.5, PREVIEW); g.stroke();
				g.beginPath(); g.moveTo(0, i * cell + 0.5); g.lineTo(PREVIEW, i * cell + 0.5); g.stroke();
			}
		}
		const ox = (-view.cx + half) * cell;
		const oz = (half - 1 + view.cz) * cell;
		g.strokeStyle = "#fff";
		g.lineWidth = 2;
		g.strokeRect(ox + 1, oz + 1, Math.max(2, cell - 2), Math.max(2, cell - 2));

		this.bindPreview(canvas, list, scale, categoryIndex, config);

		const zoom = factor => {view.span = Math.min(512, Math.max(8, Math.round(view.span * factor))); this.drawPreview();};
		this.previewBox.replaceChildren(canvas, h("div", {class: "nm-tools"},
			h("button", {class: "small", onclick: () => zoom(0.5)}, "＋"),
			h("button", {class: "small", onclick: () => zoom(2)}, "－"),
			h("button", {class: "small", onclick: () => {view.cx = 0; view.cz = 0; this.drawPreview();}}, "Centre 0,0"),
			h("span", {class: "muted"}, `${view.span} × ${view.span} regions of ${regionBlocks(config)} blocks · drag to pan, wheel to zoom`)));

		const total = view.span * view.span;
		this.legend.replaceChildren(...[...counts.entries()].sort((a, b) => b[1] - a[1]).map(([index, n]) =>
			h("div", {class: "nm-boxrow"}, h("span", {class: "swatch", style: `background:${index < 0 ? "#12141a" : colorOf(index)}`}),
				index < 0 ? "none" : list[index].name + (list[index].$open ? " (open)" : ""),
				h("span", {class: "muted"}, ` ${(100 * n / total).toFixed(1)}%`))));
	}

	bindPreview(canvas, list, scale, categoryIndex, config){
		const half = Math.floor(view.span / 2);
		const blocks = regionBlocks(config);
		const regionAt = ev => {
			const r = canvas.getBoundingClientRect();
			const cell = r.width / view.span;
			const col = Math.floor((ev.clientX - r.left) / cell);
			const row = Math.floor((ev.clientY - r.top) / cell);
			return [view.cx - half + col, view.cz + half - 1 - row];
		};

		canvas.addEventListener("mousemove", ev => {
			if(this.panning)
				return;
			const [rx, rz] = regionAt(ev);
			const noise = getNoise(this.seed, categoryIndex, scale, rx, rz);
			const picked = select(list, noise.danger, noise.wildness);
			this.tooltip.textContent = `Region (${rx}, ${rz}) · blocks x ${rx * blocks}..${rx * blocks + blocks - 1}, z ${rz * blocks}..${rz * blocks + blocks - 1}` +
				` · danger ${noise.danger.toFixed(4)}, wildness ${noise.wildness.toFixed(4)} · ` +
				(picked ? picked.table.name + (picked.inside ? "" : " (nearest box)") : "no table");
		});
		canvas.addEventListener("wheel", ev => {
			ev.preventDefault();
			view.span = Math.min(512, Math.max(8, Math.round(view.span * (ev.deltaY > 0 ? 2 : 0.5))));
			this.drawPreview();
		}, {passive: false});
		canvas.addEventListener("pointerdown", ev => {
			const start = {x: ev.clientX, y: ev.clientY, cx: view.cx, cz: view.cz};
			const cell = canvas.getBoundingClientRect().width / view.span;
			// The map is redrawn while panning, so the listeners live on the window
			this.panning = true;
			const move = e => {
				const nx = start.cx - Math.round((e.clientX - start.x) / cell);
				const nz = start.cz + Math.round((e.clientY - start.y) / cell);
				if(nx !== view.cx || nz !== view.cz){
					view.cx = nx;
					view.cz = nz;
					this.drawPreview();
				}
			};
			const up = () => {
				this.panning = false;
				window.removeEventListener("pointermove", move);
				window.removeEventListener("pointerup", up);
			};
			window.addEventListener("pointermove", move);
			window.addEventListener("pointerup", up);
		});
	}
}
