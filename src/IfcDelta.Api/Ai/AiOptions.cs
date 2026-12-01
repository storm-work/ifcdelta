namespace IfcDelta.Api.Ai;

/// <summary>Settings for "ask the diff" (section <c>Ai</c>). See docs/DESIGN.md and ADR 0004.</summary>
public sealed class AiOptions
{
    public const string Section = "Ai";

    /// <summary>Tried in order; a busy (429) or failing (5xx) provider falls through to the next one.</summary>
    public List<AiProviderOptions> Providers { get; set; } = [];

    /// <summary>Model calls that may request tools; the call after that must answer.</summary>
    public int MaxToolRounds { get; set; } = 4;

    /// <summary>Output-token cap per model call (includes the model's reasoning tokens).</summary>
    public int MaxOutputTokens { get; set; } = 800;

    /// <summary>Whole question, all rounds included.</summary>
    public int TimeoutSeconds { get; set; } = 45;

    /// <summary>Questions per UTC day for all visitors together. 0 = unlimited. Counted in memory.</summary>
    public int DailyQuestionLimit { get; set; } = 300;

    public int MaxQuestionLength { get; set; } = 500;
}

/// <summary>An OpenAI-compatible Chat Completions endpoint (Groq, OpenAI, Gemini's OpenAI endpoint, ...).</summary>
public sealed class AiProviderOptions
{
    public string Name { get; set; } = "";

    public string BaseUrl { get; set; } = "";

    public string Model { get; set; } = "";

    /// <summary>Name of the environment variable / config key that holds the API key (never the key itself).</summary>
    public string ApiKeyEnv { get; set; } = "";
}
