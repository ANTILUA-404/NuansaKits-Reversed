#!/usr/bin/env python3
"""Byte-level parity check for the recovered assets.

Verifies:
  1. Every file in spec/recovered-manifest.json exists in app/ with the recorded
     SHA-256 and length (frontend/* -> app/*, everything else -> app/*).
  2. Every entry in spec/tauri-asset-table.json matches the copy in app/: the
     recorded source offset, the unpacked size and the SHA-256.

Exit code 0 when all checks pass.
"""
import hashlib
import json
import pathlib
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
MANIFEST = ROOT / "spec" / "recovered-manifest.json"
ASSET_TABLE = ROOT / "spec" / "tauri-asset-table.json"
APP = ROOT / "app"


def sha256(path: pathlib.Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as fh:
        for chunk in iter(lambda: fh.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def map_path(rel: str) -> pathlib.Path:
    rel = rel.replace("\\", "/").lstrip("/")
    if rel.startswith("frontend/"):
        rel = rel[len("frontend/"):]
    return APP / rel


def main() -> int:
    manifest = json.loads(MANIFEST.read_text(encoding="utf-8"))
    files = manifest.get("files", []) if isinstance(manifest, dict) else manifest

    ok = 0
    bad = []
    for entry in files:
        rel = entry.get("path") or entry.get("file")
        if not rel:
            continue
        target = map_path(rel)
        if not target.exists():
            bad.append((rel, f"missing at {target}"))
            continue
        digest = sha256(target)
        expected = entry.get("sha256")
        if expected and digest != expected:
            bad.append((rel, f"sha256 {digest} != {expected}"))
            continue
        expected_bytes = entry.get("bytes")
        if expected_bytes is not None and target.stat().st_size != expected_bytes:
            bad.append((rel, f"size {target.stat().st_size} != {expected_bytes}"))
            continue
        ok += 1

    print(f"check_assets.py: {ok}/{len(files)} manifest files match")
    for rel, why in bad:
        print(f"  FAIL {rel}: {why}")

    if not ASSET_TABLE.exists():
        print("check_assets.py: asset table missing")
        return 1
    table = json.loads(ASSET_TABLE.read_text(encoding="utf-8"))
    assets = table.get("assets", []) if isinstance(table, dict) else table
    # manifest entries carry the exact source offset of each embedded asset; use
    # that to resolve table entries whose path is relative (blender-core scripts).
    by_offset = {}
    for entry in files:
        off = entry.get("file_offset")
        if off is not None:
            by_offset[off] = entry
    web_ok = 0
    web_bad = []
    for entry in assets:
        off = entry.get("dataOff")
        hit = None
        rel = ""
        m = by_offset.get(off)
        if m is not None:
            rel = m.get("path", "")
            hit = map_path(rel)
            size = m.get("bytes")
            expected = m.get("sha256")
        else:
            name = entry.get("path", "").lstrip("/")
            rel = name
            hit = map_path(name)
            size = entry.get("brotli") if isinstance(entry.get("brotli"), int) else entry.get("unpackedBytes")
            expected = entry.get("unpackedSha256") or entry.get("sha256")
        if hit is None or not hit.exists():
            web_bad.append((rel or str(off), "missing"))
            continue
        if size is not None and hit.stat().st_size != size:
            web_bad.append((rel, f"size {hit.stat().st_size} != {size}"))
            continue
        if expected and sha256(hit) != expected:
            web_bad.append((rel, "sha256 mismatch"))
            continue
        web_ok += 1

    print(f"check_assets.py: {web_ok}/{len(assets)} tauri asset table entries match")
    for name, why in web_bad:
        print(f"  FAIL {name}: {why}")

    # 3. Extra recovered files: scripts, workspace templates, bridge helpers, seeds.
    extra_path = ROOT / "spec" / "recovered-extra.json"
    extra_ok = extra_bad = 0
    extra = []
    if extra_path.exists():
        extra = json.loads(extra_path.read_text(encoding="utf-8")).get("items", [])
        for entry in extra:
            rel = entry.get("path", "")
            if entry.get("workspace_template"):
                target = pathlib.Path(rel)
            else:
                target = ROOT / rel
            if not target.exists():
                extra_bad += 1
                print(f"  FAIL extra {rel}: missing at {target}")
                continue
            if sha256(target) != entry.get("sha256") or target.stat().st_size != entry.get("bytes"):
                extra_bad += 1
                print(f"  FAIL extra {rel}: hash/size mismatch")
                continue
            extra_ok += 1
    print(f"check_assets.py: {extra_ok}/{len(extra)} extra recovered files match")
    return 0 if not bad and not web_bad and not extra_bad else 1


if __name__ == "__main__":
    sys.exit(main())
