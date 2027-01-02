using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Triforge.Api;

namespace TriforgeLocalization;

/// <summary>
/// Reusable community multi-language game localization mod for Triforge (includes Latin American Spanish).
/// Focuses exclusively on SNES game content:
/// - Full dialogue translation without ROM byte limits (Languages/&lt;code&gt;/dialogue.json)
/// - Custom 8x16 pixel-art font glyphs (¡, ¿, and extra language glyphs via font.json)
/// - Classic SNES Start item menu text in native 2bpp VRAM (menu.json)
///
/// Interoperates cleanly with Dynamic Controller Prompts (DynamicControllerPrompts / TriforgeDynamicControls):
/// - If Dynamic Controller Prompts is installed, it resolves {btn:...} tokens live and draws the 5 dynamic Start-menu buttons.
/// - If Multi-Language Localization runs standalone, {btn:...} tokens gracefully fall back to classic SNES labels (Y, A, B, X, L, R, Start, Select).
/// </summary>
public sealed class LocalizationMod : Mod
{
    public override string Id => "MultiLanguageLocalization";
    public override string Name => "Multi-Language Localization";
    public override Version Version => new(1, 0, 0);
    public override string Author => "ItsH3x";
    public override string Website => "https://github.com/ItsH3x/MultiLanguageLocalization";
    public override string Description => IsSpanishUi()
        ? "Herramienta de paquetes de idioma para menús clásicos, selección de partida, HUD, glifos y diálogos externos (incluye menús en Español Latinoamérica y plantillas JSON)."
        : "Language-pack framework for classic menus, File Select, HUD, custom glyphs, and external dialogue packs (includes Latin American Spanish menus and JSON templates).";

    private const string SettingLanguage = "Language";
    private static readonly Regex FallbackBtnRegex = new(@"\{btn:([A-Za-z0-9_]+)\}", RegexOptions.Compiled);
    private static MethodInfo _triforgeSayMethod;

    private ModContext _ctx;
    private string _languagesRoot;
    private List<LoadedLanguagePack> _packs = new();
    private LoadedLanguagePack _activePack;
    private readonly StartMenuTranslator _startMenu = new();
    private readonly FileSelectTranslator _fileSelect = new();
    private string _lastExportStatus = "";
    private int _lastDialogueCount;
    private int _lastMenuCount;

    public override void LoadServer(ModServer server)
    {
        // Localization is purely client-side presentation; nothing is decided on the server.
    }

    public override void Load(ModContext context)
    {
        _ctx = context;
        _languagesRoot = context.PathOf("Languages");

        _packs = LanguagePackLoader.DiscoverAll(_languagesRoot, context.LogWarning);
        context.Log($"Discovered {_packs.Count} language pack(s) in '{_languagesRoot}'.");

        string defaultCode = IsSpanishUi() ? "es-419" : "original";
        string savedCode = context.Settings.Get(SettingLanguage, defaultCode);
        ApplyLanguageByCode(savedCode);

        // Update classic SNES Start-menu, HUD LIFE banner, and File Select text tiles in VRAM
        Game.Events.Frame.Ended.Subscribe(_ =>
        {
            if (_activePack != null)
            {
                _startMenu.UpdateVram();
                _fileSelect.UpdateVram();
            }
        });

        // Standalone fallback for {btn:...} tokens when Dynamic Controller Prompts is not installed
        Game.Events.Text.Showing.Subscribe(e =>
        {
            if (_activePack == null || string.IsNullOrEmpty(e.Text) || !e.Text.Contains("{btn:", StringComparison.Ordinal))
                return;

            if (IsDynamicControlsModLoaded())
                return; // Let Dynamic Controller Prompts resolve live keyboard/controller bindings

            e.Text = FallbackBtnRegex.Replace(e.Text, m => FallbackButtonLabel(m.Groups[1].Value));
        });

        RegisterMenu(context);
    }

