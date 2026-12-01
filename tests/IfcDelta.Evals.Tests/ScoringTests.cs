namespace IfcDelta.Evals.Tests;

public class ScoringTests
{
    private const string Door = "2cXV28XOjE6f6irgi0COgC";

    private static AskReply Reply(string answer, string[]? tools = null, string[]? elements = null) =>
        new(answer, [.. elements ?? []], [.. (tools ?? []).Select(t => new AskTool(t, "{}", ""))], "groq/model", 1000);

    [Fact]
    public void Passes_when_every_check_holds()
    {
        var q = new EvalQuestion("x", "d", "q", MustCall: ["find_changes|get_element_changes"], MustContain: [Door, "ei30", "0.6|600"],
            MustNotContain: ["EI60"], MustLink: [Door]);

        Assert.Empty(Scoring.Check(q, Reply($"Door {Door} moved 600 mm and is now EI30.", ["get_element_changes"], [Door])));
    }

    [Fact]
    public void Reports_each_failed_check()
    {
        var q = new EvalQuestion("x", "d", "q", MustCall: ["find_changes"], MustContain: ["EI30"], MustNotContain: ["EI60"], MustLink: [Door]);

        var failures = Scoring.Check(q, Reply("It is EI60.", ["get_diff_summary"]));

        Assert.Equal(["did not call find_changes", "missing \"EI30\"", "contains \"EI60\"", $"did not link {Door}"], failures);
    }

    [Fact]
    public void Must_not_link_fails_on_any_link() =>
        Assert.Single(Scoring.Check(new EvalQuestion("x", "d", "q", MustNotLink: true), Reply("Not found.", elements: [Door])));

    [Theory]
    [InlineData("moved 0.60 m", "0.6", true)]
    [InlineData("moved 0.6 m", "0.61", false)]
    [InlineData("U = 3.69", "3.6886", true)] // rounding is fine
    [InlineData("U = 3.7", "3.6886", false)] // within 0.1%, not more
    [InlineData("1,102 unchanged", "1102", true)]
    [InlineData("rated EI30", "30", false)] // a number inside a word is not a number
    [InlineData("element 2cXV28XOjE6f6irgi0COgC", "28", false)] // digits inside a GlobalId are not numbers
    [InlineData("Level 1 has 10 changes", "10", true)]
    [InlineData("FireRating EI30", "firerating", true)]
    public void Matches_numbers_with_tolerance_and_text_ignoring_case(string answer, string expected, bool match) =>
        Assert.Equal(match, Scoring.Contains(answer, expected));

    [Fact]
    public void The_shipped_eval_set_is_valid()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir!.FullName, "IfcDelta.slnx")))
        {
            dir = dir.Parent;
        }

        var set = EvalSet.Load(Path.Combine(dir.FullName, "evals", "ask-the-diff.json"));

        Assert.Equal(18, set.Questions.Count);
        Assert.All(set.Diffs.Values, p => Assert.True(File.Exists(Path.Combine(dir.FullName, p.V1)) && File.Exists(Path.Combine(dir.FullName, p.V2))));
        Assert.All(set.Questions, q => Assert.True((q.MustContain?.Count ?? 0) + (q.MustNotContain?.Count ?? 0) > 0, q.Id));
    }
}
