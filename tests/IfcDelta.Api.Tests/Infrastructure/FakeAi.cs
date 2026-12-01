using IfcDelta.Api.Ai;
using Microsoft.Extensions.AI;

namespace IfcDelta.Api.Tests.Infrastructure;

/// <summary>A scripted model: each call takes the next step. Records what it was sent. No network.</summary>
public sealed class FakeChatClient : IChatClient
{
    private readonly Queue<Func<IReadOnlyList<ChatMessage>, ChatResponse>> _script = new();

    public List<(List<ChatMessage> Messages, ChatOptions? Options)> Calls { get; } = [];

    /// <summary>Used when the script is empty.</summary>
    public Func<IReadOnlyList<ChatMessage>, ChatResponse>? Otherwise { get; set; }

    public FakeChatClient Then(Func<IReadOnlyList<ChatMessage>, ChatResponse> step)
    {
        _script.Enqueue(step);
        return this;
    }

    public FakeChatClient ThenText(string text) => Then(_ => Text(text));

    public FakeChatClient ThenCall(string tool, Dictionary<string, object?>? args = null) => Then(_ => Call(tool, args));

    public FakeChatClient ThenThrow(Exception ex) => Then(_ => throw ex);

    public static ChatResponse Text(string text) => new(new ChatMessage(ChatRole.Assistant, text));

    public static ChatResponse Call(string tool, Dictionary<string, object?>? args = null) =>
        new(new ChatMessage(ChatRole.Assistant, [new FunctionCallContent($"call-{Guid.NewGuid():N}", tool, args ?? [])]));

    /// <summary>The JSON results of the tool calls answered so far (last tool message).</summary>
    public static IEnumerable<string> LastToolResults(IReadOnlyList<ChatMessage> messages) =>
        messages.Last(m => m.Role == ChatRole.Tool).Contents.OfType<FunctionResultContent>().Select(r => r.Result?.ToString() ?? "");

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var list = messages.ToList();
        Calls.Add((list, options));
        var step = _script.Count > 0 ? _script.Dequeue() : Otherwise ?? throw new InvalidOperationException("The fake model's script is exhausted.");
        return Task.FromResult(step(list));
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}

/// <summary>Replaces the configured providers in tests. Empty by default (AI off), so other tests see no AI.</summary>
public sealed class FakeAiProviders : IAiProviders
{
    private List<AiProvider> _providers = [];

    public IReadOnlyList<AiProvider> All => _providers;

    /// <summary>Uses these clients (named a, b, ...) until the returned handle is disposed.</summary>
    public IDisposable Use(params FakeChatClient[] clients)
    {
        _providers = clients.Select((c, i) => new AiProvider(((char)('a' + i)).ToString(), $"model-{(char)('a' + i)}", (IChatClient)c)).ToList();
        return new Reset(this);
    }

    private sealed class Reset(FakeAiProviders owner) : IDisposable
    {
        public void Dispose() => owner._providers = [];
    }
}
