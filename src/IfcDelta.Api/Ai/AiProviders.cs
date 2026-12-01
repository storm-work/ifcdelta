using System.ClientModel;
using System.ClientModel.Primitives;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OpenAI;
using OpenAI.Chat;

namespace IfcDelta.Api.Ai;

/// <summary>One configured model behind the provider-neutral <see cref="IChatClient"/>.</summary>
public sealed record AiProvider(string Name, string Model, IChatClient Client);

/// <summary>The providers "ask the diff" may use, in order. Empty = the feature is off.</summary>
public interface IAiProviders
{
    IReadOnlyList<AiProvider> All { get; }
}

/// <summary>Builds clients from <see cref="AiOptions.Providers"/>, skipping entries whose API key is not set.</summary>
public sealed class ConfiguredAiProviders : IAiProviders, IDisposable
{
    public ConfiguredAiProviders(IOptions<AiOptions> options, IConfiguration config, ILogger<ConfiguredAiProviders> logger)
    {
        var list = new List<AiProvider>();
        foreach (var p in options.Value.Providers)
        {
            var key = config[p.ApiKeyEnv];
            if (string.IsNullOrWhiteSpace(key) || key.Contains('<', StringComparison.Ordinal) || key.EndsWith("...", StringComparison.Ordinal))
            {
                continue;
            }

            var client = new ChatClient(p.Model, new ApiKeyCredential(key.Trim().Trim('\'', '"')), new OpenAIClientOptions
            {
                Endpoint = new Uri(p.BaseUrl),
                RetryPolicy = new ClientRetryPolicy(maxRetries: 0), // a busy provider falls through to the next one instead
                NetworkTimeout = TimeSpan.FromSeconds(30),
            });
            list.Add(new AiProvider(p.Name, p.Model, client.AsIChatClient()));
        }

        All = list;
        logger.LogInformation("Ask the diff: {Count} AI provider(s) configured: {Providers}",
            list.Count, string.Join(", ", list.Select(p => $"{p.Name}/{p.Model}")));
    }

    public IReadOnlyList<AiProvider> All { get; }

    public void Dispose()
    {
        foreach (var p in All)
        {
            p.Client.Dispose();
        }
    }
}
