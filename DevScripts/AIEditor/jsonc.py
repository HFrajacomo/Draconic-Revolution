"""
Commented JSON (JSONC) of the game, read and written without losing its comments or its layout.

parse(text) gives plain JSON values (dict, list, str, int, float, bool, None). Every object may carry a "$" key with how it was written:
    header   (root only) the text before the first "{" (the file's /* */ comment)
    nl, eof  (root only) the line ending, and whether the file ends with one
    c        {key: comment}   the // comment of a member (after its value, or after the "{" / "[" of a multi-line value)
    col      {key: column}    the column that comment started at, so aligned comments stay aligned
    lead     {key: [lines]}   comment lines written on their own lines before the member
    blank    [keys]           members with an empty line before them
    raw      {key: text}      numbers written differently than Python would write them (1.0, 0.00)
    inline   true             the object was written on one line
    ainline  {key: bool}      whether an array member was written on one line
    el       {key: [meta]}    the comment, column, leading lines, blank line and raw number of each primitive element of an array member
    self     {c, col, lead, blank}   the same for this object when it's an element of an array
    tail     [lines]          comment lines before the closing "}"
format(value) writes it back in the project's layout: 4 spaces, comments aligned to their column (52 for new ones when they fit),
short objects and arrays on one line. A file that was only parsed is written back identically.
The "$" key never appears in game data, so it's safe to use for this.
"""

import json
import re

INDENT = "    "
DEFAULT_COLUMN = 52
INLINE_MAX = 60

_NUMBER = re.compile(r"-?(?:0|[1-9]\d*)(?:\.\d+)?(?:[eE][+-]?\d+)?")


class JsoncError(Exception):
    pass


# Tokens ----------------------------------------------------------------------

class _Token:
    __slots__ = ("kind", "text", "line", "col", "end_line")

    def __init__(self, kind, text, line, col, end_line):
        self.kind = kind          # punct, string, number, literal, comment, block
        self.text = text
        self.line = line
        self.col = col
        self.end_line = end_line


def _tokenize(text):
    tokens = []
    i = 0
    line = 0
    line_start = 0
    n = len(text)

    while i < n:
        ch = text[i]

        if ch == "\n":
            line += 1
            i += 1
            line_start = i
        elif ch in " \t\r\ufeff":
            i += 1
        elif ch in "{}[]:,":
            tokens.append(_Token("punct", ch, line, i - line_start, line))
            i += 1
        elif ch == '"':
            j = i + 1
            while j < n and text[j] != '"':
                j += 2 if text[j] == "\\" else 1
            if j >= n:
                raise JsoncError(f"Unterminated string at line {line + 1}")
            tokens.append(_Token("string", text[i:j + 1], line, i - line_start, line))
            i = j + 1
        elif text.startswith("//", i):
            j = text.find("\n", i)
            j = n if j < 0 else j
            tokens.append(_Token("comment", text[i:j].rstrip("\r"), line, i - line_start, line))
            i = j
        elif text.startswith("/*", i):
            j = text.find("*/", i + 2)
            if j < 0:
                raise JsoncError(f"Unterminated comment at line {line + 1}")
            body = text[i:j + 2]
            start_line, col = line, i - line_start
            line += body.count("\n")
            if "\n" in body:
                line_start = i + body.rfind("\n") + 1
            tokens.append(_Token("block", body, start_line, col, line))
            i = j + 2
        else:
            m = _NUMBER.match(text, i)
            if m:
                tokens.append(_Token("number", m.group(0), line, i - line_start, line))
                i = m.end()
                continue
            for word in ("true", "false", "null"):
                if text.startswith(word, i):
                    tokens.append(_Token("literal", word, line, i - line_start, line))
                    i += len(word)
                    break
            else:
                raise JsoncError(f"Unexpected character {ch!r} at line {line + 1}")

    return tokens


# Parsing ---------------------------------------------------------------------

