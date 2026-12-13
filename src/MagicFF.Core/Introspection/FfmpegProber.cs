using MagicFF.Core.Introspection.Parsers;
using MagicFF.Core.Model;

namespace MagicFF.Core.Introspection;

/// <summary>Runs ffmpeg's listing and help options and parses their output.</summary>
public sealed class FfmpegProber
{
    private readonly ProcessRunner _runner;
    private readonly TimeSpan _timeout;

    public FfmpegProber(string ffmpegPath, ProcessRunner runner, TimeSpan? timeout = null)
    {
        FfmpegPath = ffmpegPath;
        _runner = runner;
        _timeout = timeout ?? TimeSpan.FromSeconds(30);
    }

    public string FfmpegPath { get; }

    /// <summary>Runs ffmpeg with -hide_banner prepended and returns stdout (stderr if stdout is empty).</summary>
    public async Task<string> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken = default)
    {
        var result = await _runner.RunAsync(FfmpegPath, ["-hide_banner", .. arguments], _timeout, cancellationToken)
            .ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            var message = result.StandardError.Trim();
            throw new InvalidOperationException(
                $"ffmpeg {string.Join(' ', arguments)} exited with code {result.ExitCode}" +
                (message.Length > 0 ? $": {message}" : "."));
        }

        return result.StandardOutput.Trim().Length > 0 ? result.StandardOutput : result.StandardError;
    }

    public async Task<VersionInfo> GetVersionAsync(CancellationToken cancellationToken = default) =>
        VersionParser.Parse(await RunAsync(["-version"], cancellationToken).ConfigureAwait(false));

    /// <summary>Runs every listing option in parallel.</summary>
    public async Task<ComponentCatalog> LoadCatalogAsync(CancellationToken cancellationToken = default)
    {
        Task<string> Run(string option) => RunAsync([option], cancellationToken);

        var version = Run("-version");
        var buildconf = Run("-buildconf");
        var encoders = Run("-encoders");
        var decoders = Run("-decoders");
        var muxers = Run("-muxers");
        var demuxers = Run("-demuxers");
        var filters = Run("-filters");
        var bsfs = Run("-bsfs");
        var protocols = Run("-protocols");
        var pixFmts = Run("-pix_fmts");
        var sampleFmts = Run("-sample_fmts");
        var hwaccels = Run("-hwaccels");
        await Task.WhenAll(version, buildconf, encoders, decoders, muxers, demuxers, filters, bsfs, protocols, pixFmts, sampleFmts, hwaccels)
            .ConfigureAwait(false);

        var log = new List<string>();
        var components = new List<Component>();
        components.AddRange(LegendListParser.Parse(encoders.Result, ComponentKind.Encoder, log));
        components.AddRange(LegendListParser.Parse(decoders.Result, ComponentKind.Decoder, log));
        components.AddRange(LegendListParser.Parse(muxers.Result, ComponentKind.Muxer, log));
        components.AddRange(LegendListParser.Parse(demuxers.Result, ComponentKind.Demuxer, log));
        components.AddRange(LegendListParser.Parse(filters.Result, ComponentKind.Filter, log));
        components.AddRange(NameListParser.Parse(bsfs.Result, ComponentKind.BitstreamFilter, log));
        components.AddRange(ProtocolsParser.Parse(protocols.Result, log));
        components.AddRange(PixelFormatsParser.Parse(pixFmts.Result, log));
        components.AddRange(SampleFormatsParser.Parse(sampleFmts.Result, log));
        components.AddRange(NameListParser.Parse(hwaccels.Result, ComponentKind.HwAccel, log));

        return new ComponentCatalog
        {
            Version = VersionParser.Parse(version.Result),
            Buildconf = BuildconfParser.Parse(buildconf.Result),
            Components = components,
            ParseLog = log,
        };
    }

    /// <summary>Runs "-h &lt;topic&gt;=&lt;name&gt;" for a component that supports it.</summary>
    public async Task<ComponentDetail> LoadDetailAsync(Component component, CancellationToken cancellationToken = default)
    {
        var topic = component.Kind.HelpTopic()
            ?? throw new NotSupportedException($"{component.Kind} has no per-component help.");
        var text = await RunAsync(["-h", $"{topic}={component.Name}"], cancellationToken).ConfigureAwait(false);
        return AvOptionParser.Parse(text, component.Kind, component.Name);
    }
}
