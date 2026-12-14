# 3.8: ZipFile.getinfo/read/namelist, ElementTree.fromstring, json.loads/dumps,
# re.fullmatch, queue.Queue.get, threading.Thread. No slide text extraction.
import json
import queue
import re
import sys
import threading
import xml.etree.ElementTree as ET
import zipfile

DRAW = "{http://schemas.openxmlformats.org/drawingml/2006/main}"
FILLS = ("solidFill", "noFill", "gradFill", "pattFill", "blipFill", "grpFill")
FILL_TAGS = tuple(DRAW+f for f in FILLS)
PRES = "{http://schemas.openxmlformats.org/presentationml/2006/main}"
REL = "http://schemas.openxmlformats.org/officeDocument/2006/relationships"
RUN = ("rPr", "defRPr", "endParaRPr")


def part(z, name):
    try:
        info = z.getinfo(name)
    except KeyError:
        return ET.Element("empty")
    if info.file_size > 32 * 1024 * 1024:
        return ET.Element("empty")
    data = z.read(info)
    if b"<!DOCTYPE" in data.replace(b"\x00", b""):
        raise ValueError()
    return ET.fromstring(data)


def theme_values(root):
    values = {}
    prefix = parent = ""
    for e in root.iter():
        if not e.tag.startswith(DRAW):
            continue
        tag = e.tag[len(DRAW):]
        face = e.get("typeface")
        if tag in ("majorFont", "minorFont"):
            prefix = "+mj-" if tag == "majorFont" else "+mn-"
        elif tag in ("latin", "ea") and face:
            values[prefix + ("lt" if tag == "latin" else "ea")] = face
        elif tag == "font" and e.get("script") == "Hang" and face:
            values.setdefault(prefix + "ea", face)
        elif tag in ("srgbClr", "sysClr") and parent:
            values[parent] = e.get("val" if tag == "srgbClr" else "lastClr", "")
        parent = tag
    return values


def color(fill, theme):
    rgb = None
    for item in fill.iter():
        if item is fill:
            continue
        tag = item.tag.split("}")[-1]
        v = item.get("val", "")
        if tag in ("srgbClr", "schemeClr", "sysClr"):
            if tag == "schemeClr":
                v = theme.get({"tx1":"dk1", "tx2":"dk2", "bg1":"lt1", "bg2":"lt2"}.get(v, v), "")
            elif tag == "sysClr":
                v = item.get("lastClr", "")
            v = v.strip().lstrip("#")
            if len(v) == 3:
                v = "".join(c*2 for c in v)
            rgb = bytes.fromhex(v) if re.fullmatch("[0-9A-Fa-f]{6}", v) else None
        elif rgb and re.fullmatch("[+-]?[0-9]+", v):
            factor = int(v) / 100000
            if tag in ("lumMod", "lumOff"):
                old = (min(rgb)/255 + max(rgb)/255)/2
                new = min(1, max(0, old + factor if tag == "lumOff" else old * factor))
                ratio = 0 if old in (0, 1) else min(new, 1-new)/min(old, 1-old)
                rgb = bytes(min(255, max(0, round(255*new + (c-255*old)*ratio))) for c in rgb)
            elif tag == "tint":
                rgb = bytes(min(255, max(0, round(255 - (255-c)*factor))) for c in rgb)
            elif tag == "shade":
                rgb = bytes(min(255, max(0, round(c*factor))) for c in rgb)
            # Other modifiers (alpha, satMod, ...) keep the base colour: close beats missing.
    return "#" + rgb.hex().upper() if rgb else None


def empty():
    return {"fonts": {}, "sizes": {}, "colors": {"Text": {}, "Fill": {}, "Line": {}}}


