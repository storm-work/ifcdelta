using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace IfcDelta.Api.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Project> Projects => Set<Project>();

    public DbSet<ModelVersion> Versions => Set<ModelVersion>();

    public DbSet<ElementRow> Elements => Set<ElementRow>();

    public DbSet<DiffRun> DiffRuns => Set<DiffRun>();

    public DbSet<DiffItem> DiffItems => Set<DiffItem>();

    public DbSet<StoredFile> StoredFiles => Set<StoredFile>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Enums as readable text: the AI tools (M4) and ad-hoc SQL read these columns.
        configurationBuilder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(16);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Project>(e =>
        {
            e.ToTable("projects");
            e.Property(p => p.Name).HasMaxLength(200);
        });

        modelBuilder.Entity<ModelVersion>(e =>
        {
            e.ToTable("model_versions");
            e.Property(v => v.Label).HasMaxLength(200);
            e.Property(v => v.FileName).HasMaxLength(260);
            e.Property(v => v.StorageKey).HasMaxLength(300);
            e.HasOne<Project>().WithMany().HasForeignKey(v => v.ProjectId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(v => new { v.ProjectId, v.UploadedAt });
        });

        modelBuilder.Entity<ElementRow>(e =>
        {
            e.ToTable("elements");
            e.Property(x => x.GlobalId).HasMaxLength(64);
            e.Property(x => x.IfcClass).HasMaxLength(100);
            e.Property(x => x.Properties).HasJsonConversion();
            e.HasOne<ModelVersion>().WithMany().HasForeignKey(x => x.VersionId).OnDelete(DeleteBehavior.Cascade);

            // Bad files can repeat a GlobalId (the engine warns, first one wins), so not unique.
            e.HasIndex(x => new { x.VersionId, x.GlobalId });
        });

        modelBuilder.Entity<StoredFile>(e =>
        {
            e.ToTable("stored_files");
            e.HasKey(f => f.Key);
            e.Property(f => f.Key).HasMaxLength(300);
        });

        modelBuilder.Entity<DiffRun>(e =>
        {
            e.ToTable("diff_runs");
            e.HasOne<Project>().WithMany().HasForeignKey(r => r.ProjectId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<ModelVersion>().WithMany().HasForeignKey(r => r.FromVersionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ModelVersion>().WithMany().HasForeignKey(r => r.ToVersionId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(r => new { r.ProjectId, r.FromVersionId, r.ToVersionId });
        });

        modelBuilder.Entity<DiffItem>(e =>
        {
            e.ToTable("diff_items");
            e.Property(x => x.GlobalId).HasMaxLength(64);
            e.Property(x => x.IfcClass).HasMaxLength(100);
            e.Property(x => x.Changes).HasJsonConversion();
            e.HasOne<DiffRun>().WithMany().HasForeignKey(x => x.DiffRunId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.DiffRunId, x.ChangeType, x.IfcClass });
            e.HasIndex(x => new { x.DiffRunId, x.GlobalId }).IsUnique();
        });
    }
}

/// <summary>Stores a CLR object as a Postgres jsonb column via System.Text.Json.</summary>
internal static class JsonColumn
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static PropertyBuilder<T> HasJsonConversion<T>(this PropertyBuilder<T> property)
        where T : class
    {
        var converter = new ValueConverter<T, string>(v => Serialize(v), s => Deserialize<T>(s));
        var comparer = new ValueComparer<T>(
            (a, b) => Serialize(a) == Serialize(b),
            v => Serialize(v).GetHashCode(StringComparison.Ordinal),
            v => Deserialize<T>(Serialize(v)));
        return property.HasConversion(converter, comparer).HasColumnType("jsonb");
    }

    internal static string Serialize<T>(T? value) => JsonSerializer.Serialize(value, Options);

    internal static T Deserialize<T>(string json) =>
        JsonSerializer.Deserialize<T>(json, Options) ?? throw new JsonException("Unexpected null in jsonb column.");
}
