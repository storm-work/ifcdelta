using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace IfcDelta.Evals;

/// <summary>evals/ask-the-diff.json.</summary>
public sealed record EvalSet(Dictionary<string, SamplePair> Diffs, List<EvalQuestion> Questions)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { ReadCommentHandling = JsonCommentHandling.Skip };

    public static EvalSet Load(string path)
    {
        var set = JsonSerializer.Deserialize<EvalSet>(File.ReadAllText(path), Json) ?? throw new InvalidDataException("Empty eval set.");
        var bad = set.Questions.Where(q => !set.Diffs.ContainsKey(q.Diff)).Select(q => q.Id).ToList();
        if (bad.Count > 0)
        {
            throw new InvalidDataException($"Unknown diff in: {string.Join(", ", bad)}");
        }

        var duplicates = set.Questions.GroupBy(q => q.Id).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        return duplicates.Count > 0 ? throw new InvalidDataException($"Duplicate ids: {string.Join(", ", duplicates)}") : set;
    }
}

/// <summary>Two IFC files (paths relative to the repository root) compared as one diff.</summary>
public sealed record SamplePair(string V1, string V2);

public sealed record Turn(string Role, string Text);

/// <summary>One question and its deterministic checks (no LLM judge).</summary>
public sealed record EvalQuestion(
    string Id,
    string Diff,
    string Question,
    List<Turn>? History = null,
    List<string>? MustCall = null,
    List<string>? MustContain = null,
    List<string>? MustNotContain = null,
    List<string>? MustLink = null,
    bool MustNotLink = false);

/// <summary>What the API answered (POST /api/diffs/{id}/ask).</summary>
public sealed record AskReply(string Answer, List<string> Elements, List<AskTool> Tools, string Model, long? Tokens);

public sealed record AskTool(string Name, string Arguments, string Summary);

public static partial class Scoring
{
    /// <summary>Relative tolerance for numeric facts (0.6 matches 0.600 and 0.5999; 3.6886 matches 3.69 but not 3.7).</summary>
    public const double NumberTolerance = 0.001;

    /// <summary>The failed checks; empty = pass.</summary>
    public static List<string> Check(EvalQuestion q, AskReply reply)
    {
        var failures = new List<string>();
        var called = reply.Tools.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);

        foreach (var entry in q.MustCall ?? [])
        {
            if (!Alternatives(entry).Any(called.Contains))
            {
                failures.Add($"did not call {entry}");
            }
        }

        foreach (var entry in q.MustContain ?? [])
        {
            if (!Alternatives(entry).Any(a => Contains(reply.Answer, a)))
            {
                failures.Add($"missing \"{entry}\"");
            }
        }

        foreach (var entry in q.MustNotContain ?? [])
        {
            if (reply.Answer.Contains(entry, StringComparison.OrdinalIgnoreCase))
            {
                failures.Add($"contains \"{entry}\"");
            }
        }

        foreach (var id in q.MustLink ?? [])
        {
            if (!reply.Elements.Contains(id, StringComparer.Ordinal))
            {
                failures.Add($"did not link {id}");
            }
        }

        if (q.MustNotLink && reply.Elements.Count > 0)
        {
            failures.Add($"linked {string.Join(", ", reply.Elements)}");
        }

        return failures;
    }

    private static IEnumerable<string> Alternatives(string entry) => entry.Split('|');

    /// <summary>A number matches any number in the answer within <see cref="NumberTolerance"/>; text matches case-insensitively.</summary>
    internal static bool Contains(string answer, string expected)
    {
        if (double.TryParse(expected, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            return Numbers(answer).Any(n => Math.Abs(n - number) <= NumberTolerance * Math.Max(1, Math.Abs(number)));
        }

        return answer.Contains(expected, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Numbers in the text, ignoring the digits inside GlobalIds and thousands separators ("1,102" = 1102).</summary>
    internal static IEnumerable<double> Numbers(string text)
    {
        var withoutIds = GlobalId().Replace(text, " ");
        var plain = ThousandsSeparator().Replace(withoutIds, "");
        return NumberPattern().Matches(plain).Select(m => double.Parse(m.Value.Replace('\u2212', '-'), CultureInfo.InvariantCulture));
    }

    [GeneratedRegex(@"(?<![0-9A-Za-z_$])[0-9A-Za-z_$]{22}(?![0-9A-Za-z_$])")]
    private static partial Regex GlobalId();

    [GeneratedRegex(@"(?<=\d),(?=\d{3}(?!\d))")]
    private static partial Regex ThousandsSeparator();

    [GeneratedRegex(@"(?<![\w.])[-\u2212]?\d+(?:\.\d+)?")]
    private static partial Regex NumberPattern();
}
