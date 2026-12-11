using System.Security.Cryptography;
using Microsoft.Extensions.Options;

namespace FoodLoop.Modules.Organizations.Infrastructure;

public sealed class OrganizationsStorageOptions
{
    public const string SectionName = "OrganizationsStorage";

    public string RootPath { get; set; } = Path.Combine(Path.GetTempPath(), "foodloop-private-evidence");
}

public interface IPrivateEvidenceStorage
{
    Task<(string StorageKey, string Sha256Hex)> SaveAsync(
        Guid organizationId,
        Guid evidenceId,
        Stream content,
        CancellationToken cancellationToken);

    Task<Stream?> OpenReadAsync(string storageKey, CancellationToken cancellationToken);
}

/// <summary>
/// Stores private organization verification documents outside any public web root with canonical path containment checks.
/// </summary>
public sealed class LocalPrivateEvidenceStorage(
    IOptions<OrganizationsStorageOptions> options) : IPrivateEvidenceStorage
{
    private string GetFullRootPath() => Path.GetFullPath(options.Value.RootPath);

    public async Task<(string StorageKey, string Sha256Hex)> SaveAsync(
        Guid organizationId,
        Guid evidenceId,
        Stream content,
        CancellationToken cancellationToken)
    {
        var rootPath = GetFullRootPath();
        var relativeKey = $"{organizationId:N}/{evidenceId:N}.bin";
        var targetPath = ResolveSafePath(rootPath, relativeKey);

        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);

        if (content.CanSeek)
        {
            content.Position = 0;
        }

        using var sha256 = SHA256.Create();
        await using (var fileStream = new FileStream(targetPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
        await using (var cryptoStream = new CryptoStream(fileStream, sha256, CryptoStreamMode.Write))
        {
            await content.CopyToAsync(cryptoStream, cancellationToken);
            await cryptoStream.FlushFinalBlockAsync(cancellationToken);
        }

        var sha256Hex = Convert.ToHexStringLower(sha256.Hash!);
        return (relativeKey, sha256Hex);
    }

    public Task<Stream?> OpenReadAsync(string storageKey, CancellationToken cancellationToken)
    {
        var rootPath = GetFullRootPath();
        var targetPath = ResolveSafePath(rootPath, storageKey);

        if (!File.Exists(targetPath))
        {
            return Task.FromResult<Stream?>(null);
        }

        Stream stream = new FileStream(targetPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        return Task.FromResult<Stream?>(stream);
    }

    private static string ResolveSafePath(string rootPath, string relativeKey)
    {
        var combined = Path.GetFullPath(Path.Combine(rootPath, relativeKey));
        var normalizedRoot = rootPath.EndsWith(Path.DirectorySeparatorChar)
            ? rootPath
            : rootPath + Path.DirectorySeparatorChar;

        if (!combined.StartsWith(normalizedRoot, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Resolved storage path escapes the private evidence root.");
        }

        return combined;
    }
}
