"""Scans Source/**/*.cs for Localization.Tr(...) and Tr(...) calls, verifies 3 arguments,
and optionally emits a tab-separated template for Models/Languages/<lang>.txt overrides.

    python Tools/extract_localization.py
    python Tools/extract_localization.py --out path/to/template.txt
"""
import argparse
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SRC = ROOT / "Source"


def parse_args_from(text: str, start: int):
    """Parses a C# argument list starting right after '('. Returns (args_list, end_index) or None."""
    args = []
    cur = []
    depth = 1
    i = start
    n = len(text)
    in_str = False
    in_char = False
    verbatim = False
    while i < n and depth > 0:
        ch = text[i]
        if in_str:
            cur.append(ch)
            if verbatim:
                if ch == '"':
                    if i + 1 < n and text[i + 1] == '"':
                        cur.append(text[i + 1])
                        i += 1
                    else:
                        in_str = False
                        verbatim = False
            else:
                if ch == '\\' and i + 1 < n:
                    cur.append(text[i + 1])
                    i += 1
                elif ch == '"':
                    in_str = False
        elif in_char:
            cur.append(ch)
            if ch == '\\' and i + 1 < n:
                cur.append(text[i + 1])
                i += 1
            elif ch == "'":
                in_char = False
        else:
            if ch == '"':
                in_str = True
                verbatim = i > 0 and text[i - 1] == '@'
                cur.append(ch)
            elif ch == "'":
                in_char = True
                cur.append(ch)
            elif ch == '(' or ch == '[' or ch == '{':
                depth += 1
                cur.append(ch)
            elif ch == ')' or ch == ']' or ch == '}':
                depth -= 1
                if depth == 0:
                    args.append("".join(cur).strip())
                    return args, i
                cur.append(ch)
            elif ch == ',' and depth == 1:
                args.append("".join(cur).strip())
                cur = []
            else:
                cur.append(ch)
        i += 1
    return None


def unquote_simple(expr: str):
    """Returns Python string if expr is a single simple string literal, else None."""
    m = re.fullmatch(r'"((?:[^"\\]|\\.)*)"', expr)
    if not m:
        return None
    s = m.group(1)
    return s.replace("\\n", "\n").replace("\\t", "\t").replace('\\"', '"').replace("\\\\", "\\")


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--out", type=Path, default=None)
    args = parser.parse_args()

    pattern = re.compile(r'(?<!\w)(?:Localization\.)?Tr\(')
    total = 0
    bad = []
    entries = []
    seen = set()

    for cs in sorted(SRC.rglob("*.cs")):
        raw = cs.read_text(encoding="utf-8")
        for m in pattern.finditer(raw):
            line_no = raw.count("\n", 0, m.start()) + 1
            # Skip definitions like `string Tr(string ru, string de, string en)`
            prefix = raw[max(0, m.start() - 25):m.start()]
            if re.search(r'\bstring\s+$', prefix):
                continue
            parsed = parse_args_from(raw, m.end())
            if not parsed:
                bad.append((cs.relative_to(ROOT), line_no, "unclosed"))
                continue
            call_args, _ = parsed
            total += 1
            if len(call_args) != 3:
                bad.append((cs.relative_to(ROOT), line_no, f"{len(call_args)} args"))
                continue
            en_val = unquote_simple(call_args[2])
            if en_val is not None and en_val not in seen:
                seen.add(en_val)
                entries.append(en_val)

    print(f"Scanned {len(list(SRC.rglob('*.cs')))} files: {total} Tr() calls, {len(entries)} unique literal keys, {len(bad)} malformed")
    for item in bad[:15]:
        print("  BAD:", item)
    if bad:
        raise SystemExit(1)

    if args.out is not None:
        lines = [
            "# Optional EnigmaMod language override template",
            "# Save as Models/Languages/<language>.txt (UTF-8, tab-separated).",
            "# Format: <English key><TAB><Translated value>  (use \\n for newlines)",
            "",
        ]
        for key in entries:
            esc = key.replace("\\", "\\\\").replace("\t", "\\t").replace("\n", "\\n")
            lines.append(f"{esc}\t{esc}")
        args.out.parent.mkdir(parents=True, exist_ok=True)
        args.out.write_text("\n".join(lines) + "\n", encoding="utf-8")
        print(f"Wrote {len(entries)} template rows to {args.out}")


if __name__ == "__main__":
    main()
