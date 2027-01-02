## Menu / Glyph Language Contribution

> **Reminder:** Game dialogue scripts (`dialogue.json`) are **not** hosted in this repository or the Triforge catalogue. Please submit only `manifest.json`, `menu.json`, `font.json`, or Start-menu ASCII alphabet bitmaps here, and distribute dialogue packs separately as `.zip` archives.

- **Language code & name:** *(e.g. `pt-br` — Portuguese (Brazil), `fr` — French, `de` — German)*
- **Translation credit name / GitHub handle:** *(How you want to be credited in the mod description, `CREDITS.txt`, and your pack's `manifest.json`)*
- **Scope:**
  - [ ] New language menu pack (`Languages/<code>/manifest.json` + `menu.json`)
  - [ ] Improvement / fix to an existing language menu pack
  - [ ] Custom 8×16 dialogue glyphs (`font.json`) or Start-menu ASCII alphabet bitmaps

## Checklist

- [ ] No `dialogue.json` or copyrighted ROM data included.
- [ ] Only modified/added files under `Languages/<code>/` (no unrelated code changes unless agreed in an issue).
- [ ] Ran `python3 scripts/validate_language.py Languages/<code>` with **0 errors**.
- [ ] Tested in-game in Triforge (File Select, Start menu, HUD `LIFE` banner, and custom glyphs if any).
- [ ] All translations and custom glyphs are original work.

## Notes for the reviewer
*(Optional: any abbreviations used to fit Start-menu headers or custom glyph notes.)*
