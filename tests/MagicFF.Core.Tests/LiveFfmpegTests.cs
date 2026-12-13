using MagicFF.Core.Introspection;
using MagicFF.Core.Model;
using Xunit.Abstractions;

namespace MagicFF.Core.Tests;

/// <summary>
/// Runs against a real ffmpeg when MAGICFF_FFMPEG points to it; otherwise the tests return immediately.
/// Checks that every listing and every component help of that build parses without unrecognized lines.
/// </summary>
public sealed class LiveFfmpegTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _cacheRoot = Path.Combine(Path.GetTempPath(), "MagicFFLive", Guid.NewGuid().ToString("N"));

    private static string? FfmpegPath => Environment.GetEnvironmentVariable("MAGICFF_FFMPEG");

    public void Dispose()
    {
        if (Directory.Exists(_cacheRoot))
        {
            Directory.Delete(_cacheRoot, recursive: true);
        }
    }

    [Fact]
    public async Task WholeBuild_ParsesCleanly()
    {
        if (FfmpegPath is not { } path)
        {
            output.WriteLine("MAGICFF_FFMPEG not set: skipped.");
            return;
        }

        var runner = new ProcessRunner();
        var located = await new FfmpegLocator(runner).ValidateAsync("ffmpeg", path, LocatorSource.Configured);
        Assert.NotNull(located);

        var service = new SchemaService(runner, new SchemaCache(_cacheRoot));
        var schema = await service.OpenAsync(located.Path);
        Assert.False(schema.FromCache);
        Assert.Empty(schema.Catalog.ParseLog);
        foreach (var group in schema.Catalog.Components.GroupBy(c => c.Kind))
        {
            output.WriteLine($"{group.Key}: {group.Count()}");
        }

        var withHelp = schema.Catalog.Components.Where(c => c.Kind.HelpTopic() is not null).ToArray();
        var problems = new System.Collections.Concurrent.ConcurrentBag<string>();
        var optionCount = 0;
        await Parallel.ForEachAsync(withHelp, new ParallelOptions { MaxDegreeOfParallelism = 8 }, async (component, ct) =>
        {
            try
            {
                var detail = await schema.GetDetailAsync(component, ct);
                Interlocked.Add(ref optionCount, detail.Options.Count);
                foreach (var line in detail.ParseLog)
                {
                    problems.Add(line);
                }
            }
            catch (InvalidOperationException ex)
            {
                problems.Add($"{component.Kind} {component.Name}: {ex.Message}");
            }
        });

        output.WriteLine($"{withHelp.Length} component helps, {optionCount} options");
        foreach (var problem in problems.Take(50))
        {
            output.WriteLine(problem);
        }

        Assert.Empty(problems);

        var reopened = await service.OpenAsync(located.Path);
        Assert.True(reopened.FromCache);
    }
}