class _Parser:
    def __init__(self, text):
        self.tokens = _tokenize(text)
        self.i = 0
        self.last_line = -1

    def peek(self):
        return self.tokens[self.i] if self.i < len(self.tokens) else None

    def take(self):
        token = self.tokens[self.i]
        self.i += 1
        self.last_line = token.end_line
        return token

    def expect(self, text):
        token = self.peek()
        if token is None or token.kind != "punct" or token.text != text:
            where = f"line {token.line + 1}" if token else "the end"
            raise JsoncError(f"Expected {text!r} at {where}")
        return self.take()

    def same_line_comment(self):
        token = self.peek()
        if token is not None and token.kind == "comment" and token.line == self.last_line:
            self.take()
            return token
        return None

    # Comment lines (and whether an empty line came first) before the next real token
    def leading(self):
        lines = []
        blank = False
        prev = self.last_line

        while True:
            token = self.peek()
            if token is None or token.kind not in ("comment", "block"):
                break
            if token.line > prev + 1 and not lines:
                blank = True
            lines.append(token.text)
            prev = token.end_line
            self.take()

        token = self.peek()
        if token is not None and not lines and token.line > self.last_line + 1:
            blank = True

        return lines, blank

    def value(self):
        token = self.peek()
        if token is None:
            raise JsoncError("Unexpected end of file")
        if token.kind == "punct" and token.text == "{":
            return self.obj()
        if token.kind == "punct" and token.text == "[":
            return self.arr()
        self.take()
        if token.kind == "string":
            return json.loads(token.text), None
        if token.kind == "number":
            value = json.loads(token.text)
            return value, (token.text if _scalar(value) != token.text else None)
        if token.kind == "literal":
            return {"true": True, "false": False, "null": None}[token.text], None
        raise JsoncError(f"Unexpected {token.text!r} at line {token.line + 1}")

    # Returns (value, raw number text or None). Containers also return the comment on their opening line through self.opening
    def obj(self):
        open_token = self.expect("{")
        self.opening = self.same_line_comment()
        opening = self.opening
        result = {}
        meta = {}

        while True:
            lead, blank = self.leading()
            token = self.peek()
            if token is None:
                raise JsoncError("Unterminated object")
            if token.kind == "punct" and token.text == "}":
                if lead:
                    meta["tail"] = lead
                close = self.take()
                break

            key_token = self.take()
            if key_token.kind != "string":
                raise JsoncError(f"Expected a key at line {key_token.line + 1}")
            key = json.loads(key_token.text)
            self.expect(":")
            start_line = self.peek().line
            value, raw = self.value()
            opening_comment = self.opening if isinstance(value, (dict, list)) else None
            self.opening = None
            ended_line = self.last_line
            if self.peek() is not None and self.peek().kind == "punct" and self.peek().text == ",":
                self.take()
            comment = self.same_line_comment()

            # A multi-line container's comment is the one after its opening bracket
            if opening_comment is not None:
                comment = opening_comment if comment is None else comment

            result[key] = value
            if lead:
                meta.setdefault("lead", {})[key] = lead
            if blank:
                meta.setdefault("blank", []).append(key)
            if comment is not None:
                meta.setdefault("c", {})[key] = _comment_text(comment.text)
                meta.setdefault("col", {})[key] = comment.col
            if raw is not None:
                meta.setdefault("raw", {})[key] = raw
            if isinstance(value, list):
                meta.setdefault("ainline", {})[key] = (start_line == ended_line)
                el = getattr(self, "elements", None)
                if el is not None and any(el):
                    meta.setdefault("el", {})[key] = el
                self.elements = None

        if open_token.line == close.line:
            meta["inline"] = True
        if meta:
            result["$"] = meta
        self.opening = opening
        return result, None

    def arr(self):
        open_token = self.expect("[")
        self.opening = self.same_line_comment()
        opening = self.opening
        items = []
        elements = []

        while True:
            lead, blank = self.leading()
            token = self.peek()
            if token is None:
                raise JsoncError("Unterminated array")
            if token.kind == "punct" and token.text == "]":
                self.take()
                break

            value, raw = self.value()
            opening_comment = self.opening if isinstance(value, (dict, list)) else None
            self.opening = None
            self.elements = None
            if self.peek() is not None and self.peek().kind == "punct" and self.peek().text == ",":
                self.take()
            comment = self.same_line_comment()
            if comment is None:
                comment = opening_comment

            element = {}
            if comment is not None:
                element["c"] = _comment_text(comment.text)
                element["col"] = comment.col
            if lead:
                element["lead"] = lead
            if blank:
                element["blank"] = True

            if isinstance(value, dict):
                if element:
                    value.setdefault("$", {})["self"] = element
                elements.append(None)
            else:
                if raw is not None:
                    element["raw"] = raw
                elements.append(element or None)
            items.append(value)

        self.opening = opening
        self.elements = elements
        return items, None


