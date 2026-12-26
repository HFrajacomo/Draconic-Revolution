"""
AI Editor server: a local web app to view, create and edit the game's entities (monsters, dropped items, players),
spawn tables and spawning settings, and a library of reusable AI presets.

Run:  python DevScripts/AIEditor/ai_editor.py   (or run_ai_editor.bat)   then open http://127.0.0.1:8765
Only the Python standard library is used. The server only listens on this computer.

The forms come from schema/ai_schema.json, which Unity writes (Editor Tools > AI Editor > Export Schema, and automatically
after a compile that changed AI scripts). The server hashes the same scripts as Unity, so it can tell when the schema is older than the code.
See Game Details/AI_Editor.md
"""

import argparse
import hashlib
import json
import os
import re
import shutil
import sys
import threading
import time
import urllib.parse
import webbrowser
from http import HTTPStatus
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import jsonc  # noqa: E402

ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
RESOURCES = os.path.join(ROOT, "Assets", "Resources")
WEB = os.path.join(HERE, "web")
SCHEMA_FILE = os.path.join(HERE, "schema", "ai_schema.json")
PRESETS = os.path.join(HERE, "presets")
LAYOUTS = os.path.join(HERE, "layouts")
BACKUPS = os.path.join(HERE, ".backups")

# Scripts the schema is made from. Must be the same as SOURCE_FOLDERS and SOURCE_FILES of AISchemaExporter.cs
SOURCE_FOLDERS = ["Assets/Scripts/AI", "Assets/Scripts/Combat"]
SOURCE_FILES = ["Assets/Scripts/Loading/Helper/AITypeRegistry.cs", "Assets/Scripts/Loading/Helper/AITypeTable.cs"]

# Used when there is no schema yet, so the files can still be listed
FALLBACK_DOCUMENTS = [
    {"title": "Entities", "class": "EntityDefinition", "path": "Entities/", "listFile": "ENTITY_LIST.txt", "appendOnly": True},
    {"title": "Spawn tables", "class": "SpawnTable", "path": "Spawning/Tables/", "listFile": "SPAWN_TABLE_LIST.txt", "appendOnly": False},
    {"title": "Spawning settings", "class": "SpawningConfig", "path": "Spawning/SPAWNING.json", "listFile": None, "appendOnly": False},
    {"title": "Attacks", "class": "AttackDefinition", "path": "Combat/Attacks/", "listFile": "ATTACK_LIST.txt", "appendOnly": False},
    {"title": "Factions", "class": "FactionConfig", "path": "Combat/FACTIONS.json", "listFile": None, "appendOnly": False},
    {"title": "Combat settings", "class": "CombatConfig", "path": "Combat/COMBAT.json", "listFile": None, "appendOnly": False},
]

NAME_PATTERN = re.compile(r"^[A-Za-z0-9_][A-Za-z0-9_ \-]*$")
MIME = {".html": "text/html", ".js": "text/javascript", ".css": "text/css", ".json": "application/json", ".svg": "image/svg+xml",
        ".png": "image/png", ".ico": "image/x-icon"}
REF_EXTENSIONS = {".fbx", ".obj", ".mat", ".png", ".tga", ".jpg", ".psd", ".exr", ".prefab", ".asset", ".shader", ".shadergraph",
                  ".controller", ".anim"}

lock = threading.Lock()


class ApiError(Exception):
    def __init__(self, status, message):
        super().__init__(message)
        self.status = status
        self.message = message


# Files -----------------------------------------------------------------------

def read_text(path):
    with open(path, encoding="utf-8", newline="") as f:
        return f.read()


def write_text(path, text):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="") as f:
        f.write(text)


def backup(path):
    if not os.path.exists(path):
        return
    rel = os.path.relpath(path, ROOT).replace(os.sep, "/").replace(os.sep, "_").replace("/", "_")
    os.makedirs(BACKUPS, exist_ok=True)
    shutil.copy2(path, os.path.join(BACKUPS, time.strftime("%Y%m%d-%H%M%S-") + rel))


