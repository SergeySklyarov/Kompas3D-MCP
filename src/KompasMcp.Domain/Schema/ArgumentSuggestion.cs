using System.Text.RegularExpressions;

namespace KompasMcp.Domain.Schema;

/// <summary>One enum dictionary whose refused values must not receive a suggestion.</summary>
/// <remarks>INVARIANT: the values name destructive or irreversible actions, so a suggestion could steer a
/// client toward them. The dictionary is published with the field and its allowed values, not as a hint.
/// History: docs/decisions/contracts.md#did-you-mean</remarks>
public sealed record DangerousEnum(string Tool, string Field, IReadOnlySet<string> Values);

/// <summary>Nearest-name suggestions for refused argument names and enum values.</summary>
/// <remarks>INVARIANT: the matcher only names equal-best candidates within one normalized edit and never
/// substitutes them. The schema vocabulary is the only input; no COM or adapter name enters the hint.
/// History: docs/decisions/contracts.md#did-you-mean</remarks>
public static class ArgumentSuggestion
{
    /// <summary>The largest normalized distance that still earns a suggestion.</summary>
    public const double Threshold = 1.0;

    /// <summary>The response keeps at most this many equal-best names.</summary>
    public const int MaxSuggestions = 3;

    /// <summary>An unknown-field refusal lists the enclosing object's fields only up to this size.</summary>
    public const int AllowedListLimit = 20;

    private static readonly Regex Separators = new("[-_\\s]+", RegexOptions.Compiled);

    private static readonly string[] UnitSuffixes = { "_mm2", "_mm3", "_mm", "_deg" };

    /// <summary>The eleven enum dictionaries whose values must carry no suggestion.</summary>
    /// <remarks>TEST: DangerousEnumRows_ExistInPublishedSchemas checks every row against schemas/*.json.
    /// History: docs/decisions/contracts.md#did-you-mean</remarks>
    public static readonly IReadOnlyList<DangerousEnum> DangerousEnums = new[]
    {
        Row("kompas_close_document", "dirty_policy", "discard"),
        Row("kompas_checkpoint", "action", "drop", "restore"),
        Row("kompas_edit_sketch", "mode", "replace", "delete_entities"),
        Row("kompas_edit_sketch_entity", "action", "delete"),
        Row("kompas_extrude", "operation", "cut"),
        Row("kompas_rotated", "operation", "cut"),
        Row("kompas_boolean", "operation", "difference", "intersect"),
        Row("kompas_delete_faces", "mode", "open_shell", "keep_body"),
        Row("kompas_cut_by_plane", "keep_side", "positive", "negative"),
        Row("kompas_update_feature", "operation", "difference", "intersect"),
        Row("kompas_update_feature", "keep_side", "positive", "negative"),
    };

    /// <summary>Whether this tool field is one of the dictionaries without value suggestions.</summary>
    public static bool IsDangerousEnum(string? tool, string field) =>
        tool is not null
        && DangerousEnums.Any(row => string.Equals(row.Tool, tool, StringComparison.Ordinal)
            && string.Equals(row.Field, field, StringComparison.Ordinal));

    /// <summary>Normalize case and the separator run around hyphens, spaces and underscores.</summary>
    public static string Normalize(string value) =>
        Separators.Replace(value.Trim().ToLowerInvariant(), "_").Trim('_');

    /// <summary>The typo distance after folding a unit suffix or a simple singular/plural to zero.</summary>
    public static double EffectiveDistance(string given, string candidate)
    {
        var left = Normalize(given);
        var right = Normalize(candidate);
        if (left.Length == 0 || right.Length == 0)
        {
            return double.PositiveInfinity;
        }

        if (string.Equals(left, right, StringComparison.Ordinal))
        {
            return 0d;
        }

        var (leftBase, leftUnit) = SplitUnit(left);
        var (rightBase, rightUnit) = SplitUnit(right);
        if (string.Equals(leftBase, rightBase, StringComparison.Ordinal)
            && (leftUnit.Length > 0 || rightUnit.Length > 0))
        {
            return 0d;
        }

        if (PluralEqual(leftBase, rightBase))
        {
            return 0d;
        }

        return Damerau(left, right);
    }

    /// <summary>Hints for several rejected names against one vocabulary, in name order and bounded.</summary>
    /// <remarks>INVARIANT: each rejected name uses <see cref="Suggest"/>; a hint never crosses the
    /// vocabulary of another mode or layer. History: docs/decisions/contracts.md#did-you-mean</remarks>
    public static IReadOnlyList<string> SuggestAll(
        IEnumerable<string> given, IEnumerable<string> candidates)
    {
        return given
            .SelectMany(name => Suggest(name, candidates))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .Take(MaxSuggestions)
            .ToArray();
    }