    private static bool IsDynamicControlsModLoaded() =>
        AppDomain.CurrentDomain.GetAssemblies()
            .Any(a => string.Equals(a.GetName().Name, "TriforgeDynamicControls", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(a.GetName().Name, "DynamicControllerPrompts", StringComparison.OrdinalIgnoreCase));

    private static string FallbackButtonLabel(string token) =>
        token.ToLowerInvariant() switch
        {
            "a" or "action" or "accion" or "dash" or "correr" or "lift" or "levantar" => "A",
            "b" or "sword" or "espada" or "attack" or "atacar" => "B",
            "x" or "slotx" or "map" or "mapa" => "X",
            "y" or "item" or "objeto" => "Y",
            "l" => "L",
            "r" => "R",
            "start" or "inventory" or "inventario" or "menu" or "pause" or "pausa" => "Start",
            "select" or "save" or "guardar" => "Select",
            "up" or "arriba" => "Arriba",
            "down" or "abajo" => "Abajo",
            "left" or "izquierda" => "Izquierda",
            "right" or "derecha" => "Derecha",
            _ => token
        };

    private void ApplyLanguageByCode(string code)
    {
        ResetAllTexts();

        if (string.IsNullOrWhiteSpace(code) || string.Equals(code, "original", StringComparison.OrdinalIgnoreCase))
        {
            _activePack = null;
            _lastDialogueCount = 0;
            _lastMenuCount = 0;
            _startMenu.Reset();
            _fileSelect.Reset();
            _ctx.Log("Active language set to Original (ROM default).");
            return;
        }

        var pack = _packs.FirstOrDefault(p => string.Equals(p.Manifest.Code, code, StringComparison.OrdinalIgnoreCase))
                   ?? _packs.FirstOrDefault();

        if (pack == null)
        {
            _activePack = null;
            _lastDialogueCount = 0;
            _lastMenuCount = 0;
            _fileSelect.Reset();
            _ctx.LogWarning($"No language pack found for code '{code}'.");
            return;
        }

        _activePack = pack;

        // 1. Custom 8x16 pixel-art font glyphs (¡, ¿, and any extra language glyphs)
        int glyphs = FontGlyphLoader.Apply(pack.Font, _ctx.LogWarning);

        // 2. Classic SNES Start item menu, HUD LIFE banner, and File Select screen
        _startMenu.Apply(pack.MenuLabels, _ctx.Log);
        _fileSelect.Apply(pack.MenuLabels);

        // 3. Game dialogue strings (supports both MessageId enum names and hex/decimal indices)
        int dialogueApplied = 0;
        int dialogueReflowed = 0;
        foreach (var (key, value) in pack.Dialogues)
        {
            if (TryResolveMessageId(key, out var msgId))
            {
                var msg = Game.Texts.Find(msgId);
                if (msg != null)
                {
                    string safeText = DialogueLayoutHelper.EnsureSafeLineLengths(value);
                    if (!string.Equals(safeText, value, StringComparison.Ordinal))
                        dialogueReflowed++;
                    msg.Text = safeText;
                    dialogueApplied++;
                }
            }
            else
            {
                _ctx.LogWarning($"Unknown dialogue key '{key}' in language '{pack.Manifest.Code}'.");
            }
        }

        _lastDialogueCount = dialogueApplied;
        _lastMenuCount = pack.MenuLabels.Count;

        string reflowNote = dialogueReflowed > 0 ? $" ({dialogueReflowed} auto-wrapped)" : "";
        _ctx.Log($"Applied language '{pack.Manifest.NativeName}' ({pack.Manifest.Code}): {dialogueApplied} dialogues{reflowNote}, {pack.MenuLabels.Count} menu/HUD labels, {glyphs} font glyphs.");
    }

    private static void ResetAllTexts()
    {
        // Only reset SNES game dialogues; never touch Game.Texts.Engine so Triforge's native .po UI stays intact!
        int count = Game.Texts.GameCount;
        for (int i = 0; i < count; i++)
        {
            var msg = Game.Texts.Find((MessageId)i);
            if (msg != null && msg.IsChanged)
                msg.Reset();
        }
    }

    private static bool TryResolveMessageId(string key, out MessageId id)
    {
        if (Enum.TryParse(key, ignoreCase: true, out id))
            return true;

        if (key.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(key.AsSpan(2), System.Globalization.NumberStyles.HexNumber, null, out int hexVal))
        {
            id = (MessageId)hexVal;
            return true;
        }

        if (int.TryParse(key, out int decVal))
        {
            id = (MessageId)decVal;
            return true;
        }

        id = default;
        return false;
    }

    private void RegisterMenu(ModContext ctx)
    {
        string entryLabel = IsSpanishUi() ? "Idioma del juego" : "Game Language";

        ctx.AddMenu(entryLabel, () =>
        {
            bool es = IsSpanishUi();
            string L(string en, string esText) => es ? esText : en;

            var langChoices = new List<(string Code, string Label)>
            {
                ("original", L("Original (ROM)", "Original (ROM)"))
            };
            foreach (var p in _packs)
                langChoices.Add((p.Manifest.Code, p.Manifest.NativeName));

            var menu = new ModMenu(
                L("Multi-Language Localization", "Localización multi-idioma"),
                L("In-game language & translations", "Idioma del juego y traducciones"))
                .Header(L("Language", "Idioma"))
                .Choice(
                    L("Active language", "Idioma activo"),
                    langChoices.ToArray(),
                    () => _activePack?.Manifest.Code ?? "original",
                    code =>
                    {
                        ctx.Settings.Set(SettingLanguage, code);
                        ApplyLanguageByCode(code);
                    },
                    L(
                        "Switches File Select, Start menu, HUD, and any installed dialogue.json pack instantly. Triforge launcher menus use the official launcher language.",
                        "Cambia al instante Selección de partida, menú Start, HUD y cualquier dialogue.json instalado. Los menús del launcher usan el idioma oficial de Triforge."))
                .Text(() => BuildPackStatusText(es))
                .Header(L("Language pack tools", "Herramientas de paquetes de idioma"))
                .Button(
                    L("Export JSON template", "Exportar plantilla JSON"),
                    () =>
                    {
                        try
                        {
                            var dir = TemplateExporter.Export(_languagesRoot);
                            _lastExportStatus = IsSpanishUi()
                                ? $"Exportado en: {dir}"
                                : $"Exported to: {dir}";
                            ctx.Log(_lastExportStatus);
                        }
                        catch (Exception ex)
                        {
                            _lastExportStatus = $"Error: {ex.Message}";
                            ctx.LogError("Template export failed", ex);
                        }
                    },
                    L(
                        "Exports starter JSON templates (manifest, dialogues from your ROM, Start menu, HUD, File Select, and font) to Languages/_template/. Share menu/glyph translations via GitHub PR, and keep dialogue packs separate in Languages/.",
                        "Exporta plantillas JSON (manifest, diálogos de tu ROM, menú Start, HUD, selección de partida y fuente) en Languages/_template/. Comparte menús/glifos por PR en GitHub y agrega paquetes de diálogos aparte en Languages/."))
                .Button(
                    L("Open Languages folder", "Abrir carpeta de idiomas"),
                    () =>
                    {
                        try
                        {
                            Directory.CreateDirectory(_languagesRoot);
                            OpenFolder(_languagesRoot);
                        }
                        catch (Exception ex)
                        {
                            _lastExportStatus = IsSpanishUi()
                                ? $"No se pudo abrir la carpeta: {_languagesRoot}"
                                : $"Could not open folder: {_languagesRoot}";
                            ctx.LogWarning($"Failed to open Languages folder: {ex.Message}");
                        }
                    },
                    L(
                        "Opens Languages/ so you can drop in a .zip language pack, place a dialogue.json, or edit exported templates.",
                        "Abre Languages/ para soltar un paquete .zip, colocar un dialogue.json o editar las plantillas exportadas."))
                .Button(
                    L("Reload language packs", "Recargar paquetes de idioma"),
                    () =>
                    {
                        string currentCode = _activePack?.Manifest.Code
                            ?? ctx.Settings.Get(SettingLanguage, IsSpanishUi() ? "es-419" : "original");
                        _packs = LanguagePackLoader.DiscoverAll(_languagesRoot, ctx.LogWarning);
                        ApplyLanguageByCode(currentCode);
                        _lastExportStatus = IsSpanishUi()
                            ? $"Recargado(s): {_packs.Count} paquete(s) de idioma."
                            : $"Reloaded {_packs.Count} language pack(s).";
                        ctx.Log(_lastExportStatus);
                    },
                    L(
                        "Re-scans Languages/ (folders and .zip packs) and applies changes immediately without restarting Triforge.",
                        "Vuelve a leer Languages/ (carpetas y archivos .zip) y aplica los cambios al instante sin reiniciar Triforge."));

            if (!string.IsNullOrEmpty(_lastExportStatus))
                menu.Text(() => _lastExportStatus);

            return menu;
        });
    }

    private string BuildPackStatusText(bool es)
    {
        if (_activePack == null)
            return es ? "Estado: Original (ROM)" : "Status: Original (ROM)";

        if (_lastDialogueCount > 0)
        {
            return es
                ? $"Cargado: {_lastMenuCount} etiquetas de menú/HUD · {_lastDialogueCount} diálogos"
                : $"Loaded: {_lastMenuCount} menu/HUD labels · {_lastDialogueCount} dialogues";
        }

        return es
            ? $"Cargado: {_lastMenuCount} etiquetas de menú/HUD · 0 diálogos (suelta dialogue.json o un .zip en Languages/)"
            : $"Loaded: {_lastMenuCount} menu/HUD labels · 0 dialogues (drop dialogue.json or a .zip in Languages/)";
    }

    private static void OpenFolder(string path)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            Process.Start("open", path);
        }
        else
        {
            Process.Start(new ProcessStartInfo("xdg-open", path) { UseShellExecute = false });
        }
    }

    private static bool IsSpanishUi()
    {
        try
        {
            if (_triforgeSayMethod == null)
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    var langType = asm.GetType("Triforge.Language");
                    if (langType == null)
                        continue;

                    _triforgeSayMethod = langType.GetMethod(
                        "Say",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                        null,
                        new[] { typeof(string) },
                        null);
                    if (_triforgeSayMethod != null)
                        break;
                }
            }

            if (_triforgeSayMethod == null)
                return false;

            return IsSpanishTranslation("Keyboard", "Teclado")
                || IsSpanishTranslation("Options", "Opciones")
                || IsSpanishTranslation("Controls", "Controles")
                || IsSpanishTranslation("Language", "Idioma");
        }
        catch
        {
            return false;
        }
    }

    private static bool IsSpanishTranslation(string english, string expectedSpanish)
    {
        string translated = _triforgeSayMethod.Invoke(null, new object[] { english }) as string;
        return string.Equals(translated, expectedSpanish, StringComparison.OrdinalIgnoreCase);
    }
}
