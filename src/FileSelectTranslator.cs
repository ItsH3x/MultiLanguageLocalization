using System.Globalization;
using System.Reflection;
using System.Text;

namespace TriforgeLocalization;

/// <summary>
/// Translates the SNES Player Select / Copy / Erase / Register Name screens (main_module_index 1..4)
/// using Nintendo's native 8x16 File Select alphabet tiles:
/// - Swaps BgTilemap[2..4] in-memory stripe buffers (with full backup for Reset()) and sets
///   VersionTables["kFileSelect_Options"] so Triforge's OptionsMenu.DrawFileSelectEntries() draws
///   COPIAR PARTIDA, BORRAR PARTIDA, and OPCIONES natively with zero flicker or trailing glyphs.
/// - Patches Copy/Erase prompts and the Register Name screen (ESCRIBE TU NOMBRE / FIN) in BG3 VRAM.
/// Driven completely by menu.json keys ("fileselect.*") so any community language pack works with plain text.
/// </summary>
public sealed class FileSelectTranslator
{
    private const ushort Attr = 0x1800;
    private const ushort SpaceTile = 0x18A9;

    // Top-half tile ID for standard File Select BG3 stripes (bottom half = top + 0x10)
    private static readonly Dictionary<char, byte> CharTopTile = new()
    {
        ['A'] = 0x00, ['B'] = 0x01, ['C'] = 0x02, ['D'] = 0x03,
        ['E'] = 0x04, ['F'] = 0x05, ['G'] = 0x06, ['H'] = 0x07,
        ['I'] = 0xAF, ['J'] = 0x09, ['K'] = 0x0A, ['L'] = 0x0B,
        ['M'] = 0x0C, ['N'] = 0x0D, ['O'] = 0x0E, ['P'] = 0x0F,
        ['Q'] = 0x20, ['R'] = 0x21, ['S'] = 0x22, ['T'] = 0x23,
        ['U'] = 0x24, ['V'] = 0x25, ['W'] = 0x26, ['X'] = 0x27,
        ['Y'] = 0x28, ['Z'] = 0x29,
        ['?'] = 0x6F, ['<'] = 0x85, ['>'] = 0x86, ['('] = 0x85, [')'] = 0x86,
        ['-'] = 0x80, ['.'] = 0x81, [','] = 0x82, ['!'] = 0xC1,
        [' '] = 0xA9,
    };

    // Compact byte encoding expected by Triforge's OptionsMenu.DrawFileSelectEntries() for kFileSelect_Options:
    // tile = ((b & 0xF0) << 1) | (b & 0x0F)
    private static readonly Dictionary<char, byte> OptionsEncodedByte = new()
    {
        ['A'] = 0x00, ['B'] = 0x01, ['C'] = 0x02, ['D'] = 0x03,
        ['E'] = 0x04, ['F'] = 0x05, ['G'] = 0x06, ['H'] = 0x07,
        ['I'] = 0x5F, ['J'] = 0x09, ['K'] = 0x0A, ['L'] = 0x0B,
        ['M'] = 0x0C, ['N'] = 0x0D, ['O'] = 0x0E, ['P'] = 0x0F,
        ['Q'] = 0x10, ['R'] = 0x11, ['S'] = 0x12, ['T'] = 0x13,
        ['U'] = 0x14, ['V'] = 0x15, ['W'] = 0x16, ['X'] = 0x17,
        ['Y'] = 0x18, ['Z'] = 0x19,
    };

    private readonly Dictionary<int, (byte[] Ptr, int Offset, uint Size)> _origAssets = new();
    private byte[] _origOptionsTable;
    private bool _hasOrigOptionsTable;
    private byte[] _patchedTm2;
    private int _bg2AssetIdx = -1;
    private bool _patchedPortAdditions;

    private Dictionary<string, string> _labels;
    private bool _vramBound;
    private Func<byte> _getMainMod;
    private Func<ushort[]> _getVram;
    private Func<byte[][]> _getAssetPtrs;
    private Func<bool> _getPortAdditions;

    public void Apply(Dictionary<string, string> labels)
    {
        if (labels == null || labels.Count == 0)
        {
            Reset();
            return;
        }

        _labels = labels;
        PatchNativeTables();
    }

    public void Reset()
    {
        _labels = null;
        _patchedTm2 = null;
        RestoreNativeTables();
    }

