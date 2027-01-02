using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TriforgeLocalization;

/// <summary>
/// Metadata for a single language pack (Languages/&lt;code&gt;/manifest.json or inside a Languages/*.zip pack).
/// </summary>
public sealed class LanguageManifest
{
    [JsonPropertyName("code")]
    public string Code { get; set; } = "es";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "Spanish (Latin America)";

    [JsonPropertyName("nativeName")]
    public string NativeName { get; set; } = "Español (Latinoamérica)";

    [JsonPropertyName("author")]
    public string Author { get; set; } = "Community";

    [JsonPropertyName("version")]
    public string Version { get; set; } = "1.0.0";

    [JsonPropertyName("description")]
    public string Description { get; set; } = "";

    [JsonPropertyName("buttonLabels")]
    public Dictionary<string, string> ButtonLabels { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("modMenu")]
    public Dictionary<string, string> ModMenu { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// A single 8x16 pixel-art glyph entry in font.json.
/// Each row has 8 characters: '.' (0 empty), '#' (1 letter), 'o' (2 outline), 's' (3 shade).
/// </summary>
public sealed class FontGlyphEntry
{
    [JsonPropertyName("width")]
    public int Width { get; set; } = 6;

    [JsonPropertyName("rows")]
    public string[] Rows { get; set; } = Array.Empty<string>();
}

public sealed class FontFile
{
    [JsonPropertyName("glyphs")]
    public Dictionary<string, FontGlyphEntry> Glyphs { get; set; } = new();
}

public sealed class LoadedLanguagePack
{
    public string FolderPath { get; init; } = "";
    public LanguageManifest Manifest { get; init; } = new();
    public Dictionary<string, string> Dialogues { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> MenuLabels { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public FontFile Font { get; init; }
}

public static class LanguagePackLoader
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    /// <summary>
    /// Discovers language packs from both subfolders (Languages/&lt;code&gt;/) and drop-in .zip archives (Languages/*.zip).
    /// When a .zip pack shares the same language code as an existing folder pack (e.g., adding dialogue.json on top of
    /// bundled Latin American Spanish menus), their dialogues, menu labels, and custom glyphs are merged automatically.
    /// </summary>
    public static List<LoadedLanguagePack> DiscoverAll(string languagesRoot, Action<string> logWarning)
    {
        var byCode = new Dictionary<string, LoadedLanguagePack>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(languagesRoot))
            return new List<LoadedLanguagePack>();

        // 1. Subfolder packs: Languages/<code>/
        foreach (var dir in Directory.GetDirectories(languagesRoot).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            var folderName = Path.GetFileName(dir);
            if (folderName.StartsWith("_", StringComparison.Ordinal))
                continue; // skip _template or scratch folders

            if (!File.Exists(Path.Combine(dir, "manifest.json")) &&
                !File.Exists(Path.Combine(dir, "menu.json")) &&
                !File.Exists(Path.Combine(dir, "dialogue.json")))
                continue;

            try
            {
                var pack = LoadFromDirectory(dir, logWarning);
                if (pack != null)
                    MergeInto(byCode, pack);
            }
            catch (Exception ex)
            {
                logWarning?.Invoke($"Could not load language pack in '{folderName}': {ex.Message}");
            }
        }

        // 2. Drop-in .zip packs: Languages/*.zip (no manual extraction required)
        foreach (var zipPath in Directory.GetFiles(languagesRoot, "*.zip").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            var zipName = Path.GetFileName(zipPath);
            if (zipName.StartsWith("_", StringComparison.Ordinal))
                continue;

            try
            {
                var pack = LoadFromZip(zipPath, logWarning);
                if (pack != null)
                    MergeInto(byCode, pack);
            }
            catch (Exception ex)
            {
                logWarning?.Invoke($"Could not load zip language pack '{zipName}': {ex.Message}");
            }
        }

        return byCode.Values
            .OrderBy(p => p.Manifest.NativeName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void MergeInto(Dictionary<string, LoadedLanguagePack> byCode, LoadedLanguagePack incoming)
    {
        string code = incoming.Manifest.Code;
        if (!byCode.TryGetValue(code, out var existing))
        {
            byCode[code] = incoming;
            return;
        }

        // Overlay incoming dialogues, menu labels, and custom glyphs onto the existing pack
        foreach (var (k, v) in incoming.Dialogues)
            existing.Dialogues[k] = v;

        foreach (var (k, v) in incoming.MenuLabels)
            existing.MenuLabels[k] = v;

        if (incoming.Font?.Glyphs != null && incoming.Font.Glyphs.Count > 0)
        {
            var targetGlyphs = existing.Font?.Glyphs ?? new Dictionary<string, FontGlyphEntry>();
            foreach (var (k, v) in incoming.Font.Glyphs)
                targetGlyphs[k] = v;

            if (existing.Font == null)
            {
                byCode[code] = new LoadedLanguagePack
                {
                    FolderPath = existing.FolderPath,
                    Manifest = existing.Manifest,
                    Dialogues = existing.Dialogues,
                    MenuLabels = existing.MenuLabels,
                    Font = new FontFile { Glyphs = targetGlyphs }
                };
            }
        }
    }

    public static LoadedLanguagePack LoadFromDirectory(string dir, Action<string> logWarning)
    {
        var manifest = ReadJsonFile<LanguageManifest>(Path.Combine(dir, "manifest.json"), logWarning) ?? new LanguageManifest();
        if (string.IsNullOrWhiteSpace(manifest.Code))
            manifest.Code = Path.GetFileName(dir);
        if (string.IsNullOrWhiteSpace(manifest.NativeName))
            manifest.NativeName = manifest.Code;

        var dialogues = ReadStringDictionaryFile(Path.Combine(dir, "dialogue.json"), logWarning);
        var menuLabels = ReadStringDictionaryFile(Path.Combine(dir, "menu.json"), logWarning);
        var font = ReadJsonFile<FontFile>(Path.Combine(dir, "font.json"), logWarning);

        return new LoadedLanguagePack
        {
            FolderPath = dir,
            Manifest = manifest,
            Dialogues = dialogues,
            MenuLabels = menuLabels,
            Font = font
        };
    }

    public static LoadedLanguagePack LoadFromZip(string zipPath, Action<string> logWarning)
    {
        using var archive = ZipFile.OpenRead(zipPath);

        ZipArchiveEntry FindEntry(string fileName) =>
            archive.Entries.FirstOrDefault(e =>
                !string.IsNullOrEmpty(e.Name) &&
                string.Equals(e.Name, fileName, StringComparison.OrdinalIgnoreCase) &&
                !e.FullName.Contains("__MACOSX", StringComparison.OrdinalIgnoreCase));

        var manifestEntry = FindEntry("manifest.json");
        var dialogueEntry = FindEntry("dialogue.json");
        var menuEntry = FindEntry("menu.json");
        var fontEntry = FindEntry("font.json");

        if (manifestEntry == null && dialogueEntry == null && menuEntry == null && fontEntry == null)
            return null;

        LanguageManifest manifest = null;
        if (manifestEntry != null)
            manifest = ParseJson<LanguageManifest>(ReadEntryText(manifestEntry), manifestEntry.FullName, logWarning);

        manifest ??= new LanguageManifest { Code = "", Name = "", NativeName = "" };

        if (string.IsNullOrWhiteSpace(manifest.Code))
        {
            // Infer code from subfolder inside zip (e.g. "es/dialogue.json" -> "es") or zip filename
            var sample = dialogueEntry ?? menuEntry ?? fontEntry ?? manifestEntry;
            var parts = (sample?.FullName ?? "").Split('/', '\\', StringSplitOptions.RemoveEmptyEntries);
            manifest.Code = parts.Length >= 2
                ? parts[^2]
                : Path.GetFileNameWithoutExtension(zipPath);
        }
        if (string.IsNullOrWhiteSpace(manifest.NativeName))
            manifest.NativeName = manifest.Code;

        var dialogues = dialogueEntry != null
            ? ParseStringDictionary(ReadEntryText(dialogueEntry), dialogueEntry.FullName, logWarning)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var menuLabels = menuEntry != null
            ? ParseStringDictionary(ReadEntryText(menuEntry), menuEntry.FullName, logWarning)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var font = fontEntry != null
            ? ParseJson<FontFile>(ReadEntryText(fontEntry), fontEntry.FullName, logWarning)
            : null;

        return new LoadedLanguagePack
        {
            FolderPath = zipPath,
            Manifest = manifest,
            Dialogues = dialogues,
            MenuLabels = menuLabels,
            Font = font
        };
    }

    private static string ReadEntryText(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static T ReadJsonFile<T>(string path, Action<string> logWarning) where T : class
    {
        if (!File.Exists(path))
            return null;
        return ParseJson<T>(File.ReadAllText(path), Path.GetFileName(path), logWarning);
    }

    private static T ParseJson<T>(string json, string sourceName, Action<string> logWarning) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, JsonOptions);
        }
        catch (Exception ex)
        {
            logWarning?.Invoke($"Failed to parse '{sourceName}': {ex.Message}");
            return null;
        }
    }

    private static Dictionary<string, string> ReadStringDictionaryFile(string path, Action<string> logWarning)
    {
        if (!File.Exists(path))
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        return ParseStringDictionary(File.ReadAllText(path), Path.GetFileName(path), logWarning);
    }

    private static Dictionary<string, string> ParseStringDictionary(string json, string sourceName, Action<string> logWarning)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            });

            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("entries", out var entries) && entries.ValueKind == JsonValueKind.Object)
                root = entries;

            if (root.ValueKind != JsonValueKind.Object)
                return result;

            foreach (var prop in root.EnumerateObject())
            {
                if (prop.Name.StartsWith("_", StringComparison.Ordinal))
                    continue; // ignore metadata keys like "_comment"

                if (prop.Value.ValueKind == JsonValueKind.String)
                    result[prop.Name] = prop.Value.GetString() ?? "";
            }
        }
        catch (Exception ex)
        {
            logWarning?.Invoke($"Failed to parse '{sourceName}': {ex.Message}");
        }

        return result;
    }
}