def _comment_text(text):
    text = text[2:]
    return text[1:] if text.startswith(" ") else text


def _number_text(value):
    if isinstance(value, bool):
        return "true" if value else "false"
    if isinstance(value, int):
        return str(value)
    text = repr(value)
    return text


def parse(text):
    nl = "\r\n" if "\r\n" in text else "\n"
    eof = text.endswith("\n")
    brace = _find_root(text)
    header = text[:brace].rstrip()
    parser = _Parser(text[brace:])
    parser.opening = None
    parser.elements = None
    value, _ = parser.obj()
    if parser.peek() is not None:
        raise JsoncError(f"Unexpected text after the root object at line {parser.peek().line + 1}")
    meta = value.setdefault("$", {})
    if header:
        meta["header"] = header.replace("\r\n", "\n")
    meta["nl"] = nl
    meta["eof"] = eof
    return value


def _find_root(text):
    i = 0
    n = len(text)
    while i < n:
        if text.startswith("/*", i):
            j = text.find("*/", i + 2)
            if j < 0:
                raise JsoncError("Unterminated header comment")
            i = j + 2
        elif text.startswith("//", i):
            j = text.find("\n", i)
            i = n if j < 0 else j
        elif text[i] == "{":
            return i
        elif text[i] in " \t\r\n\ufeff":
            i += 1
        else:
            raise JsoncError("The file must be one JSON object")
    raise JsoncError("No JSON object found")


# Writing ---------------------------------------------------------------------

def meta_of(obj):
    return obj.get("$", {}) if isinstance(obj, dict) else {}


def _keys(obj):
    return [k for k in obj.keys() if k != "$"]


def _scalar(value, raw=None):
    if raw is not None and not isinstance(value, bool) and isinstance(value, (int, float)):
        try:
            if json.loads(raw) == value:
                return raw
        except ValueError:
            pass
    if isinstance(value, bool):
        return "true" if value else "false"
    if value is None:
        return "null"
    if isinstance(value, (int, float)):
        if isinstance(value, float) and value.is_integer() and abs(value) < 1e15:
            return str(int(value))
        return _number_text(value)
    return json.dumps(value, ensure_ascii=False)


def _has_comments(value):
    """Whether writing the value on one line would lose comments"""
    if isinstance(value, dict):
        meta = meta_of(value)
        if meta.get("c") or meta.get("lead") or meta.get("tail") or meta.get("el"):
            return True
        return any(_has_comments(value[k]) for k in _keys(value))
    if isinstance(value, list):
        return any(_has_comments(v) or (isinstance(v, dict) and meta_of(v).get("self")) for v in value)
    return False


def _inline(value, raw=None):
    if isinstance(value, dict):
        meta = meta_of(value)
        parts = []
        for k in _keys(value):
            parts.append(json.dumps(k, ensure_ascii=False) + ": " + _inline(value[k], meta.get("raw", {}).get(k)))
        return "{" + ", ".join(parts) + "}"
    if isinstance(value, list):
        return "[" + ", ".join(_inline(v) for v in value) + "]"
    return _scalar(value, raw)


def _object_inline(obj):
    meta = meta_of(obj)
    if _has_comments(obj):
        return False
    if "inline" in meta:
        return bool(meta["inline"])
    if any(isinstance(obj[k], dict) and not _object_inline(obj[k]) for k in _keys(obj)):
        return False
    return len(_inline(obj)) <= INLINE_MAX


def _array_inline(array, flag, elements=None):
    if any(e and (e.get("c") or e.get("lead")) for e in (elements or [])):
        return False
    if any(isinstance(v, dict) and (meta_of(v).get("self") or not _object_inline(v)) for v in array):
        return False
    if any(isinstance(v, list) and not _array_inline(v, None) for v in array):
        return False
    if flag is not None:
        return bool(flag)
    return all(not isinstance(v, dict) for v in array)


class _Line:
    __slots__ = ("code", "comment", "col")

    def __init__(self, code, comment=None, col=None):
        self.code = code
        self.comment = comment
        self.col = col


