using System.Security.Cryptography;
using System.Text.RegularExpressions;
using STAR.Application.Abstractions;

namespace STAR.Infrastructure.Storage;

/// <summary>
/// Safe local disk storage rooted outside wwwroot. Uses GUID-prefixed filenames,
/// strict root-prefix containment checks, and streaming SHA-256 computation.
/// </summary>
public sealed class LocalFileStorageService : IFileStorageService
{
    private readonly string _rootPath;

    public LocalFileStorageService(string rootPath)
    {
        if (string.IsNullOrWhiteSpace(rootPath))
            throw new ArgumentException("Storage root path is required.", nameof(rootPath));

        _rootPath = Path.GetFullPath(rootPath);
        Directory.CreateDirectory(_rootPath);
    }

    public async Task<StoredFileResult> SaveAsync(string relativeCategory, string fileName, Stream content, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        var safeCategory = SanitizeSegment(relativeCategory, "general");
        var ext = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
        if (!Regex.IsMatch(ext, @"^\.[a-z0-9]{1,8}$"))
            ext = ".bin";

        var datedDir = Path.Combine(safeCategory, DateTime.UtcNow.ToString("yyyy"), DateTime.UtcNow.ToString("MM"));
        var storedName = $"{Guid.NewGuid():N}{ext}";
        var storageKey = Path.Combine(datedDir, storedName).Replace('\\', '/');
        var fullPath = ResolveSafePath(storageKey);

        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long totalBytes = 0;
        var buffer = new byte[81920];

        await using (var fs = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
        {
            int read;
            while ((read = await content.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false)) > 0)
            {
                await fs.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                hasher.AppendData(buffer, 0, read);
                totalBytes += read;
            }
        }

        var sha256 = Convert.ToHexStringLower(hasher.GetHashAndReset());
        return new StoredFileResult(storageKey, totalBytes, sha256);
    }

    public Task<Stream?> OpenReadAsync(string storageKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(storageKey))
            return Task.FromResult<Stream?>(null);

        if (!TryResolveSafePath(storageKey, out var fullPath) || !File.Exists(fullPath))
            return Task.FromResult<Stream?>(null);

        Stream stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        return Task.FromResult<Stream?>(stream);
    }

    public Task<bool> DeleteAsync(string storageKey, CancellationToken ct = default)
    {
        if (!TryResolveSafePath(storageKey, out var fullPath) || !File.Exists(fullPath))
            return Task.FromResult(false);

        File.Delete(fullPath);
        return Task.FromResult(true);
    }

    private string ResolveSafePath(string storageKey)
    {
        if (!TryResolveSafePath(storageKey, out var fullPath))
            throw new InvalidOperationException("Storage key resolves outside configured root.");
        return fullPath;
    }

    private bool TryResolveSafePath(string storageKey, out string fullPath)
    {
        fullPath = string.Empty;
        if (string.IsNullOrWhiteSpace(storageKey) || Path.IsPathRooted(storageKey))
            return false;

        var candidate = Path.GetFullPath(Path.Combine(_rootPath, storageKey.Replace('/', Path.DirectorySeparatorChar)));
        var rootWithSep = _rootPath.EndsWith(Path.DirectorySeparatorChar)
            ? _rootPath
            : _rootPath + Path.DirectorySeparatorChar;

        if (!candidate.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
            return false;

        fullPath = candidate;
        return true;
    }

    private static string SanitizeSegment(string value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
            return fallback;
        var clean = Regex.Replace(value.Trim().ToLowerInvariant(), @"[^a-z0-9_\-]", "_");
        return string.IsNullOrEmpty(clean) ? fallback : clean;
    }
}
