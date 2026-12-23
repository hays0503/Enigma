"""Extracts inline Base64 assets from C# sources into Models/Data/ and prints SHA-256 hashes.

Run once (from repo root):
    python Tools/extract_embedded_assets.py
"""
import base64
import hashlib
import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
DATA = ROOT / "Models" / "Data"
DATA.mkdir(parents=True, exist_ok=True)

def sha256(b: bytes) -> str:
    return hashlib.sha256(b).hexdigest()

def join_csharp_string_expr(expr: str) -> str:
    parts = re.findall(r'"((?:[^"\\]|\\.)*)"', expr)
    if not parts:
        raise ValueError("No string literals found")
    return "".join(parts)

def write_asset(name: str, raw: bytes, manifest: dict) -> None:
    out = DATA / name
    out.write_bytes(raw)
    manifest[name] = {"bytes": len(raw), "sha256": sha256(raw)}
    print(f"  {name:32s} {len(raw):8d} B  sha256={manifest[name]['sha256'][:16]}...")

def main() -> None:
    manifest = {}

    cp_path = ROOT / "Source" / "Funkraum" / "CipherPortfolio3D.cs"
    cp = cp_path.read_text(encoding="utf-8")

    # 1. TafelTemplate
    m = re.search(r'private const string TafelTemplate\s*=\s*(.*?);', cp, re.S)
    assert m, "TafelTemplate not found"
    raw = base64.b64decode(join_csharp_string_expr(m.group(1)))
    assert raw[:2] == b'\xff\xd8', f"TafelTemplate not JPEG: {raw[:4]}"
    write_asset("tafel-template.jpg", raw, manifest)

    # 2. QuelleFront2499
    m = re.search(r'private const string QuelleFront2499\s*=\s*(.*?);', cp, re.S)
    assert m, "QuelleFront2499 not found"
    raw = base64.b64decode(join_csharp_string_expr(m.group(1)))
    assert raw[:2] == b'\xff\xd8', f"QuelleFront2499 not JPEG: {raw[:4]}"
    write_asset("quelle-front-2499.jpg", raw, manifest)

    # 3. KennwortPatches (0 is "", 1..7 are PNG)
    m = re.search(r'private static readonly string\[\] KennwortPatches\s*=\s*\{(.*?)\};', cp, re.S)
    assert m, "KennwortPatches not found"
    items = re.findall(r'"((?:[^"\\]|\\.)*)"', m.group(1))
    assert len(items) == 8 and items[0] == "", f"Unexpected KennwortPatches: len={len(items)}"
    for idx in range(1, len(items)):
        raw = base64.b64decode(items[idx])
        ext = "png" if raw[:4] == b'\x89PNG' else "bin"
        write_asset(f"kennwort-patch-{idx}.{ext}", raw, manifest)

    # 4. registerTex inline JPEG
    m = re.search(r'registerTex\.LoadImage\(Convert\.FromBase64String\("([^"]+)"\)', cp)
    assert m, "registerTex inline Base64 not found"
    raw = base64.b64decode(m.group(1))
    assert raw[:2] == b'\xff\xd8', f"register-page not JPEG: {raw[:4]}"
    write_asset("register-page.jpg", raw, manifest)

    # 5. RegisterInk
    m = re.search(r'private static readonly byte\[\] RegisterInk\s*=\s*Convert\.FromBase64String\("([^"]+)"\);', cp)
    assert m, "RegisterInk not found"
    raw = base64.b64decode(m.group(1))
    write_asset("register-ink.bin", raw, manifest)

    # 6. NavalBook RegisterColumns
    nb_path = ROOT / "Source" / "NavalBook.cs"
    nb = nb_path.read_text(encoding="utf-8")
    m = re.search(r'private static readonly byte\[\] RegisterColumns\s*=\s*Convert\.FromBase64String\("([^"]+)"\);', nb)
    assert m, "RegisterColumns not found"
    raw = base64.b64decode(m.group(1))
    assert len(raw) == 26 * 26 * 26 * 3, f"Unexpected RegisterColumns len={len(raw)}"
    write_asset("naval-register-columns.bin", raw, manifest)

    # 7. DeskPrint AtlasData (gzipped bytes)
    dp_path = ROOT / "Source" / "Funkraum" / "DeskPrint.cs"
    dp = dp_path.read_text(encoding="utf-8")
    m = re.search(r'private const string AtlasData\s*=\s*"([^"]+)";', dp)
    assert m, "AtlasData not found"
    raw = base64.b64decode(m.group(1))
    assert raw[:2] == b'\x1f\x8b', f"AtlasData not gzip: {raw[:4]}"
    write_asset("deskprint-atlas.bin.gz", raw, manifest)

    (DATA / "checksums.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(f"Extracted {len(manifest)} files into {DATA}")

if __name__ == "__main__":
    main()
