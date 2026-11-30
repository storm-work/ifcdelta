using IfcDelta.Api.Data;
using Npgsql;

namespace IfcDelta.Api.Tests.Infrastructure;

/// <summary>
/// Integration tests run against a real PostgreSQL server: the service container in CI,
/// or the server in ConnectionStrings__Default (IfcDelta/.env → Neon `dev`) locally.
/// Each test run creates its own throw-away database and drops it at the end.
/// </summary>
public static class TestDatabase
{
    private static readonly Lazy<string?> Base = new(() =>
    {
        DotNetEnv.Env.NoClobber().TraversePath().Load();
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__Default");
        return ConnectionStrings.IsMissing(cs) ? null : ConnectionStrings.Normalize(cs!);
    });

    public static bool IsConfigured => Base.Value is not null;

    public static string ForDatabase(string name) =>
        new NpgsqlConnectionStringBuilder(Base.Value) { Database = name }.ConnectionString;

    public static Task CreateAsync(string name) => ExecuteAsync($"CREATE DATABASE \"{name}\"");

    public static async Task DropAsync(string name)
    {
        NpgsqlConnection.ClearAllPools();
        await ExecuteAsync($"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)");
    }

    private static async Task ExecuteAsync(string sql)
    {
        await using var conn = new NpgsqlConnection(Base.Value);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }
}

/// <summary>A fact that is skipped when no PostgreSQL connection string is configured.</summary>
public sealed class DbFactAttribute : FactAttribute
{
    public DbFactAttribute()
    {
        if (!TestDatabase.IsConfigured)
        {
            Skip = "No PostgreSQL configured (set ConnectionStrings__Default or IfcDelta/.env).";
        }
    }
}
