'''
Writes a page for proofreading the translations: DevScripts/Localization/LocalizationReview.html (git-ignored). Changes nothing else.
	python DevScripts/Localization/localization_review.py
Then open DevScripts/Localization/LocalizationReview.html in a browser.

One table per screen (the "// section" comments of the English tables), with a column per language: Key | English | Português | Español
	red      the text is missing: the game shows the English one
	orange   its {0} {1}... differ from English's: the game would show a wrong value
	yellow   it is over 130% of the English length: check in game that it fits its button or label
Line breaks are shown as line breaks, and <b> <i> <color> as bold, italic and colour, the way the game shows them.
The search box filters by key or text, and "Only problems" hides the rows without a colour.
To change a text, edit Assets/Resources/Localization/<code>/<table>.json (the key and line are shown when hovering a cell).
'''

import html
import os
import re
import sys
from localization_tables import load_languages, placeholders, ENGLISH, ROOT

OUTPUT = os.path.join(ROOT, "DevScripts", "Localization", "LocalizationReview.html")
LONG_RATIO = 1.3
# Short texts get some room before they count as long: "Sim" vs "Yes" is no problem
LONG_MIN_EXTRA = 4
RICH_TAG = re.compile(r"<(/?)(b|i|color)(=[^>]*)?>")
# Tables shown first, in the order a player meets them. Other tables follow alphabetically
TABLE_ORDER = ["ui", "character", "models", "items", "biomes", "recipes"]


def rich(text):
	'''The game's rich text as HTML: escaped, with \\n, <b>, <i> and <color=...> kept'''
	out, pos = [], 0
	for m in RICH_TAG.finditer(text):
		out.append(html.escape(text[pos:m.start()]))
		closing, tag, value = m.group(1), m.group(2), m.group(3)
		if tag == "color":
			out.append("</span>" if closing else '<span style="color:%s">' % html.escape(value[1:] if value else "inherit", quote=True))
		else:
			out.append("<%s%s>" % (closing, tag))
		pos = m.end()
	out.append(html.escape(text[pos:]))
	return "".join(out).replace("\n", "<br>")


def visible_length(text):
	return len(RICH_TAG.sub("", text))


def main():
	languages = load_languages()
	english = next((l for l in languages if l.code == ENGLISH), None)
	if english is None:
		print('LANGUAGE_LIST.txt has no "%s"' % ENGLISH)
		return 1

	others = [l for l in languages if l is not english]
	others_texts = [l.texts() for l in others]
	counts = {"missing": 0, "placeholder": 0, "long": 0}
	sections = []   # (table, section, [rows html])

	tables = sorted(english.tables, key=lambda t: (TABLE_ORDER.index(t) if t in TABLE_ORDER else len(TABLE_ORDER), t))

	for table in tables:
		for entry in english.tables[table]:
			if not sections or sections[-1][0] != table or sections[-1][1] != entry.section:
				sections.append((table, entry.section, []))

			cells = []
			row_problems = set()
			hint = ("Resources/%s line %d" % (entry.source, entry.line)) if entry.source else ("%s/%s.json line %d" % (english.code, table, entry.line))
			note = '<div class="note">%s</div>' % html.escape(entry.note) if entry.note else ""
			cells.append('<td class="key">%s%s</td>' % (html.escape(entry.key), note))
			cells.append('<td title="%s">%s</td>' % (html.escape(hint, quote=True), rich(entry.text)))

			for language, texts in zip(others, others_texts):
				translated = texts.get(entry.key)
				if translated is None:
					cells.append('<td class="missing" title="Missing: the game shows the English text">missing</td>')
					row_problems.add("missing")
					counts["missing"] += 1
					continue

				classes, notes = [], []
				if placeholders(translated.text) != placeholders(entry.text):
					classes.append("placeholder")
					notes.append("has %s, English has %s" % (placeholders(translated.text), placeholders(entry.text)))
					row_problems.add("placeholder")
					counts["placeholder"] += 1
				elif visible_length(translated.text) > max(visible_length(entry.text) * LONG_RATIO, visible_length(entry.text) + LONG_MIN_EXTRA):
					classes.append("long")
					notes.append("%d%% of the English length" % round(100 * visible_length(translated.text) / max(1, visible_length(entry.text))))
					row_problems.add("long")
					counts["long"] += 1

				title = "%s/%s line %d" % (language.code, table, translated.line)
				if notes:
					title += ": " + "; ".join(notes)
				cells.append('<td class="%s" title="%s">%s</td>' % (" ".join(classes), html.escape(title, quote=True), rich(translated.text)))

			row_class = "problem" if row_problems else ""
			sections[-1][2].append('<tr class="%s">%s</tr>' % (row_class, "".join(cells)))

	# Keys a translation has that English doesn't: shown at the end, since they have no English row
	extras = []
	english_texts = english.texts()
	for language, texts in zip(others, others_texts):
		for key, entry in texts.items():
			if key not in english_texts:
				extras.append("<li><b>%s</b> %s (%s line %d)</li>" % (html.escape(language.code), html.escape(key), html.escape(language.code), entry.line))

	errors = [e for l in languages for e in l.errors]

	head = "".join("<th>%s<br><small>%s</small></th>" % (html.escape(l.name), html.escape(l.code)) for l in [english] + others)
	body = []
	for table, section, rows in sections:
		body.append('<section><h2>%s <small>%s.json</small></h2><table><tr><th>Key</th>%s</tr>%s</table></section>' % (
			html.escape(section or table), html.escape(table), head, "".join(rows)))

	summary = "%d missing, %d placeholder problems, %d long texts" % (counts["missing"], counts["placeholder"], counts["long"])
	page = TEMPLATE.replace("{SUMMARY}", html.escape(summary))
	page = page.replace("{ERRORS}", "".join("<li>%s</li>" % html.escape(e) for e in errors) or "<li>none</li>")
	page = page.replace("{EXTRAS}", "".join(extras) or "<li>none</li>")
	page = page.replace("{BODY}", "".join(body))

	os.makedirs(os.path.dirname(OUTPUT), exist_ok=True)
	with open(OUTPUT, "w", encoding="utf-8") as f:
		f.write(page)

	print("Wrote " + OUTPUT)
	print(summary)
	return 0


