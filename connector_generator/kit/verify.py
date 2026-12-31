"""Offline, read-only check for the bundled RA3Manager v1/v2 contracts (Python 3.9+)."""
import argparse
import hashlib
import json
import re
import sys
from pathlib import Path

SCHEMAS = Path(__file__).resolve().parent / "contracts"


def require(ok, message):
    if not ok:
        raise ValueError(message)


def unique(pairs):
    out = {}
    for key, val in pairs:
        require(key not in out, "duplicate key: " + key)
        out[key] = val
    return out


def read(path):
    require(path.stat().st_size <= 4194304, "JSON exceeds 4 MiB")
    return json.loads(path.read_text(encoding="utf-8-sig"), object_pairs_hook=unique)


def validate(name, value, version=1):
    # Only the JSON Schema keywords used in this snapshot. No external references.
    root = read(SCHEMAS / ("v2" if version == 2 else "v1") / (name + ".schema.json"))

    def check(rule, val, loc):
        def accepts(sub):
            try:
                check(sub, val, loc)
                return True
            except ValueError:
                return False

        if "$ref" in rule:
            return check(root["$defs"][rule["$ref"].split("/")[-1]], val, loc)
        typ = {dict: "object", list: "array", str: "string",
               bool: "boolean", int: "integer"}.get(type(val))
        if "type" in rule:
            t = rule["type"]
            require(typ in (t if isinstance(t, list) else [t]), loc + " invalid type")
        if "const" in rule:
            require(type(val) is type(rule["const"]) and val == rule["const"], loc + " invalid constant")
        if "enum" in rule:
            require(val in rule["enum"], loc + " invalid choice")
        if typ == "object":
            for key in rule.get("required", []):
                require(key in val, loc + " missing " + key)
            for key, item in val.items():
                if "propertyNames" in rule:
                    check(rule["propertyNames"], key, loc + " key")
                sub = rule.get("properties", {}).get(key, rule.get("additionalProperties", True))
                require(sub is not False, loc + " unknown field " + key)
                if isinstance(sub, dict):
                    check(sub, item, loc + "." + key)
        if typ == "array":
            require(rule.get("minItems", 0) <= len(val) <= rule.get("maxItems", sys.maxsize), loc + " length")
            if rule.get("uniqueItems"):
                require(len({json.dumps(x, sort_keys=True) for x in val}) == len(val), loc + " duplicate")
            for i, item in enumerate(val):
                if "items" in rule:
                    check(rule["items"], item, f"{loc}[{i}]")
        if typ == "integer":
            require(rule.get("minimum", -2**63) <= val <= rule.get("maximum", 2**63 - 1), loc + " range")
        if typ == "string":
            require(len(val) <= rule.get("maxLength", sys.maxsize), loc + " too long")
            if "pattern" in rule:
                require(re.search(rule["pattern"], val), loc + " invalid format")
        if "not" in rule:
            require(not accepts(rule["not"]), loc + " prohibited value or field")
        if "anyOf" in rule:
            require(any(map(accepts, rule["anyOf"])), loc + " no valid option")
        if "oneOf" in rule:
            require(sum(map(accepts, rule["oneOf"])) == 1, loc + " invalid variant")
        for sub in rule.get("allOf", []):
            check(sub, val, loc)
        if "if" in rule:
            check(rule.get("then" if accepts(rule["if"]) else "else", {}), val, loc)
    check(root, value, name)


def safe(relative):
    for part in relative.split("/"):
        require(part and part.rstrip(" .") == part and not re.search(r'[<>:"\\|?*\x00-\x1f]', part),
                "unsafe name " + relative)
        require(not re.match(r"^(con|prn|aux|nul|conin\$|conout\$|(?:com|lpt)[0-9¹²³]) *(?:\.|$)", part, re.I),
                "device name " + relative)
    return relative.casefold()


def source(folder, relative):
    safe(relative)
    p = folder
    for piece in relative.split("/"):
        p = p / piece
        require(not p.is_symlink() and not (getattr(p.stat(), "st_file_attributes", 0) & 1024),
                "link " + relative)
    require(p.is_file() and folder in p.resolve().parents, "missing file " + relative)
    return p


def settings(spec, values):
    require(set(values) == set(spec), "incomplete settings")
    for key, rule in spec.items():
        val = values[key]
        if rule["type"] == "integer":
            ok = type(val) is int and rule["min"] <= val <= rule["max"]
            ok = ok and (val - rule["min"]) % rule.get("step", 1) == 0
        elif rule["type"] == "enum":
            ok = val in rule["options"]
        else:
            ok = type(val) is bool
        require(ok, "bad setting " + key)