def _render(lines, nl):
    out = []
    for line in lines:
        if line.comment is None:
            out.append(line.code)
            continue
        col = line.col if line.col is not None else DEFAULT_COLUMN
        if len(line.code) < col:
            out.append(line.code + " " * (col - len(line.code)) + "// " + line.comment)
        else:
            out.append(line.code + "  // " + line.comment)
    return nl.join(out)


def _sibling_column(meta):
    cols = list((meta.get("col") or {}).values())
    if not cols:
        return None
    return max(set(cols), key=cols.count)


def _emit_member_lines(lines, indent, prefix, value, raw, comment, col, last, array_flag=None, elements=None, inherit=None):
    """Writes one member or element: prefix is '"key": ' or '' for elements"""
    comma = "" if last else ","

    if isinstance(value, dict) and not _object_inline(value):
        lines.append(_Line(indent + prefix + "{", comment, col))
        _emit_object_body(lines, value, indent + INDENT, inherit)
        lines.append(_Line(indent + "}" + comma))
    elif isinstance(value, list) and not _array_inline(value, array_flag, elements):
        lines.append(_Line(indent + prefix + "[", comment, col))
        _emit_array_body(lines, value, indent + INDENT, elements or [])
        lines.append(_Line(indent + "]" + comma))
    else:
        text = _inline(value, raw) if not isinstance(value, list) else "[" + ", ".join(
            _inline(v, (elements[i] or {}).get("raw") if elements and i < len(elements) else None) for i, v in enumerate(value)) + "]"
        lines.append(_Line(indent + prefix + text + comma, comment, col))


def _emit_lead(lines, indent, lead, blank):
    if blank:
        lines.append(_Line(""))
    for text in lead or []:
        for part in text.replace("\r\n", "\n").split("\n"):
            lines.append(_Line(indent + part.strip() if part.strip().startswith(("//", "/*")) else indent + part.rstrip()))


def _emit_object_body(lines, obj, indent, inherit=None):
    meta = meta_of(obj)
    keys = _keys(obj)
    # New members align with their siblings, or with the members of the objects next to theirs in the same array
    fallback = _sibling_column(meta) or inherit

    for n, key in enumerate(keys):
        value = obj[key]
        _emit_lead(lines, indent, (meta.get("lead") or {}).get(key), key in (meta.get("blank") or []))
        comment = (meta.get("c") or {}).get(key)
        col = (meta.get("col") or {}).get(key, fallback)
        raw = (meta.get("raw") or {}).get(key)
        _emit_member_lines(lines, indent, json.dumps(key, ensure_ascii=False) + ": ", value, raw, comment, col, n == len(keys) - 1,
                           (meta.get("ainline") or {}).get(key), (meta.get("el") or {}).get(key))

    for text in meta.get("tail") or []:
        lines.append(_Line(indent + text.strip()))


def _emit_array_body(lines, array, indent, elements):
    cols = [e["col"] for e in elements if e and "col" in e] + [meta_of(v)["self"]["col"] for v in array
                                                             if isinstance(v, dict) and "col" in (meta_of(v).get("self") or {})]
    fallback = max(set(cols), key=cols.count) if cols else None
    inner = [_sibling_column(meta_of(v)) for v in array if isinstance(v, dict)]
    inner = [c for c in inner if c is not None]
    inherit = max(set(inner), key=inner.count) if inner else None

    for n, value in enumerate(array):
        last = n == len(array) - 1
        if isinstance(value, dict):
            element = meta_of(value).get("self") or {}
        else:
            element = (elements[n] if n < len(elements) else None) or {}
        _emit_lead(lines, indent, element.get("lead"), element.get("blank"))
        _emit_member_lines(lines, indent, "", value, element.get("raw"), element.get("c"), element.get("col", fallback), last, inherit=inherit)


def format(value):
    meta = meta_of(value)
    nl = meta.get("nl", "\n")
    lines = []
    header = meta.get("header")
    if header:
        lines.extend(_Line(part) for part in header.split("\n"))
    lines.append(_Line("{"))
    _emit_object_body(lines, value, INDENT)
    lines.append(_Line("}"))
    text = _render(lines, nl)
    if meta.get("eof", True):
        text += nl
    return text


def strip(value):
    """The value without any "$" metadata, as the game reads it"""
    if isinstance(value, dict):
        return {k: strip(v) for k, v in value.items() if k != "$"}
    if isinstance(value, list):
        return [strip(v) for v in value]
    return value
