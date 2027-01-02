#!/usr/bin/env python3
"""Builds MultiLanguageLocalization-<version>.tfmod matching the official Triforge catalogue format (format 1)."""
import datetime
import hashlib
import json
import os
import sys
import zipfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MOD_ID = "MultiLanguageLocalization"
MOD_NAME = "Multi-Language Localization"
VERSION = "1.0.0"
AUTHOR = "ItsH3x"
WEBSITE = "https://github.com/ItsH3x/MultiLanguageLocalization"
API_VERSION = "14.19"
LICENSE = "MIT"
TAGS = ["localization", "translation", "language", "spanish", "es", "ui", "dialogue", "community"]

DESCRIPTION = (
    "Language-pack framework and menu/HUD/font localization tool for Triforge "
    "(The Legend of Zelda: A Link to the Past). Ships with Latin American Spanish [es-419] and "
    "modern English [en] menus, File Select, HUD, and custom glyph support — and lets players load "
    "external dialogue packs (folders or .zip archives) or export plain-text JSON templates straight from their own ROM.\n\n"
    "INCLUDED: MENUS, FILE SELECT, HUD & GLYPHS ([es-419] & [en])\n"
    "- Native File Select, Copy, Erase, and Register Name screens (ELEGIR PARTIDA / SELECT FILE, "
    "COPIAR PARTIDA / COPY FILE, BORRAR PARTIDA / ERASE FILE, OPCIONES / OPTIONS, ESCRIBE TU NOMBRE / ENTER YOUR NAME) "
    "with hardware-flipped ¿ and ¡.\n"
    "- Authentic 2bpp Start menu (OBJETOS/ACCIONES & ITEMS/ACTIONS, all 6 ability verbs, 30+ canonical item/bottle names "
    "using Nintendo's wide menu font with automatic compact fallback) and gameplay HUD (— SALUD — / — LIFE —) "
    "preserving full original long dashes (xBRZ and CRT friendly, zero overlays).\n"
    "- Auto-generated ¡ / ¿ dialogue glyphs and custom 8x16 font.json glyphs with automatic 1px outlining.\n"
    "- Live {btn:...} control token interop with Dynamic Controller Prompts (keyboard, PlayStation, Xbox, Nintendo) "
    "and classic SNES fallback standalone.\n\n"
    "FLEXIBLE LANGUAGE PACK ENGINE (NO ROM PATCHING)\n"
    "- Follows Triforge's official locale codes (es-419 for Latin American Spanish, en for English, etc.).\n"
    "- Drop any language pack folder or .zip archive directly into Languages/ and click Reload language packs "
    "to apply it immediately without restarting Triforge (packs sharing a language code merge cleanly).\n"
    "- One-click Export JSON template extracts starter manifest, menu, font, and dialogue templates from your own ROM, "
    "plus an Open Languages folder button.\n"
    "- Automatic line-wrapping safety net so manual-layout dialogue packs never overflow the 32-column SNES box.\n"
    "- Bilingual in-game mod menu (English and Latin American Spanish).\n\n"
    "COMMUNITY CONTRIBUTIONS & DIALOGUE POLICY\n"
    "- No copyrighted game dialogues (dialogue.json) are included in this catalogue package. "
    "Players add their own or community-shared dialogue packs separately in Languages/.\n"
    "- Community Pull Requests are welcome on GitHub for new language menus (menu.json), custom dialogue glyphs "
    "(font.json), and non-Latin Start-menu alphabets — contributors receive translation credit in this description, "
    "in CREDITS.txt, and in their pack's manifest.json.\n"
    "- Menu & glyph credits: Spanish (Latin America) [es-419] & English [en] by ItsH3x."
)

CHANGES = (
    "1.0.0: Initial catalogue release — language-pack framework with drop-in .zip & folder loading, "
    "smart pack merging, live Reload language packs & Open Languages folder buttons, one-click JSON "
    "template exporter, Latin American Spanish [es-419] & modern English [en] File Select / Start menu / "
    "HUD & auto ¡/¿ glyphs, Dynamic Controller Prompts interop, and automatic English/Spanish in-game menu "
    "(no game dialogue scripts bundled)."
)

BASE_FILES = [
    ("TriforgeLocalization.dll", "bin/Release/TriforgeLocalization.dll"),
    ("TriforgeLocalization.pdb", "bin/Release/TriforgeLocalization.pdb"),
    ("CREDITS.txt", "CREDITS.txt"),
    ("LICENSE", "LICENSE"),
    ("package/icon.png", "package/icon.png"),
    ("package/banner.png", "package/banner.png"),
]


def sha256_bytes(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def collect_language_files() -> list[tuple[str, str]]:
    langs_root = os.path.join(ROOT, "Languages")
    collected = []
    if not os.path.isdir(langs_root):
        return collected
    for dirpath, dirnames, filenames in os.walk(langs_root):
        dirnames[:] = sorted(d for d in dirnames if not d.startswith("_") and not d.startswith("."))
        for fname in sorted(filenames):
            if fname.startswith(".") or fname.lower() == "dialogue.json":
                continue
            full = os.path.join(dirpath, fname)
            rel = os.path.relpath(full, ROOT).replace(os.sep, "/")
            collected.append((rel, rel))
    return collected


def main() -> int:
    entries = list(BASE_FILES) + collect_language_files()

    screenshots_dir = os.path.join(ROOT, "package", "screenshots")
    screenshots = []
    if os.path.isdir(screenshots_dir):
        for fname in sorted(os.listdir(screenshots_dir)):
            if fname.lower().endswith((".png", ".jpg", ".jpeg", ".webp", ".gif")):
                arc = f"package/screenshots/{fname}"
                entries.append((arc, arc))
                screenshots.append(arc)

    file_hashes = {}
    file_data = {}
    for arc, rel in entries:
        full = os.path.join(ROOT, rel)
        if not os.path.isfile(full):
            print(f"ERROR: Missing required file: {full}", file=sys.stderr)
            return 1
        with open(full, "rb") as f:
            raw = f.read()
        file_hashes[arc] = sha256_bytes(raw)
        file_data[arc] = raw

    manifest = {
        "format": 1,
        "id": MOD_ID,
        "name": MOD_NAME,
        "version": VERSION,
        "author": AUTHOR,
        "description": DESCRIPTION,
        "website": WEBSITE,
        "api": API_VERSION,
        "dependencies": [],
        "entry": "TriforgeLocalization.dll",
        "icon": "package/icon.png",
        "banner": "package/banner.png",
        "screenshots": screenshots,
        "tags": TAGS,
        "license": LICENSE,
        "changes": CHANGES,
        "files": file_hashes,
        "built": {
            "date": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
            "gameApi": API_VERSION,
            "optimized": True,
        },
    }

    out_path = os.path.join(ROOT, f"{MOD_ID}-{VERSION}.tfmod")
    with zipfile.ZipFile(out_path, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
        zf.writestr("mod.json", json.dumps(manifest, indent=2, ensure_ascii=False) + "\n")
        for arc, _ in entries:
            zf.writestr(arc, file_data[arc])

    size = os.path.getsize(out_path)
    with open(out_path, "rb") as f:
        pkg_hash = sha256_bytes(f.read())
    print(f"Built {out_path} ({size} bytes, {len(entries) + 1} files, SHA-256: {pkg_hash})")
    return 0


if __name__ == "__main__":
    sys.exit(main())