def target_id(location, target):
    return (location or "game").casefold() + "\0" + safe(target)


def run(args):
    folder = args.package.resolve()
    p = read(source(folder, "plugin.json"))
    plugin_version = 2 if p.get("schemaVersion") == 2 else 1
    validate("plugin", p, plugin_version)
    safe(p["id"])
    life = p["lifecycle"]
    declared = {}
    for location in p.get("locations", []):
        require(location["id"] not in declared, "duplicate location " + location["id"])
        declared[location["id"]] = location
    resources = p.get("resources", []) + p.get("connector", {}).get("command", [])
    targets = set()
    generated = False
    claimed = {}
    for claim in p.get("claims", []):
        location = claim.get("location", "game")
        if location != "game":
            require(location in declared, "undeclared claim location " + location)
            require(declared[location]["role"] == "target" and declared[location]["kind"] == "directory",
                    "claim location is not a target directory " + location)
        target = safe(claim["target"])
        if location == "game":
            require(target.split("/")[0] not in ("ra3.exe", "ra3runtime"), "reserved target " + target)
        bucket = claimed.setdefault(location.casefold(), [])
        require(not any(t == target or t.startswith(target + "/") or target.startswith(t + "/")
                        for t in bucket), "overlapping claim " + target)
        bucket.append(target)
        key = target_id(location, target)
        require(key not in targets, "duplicate claim " + target)
        targets.add(key)
        if "source" in claim:
            resources.append(claim["source"])
        else:
            generated = True
    for item in resources:
        source(folder, item)
    buttons = p.get("ui", {}).get("buttons", [])
    actions = p.get("actions", []) + [b["action"] for b in buttons]
    require(len(set(actions)) == len(actions), "duplicate action ID")
    spec = p.get("settings", {})
    settings(spec, {k: v["default"] for k, v in spec.items()})
    for edge in p.get("dependencies", []):
        stage = edge["forStage"]
        require(edge["id"] != p["id"] and (life["static"] if stage == "static" else stage == life["runtime"]),
                "invalid dependency stage or self dependency")
    require(not args.result or args.context, "--result requires --context")
    require(not args.staging or args.result, "--staging requires --result")
    if not args.context:
        return
    c = read(args.context)
    context_version = 2 if c.get("schemaVersion") == 2 else 1
    require(context_version == plugin_version, "context schema version differs from plugin")
    validate("context", c, context_version)
    if plugin_version == 2:
        for location in declared:
            require(location in c["locations"], "context missing location " + location)
    require((c["pluginId"], c["pluginVersion"]) == (p["id"], p["version"]), "package mismatch")
    settings(spec, c["settings"])
    op = c["operation"]
    if op == "enable":
        require(generated if c["stage"] == "static" else c["stage"] == life["runtime"], "wrong stage")
    elif op == "action":
        require(c["actionId"] in actions, "unknown action")
        if any(b["action"] == c["actionId"] and b.get("requiresGame") for b in buttons):
            require("gamePid" in c, "gamePid required")
    else:
        require(life.get(op), "undeclared operation")
    if not args.result:
        return
    r = read(args.result)
    validate("status", r, context_version)
    require(r["success"] or r["code"] >= 1000, "reserved Runner code")
    need_files = c.get("stage") == "static" and r["success"]
    require(need_files == ("files" in r), "unexpected or missing files")
    if need_files:
        for row in r["files"]:
            target = safe(row["target"])
            key = target_id(row.get("location", "game"), target)
            require(key in targets, "undeclared or repeated target " + target)
            targets.remove(key)
            safe(row["source"])
            if args.staging:
                file = source(args.staging.resolve(), row["source"])
                sha = hashlib.sha256()
                with file.open("rb") as stream:
                    for chunk in iter(lambda: stream.read(65536), b""):
                        sha.update(chunk)
                require(sha.hexdigest() == row["sha256"], "incorrect SHA-256 " + target)
        require(not targets, "incomplete file plan")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("package", type=Path)
    for arg in ("context", "result", "staging"):
        parser.add_argument("--" + arg, type=Path)
    try:
        run(parser.parse_args())
        print("PASS: Connector v1/v2 structure and supplied files (no plugin executed)")
    except (ValueError, TypeError, KeyError, OSError, OverflowError, RecursionError) as error:
        print("FAIL:", str(error), file=sys.stderr)
        sys.exit(1)