def inside(path, folder):
    path = os.path.normcase(os.path.abspath(path))
    folder = os.path.normcase(os.path.abspath(folder))
    return path == folder or path.startswith(folder + os.sep)


def check_name(name):
    if not isinstance(name, str) or not NAME_PATTERN.match(name) or name.strip() != name:
        raise ApiError(HTTPStatus.BAD_REQUEST, f"\"{name}\" isn't a valid name: use letters, numbers, _, - and spaces")


# List files (ENTITY_LIST.txt, SPAWN_TABLE_LIST.txt...): one name per line, # and space lines are comments
def read_list(path):
    if not os.path.exists(path):
        return []
    names = []
    for line in read_text(path).splitlines():
        if line.strip() and not line.startswith("#") and not line.startswith(" "):
            names.append(line.strip())
    return names


def list_append(path, name):
    text = read_text(path) if os.path.exists(path) else ""
    nl = "\r\n" if "\r\n" in text or not text else "\n"
    if text and not text.endswith("\n"):
        text += nl
    write_text(path, text + name + nl)


def list_rename(path, old, new):
    text = read_text(path)
    nl = "\r\n" if "\r\n" in text else "\n"
    lines = text.split(nl)
    for i, line in enumerate(lines):
        if line.strip() == old and not line.startswith("#"):
            lines[i] = new
            write_text(path, nl.join(lines))
            return
    list_append(path, new)


def list_remove(path, name):
    text = read_text(path)
    nl = "\r\n" if "\r\n" in text else "\n"
    lines = [line for line in text.split(nl) if line.strip() != name or line.startswith("#")]
    write_text(path, nl.join(lines))


# Schema ----------------------------------------------------------------------

def source_hash():
    """SHA-1 of the AI scripts, made exactly like AISchemaExporter.HashSources"""
    sources = []
    for folder in SOURCE_FOLDERS:
        full = os.path.join(ROOT, folder)
        for base, _, files in os.walk(full):
            for name in files:
                if name.endswith(".cs"):
                    sources.append(os.path.relpath(os.path.join(base, name), ROOT).replace(os.sep, "/"))
    for file in SOURCE_FILES:
        if os.path.exists(os.path.join(ROOT, file)):
            sources.append(file)
    sources.sort(key=lambda s: s.encode("utf-16-be"))
    sha = hashlib.sha1()
    for source in sources:
        sha.update(source.encode("utf-8") + b"\n")
        with open(os.path.join(ROOT, source), "rb") as f:
            sha.update(f.read())
        sha.update(b"\n")
    return sha.hexdigest()


def load_schema():
    if not os.path.exists(SCHEMA_FILE):
        return {"missing": True, "stale": True, "documents": FALLBACK_DOCUMENTS, "kinds": [], "classes": {}}
    with open(SCHEMA_FILE, encoding="utf-8") as f:
        schema = json.load(f)
    schema["missing"] = False
    schema["stale"] = schema.get("fingerprint", {}).get("hash") != source_hash()
    return schema


def documents():
    schema = load_schema()
    return schema.get("documents") or FALLBACK_DOCUMENTS


def find_document(cls):
    for doc in documents():
        if doc["class"] == cls:
            return doc
    raise ApiError(HTTPStatus.NOT_FOUND, f"Unknown document type {cls}")


def document_file(doc, name):
    if not doc["path"].endswith("/"):
        return os.path.join(RESOURCES, doc["path"])
    check_name(name)
    folder = os.path.join(RESOURCES, doc["path"])
    path = os.path.join(folder, name + ".json")
    if not inside(path, folder):
        raise ApiError(HTTPStatus.BAD_REQUEST, "Invalid path")
    return path