TEMPLATE = """<!DOCTYPE html>
<html lang="en"><head><meta charset="utf-8"><title>Draconic Revolution: translation review</title>
<style>
	body{font-family:Segoe UI,Arial,sans-serif;margin:0 24px 48px;background:#1d2026;color:#e6e6e6}
	header{position:sticky;top:0;background:#1d2026;padding:12px 0;border-bottom:1px solid #3a3f48;z-index:1}
	h1{font-size:20px;margin:0 0 8px}
	h2{font-size:16px;margin:28px 0 8px}
	h2 small,th small{color:#8a93a3;font-weight:normal}
	input[type=search]{width:320px;padding:6px;background:#2a2e36;color:#e6e6e6;border:1px solid #4a505b}
	label{margin-left:16px}
	.legend span{display:inline-block;padding:2px 8px;margin-right:6px;border-radius:3px;color:#111}
	table{border-collapse:collapse;width:100%;table-layout:fixed}
	th,td{border:1px solid #3a3f48;padding:6px 8px;vertical-align:top;text-align:left;word-wrap:break-word}
	th{background:#2a2e36}
	th:first-child,td.key{width:220px}
	td.key{font-family:Consolas,monospace;font-size:12px;color:#9fb4d6}
	.note{font-family:Segoe UI,Arial,sans-serif;color:#8a93a3;font-size:11px;margin-top:4px}
	td.missing,.legend .missing{background:#e57373;color:#111}
	td.placeholder,.legend .placeholder{background:#ffb74d;color:#111}
	td.long,.legend .long{background:#fff176;color:#111}
	body.only-problems tr:not(.problem):not(:first-child){display:none}
	details{margin:8px 0}
</style></head>
<body>
<header>
	<h1>Translation review <small>({SUMMARY})</small></h1>
	<input type="search" id="search" placeholder="Search a key or a text...">
	<label><input type="checkbox" id="problems"> Only problems</label>
	<span class="legend" style="margin-left:16px"><span class="missing">missing</span><span class="placeholder">{0} differs</span><span class="long">over 130% long</span></span>
</header>
<details><summary>Errors while reading the files</summary><ul>{ERRORS}</ul></details>
<details><summary>Keys that only a translation has</summary><ul>{EXTRAS}</ul></details>
{BODY}
<script>
	const search = document.getElementById("search");
	const problems = document.getElementById("problems");
	function filter(){
		const query = search.value.toLowerCase();
		document.querySelectorAll("section").forEach(section => {
			let shown = 0;
			section.querySelectorAll("tr").forEach((row, i) => {
				if(i === 0) return;
				const match = !query || row.textContent.toLowerCase().includes(query);
				row.style.display = match ? "" : "none";
				if(match && (!problems.checked || row.classList.contains("problem"))) shown++;
			});
			section.style.display = shown ? "" : "none";
		});
	}
	search.addEventListener("input", filter);
	problems.addEventListener("change", () => {document.body.classList.toggle("only-problems", problems.checked); filter();});
</script>
</body></html>
"""

if __name__ == "__main__":
	sys.exit(main())