    /// <summary>
    /// Patches BgTilemap[2..4] and VersionTables["kFileSelect_Options"] so File Select, Copy File,
    /// Erase File, and Triforge's OptionsMenu.DrawFileSelectEntries() draw localized text natively.
    /// </summary>
    private void PatchNativeTables()
    {
        string title      = Clamp(Normalize(Get("fileselect.title",      "ELEGIR PARTIDA")), 15);
        string copy       = Clamp(Normalize(Get("fileselect.copy",       "COPIAR PARTIDA")), 15);
        string erase      = Clamp(Normalize(Get("fileselect.erase",      "BORRAR PARTIDA")), 15);
        string options    = Clamp(Normalize(Get("fileselect.options",    "OPCIONES")),       15);
        string quit       = Clamp(Normalize(Get("fileselect.quit",       "SALIR")),          15);
        string eraseLine1 = Clamp(Normalize(Get("fileselect.eraseLine1", "¿QUE PARTIDA QUIERES")), 24);
        string eraseLine2 = Clamp(Normalize(Get("fileselect.eraseLine2", "BORRAR?")),        14);

        int entryWidth = Math.Max(12, Math.Max(copy.Length, Math.Max(erase.Length, options.Length)));
        bool portAdditions = ReadPortAdditions();

        // BgTilemap[2] (main Player Select):
        // - First occurrences at rows 22/24 (0x62C6/0x6306) are read by OptionsMenu.Row(22..25, 6), which returns on first match.
        // - When PortAdditions is enabled, trailing stripes at rows 20/22/24 (0x6286/0x62C6/0x6306) execute in the exact same
        //   atomic NMI_DoUpdates upload so COPIAR PARTIDA / BORRAR PARTIDA / OPCIONES appear in final positions from frame 0
        //   with zero 1-frame flash before FileSelect_Main runs.
        byte[] tm2 = portAdditions
            ? BuildStripeStream(
                (0x6065, title,   Math.Max(14, title.Length)),
                (0x62C6, copy,    entryWidth),
                (0x6306, erase,   entryWidth),
                (0x6286, copy,    entryWidth),
                (0x62C6, erase,   entryWidth),
                (0x6306, options, entryWidth))
            : BuildStripeStream(
                (0x6065, title, Math.Max(14, title.Length)),
                (0x62C6, copy,  entryWidth),
                (0x6306, erase, entryWidth));
        if (ReplaceBgTilemap(2, tm2, out int bg2Idx))
        {
            _patchedTm2 = tm2;
            _bg2AssetIdx = bg2Idx;
            _patchedPortAdditions = portAdditions;
        }

        // BgTilemap[3] (Copy File header + QUIT)
        byte[] tm3 = BuildStripeStream(
            (0x6065, copy, Math.Max(12, copy.Length)),
            (0x6306, quit, Math.Max(4,  quit.Length)));
        ReplaceBgTilemap(3, tm3, out _);

        // BgTilemap[4] (Erase File header + prompt + QUIT)
        byte[] tm4 = BuildStripeStream(
            (0x6065, erase,      Math.Max(12, erase.Length)),
            (0x6104, eraseLine1, Math.Max(24, eraseLine1.Length)),
            (0x6144, eraseLine2, Math.Max(10, eraseLine2.Length)),
            (0x6306, quit,       Math.Max(4,  quit.Length)));
        ReplaceBgTilemap(4, tm4, out _);

        // VersionTables["kFileSelect_Options"] — read natively by OptionsMenu.DrawFileSelectEntries()
        SetOptionsTable(EncodeOptionsLabel(options));
    }

    private void RestoreNativeTables()
    {
        var gameAsm = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => string.Equals(a.GetName().Name, "Triforge.Game", StringComparison.OrdinalIgnoreCase));
        if (gameAsm == null)
            return;

        const BindingFlags BF = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

        if (_origAssets.Count > 0)
        {
            var assets = gameAsm.GetType("Triforge.ZeldaGame.Assets");
            var ptrs = assets?.GetField("g_asset_ptrs", BF)?.GetValue(null) as byte[][];
            var offs = assets?.GetField("g_asset_offsets", BF)?.GetValue(null) as int[];
            var sizes = assets?.GetField("g_asset_sizes", BF)?.GetValue(null) as uint[];
            if (ptrs != null && offs != null && sizes != null)
            {
                foreach (var (idx, orig) in _origAssets)
                {
                    if (idx >= 0 && idx < ptrs.Length)
                    {
                        ptrs[idx] = orig.Ptr;
                        offs[idx] = orig.Offset;
                        sizes[idx] = orig.Size;
                    }
                }
            }
            _origAssets.Clear();
        }

