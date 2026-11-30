using Npgsql;

namespace IfcDelta.Api.Data;

/// <summary>
/// Accepts both Npgsql key/value strings and the URL form that Neon and most hosts show
/// (<c>postgresql://user:password@host/db?sslmode=require&amp;channel_binding=require</c>),
/// so the string can be pasted into .env or an App Service setting without hand conversion.
/// </summary>
public static class ConnectionStrings
{
    /// <summary>True when the value is missing or still the .env.example placeholder.</summary>
    public static bool IsMissing(string? cs) => string.IsNullOrWhiteSpace(cs) || cs.Contains('<');

    public static string Normalize(string cs)
    {
        cs = cs.Trim().Trim('\'', '"');
        if (!cs.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase)
            && !cs.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
        {
            return cs;
        }

        var uri = new Uri(cs);
        var user = uri.UserInfo.Split(':', 2);
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port > 0 ? uri.Port : 5432,
            Database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')),
            Username = Uri.UnescapeDataString(user[0]),
            Password = user.Length > 1 ? Uri.UnescapeDataString(user[1]) : null,
        };

        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = pair.Split('=', 2);
            var value = kv.Length > 1 ? Uri.UnescapeDataString(kv[1]) : "";
            switch (kv[0].ToLowerInvariant())
            {
                case "sslmode":
                    builder.SslMode = Enum.Parse<SslMode>(value.Replace("-", "", StringComparison.Ordinal), ignoreCase: true);
                    break;
                case "channel_binding":
                    builder.ChannelBinding = Enum.Parse<ChannelBinding>(value, ignoreCase: true);
                    break;
                default:
                    break; // other libpq options are not needed here
            }
        }

        return builder.ConnectionString;
    }
}
