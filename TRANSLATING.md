# Contributing a Translation to Multi-Language Localization

You do **not** need to know C#, install .NET, edit images, or patch any ROM to translate the game into your language. Everything is driven by plain-text JSON files inside `Languages/`.

> **Important — Menus & Glyphs vs. Dialogue Packs:**
> - **Accepted via Pull Request in this repository:** `manifest.json`, `menu.json` (File Select, Start menu, abilities, item names, HUD `LIFE`), `font.json` (custom 8×16 dialogue glyphs), and optional Start-menu ASCII alphabets for non-Latin scripts.
> - **Distributed separately (NOT in this repository or the Triforge catalogue):** Game dialogue scripts (`dialogue.json`) belong to Nintendo and are not hosted in the official catalogue. You can still export `dialogue.template.json` directly from your own ROM in-game, translate it freely, and share or install your `dialogue.json` (or `.zip` pack) separately inside `Languages/`!

> **Translation Credit for Contributors:** Every community contributor who adds menu translations or custom glyphs is credited in the **mod description** (Triforge catalogue & `README.md`), in `CREDITS.txt` (bundled inside the `.tfmod`), and in their language pack's `manifest.json`.

---

## 1. Quick Start (Plain Text Only)

1. Copy `Languages/es-419/` or `Languages/en/` to `Languages/<code>/` using standard BCP 47 codes matching Triforge's launcher (for example `Languages/es/`, `Languages/pt-br/`, `Languages/fr/`, `Languages/it/`, `Languages/de/`).
2. Edit `Languages/<code>/manifest.json` with your language's `code`, `name`, `nativeName`, and your `author` name/handle.
3. Export the complete list of original game dialogues from inside Triforge:
   - Open Triforge with `Multi-Language Localization` enabled.
   - Go to **Options > Mods > Game Language** (*Opciones > Mods > Idioma del juego*).
   - Click **Export JSON template**.
   - This creates a complete starter pack in `Languages/_template/`: `manifest.template.json`, `dialogue.template.json` (all 397 game dialogue keys), `menu.template.json` (all 60 Start-menu, HUD, and File Select labels), and `font.template.json`.
4. Translate `menu.json` (and optionally `font.json`) for a repository Pull Request — or also translate `dialogue.json` locally (or package it as a `.zip` in `Languages/`) for personal use or external community sharing.
5. Click **Reload language packs** in **Options > Mods > Game Language** (no restart needed!) and select your new language.

---

## 2. Dynamic Control Tokens & Dialogue Control Codes (`dialogue.json`)

