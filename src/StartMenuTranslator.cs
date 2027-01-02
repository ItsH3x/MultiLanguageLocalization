using System.Globalization;
using System.Reflection;
using System.Text;
using Triforge.Api;

namespace TriforgeLocalization;

/// <summary>
/// 100% authentic SNES 2bpp VRAM Start menu translator replicating Nintendo's original 3-tier typography:
/// 1. 5px-tall left-aligned proportional header font (OBJETOS, ACCIONES, COLGANTES, CRISTALES, EQUIPO, MAZMORRA).
/// 2. 6px-tall single-line proportional font (all 30+ item/bottle names on 1 row like BOW &amp; ARROWS, plus full
///    Spanish verbs LEVANTAR.2 / LEER / HABLAR / JALAR / CORRER / NADAR across 6x5 collision-free VRAM tiles).
/// 3. Authentic 6x16 vertical-pillar button sprites (copies Nintendo's literal 0xF0..0xF2 VRAM tiles for X/Y/A,
///    and renders matching 2px-pillar beveled glyphs for every other key/button).
/// Zero overlays — every single pixel lives in ZeldaRtl.Env.vram and passes through xBRZ / CRT filters.
/// </summary>
public sealed class StartMenuTranslator
{
    // Verified collision-free BG3 text tile allocations (button tiles 0x008..0x00F and 0x0F0..0x0F2 belong to Dynamic Controller Prompts)
    private static readonly ushort[] ItemLine2Tiles    = { 0x000, 0x001, 0x002, 0x003, 0x004, 0x005, 0x006, 0x007 }; // 64 px
    private static readonly ushort[] ItemLine1Tiles    = { 0x170, 0x171, 0x172, 0x173, 0x174, 0x175, 0x176, 0x177 }; // 64 px
    private static readonly ushort[] ObjetosBorderTiles  = { 0x010, 0x011, 0x012, 0x013, 0x018 }; // 40 px (with symmetric padding + trailing border bar)
    private static readonly ushort[] AccionesBorderTiles = { 0x014, 0x015, 0x016, 0x017, 0x03F }; // 40 px (with trailing border bar)
    private static readonly ushort[] PendantsTiles       = { 0x121, 0x122, 0x123, 0x124, 0x13F }; // 40 px
    private static readonly ushort[] CrystalsTiles       = { 0x12F, 0x134, 0x135, 0x136, 0x137 }; // 40 px
    private static readonly ushort[] EquipmentTiles      = { 0x079, 0x07A, 0x07B, 0x07C, 0x07D, 0x07E }; // 48 px (full Nintendo EQUIPMENT strip)
    private static readonly ushort[] DungeonTiles        = { 0x069, 0x06A, 0x06B, 0x06C, 0x06D, 0x06E, 0x06F }; // 56 px
    private static readonly ushort[] LifeBannerTiles     = { 0x028, 0x02E, 0x04B, 0x04F }; // 32 px (verified collision-free Menu2 blank tiles, never touches boots or Menu3)

    private static readonly ushort[] AbilityRow1Tiles =
    {
        0x019, 0x01A, 0x01B, 0x01C, 0x01D,
        0x01E, 0x01F, 0x020, 0x021, 0x022,
        0x023, 0x024, 0x025, 0x026, 0x027,
    }; // 15 tiles = 120 px

    private static readonly ushort[] AbilityRow2Tiles =
    {
        0x02D, 0x02F, 0x030, 0x031, 0x032,
        0x16B, 0x16C, 0x16E, 0x16F, 0x178,
        0x179, 0x17A, 0x17B, 0x17C, 0x17D,
    }; // 15 tiles = 120 px

    private readonly Dictionary<string, byte[]> _originalTables = new(StringComparer.Ordinal);
    private Dictionary<string, string> _labels;
    private bool _applied;
    private bool _vramBound;

    private Func<byte> _getMainMod;
    private Func<byte> _getMapState;
    private Func<byte> _getAbilityFlags;
    private Func<byte> _getGloves;
    private Func<byte> _getHudCurItem;
    private Func<byte> _getBottleIndex;
    private Func<byte> _getMushroom;
    private Func<byte> _getMirror;
    private Func<byte> _getFlute;
    private Func<byte> _getBow;
    private Func<byte> _getBoomerang;
    private Func<byte> _getPalaceIdx;
    private Func<byte[]> _getGRam;
    private Action<byte> _setNmiSub;
    private Action<byte> _setHudNmiFlag;
    private Func<ushort[]> _getVram;
    private MethodInfo _getCurBtnIdxMethod;
    private MethodInfo _getCurBtnPtrMethod;
    private MethodInfo _getItemByIdxMethod;
    private MethodInfo _hudRebuildMethod;

    public int Apply(Dictionary<string, string> labels, Action<string> log = null)
    {
        if (labels == null || labels.Count == 0)
        {
            Reset();
            return 0;
        }

        _labels = labels;
        var (tables, made) = GetVersionTables();
        if (tables == null)
        {
            log?.Invoke("StartMenuTranslator: could not access VersionTables.");
            return 0;
        }

        // 1. Border headers OBJETOS (5 tiles, default green palette 3) and ACCIONES (5 tiles, default red palette 1)
        SetTable(tables, made, "kHudItemLabel", WithPalette(ObjetosBorderTiles, 0x2C00));
        SetTable(tables, made, "kHudDoLabel",   WithPalette(AccionesBorderTiles, 0x2400));

        // 2. Equipment (4 tiles + 4 blank) and Dungeon Item (7 tiles + 1 blank) in palette 1 (0x2400)
        var equipDungeon = new ushort[16];
        Array.Fill(equipDungeon, (ushort)0x24F5);
        for (int i = 0; i < EquipmentTiles.Length; i++) equipDungeon[i] = (ushort)(0x2400 | EquipmentTiles[i]);
        for (int i = 0; i < DungeonTiles.Length; i++)   equipDungeon[8 + i] = (ushort)(0x2400 | DungeonTiles[i]);
        SetTable(tables, made, "kHudEquipmentDungeonItemText", equipDungeon);

        // 3. All item/bottle tables point to our dynamic 8x2 tile window (ItemLine1Tiles on top, ItemLine2Tiles on bottom)
        var dynamicItem16 = new ushort[16];
        for (int i = 0; i < 8; i++)
        {
            dynamicItem16[i]     = (ushort)(0x2400 | ItemLine1Tiles[i]);
            dynamicItem16[8 + i] = (ushort)(0x2400 | ItemLine2Tiles[i]);
        }

        SetTable(tables, made, "kHudItemText",        Repeat16(dynamicItem16, 20));
        SetTable(tables, made, "kHudBowItemText",     Repeat16(dynamicItem16, 3));
        SetTable(tables, made, "kHudBottlesItemText", Repeat16(dynamicItem16, 8));
        SetTable(tables, made, "kHudMushroomItemText", dynamicItem16);
        SetTable(tables, made, "kHudFluteItemText",   Repeat16(dynamicItem16, 2));
        SetTable(tables, made, "kHudMirrorItemText",  dynamicItem16);

        // 4. Clear default ability tables; we write the 15-tile full rows cleanly in UpdateVram with strict 1px letter spacing
        var abilityTable = new ushort[80];
        Array.Fill(abilityTable, (ushort)0x2CF5);
        SetTable(tables, made, "kHudAbilityText", abilityTable);

        var glovesTable = new ushort[20];
        Array.Fill(glovesTable, (ushort)0x2CF5);
        SetTable(tables, made, "kHudGlovesText", glovesTable);

        // 5. Gameplay HUD "— LIFE —" banner (classic HUD kHudTilemapRightPart, 12x5 = 60 words)
        // Keeps Nintendo's full 2-tile long dashes (0x288B 0x288F ... 0x688F 0x688B) centered over the 10-heart span.
        var hudRight = new ushort[60];
        Array.Fill(hudRight, (ushort)0x207F);
        hudRight[1] = 0x288B;
        hudRight[2] = 0x288F;
        for (int i = 0; i < LifeBannerTiles.Length; i++)
            hudRight[3 + i] = (ushort)(0x2400 | LifeBannerTiles[i]);
        hudRight[7] = 0x688F;
        hudRight[8] = 0x688B;
        SetTable(tables, made, "kHudTilemapRightPart", hudRight);

        _applied = true;
        TryRebuildHud();
        log?.Invoke("StartMenuTranslator: configured authentic SNES 3-tier VRAM typography.");
        return labels.Count;
    }