def list_documents():
    result = []
    for doc in documents():
        entry = dict(doc)
        if doc["path"].endswith("/"):
            folder = os.path.join(RESOURCES, doc["path"])
            listed = read_list(os.path.join(folder, doc["listFile"])) if doc.get("listFile") else []
            files = sorted(f[:-5] for f in os.listdir(folder) if f.endswith(".json")) if os.path.isdir(folder) else []
            items = [{"name": n, "listed": True, "exists": n in files} for n in listed]
            items += [{"name": n, "listed": False, "exists": True} for n in files if n not in listed]
            entry["items"] = items
        else:
            name = os.path.splitext(os.path.basename(doc["path"]))[0]
            entry["items"] = [{"name": name, "listed": True, "exists": os.path.exists(os.path.join(RESOURCES, doc["path"]))}]
        result.append(entry)
    return result


def get_document(cls, name):
    path = document_file(find_document(cls), name)
    if not os.path.exists(path):
        raise ApiError(HTTPStatus.NOT_FOUND, f"{os.path.relpath(path, ROOT).replace(os.sep, "/")} doesn't exist")
    try:
        return jsonc.parse(read_text(path))
    except jsonc.JsoncError as e:
        raise ApiError(HTTPStatus.UNPROCESSABLE_ENTITY, f"{os.path.basename(path)}: {e}")


def put_document(body):
    doc = find_document(body.get("class"))
    name = body.get("name")
    original = body.get("originalName")
    value = body.get("value")
    if not isinstance(value, dict):
        raise ApiError(HTTPStatus.BAD_REQUEST, "The document must be a JSON object")

    path = document_file(doc, name)
    text = jsonc.format(value)
    jsonc.parse(text)  # never writes a file the game couldn't read back
    single = not doc["path"].endswith("/")
    list_path = os.path.join(RESOURCES, doc["path"], doc["listFile"]) if not single and doc.get("listFile") else None
    notes = []

    with lock:
        if single:
            backup(path)
            write_text(path, text)
            return {"saved": os.path.relpath(path, ROOT).replace(os.sep, "/"), "notes": notes}

        if original and original != name:
            old_path = document_file(doc, original)
            if os.path.exists(path):
                raise ApiError(HTTPStatus.CONFLICT, f"{name}.json already exists")
            if os.path.exists(old_path):
                backup(old_path)
                os.replace(old_path, path)
                if os.path.exists(old_path + ".meta"):
                    os.replace(old_path + ".meta", path + ".meta")
            if list_path:
                list_rename(list_path, original, name)
                notes.append(f"Renamed {original} to {name} in {doc['listFile']} (same position)")
            # Editor-only layout (graph positions) follows the document
            old_layout = layout_path(doc["class"], original)
            if os.path.exists(old_layout):
                new_layout = layout_path(doc["class"], name)
                os.makedirs(os.path.dirname(new_layout), exist_ok=True)
                os.replace(old_layout, new_layout)
        elif not original and os.path.exists(path):
            raise ApiError(HTTPStatus.CONFLICT, f"{name}.json already exists: open it instead")

        backup(path)
        write_text(path, text)

        if list_path and name not in read_list(list_path):
            list_append(list_path, name)
            notes.append(f"Added {name} to the end of {doc['listFile']}")

    return {"saved": os.path.relpath(path, ROOT).replace(os.sep, "/"), "notes": notes}


def delete_document(cls, name):
    doc = find_document(cls)
    if not doc["path"].endswith("/"):
        raise ApiError(HTTPStatus.BAD_REQUEST, "This document can't be deleted")
    if doc.get("appendOnly"):
        raise ApiError(HTTPStatus.CONFLICT, f"{doc['listFile']} is append only: an entry's position is its ID (saved in worlds), "
                                            f"so {name} can't be removed. Rename and reuse it instead")
    path = document_file(doc, name)
    with lock:
        if os.path.exists(path):
            backup(path)
            os.remove(path)
        if os.path.exists(path + ".meta"):
            os.remove(path + ".meta")
        if doc.get("listFile"):
            list_remove(os.path.join(RESOURCES, doc["path"], doc["listFile"]), name)
    return {"deleted": name}


