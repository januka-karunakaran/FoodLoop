namespace FoodLoop.Infrastructure.Storage;

/// <summary>
/// Validates and normalizes private object keys, scope prefixes, and presigned URL lifetimes.
/// </summary>
public static class PrivateObjectKeyValidator
{
    public static string NormalizeAndValidate(string objectKey)
    {
        if (string.IsNullOrWhiteSpace(objectKey))
        {
            throw new ArgumentException("Object key must not be empty.", nameof(objectKey));
        }

        if (objectKey.StartsWith('/') || objectKey.Contains('\\') || objectKey.Contains("//", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Object key contains invalid path separators.");
        }

        if (objectKey.Contains('?') || objectKey.Contains('#') || objectKey.Any(char.IsControl))
        {
            throw new InvalidOperationException("Object key contains disallowed characters.");
        }

        var segments = objectKey.Split('/');
        foreach (var segment in segments)
        {
            if (string.IsNullOrWhiteSpace(segment) || segment is "." or "..")
            {
                throw new InvalidOperationException("Object key contains invalid path traversal segments.");
            }
        }

        if (segments[0].Equals("public", StringComparison.OrdinalIgnoreCase)
            || segments[0].Equals("wwwroot", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Private objects cannot be stored under public web prefixes.");
        }

        return string.Join('/', segments);
    }

    public static void EnsureScopeAccess(string objectKey, string requiredPrefix)
    {
        var normalizedKey = NormalizeAndValidate(objectKey);
        var normalizedPrefix = NormalizeAndValidate(requiredPrefix.TrimEnd('/')) + "/";

        if (!normalizedKey.StartsWith(normalizedPrefix, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException($"Access denied for object key '{normalizedKey}' outside scope '{normalizedPrefix}'.");
        }
    }

    public static int ValidatePresignedLifetimeSeconds(TimeSpan lifetime, int maxSeconds)
    {
        if (maxSeconds <= 0 || maxSeconds > 3600)
        {
            throw new InvalidOperationException("Configured maximum presigned URL lifetime must be between 1 and 3600 seconds.");
        }

        if (lifetime <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(lifetime), "Presigned URL lifetime must be positive.");
        }

        var seconds = (int)Math.Ceiling(lifetime.TotalSeconds);
        if (seconds > maxSeconds)
        {
            throw new InvalidOperationException($"Presigned URL lifetime {seconds}s exceeds maximum allowed {maxSeconds}s.");
        }

        return seconds;
    }
}
