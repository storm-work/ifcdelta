using IfcDelta.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace IfcDelta.Api.Storage;

/// <summary>
/// Where uploaded IFC files live. <see cref="LocalFileStore"/> (disk) for local runs and Docker with a volume;
/// <see cref="DbFileStore"/> (PostgreSQL) for hosts with a throw-away disk such as Render's free tier.
/// </summary>
public interface IFileStore
{
    Task SaveAsync(string key, Stream content, CancellationToken ct);

    /// <summary>The file's content, or null if it does not exist.</summary>
    Task<Stream?> OpenReadAsync(string key, CancellationToken ct);

    /// <summary>A file on local disk the IFC parser can open (a temporary copy if the store is remote), or null.</summary>
    Task<LocalFile?> GetLocalFileAsync(string key, CancellationToken ct);

    /// <summary>Deletes every file under a folder key (e.g. all versions of one project).</summary>
    Task DeleteFolderAsync(string folder, CancellationToken ct);
}

/// <summary>A path on local disk; temporary copies are deleted on dispose.</summary>
public sealed class LocalFile(string path, bool temporary) : IAsyncDisposable
{
    public string Path { get; } = path;

    public ValueTask DisposeAsync()
    {
        if (temporary)
        {
            File.Delete(Path);
        }

        return ValueTask.CompletedTask;
    }
}

public sealed class StorageOptions
{
    public const string Section = "Storage";

    /// <summary>"Disk" (default) or "Database".</summary>
    public string Provider { get; set; } = "Disk";

    /// <summary>Folder for the Disk provider. Relative paths are resolved against the content root.</summary>
    public string Root { get; set; } = "data/local/uploads";
}

public sealed class LocalFileStore : IFileStore
{
    private readonly string _root;

    public LocalFileStore(string root)
    {
        _root = System.IO.Path.GetFullPath(root);
        Directory.CreateDirectory(_root);
    }

    public async Task SaveAsync(string key, Stream content, CancellationToken ct)
    {
        var path = GetLocalPath(key);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        await using var file = File.Create(path);
        await content.CopyToAsync(file, ct);
    }

    public Task<Stream?> OpenReadAsync(string key, CancellationToken ct)
    {
        var path = GetLocalPath(key);
        return Task.FromResult<Stream?>(File.Exists(path) ? File.OpenRead(path) : null);
    }

    public Task<LocalFile?> GetLocalFileAsync(string key, CancellationToken ct)
    {
        var path = GetLocalPath(key);
        return Task.FromResult(File.Exists(path) ? new LocalFile(path, temporary: false) : null);
    }

    public Task DeleteFolderAsync(string folder, CancellationToken ct)
    {
        var path = GetLocalPath(folder);
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }

        return Task.CompletedTask;
    }

    /// <summary>Maps a key to a path inside the root; refuses keys that would escape it.</summary>
    public string GetLocalPath(string key)
    {
        var path = System.IO.Path.GetFullPath(System.IO.Path.Combine(_root, key));
        if (!path.StartsWith(_root + System.IO.Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new ArgumentException("Invalid storage key.", nameof(key));
        }

        return path;
    }
}

/// <summary>
/// Files as bytea rows in PostgreSQL. Survives container restarts on hosts without a persistent disk.
/// Fine for demo-size models (the public demo caps uploads at 20 MB and deletes them after a day).
/// </summary>
public sealed class DbFileStore(AppDbContext db, TimeProvider clock) : IFileStore
{
    public async Task SaveAsync(string key, Stream content, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct);
        var bytes = buffer.ToArray();
        var now = clock.GetUtcNow();

        // Plain SQL upsert: does not touch the caller's pending EF changes on the shared DbContext.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO stored_files (key, content, size, created_at) VALUES ({key}, {bytes}, {bytes.LongLength}, {now})
            ON CONFLICT (key) DO UPDATE SET content = excluded.content, size = excluded.size, created_at = excluded.created_at
            """,
            ct);
    }

    public async Task<Stream?> OpenReadAsync(string key, CancellationToken ct)
    {
        var bytes = await LoadAsync(key, ct);
        return bytes is null ? null : new MemoryStream(bytes, writable: false);
    }

    public async Task<LocalFile?> GetLocalFileAsync(string key, CancellationToken ct)
    {
        var bytes = await LoadAsync(key, ct);
        if (bytes is null)
        {
            return null;
        }

        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"ifcdelta-{Guid.NewGuid():N}.ifc");
        await File.WriteAllBytesAsync(path, bytes, ct);
        return new LocalFile(path, temporary: true);
    }

    public Task DeleteFolderAsync(string folder, CancellationToken ct)
    {
        var prefix = folder.TrimEnd('/') + "/";
        return db.StoredFiles.Where(f => f.Key.StartsWith(prefix)).ExecuteDeleteAsync(ct);
    }

    private Task<byte[]?> LoadAsync(string key, CancellationToken ct) =>
        db.StoredFiles.AsNoTracking().Where(f => f.Key == key).Select(f => f.Content).FirstOrDefaultAsync(ct);
}