# References ------------------------------------------------------------------

def references():
    refs = {}
    refs["VOXEL"] = read_list(os.path.join(RESOURCES, "Voxels", "Blocks", "BLOCK_LIST.txt")) + \
        read_list(os.path.join(RESOURCES, "Voxels", "Objects", "OBJECT_LIST.txt"))
    refs["BIOME"] = read_list(os.path.join(RESOURCES, "World Generation", "Biomes", "BIOME_LIST.txt"))
    refs["ATTACK"] = read_list(os.path.join(RESOURCES, "Combat", "Attacks", "ATTACK_LIST.txt"))
    refs["ITEM"] = read_list(os.path.join(RESOURCES, "Items", "ITEM_LIST.txt"))
    refs["TRAIL"] = [name for name in read_list(os.path.join(RESOURCES, "VFX", "Trails", "TRAIL_LIST.txt")) if not name.startswith("#")]
    refs["SOUND"] = []
    try:
        sounds = jsonc.strip(jsonc.parse(read_text(os.path.join(RESOURCES, "Audio", "SOUNDS_LIST.json")))).get("data", [])
        refs["SOUND"] = sorted(s["name"] for s in sounds if s.get("serializedType") == "SFX_3D")
    except (OSError, KeyError, jsonc.JsoncError):
        pass
    refs["FACTION"] = []
    try:
        factions = jsonc.strip(jsonc.parse(read_text(os.path.join(RESOURCES, "Combat", "FACTIONS.json")))).get("factions", [])
        refs["FACTION"] = [f for f in factions if isinstance(f, str)]
    except (OSError, jsonc.JsoncError):
        pass

    entities = read_list(os.path.join(RESOURCES, "Entities", "ENTITY_LIST.txt"))
    refs["ENTITY"] = entities
    mobs = []
    categories = {}
    for name in entities:
        path = os.path.join(RESOURCES, "Entities", name + ".json")
        try:
            data = jsonc.strip(jsonc.parse(read_text(path)))
        except (OSError, jsonc.JsoncError):
            continue
        if data.get("entityType") == "MOB":
            mobs.append(name)
            categories[name] = data.get("spawnCategory", "")
    refs["MOB"] = mobs
    refs["MOB_CATEGORY"] = categories

    resources = []
    for base, _, files in os.walk(RESOURCES):
        for file in files:
            stem, ext = os.path.splitext(file)
            if ext.lower() in REF_EXTENSIONS:
                resources.append(os.path.relpath(os.path.join(base, stem), RESOURCES).replace(os.sep, "/"))
    refs["RESOURCE"] = sorted(resources)

    sets = {}
    controllers = os.path.join(RESOURCES, "SerializedData", "AnimatorControllers.json")
    names = []
    if os.path.exists(controllers):
        try:
            names = [entry["key"] for entry in json.loads(read_text(controllers)).get("data", [])]
        except (ValueError, KeyError):
            names = []
    animations = os.path.join(RESOURCES, "Animations")
    if os.path.isdir(animations):
        names += [n for n in os.listdir(animations) if os.path.isdir(os.path.join(animations, n)) and n not in names]
    for name in names:
        states_file = os.path.join(animations, name, "states.json")
        states = []
        if os.path.exists(states_file):
            try:
                states = [s.get("name") for s in jsonc.strip(jsonc.parse(read_text(states_file))).get("data", []) if s.get("name")]
            except jsonc.JsoncError:
                states = []
        sets[name] = list(dict.fromkeys(states))
    refs["ANIMATION_SET"] = sorted(sets)
    refs["ANIMATOR_STATES"] = sets
    return refs