    /// <summary>
    /// Runs while the Start menu is opening/open (main_module_index == 0x0E).
    /// Writes all compact headers, abilities, single-line selected item name, and authentic pillar button glyphs
    /// directly into ZeldaRtl.Env.vram so even save-state loads never revert any tile.
    /// </summary>
    public void UpdateVram()
    {
        if (!_applied || _labels == null || !EnsureVramBound())
            return;

        byte mainMod = _getMainMod();
        var gRam = _getGRam();
        var vram = _getVram();
        if (gRam == null || vram == null || gRam.Length < 0xD000 || vram.Length < 0x7C00)
            return;

        // Gameplay HUD "— SALUD —" banner (runs during active gameplay, mainMod >= 6, covering both classic & extended HUD)
        if (mainMod >= 6)
            UpdateHudLifeBanner(gRam, vram);

        if (mainMod != 0x0E)
            return;

        // Cover normal Start menu (1..4) AND Bottle submenu (7..11)!
        byte state = _getMapState();
        if (state is < 1 or > 11 || state == 5 || state == 6)
            return;

        // 1. Compact 5px Nintendo-style headers (left-aligned, rows 1..5, strict gap=1!)
        RenderBorderHeaderWithLine(vram, ObjetosBorderTiles,  Get("header.items", "OBJETOS"), marginX: 2);
        RenderBorderHeaderWithLine(vram, AccionesBorderTiles, Get("header.actions", "ACCIONES"), marginX: 2);
        RenderStripToVram(vram, PendantsTiles,       Get("pendants", "COLGANTES"),     FontHeader5, startY: 1, align: -1, marginX: 1);
        RenderStripToVram(vram, CrystalsTiles,       Get("crystals", "CRISTALES"),     FontHeader5, startY: 1, align: -1, marginX: 1);
        RenderStripToVram(vram, EquipmentTiles,      Get("equipment", "EQUIPO"),       FontHeader5, startY: 1, align: -1, marginX: 1);
        RenderStripToVram(vram, DungeonTiles,        Get("dungeon", "OBJ. MAZMORRA"),  FontHeader5, startY: 1, align: -1, marginX: 1);

        // Write header tilemap entries directly into g_ram at Nintendo's exact x=3 alignment
        // (matching Hud_DrawYButtonItems and Hud_DrawAbilityBox with baseIdx=1), inheriting
        // the live border palette from (2, 5) and (2, 21) so external frame recolors stay intact.
        ushort objAttr = (ushort)(0x2000 | (ReadUvramTile(gRam, 2, 5) & 0x1C00));
        for (int i = 0; i < ObjetosBorderTiles.Length; i++)
            WriteUvramTile(gRam, 3 + i, 5, (ushort)(objAttr | ObjetosBorderTiles[i]));

        ushort accBorder = ReadUvramTile(gRam, 2, 21);
        ushort accAttr = (ushort)(0x2000 | (accBorder & 0x1C00));
        if ((accBorder & 0x03FF) == AccionesBorderTiles[0])
            WriteUvramTile(gRam, 2, 21, (ushort)(accAttr | 0x00F9));
        for (int i = 0; i < AccionesBorderTiles.Length; i++)
            WriteUvramTile(gRam, 3 + i, 21, (ushort)(accAttr | AccionesBorderTiles[i]));

        // Patch live BG3 VRAM tilemap (e.g. 0x6800) so border headers match the active frame
        // palette immediately with zero 1-frame palette residue when another mod recolors the box.
        PatchLiveBorderHeaderPalette(vram, y: 5, ObjetosBorderTiles);
        PatchLiveBorderHeaderPalette(vram, y: 21, AccionesBorderTiles);

        // Equipment and Dungeon headers occupy the bottom-right box where the Bottle submenu
        // expands/collapses (states 7..11); only stamp them during the normal Start menu (1..4).
        if (state is >= 1 and <= 4)
        {
            for (int i = 0; i < 8; i++)
            {
                ushort eqTile = i < EquipmentTiles.Length ? (ushort)(0x2400 | EquipmentTiles[i]) : (ushort)0x24F5;
                WriteUvramTile(gRam, 22 + i, 22, eqTile);
            }
            if (_getPalaceIdx != null && _getPalaceIdx() != 0xFF)
            {
                for (int i = 0; i < 8; i++)
                {
                    ushort dgTile = i < DungeonTiles.Length ? (ushort)(0x2400 | DungeonTiles[i]) : (ushort)0x24F5;
                    WriteUvramTile(gRam, 22 + i, 26, dgTile);
                }
            }
        }

        // 2. Full 120px ability rows with strict 1px letter spacing (zero letter-merging under xBRZ!)
        byte flags = _getAbilityFlags();
        byte gloves = _getGloves();
        string liftText = gloves switch
        {
            1 => Get("ability.lift2", "LEVANTAR.2"),
            2 => Get("ability.lift3", "LEVANTAR.3"),
            _ => Get("ability.lift1", "LEVANTAR")
        };

        RenderAbilityRowToVram(vram, AbilityRow1Tiles,
            (0,  (flags & 0x80) != 0 ? liftText : ""),
            (50, (flags & 0x40) != 0 ? Get("ability.read", "LEER") : ""),
            (83, (flags & 0x20) != 0 ? Get("ability.talk", "HABLAR") : ""));

        RenderAbilityRowToVram(vram, AbilityRow2Tiles,
            (0,  (flags & 0x08) != 0 ? Get("ability.pull", "JALAR") : ""),
            (50, (flags & 0x04) != 0 ? Get("ability.run",  "CORRER") : ""),
            (83, (flags & 0x02) != 0 ? Get("ability.swim", "NADAR") : ""));

        for (int i = 0; i < 15; i++)
        {
            WriteUvramTile(gRam, 4 + i, 23, (ushort)(0x2C00 | AbilityRow1Tiles[i]));
            WriteUvramTile(gRam, 4 + i, 25, (ushort)(0x2C00 | AbilityRow2Tiles[i]));
        }

        // 3. Selected Item Name — Nintendo wide font (LAMP / NOT ASSIGNED) when it fits, compact 6px fallback otherwise
        int btnIdx = GetCurrentBtnIndex();
        string itemKey = ResolveSelectedItemKey(gRam, btnIdx);
        string rawItemName = itemKey != null ? Get(itemKey, "") : "";
        RenderItemNameToVram(vram, rawItemName);
        if (itemKey != null)
        {
            for (int i = 0; i < 8; i++)
            {
                ushort topTile = (ushort)(0x2400 | ItemLine1Tiles[i]);
                ushort botTile = (ushort)(0x2400 | ItemLine2Tiles[i]);
                WriteUvramTile(gRam, 22 + i, 8, topTile);
                WriteUvramTile(gRam, 22 + i, 9, botTile);

                // Also stamp live BG3 tilemap so palette 1 (crisp white) is guaranteed on the current frame
                if (vram.Length >= 0x6C00)
                {
                    vram[0x6800 + 8 * 32 + (22 + i)] = topTile;
                    vram[0x6800 + 9 * 32 + (22 + i)] = botTile;
                }
            }
        }

        _setNmiSub(1);
        gRam[0x116] = 0x22;
    }

    public void Reset()
    {
        if (!_applied)
            return;

        var (tables, made) = GetVersionTables();
        if (tables != null)
        {
            foreach (var (key, orig) in _originalTables)
            {
                if (orig == null) tables.Remove(key);
                else tables[key] = orig;
            }
            made?.Clear();
        }
        _originalTables.Clear();
        _applied = false;
        RestoreAllMenuSheetsToVram();
        TryRebuildHud();
    }

    private void TryRebuildHud()
    {
        if (!EnsureVramBound() || _hudRebuildMethod == null)
            return;
        // Only rebuild HUD tilemap when a game is loaded (past title/file select, module >= 6)
        if (_getMainMod() < 6)
            return;
        try
        {
            _hudRebuildMethod.Invoke(null, null);
        }
        catch { }
    }

    private void RestoreAllMenuSheetsToVram()
    {
        if (!EnsureVramBound())
            return;

        var vram = _getVram();
        if (vram == null || vram.Length < 0x7C00)
            return;

        // Restore Menu1 completely and Menu2 EXCEPT 0x08..0x0F (reserved for Dynamic Controller Prompts button tiles)
        RestoreSheetToVram(vram, SpriteSheetId.Menu1, 0x7800, skipStart: -1, skipEnd: -1);
        RestoreSheetToVram(vram, SpriteSheetId.Menu2, 0x7000, skipStart: 0x08, skipEnd: 0x0F);
    }

    private static void RestoreMenu2RangeToVram(ushort[] vram, int firstTile, int lastTile)
    {
        var sheet = Game.Graphics.SpriteSheets[SpriteSheetId.Menu2];
        if (sheet == null)
            return;

        var px = sheet.OriginalIndexes;
        const int w = 128;
        for (int tileIdx = firstTile; tileIdx <= lastTile; tileIdx++)
        {
            int tx = (tileIdx & 0xF) * 8;
            int ty = (tileIdx >> 4) * 8;
            int dst = 0x7000 + tileIdx * 8;
            for (int row = 0; row < 8; row++)
            {
                int lo = 0, hi = 0;
                int py = ty + row;
                for (int col = 0; col < 8; col++)
                {
                    int val = px[py * w + (tx + col)] & 3;
                    int bit = 7 - col;
                    lo |= (val & 1) << bit;
                    hi |= ((val >> 1) & 1) << bit;
                }
                vram[dst + row] = (ushort)(lo | (hi << 8));
            }
        }
    }

