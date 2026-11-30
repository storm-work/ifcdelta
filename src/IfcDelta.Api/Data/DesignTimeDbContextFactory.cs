using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace IfcDelta.Api.Data;

/// <summary>
/// Used by <c>dotnet ef</c> so it never boots the web host (no worker, no start-up migration).
/// Reads ConnectionStrings__Default from the environment or IfcDelta/.env; adding a migration needs no live database.
/// </summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        DotNetEnv.Env.NoClobber().TraversePath().Load();
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__Default");
        cs = ConnectionStrings.IsMissing(cs)
            ? "Host=localhost;Database=ifcdelta" // placeholder: fine for `migrations add`, not for `database update`
            : ConnectionStrings.Normalize(cs!);

        return new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(cs).UseSnakeCaseNamingConvention().Options);
    }
}
