using System.Text.RegularExpressions;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>INVARIANT: every <c>NamedCheck</c> in the product source names its expectation, so
/// <c>passed=false</c> always states what was expected.</summary>
/// <remarks>Both constructor spellings are checked: <c>new NamedCheck(...)</c> and the target-typed
/// <c>new(...)</c> inside a <c>List&lt;NamedCheck&gt;</c> initializer. LIMIT: the guard reads the source,
/// so it sees the presence of the argument and not its wording.
/// History: docs/decisions/contracts.md#read-check-expectation</remarks>
public sealed class NamedCheckExpectationGuardTests
{
    private static readonly Regex ExplicitNamedCheck = new(@"new\s+NamedCheck\s*\(", RegexOptions.Compiled);
    private static readonly Regex TypedCheckList = new(
        @"new\s+List<NamedCheck>\s*(?:\([^)]*\))?\s*\{", RegexOptions.Compiled);
    private static readonly Regex TypedNew = new(@"(?<![A-Za-z0-9_])new\s*\(", RegexOptions.Compiled);
    private static readonly Regex ExpectedArgument = new(@"^\s*Expected\s*:", RegexOptions.Compiled);

    private static readonly string RepoRoot = FindRepoRoot();

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "KompasMcp.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("KompasMcp.sln не найден выше " + AppContext.BaseDirectory);
    }

    private static IEnumerable<string> SourceFiles() =>
        Directory.EnumerateFiles(Path.Combine(RepoRoot, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}",
                StringComparison.Ordinal));

    [Fact]
    public void EveryNamedCheckInSource_NamesItsExpectation()
    {
        var offenders = new List<string>();
        foreach (var path in SourceFiles())
        {
            var file = Path.GetFileName(path);
            var original = File.ReadAllText(path);
            var code = CodeOnly(original);

            foreach (Match match in ExplicitNamedCheck.Matches(code))
            {
                var open = match.Index + match.Length - 1;
                if (!HasExpected(Arguments(code, open)))
                {
                    offenders.Add($"{file}:{LineOf(code, match.Index)} — new NamedCheck без Expected");
                }
            }

            foreach (Match list in TypedCheckList.Matches(code))
            {
                var openBrace = list.Index + list.Length - 1;
                var closeBrace = MatchingBrace(code, openBrace);
                var body = code.Substring(openBrace, closeBrace - openBrace + 1);
                foreach (Match typed in TypedNew.Matches(body))
                {
                    var open = openBrace + typed.Index + typed.Length - 1;
                    if (!StartsWithStringLiteral(original, open + 1))
                    {
                        continue;
                    }

                    if (!HasExpected(Arguments(code, open)))
                    {
                        offenders.Add($"{file}:{LineOf(code, open)} — new(...) без Expected");
                    }
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "у проверки ответа нет названного expected: " + string.Join("; ", offenders));
    }

    private static bool HasExpected(IReadOnlyList<string> args) =>
        args.Count >= 4 || args.Any(arg => ExpectedArgument.IsMatch(arg));

    private static bool StartsWithStringLiteral(string text, int start)
    {
        var i = start;
        while (i < text.Length && char.IsWhiteSpace(text[i]))
        {
            i++;
        }

        if (i >= text.Length)
        {
            return false;
        }

        var c = text[i];
        if (c == '"')
        {
            return true;
        }

        if (c == '$' && i + 1 < text.Length && text[i + 1] == '"')
        {
            return true;
        }

        if (c == '@' && i + 1 < text.Length && text[i + 1] == '"')
        {
            return true;
        }

        return c == '$' && i + 2 < text.Length && text[i + 1] == '@' && text[i + 2] == '"'
            || c == '@' && i + 2 < text.Length && text[i + 1] == '$' && text[i + 2] == '"';
    }

    private static List<string> Arguments(string code, int open)
    {
        var args = new List<string>();
        var depth = 0;
        var start = open + 1;
        var i = open;
        for (; i < code.Length; i++)
        {
            var c = code[i];
            if (c is '(' or '[' or '{')
            {
                depth++;
            }
            else if (c is ')' or ']' or '}')
            {
                depth--;
                if (depth == 0)
                {
                    break;
                }
            }
            else if (c == ',' && depth == 1)
            {
                args.Add(code.Substring(start, i - start));
                start = i + 1;
            }
        }

        args.Add(code.Substring(start, Math.Max(0, Math.Min(i, code.Length) - start)));
        return args;
    }

    private static int MatchingBrace(string code, int open)
    {
        var depth = 0;
        for (var i = open; i < code.Length; i++)
        {
            if (code[i] == '{')
            {
                depth++;
            }
            else if (code[i] == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return i;
                }
            }
        }

        return code.Length - 1;
    }

    private static int LineOf(string text, int index) => text.AsSpan(0, index).Count('\n') + 1;

    /// <summary>Source with comments and string literals blanked; length and line breaks stay, so a
    /// failure names the real line and no brace inside a string is read as code.</summary>
    private static string CodeOnly(string text)
    {
        var chars = text.ToCharArray();
        var i = 0;
        while (i < chars.Length)
        {
            var c = chars[i];
            if (c == '/' && i + 1 < chars.Length && chars[i + 1] == '/')
            {
                while (i < chars.Length && chars[i] != '\n')
                {
                    chars[i++] = ' ';
                }

                continue;
            }

            if (c == '/' && i + 1 < chars.Length && chars[i + 1] == '*')
            {
                Blank(chars, i, i + 2);
                i += 2;
                while (i < chars.Length && !(chars[i] == '*' && i + 1 < chars.Length && chars[i + 1] == '/'))
                {
                    if (chars[i] != '\n' && chars[i] != '\r')
                    {
                        chars[i] = ' ';
                    }

                    i++;
                }

                if (i < chars.Length)
                {
                    Blank(chars, i, Math.Min(chars.Length, i + 2));
                    i = Math.Min(chars.Length, i + 2);
                }

                continue;
            }

            if (c == '\'')
            {
                var end = ScanChar(text, i);
                Blank(chars, i, end);
                i = end;
                continue;
            }

            var start = i;
            var quote = -1;
            var verbatim = false;
            var interpolated = false;
            if (c == '"')
            {
                quote = i;
            }
            else if (c == '@' && i + 1 < chars.Length && chars[i + 1] == '"')
            {
                quote = i + 1;
                verbatim = true;
            }
            else if (c == '$' && i + 1 < chars.Length && chars[i + 1] == '"')
            {
                quote = i + 1;
                interpolated = true;
            }
            else if (c == '$' && i + 2 < chars.Length && chars[i + 1] == '@' && chars[i + 2] == '"')
            {
                quote = i + 2;
                verbatim = true;
                interpolated = true;
            }
            else if (c == '@' && i + 2 < chars.Length && chars[i + 1] == '$' && chars[i + 2] == '"')
            {
                quote = i + 2;
                verbatim = true;
                interpolated = true;
            }

            if (quote < 0)
            {
                i++;
                continue;
            }

            var literalEnd = ScanString(text, quote, verbatim, interpolated);
            Blank(chars, start, literalEnd);
            i = literalEnd;
        }

        return new string(chars);
    }

    private static void Blank(char[] chars, int from, int to)
    {
        for (var k = Math.Max(0, from); k < Math.Min(chars.Length, to); k++)
        {
            if (chars[k] != '\n' && chars[k] != '\r')
            {
                chars[k] = ' ';
            }
        }
    }

    private static int ScanChar(string text, int quote)
    {
        var i = quote + 1;
        while (i < text.Length)
        {
            if (text[i] == '\\')
            {
                i += 2;
                continue;
            }

            if (text[i] == '\'')
            {
                return i + 1;
            }

            i++;
        }

        return i;
    }

    private static int ScanString(string text, int quote, bool verbatim, bool interpolated)
    {
        var run = 0;
        while (quote + run < text.Length && text[quote + run] == '"')
        {
            run++;
        }

        if (run >= 3)
        {
            var close = text.IndexOf(new string('"', run), quote + run, StringComparison.Ordinal);
            return close < 0 ? text.Length : close + run;
        }

        var i = quote + 1;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '\\' && !verbatim)
            {
                i += 2;
                continue;
            }

            if (c == '"')
            {
                if (verbatim && i + 1 < text.Length && text[i + 1] == '"')
                {
                    i += 2;
                    continue;
                }

                return i + 1;
            }

            if (interpolated && c == '{')
            {
                if (i + 1 < text.Length && text[i + 1] == '{')
                {
                    i += 2;
                    continue;
                }

                i = ScanInterpolation(text, i + 1);
                continue;
            }

            if (interpolated && c == '}' && i + 1 < text.Length && text[i + 1] == '}')
            {
                i += 2;
                continue;
            }

            i++;
        }

        return i;
    }

    private static int ScanInterpolation(string text, int i)
    {
        var depth = 1;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '\'')
            {
                i = ScanChar(text, i);
                continue;
            }

            if (c == '"')
            {
                i = ScanString(text, i, false, false);
                continue;
            }

            if (c == '@' && i + 1 < text.Length && text[i + 1] == '"')
            {
                i = ScanString(text, i + 1, true, false);
                continue;
            }

            if (c == '$' && i + 1 < text.Length && text[i + 1] == '"')
            {
                i = ScanString(text, i + 1, false, true);
                continue;
            }

            if (c == '$' && i + 2 < text.Length && text[i + 1] == '@' && text[i + 2] == '"')
            {
                i = ScanString(text, i + 2, true, true);
                continue;
            }

            if (c == '@' && i + 2 < text.Length && text[i + 1] == '$' && text[i + 2] == '"')
            {
                i = ScanString(text, i + 2, true, true);
                continue;
            }

            if (c == '{')
            {
                depth++;
            }
            else if (c == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return i + 1;
                }
            }

            i++;
        }

        return i;
    }
}
