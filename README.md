# Multi-Language Localization

Flexible **language-pack framework** and menu/HUD/font localization tool for **[Triforge](https://github.com/Lejiww/Triforge)** (*The Legend of Zelda: A Link to the Past*).

Designed with two goals:
1. Provide a **flexible, no-ROM-patching language-pack engine** (supporting folders and drop-in `.zip` archives, live reloading, custom 8×16 glyphs, and one-click JSON template export directly from your own ROM).
2. Ship with **Latin American Spanish (`es-419`)** and **modern English (`en`)** menus, File Select, HUD (`— SALUD —` / `— LIFE —`), and glyph support matching Triforge's official locale codes — and welcome **community Pull Requests for additional language menus (`menu.json`) and custom glyphs (`font.json`)**.

> **Catalogue & Dialogue Policy:** To respect Nintendo's copyright and Triforge's official catalogue rules, **no game dialogue scripts (`dialogue.json`) are included in this repository or `.tfmod` package**. Players can export `dialogue.template.json` from their own ROM or drop external dialogue packs (`.zip` or `dialogue.json`) into `Languages/` and reload in-game. Triforge's launcher UI and HD world map use official `.po` files. Interoperates cleanly with **[Dynamic Controller Prompts](https://github.com/ItsH3x/DynamicControllerPrompts)**.

---

## Features

- **Drop-in language packs (folders or `.zip`):** Drop any `Languages/<code>/` folder or `.zip` archive into `Languages/` and click **Reload language packs** in-game — no manual extraction and no restart required. Packs sharing the same language code (e.g., adding an external `dialogue.json` on top of bundled Latin American Spanish menus) merge automatically.
- **No ROM byte limits:** Loads external `dialogue.json` files directly into memory via `Game.Texts`, with an automatic line-wrapping safety net (`DialogueLayoutHelper`) so manual-layout dialogues never overflow or overlap.
- **Dynamic control tokens (`{btn:...}`):** Interoperates live with **[Dynamic Controller Prompts](https://github.com/ItsH3x/DynamicControllerPrompts)** for keyboard, Xbox, PlayStation, and Nintendo prompts — and falls back cleanly to classic SNES buttons (`A`, `B`, `X`, `Y`, `Start`, `Select`) when used standalone.
- **Authentic SNES File Select, Start menu & HUD (`menu.json`):** Translates the File Select, Copy, Erase, and Register Name screens (`ELEGIR PARTIDA`, `COPIAR PARTIDA`, `BORRAR PARTIDA`, `OPCIONES`, `ESCRIBE TU NOMBRE`, `FIN`, with native hardware-flipped `¿` and `¡`), Start-menu headers (`OBJETOS`, `ACCIONES`, `COLGANTES`, `CRISTALES`, `EQUIPO`, `OBJ. MAZMORRA`), all 6 ability verbs, 30+ item/bottle names (using Nintendo's wide menu font whenever it fits, with automatic compact fallback), and the gameplay HUD `— SALUD —` banner with full original long dashes — all rendered natively in 2bpp (xBRZ and CRT friendly, zero overlays).
- **Custom pixel-art glyphs (`font.json`):** Auto-generates native `¡` and `¿` from `!` and `?`, and lets any language define custom `8×16` dialogue glyphs in plain ASCII (with automatic 1 px outlining).
- **Built-in translation tools (bilingual EN / ES-419):** Automatically matches the Triforge launcher language (Latin American Spanish for any Spanish launcher, English otherwise) and includes **Export JSON template**, **Open Languages folder**, **Reload language packs**, and live loaded-pack status.

---

## Community Contributions (Menus & Glyphs) & Credits

**We welcome community Pull Requests for menu translations and custom glyphs!** Right now the mod ships with **Latin American Spanish (`es-419`)** and **modern English (`en`)** menus/HUD/glyphs (matching Triforge's official locale codes), and this repository is open to PRs for additional languages:

- **What goes in this repository (via GitHub PR):** `manifest.json`, `menu.json` (File Select, Start menu, abilities, item names, HUD `LIFE`), and `font.json` (custom 8×16 dialogue glyphs), plus optional ASCII Start-menu alphabets for non-Latin scripts.
- **What stays separate:** Game dialogue scripts (`dialogue.json`) are **not** hosted in this repository or the official Triforge catalogue; players generate their own via **Export JSON template** or distribute/install dialogue packs separately as `.zip` archives in `Languages/`.
- **Translation Credit:** Every community contributor who adds menu translations or custom glyphs receives translation credit in the **mod description**, in [CREDITS.txt](CREDITS.txt) (bundled in the `.tfmod`), and in their language pack's `manifest.json`.

See **[TRANSLATING.md](TRANSLATING.md)** for the full step-by-step guide, custom glyph instructions, and validation tool (`scripts/validate_language.py`).

---

## Project Structure

```text
MultiLanguageLocalization/
├── TriforgeLocalization.csproj     # .NET 9 project (targets Triforge.Api)
├── src/
│   ├── LocalizationMod.cs          # Mod entry point, bilingual ModMenu, and fallback {btn:...}
│   ├── LanguagePack.cs             # JSON loader and Languages/<code>/ auto-discovery
│   ├── DialogueLayoutHelper.cs     # Safe SNES line-wrapping safeguard (<= 29 visible chars)
│   ├── StartMenuTranslator.cs      # Native 2bpp Start menu & HUD LIFE banner renderer
│   ├── FileSelectTranslator.cs     # Native File Select / Copy / Erase / Name screen translator
│   ├── FontGlyphLoader.cs          # Custom 8x16 ASCII glyph loader & auto ¡/¿ generator
│   └── TemplateExporter.cs         # In-game JSON starter pack exporter
├── Languages/
│   ├── es-419/                     # Latin American Spanish menus, HUD & glyphs (no dialogue.json)
│   │   ├── manifest.json           # Language metadata
│   │   ├── menu.json               # Start menu, HUD LIFE & File Select labels
│   │   └── font.json               # Optional custom dialogue glyphs
│   └── en/                         # Unified modern English menus, HUD & glyphs (no dialogue.json)
├── scripts/
│   ├── pack_tfmod.py               # Builds MultiLanguageLocalization-<version>.tfmod
│   └── validate_language.py        # Automated language-pack validator
├── art/                            # Original HTML/CSS/SVG sources for icon & banner
├── package/                        # Rendered icon.png (512x512) & banner.png (1120x320)
├── TRANSLATING.md                  # Detailed guide for translators & custom glyphs
├── GLOSSARY.md                     # Canonical Zelda glossary & style guide (ES-419)
├── CREDITS.txt                     # Open-source font & translation credits
└── LICENSE                         # MIT License
```

---

## Building & Installing

Requires **.NET 9 SDK** and a local installation of Triforge:

```bash
dotnet build -c Release
```

If Triforge is installed in a custom directory (Windows/macOS/non-Flatpak Linux), pass `-p:TriforgeLibDir`:

```bash
dotnet build -c Release -p:TriforgeLibDir=/path/to/Triforge
```

Copy `TriforgeLocalization.dll`, `mod.json`, `CREDITS.txt`, `LICENSE`, `package/`, and the `Languages/` folder into `Mods/MultiLanguageLocalization/` inside your Triforge profile (or install the packaged `MultiLanguageLocalization-1.0.0.tfmod`).

## License & Credits

Code and original artwork are released under the MIT License. See [CREDITS.txt](CREDITS.txt) for open-source font attributions (SIL OFL 1.1) and translation contributor credits.