    /// <summary>Publish <c>did_you_mean</c> only when at least one candidate is inside the threshold.</summary>
    /// <remarks>INVARIANT: an empty hint list is absent from the answer, not an empty array.
    /// History: docs/decisions/contracts.md#did-you-mean</remarks>
    public static void AddHints(
        IDictionary<string, object?> details, IEnumerable<string> given, IEnumerable<string> candidates)
    {
        var hints = SuggestAll(given, candidates);
        if (hints.Count > 0)
        {
            details["did_you_mean"] = hints;
        }
    }

    /// <summary>Publish <c>available_names</c> only when the whole vocabulary fits the list limit.</summary>
    /// <remarks>INVARIANT: a longer vocabulary is represented by hints alone, never by a truncated list.
    /// History: docs/decisions/contracts.md#did-you-mean</remarks>
    public static void AddAvailableNames(
        IDictionary<string, object?> details, IEnumerable<string> names)
    {
        var list = names.ToArray();
        if (list.Length <= AllowedListLimit)
        {
            details["available_names"] = list;
        }
    }

    /// <summary>All equal-best candidates within the threshold, in name order and at most three.</summary>
    /// <remarks>INVARIANT: no candidate is returned when the best distance is above the threshold, and
    /// an empty result means the caller publishes no <c>did_you_mean</c> field at all.
    /// History: docs/decisions/contracts.md#did-you-mean</remarks>
    public static IReadOnlyList<string> Suggest(
        string? given, IEnumerable<string> candidates, double threshold = Threshold)
    {
        if (string.IsNullOrWhiteSpace(given))
        {
            return Array.Empty<string>();
        }

        var source = Normalize(given);
        if (source.Length == 0)
        {
            return Array.Empty<string>();
        }

        var scored = new List<(double Score, string Name)>();
        foreach (var candidate in candidates)
        {
            if (string.Equals(Normalize(candidate), source, StringComparison.Ordinal))
            {
                continue;
            }

            var score = EffectiveDistance(given, candidate);
            if (!double.IsPositiveInfinity(score))
            {
                scored.Add((score, candidate));
            }
        }

        if (scored.Count == 0)
        {
            return Array.Empty<string>();
        }

        var best = scored.Min(item => item.Score);
        if (best > threshold)
        {
            return Array.Empty<string>();
        }

        return scored
            .Where(item => item.Score == best)
            .Select(item => item.Name)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .Take(MaxSuggestions)
            .ToArray();
    }

    private static DangerousEnum Row(string tool, string field, params string[] values) =>
        new(tool, field, new HashSet<string>(values, StringComparer.Ordinal));

    private static (string Base, string Unit) SplitUnit(string value)
    {
        foreach (var suffix in UnitSuffixes)
        {
            if (value.EndsWith(suffix, StringComparison.Ordinal) && value.Length > suffix.Length)
            {
                return (value[..^suffix.Length], suffix);
            }
        }

        return (value, string.Empty);
    }

    private static bool PluralEqual(string left, string right)
    {
        if (string.Equals(left, right, StringComparison.Ordinal))
        {
            return false;
        }

        var shorter = left.Length <= right.Length ? left : right;
        var longer = left.Length <= right.Length ? right : left;
        if (shorter.Length == 0)
        {
            return false;
        }

        if (longer.Length == shorter.Length + 1
            && longer.EndsWith(shorter + "s", StringComparison.Ordinal))
        {
            return true;
        }

        return longer.Length == shorter.Length + 2
            && (shorter.EndsWith("s", StringComparison.Ordinal)
                || shorter.EndsWith("x", StringComparison.Ordinal)
                || shorter.EndsWith("z", StringComparison.Ordinal)
                || shorter.EndsWith("ch", StringComparison.Ordinal)
                || shorter.EndsWith("sh", StringComparison.Ordinal))
            && longer.EndsWith(shorter + "es", StringComparison.Ordinal);
    }

    private static int Damerau(string left, string right)
    {
        var n = left.Length;
        var m = right.Length;
        var grid = new int[n + 1, m + 1];
        for (var i = 0; i <= n; i++)
        {
            grid[i, 0] = i;
        }

        for (var j = 0; j <= m; j++)
        {
            grid[0, j] = j;
        }

        for (var i = 1; i <= n; i++)
        {
            for (var j = 1; j <= m; j++)
            {
                var cost = left[i - 1] == right[j - 1] ? 0 : 1;
                grid[i, j] = Math.Min(
                    Math.Min(grid[i - 1, j] + 1, grid[i, j - 1] + 1),
                    grid[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && left[i - 1] == right[j - 2] && left[i - 2] == right[j - 1])
                {
                    grid[i, j] = Math.Min(grid[i, j], grid[i - 2, j - 2] + 1);
                }
            }
        }

        return grid[n, m];
    }
}
