#!/usr/bin/env python3
"""
Validates a Multi-Language Localization language pack folder (Languages/<code>/).

Checks:
1. manifest.json required fields (code, nativeName)
2. dialogue.json JSON validity, balanced brackets, manual-layout line width <= 30 visible chars
   (counting [Name]=6 and {btn:...}=6), and optional control-tag comparison against dialogue.template.json
3. menu.json pixel-width budget for Start-menu headers, abilities, item names, and HUD LIFE banner
4. font.json 8x16 glyph grid structure and width (1..8)

Usage:
  python3 scripts/validate_language.py Languages/es
  python3 scripts/validate_language.py Languages/es --template path/to/dialogue.template.json
"""
import argparse
import json
import pathlib
import re
import sys
import unicodedata

LINE_BREAK_RE = re.compile(r"\[(?:1|2|3|Scroll)\]")
INLINE_TAG_RE = re.compile(r"\[[^\]]+\]|\{btn:[A-Za-z0-9_]+\}")
ZERO_WIDTH_RE = re.compile(
    r"^\[(?:Waitkey|Clear|Item|Choose\d?|Window \d+|Speed \d+|Position \d+|Color \d+|"
    r"Sound \d+|Wait \d+|ScrollSpd \d+|NextPic|Selchg|Number \d+)\]$"
)
CRITICAL_TAGS_RE = re.compile(
    r"\[(?:Choose\d?|Selchg|Item|Number \d+|Sound \d+|NextPic|1HeartL|2HeartL|3HeartL|4HeartL)\]"
)

HEADER5_W = {
    " ": 2, ".": 1, "-": 3, "A": 4, "B": 4, "C": 3, "D": 4, "E": 3, "F": 3,
    "G": 4, "H": 4, "I": 1, "J": 3, "K": 4, "L": 3, "M": 5, "N": 4, "O": 4,
    "P": 4, "Q": 5, "R": 4, "S": 3, "T": 3, "U": 4, "V": 4, "W": 5, "X": 4,
    "Y": 3, "Z": 3,
}
HUD6_W = {
    " ": 2, ".": 1, "-": 2, "A": 3, "B": 3, "C": 3, "D": 3, "E": 3, "F": 3,
    "G": 3, "H": 3, "I": 1, "J": 3, "K": 3, "L": 3, "M": 5, "N": 4, "O": 3,
    "P": 3, "Q": 3, "R": 3, "S": 3, "T": 3, "U": 3, "V": 3, "W": 5, "X": 3,
    "Y": 3, "Z": 3,
}
COMPACT6_W = {
    " ": 2, ".": 1, "-": 2, "&": 5, "1": 3, "2": 3, "3": 3,
    "A": 4, "B": 4, "C": 4, "D": 4, "E": 4, "F": 4, "G": 4, "H": 4, "I": 3,
    "J": 4, "K": 4, "L": 4, "M": 5, "N": 4, "O": 4, "P": 4, "Q": 4, "R": 4,
    "S": 4, "T": 4, "U": 4, "V": 4, "W": 5, "X": 4, "Y": 4, "Z": 4,
}


def normalize_latin(text: str) -> str:
    out = []
    for ch in unicodedata.normalize("NFD", text):
        if unicodedata.category(ch) == "Mn":
            continue
        if ch in ("ß", "ẞ"):
            out.append("SS")
        elif ch in ("Æ", "æ"):
            out.append("AE")
        elif ch in ("Œ", "œ"):
            out.append("OE")
        elif ch in ("Þ", "þ"):
            out.append("TH")
        elif ch in ("Ł", "ł"):
            out.append("L")
        elif ch in ("Ø", "ø"):
            out.append("O")
        elif ch in ("Đ", "đ", "Ð", "ð"):
            out.append("D")
        elif ch in ("İ", "ı"):
            out.append("I")
        else:
            out.append(ch.upper())
    return "".join(out)


def visible_len(segment: str, btn_len: int = 6) -> int:
    total = 0
    pos = 0
    for m in INLINE_TAG_RE.finditer(segment):
        total += m.start() - pos
        tok = m.group(0)
        if tok.startswith("{btn:"):
            total += btn_len
        elif tok == "[Name]":
            total += 6
        elif not ZERO_WIDTH_RE.match(tok):
            total += 1
        pos = m.end()
    total += len(segment) - pos
    return total


def measure_strip(text: str, widths: dict[str, int], gap: int) -> int:
    clean = normalize_latin(text)
    if not clean:
        return 0
    return sum(widths.get(c, 4) for c in clean) + gap * (len(clean) - 1)


def measure_hud6(text: str, extra_gap: int) -> int:
    clean = normalize_latin(text)
    if not clean:
        return 0
    return sum(HUD6_W.get(c, 3) + 1 + extra_gap for c in clean) - extra_gap


def load_json(path: pathlib.Path, errors: list[str]):
    try:
        return json.loads(path.read_text(encoding="utf-8"))
    except Exception as ex:
        errors.append(f"{path.name}: invalid JSON ({ex})")
        return None


