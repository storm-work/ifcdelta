using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using IfcDelta.Api.Ai;
using IfcDelta.Api.Data;
using IfcDelta.Api.Endpoints;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IfcDelta.Api.Tests.Infrastructure;

/// <summary>Boots the real API (worker, SignalR, EF migrations) against a fresh test database.</summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>The AI providers the app uses: none unless a test calls <see cref="FakeAiProviders.Use"/>. No real model is ever called.</summary>
    public FakeAiProviders Ai { get; } = new();

    private readonly string _database = $"ifcdelta_test_{Guid.NewGuid():N}"[..30];
    private readonly string _storage = Path.Combine(Path.GetTempPath(), "ifcdelta-tests", Guid.NewGuid().ToString("N"));

    public async Task InitializeAsync()
    {
        if (TestDatabase.IsConfigured)
        {
            await TestDatabase.CreateAsync(_database);
        }
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await DisposeAsync();
        if (TestDatabase.IsConfigured)
        {
            await TestDatabase.DropAsync(_database);
        }

        if (Directory.Exists(_storage))
        {
            Directory.Delete(_storage, recursive: true);
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", TestDatabase.IsConfigured ? TestDatabase.ForDatabase(_database) : "");
        builder.UseSetting("Storage:Root", _storage);

        // Files in PostgreSQL, as on the public demo (Render has no persistent disk).
        builder.UseSetting("Storage:Provider", "Database");

        // The demo seeder loads samples/ into the (empty) test database at start-up; DemoSeederTests checks it.
        builder.UseSetting("Demo:SeedSamples", "true");
        builder.UseSetting("Demo:SamplesPath", Path.Combine(AppContext.BaseDirectory, "Samples"));

        builder.ConfigureTestServices(services => services.Replace(ServiceDescriptor.Singleton<IAiProviders>(Ai)));
    }

    // ---------- helpers used by the tests ----------

    public static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    public static async Task<T> GetJsonAsync<T>(HttpClient client, string url) =>
        await client.GetFromJsonAsync<T>(url, Json) ?? throw new InvalidOperationException($"GET {url} returned null.");

    public async Task<ProjectDto> CreateProjectAsync(HttpClient client, string name = "Test project")
    {
        var response = await client.PostAsJsonAsync("/api/projects", new { name });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ProjectDto>(Json))!;
    }

    public static async Task<HttpResponseMessage> UploadAsync(HttpClient client, Guid projectId, string path, string? label = null, string? fileName = null)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(await File.ReadAllBytesAsync(path));
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", fileName ?? Path.GetFileName(path));
        if (label is not null)
        {
            form.Add(new StringContent(label), "label");
        }

        return await client.PostAsync($"/api/projects/{projectId}/versions", form);
    }

    public static async Task<VersionDto> UploadReadyAsync(HttpClient client, Guid projectId, string fixture, string label)
    {
        var response = await UploadAsync(client, projectId, Fixture(fixture), label);
        response.EnsureSuccessStatusCode();
        var version = (await response.Content.ReadFromJsonAsync<VersionDto>(Json))!;
        return await WaitForAsync(
            () => ApiFactory.GetJsonAsync<VersionDto>(client, $"/api/versions/{version.Id}"),
            v => v.Status is VersionStatus.Ready or VersionStatus.Failed);
    }

    /// <summary>Polls until the condition holds. Generous timeout: locally the database may be a remote Neon server.</summary>
    public static async Task<T> WaitForAsync<T>(Func<Task<T>> get, Func<T, bool> done, int timeoutSeconds = 60)
    {
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        while (true)
        {
            var value = await get();
            if (done(value))
            {
                return value;
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"Condition not met in {timeoutSeconds}s. Last value: {value}");
            }

            await Task.Delay(200);
        }
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "api";
}
