using WinFlow.Core.Files;
using WinFlow.Core.Formats;

namespace WinFlow.Engines;

/// <summary>One offered conversion: source format → target format, with an honest status.</summary>
public sealed record ConversionRoute(string From, string To, SupportStatus Status, string Engine, string? Note = null);

/// <summary>Options a conversion may use (quality settings from the app).</summary>
public sealed record ConversionOptions
{
    public static readonly ConversionOptions Default = new();
    /// <summary>Folder for results; null = next to the original.</summary>
    public string? OutputDirectory { get; init; }
    public int JpegQuality { get; init; } = 90;
    public int WebpQuality { get; init; } = 85;
    public int AvifQuality { get; init; } = 70;
}

/// <summary>Result of one conversion: the created files (already verified and published).</summary>
public sealed record ConversionOutput(IReadOnlyList<string> Files, string? Note = null);

/// <summary>An engine that converts between formats.</summary>
public interface IConverter
{
    string Name { get; }
    /// <summary>Routes this engine offers on this machine (checked at start-up).</summary>
    IReadOnlyList<ConversionRoute> Routes { get; }
    Task<ConversionOutput> ConvertAsync(ClassifiedFile file, ConversionRoute route, ConversionOptions options, IProgress<double>? progress, CancellationToken cancellation);
}

/// <summary>
/// The conversion registry: every offered source → target pair, which engine
/// does it and its status. Only routes an engine registered exist; a format
/// is never "converted" by renaming.
/// </summary>
public sealed class ConversionCatalog
{
    private readonly List<IConverter> converters = [];
    private readonly Dictionary<(string, string), (ConversionRoute Route, IConverter Converter)> routes = [];

    public IReadOnlyList<IConverter> Converters => converters;

    public void Register(IConverter converter)
    {
        converters.Add(converter);
        foreach (var route in converter.Routes)
        {
            if (route.Status == SupportStatus.Unavailable || route.From == route.To) continue;
            // The first engine registered for a pair wins (register the best first).
            routes.TryAdd((route.From, route.To), (route, converter));
        }
    }

    public IEnumerable<ConversionRoute> AllRoutes => routes.Values.Select(v => v.Route);

    public ConversionRoute? Find(string from, string to) => routes.TryGetValue((from, to), out var v) ? v.Route : null;

    /// <summary>Targets offered for a set of files: only those every file supports, weakest status wins.</summary>
    public IReadOnlyList<ConversionRoute> TargetsFor(IReadOnlyList<ClassifiedFile> files)
    {
        if (files.Count == 0 || files.Any(f => f.Format is null)) return [];
        var sources = files.Select(f => f.Format!.Id).Distinct().ToList();
        var targets = routes.Keys.Where(k => k.Item1 == sources[0]).Select(k => k.Item2)
            .Where(to => sources.All(s => routes.ContainsKey((s, to))))
            .ToList();
        return targets.Select(to => sources.Select(s => routes[(s, to)].Route).MaxBy(r => (int)r.Status)!).ToList();
    }

    public Task<ConversionOutput> ConvertAsync(ClassifiedFile file, string target, ConversionOptions? options = null,
                                               IProgress<double>? progress = null, CancellationToken cancellation = default)
    {
        var from = file.Format?.Id ?? throw new NotSupportedException("Unknown file format.");
        if (!routes.TryGetValue((from, target), out var entry)) throw new NotSupportedException($"{from} → {target} is not available.");
        return entry.Converter.ConvertAsync(file, entry.Route, options ?? ConversionOptions.Default, progress, cancellation);
    }

    /// <summary>Folder where results go: the chosen output folder or the original's folder.</summary>
    public static string OutputDirectory(ClassifiedFile file, ConversionOptions options) =>
        options.OutputDirectory ?? Path.GetDirectoryName(Path.GetFullPath(file.Path))!;
}