        if (_hasOrigOptionsTable)
        {
            var vt = gameAsm.GetType("Triforge.ZeldaGame.VersionTables");
            var tables = vt?.GetField("s_tables", BF)?.GetValue(null) as Dictionary<string, byte[]>;
            var made = vt?.GetField("s_made", BF)?.GetValue(null) as Dictionary<string, object>;
            if (tables != null)
            {
                if (_origOptionsTable == null) tables.Remove("kFileSelect_Options");
                else tables["kFileSelect_Options"] = _origOptionsTable;
                made?.Remove("kFileSelect_Options");
                made?.Remove("kFileSelect_Options/prefix");
            }
            _origOptionsTable = null;
            _hasOrigOptionsTable = false;
        }
    }

    private bool ReplaceBgTilemap(int bgIndex, byte[] stripeData, out int assetIdx)
    {
        assetIdx = -1;
        var gameAsm = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => string.Equals(a.GetName().Name, "Triforge.Game", StringComparison.OrdinalIgnoreCase));
        var assets = gameAsm?.GetType("Triforge.ZeldaGame.Assets");
        if (assets == null)
            return false;

        const BindingFlags BF = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        var idxField = assets.GetField($"kBgTilemap_{bgIndex}_idx", BF);
        if (idxField == null)
            return false;

        assetIdx = Convert.ToInt32(idxField.GetValue(null));
        var ptrs = assets.GetField("g_asset_ptrs", BF)?.GetValue(null) as byte[][];
        var offs = assets.GetField("g_asset_offsets", BF)?.GetValue(null) as int[];
        var sizes = assets.GetField("g_asset_sizes", BF)?.GetValue(null) as uint[];
        if (ptrs == null || offs == null || sizes == null || assetIdx < 0 || assetIdx >= ptrs.Length)
            return false;

        if (!_origAssets.ContainsKey(assetIdx))
            _origAssets[assetIdx] = (ptrs[assetIdx], offs[assetIdx], sizes[assetIdx]);

        ptrs[assetIdx] = stripeData;
        offs[assetIdx] = 0;
        sizes[assetIdx] = (uint)stripeData.Length;
        return true;
    }

    private void SetOptionsTable(byte[] encodedBytes)
    {
        var gameAsm = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => string.Equals(a.GetName().Name, "Triforge.Game", StringComparison.OrdinalIgnoreCase));
        var vt = gameAsm?.GetType("Triforge.ZeldaGame.VersionTables");
        if (vt == null)
            return;

        const BindingFlags BF = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        var tables = vt.GetField("s_tables", BF)?.GetValue(null) as Dictionary<string, byte[]>;
        var made = vt.GetField("s_made", BF)?.GetValue(null) as Dictionary<string, object>;
        if (tables == null)
            return;

        if (!_hasOrigOptionsTable)
        {
            _origOptionsTable = tables.TryGetValue("kFileSelect_Options", out var existing) ? (byte[])existing.Clone() : null;
            _hasOrigOptionsTable = true;
        }

        tables["kFileSelect_Options"] = encodedBytes;
        made?.Remove("kFileSelect_Options");
        made?.Remove("kFileSelect_Options/prefix");
    }

    private static byte[] EncodeOptionsLabel(string cleanUpper)
    {
        var bytes = new List<byte>(cleanUpper.Length);
        foreach (char ch in cleanUpper)
        {
            if (OptionsEncodedByte.TryGetValue(ch, out byte b))
                bytes.Add(b);
        }
        return bytes.ToArray();
    }

    private static byte[] BuildStripeStream(params (ushort TopAddr, string Text, int Width)[] entries)
    {
        using var ms = new MemoryStream();
        foreach (var (topAddr, text, width) in entries)
        {
            WriteStripeRow(ms, topAddr, text, width, isBottom: false);
            WriteStripeRow(ms, (ushort)(topAddr + 32), text, width, isBottom: true);
        }
        ms.WriteByte(0xFF);
        return ms.ToArray();
    }

    private static void WriteStripeRow(MemoryStream ms, ushort addr, string text, int width, bool isBottom)
    {
        int byteLen = width * 2 - 1;
        ms.WriteByte((byte)(addr >> 8));
        ms.WriteByte((byte)(addr & 0xFF));
        ms.WriteByte((byte)(byteLen >> 8));
        ms.WriteByte((byte)(byteLen & 0xFF));

        for (int i = 0; i < width; i++)
        {
            char ch = i < text.Length ? text[i] : ' ';
            var (top, bottom) = GetTilePair(ch);
            ushort tile = isBottom ? bottom : top;

            ms.WriteByte((byte)(tile & 0xFF));
            ms.WriteByte((byte)(tile >> 8));
        }
    }

    private static (ushort Top, ushort Bottom) GetTilePair(char ch)
    {
        // Hardware SNES H+V flip (0xC000) of native '?' (0x6F/0x7F) and '!' (0xC1/0xD1) for crisp ¿ and ¡ at zero VRAM cost
        if (ch == '¿')
            return ((ushort)(Attr | 0xC000 | 0x7F), (ushort)(Attr | 0xC000 | 0x6F));
        if (ch == '¡')
            return ((ushort)(Attr | 0xC000 | 0xD1), (ushort)(Attr | 0xC000 | 0xC1));

        if (!CharTopTile.TryGetValue(ch, out byte topTile) || topTile == 0xA9)
            return (SpaceTile, SpaceTile);

        return ((ushort)(Attr | topTile), (ushort)(Attr | (byte)(topTile + 0x10)));
    }

    /// <summary>
    /// Runs at Frame.Ended during File Select / Copy / Erase / Name screens (modules 1..4):
    /// - Ensures native BgTilemap[2..4] + kFileSelect_Options patches remain active even if Assets loaded after Mod.Load().
    /// - Translates Copy/Erase dynamic prompts and the Register Name screen (ESCRIBE TU NOMBRE / FIN) in BG3 VRAM.
    /// </summary>
    public void UpdateVram()
    {
        if (_labels == null || !EnsureVramBound())
            return;

        byte mod = _getMainMod();
        if (mod is < 1 or > 4)
            return;

        // Re-apply native tilemap/table patches lazily if Assets.LoadAssets() ran after Mod.Load() or PortAdditions changed
        bool portAdditions = ReadPortAdditions();
        var assetPtrs = _getAssetPtrs?.Invoke();
        if (assetPtrs != null && (_patchedTm2 == null || _bg2AssetIdx < 0 || _bg2AssetIdx >= assetPtrs.Length
            || !ReferenceEquals(assetPtrs[_bg2AssetIdx], _patchedTm2) || _patchedPortAdditions != portAdditions))
            PatchNativeTables();

        var vram = _getVram();
        if (vram == null || vram.Length < 0x6800)
            return;

        // Module 1 (File Select): fallback header if BgTilemap[2] was drawn before lazy patching
        if (mod == 1)
        {
            ReplaceIfMatch(vram, 0x6065, "PLAYER  SELECT", Get("fileselect.title", "ELEGIR PARTIDA"), maxWidth: 15, clearAtLeast: 14, center: false);
            return;
        }

        // Copy File dynamic sub-prompts (kCopyFile_*)
        ReplaceIfMatch(vram, 0x6104, "<WHICH?>",    Get("fileselect.copyWhich",   "¿CUAL?"),    maxWidth: 11, clearAtLeast: 11, center: false);
        ReplaceIfMatch(vram, 0x6151, "<TO WHICH?>", Get("fileselect.copyToWhich", "¿A DONDE?"), maxWidth: 11, clearAtLeast: 11, center: true);
        ReplaceIfMatch(vram, 0x62C6, "COPY OK",     Get("fileselect.copyOk",      "¿COPIAR?"),  maxWidth: 18, clearAtLeast: 18, center: false);

        // Erase File dynamic confirmation (kKILLFile_*)
        ReplaceIfMatch(vram, 0x62C6, "ERASE THIS PLAYER", Get("fileselect.eraseConfirm", "¿BORRAR PARTIDA?"), maxWidth: 18, clearAtLeast: 18, center: false);

        // Register Name screen (BgTilemap[1]: title + all 3 END labels across character grid pages)
        ReplaceIfMatch(vram, 0x60A4, " REGISTER  YOUR  NAME ", Get("fileselect.register", "ESCRIBE TU NOMBRE"), maxWidth: 22, clearAtLeast: 22, center: true);
        string endLabel = Get("fileselect.end", "FIN");
        ReplaceIfMatch(vram, 0x62D2, "END", endLabel, maxWidth: 3, clearAtLeast: 3, center: false);
        ReplaceIfMatch(vram, 0x66CA, "END", endLabel, maxWidth: 3, clearAtLeast: 3, center: false);
        ReplaceIfMatch(vram, 0x66D6, "END", endLabel, maxWidth: 3, clearAtLeast: 3, center: false);
    }

    private static void ReplaceIfMatch(
        ushort[] vram,
        int topAddr,
        string expectedEnglish,
        string localized,
        int maxWidth,
        int clearAtLeast,
        bool center)
    {
        if (!MatchesTopRow(vram, topAddr, expectedEnglish))
            return;

        string clean = Clamp(Normalize(localized), maxWidth);
        int padLeft = center ? Math.Max(0, (maxWidth - clean.Length) / 2) : 0;
        int clearWidth = Math.Min(maxWidth, Math.Max(clearAtLeast, Math.Max(expectedEnglish.Length, padLeft + clean.Length)));
        int botAddr = topAddr + 32;

        for (int i = 0; i < clearWidth; i++)
        {
            int srcIdx = i - padLeft;
            char ch = (srcIdx >= 0 && srcIdx < clean.Length) ? clean[srcIdx] : ' ';
            var (top, bottom) = GetTilePair(ch);
            vram[topAddr + i] = top;
            vram[botAddr + i] = bottom;
        }
    }

    private static bool MatchesTopRow(ushort[] vram, int topAddr, string expected)
    {
        for (int i = 0; i < expected.Length; i++)
        {
            char ch = expected[i];
            if (!CharTopTile.TryGetValue(ch, out byte expectedTile))
                return false;

            byte actualTile = (byte)(vram[topAddr + i] & 0xFF);
            if (actualTile != expectedTile && !(ch == 'I' && actualTile == 0x08))
                return false;
        }
        return true;
    }

    private static string Clamp(string s, int max) => s.Length <= max ? s : s[..max];

    private string Get(string key, string fallback) =>
        _labels != null && _labels.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v : fallback;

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

    private bool ReadPortAdditions()
    {
        if (_getPortAdditions != null)
            return _getPortAdditions();

        var gameAsm = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => string.Equals(a.GetName().Name, "Triforge.Game", StringComparison.OrdinalIgnoreCase));
        var hostType = gameAsm?.GetType("Triforge.ZeldaGame.GameHost");
        var portProp = hostType?.GetProperty("PortAdditions", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        if (portProp != null)
            _getPortAdditions = () => portProp.GetValue(null) is true;

        return _getPortAdditions?.Invoke() ?? false;
    }

    private bool EnsureVramBound()
    {
        if (_vramBound)
            return _getMainMod != null && _getVram != null;

        _vramBound = true;
        var gameAsm = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => string.Equals(a.GetName().Name, "Triforge.Game", StringComparison.OrdinalIgnoreCase));
        if (gameAsm == null)
            return false;

        const BindingFlags BF = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        var ramType = gameAsm.GetType("Triforge.ZeldaGame.Ram");
        var rtlType = gameAsm.GetType("Triforge.ZeldaGame.ZeldaRtl");
        if (ramType == null || rtlType == null)
            return false;

        var f = ramType.GetField("main_module_index", BF);
        var p = ramType.GetProperty("main_module_index", BF);
        if (f != null) _getMainMod = () => Convert.ToByte(f.GetValue(null) ?? (byte)0);
        else if (p != null) _getMainMod = () => Convert.ToByte(p.GetValue(null) ?? (byte)0);

        var envProp = rtlType.GetProperty("Env", BF);
        var envField = rtlType.GetField("Env", BF);
        _getVram = () =>
        {
            var env = envProp != null ? envProp.GetValue(null) : envField?.GetValue(null);
            return env?.GetType().GetField("vram", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(env) as ushort[];
        };

        var assetsType = gameAsm.GetType("Triforge.ZeldaGame.Assets");
        var ptrsField = assetsType?.GetField("g_asset_ptrs", BF);
        if (ptrsField != null)
            _getAssetPtrs = () => ptrsField.GetValue(null) as byte[][];

        return _getMainMod != null && _getVram != null;
    }
}