    private static void RestoreSheetToVram(ushort[] vram, SpriteSheetId sheetId, int vramBase, int skipStart, int skipEnd)
    {
        var sheet = Game.Graphics.SpriteSheets[sheetId];
        if (sheet == null)
            return;

        var px = sheet.OriginalIndexes;
        const int w = 128;
        int tileRows = Math.Min(8, sheet.Height / 8);
        for (int ty = 0; ty < tileRows; ty++)
        {
            for (int tx = 0; tx < 16; tx++)
            {
                int tileIdx = ty * 16 + tx;
                if (tileIdx >= skipStart && tileIdx <= skipEnd)
                    continue;
                int dst = vramBase + tileIdx * 8;
                for (int row = 0; row < 8; row++)
                {
                    int lo = 0, hi = 0;
                    int py = ty * 8 + row;
                    for (int col = 0; col < 8; col++)
                    {
                        int val = px[py * w + (tx * 8 + col)] & 3;
                        int bit = 7 - col;
                        lo |= (val & 1) << bit;
                        hi |= ((val >> 1) & 1) << bit;
                    }
                    vram[dst + row] = (ushort)(lo | (hi << 8));
                }
            }
        }
    }

    // ---- Gameplay HUD "— LIFE —" banner renderer (authentic 6px transparent + drop-shadow font with full long dashes) ----

    private void UpdateHudLifeBanner(byte[] gRam, ushort[] vram)
    {
        // Self-heal Pegasus Boots tiles (0x029..0x02B) in case an older save-state captured them
        RestoreMenu2RangeToVram(vram, 0x29, 0x2B);

        string label = Get("hud.life", "SALUD");
        RenderHudLifeTilesToVram(vram, LifeBannerTiles, label);

        // Patch the live gameplay HUD tilemap buffer ($7EC700) whenever Hud_Update_HeartsExt or a save-state
        // wrote the vanilla 6-tile pattern [0x288B, 0x288F, 0x24AB, 0x24AC, 0x688F, 0x688B],
        // or migrate a save-state from an earlier build that still references [0x2428, 0x2429, 0x242A, 0x242B].
        const int hudBase = 0xC700;
        bool patched = false;
        for (int idx = 0; idx <= 128 - 4; idx++)
        {
            if (ReadRamWord(gRam, hudBase + idx * 2) == 0x2428 &&
                ReadRamWord(gRam, hudBase + (idx + 1) * 2) == 0x2429 &&
                ReadRamWord(gRam, hudBase + (idx + 2) * 2) == 0x242A &&
                ReadRamWord(gRam, hudBase + (idx + 3) * 2) == 0x242B)
            {
                for (int i = 0; i < LifeBannerTiles.Length; i++)
                    WriteRamWord(gRam, hudBase + (idx + i) * 2, (ushort)(0x2400 | LifeBannerTiles[i]));
                patched = true;
            }
        }
        for (int idx = 0; idx <= 128 - 6; idx++)
        {
            if (ReadRamWord(gRam, hudBase + idx * 2) != 0x288B ||
                ReadRamWord(gRam, hudBase + (idx + 1) * 2) != 0x288F ||
                ReadRamWord(gRam, hudBase + (idx + 2) * 2) != 0x24AB ||
                ReadRamWord(gRam, hudBase + (idx + 3) * 2) != 0x24AC ||
                ReadRamWord(gRam, hudBase + (idx + 4) * 2) != 0x688F ||
                ReadRamWord(gRam, hudBase + (idx + 5) * 2) != 0x688B)
                continue;

            int col = idx & 31;
            bool canExpandTo8 = col >= 1 && col + 6 < 32
                && ReadRamWord(gRam, hudBase + (idx - 1) * 2) == 0x207F
                && ReadRamWord(gRam, hudBase + (idx + 6) * 2) == 0x207F;

            if (canExpandTo8)
            {
                WriteRamWord(gRam, hudBase + (idx - 1) * 2, 0x288B);
                WriteRamWord(gRam, hudBase + idx * 2,       0x288F);
                for (int i = 0; i < LifeBannerTiles.Length; i++)
                    WriteRamWord(gRam, hudBase + (idx + 1 + i) * 2, (ushort)(0x2400 | LifeBannerTiles[i]));
                WriteRamWord(gRam, hudBase + (idx + 5) * 2, 0x688F);
                WriteRamWord(gRam, hudBase + (idx + 6) * 2, 0x688B);
            }
            else
            {
                WriteRamWord(gRam, hudBase + idx * 2, 0x288B);
                for (int i = 0; i < LifeBannerTiles.Length; i++)
                    WriteRamWord(gRam, hudBase + (idx + 1 + i) * 2, (ushort)(0x2400 | LifeBannerTiles[i]));
                WriteRamWord(gRam, hudBase + (idx + 5) * 2, 0x688B);
            }
            patched = true;
        }

        if (patched)
            _setHudNmiFlag?.Invoke(1);
    }

    private static void RenderHudLifeTilesToVram(ushort[] vram, ushort[] tiles, string rawText)
    {
        int totalW = tiles.Length * 8; // 32 px
        var buf = new int[8, totalW];  // 0 = transparent (shows overworld/dungeon behind HUD!)

        string text = Normalize(rawText);
        if (!string.IsNullOrEmpty(text))
        {
            int extraGap = 2;
            int textW = MeasureHudLifeWidth(text, extraGap);
            while (extraGap > 0 && textW > totalW)
            {
                extraGap--;
                textW = MeasureHudLifeWidth(text, extraGap);
            }

            int cursorX = Math.Max(0, (totalW - textW) / 2);
            foreach (char c in text)
            {
                if (!FontHud6.TryGetValue(c, out var g))
                    g = FontHud6[' '];
                int gw = g[0].Length;
                for (int gy = 0; gy < g.Length && gy < 7; gy++)
                    for (int gx = 0; gx < gw && cursorX + gx < totalW; gx++)
                        if (g[gy][gx] == '#')
                            buf[gy, cursorX + gx] = 2; // 2 = crisp white fill
                cursorX += gw + 1 + extraGap;
            }

            // Apply Nintendo's exact 3-neighbor drop shadow (+1x, +1y, +1x+1y -> color 3 = black)
            for (int y = 0; y < 7; y++)
            {
                for (int x = 0; x < totalW; x++)
                {
                    if (buf[y, x] != 2)
                        continue;
                    if (x + 1 < totalW && buf[y, x + 1] == 0) buf[y, x + 1] = 3;
                    if (y + 1 < 8 && buf[y + 1, x] == 0) buf[y + 1, x] = 3;
                    if (x + 1 < totalW && y + 1 < 8 && buf[y + 1, x + 1] == 0) buf[y + 1, x + 1] = 3;
                }
            }
        }

        FlushStripToVram(vram, tiles, buf);
    }

    private static int MeasureHudLifeWidth(string text, int extraGap)
    {
        if (string.IsNullOrEmpty(text))
            return 0;
        int w = 0;
        foreach (char c in text)
        {
            if (!FontHud6.TryGetValue(c, out var g))
                g = FontHud6[' '];
            w += g[0].Length + 1 + extraGap; // +1 for drop shadow on right
        }
        return Math.Max(0, w - extraGap);
    }

    private static ushort ReadRamWord(byte[] gRam, int offset) =>
        (ushort)(gRam[offset] | (gRam[offset + 1] << 8));

    private static void WriteRamWord(byte[] gRam, int offset, ushort value)
    {
        gRam[offset]     = (byte)(value & 0xFF);
        gRam[offset + 1] = (byte)(value >> 8);
    }

    // ---- Selected item name renderer (Option A: Nintendo Menu1 wide font when it fits in 1 or 2 lines, compact 6px fallback) ----

