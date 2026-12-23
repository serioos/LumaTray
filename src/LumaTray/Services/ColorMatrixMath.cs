using System;
using LumaTray.Models;

namespace LumaTray.Services;

/// <summary>
/// Pure 5x5 row-vector color matrix math for Win32 MAGCOLOREFFECT and 256-entry hardware Gamma LUTs.
/// </summary>
public static class ColorMatrixMath
{
    // Rec. 709 perceptual luminance weights
    private const double LumaR = 0.2126;
    private const double LumaG = 0.7152;
    private const double LumaB = 0.0722;

    // Precomputed 6500K reference point
    private static readonly (double R, double G, double B) Ref6500 = RawKelvinToRgb(ColorSettings.DefaultTemperature);

    public static float[] BuildIdentityMatrix()
    {
        float[] m = new float[25];
        m[0] = 1f;
        m[6] = 1f;
        m[12] = 1f;
        m[18] = 1f;
        m[24] = 1f;
        return m;
    }

    public static bool AreMatricesNearlyEqual(float[]? a, float[]? b, float epsilon = 1e-4f)
    {
        if (a is not { Length: 25 } || b is not { Length: 25 })
        {
            return false;
        }

        for (int i = 0; i < 25; i++)
        {
            if (MathF.Abs(a[i] - b[i]) > epsilon)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Builds a composed 5x5 row-major matrix:
    /// ColorTemperature -> Hue -> Saturation -> Contrast -> Brightness.
    /// Row-vector convention: [R', G', B', A', 1] = [R, G, B, A, 1] * M.
    /// </summary>
    public static float[] BuildColorEffectMatrix(ColorSettings rawSettings)
    {
        ColorSettings s = rawSettings.Clamped();
        if (s.IsMatrixNeutral())
        {
            return BuildIdentityMatrix();
        }

        Span<double> result = stackalloc double[25];
        Span<double> step = stackalloc double[25];
        Span<double> scratch = stackalloc double[25];

        SetIdentity(result);

        // 1. Color temperature (Kelvin)
        if (s.ColorTemperature != ColorSettings.DefaultTemperature)
        {
            (double tr, double tg, double tb) = KelvinToNormalizedRgb(s.ColorTemperature);
            SetIdentity(step);
            step[0] = tr;
            step[6] = tg;
            step[12] = tb;
            MultiplyInPlace(result, step, scratch);
        }

        // 2. Hue rotation (degrees around neutral gray axis (1, 1, 1))
        if (s.Hue != ColorSettings.DefaultHue)
        {
            double rad = s.Hue * Math.PI / 180.0;
            double cos = Math.Cos(rad);
            double sin = Math.Sin(rad);
            double k = (1.0 - cos) / 3.0;
            double q = sin / Math.Sqrt(3.0);

            SetIdentity(step);
            step[0] = cos + k;
            step[1] = k + q;
            step[2] = k - q;

            step[5] = k - q;
            step[6] = cos + k;
            step[7] = k + q;

            step[10] = k + q;
            step[11] = k - q;
            step[12] = cos + k;

            MultiplyInPlace(result, step, scratch);
        }

        // 3. Saturation (Rec. 709 luminance-preserving)
        if (s.Saturation != ColorSettings.DefaultSaturation)
        {
            double sat = s.Saturation / 100.0;
            double inv = 1.0 - sat;
            double sr = inv * LumaR;
            double sg = inv * LumaG;
            double sb = inv * LumaB;

            SetIdentity(step);
            step[0] = sr + sat;
            step[1] = sr;
            step[2] = sr;

            step[5] = sg;
            step[6] = sg + sat;
            step[7] = sg;

            step[10] = sb;
            step[11] = sb;
            step[12] = sb + sat;

            MultiplyInPlace(result, step, scratch);
        }

        // 4. Contrast (scale around 0.5 midpoint)
        if (s.Contrast != ColorSettings.DefaultContrast)
        {
            double c = s.Contrast / 100.0;
            double offset = 0.5 * (1.0 - c);

            SetIdentity(step);
            step[0] = c;
            step[6] = c;
            step[12] = c;
            step[20] = offset;
            step[21] = offset;
            step[22] = offset;

            MultiplyInPlace(result, step, scratch);
        }

        // 5. Brightness (offset in [-0.5, +0.5] mapped cleanly to [-0.35, +0.35] so extremes stay usable)
        if (s.Brightness != ColorSettings.DefaultBrightness)
        {
            double b = (s.Brightness / 100.0) * 0.70;
            SetIdentity(step);
            step[20] = b;
            step[21] = b;
            step[22] = b;

            MultiplyInPlace(result, step, scratch);
        }

        float[] flat = new float[25];
        for (int i = 0; i < 25; i++)
        {
            flat[i] = (float)result[i];
        }

        return flat;
    }

    /// <summary>
    /// Converts color temperature in Kelvin [2700..10000] to RGB multipliers normalized to 6500K = (1, 1, 1).
    /// Based on Tanner Helland's Planckian locus approximation.
    /// </summary>
    public static (double R, double G, double B) KelvinToNormalizedRgb(int kelvin)
    {
        int clamped = Math.Clamp(kelvin, ColorSettings.MinTemperature, ColorSettings.MaxTemperature);
        if (clamped == ColorSettings.DefaultTemperature)
        {
            return (1.0, 1.0, 1.0);
        }

        (double r, double g, double b) = RawKelvinToRgb(clamped);

        double nr = r / Ref6500.R;
        double ng = g / Ref6500.G;
        double nb = b / Ref6500.B;

        // Normalize so the strongest channel is 1.0 (prevents highlight clipping)
        double maxChannel = Math.Max(nr, Math.Max(ng, nb));
        if (maxChannel > 0.0)
        {
            nr /= maxChannel;
            ng /= maxChannel;
            nb /= maxChannel;
        }

        return (nr, ng, nb);
    }

    private static (double R, double G, double B) RawKelvinToRgb(int kelvin)
    {
        double temp = kelvin / 100.0;
        double r, g, b;

        if (temp <= 66.0)
        {
            r = 255.0;
            g = 99.4708025861 * Math.Log(temp) - 161.1195681661;
            b = temp <= 19.0 ? 0.0 : 138.5177312231 * Math.Log(temp - 10.0) - 305.0447927307;
        }
        else
        {
            r = 329.698727446 * Math.Pow(temp - 60.0, -0.1332047592);
            g = 288.1221695283 * Math.Pow(temp - 60.0, -0.0755148492);
            b = 255.0;
        }

        return (
            Math.Clamp(r, 0.0, 255.0) / 255.0,
            Math.Clamp(g, 0.0, 255.0) / 255.0,
            Math.Clamp(b, 0.0, 255.0) / 255.0
        );
    }

    internal static NativeMethods.GammaRamp BuildGammaRamp(double gamma, NativeMethods.GammaRamp? baseline)
    {
        double safeGamma = double.IsFinite(gamma)
            ? Math.Clamp(gamma, ColorSettings.MinGamma, ColorSettings.MaxGamma)
            : ColorSettings.DefaultGamma;
        double invGamma = 1.0 / safeGamma;

        var ramp = new NativeMethods.GammaRamp
        {
            Red = new ushort[256],
            Green = new ushort[256],
            Blue = new ushort[256]
        };

        bool hasBaseline = baseline.HasValue &&
                           baseline.Value.Red is { Length: 256 } &&
                           baseline.Value.Green is { Length: 256 } &&
                           baseline.Value.Blue is { Length: 256 };

        if (hasBaseline)
        {
            NativeMethods.GammaRamp baseRamp = baseline!.Value;
            for (int i = 0; i < 256; i++)
            {
                ramp.Red[i] = ApplyGammaToValue(baseRamp.Red[i], invGamma);
                ramp.Green[i] = ApplyGammaToValue(baseRamp.Green[i], invGamma);
                ramp.Blue[i] = ApplyGammaToValue(baseRamp.Blue[i], invGamma);
            }
        }
        else
        {
            for (int i = 0; i < 256; i++)
            {
                double normalized = i / 255.0;
                ushort val = (ushort)Math.Clamp(Math.Round(Math.Pow(normalized, invGamma) * 65535.0), 0.0, 65535.0);
                ramp.Red[i] = val;
                ramp.Green[i] = val;
                ramp.Blue[i] = val;
            }
        }

        return ramp;
    }

    private static ushort ApplyGammaToValue(ushort baselineValue, double invGamma)
    {
        double normalized = baselineValue / 65535.0;
        double adjusted = Math.Pow(normalized, invGamma);
        return (ushort)Math.Clamp(Math.Round(adjusted * 65535.0), 0.0, 65535.0);
    }

    private static void SetIdentity(Span<double> m)
    {
        m.Clear();
        m[0] = 1.0;
        m[6] = 1.0;
        m[12] = 1.0;
        m[18] = 1.0;
        m[24] = 1.0;
    }

    private static void MultiplyInPlace(Span<double> a, ReadOnlySpan<double> b, Span<double> scratch)
    {
        for (int r = 0; r < 5; r++)
        {
            int rowOffset = r * 5;
            for (int c = 0; c < 5; c++)
            {
                double sum = 0.0;
                for (int k = 0; k < 5; k++)
                {
                    sum += a[rowOffset + k] * b[k * 5 + c];
                }
                scratch[rowOffset + c] = sum;
            }
        }

        scratch.CopyTo(a);
    }
}