### Dynamic button tokens (`{btn:...}`)
Never hardcode SNES button letters (like "press X") in `dialogue.json`. Use semantic tokens instead — if **[Dynamic Controller Prompts](https://github.com/ItsH3x/DynamicControllerPrompts)** is installed, they resolve live to the player's keyboard or controller bindings (Xbox, PlayStation, Nintendo); if standalone, they fall back cleanly to classic SNES buttons:

| Token (EN / ES) | In-game action | Classic SNES fallback |
|---|---|---|
| `{btn:Action}` / `{btn:Accion}` | Talk, open chests, lift, dash | `A` |
| `{btn:Sword}` / `{btn:Espada}` | Sword, spin attack, dive | `B` |
| `{btn:Map}` / `{btn:Mapa}` | World / dungeon map | `X` |
| `{btn:Item}` / `{btn:Objeto}` | Use equipped item | `Y` |
| `{btn:Start}` / `{btn:Inventario}` | Item menu | `Start` |
| `{btn:Select}` / `{btn:Guardar}` | Save / options | `Select` |
| `{btn:Pause}` / `{btn:Pausa}` | Triforge pause menu | `Start` |
| `{btn:L}` / `{btn:R}` | L / R buttons | `L` / `R` |

### Native SNES dialogue control codes
Always preserve functional control codes that appear in `dialogue.template.json`:
- `[Name]` — Player name (counts as up to 6 visible characters).
- `[Choose]`, `[Choose2]`, `[Choose3]`, `[Selchg]`, `[Item]` — Interactive choices and item prompts.
- `[Number 00]`..`[Number 03]` — Dynamic numbers (prices, times, bomb/arrow counts).
- `[Sound 45]`, `[Window 02]`, `[Speed 03]`, `[Position 01]`, `[NextPic]`, `[1HeartL]`..`[4HeartR]` — Audio, telepathy windows, cutscene timing, and icons.
- `[2]`, `[3]`, `[Scroll]`, `[Waitkey]` — Manual line breaks and pauses.
  - **Auto-wrapping tip:** If a dialogue has **no** `[1]`/`[2]`/`[3]`/`[Scroll]` tags, Triforge wraps lines automatically. If you do use manual breaks, keep every visible line **≤ 30 characters** (counting `[Name]` as 6); `DialogueLayoutHelper` also acts as an automatic safety net at load time so text never overlaps.

---

## 3. Start Menu & HUD Width Budgets (`menu.json`)

The mod renders every string in `menu.json` directly into crisp native SNES tiles (no PNG editing needed). All Latin accents and ligatures (`Á`, `Ç`, `Ñ`, `Ã`, `Õ`, `Ü`, `ß`, `Œ`, `Æ`, `Ł`, `Ø`, `Đ`, etc.) are normalized automatically for all Latin-alphabet languages.

Keep headers within their tile strip budgets (abbreviate long headers if needed, just like `OBJ. MAZMORRA` in Spanish):

| Key in `menu.json` | Max width | Recommended length | Notes |
|---|---|---|---|
| `hud.life` | 32 px | 4–7 letters | Centered between the original long `—` dashes above the hearts (`LIFE`, `SALUD`, `VIDA`, `VIE`, `LEBEN`). |
| `header.items` | 36 px | ≤ 8–9 letters | Top-left box border (`ITEM`, `OBJETOS`). |
| `header.actions` | 36 px | ≤ 8–9 letters | Bottom-left box border (`DO`, `ACCIONES`). |
| `pendants` / `crystals` | 39 px | ≤ 9 letters | Progress box header (`COLGANTES`, `CRISTALES`). |
| `equipment` | 47 px | ≤ 11 letters | Bottom-right box header (`EQUIPO`, `EQUIPMENT`, `EQUIPAMENTO`). |
| `dungeon` | 55 px | ≤ 13 letters | Dungeon items header (`OBJ. MAZMORRA`). |
| `ability.*` | Col 1: 48 px, Col 2: 31 px, Col 3: 37 px | Short verbs | `lift1/2/3` & `pull` in col 1; `read` & `run` in col 2; `talk` & `swim` in col 3. |
| `item.*` | 64 px × 2 rows | 1–2 words | Automatically uses Nintendo's wide menu font (1 or 2 lines) when it fits, and falls back to the compact font otherwise. You may insert `|` to force a line break (e.g. `"ARCO Y|FLECHAS"`). |
| `fileselect.*` | 3–24 chars (8×16 native tiles) | Natural short labels | File Select, Copy, Erase & Register Name screens (`title`, `copy`, `erase`, `options`, `quit`, `register`, `end`, `copyWhich`, `copyToWhich`, `copyOk`, `eraseLine1`, `eraseLine2`, `eraseConfirm`). Supports `¿` and `¡` natively via SNES tile flip. |

---

## 4. Creating Custom Dialogue Glyphs (`font.json`)

### What you already get for free
- Triforge natively provides accented Latin characters (`á`, `é`, `í`, `ó`, `ú`, `ü`, `ñ`, `Ñ`, etc.).
- `FontGlyphLoader` automatically generates pixel-perfect `¡` and `¿` by rotating the game's native `!` and `?`.

### How to add any extra character (with automatic 1px outline!)
If your language needs characters missing from the game's dialogue font (for example `ç`, `ß`, `ł`, `ą`, `š`, Cyrillic, Greek, etc.), add them to `Languages/<code>/font.json` as **8 columns × 16 rows** of plain ASCII text:

- `.` → transparent
- `#` → letter stroke (fill)
- `o` → outline *(optional!)*
- `s` → shade *(optional!)*
- `width` → horizontal advance in pixels (`1` to `8`, typically letter width + 1–2 px)

**Time-saving shortcut:** If you draw **only `.` and `#`** (no `o` or `s`), `FontGlyphLoader` **automatically adds a 1 px outline around every `#` pixel** matching the exact palette of the game's font! You only need `o` / `s` if you want hand-tuned shading.

#### Copy-paste example (`ç` and `ß` in `font.json`)
```json
{
  "glyphs": {
    "ç": {
      "width": 6,
      "rows": [
        "........",
        "........",
        "........",
        "........",
        "........",
        "........",
        "..###...",
        ".#...#..",
        ".#......",
        ".#......",
        ".#...#..",
        "..###...",
        "...#....",
        "..##....",
        "........",
        "........"
      ]
    },
    "ß": {
      "width": 7,
      "rows": [
        "........",
        "........",
        "........",
        "..###...",
        ".#...#..",
        ".#...#..",
        ".#..#...",
        ".#...#..",
        ".#...#..",
        ".#...#..",
        ".#..#...",
        ".#......",
        "........",
        "........",
        "........",
        "........"
      ]
    }
  }
}
```

> **Baseline tip:** Uppercase letters typically occupy rows `3..11`, lowercase letters rows `6..11`, and descenders (`g`, `p`, `q`, `y`, `ç`) rows `12..14`. Leave row `0` and column `0`/`7` clear when using auto-outline so the 1 px outline has room without clipping.

---

## 5. Non-Latin Scripts in the Start Menu & HUD (Separate Track)

- **Dialogues (`dialogue.json` + `font.json`):** Already support **any script** (Cyrillic, Greek, etc.) today without touching C#.
- **Start menu & HUD (`menu.json`):** Currently support all Latin-alphabet languages out of the box. Support for non-Latin scripts in the 2bpp Start menu & HUD is tracked as a separate community milestone.
- **Want to help add your alphabet?** You don't need to write C#! Open a GitHub Issue or Pull Request with plain-text ASCII bitmaps for your alphabet in these sizes (`.` empty, `#` white stroke), and we will wire them right in and credit you:
  - **Headers (`FontHeader5`):** 5 rows tall × 3–5 columns wide
  - **Compact items & abilities (`FontCompact6`):** 6 rows tall × 3–5 columns wide
  - **Wide items (`FontWide6`, optional):** 6 rows tall × 5–7 columns wide
  - **HUD Life banner (`FontHud6`, optional):** 6 rows tall × 3–5 columns wide (only the letters needed for your `hud.life` word!)

---

## 6. Validate Your Pack & Open a Pull Request

Before submitting a PR, run the included validator script:

```bash
python3 scripts/validate_language.py Languages/<code>
```

To also verify control codes against your exported `dialogue.template.json`:

```bash
python3 scripts/validate_language.py Languages/<code> --template path/to/dialogue.template.json
```

### Pull Request Checklist
- `python3 scripts/validate_language.py Languages/<code>` passes with 0 errors.
- Tested in-game (Start menu, HUD `LIFE` banner, and sample dialogues).
- Include the **name or GitHub handle** you want credited for your translation in the mod description, `CREDITS.txt`, and your language pack's `manifest.json`.