def spawn_tables():
    """Every spawn table without comments, for the noise map and the validation of categories"""
    doc = find_document("SpawnTable")
    folder = os.path.join(RESOURCES, doc["path"])
    tables = []
    for name in read_list(os.path.join(folder, doc["listFile"])):
        try:
            tables.append(jsonc.strip(jsonc.parse(read_text(os.path.join(folder, name + ".json")))))
        except (OSError, jsonc.JsoncError):
            pass
    return tables


# Presets and layouts -----------------------------------------------------------

def preset_path(slot, name):
    check_name(name)
    if not re.match(r"^[A-Za-z0-9_:.]+$", slot or ""):
        raise ApiError(HTTPStatus.BAD_REQUEST, "Invalid preset slot")
    path = os.path.join(PRESETS, slot.replace(":", "_"), name + ".json")
    if not inside(path, PRESETS):
        raise ApiError(HTTPStatus.BAD_REQUEST, "Invalid path")
    return path


def list_presets():
    result = []
    if not os.path.isdir(PRESETS):
        return result
    for folder in sorted(os.listdir(PRESETS)):
        full = os.path.join(PRESETS, folder)
        if not os.path.isdir(full):
            continue
        for file in sorted(os.listdir(full)):
            if not file.endswith(".json"):
                continue
            try:
                data = jsonc.parse(read_text(os.path.join(full, file)))
            except jsonc.JsoncError:
                continue
            result.append({"slot": data.get("slot", folder), "name": file[:-5], "value": data.get("value"),
                           "description": data.get("description", "")})
    return result


def put_preset(body):
    slot, name, value = body.get("slot"), body.get("name"), body.get("value")
    path = preset_path(slot, name)
    root = {"slot": slot, "description": body.get("description", ""), "value": value,
            "$": {"header": "/*\nAI Editor preset: " + name + " (" + slot + "). Inserted as a copy into entities and spawn tables\n*/",
                  "c": {"slot": "What it can be inserted as (a kind of the AITypeRegistry, or a class)",
                        "description": "Shown in the preset library"}, "nl": "\n", "eof": True}}
    with lock:
        backup(path)
        write_text(path, jsonc.format(root))
    return {"saved": os.path.relpath(path, ROOT).replace(os.sep, "/")}


def delete_preset(slot, name):
    path = preset_path(slot, name)
    with lock:
        if os.path.exists(path):
            backup(path)
            os.remove(path)
    return {"deleted": name}


def layout_path(cls, name):
    check_name(name)
    check_name(cls)
    return os.path.join(LAYOUTS, cls, name + ".json")


def get_layout(cls, name):
    path = layout_path(cls, name)
    if not os.path.exists(path):
        return {}
    with open(path, encoding="utf-8") as f:
        return json.load(f)


def put_layout(body):
    path = layout_path(body.get("class"), body.get("name"))
    with lock:
        write_text(path, json.dumps(body.get("layout", {}), indent=1, sort_keys=True) + "\n")
    return {"saved": True}


# HTTP ------------------------------------------------------------------------

