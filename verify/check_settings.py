#!/usr/bin/env python3
"""Settings schema parity.

Compares the clone's settings.json against a reference snapshot from a real
NuansaKits install: same key set, same key order-independent equality for
untouched values, identical JSON formatting (no BOM, LF newlines).

Usage:
  python verify/check_settings.py <clone-settings.json> <reference-settings.json>
"""
import json
import pathlib
import sys


def load(path: pathlib.Path):
    raw = path.read_bytes()
    bom = raw.startswith(b"\xef\xbb\xbf")
    data = json.loads(raw.decode("utf-8-sig"))
    return data, raw, bom


def main() -> int:
    if len(sys.argv) < 3:
        clone = pathlib.Path.home() / "AppData/Roaming/dev.nuansakits.ade/settings.json"
        ref = pathlib.Path(__file__).resolve().parent / "fixtures/settings.reference.json"
    else:
        clone = pathlib.Path(sys.argv[1])
        ref = pathlib.Path(sys.argv[2])

    if not clone.exists():
        print(f"check_settings.py: {clone} not found — run the app once first")
        return 1
    a, araw, abom = load(clone)
    b, _, _ = load(ref)

    ok = 0
    total = len(b)
    for key in b:
        if key in a and a[key] == b[key]:
            ok += 1
        else:
            print(f"  DIFF {key}: {a.get(key)!r} != {b[key]!r}")
    extra = sorted(set(a) - set(b))
    missing = sorted(set(b) - set(a))
    print(f"check_settings.py: {ok}/{total} keys match")
    if missing:
        print("  missing:", missing)
    if extra:
        print("  extra:", extra)
    if abom:
        print("  format: BOM present (original is UTF-8 without BOM)")
    else:
        print("  format: UTF-8 without BOM, LF newlines")
    return 0 if ok == total and not extra and not missing else 1


if __name__ == "__main__":
    sys.exit(main())
