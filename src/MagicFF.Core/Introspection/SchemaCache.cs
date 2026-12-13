using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MagicFF.Core.Model;

namespace MagicFF.Core.Introspection;

/// <summary>
/// JSON cache on disk. Key = SHA-256 of the ffmpeg binary combined with its version line.
/// Layout: &lt;root&gt;/v1/&lt;key&gt;/catalog.json and &lt;root&gt;/v1/&lt;key&gt;/detail/&lt;kind&gt;/&lt;name&gt;.json.
/// </summary>
public sealed class SchemaCache
{
    /// <summary>Bump when the cached model or the parsers change in a way that invalidates old entries.</summary>
    public const string FormatVersion = "v1";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public SchemaCache(string? rootDirectory = null)
    {
        RootDirectory = rootDirectory ?? DefaultRootDirectory;
    }

    public static string DefaultRootDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MagicFF", "cache");

    public string RootDirectory { get; }

    public static async Task<string> ComputeKeyAsync(string binaryPath, string versionLine, CancellationToken cancellationToken = default)
    {
        byte[] fileHash;
        await using (var stream = File.OpenRead(binaryPath))
        {
            fileHash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        }

        return ComputeKey(fileHash, versionLine);
    }

    public static string ComputeKey(byte[] binaryHash, string versionLine)
    {
        var material = Encoding.UTF8.GetBytes(Convert.ToHexString(binaryHash) + "\n" + versionLine);
        return Convert.ToHexStringLower(SHA256.HashData(material));
    }

    public Task<ComponentCatalog?> TryLoadCatalogAsync(string key, CancellationToken cancellationToken = default) =>
        TryReadAsync<ComponentCatalog>(CatalogPath(key), cancellationToken);

    public Task SaveCatalogAsync(string key, ComponentCatalog catalog, CancellationToken cancellationToken = default) =>
        WriteAtomicAsync(CatalogPath(key), catalog, cancellationToken);

    public Task<ComponentDetail?> TryLoadDetailAsync(string key, ComponentKind kind, string name, CancellationToken cancellationToken = default) =>
        TryReadAsync<ComponentDetail>(DetailPath(key, kind, name), cancellationToken);

    public Task SaveDetailAsync(string key, ComponentDetail detail, CancellationToken cancellationToken = default) =>
        WriteAtomicAsync(DetailPath(key, detail.Kind, detail.Name), detail, cancellationToken);

    private string KeyDirectory(string key) => Path.Combine(RootDirectory, FormatVersion, key);

    private string CatalogPath(string key) => Path.Combine(KeyDirectory(key), "catalog.json");

    private string DetailPath(string key, ComponentKind kind, string name) =>
        Path.Combine(KeyDirectory(key), "detail", kind.ToString(), SafeFileName(name) + ".json");

    private static string SafeFileName(string name)
    {
        // Same set on every OS so a cache folder looks the same everywhere.
        var invalid = new HashSet<char>(Path.GetInvalidFileNameChars()) { '<', '>', ':', '"', '/', '\\', '|', '?', '*' };
        var builder = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            builder.Append(invalid.Contains(c) || char.IsControl(c) ? '_' : c);
        }

        return builder.ToString();
    }

    private static async Task<T?> TryReadAsync<T>(string path, CancellationToken cancellationToken)
        where T : class
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            await using var stream = File.OpenRead(path);
            return await JsonSerializer.DeserializeAsync<T>(stream, JsonOptions, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null; // Corrupt or unreadable entry: treat as a miss.
        }
    }

    private static async Task WriteAtomicAsync<T>(string path, T value, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = File.Create(temp))
            {
                await JsonSerializer.SerializeAsync(stream, value, JsonOptions, cancellationToken).ConfigureAwait(false);
            }

            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }
}
