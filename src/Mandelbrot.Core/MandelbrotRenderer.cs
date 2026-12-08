using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Threading.Tasks;

namespace Mandelbrot.Core;

/// <summary>Renders Mandelbrot pixels using the C# SIMD library or the native x64 AVX2 library.</summary>
public static class MandelbrotRenderer
{
    private const double RealMinimum = -2.5;
    private const double MaximumMagnitudeSquared = 4.0;
    private const double InteriorTestTolerance = 1e-14;
    private const double InverseLog2 = 1.4426950408889634;
    private static readonly Vector<double> LaneOffsets = CreateLaneOffsets();

    public static int LogicalProcessorCount => Math.Clamp(Environment.ProcessorCount, 1, 64);

    public static bool IsAssemblyAvailable
    {
        get
        {
            if (!Environment.Is64BitProcess || !Avx2.IsSupported)
                return false;

            var path = Path.Combine(AppContext.BaseDirectory, "MandelbrotAsm.dll");
            if (!File.Exists(path) || !NativeLibrary.TryLoad(path, out var handle))
                return false;

            NativeLibrary.Free(handle);
            return true;
        }
    }

    public static int[] Render(
        RenderSettings settings,
        RendererKind renderer,
        CancellationToken cancellationToken = default,
        IProgress<int>? rowProgress = null)
    {
        Validate(settings);
        if (renderer == RendererKind.Assembly && !IsAssemblyAvailable)
            throw new PlatformNotSupportedException("Biblioteka ASM wymaga procesu x64, procesora AVX2 i pliku MandelbrotAsm.dll.");

        var pixels = new int[checked(settings.Width * settings.Height)];
        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = settings.ThreadCount,
            CancellationToken = cancellationToken
        };
        var gradientPalette = settings.ColorMappingMode == ColorMappingMode.Gradient
            ? CreateGradientPalette(settings)
            : null;
        var completedRows = 0;
        var progressStep = Math.Max(1, settings.Height / 100);

        Parallel.For(0, settings.Height, options,
            () => new RowScratch(settings.Width),
            (row, _, scratch) =>
            {
                if (renderer == RendererKind.Managed)
                    RenderManagedRow(settings, row, scratch);
                else
                    RenderAssemblyRow(settings, row, scratch);

                var destination = row * settings.Width;
                for (var x = 0; x < settings.Width; x++)
                    pixels[destination + x] = Colorize(scratch.Iterations[x], scratch.MagnitudesSquared[x], settings, gradientPalette);

                var done = Interlocked.Increment(ref completedRows);
                if (rowProgress is not null && (done % progressStep == 0 || done == settings.Height))
                    rowProgress.Report(done * 100 / settings.Height);

                return scratch;
            }, _ => { });

