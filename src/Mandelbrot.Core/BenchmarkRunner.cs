using System.Diagnostics;

namespace Mandelbrot.Core;

public static class BenchmarkRunner
{
    public static IReadOnlyList<BenchmarkResult> Run(
        int startColor,
        int endColor,
        int interiorColor,
        bool smoothColoring,
        ColorMappingMode colorMappingMode,
        IterationBandColors iterationBandColors,
        CancellationToken cancellationToken,
        IProgress<BenchmarkProgress>? progress = null)
    {
        if (!MandelbrotRenderer.IsAssemblyAvailable)
            throw new PlatformNotSupportedException("Benchmark wymaga zbudowanej biblioteki ASM x64 i procesora AVX2.");

        int[] threadCounts = [1, 2, 4, 8, 16, 32, 64];
        var total = BenchmarkDataset.Standard.Count * 2 * threadCounts.Length * 5;
        var completed = 0;
        var results = new List<BenchmarkResult>(BenchmarkDataset.Standard.Count * 2 * threadCounts.Length);

        foreach (var dataset in BenchmarkDataset.Standard)
        {
            foreach (var renderer in new[] { RendererKind.Managed, RendererKind.Assembly })
            {
                foreach (var threads in threadCounts)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var settings = new RenderSettings(
                        dataset.Width,
                        dataset.Height,
                        dataset.MaxIterations,
                        threads,
                        startColor,
                        endColor,
                        interiorColor,
                        smoothColoring,
                        colorMappingMode,
                        iterationBandColors);

                    // Compile/JIT and warm the selected path before recording the five measured calls.
                    var warmup = MandelbrotRenderer.Render(settings, renderer, cancellationToken);
                    GC.KeepAlive(warmup);

                    double totalMilliseconds = 0;
                    for (var sample = 0; sample < 5; sample++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var stopwatch = Stopwatch.StartNew();
                        var pixels = MandelbrotRenderer.Render(settings, renderer, cancellationToken);
                        stopwatch.Stop();
                        GC.KeepAlive(pixels);
                        totalMilliseconds += stopwatch.Elapsed.TotalMilliseconds;
                        completed++;
                        progress?.Report(new BenchmarkProgress(
                            completed,
                            total,
                            $"{dataset.Name} · {LibraryName(renderer)} · {threads} wątków · próba {sample + 1}/5"));
                    }

                    results.Add(new BenchmarkResult(
                        dataset.Name,
                        LibraryName(renderer),
                        dataset.Width,
                        dataset.Height,
                        dataset.MaxIterations,
                        threads,
                        5,
                        totalMilliseconds / 5.0));
                }
            }
        }

        return results;
    }

    public static string LibraryName(RendererKind kind) => kind switch
    {
        RendererKind.Managed => "C# · SIMD",
        RendererKind.Assembly => "ASM x64 · AVX2",
        _ => kind.ToString()
    };
}
