using System.Text.Encodings.Web;
using System.Text.Json;
using Triforge.Api;

namespace TriforgeLocalization;

/// <summary>
/// Exports a complete plain-text starter template into Languages/_template/ containing all 4 files
/// needed to translate the game into any language:
/// - manifest.template.json (language pack metadata)
/// - dialogue.template.json (all 397 original game dialogues from Game.Texts)
/// - menu.template.json     (all 60 Start-menu, HUD LIFE, ability, item, and File Select labels)
/// - font.template.json     (optional custom 8x16 dialogue glyphs with automatic 1px outlining)
/// </summary>
public static class TemplateExporter
{
    private static readonly JsonSerializerOptions ExportOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string Export(string languagesRoot)
    {
        string outDir = Path.Combine(languagesRoot, "_template");
        Directory.CreateDirectory(outDir);

        // 1. Export manifest.template.json
        var manifest = new Dictionary<string, object>
        {
            ["code"] = "xx",
            ["name"] = "Your Language (English Name)",
            ["nativeName"] = "Nombre en tu idioma",
            ["author"] = "YourName",
            ["version"] = "1.0.0",
            ["description"] = "Community translation for Multi-Language Localization."
        };
        File.WriteAllText(
            Path.Combine(outDir, "manifest.template.json"),
            JsonSerializer.Serialize(manifest, ExportOptions));

        // 2. Export all game dialogue messages (MessageId name -> original ROM text)
        var dialogues = new Dictionary<string, string>
        {
            ["_comment"] = "Complete dialogue template exported from Triforge. Translate values and use {btn:Map}, {btn:Sword}, {btn:Action}, {btn:Item}, {btn:Start}, {btn:Select}, {btn:Pause} for dynamic button prompts. Keep manual lines (between [1]/[2]/[3]/[Scroll]) <= 30 visible characters."
        };

        int count = Game.Texts.GameCount;
        for (int i = 0; i < count; i++)
        {
            var id = (MessageId)i;
            var msg = Game.Texts.Find(id);
            if (msg == null)
                continue;

            string key = Enum.IsDefined(typeof(MessageId), id) ? id.ToString() : $"0x{i:X3}";
            dialogues[key] = msg.Original ?? "";
        }

        File.WriteAllText(
            Path.Combine(outDir, "dialogue.template.json"),
            JsonSerializer.Serialize(dialogues, ExportOptions));

        // 3. Export all 60 Start-menu, HUD LIFE, ability, item/bottle, and File Select labels
        var menu = new Dictionary<string, string>
        {
            ["_comment"] = "All classic Start-menu, HUD LIFE banner, and File Select / Copy / Erase / Register Name labels. Latin accents and ligatures normalize automatically; File Select also supports ¿ and ¡ natively. Use '|' inside item.* names to force a 2-line break.",

            // Start menu headers & HUD LIFE banner
            ["header.items"]   = "ITEM",
            ["header.actions"] = "DO",
            ["hud.life"]       = "LIFE",
            ["pendants"]       = "PENDANTS",
            ["crystals"]       = "CRYSTALS",
            ["equipment"]      = "EQUIPMENT",
            ["dungeon"]        = "DUNGEON ITEM",

            // Start menu ability verbs
            ["ability.lift1"] = "LIFT",
            ["ability.lift2"] = "LIFT.2",
            ["ability.lift3"] = "LIFT.3",
            ["ability.read"]  = "READ",
            ["ability.talk"]  = "TALK",
            ["ability.pull"]  = "PULL",
            ["ability.run"]   = "DASH",
            ["ability.swim"]  = "SWIM",

            // Start menu item & bottle names
            ["item.notAssigned"]    = "NOT ASSIGNED",
            ["item.bow"]            = "BOW",
            ["item.bowArrows"]      = "BOW & ARROWS",
            ["item.bowSilver"]      = "SILVER ARROWS",
            ["item.boomerang"]      = "BOOMERANG",
            ["item.magicBoomerang"] = "MAGIC BOOMERANG",
            ["item.hookshot"]       = "HOOKSHOT",
            ["item.bombs"]          = "BOMBS",
            ["item.mushroom"]       = "MUSHROOM",
            ["item.magicPowder"]    = "MAGIC POWDER",
            ["item.fireRod"]        = "FIRE ROD",
            ["item.iceRod"]         = "ICE ROD",
            ["item.bombos"]         = "BOMBOS",
            ["item.ether"]          = "ETHER",
            ["item.quake"]          = "QUAKE",
            ["item.lamp"]           = "LAMP",
            ["item.hammer"]         = "MAGIC HAMMER",
            ["item.shovel"]         = "SHOVEL",
            ["item.flute"]          = "FLUTE",
            ["item.bugNet"]         = "BUG CATCHING NET",
            ["item.bookOfMudora"]   = "BOOK OF MUDORA",
            ["item.bottleEmpty"]    = "EMPTY BOTTLE",
            ["item.potionRed"]      = "MEDICINE OF LIFE",
            ["item.potionGreen"]    = "MEDICINE OF MAGIC",
            ["item.potionBlue"]     = "MEDICINE OF ALL",
            ["item.fairy"]          = "FAIRY",
            ["item.bee"]            = "BEE",
            ["item.goodBee"]        = "GOOD BEE",
            ["item.caneOfSomaria"]  = "CANE OF SOMARIA",
            ["item.caneOfByrna"]    = "CANE OF BYRNA",
            ["item.magicCape"]      = "MAGIC CAPE",
            ["item.magicMirror"]    = "MAGIC MIRROR",

            // File Select / Copy / Erase / Register Name screens
            ["fileselect.title"]        = "PLAYER SELECT",
            ["fileselect.copy"]         = "COPY PLAYER",
            ["fileselect.erase"]        = "ERASE PLAYER",
            ["fileselect.options"]      = "OPTIONS",
            ["fileselect.register"]     = "REGISTER YOUR NAME",
            ["fileselect.end"]          = "END",
            ["fileselect.quit"]         = "QUIT",
            ["fileselect.copyWhich"]    = "<WHICH?>",
            ["fileselect.copyToWhich"]  = "<TO WHICH?>",
            ["fileselect.copyOk"]       = "COPY OK",
            ["fileselect.eraseLine1"]   = "WHICH PLAYER DO YOU WANT",
            ["fileselect.eraseLine2"]   = "TO ERASE ?",
            ["fileselect.eraseConfirm"] = "ERASE THIS PLAYER"
        };
        File.WriteAllText(
            Path.Combine(outDir, "menu.template.json"),
            JsonSerializer.Serialize(menu, ExportOptions));

        // 4. Export font.template.json
        var font = new Dictionary<string, object>
        {
            ["_comment"] = "Optional custom 8x16 dialogue glyphs. Triforge already provides á/é/í/ó/ú/ü/ñ/Ñ and this mod auto-generates ¡ and ¿. Add only missing characters as 16 rows of 8 chars using '.' (empty) and '#' (fill) — a 1px outline is generated automatically unless you add 'o'/'s'. See TRANSLATING.md for examples.",
            ["glyphs"] = new Dictionary<string, object>()
        };
        File.WriteAllText(
            Path.Combine(outDir, "font.template.json"),
            JsonSerializer.Serialize(font, ExportOptions));

        return outDir;
    }
}
