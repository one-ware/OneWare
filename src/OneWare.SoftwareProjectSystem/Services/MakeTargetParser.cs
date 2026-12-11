using System.Text;
using System.Text.RegularExpressions;

namespace OneWare.SoftwareProjectSystem.Services;

public static partial class MakeTargetParser
{
    private static readonly HashSet<string> SpecialTargets = new(StringComparer.Ordinal)
    {
        ".PHONY", ".SUFFIXES", ".DEFAULT", ".PRECIOUS", ".INTERMEDIATE", ".SECONDARY", ".SECONDEXPANSION",
        ".DELETE_ON_ERROR", ".IGNORE", ".LOW_RESOLUTION_TIME", ".SILENT", ".EXPORT_ALL_VARIABLES",
        ".NOTPARALLEL", ".ONESHELL", ".POSIX", ".WAIT"
    };

    public static IReadOnlyList<string> Parse(string text)
    {
        var targets = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var logicalLine = new StringBuilder();
        var inDefine = false;

        void AddTargets(string textToSplit)
        {
            foreach (var target in SplitWords(textToSplit))
                if (!SpecialTargets.Contains(target) && target.IndexOfAny(['%', '$', '=', '*', '?', '[']) < 0 &&
                    !target.Any(char.IsControl) && target.Length > 0 && seen.Add(target))
                    targets.Add(target);
        }

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (logicalLine.Length == 0 && line.StartsWith('\t')) continue;
            var trimmed = line.TrimStart();
            if (logicalLine.Length == 0 && DefineStart().IsMatch(trimmed))
            {
                inDefine = true;
                continue;
            }
            if (inDefine)
            {
                if (trimmed == "endef") inDefine = false;
                continue;
            }

            var continued = HasTrailingEscape(line);
            logicalLine.Append(continued ? line[..^1] : line);
            if (continued)
            {
                logicalLine.Append(' ');
                continue;
            }

            var source = StripComment(logicalLine.ToString()).Trim();
            logicalLine.Clear();
            if (source.Length == 0 || Directive().IsMatch(source) || Assignment().IsMatch(source)) continue;
            var colon = FindUnescapedColon(source);
            if (colon < 0) continue;

            var left = source[..colon].TrimEnd();
            if (left.EndsWith('&')) left = left[..^1].TrimEnd();
            if (left == ".PHONY")
            {
                var prerequisites = source[(colon + 1)..];
                var semicolon = prerequisites.IndexOf(';');
                AddTargets(semicolon >= 0 ? prerequisites[..semicolon] : prerequisites);
            }
            else AddTargets(left);
        }

        return targets;
    }

    private static bool HasTrailingEscape(string line)
    {
        var count = 0;
        for (var i = line.Length - 1; i >= 0 && line[i] == '\\'; i--) count++;
        return count % 2 != 0;
    }

    private static string StripComment(string line)
    {
        var escaped = false;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '#' && !escaped) return line[..i];
            escaped = line[i] == '\\' && !escaped;
        }
        return line;
    }

    private static int FindUnescapedColon(string line)
    {
        var escaped = false;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == ':' && !escaped) return i;
            escaped = line[i] == '\\' && !escaped;
        }
        return -1;
    }

    private static IEnumerable<string> SplitWords(string text)
    {
        var word = new StringBuilder();
        var closers = new Stack<char>();
        var dynamicWord = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '$')
            {
                dynamicWord = true;
                if (i + 1 < text.Length && text[i + 1] is '(' or '{')
                    closers.Push(text[++i] == '(' ? ')' : '}');
                else if (i + 1 < text.Length)
                    i++;
                continue;
            }
            if (closers.Count > 0)
            {
                if (c == closers.Peek()) closers.Pop();
                continue;
            }
            if (c == '\\' && i + 1 < text.Length)
            {
                word.Append(text[++i]);
            }
            else if (char.IsWhiteSpace(c))
            {
                if (!dynamicWord && word.Length > 0) yield return word.ToString();
                word.Clear();
                dynamicWord = false;
            }
            else word.Append(c);
        }
        if (!dynamicWord && closers.Count == 0 && word.Length > 0) yield return word.ToString();
    }

    [GeneratedRegex(@"^(?:(?:override|export|private)\s+)*define(?:\s|$)")]
    private static partial Regex DefineStart();

    [GeneratedRegex(@"^(?:-?include|sinclude|ifeq|ifneq|ifdef|ifndef|else|endif|export|unexport|vpath)(?:\s|$)")]
    private static partial Regex Directive();

    [GeneratedRegex(@"^(?:(?:override|export|private)\s+)*[^\s:=+?!]+\s*(?:::?=|[+?!]?=)")]
    private static partial Regex Assignment();
}