def slide(root, theme, targets):
    def add(section, key, kind=None):
        for target in targets:
            counts = target[section] if kind is None else target[section][kind]
            if key in counts:
                counts[key] += 1
                continue
            counts[key] = 1
            # Only a new key can cross a limit.
            if len(target["fonts"]) > 512 or len(target["sizes"]) + sum(map(len, target["colors"].values())) > 4096:
                raise OverflowError()

    def fills(e, kind):
        for fill in e.findall(DRAW+"solidFill"):
            value = color(fill, theme)
            if value:
                add("colors", value, kind)

    # iter(tag) filters in C: far cheaper than visiting every element in Python.
    for tag in RUN:
        for e in root.iter(DRAW+tag):
            size = e.get("sz", "")
            if size.isdecimal() and 100 <= int(size) <= 400000:
                add("sizes", str(int(size)/100))
            for child in e:
                if child.tag in (DRAW+"latin", DRAW+"ea"):
                    face = child.get("typeface", "")
                    face = theme.get(face, face)
                    if face.strip() and not face.startswith("+") and len(face) <= 128:
                        add("fonts", face)
            fills(e, "Text")
    for name in (PRES+"spPr", DRAW+"spPr", DRAW+"tcPr"):
        for e in root.iter(name):
            fills(e, "Fill")
    for tag in ("ln", "lnL", "lnR", "lnT", "lnB"):
        for e in root.iter(DRAW+tag):
            fills(e, "Line")
    # A shape without its own fill or line uses its style.
    for name in (PRES+"sp", PRES+"cxnSp", PRES+"pic"):
        for shape in root.iter(name):
            style = shape.find(PRES+"style")
            if style is None:
                continue
            props = shape.find(PRES+"spPr")
            line = props.find(DRAW+"ln") if props is not None else None
            own = {"Fill": props is not None and any(c.tag in FILL_TAGS for c in props),
                   "Line": line is not None and any(c.tag in FILL_TAGS for c in line)}
            for ref in style:
                kind = {DRAW+"fillRef": "Fill", DRAW+"lnRef": "Line"}.get(ref.tag)
                if kind and ref.get("idx") not in (None, "0") and not own[kind]:
                    value = color(ref, theme)
                    if value:
                        add("colors", value, kind)
    # A run without its own font uses the theme body font.
    body, east = theme.get("+mn-lt", ""), theme.get("+mn-ea", "")
    for run in root.iter(DRAW+"r"):
        props = run.find(DRAW+"rPr")
        if props is not None and (props.find(DRAW+"latin") is not None or props.find(DRAW+"ea") is not None):
            continue
        for t in run.findall(DRAW+"t"):
            if 0 < len(body) <= 128:
                add("fonts", body)
            if 0 < len(east) <= 128 and east != body:
                add("fonts", east)


def theme_part(z):
    # The theme the presentation itself points at: a template with several masters may not use theme1.
    for e in part(z, "ppt/_rels/presentation.xml.rels"):
        if e.get("Type") == REL+"/theme" and e.get("TargetMode") != "External":
            target = e.get("Target", "")
            name = target[1:] if target.startswith("/") else "ppt/"+target
            if name in z.namelist():
                return name
    return "ppt/theme/theme1.xml"


def read(z, number):
    # Every slide is counted once, so moving to another slide needs no second read.
    theme = theme_values(part(z, theme_part(z)))
    ids = {e.get("{"+REL+"}id"): e.get("id") for e in part(z, "ppt/presentation.xml").iter()
           if e.tag.split("}")[-1] == "sldId" and e.get("id")}
    names = {}
    for e in part(z, "ppt/_rels/presentation.xml.rels"):
        if e.get("Id") in ids and e.get("Type") == REL+"/slide" and e.get("TargetMode") != "External":
            target = e.get("Target", "")
            names[target[1:] if target.startswith("/") else "ppt/"+target] = ids[e.get("Id")]
    doc, slides, found = empty(), {}, False
    for name in z.namelist():
        if not re.fullmatch(r"ppt/slides/slide[0-9]+\.xml", name):
            continue
        root = part(z, name)
        if root.tag == "empty":
            continue
        found = True
        if name in names:
            own = slides[names[name]] = empty()
            slide(root, theme, [doc, own])
        else:
            slide(root, theme, [doc])
    if not found:
        raise ValueError()
    return {"v": 1, "document": doc, "slide": slides.get(str(number)), "slides": slides}


print("ready", flush=True)
while True:
    lines = queue.Queue(1)
    threading.Thread(target=lambda: lines.put(sys.stdin.readline()), daemon=True).start()
    try:
        line = lines.get(timeout=600)
    except queue.Empty:
        break
    if not line:
        break
    try:
        request = json.loads(line)
        with zipfile.ZipFile(request["path"]) as archive:
            result = read(archive, request["slide"])
    except OverflowError:
        result = {"v": 1, "error": "toolarge"}
    except zipfile.BadZipFile:
        result = {"v": 1, "error": "notzip"}
    except Exception:
        result = {"v": 1, "error": "io"}
    print(json.dumps(result), flush=True)