class Handler(BaseHTTPRequestHandler):
    server_version = "AIEditor/1"

    def log_message(self, fmt, *args):
        if "/api/" in (args[0] if args else ""):
            sys.stderr.write("  " + (fmt % args) + "\n")

    def send_json(self, data, status=HTTPStatus.OK):
        body = json.dumps(data, ensure_ascii=False).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.wfile.write(body)

    def body(self):
        length = int(self.headers.get("Content-Length") or 0)
        if length <= 0:
            return {}
        return json.loads(self.rfile.read(length).decode("utf-8"))

    def route(self, method):
        url = urllib.parse.urlparse(self.path)
        query = {k: v[0] for k, v in urllib.parse.parse_qs(url.query).items()}
        path = url.path

        if not path.startswith("/api/"):
            if method != "GET":
                raise ApiError(HTTPStatus.METHOD_NOT_ALLOWED, "Not allowed")
            return self.static(path)

        # Changes need this header: browsers can't send it from other sites without a CORS preflight, which is never answered
        if method != "GET" and self.headers.get("X-AI-Editor") != "1":
            raise ApiError(HTTPStatus.FORBIDDEN, "Missing X-AI-Editor header")

        if path == "/api/schema" and method == "GET":
            return self.send_json(load_schema())
        if path == "/api/documents" and method == "GET":
            return self.send_json(list_documents())
        if path == "/api/doc":
            if method == "GET":
                return self.send_json(get_document(query.get("class"), query.get("name")))
            if method == "PUT":
                return self.send_json(put_document(self.body()))
            if method == "DELETE":
                return self.send_json(delete_document(query.get("class"), query.get("name")))
        if path == "/api/refs" and method == "GET":
            return self.send_json(references())
        if path == "/api/spawntables" and method == "GET":
            return self.send_json(spawn_tables())
        if path == "/api/presets":
            if method == "GET":
                return self.send_json(list_presets())
            if method == "PUT":
                return self.send_json(put_preset(self.body()))
            if method == "DELETE":
                return self.send_json(delete_preset(query.get("slot"), query.get("name")))
        if path == "/api/layout":
            if method == "GET":
                return self.send_json(get_layout(query.get("class"), query.get("name")))
            if method == "PUT":
                return self.send_json(put_layout(self.body()))
        if path == "/api/parse" and method == "POST":
            try:
                return self.send_json(jsonc.parse(self.body().get("text", "")))
            except jsonc.JsoncError as e:
                raise ApiError(HTTPStatus.UNPROCESSABLE_ENTITY, str(e))
        if path == "/api/format" and method == "POST":
            return self.send_json({"text": jsonc.format(self.body().get("value", {}))})

        raise ApiError(HTTPStatus.NOT_FOUND, "Unknown API call")

    def static(self, path):
        if path == "/":
            path = "/index.html"
        file = os.path.join(WEB, *[p for p in path.split("/") if p])
        if not inside(file, WEB) or not os.path.isfile(file):
            raise ApiError(HTTPStatus.NOT_FOUND, "Not found")
        with open(file, "rb") as f:
            data = f.read()
        self.send_response(HTTPStatus.OK)
        self.send_header("Content-Type", MIME.get(os.path.splitext(file)[1], "application/octet-stream"))
        self.send_header("Content-Length", str(len(data)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.wfile.write(data)

    def handle_method(self, method):
        try:
            self.route(method)
        except ApiError as e:
            self.send_json({"error": e.message}, e.status)
        except (ValueError, KeyError, TypeError) as e:
            self.send_json({"error": f"Bad request: {e}"}, HTTPStatus.BAD_REQUEST)
        except Exception as e:  # noqa: BLE001  shown in the editor instead of dropping the connection
            self.send_json({"error": f"{type(e).__name__}: {e}"}, HTTPStatus.INTERNAL_SERVER_ERROR)

    def do_GET(self):
        self.handle_method("GET")

    def do_PUT(self):
        self.handle_method("PUT")

    def do_POST(self):
        self.handle_method("POST")

    def do_DELETE(self):
        self.handle_method("DELETE")


def main():
    parser = argparse.ArgumentParser(description="Draconic Revolution AI Editor")
    parser.add_argument("--port", type=int, default=8765)
    parser.add_argument("--no-browser", action="store_true", help="Don't open the browser")
    args = parser.parse_args()

    server = ThreadingHTTPServer(("127.0.0.1", args.port), Handler)
    url = f"http://127.0.0.1:{args.port}/"
    schema = load_schema()
    print("Draconic Revolution AI Editor:", url)
    if schema["missing"]:
        print("  No schema yet: open the project in Unity (Editor Tools > AI Editor > Export Schema)")
    elif schema["stale"]:
        print("  The schema is older than the AI scripts: let Unity compile, or use Editor Tools > AI Editor > Export Schema")
    print("  Ctrl+C stops it")
    if not args.no_browser:
        threading.Timer(0.5, lambda: webbrowser.open(url)).start()
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    server.server_close()


if __name__ == "__main__":
    main()
