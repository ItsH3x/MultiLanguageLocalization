using System.Text;
using System.Text.RegularExpressions;

namespace TriforgeLocalization;

/// <summary>
/// Safeguard against SNES text-box line overflow.
/// When a dialogue contains explicit line-break tags ([1], [2], [3], [Scroll]),
/// Triforge's TextRegistry.LaidOut treats it as pre-formatted and skips auto-wrapping.
/// Any visible line longer than ~31-32 characters wraps back onto the same line and overlaps.
/// This helper preserves well-formatted dialogues untouched, and safely word-wraps any
/// overflowing manual-layout dialogue to at most 29 visible characters per line.
/// </summary>
public static class DialogueLayoutHelper
{
    public const int SafeLineMaxChars = 30;
    public const int WrapTargetChars = 29;
    public const int PlayerNameMaxChars = 6;
    public const int ButtonTokenEstimatedChars = 4;

    private static readonly Regex ManualLineBreakRegex = new(
        @"\[(?:1|2|3|Scroll)\]",
        RegexOptions.Compiled);

    private static readonly Regex SegmentDelimiterRegex = new(
        @"(\[Waitkey\]\[Scroll\]|\[Waitkey\]|\[Clear\]|\[Scroll\]|\[1\]|\[2\]|\[3\])",
        RegexOptions.Compiled);

    private static readonly Regex InlineTagRegex = new(
        @"\[[^\]]+\]|\{btn:[A-Za-z0-9_]+\}",
        RegexOptions.Compiled);

    private static readonly Regex LeadingControlTagsRegex = new(
        @"^(?:\[(?:Window \d+|Speed \d+|Position \d+|Color \d+|ScrollSpd \d+|Wait \d+|Sound \d+|NextPic)\])+",
        RegexOptions.Compiled);

    private static readonly Regex TrailingControlTagsRegex = new(
        @"(?:\[(?:Item|Choose\d?|Sound \d+|NextPic|Selchg|Wait \d+)\])+$",
        RegexOptions.Compiled);

    private static readonly Regex ZeroWidthTagRegex = new(
        @"^\[(?:Waitkey|Clear|Item|Choose\d?|Window \d+|Speed \d+|Position \d+|Color \d+|Sound \d+|Wait \d+|ScrollSpd \d+|NextPic|Selchg|Number \d+)\]$",
        RegexOptions.Compiled);

    /// <summary>
    /// Ensures that any dialogue with manual line-break tags has no visible line exceeding
    /// <see cref="SafeLineMaxChars"/> characters. Dialogues without manual line-break tags
    /// are returned unchanged so Triforge's native auto-wrapper handles them.
    /// </summary>
    public static string EnsureSafeLineLengths(string text)
    {
        if (string.IsNullOrEmpty(text) || !ManualLineBreakRegex.IsMatch(text))
            return text;

        if (!HasOverflowingLine(text))
            return text;

        return ReflowDialogue(text);
    }

    public static bool HasOverflowingLine(string text)
    {
        if (string.IsNullOrEmpty(text) || !ManualLineBreakRegex.IsMatch(text))
            return false;

        foreach (string line in ManualLineBreakRegex.Split(text))
        {
            if (VisibleLength(line) > SafeLineMaxChars)
                return true;
        }
        return false;
    }

    public static int VisibleLength(string line)
    {
        if (string.IsNullOrEmpty(line))
            return 0;

        int len = 0;
        int pos = 0;
        foreach (Match m in InlineTagRegex.Matches(line))
        {
            len += m.Index - pos;
            string token = m.Value;
            if (token.StartsWith("{btn:", StringComparison.Ordinal))
            {
                len += ButtonTokenEstimatedChars;
            }
            else if (string.Equals(token, "[Name]", StringComparison.Ordinal))
            {
                len += PlayerNameMaxChars;
            }
            else if (!ZeroWidthTagRegex.IsMatch(token))
            {
                len += 1;
            }
            pos = m.Index + m.Length;
        }
        len += line.Length - pos;
        return len;
    }

