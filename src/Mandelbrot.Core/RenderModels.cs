namespace Mandelbrot.Core;

public enum RendererKind
{
    Managed,
    Assembly
}

public enum ColorMappingMode
{
    Gradient,
    IterationBands
}

public sealed record IterationBandColors(int First, int Second, int Third, int Fourth, int Fifth)
{
    public int this[int index] => index switch
    {
        0 => First,
        1 => Second,
        2 => Third,
        3 => Fourth,
        4 => Fifth,
        _ => throw new ArgumentOutOfRangeException(nameof(index))
    };
}

public sealed record RenderSettings(
    int Width,
    int Height,
    int MaxIterations,
    int ThreadCount,
    int StartColor,
    int EndColor,
    int InteriorColor,
    bool SmoothColoring,
    ColorMappingMode ColorMappingMode,
    IterationBandColors IterationBandColors);

public sealed record BenchmarkDataset(string Name, int Width, int Height, int MaxIterations)
{
    public static IReadOnlyList<BenchmarkDataset> Standard { get; } =
    [
        new("Mały", 320, 240, 120),
        new("Średni", 640, 480, 200),
        new("Duży", 960, 720, 280)
    ];
}

public sealed record BenchmarkResult(
    string Dataset,
    string Library,
    int Width,
    int Height,
    int MaxIterations,
    int ThreadCount,
    int Samples,
    double AverageMilliseconds);

public sealed record BenchmarkProgress(int Completed, int Total, string Message);