        return pixels;
    }

    private static void RenderManagedRow(RenderSettings settings, int row, RowScratch scratch)
    {
        var scale = Math.Max(3.5 / settings.Width, 2.5 / settings.Height);
        var imaginary = (settings.Height / 2.0 - row) * scale;
        var vectorWidth = Vector<double>.Count;
        var limit = settings.Width - settings.Width % vectorWidth;
        var maxIterations = new Vector<double>(settings.MaxIterations);
        var magnitudeLimit = new Vector<double>(MaximumMagnitudeSquared);
        var quarter = new Vector<double>(0.25);
        var cardioidTolerance = new Vector<double>(InteriorTestTolerance);
        var bulbLimit = new Vector<double>(0.0625 - InteriorTestTolerance);
        var one = Vector<double>.One;
        var imaginaryVector = new Vector<double>(imaginary);
        var imaginarySquared = imaginaryVector * imaginaryVector;
        var scaleVector = new Vector<double>(scale);

        for (var x = 0; x < limit; x += vectorWidth)
        {
            var realBase = new Vector<double>(x) * scaleVector + new Vector<double>(RealMinimum);
            var real = realBase + LaneOffsets * scaleVector;
            var initialMagnitudeSquared = real * real + imaginarySquared;
            var escapedOnFirstIteration = Vector.GreaterThan(initialMagnitudeSquared, magnitudeLimit);
            var cardioidX = real - quarter;
            var cardioidQ = cardioidX * cardioidX + imaginarySquared;
            var mainCardioid = Vector.LessThanOrEqual(
                cardioidQ * (cardioidQ + cardioidX),
                imaginarySquared * quarter - cardioidTolerance);
            var bulbX = real + one;
            var period2Bulb = Vector.LessThanOrEqual(
                bulbX * bulbX + imaginarySquared,
                bulbLimit);
            var knownInterior = Vector.BitwiseOr(mainCardioid, period2Bulb);

            var zr = Vector<double>.Zero;
            var zi = Vector<double>.Zero;
            var iterations = Vector.ConditionalSelect(escapedOnFirstIteration, one, Vector<double>.Zero);
            iterations = Vector.ConditionalSelect(knownInterior, maxIterations, iterations);
            var magnitudeSquared = Vector.ConditionalSelect(escapedOnFirstIteration, initialMagnitudeSquared, Vector<double>.Zero);

            while (true)
            {
                var active = Vector.BitwiseAnd(
                    Vector.LessThan(iterations, maxIterations),
                    Vector.LessThanOrEqual(magnitudeSquared, magnitudeLimit));
                if (Vector.EqualsAll<long>(active, Vector<long>.Zero))
                    break;

                var activeLanes = Vector.AsVectorDouble(active);
                var zrSquared = zr * zr;
                var ziSquared = zi * zi;
                var nextReal = zrSquared - ziSquared + real;
                var nextImaginary = (new Vector<double>(2.0) * zr * zi) + imaginaryVector;
                zr = Vector.ConditionalSelect(activeLanes, nextReal, zr);
                zi = Vector.ConditionalSelect(activeLanes, nextImaginary, zi);
                iterations = Vector.ConditionalSelect(activeLanes, iterations + one, iterations);
                magnitudeSquared = zr * zr + zi * zi;
            }

            for (var lane = 0; lane < vectorWidth; lane++)
            {
                scratch.Iterations[x + lane] = (int)iterations[lane];
                scratch.MagnitudesSquared[x + lane] = magnitudeSquared[lane];
            }
        }

        for (var x = limit; x < settings.Width; x++)
        {
            var real = RealMinimum + x * scale;
            var magnitudeSquared = real * real + imaginary * imaginary;
            if (magnitudeSquared > MaximumMagnitudeSquared)
            {
                scratch.Iterations[x] = 1;
                scratch.MagnitudesSquared[x] = magnitudeSquared;
                continue;
            }

            var zr = 0.0;
            var zi = 0.0;
            var iteration = 0;
            if (IsInsideMainCardioidOrPeriod2Bulb(real, imaginary))
            {
                scratch.Iterations[x] = settings.MaxIterations;
                scratch.MagnitudesSquared[x] = 0.0;
                continue;
            }

            magnitudeSquared = 0.0;
            while (iteration < settings.MaxIterations && magnitudeSquared <= MaximumMagnitudeSquared)
            {
                var nextReal = zr * zr - zi * zi + real;
                zi = 2.0 * zr * zi + imaginary;
                zr = nextReal;
                magnitudeSquared = zr * zr + zi * zi;
                iteration++;
            }

            scratch.Iterations[x] = iteration;
            scratch.MagnitudesSquared[x] = magnitudeSquared;
        }
    }

    private static bool IsInsideMainCardioidOrPeriod2Bulb(double real, double imaginary)
    {
        var imaginarySquared = imaginary * imaginary;
        var cardioidX = real - 0.25;
        var cardioidQ = cardioidX * cardioidX + imaginarySquared;
        var inMainCardioid = cardioidQ * (cardioidQ + cardioidX) <= imaginarySquared * 0.25 - InteriorTestTolerance;
        var bulbX = real + 1.0;
        var inPeriod2Bulb = bulbX * bulbX + imaginarySquared <= 0.0625 - InteriorTestTolerance;
        return inMainCardioid || inPeriod2Bulb;
    }

    private static unsafe void RenderAssemblyRow(RenderSettings settings, int row, RowScratch scratch)
    {
        if ((settings.Width & 3) != 0)
            throw new ArgumentException("Szerokość obrazu dla biblioteki ASM musi być podzielna przez 4.", nameof(settings));

        var scale = Math.Max(3.5 / settings.Width, 2.5 / settings.Height);
        fixed (int* iterations = scratch.Iterations)
        fixed (double* magnitudes = scratch.MagnitudesSquared)
        {
            var args = new NativeRowArgs
            {
                Width = settings.Width,
                Height = settings.Height,
                Row = row,
                MaxIterations = settings.MaxIterations,
                RealMinimum = RealMinimum,
                Scale = scale,
                Iterations = iterations,
                MagnitudesSquared = magnitudes
            };
            MandelbrotAsm_RenderRow(&args);
        }
    }

    private static int Colorize(int iterations, double magnitudeSquared, RenderSettings settings, int[]? gradientPalette)
    {
        if (iterations >= settings.MaxIterations)
            return settings.InteriorColor;

        if (settings.ColorMappingMode == ColorMappingMode.IterationBands)
        {
            var band = Math.Min(4, (int)((long)iterations * 5 / settings.MaxIterations));
            return settings.IterationBandColors[band];
        }

        var palette = gradientPalette!;
        if (!settings.SmoothColoring)
            return palette[iterations];

        var logMagnitudeSquared = Math.Log(magnitudeSquared);
        var smooth = iterations + 1.0 - Math.Log(logMagnitudeSquared * 0.5) * InverseLog2;
        var position = Math.Clamp(smooth, 0.0, settings.MaxIterations);

        var lower = (int)position;
        if (lower >= settings.MaxIterations)
            return palette[settings.MaxIterations];

        return Interpolate(palette[lower], palette[lower + 1], position - lower);
    }

    private static int[] CreateGradientPalette(RenderSettings settings)
    {
        var palette = new int[settings.MaxIterations + 1];
        var logDenominator = Math.Log(1.0 + settings.MaxIterations);
        for (var iteration = 0; iteration <= settings.MaxIterations; iteration++)
        {
            var blend = Math.Log(1.0 + iteration) / logDenominator;
            palette[iteration] = Interpolate(settings.StartColor, settings.EndColor, blend);
        }

        return palette;
    }

    private static int Interpolate(int start, int end, double blend)
    {
        var a = BlendChannel((start >> 24) & 0xFF, (end >> 24) & 0xFF, blend);
        var r = BlendChannel((start >> 16) & 0xFF, (end >> 16) & 0xFF, blend);
        var g = BlendChannel((start >> 8) & 0xFF, (end >> 8) & 0xFF, blend);
        var b = BlendChannel(start & 0xFF, end & 0xFF, blend);
        return (a << 24) | (r << 16) | (g << 8) | b;
    }

    private static int BlendChannel(int start, int end, double blend) =>
        Math.Clamp((int)Math.Round(start + (end - start) * blend), 0, 255);

    private static Vector<double> CreateLaneOffsets()
    {
        var offsets = new double[Vector<double>.Count];
        for (var lane = 0; lane < offsets.Length; lane++)
            offsets[lane] = lane;
        return new Vector<double>(offsets);
    }

    private static void Validate(RenderSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.Width is < 32 or > 8192)
            throw new ArgumentOutOfRangeException(nameof(settings.Width), "Szerokość musi mieścić się w zakresie 32–8192 pikseli.");
        if (settings.Height is < 32 or > 8192)
            throw new ArgumentOutOfRangeException(nameof(settings.Height), "Wysokość musi mieścić się w zakresie 32–8192 pikseli.");
        if (settings.MaxIterations is < 1 or > 10000)
            throw new ArgumentOutOfRangeException(nameof(settings.MaxIterations), "Limit iteracji musi mieścić się w zakresie 1–10000.");
        if (settings.ThreadCount is < 1 or > 64)
            throw new ArgumentOutOfRangeException(nameof(settings.ThreadCount), "Liczba wątków musi mieścić się w zakresie 1–64.");
        ArgumentNullException.ThrowIfNull(settings.IterationBandColors);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    private unsafe struct NativeRowArgs
    {
        public int Width;
        public int Height;
        public int Row;
        public int MaxIterations;
        public double RealMinimum;
        public double Scale;
        public int* Iterations;
        public double* MagnitudesSquared;
    }

    [DllImport("MandelbrotAsm.dll", EntryPoint = "MandelbrotAsm_RenderRow", CallingConvention = CallingConvention.Cdecl)]
    private static extern unsafe void MandelbrotAsm_RenderRow(NativeRowArgs* args);

    private sealed class RowScratch(int width)
    {
        public int[] Iterations { get; } = new int[width];
        public double[] MagnitudesSquared { get; } = new double[width];
    }
}