    private static string ReflowDialogue(string text)
    {
        var parts = SegmentDelimiterRegex.Split(text);
        var sb = new StringBuilder(text.Length + 32);

        int lineIndex = 0;
        bool pendingExplicitWaitkey = false;
        bool pendingClear = false;
        bool hasEmittedLine = false;

        for (int i = 0; i < parts.Length; i++)
        {
            string part = parts[i];
            if (string.IsNullOrEmpty(part))
                continue;

            if (part == "[Waitkey][Scroll]" || part == "[Waitkey]")
            {
                pendingExplicitWaitkey = true;
                continue;
            }

            if (part == "[Clear]")
            {
                pendingClear = true;
                pendingExplicitWaitkey = false;
                continue;
            }

            if (part is "[Scroll]" or "[1]" or "[2]" or "[3]")
                continue;

            var wrapped = WrapSegment(part);
            foreach (var (prefix, body, suffix) in wrapped)
            {
                if (hasEmittedLine)
                {
                    if (pendingClear)
                    {
                        sb.Append("[Clear]");
                        lineIndex = 0;
                        pendingClear = false;
                        pendingExplicitWaitkey = false;
                    }
                    else
                    {
                        AppendLineBreak(sb, lineIndex, pendingExplicitWaitkey);
                        pendingExplicitWaitkey = false;
                    }
                }
                else if (pendingClear)
                {
                    sb.Append("[Clear]");
                    pendingClear = false;
                }

                sb.Append(prefix);
                sb.Append(body);
                sb.Append(suffix);
                hasEmittedLine = true;
                lineIndex++;
            }
        }

        return sb.ToString();
    }

    private static void AppendLineBreak(StringBuilder sb, int nextLineIndex, bool explicitWaitkey)
    {
        if (nextLineIndex == 1)
        {
            sb.Append(explicitWaitkey ? "[Waitkey][2]" : "[2]");
        }
        else if (nextLineIndex == 2)
        {
            sb.Append(explicitWaitkey ? "[Waitkey][3]" : "[3]");
        }
        else if (explicitWaitkey || nextLineIndex % 3 == 0)
        {
            sb.Append("[Waitkey][Scroll]");
        }
        else
        {
            sb.Append("[Scroll]");
        }
    }

    private static List<(string Prefix, string Body, string Suffix)> WrapSegment(string segment)
    {
        string prefix = "";
        var leadMatch = LeadingControlTagsRegex.Match(segment);
        if (leadMatch.Success)
        {
            prefix = leadMatch.Value;
            segment = segment[leadMatch.Length..];
        }

        string suffix = "";
        var trailMatch = TrailingControlTagsRegex.Match(segment);
        if (trailMatch.Success)
        {
            suffix = trailMatch.Value;
            segment = segment[..^trailMatch.Length];
        }

        // Keep short segments intact (preserves intentional indentation such as choice arrows)
        if (VisibleLength(segment) <= WrapTargetChars)
        {
            return new List<(string, string, string)> { (prefix, segment, suffix) };
        }

        var words = segment.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return new List<(string, string, string)> { (prefix, "", suffix) };
        }

        var lines = new List<string>();
        string current = words[0];
        for (int i = 1; i < words.Length; i++)
        {
            string candidate = current + " " + words[i];
            if (VisibleLength(candidate) <= WrapTargetChars)
            {
                current = candidate;
            }
            else
            {
                lines.Add(current);
                current = words[i];
            }
        }
        lines.Add(current);

        var result = new List<(string, string, string)>(lines.Count);
        for (int i = 0; i < lines.Count; i++)
        {
            result.Add((
                i == 0 ? prefix : "",
                lines[i],
                i == lines.Count - 1 ? suffix : ""));
        }
        return result;
    }
}