    private static void RenderItemNameToVram(ushort[] vram, string rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
        {
            RenderStripToVram(vram, ItemLine1Tiles, "", FontCompact6, 1, align: 0, marginX: 0);
            RenderStripToVram(vram, ItemLine2Tiles, "", FontCompact6, 1, align: 0, marginX: 0);
            return;
        }

        string singleLine = Normalize(rawName.Replace('|', ' '));
        while (singleLine.Contains("  ", StringComparison.Ordinal))
            singleLine = singleLine.Replace("  ", " ", StringComparison.Ordinal);

        // 1. Prefer Nintendo's wide Menu1 alphabet on 1 line (gap=2 authentic spacing, then gap=1)
        if (MeasureText(singleLine, FontWide6, gap: 2) <= 64)
        {
            RenderStripToVram(vram, ItemLine1Tiles, "", FontWide6, 1, align: 0, marginX: 0, preferredGap: 2);
            RenderStripToVram(vram, ItemLine2Tiles, singleLine, FontWide6, 1, align: 0, marginX: 0, preferredGap: 2);
            return;
        }
        if (MeasureText(singleLine, FontWide6, gap: 1) <= 64)
        {
            RenderStripToVram(vram, ItemLine1Tiles, "", FontWide6, 1, align: 0, marginX: 0, preferredGap: 1);
            RenderStripToVram(vram, ItemLine2Tiles, singleLine, FontWide6, 1, align: 0, marginX: 0, preferredGap: 1);
            return;
        }

        // 2. Option A: Nintendo's wide Menu1 alphabet on 2 balanced lines if both lines fit <= 64 px (e.g. SIN / ASIGNAR)
        if (TrySplitForFont(rawName, singleLine, FontWide6, gap: 2, out string w2Line1, out string w2Line2))
        {
            RenderStripToVram(vram, ItemLine1Tiles, w2Line1, FontWide6, 1, align: 0, marginX: 0, preferredGap: 2);
            RenderStripToVram(vram, ItemLine2Tiles, w2Line2, FontWide6, 1, align: 0, marginX: 0, preferredGap: 2);
            return;
        }
        if (TrySplitForFont(rawName, singleLine, FontWide6, gap: 1, out string w1Line1, out string w1Line2))
        {
            RenderStripToVram(vram, ItemLine1Tiles, w1Line1, FontWide6, 1, align: 0, marginX: 0, preferredGap: 1);
            RenderStripToVram(vram, ItemLine2Tiles, w1Line2, FontWide6, 1, align: 0, marginX: 0, preferredGap: 1);
            return;
        }

        // 3. Fallback: compact 6px proportional font (1 line if <= 64 px, else 2 lines)
        if (MeasureText(singleLine, FontCompact6, gap: 1) <= 64)
        {
            RenderStripToVram(vram, ItemLine1Tiles, "", FontCompact6, 1, align: 0, marginX: 0);
            RenderStripToVram(vram, ItemLine2Tiles, singleLine, FontCompact6, 1, align: 0, marginX: 0);
            return;
        }

        if (TrySplitForFont(rawName, singleLine, FontCompact6, gap: 1, out string cLine1, out string cLine2))
        {
            RenderStripToVram(vram, ItemLine1Tiles, cLine1, FontCompact6, 1, align: 0, marginX: 0);
            RenderStripToVram(vram, ItemLine2Tiles, cLine2, FontCompact6, 1, align: 0, marginX: 0);
            return;
        }

        if (rawName.Contains('|'))
        {
            var parts = rawName.Split('|', 2);
            RenderStripToVram(vram, ItemLine1Tiles, parts[0].Trim(), FontCompact6, 1, align: 0, marginX: 0);
            RenderStripToVram(vram, ItemLine2Tiles, parts[1].Trim(), FontCompact6, 1, align: 0, marginX: 0);
        }
        else
        {
            int mid = singleLine.LastIndexOf(' ', singleLine.Length / 2);
            if (mid < 0) mid = singleLine.IndexOf(' ');
            if (mid > 0)
            {
                RenderStripToVram(vram, ItemLine1Tiles, singleLine[..mid].Trim(), FontCompact6, 1, align: 0, marginX: 0);
                RenderStripToVram(vram, ItemLine2Tiles, singleLine[(mid + 1)..].Trim(), FontCompact6, 1, align: 0, marginX: 0);
            }
            else
            {
                RenderStripToVram(vram, ItemLine1Tiles, "", FontCompact6, 1, align: 0, marginX: 0);
                RenderStripToVram(vram, ItemLine2Tiles, singleLine, FontCompact6, 1, align: 0, marginX: 0);
            }
        }
    }

    private static bool TrySplitForFont(
        string rawName,
        string normalizedSingleLine,
        Dictionary<char, string[]> font,
        int gap,
        out string line1,
        out string line2)
    {
        if (rawName.Contains('|'))
        {
            var parts = rawName.Split('|', 2);
            string a = Normalize(parts[0].Trim());
            string b = Normalize(parts[1].Trim());
            if (MeasureText(a, font, gap) <= 64 && MeasureText(b, font, gap) <= 64)
            {
                line1 = a;
                line2 = b;
                return true;
            }
        }

        int bestMax = int.MaxValue;
        string bestA = null, bestB = null;
        for (int i = 0; i < normalizedSingleLine.Length; i++)
        {
            if (normalizedSingleLine[i] != ' ')
                continue;
            string a = normalizedSingleLine[..i].Trim();
            string b = normalizedSingleLine[(i + 1)..].Trim();
            if (a.Length == 0 || b.Length == 0)
                continue;

            int wa = MeasureText(a, font, gap);
            int wb = MeasureText(b, font, gap);
            int m = Math.Max(wa, wb);
            if (m <= 64 && m < bestMax)
            {
                bestMax = m;
                bestA = a;
                bestB = b;
            }
        }

        if (bestA != null)
        {
            line1 = bestA;
            line2 = bestB;
            return true;
        }

        line1 = line2 = null;
        return false;
    }

    /// <summary>
    /// Renders a border label (such as ACCIONES across 5 tiles = 40 px) with strict 1px letter spacing,
    /// symmetric marginX on both sides of the word, and fills any remaining right pixels by decoding
    /// the horizontal box border tile (0x0F9) directly from VRAM so there is zero gap in the red frame!
    /// </summary>
    private static void RenderBorderHeaderWithLine(ushort[] vram, ushort[] tiles, string rawText, int marginX)
    {
        int totalW = tiles.Length * 8;
        var buf = new int[8, totalW];
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < totalW; x++)
                buf[y, x] = 3;

        string text = Normalize(rawText);
        int cursorX = marginX;
        foreach (char c in text)
        {
            if (!FontHeader5.TryGetValue(c, out var g))
                g = FontHeader5[' '];
            int gw = g[0].Length;
            for (int gy = 0; gy < g.Length; gy++)
                for (int gx = 0; gx < gw && cursorX + gx < totalW; gx++)
                    if (g[gy][gx] == '#')
                        buf[1 + gy, cursorX + gx] = 2;
            cursorX += gw + 1;
        }

        // Copy horizontal border line from tile 0x0F9 into remaining right pixels after right margin
        int lineStart = cursorX - 1 + marginX;
        int borderVram = 0x7000 + 0x0F9 * 8;
        for (int y = 0; y < 8; y++)
        {
            ushort word = vram[borderVram + y];
            byte lo = (byte)(word & 0xFF), hi = (byte)(word >> 8);
            for (int x = Math.Max(0, lineStart); x < totalW; x++)
            {
                int bit = 7 - (x & 7);
                int color = ((lo >> bit) & 1) | (((hi >> bit) & 1) << 1);
                buf[y, x] = color;
            }
        }