def main() -> int:
    parser = argparse.ArgumentParser(description="Validate a Multi-Language Localization language pack.")
    parser.add_argument("pack_dir", help="Path to Languages/<code>/ directory")
    parser.add_argument("--template", help="Optional path to dialogue.template.json for control-code comparison")
    args = parser.parse_args()

    pack = pathlib.Path(args.pack_dir)
    if not pack.is_dir():
        print(f"ERROR: Directory not found: {pack}", file=sys.stderr)
        return 1

    errors: list[str] = []
    warnings: list[str] = []

    # 1. manifest.json
    manifest_path = pack / "manifest.json"
    if not manifest_path.is_file():
        errors.append("manifest.json: missing required file")
    else:
        manifest = load_json(manifest_path, errors)
        if isinstance(manifest, dict):
            for field in ("code", "nativeName"):
                if not str(manifest.get(field, "")).strip():
                    errors.append(f"manifest.json: missing or empty '{field}'")

    # 2. menu.json
    menu_path = pack / "menu.json"
    if menu_path.is_file():
        menu = load_json(menu_path, errors)
        if isinstance(menu, dict):
            header_budgets = {
                "header.items": 36,    # 40px minus 2px margin each side
                "header.actions": 36,  # 40px minus 2px margin each side
                "pendants": 39,        # 40px minus 1px left margin
                "crystals": 39,        # 40px minus 1px left margin
                "equipment": 47,       # 32px minus 1px left margin
                "dungeon": 55,         # 56px minus 1px left margin
            }
            for k, max_px in header_budgets.items():
                if k in menu:
                    w1 = measure_strip(menu[k], HEADER5_W, gap=1)
                    w0 = measure_strip(menu[k], HEADER5_W, gap=0)
                    if w0 > max_px:
                        errors.append(f"menu.json[{k}]: '{menu[k]}' is {w0}px even at gap=0 (max {max_px}px)")
                    elif w1 > max_px:
                        warnings.append(f"menu.json[{k}]: '{menu[k]}' is {w1}px at gap=1 (will tighten to gap=0={w0}px)")

            if "hud.life" in menu:
                w = measure_hud6(menu["hud.life"], extra_gap=0)
                if w > 32:
                    errors.append(f"menu.json[hud.life]: '{menu['hud.life']}' is {w}px (max 32px)")

            ability_budgets = {
                "ability.lift1": 48, "ability.lift2": 48, "ability.lift3": 48,
                "ability.read": 31, "ability.talk": 37,
                "ability.pull": 48, "ability.run": 31, "ability.swim": 37,
            }
            for k, max_px in ability_budgets.items():
                if k in menu:
                    w = measure_strip(menu[k], COMPACT6_W, gap=1)
                    if w > max_px:
                        warnings.append(f"menu.json[{k}]: '{menu[k]}' is {w}px (column budget {max_px}px)")

    # 3. dialogue.json
    dlg_path = pack / "dialogue.json"
    tpl_data = None
    if args.template:
        tpl_path = pathlib.Path(args.template)
        if tpl_path.is_file():
            tpl_data = load_json(tpl_path, errors)
        else:
            warnings.append(f"Template not found: {tpl_path}")

    if dlg_path.is_file():
        dlg = load_json(dlg_path, errors)
        if isinstance(dlg, dict):
            checked = 0
            manual = 0
            max_line = 0
            for k, v in dlg.items():
                if k.startswith("_"):
                    continue
                if not isinstance(v, str):
                    errors.append(f"dialogue.json[{k}]: value must be a string")
                    continue
                checked += 1
                if v.count("[") != v.count("]") or v.count("{") != v.count("}"):
                    errors.append(f"dialogue.json[{k}]: unbalanced brackets or braces")
                if LINE_BREAK_RE.search(v):
                    manual += 1
                    for idx, seg in enumerate(LINE_BREAK_RE.split(v), 1):
                        l6 = visible_len(seg, btn_len=6)
                        if l6 > max_line:
                            max_line = l6
                        if l6 > 30:
                            errors.append(
                                f"dialogue.json[{k}] line {idx}: {l6} visible chars > 30 ({seg!r})"
                            )
                if isinstance(tpl_data, dict):
                    if k not in tpl_data:
                        warnings.append(f"dialogue.json[{k}]: key not found in dialogue.template.json")
                    else:
                        orig_tags = sorted(CRITICAL_TAGS_RE.findall(tpl_data[k]))
                        new_tags = sorted(CRITICAL_TAGS_RE.findall(v))
                        if orig_tags != new_tags:
                            warnings.append(
                                f"dialogue.json[{k}]: control tag mismatch (template={orig_tags}, translated={new_tags})"
                            )
            print(f"Dialogues checked: {checked} ({manual} manual-layout, max visible line={max_line} chars)")

    # 4. font.json
    font_path = pack / "font.json"
    if font_path.is_file():
        font = load_json(font_path, errors)
        if isinstance(font, dict) and isinstance(font.get("glyphs"), dict):
            for ch, entry in font["glyphs"].items():
                rows = entry.get("rows", []) if isinstance(entry, dict) else []
                width = entry.get("width", 6) if isinstance(entry, dict) else 0
                if len(rows) != 16:
                    errors.append(f"font.json[{ch!r}]: must have exactly 16 rows (got {len(rows)})")
                if not isinstance(width, int) or not (1 <= width <= 8):
                    errors.append(f"font.json[{ch!r}]: width must be integer 1..8 (got {width!r})")
                for r_i, row in enumerate(rows):
                    if not isinstance(row, str) or len(row) != 8:
                        errors.append(f"font.json[{ch!r}] row {r_i}: must be 8 chars long")

    if warnings:
        print(f"\nWarnings ({len(warnings)}):")
        for w in warnings:
            print(f"  [WARN] {w}")

    if errors:
        print(f"\nFAILED with {len(errors)} error(s):")
        for e in errors:
            print(f"  [ERR]  {e}")
        return 1

    print("\nVALIDATION PASSED.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
