using System.Collections.Concurrent;
using MagicFF.Core.Model;

namespace MagicFF.Core.Introspection;

/// <summary>Opens an ffmpeg binary: catalog from cache or probed (lists in parallel), details on demand.</summary>
public sealed class SchemaService
{
    private readonly ProcessRunner _runner;
    private readonly SchemaCache _cache;

    public SchemaService(ProcessRunner runner, SchemaCache cache)
    {
        _runner = runner;
        _cache = cache;
    }

    public async Task<FfmpegSchema> OpenAsync(string ffmpegPath, CancellationToken cancellationToken = default)
    {
        var prober = new FfmpegProber(ffmpegPath, _runner);
        var version = await prober.GetVersionAsync(cancellationToken).ConfigureAwait(false);
        var key = await SchemaCache.ComputeKeyAsync(ffmpegPath, version.FirstLine, cancellationToken).ConfigureAwait(false);

        var catalog = await _cache.TryLoadCatalogAsync(key, cancellationToken).ConfigureAwait(false);
        var fromCache = catalog is not null;
        if (catalog is null)
        {
            catalog = await prober.LoadCatalogAsync(cancellationToken).ConfigureAwait(false);
            await _cache.SaveCatalogAsync(key, catalog, cancellationToken).ConfigureAwait(false);
        }

        return new FfmpegSchema(prober, _cache, key, catalog, fromCache);
    }
}

/// <summary>The schema of one ffmpeg binary.</summary>
public sealed class FfmpegSchema
{
    private readonly FfmpegProber _prober;
    private readonly SchemaCache _cache;
    private readonly ConcurrentDictionary<(ComponentKind, string), ComponentDetail> _details = new();

    internal FfmpegSchema(FfmpegProber prober, SchemaCache cache, string cacheKey, ComponentCatalog catalog, bool fromCache)
    {
        _prober = prober;
        _cache = cache;
        CacheKey = cacheKey;
        Catalog = catalog;
        FromCache = fromCache;
    }

    public string FfmpegPath => _prober.FfmpegPath;

    public string CacheKey { get; }

    public ComponentCatalog Catalog { get; }

    /// <summary>True when the catalog came from the disk cache.</summary>
    public bool FromCache { get; }

    public async Task<ComponentDetail> GetDetailAsync(Component component, CancellationToken cancellationToken = default)
    {
        var id = (component.Kind, component.Name);
        if (_details.TryGetValue(id, out var known))
        {
            return known;
        }

        var detail = await _cache.TryLoadDetailAsync(CacheKey, component.Kind, component.Name, cancellationToken).ConfigureAwait(false);
        if (detail is null)
        {
            detail = await _prober.LoadDetailAsync(component, cancellationToken).ConfigureAwait(false);
            await _cache.SaveDetailAsync(CacheKey, detail, cancellationToken).ConfigureAwait(false);
        }

        _details[id] = detail;
        return detail;
    }
}