        FlushStripToVram(vram, tiles, buf);
    }

    /// <summary>
    /// Renders a full 120px ability row (3 columns at exact pixel offsets) with strict gap=1 spacing.
    /// </summary>
    private static void RenderAbilityRowToVram(ushort[] vram, ushort[] tiles15, params (int X, string Text)[] cols)
    {
        int totalW = tiles15.Length * 8; // 120 px
        var buf = new int[8, totalW];
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < totalW; x++)
                buf[y, x] = 3;

        foreach (var (colX, rawText) in cols)
        {
            if (string.IsNullOrEmpty(rawText))
                continue;
            string text = Normalize(rawText);
            int cursorX = colX;
            foreach (char c in text)
            {
                if (!FontCompact6.TryGetValue(c, out var g))
                    g = FontCompact6[' '];
                int gw = g[0].Length;
                for (int gy = 0; gy < g.Length; gy++)
                    for (int gx = 0; gx < gw && cursorX + gx < totalW; gx++)
                        if (g[gy][gx] == '#')
                            buf[1 + gy, cursorX + gx] = 2;
                cursorX += gw + 1; // always 1 full black pixel between letters!
            }
        }

        FlushStripToVram(vram, tiles15, buf);
    }

    private static void FlushStripToVram(ushort[] vram, ushort[] tiles, int[,] buf)
    {
        var tileGrid = new int[8, 8];
        for (int t = 0; t < tiles.Length; t++)
        {
            for (int y = 0; y < 8; y++)
                for (int x = 0; x < 8; x++)
                    tileGrid[y, x] = buf[y, t * 8 + x];

            Write2bppTile(vram, 0x7000 + (tiles[t] & 0x3FF) * 8, tileGrid, rowOffset: 0);
        }
    }

    /// <param name="align">-1 = left-aligned (with marginX), 0 = centered</param>
    private static void RenderStripToVram(
        ushort[] vram,
        ushort[] tiles,
        string rawText,
        Dictionary<char, string[]> font,
        int startY,
        int align,
        int marginX,
        int preferredGap = 1)
    {
        int totalW = tiles.Length * 8;
        var buf = new int[8, totalW];
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < totalW; x++)
                buf[y, x] = 3; // 3 = black background in Menu1/Menu2 palettes!

        string text = Normalize(rawText);
        int gap = preferredGap;
        int textW = MeasureText(text, font, gap);

        // Tighten inter-letter gap only if needed to fit a very long translation
        while (gap > 0 && textW + marginX > totalW)
        {
            gap--;
            textW = MeasureText(text, font, gap);
        }

        int cursorX = align < 0
            ? marginX
            : Math.Max(0, (totalW - textW) / 2);

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (!font.TryGetValue(c, out var g))
                g = font[' '];

            int gw = g[0].Length;
            for (int gy = 0; gy < g.Length && startY + gy < 8; gy++)
                for (int gx = 0; gx < gw && cursorX + gx < totalW; gx++)
                    if (g[gy][gx] == '#')
                        buf[startY + gy, cursorX + gx] = 2; // 2 = crisp white letter fill!

            // Dot-number tightening (e.g. "LEVANTAR.2" needs 0 gap around '.')
            int nextGap = (c == '.' || (i + 1 < text.Length && text[i + 1] == '.')) ? 1 : gap;
            cursorX += gw + nextGap;
        }

        var tileGrid = new int[8, 8];
        for (int t = 0; t < tiles.Length; t++)
        {
            for (int y = 0; y < 8; y++)
                for (int x = 0; x < 8; x++)
                    tileGrid[y, x] = buf[y, t * 8 + x];

            Write2bppTile(vram, 0x7000 + (tiles[t] & 0x3FF) * 8, tileGrid, rowOffset: 0);
        }
    }

    private static int MeasureText(string clean, Dictionary<char, string[]> font, int gap = 1)
    {
        if (string.IsNullOrEmpty(clean))
            return 0;
        int w = 0;
        foreach (char c in clean)
        {
            if (!font.TryGetValue(c, out var g))
                g = font[' '];
            w += g[0].Length + gap;
        }
        return Math.Max(0, w - gap);
    }

    private static void Write2bppTile(ushort[] vram, int vramIndex, int[,] grid, int rowOffset)
    {
        for (int row = 0; row < 8; row++)
        {
            int lo = 0, hi = 0;
            for (int col = 0; col < 8; col++)
            {
                int val = grid[rowOffset + row, col];
                int bit = 7 - col;
                lo |= (val & 1) << bit;
                hi |= ((val >> 1) & 1) << bit;
            }
            vram[vramIndex + row] = (ushort)(lo | (hi << 8));
        }
    }

    private static void PatchLiveBorderHeaderPalette(ushort[] vram, int y, ushort[] headerTiles)
    {
        int rowOff = y * 32;
        for (int baseAddr = 0x6000; baseAddr <= 0x6C00; baseAddr += 0x400)
        {
            ushort borderTile = vram[baseAddr + rowOff + 2];
            if ((borderTile & 0x03FF) != 0x00F9)
                continue;

            ushort attr = (ushort)(0x2000 | (borderTile & 0x1C00));
            for (int i = 0; i < headerTiles.Length; i++)
            {
                int idx = baseAddr + rowOff + 3 + i;
                if ((vram[idx] & 0x03FF) == headerTiles[i])
                    vram[idx] = (ushort)(attr | headerTiles[i]);
            }
        }
    }

    private static ushort ReadUvramTile(byte[] gRam, int x, int y)
    {
        int offset = 0x1000 + (x + y * 32) * 2;
        return (ushort)(gRam[offset] | (gRam[offset + 1] << 8));
    }

    private static void WriteUvramTile(byte[] gRam, int x, int y, ushort tile)
    {
        int offset = 0x1000 + (x + y * 32) * 2;
        gRam[offset] = (byte)(tile & 0xFF);
        gRam[offset + 1] = (byte)(tile >> 8);
    }

    // ---- Selected item key lookup ----

    private int GetCurrentBtnIndex()
    {
        if (_getCurBtnIdxMethod == null)
            return 0;
        try { return Convert.ToInt32(_getCurBtnIdxMethod.Invoke(null, null)); }
        catch { return 0; }
    }

    private string ResolveSelectedItemKey(byte[] gRam, int btnIndex)
    {
        int item = _getHudCurItem();
        if (_getCurBtnPtrMethod != null && _getItemByIdxMethod != null)
        {
            try
            {
                int ptr = Convert.ToInt32(_getCurBtnPtrMethod.Invoke(null, new object[] { btnIndex }));
                item = Convert.ToInt32(_getItemByIdxMethod.Invoke(null, new object[] { ptr }));
            }
            catch { }
        }

        if (item == 0)
            return btnIndex != 0 ? "item.notAssigned" : null;

        byte bottleIdx = _getBottleIndex();
        if (item == 16 && bottleIdx != 0)
        {
            byte bottleContent = gRam[0xF35C + (bottleIdx - 1)];
            return bottleContent switch
            {
                1 => "item.mushroom",
                2 => "item.bottleEmpty",
                3 => "item.potionRed",
                4 => "item.potionGreen",
                5 => "item.potionBlue",
                6 => "item.fairy",
                7 => "item.bee",
                8 => "item.goodBee",
                _ => "item.bottleEmpty"
            };
        }

        if (item >= 21 && item <= 24)
        {
            byte bottleContent = gRam[0xF35C + (item - 21)];
            return bottleContent switch
            {
                1 => "item.mushroom",
                2 => "item.bottleEmpty",
                3 => "item.potionRed",
                4 => "item.potionGreen",
                5 => "item.potionBlue",
                6 => "item.fairy",
                7 => "item.bee",
                8 => "item.goodBee",
                _ => "item.bottleEmpty"
            };
        }

        if (item == 1)
        {
            return _getBow() switch
            {
                1 => "item.bow",
                2 => "item.bowArrows",
                3 => "item.bowSilver",
                4 => "item.bowSilver",
                _ => "item.bowArrows"
            };
        }
        if (item == 2)  return _getBoomerang() >= 2 ? "item.magicBoomerang" : "item.boomerang";
        if (item == 5)  return _getMushroom() >= 2 ? "item.magicPowder" : "item.mushroom";
        if (item == 13) return _getFlute() >= 2 ? "item.flute" : "item.shovel";
        if (item == 20) return "item.magicMirror";

        return item switch
        {
            3  => "item.hookshot",
            4  => "item.bombs",
            6  => "item.fireRod",
            7  => "item.iceRod",
            8  => "item.bombos",
            9  => "item.ether",
            10 => "item.quake",
            11 => "item.lamp",
            12 => "item.hammer",
            14 => "item.bugNet",
            15 => "item.bookOfMudora",
            17 => "item.caneOfSomaria",
            18 => "item.caneOfByrna",
            19 => "item.magicCape",
            _  => null
        };
    }

    // ---- VersionTables & reflection helpers ----

    private static ushort[] WithPalette(ushort[] tiles, ushort palMask) =>
        tiles.Select(t => (ushort)(palMask | t)).ToArray();

    private static ushort[] Repeat16(ushort[] block16, int times)
    {
        var arr = new ushort[times * 16];
        for (int i = 0; i < times; i++)
            Array.Copy(block16, 0, arr, i * 16, 16);
        return arr;
    }

    private static void WriteAbilitySlotPointers(ushort[] table, int offset, ushort[] slot5)
    {
        for (int i = 0; i < 5; i++)
        {
            table[offset + i]     = 0x2CF5; // top row blank
            table[offset + 5 + i] = (ushort)(0x2C00 | slot5[i]); // bottom row = our 5 proportional tiles in palette 3
        }
    }

    private void SetTable(Dictionary<string, byte[]> tables, Dictionary<string, object> made, string name, ushort[] words)
    {
        if (!_originalTables.ContainsKey(name))
            _originalTables[name] = tables.TryGetValue(name, out var existing) ? (byte[])existing.Clone() : null;

        var bytes = new byte[words.Length * 2];
        for (int i = 0; i < words.Length; i++)
        {
            bytes[i * 2]     = (byte)(words[i] & 0xFF);
            bytes[i * 2 + 1] = (byte)(words[i] >> 8);
        }
        tables[name] = bytes;
        made?.Remove(name);
        made?.Remove(name + "/prefix");
    }

    private static (Dictionary<string, byte[]> Tables, Dictionary<string, object> Made) GetVersionTables()
    {
        var gameAsm = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => string.Equals(a.GetName().Name, "Triforge.Game", StringComparison.OrdinalIgnoreCase));
        var vt = gameAsm?.GetType("Triforge.ZeldaGame.VersionTables");
        if (vt == null) return (null, null);

        const BindingFlags BF = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
        return (
            vt.GetField("s_tables", BF)?.GetValue(null) as Dictionary<string, byte[]>,
            vt.GetField("s_made", BF)?.GetValue(null) as Dictionary<string, object>);
    }

    private bool EnsureVramBound()
    {
        if (_vramBound)
            return _getMainMod != null && _getGRam != null && _getVram != null;

        _vramBound = true;
        var gameAsm = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => string.Equals(a.GetName().Name, "Triforge.Game", StringComparison.OrdinalIgnoreCase));
        if (gameAsm == null) return false;

        const BindingFlags BF = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        var ramType = gameAsm.GetType("Triforge.ZeldaGame.Ram");
        var hudType = gameAsm.GetType("Triforge.ZeldaGame.Hud");
        var rtlType = gameAsm.GetType("Triforge.ZeldaGame.ZeldaRtl");
        if (ramType == null || rtlType == null) return false;

        _getMainMod      = MakeByteGetter(ramType, "main_module_index");
        _getMapState     = MakeByteGetter(ramType, "overworld_map_state");
        _getAbilityFlags = MakeByteGetter(ramType, "link_ability_flags");
        _getGloves       = MakeByteGetter(ramType, "link_item_gloves");
        _getHudCurItem  = MakeByteGetter(ramType, "hud_cur_item");
        _getBottleIndex = MakeByteGetter(ramType, "link_item_bottle_index");
        _getMushroom    = MakeByteGetter(ramType, "link_item_mushroom");
        _getMirror      = MakeByteGetter(ramType, "link_item_mirror");
        _getFlute       = MakeByteGetter(ramType, "link_item_flute");
        _getBow         = MakeByteGetter(ramType, "link_item_bow");
        _getBoomerang   = MakeByteGetter(ramType, "link_item_boomerang");
        _getPalaceIdx   = MakeByteGetter(ramType, "cur_palace_index_x2");
        _setNmiSub      = MakeByteSetter(ramType, "nmi_subroutine_index");
        _setHudNmiFlag  = MakeByteSetter(ramType, "flag_update_hud_in_nmi");

        var gRamField = ramType.GetField("g_ram", BF);
        var gRamProp  = ramType.GetProperty("g_ram", BF);
        _getGRam = () => (gRamField != null ? gRamField.GetValue(null) : gRamProp?.GetValue(null)) as byte[];

        var envProp  = rtlType.GetProperty("Env", BF);
        var envField = rtlType.GetField("Env", BF);
        _getVram = () =>
        {
            var env = envProp != null ? envProp.GetValue(null) : envField?.GetValue(null);
            if (env == null) return null;
            return env.GetType().GetField("vram", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(env) as ushort[];
        };

        _getCurBtnIdxMethod = hudType?.GetMethod("GetCurrentItemButtonIndex", BF);
        _getCurBtnPtrMethod = hudType?.GetMethod("GetCurrentItemButtonPtr", BF);
        _getItemByIdxMethod = hudType?.GetMethod("GetItemByIndex", BF);
        _hudRebuildMethod   = hudType?.GetMethod("Hud_Rebuild", BF, null, Type.EmptyTypes, null);
        return _getMainMod != null && _getGRam != null && _getVram != null;
    }

    private static Func<byte> MakeByteGetter(Type type, string name)
    {
        const BindingFlags BF = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        var f = type.GetField(name, BF);
        if (f != null) return () => Convert.ToByte(f.GetValue(null) ?? (byte)0);
        var p = type.GetProperty(name, BF);
        if (p != null) return () => Convert.ToByte(p.GetValue(null) ?? (byte)0);
        return () => 0;
    }

    private static Action<byte> MakeByteSetter(Type type, string name)
    {
        const BindingFlags BF = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        var f = type.GetField(name, BF);
        if (f != null) return v => f.SetValue(null, v);
        var p = type.GetProperty(name, BF);
        if (p != null) return v => p.SetValue(null, v);
        return _ => { };
    }

    private static string ShortBadge(string resolved)
    {
        if (string.IsNullOrWhiteSpace(resolved)) return "?";
        string u = resolved.Trim().ToUpperInvariant();
        if (u.Contains("SHIFT") || u.Contains("MAYÚS") || u.Contains("MAYUS")) return "⇧";
        if (u.Contains("ENTER") || u.Contains("RETURN") || u.Contains("INTRO")) return "↵";
        if (u.Contains("SPACE") || u.Contains("ESPACIO") || u.Contains("ESPACE")) return "␣";
        if (u.Contains("BACKSPACE") || u.Contains("RETROCESO") || u == "BACK") return "⌫";
        if (u == "TAB" || u.Contains("TABUL")) return "⇥";
        return u switch
        {
            "CRUZ" or "CROSS" => "X",
            "CÍRCULO" or "CIRCULO" or "CIRCLE" => "O",
            "CUADRADO" or "SQUARE" => "□",
            "TRIÁNGULO" or "TRIANGULO" or "TRIANGLE" => "△",
            "UP" or "ARRIBA" => "↑",
            "DOWN" or "ABAJO" => "↓",
            "LEFT" or "IZQUIERDA" => "←",
            "RIGHT" or "DERECHA" => "→",
            var s when s.Length <= 2 => s,
            var s => s[..2]
        };
    }

    private string Get(string key, string fallback) =>
        _labels != null && _labels.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v : fallback;

    /// <summary>
    /// Normalizes Latin-script accents, diacritics, and ligatures to clean uppercase ASCII
    /// so every Latin-alphabet language (Spanish, Portuguese, French, German, Italian, Polish,
    /// Czech, Romanian, Nordic, Turkish, etc.) renders cleanly in the 2bpp Start menu and HUD.
    /// </summary>
    private static string Normalize(string text)
    {
        if (string.IsNullOrEmpty(text))
            return "";

        string decomposed = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (char raw in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(raw) == UnicodeCategory.NonSpacingMark)
                continue;

            switch (raw)
            {
                case 'ß': case 'ẞ': sb.Append("SS"); break;
                case 'Æ': case 'æ': sb.Append("AE"); break;
                case 'Œ': case 'œ': sb.Append("OE"); break;
                case 'Þ': case 'þ': sb.Append("TH"); break;
                case 'Ł': case 'ł': sb.Append('L'); break;
                case 'Ø': case 'ø': sb.Append('O'); break;
                case 'Đ': case 'đ': case 'Ð': case 'ð': sb.Append('D'); break;
                case 'İ': case 'ı': sb.Append('I'); break;
                default:
                    sb.Append(char.ToUpperInvariant(raw));
                    break;
            }
        }
        return sb.ToString();
    }

    // =========================================================================
    // TIER 0: Authentic 6px Nintendo Gameplay HUD Font (matching LIFE 0x0AB/0x0AC:
    // 3px-wide x 6px-tall crisp white glyphs with transparent background + drop shadow)
    // =========================================================================
    private static readonly Dictionary<char, string[]> FontHud6 = new()
    {
        [' '] = new[] { "..", "..", "..", "..", "..", ".." },
        ['.'] = new[] { ".", ".", ".", ".", ".", "#" },
        ['-'] = new[] { "..", "..", "##", "..", "..", ".." },
        ['A'] = new[] { ".#.", "#.#", "#.#", "###", "#.#", "#.#" },
        ['B'] = new[] { "##.", "#.#", "##.", "#.#", "#.#", "##." },
        ['C'] = new[] { ".##", "#..", "#..", "#..", "#..", ".##" },
        ['D'] = new[] { "##.", "#.#", "#.#", "#.#", "#.#", "##." },
        ['E'] = new[] { "###", "#..", "###", "#..", "#..", "###" },
        ['F'] = new[] { "###", "#..", "###", "#..", "#..", "#.." },
        ['G'] = new[] { ".##", "#..", "#..", "#.#", "#.#", ".##" },
        ['H'] = new[] { "#.#", "#.#", "###", "#.#", "#.#", "#.#" },
        ['I'] = new[] { "#", "#", "#", "#", "#", "#" },
        ['J'] = new[] { "..#", "..#", "..#", "..#", "#.#", ".#." },
        ['K'] = new[] { "#.#", "#.#", "##.", "#.#", "#.#", "#.#" },
        ['L'] = new[] { "#..", "#..", "#..", "#..", "#..", "###" },
        ['M'] = new[] { "#...#", "##.##", "#.#.#", "#...#", "#...#", "#...#" },
        ['N'] = new[] { "#..#", "##.#", "#.##", "#..#", "#..#", "#..#" },
        ['O'] = new[] { ".#.", "#.#", "#.#", "#.#", "#.#", ".#." },
        ['P'] = new[] { "##.", "#.#", "##.", "#..", "#..", "#.." },
        ['Q'] = new[] { ".#.", "#.#", "#.#", "#.#", ".#.", "..#" },
        ['R'] = new[] { "##.", "#.#", "##.", "#.#", "#.#", "#.#" },
        ['S'] = new[] { "###", "#..", "###", "..#", "..#", "###" },
        ['T'] = new[] { "###", ".#.", ".#.", ".#.", ".#.", ".#." },
        ['U'] = new[] { "#.#", "#.#", "#.#", "#.#", "#.#", "###" },
        ['V'] = new[] { "#.#", "#.#", "#.#", "#.#", ".#.", ".#." },
        ['W'] = new[] { "#.#.#", "#.#.#", "#.#.#", "#.#.#", "#.#.#", ".#.#." },
        ['X'] = new[] { "#.#", "#.#", ".#.", ".#.", "#.#", "#.#" },
        ['Y'] = new[] { "#.#", "#.#", ".#.", ".#.", ".#.", ".#." },
        ['Z'] = new[] { "###", "..#", ".#.", ".#.", "#..", "###" },
    };

    // =========================================================================
    // TIER 1: Exact 5px Nintendo Header Font (extracted pixel-for-pixel from
    // ITEM, PENDANTS, CRYSTALS, EQUIPMENT, DUNGEON ITEM in Menu1 & Menu2!)
    // =========================================================================
    private static readonly Dictionary<char, string[]> FontHeader5 = new()
    {
        [' '] = new[] { "..", "..", "..", "..", ".." },
        ['.'] = new[] { ".", ".", ".", ".", "#" },
        ['-'] = new[] { "...", "...", "###", "...", "..." },
        ['A'] = new[] { ".##.", "#..#", "####", "#..#", "#..#" },
        ['B'] = new[] { "###.", "#..#", "###.", "#..#", "###." },
        ['C'] = new[] { "###", "#..", "#..", "#..", "###" },
        ['D'] = new[] { "###.", "#..#", "#..#", "#..#", "###." },
        ['E'] = new[] { "###", "#..", "###", "#..", "###" },
        ['F'] = new[] { "###", "#..", "###", "#..", "#.." },
        ['G'] = new[] { ".##.", "#...", "#.##", "#..#", ".##." },
        ['H'] = new[] { "#..#", "#..#", "####", "#..#", "#..#" },
        ['I'] = new[] { "#", "#", "#", "#", "#" },
        ['J'] = new[] { "..#", "..#", "..#", "#.#", ".#." },
        ['K'] = new[] { "#..#", "#.#.", "##..", "#.#.", "#..#" },
        ['L'] = new[] { "#..", "#..", "#..", "#..", "###" },
        ['M'] = new[] { "#...#", "##.##", "#.#.#", "#...#", "#...#" },
        ['N'] = new[] { "#..#", "##.#", "#.##", "#..#", "#..#" },
        ['O'] = new[] { ".##.", "#..#", "#..#", "#..#", ".##." },
        ['P'] = new[] { "###.", "#..#", "#..#", "###.", "#..." },
        ['Q'] = new[] { ".##..", "#..#.", "#.##.", "#..#.", ".##.#" },
        ['R'] = new[] { "###.", "#..#", "###.", "#..#", "#..#" },
        ['S'] = new[] { "###", "#..", "###", "..#", "###" },
        ['T'] = new[] { "###", ".#.", ".#.", ".#.", ".#." },
        ['U'] = new[] { "#..#", "#..#", "#..#", "#..#", ".##." },
        ['V'] = new[] { "#..#", "#..#", "#..#", ".##.", ".##." },
        ['W'] = new[] { "#.#.#", "#.#.#", "#.#.#", "#.#.#", ".###." },
        ['X'] = new[] { "#..#", ".##.", ".##.", ".##.", "#..#" },
        ['Y'] = new[] { "#.#", "#.#", "###", ".#.", ".#." },
        ['Z'] = new[] { "###", "..#", ".#.", "#..", "###" },
    };

    // =========================================================================
    // TIER 2A: Exact 6px-tall Nintendo Wide Item Font (extracted pixel-for-pixel
    // from Menu1 tiles 0x50..0x69: LAMP, BOMB, NOT ASSIGNED, LIFT, READ, TALK!)
    // =========================================================================
    private static readonly Dictionary<char, string[]> FontWide6 = new()
    {
        [' '] = new[] { "....", "....", "....", "....", "....", "...." },
        ['.'] = new[] { "..", "..", "..", "..", "##", "##" },
        ['-'] = new[] { "....", "....", "####", "....", "....", "...." },
        ['&'] = new[] { ".###..", "#...#.", ".###..", "#.#.#.", "#..#..", ".##.##" },
        ['1'] = new[] { "..#.", ".##.", "..#.", "..#.", "..#.", ".###" },
        ['2'] = new[] { ".####.", "#....#", "...##.", ".##...", "#.....", "######" },
        ['3'] = new[] { "#####.", ".....#", ".####.", ".....#", ".....#", "#####." },
        ['A'] = new[] { "..##..", ".#..#.", ".#..#.", "######", "#....#", "#....#" },
        ['B'] = new[] { "#####.", "#....#", "#####.", "#....#", "#....#", "#####." },
        ['C'] = new[] { ".####.", "#....#", "#.....", "#.....", "#....#", ".####." },
        ['D'] = new[] { "####..", "#...#.", "#....#", "#....#", "#...#.", "####.." },
        ['E'] = new[] { "######", "#.....", "#####.", "#.....", "#.....", "######" },
        ['F'] = new[] { "######", "#.....", "#####.", "#.....", "#.....", "#....." },
        ['G'] = new[] { ".####.", "#....#", "#.....", "#...##", "#....#", ".####." },
        ['H'] = new[] { "#....#", "#....#", "######", "#....#", "#....#", "#....#" },
        ['I'] = new[] { "###", ".#.", ".#.", ".#.", ".#.", "###" },
        ['J'] = new[] { "..####", "....#.", "....#.", "....#.", "#...#.", ".###.." },
        ['K'] = new[] { "#...#.", "#..#..", "###...", "#.#...", "#..#..", "#...##" },
        ['L'] = new[] { "#.....", "#.....", "#.....", "#.....", "#.....", "######" },
        ['M'] = new[] { "#.....#", "##...##", "#.#.#.#", "#..#..#", "#.....#", "#.....#" },
        ['N'] = new[] { "#....#", "##...#", "#.#..#", "#..#.#", "#...##", "#....#" },
        ['O'] = new[] { ".####.", "#....#", "#....#", "#....#", "#....#", ".####." },
        ['P'] = new[] { "#####.", "#....#", "#....#", "#####.", "#.....", "#....." },
        ['Q'] = new[] { ".####.", "#....#", "#....#", "#.##.#", "#...#.", ".###.#" },
        ['R'] = new[] { "#####.", "#....#", "#....#", "#####.", "#...#.", "#....#" },
        ['S'] = new[] { ".#####", "#.....", ".####.", ".....#", ".....#", "#####." },
        ['T'] = new[] { "#####", "..#..", "..#..", "..#..", "..#..", "..#.." },
        ['U'] = new[] { "#....#", "#....#", "#....#", "#....#", "#....#", ".####." },
        ['V'] = new[] { "#....#", "#....#", ".#..#.", ".#..#.", ".#..#.", "..##.." },
        ['W'] = new[] { "#..#..#", "#..#..#", "#..#..#", "#..#..#", "#..#..#", ".##.##." },
        ['X'] = new[] { "#....#", ".#..#.", "..##..", "..##..", ".#..#.", "#....#" },
        ['Y'] = new[] { "#...#", ".#.#.", "..#..", "..#..", "..#..", "..#.." },
        ['Z'] = new[] { "######", "....#.", "...#..", "..#...", ".#....", "######" },
    };

    // =========================================================================
    // TIER 2B: Exact 6px Nintendo Compact Item Font (extracted pixel-for-pixel
    // from BOW & ARROWS, SILVER ARROWS, BUG-CATCHING NET in Menu1 & Menu2!)
    // =========================================================================
    private static readonly Dictionary<char, string[]> FontCompact6 = new()
    {
        [' '] = new[] { "..", "..", "..", "..", "..", ".." },
        ['.'] = new[] { ".", ".", ".", ".", ".", "#" },
        ['-'] = new[] { "..", "..", "##", "..", "..", ".." },
        ['&'] = new[] { ".##..", "#..#.", ".##..", "#.#.#", "#..#.", ".##.#" },
        ['1'] = new[] { ".#.", "##.", ".#.", ".#.", ".#.", "###" },
        ['2'] = new[] { "###", "..#", ".##", "#..", "#..", "###" },
        ['3'] = new[] { "###", "..#", ".##", "..#", "..#", "###" },
        ['A'] = new[] { ".##.", "#..#", "#..#", "####", "#..#", "#..#" },
        ['B'] = new[] { "###.", "#..#", "###.", "#..#", "#..#", "###." },
        ['C'] = new[] { ".###", "#...", "#...", "#...", "#...", ".###" },
        ['D'] = new[] { "###.", "#..#", "#..#", "#..#", "#..#", "###." },
        ['E'] = new[] { "####", "#...", "###.", "#...", "#...", "####" },
        ['F'] = new[] { "####", "#...", "###.", "#...", "#...", "#..." },
        ['G'] = new[] { ".###", "#...", "#...", "#.##", "#..#", ".###" },
        ['H'] = new[] { "#..#", "#..#", "####", "#..#", "#..#", "#..#" },
        ['I'] = new[] { "###", ".#.", ".#.", ".#.", ".#.", "###" },
        ['J'] = new[] { "..##", "...#", "...#", "...#", "#..#", ".##." },
        ['K'] = new[] { "#..#", "#.#.", "##..", "#.#.", "#..#", "#..#" },
        ['L'] = new[] { "#...", "#...", "#...", "#...", "#...", "####" },
        ['M'] = new[] { "#...#", "##.##", "#.#.#", "#...#", "#...#", "#...#" },
        ['N'] = new[] { "#..#", "##.#", "#.##", "#..#", "#..#", "#..#" },
        ['O'] = new[] { ".##.", "#..#", "#..#", "#..#", "#..#", ".##." },
        ['P'] = new[] { "###.", "#..#", "#..#", "###.", "#...", "#..." },
        ['Q'] = new[] { ".##.", "#..#", "#..#", "#.##", "#..#", ".###" },
        ['R'] = new[] { "###.", "#..#", "#..#", "###.", "#..#", "#..#" },
        ['S'] = new[] { ".###", "#...", ".##.", "...#", "...#", "###." },
        ['T'] = new[] { "###", ".#.", ".#.", ".#.", ".#.", ".#." },
        ['U'] = new[] { "#..#", "#..#", "#..#", "#..#", "#..#", ".##." },
        ['V'] = new[] { "#..#", "#..#", "#..#", ".##.", ".##.", "..#." },
        ['W'] = new[] { "#.#.#", "#.#.#", "#.#.#", "#.#.#", "#.#.#", ".###." },
        ['X'] = new[] { "#..#", "#..#", ".##.", ".##.", "#..#", "#..#" },
        ['Y'] = new[] { "#..#", "#..#", ".##.", ".##.", ".##.", ".##." },
        ['Z'] = new[] { "####", "...#", "..#.", ".#..", "#...", "####" },
    };

    // =========================================================================
    // TIER 3: Authentic 8x16 Bold 3px-Pillar Button Glyphs matching Nintendo's
    // 0xF0..0xF2 and Triforge's L/R weight (3px vertical pillars, 3px bars)!
    // (Note: X, Y, A are restored straight from VRAM snapshot _origF0.._origF2!)
    // =========================================================================
    private static readonly Dictionary<char, string[]> PillarButton6x16 = new()
    {
        ['B'] = new[] {
            "######..", "#######.", "###..###", "###..###", "###..###", "###..###", "#######.", "######..",
            "######..", "#######.", "###..###", "###..###", "###..###", "###..###", "#######.", "######.."
        },
        ['C'] = new[] {
            ".######.", "########", "###..###", "###.....", "###.....", "###.....", "###.....", "###.....",
            "###.....", "###.....", "###.....", "###.....", "###.....", "###..###", "########", ".######."
        },
        ['D'] = new[] {
            "######..", "#######.", "###..###", "###..###", "###..###", "###..###", "###..###", "###..###",
            "###..###", "###..###", "###..###", "###..###", "###..###", "###..###", "#######.", "######.."
        },
        ['E'] = new[] {
            "########", "########", "########", "###.....", "###.....", "###.....", "#######.", "#######.",
            "#######.", "#######.", "###.....", "###.....", "###.....", "########", "########", "########"
        },
        ['F'] = new[] {
            "########", "########", "########", "###.....", "###.....", "###.....", "#######.", "#######.",
            "#######.", "###.....", "###.....", "###.....", "###.....", "###.....", "###.....", "###....."
        },
        ['G'] = new[] {
            ".######.", "########", "###..###", "###.....", "###.....", "###.....", "###.....", "###.####",
            "###.####", "###..###", "###..###", "###..###", "###..###", "###..###", "########", ".######."
        },
        ['H'] = new[] {
            "###..###", "###..###", "###..###", "###..###", "###..###", "###..###", "########", "########",
            "########", "########", "###..###", "###..###", "###..###", "###..###", "###..###", "###..###"
        },
        ['I'] = new[] {
            "########", "########", "########", "..####..", "..####..", "..####..", "..####..", "..####..",
            "..####..", "..####..", "..####..", "..####..", "..####..", "########", "########", "########"
        },
        ['J'] = new[] {
            "..######", "..######", "..######", ".....###", ".....###", ".....###", ".....###", ".....###",
            ".....###", ".....###", "###..###", "###..###", "###..###", "###..###", "########", ".######."
        },
        ['K'] = new[] {
            "###..###", "###..###", "###..###", "###..###", "###.###.", "######..", "#####...", "#####...",
            "#####...", "#####...", "######..", "###.###.", "###..###", "###..###", "###..###", "###..###"
        },
        ['L'] = new[] {
            "###.....", "###.....", "###.....", "###.....", "###.....", "###.....", "###.....", "###.....",
            "###.....", "###.....", "###.....", "###.....", "###.....", "########", "########", "########"
        },
        ['M'] = new[] {
            "###..###", "########", "########", "########", "###..###", "###..###", "###..###", "###..###",
            "###..###", "###..###", "###..###", "###..###", "###..###", "###..###", "###..###", "###..###"
        },
        ['N'] = new[] {
            "###..###", "####.###", "####.###", "########", "########", "###.####", "###.####", "###..###",
            "###..###", "###..###", "###..###", "###..###", "###..###", "###..###", "###..###", "###..###"
        },
        ['O'] = new[] {
            ".######.", "########", "###..###", "###..###", "###..###", "###..###", "###..###", "###..###",
            "###..###", "###..###", "###..###", "###..###", "###..###", "###..###", "########", ".######."
        },
        ['P'] = new[] {
            "######..", "#######.", "###..###", "###..###", "###..###", "###..###", "###..###", "#######.",
            "######..", "###.....", "###.....", "###.....", "###.....", "###.....", "###.....", "###....."
        },
        ['Q'] = new[] {
            ".######.", "########", "###..###", "###..###", "###..###", "###..###", "###..###", "###..###",
            "###..###", "###..###", "###..###", "###.####", "###.####", "########", ".#######", ".....###"
        },
        ['R'] = new[] {
            "######..", "#######.", "###..###", "###..###", "###..###", "###..###", "#######.", "######..",
            "###.###.", "###..###", "###..###", "###..###", "###..###", "###..###", "###..###", "###..###"
        },
        ['S'] = new[] {
            ".######.", "########", "###..###", "###.....", "###.....", "#####...", ".######.", "..######",
            "...#####", ".....###", ".....###", ".....###", ".....###", "###..###", "########", ".######."
        },
        ['T'] = new[] {
            "########", "########", "########", "..####..", "..####..", "..####..", "..####..", "..####..",
            "..####..", "..####..", "..####..", "..####..", "..####..", "..####..", "..####..", "..####.."
        },
        ['U'] = new[] {
            "###..###", "###..###", "###..###", "###..###", "###..###", "###..###", "###..###", "###..###",
            "###..###", "###..###", "###..###", "###..###", "###..###", "###..###", "########", ".######."
        },
        ['V'] = new[] {
            "###..###", "###..###", "###..###", "###..###", "###..###", "###..###", "###..###", "###..###",
            "###..###", "###..###", "###..###", ".######.", ".######.", "..####..", "..####..", "...##..."
        },
        ['W'] = new[] {
            "###..###", "###..###", "###..###", "###..###", "###..###", "###..###", "###..###", "###..###",
            "###..###", "###..###", "###..###", "###..###", "########", "########", "########", "###..###"
        },
        ['Z'] = new[] {
            "########", "########", "########", ".....###", "....####", "....###.", "...####.", "...###..",
            "..####..", "..###...", ".####...", ".###....", "###.....", "########", "########", "########"
        },
        ['□'] = new[] {
            "........", "........", "########", "########", "###..###", "###..###", "###..###", "###..###",
            "###..###", "###..###", "###..###", "###..###", "########", "########", "........", "........"
        },
        ['△'] = new[] {
            "........", "...##...", "...##...", "..####..", "..####..", ".######.", ".##..##.", ".##..##.",
            "###..###", "###..###", "###..###", "###..###", "########", "########", "........", "........"
        },
        ['↵'] = new[] {
            "........", "......##", "......##", "......##", "......##", "..##..##", ".###..##", "########",
            "########", ".###....", "..##....", "........", "........", "........", "........", "........"
        },
        ['␣'] = new[] {
            "........", "........", "........", "........", "........", "........", "........", "........",
            "##....##", "##....##", "##....##", "##....##", "########", "########", "........", "........"
        },
        ['⇧'] = new[] {
            "........", "...##...", "..####..", ".######.", "########", "########", "..####..", "..####..",
            "..####..", "..####..", "..####..", "..####..", "..####..", "..####..", "........", "........"
        },
        ['⇥'] = new[] {
            "........", "........", "......##", "..##..##", "..###.##", "########", "########", "..###.##",
            "..##..##", "......##", "........", "........", "........", "........", "........", "........"
        },
        ['⌫'] = new[] {
            "........", "........", "........", "...#####", "..######", ".###..##", "###.##.#", "##..##.#",
            "###.##.#", ".###..##", "..######", "...#####", "........", "........", "........", "........"
        },
        ['↑'] = new[] {
            "........", "...##...", "..####..", ".######.", "########", "..####..", "..####..", "..####..",
            "..####..", "..####..", "..####..", "..####..", "..####..", "..####..", "........", "........"
        },
        ['↓'] = new[] {
            "........", "..####..", "..####..", "..####..", "..####..", "..####..", "..####..", "..####..",
            "..####..", "..####..", "########", ".######.", "..####..", "...##...", "........", "........"
        },
        ['←'] = new[] {
            "........", "........", "........", "...##...", "..###...", ".####...", "########", "########",
            ".####...", "..###...", "...##...", "........", "........", "........", "........", "........"
        },
        ['→'] = new[] {
            "........", "........", "........", "...##...", "...###..", "...####.", "########", "########",
            "...####.", "...###..", "...##...", "........", "........", "........", "........", "........"
        },
    };
}
