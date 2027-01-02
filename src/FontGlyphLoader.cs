using Triforge.Api;

namespace TriforgeLocalization;

/// <summary>
/// Loads custom 8x16 pixel-art glyphs from font.json and auto-generates native inverted punctuation (¡, ¿)
/// directly from the game's own '!' and '?' glyphs so colors, outline, and stroke match pixel-for-pixel.
/// </summary>
public static class FontGlyphLoader
{
    public static int Apply(FontFile font, Action<string> logWarning)
    {
        var (fill, outline) = DetectFontColors();
        int added = 0;

        // Auto-generate pixel-perfect ¡ and ¿ by rotating the game's own '!' and '?' 180 degrees
        // (unless the language's font.json explicitly overrides them).
        var customKeys = font?.Glyphs?.Keys ?? Enumerable.Empty<string>();
        var customSet = new HashSet<char>(customKeys.Where(k => !string.IsNullOrEmpty(k)).Select(k => k[0]));

        if (!customSet.Contains('¡') && TryRegisterRotatedGlyph('!', '¡', flipX: false, shiftDown: 2))
            added++;

        if (!customSet.Contains('¿') && TryRegisterRotatedGlyph('?', '¿', flipX: true, shiftDown: 2))
            added++;

        if (font?.Glyphs == null || font.Glyphs.Count == 0)
            return added;

        foreach (var (key, entry) in font.Glyphs)
        {
            if (string.IsNullOrEmpty(key) || entry?.Rows == null)
                continue;

            char ch = key[0];
            var pixels = ParseGrid(entry.Rows, key, fill, outline, logWarning);
            if (pixels == null)
                continue;

            int width = Math.Clamp(entry.Width, 1, 8);
            if (Game.Graphics.Font.HasLetter(ch))
                Game.Graphics.Font.Redraw(ch, pixels, width);
            else
                Game.Graphics.Font.Add(ch, pixels, width);

            added++;
        }

        return added;
    }

    private static bool TryRegisterRotatedGlyph(char sourceChar, char targetChar, bool flipX, int shiftDown)
    {
        if (!Game.Graphics.Font.HasLetter(sourceChar))
            return false;

        var src = Game.Graphics.Font.Letter(sourceChar);
        if (src == null || src.Length != 8 * 16)
            return false;

        // Find bounding box of non-empty pixels in the source glyph
        int minX = 8, maxX = -1, minY = 16, maxY = -1;
        for (int y = 0; y < 16; y++)
        {
            for (int x = 0; x < 8; x++)
            {
                if (src[y * 8 + x] != 0)
                {
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
        }

        if (maxX < minX || maxY < minY)
            return false;

        var dst = new byte[8 * 16];
        for (int y = minY; y <= maxY; y++)
        {
            int dstY = (maxY - (y - minY)) + shiftDown;
            if (dstY < 0 || dstY >= 16)
                continue;

            for (int x = minX; x <= maxX; x++)
            {
                byte v = src[y * 8 + x];
                if (v == 0)
                    continue;

                int dstX = flipX ? (maxX - (x - minX)) : x;
                if (dstX >= 0 && dstX < 8)
                    dst[dstY * 8 + dstX] = v;
            }
        }

        int width = Math.Clamp(maxX + 2, 3, 8);
        Game.Graphics.Font.Add(targetChar, dst, width);
        return true;
    }

    /// <summary>
    /// Detects which 2-bit palette index (1, 2, or 3) is the outline vs inner fill from the game's own 'A' glyph.
    /// </summary>
    private static (byte Fill, byte Outline) DetectFontColors()
    {
        if (!Game.Graphics.Font.HasLetter('A'))
            return (2, 1);

        var px = Game.Graphics.Font.Letter('A');
        if (px == null || px.Length != 8 * 16)
            return (2, 1);

        var counts = new int[4];
        foreach (byte v in px)
            counts[v & 3]++;

        // In ALttP's font, the outline surrounds every stroke so it has the highest non-zero pixel count.
        byte outline = 1;
        for (byte v = 2; v < 4; v++)
            if (counts[v] > counts[outline]) outline = v;

        byte fill = (byte)(outline == 1 ? 2 : 1);
        int best = -1;
        for (byte v = 1; v < 4; v++)
        {
            if (v != outline && counts[v] > best)
            {
                best = counts[v];
                fill = v;
            }
        }

        return (fill, outline);
    }

    private static byte[] ParseGrid(string[] rows, string key, byte fill, byte outline, Action<string> logWarning)
    {
        if (rows.Length != 16)
        {
            logWarning?.Invoke($"Glyph '{key}' must have exactly 16 rows (found {rows.Length}).");
            return null;
        }

        var pixels = new byte[8 * 16];
        bool hasExplicitOutline = false;

        for (int y = 0; y < 16; y++)
        {
            var row = rows[y] ?? "";
            for (int x = 0; x < 8; x++)
            {
                char c = x < row.Length ? row[x] : '.';
                if (c is 'o' or 's')
                    hasExplicitOutline = true;

                pixels[y * 8 + x] = c switch
                {
                    '#' => fill,
                    'o' => outline,
                    's' => 3,
                    '1' => 1,
                    '2' => 2,
                    '3' => 3,
                    _ => 0
                };
            }
        }

        // If the author drew only '#' (fill), automatically add a 1px outline around it to match the game's font.
        if (!hasExplicitOutline)
        {
            var outlined = (byte[])pixels.Clone();
            for (int y = 0; y < 16; y++)
            {
                for (int x = 0; x < 8; x++)
                {
                    if (pixels[y * 8 + x] != fill)
                        continue;

                    for (int dy = -1; dy <= 1; dy++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, ny = y + dy;
                            if (nx >= 0 && nx < 8 && ny >= 0 && ny < 16 && outlined[ny * 8 + nx] == 0)
                                outlined[ny * 8 + nx] = outline;
                        }
                    }
                }
            }
            return outlined;
        }

        return pixels;
    }
}
