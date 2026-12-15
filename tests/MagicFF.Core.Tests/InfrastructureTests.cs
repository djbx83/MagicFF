using MagicFF.Core.Introspection;
using MagicFF.Core.Introspection.Parsers;
using MagicFF.Core.Model;

namespace MagicFF.Core.Tests;

public sealed class SchemaCacheTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "MagicFFTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task Catalog_And_Detail_RoundTrip()
    {
        var cache = new SchemaCache(_root);
        var key = SchemaCache.ComputeKey([1, 2, 3], "ffmpeg version test");
        var log = new List<string>();
        var catalog = new ComponentCatalog
        {
            Version = VersionParser.Parse(Fixture.Read("version.txt")),
            Buildconf = BuildconfParser.Parse(Fixture.Read("buildconf.txt")),
            Components = LegendListParser.Parse(Fixture.Read("filters.txt"), ComponentKind.Filter, log),
        };
        var detail = AvOptionParser.Parse(Fixture.Read("help_encoder_libx264.txt"), ComponentKind.Encoder, "libx264");

        await cache.SaveCatalogAsync(key, catalog);
        await cache.SaveDetailAsync(key, detail);
        var catalogBack = await cache.TryLoadCatalogAsync(key);
        var detailBack = await cache.TryLoadDetailAsync(key, ComponentKind.Encoder, "libx264");

        Assert.NotNull(catalogBack);
        Assert.Equal(catalog.Components.Count, catalogBack.Components.Count);
        Assert.Equal("AA->A", catalogBack.Components.Single(c => c.Name == "aap").FilterIo);
        Assert.Equal(catalog.Version.Libraries["libavcodec"], catalogBack.Version.Libraries["libavcodec"]);

        Assert.NotNull(detailBack);
        var crf = detailBack.Options.Single(o => o.Name == "crf");
        Assert.Equal(new[] { 'E', 'T', 'V' }, crf.Flags);
        Assert.Equal(OptionType.Float, crf.Type);
        Assert.Equal(4, detailBack.Options.Single(o => o.Name == "aq-mode").Constants.Count);
        Assert.Contains("yuv420p", detailBack.Capabilities.Get("Supported pixel formats"));
    }

    [Fact]
    public async Task DifferentKey_IsAMiss_And_CorruptFile_IsAMiss()
    {
        var cache = new SchemaCache(_root);
        var key = SchemaCache.ComputeKey([1], "v1");
        await cache.SaveCatalogAsync(key, new ComponentCatalog { Version = new VersionInfo() });

        Assert.Null(await cache.TryLoadCatalogAsync(SchemaCache.ComputeKey([1], "v2")));
        Assert.Null(await cache.TryLoadCatalogAsync(SchemaCache.ComputeKey([2], "v1")));

        var file = Directory.EnumerateFiles(_root, "catalog.json", SearchOption.AllDirectories).Single();
        await File.WriteAllTextAsync(file, "{ not json");
        Assert.Null(await cache.TryLoadCatalogAsync(key));
    }

    [Fact]
    public async Task ComputeKeyAsync_DependsOnContentAndVersion()
    {
        Directory.CreateDirectory(_root);
        var a = Path.Combine(_root, "a.bin");
        var b = Path.Combine(_root, "b.bin");
        await File.WriteAllBytesAsync(a, [1, 2, 3]);
        await File.WriteAllBytesAsync(b, [1, 2, 4]);

        var keyA = await SchemaCache.ComputeKeyAsync(a, "x");
        Assert.Equal(keyA, await SchemaCache.ComputeKeyAsync(a, "x"));
        Assert.NotEqual(keyA, await SchemaCache.ComputeKeyAsync(b, "x"));
        Assert.NotEqual(keyA, await SchemaCache.ComputeKeyAsync(a, "y"));
        Assert.Equal(64, keyA.Length);
    }
}

public class LocatorTests
{
    [Fact]
    public void Candidates_ConfiguredThenPathThenAppDirectory()
    {
        var tmp = Path.GetTempPath();
        var dirA = Path.Combine(tmp, "magicff-a");
        var dirB = Path.Combine(tmp, "magicff-b");
        var configured = Path.Combine(tmp, "custom", "my-ffmpeg");
        var pathVar = string.Join(Path.PathSeparator, dirA, "\"" + dirB + "\"", dirA);

        var list = FfmpegLocator.GetCandidates("ffmpeg", configured, pathVar, tmp);
        var exe = FfmpegLocator.ExecutableName("ffmpeg");

        var expected = new[]
        {
            (configured, LocatorSource.Configured),
            (Path.Combine(dirA, exe), LocatorSource.Path),
            (Path.Combine(dirB, exe), LocatorSource.Path),
            (Path.Combine(tmp, exe), LocatorSource.AppDirectory),
        };
        Assert.Equal(expected, list);
    }

    [Fact]
    public async Task Validate_MissingFile_ReturnsNull()
    {
        var locator = new FfmpegLocator(new ProcessRunner());
        var result = await locator.ValidateAsync("ffmpeg", Path.Combine(Path.GetTempPath(), "does-not-exist", "ffmpeg"), LocatorSource.Configured);
        Assert.Null(result);
    }
}

public class ProcessRunnerTests
{
    [Fact]
    public async Task Run_CapturesOutput()
    {
        var result = await new ProcessRunner().RunAsync("dotnet", ["--version"], TimeSpan.FromSeconds(60));

        Assert.Equal(0, result.ExitCode);
        Assert.Matches(@"^\d+\.\d+", result.StandardOutput.Trim());
    }

    [Fact]
    public async Task Run_KillsOnTimeout()
    {
        // Two minutes if not killed. The limit is generous because starting a process can take many seconds
        // on a busy machine (the first processes of a test run often do); what matters is that it is killed.
        var (exe, args) = OperatingSystem.IsWindows()
            ? ("ping", new[] { "-n", "120", "127.0.0.1" })
            : ("sleep", new[] { "120" });

        var started = DateTime.UtcNow;
        await Assert.ThrowsAsync<TimeoutException>(() => new ProcessRunner().RunAsync(exe, args, TimeSpan.FromSeconds(1)));
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(60));
    }
}
