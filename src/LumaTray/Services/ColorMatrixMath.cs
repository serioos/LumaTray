using System;
using LumaTray.Models;

namespace LumaTray.Services;

/// <summary>
/// Pure 5x5 row-vector color matrix math for Win32 MAGCOLOREFFECT and 256-entry hardware Gamma/Per-Monitor LUTs.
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
        WriteIdentityMatrix(m);
        return m;
    }

    public static void WriteIdentityMatrix(float[] destination)
    {
        Array.Clear(destination, 0, destination.Length);
        destination[0] = 1f;
        destination[6] = 1f;
        destination[12] = 1f;
        destination[18] = 1f;
        destination[24] = 1f;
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
    /// Hue -> Saturation -> Vibrance -> Grayscale -> ColorTemperature -> Tint -> RGB Gain -> ColorVision -> Contrast -> BlackLevel -> Brightness.
    /// Grayscale runs before ColorTemperature/Tint so warm monochrome presets (e.g. Reading Mono) retain their warm tone.
    /// Row-vector convention: [R', G', B', A', 1] = [R, G, B, A, 1] * M.
    /// </summary>
    public static float[] BuildColorEffectMatrix(ColorSettings rawSettings)
    {
        float[] flat = new float[25];
        BuildColorEffectMatrix(rawSettings, flat);
        return flat;
    }

    public static void BuildColorEffectMatrix(ColorSettings rawSettings, float[] destination)
    {
        ColorSettings s = rawSettings.Clamped();
        if (s.IsMatrixNeutral())
        {
            WriteIdentityMatrix(destination);
            return;
        }

        Span<double> result = stackalloc double[25];
        Span<double> step = stackalloc double[25];
        Span<double> scratch = stackalloc double[25];

        SetIdentity(result);

        // 1. Hue rotation (degrees around neutral gray axis (1, 1, 1))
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

        // 2. Saturation (Rec. 709 luminance-preserving)
        if (s.Saturation != ColorSettings.DefaultSaturation)
        {
            ApplySaturationStep(step, s.Saturation / 100.0);
            MultiplyInPlace(result, step, scratch);
        }

        // 3. Vibrance (skin-tone-protective smart saturation with exact Rec. 709 luminance preservation)
        if (s.Vibrance != ColorSettings.DefaultVibrance)
        {
            double v = s.Vibrance / 100.0;
            double satR = Math.Max(0.0, 1.0 + v * 0.42);
            double satG = Math.Max(0.0, 1.0 + v * 0.72);
            double satB = Math.Max(0.0, 1.0 + v * 0.96);

            SetIdentity(step);
            // Initial channel-weighted saturation (columns sum to 1.0 -> grays strictly neutral)
            step[0] = (1.0 - satR) * LumaR + satR;
            step[5] = (1.0 - satR) * LumaG;
            step[10] = (1.0 - satR) * LumaB;

            step[1] = (1.0 - satG) * LumaR;
            step[6] = (1.0 - satG) * LumaG + satG;
            step[11] = (1.0 - satG) * LumaB;

            step[2] = (1.0 - satB) * LumaR;
            step[7] = (1.0 - satB) * LumaG;
            step[12] = (1.0 - satB) * LumaB + satB;

            // Project out per-row Rec. 709 luminance drift so both neutral grays and luminance are preserved
            double driftR = (step[0] * LumaR + step[1] * LumaG + step[2] * LumaB) - LumaR;
            double driftG = (step[5] * LumaR + step[6] * LumaG + step[7] * LumaB) - LumaG;
            double driftB = (step[10] * LumaR + step[11] * LumaG + step[12] * LumaB) - LumaB;

            step[0] -= driftR; step[1] -= driftR; step[2] -= driftR;
            step[5] -= driftG; step[6] -= driftG; step[7] -= driftG;
            step[10] -= driftB; step[11] -= driftB; step[12] -= driftB;

            MultiplyInPlace(result, step, scratch);
        }

        // 4. Monochrome / Grayscale blend (0..100%) — applied before ColorTemp/Tint so warm mono works
        if (s.Grayscale != ColorSettings.DefaultGrayscale)
        {
            double sat = 1.0 - (s.Grayscale / 100.0);
            ApplySaturationStep(step, sat);
            MultiplyInPlace(result, step, scratch);
        }

        // 5. Color temperature (Kelvin)
        if (s.ColorTemperature != ColorSettings.DefaultTemperature)
        {
            (double tr, double tg, double tb) = KelvinToNormalizedRgb(s.ColorTemperature);
            SetIdentity(step);
            step[0] = tr;
            step[6] = tg;
            step[12] = tb;
            MultiplyInPlace(result, step, scratch);
        }

        // 6. Tint (Green <-> Magenta axis)
        if (s.Tint != ColorSettings.DefaultTint)
        {
            (double rMul, double gMul, double bMul) = TintToNormalizedRgb(s.Tint);
            SetIdentity(step);
            step[0] = rMul;
            step[6] = gMul;
            step[12] = bMul;
            MultiplyInPlace(result, step, scratch);
        }

        // 7. Per-channel RGB Gain
        if (s.RedGain != ColorSettings.DefaultRgbGain ||
            s.GreenGain != ColorSettings.DefaultRgbGain ||
            s.BlueGain != ColorSettings.DefaultRgbGain)
        {
            SetIdentity(step);
            step[0] = s.RedGain / 100.0;
            step[6] = s.GreenGain / 100.0;
            step[12] = s.BlueGain / 100.0;
            MultiplyInPlace(result, step, scratch);
        }

        // 8. Color-Vision Correction / Simulation filter
        if (s.ColorVisionMode != ColorVisionMode.None)
        {
            ApplyColorVisionStep(step, s.ColorVisionMode);
            MultiplyInPlace(result, step, scratch);
        }

        // 9. Contrast (scale around 0.5 midpoint)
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

        // 10. Black Level / Shadow Lift (lifts or lowers blacks while anchoring white point at 1.0)
        if (s.BlackLevel != ColorSettings.DefaultBlackLevel)
        {
            double lift = (s.BlackLevel / 100.0) * 0.48; // [-0.12 .. +0.12]
            double scale = 1.0 - lift;

            SetIdentity(step);
            step[0] = scale;
            step[6] = scale;
            step[12] = scale;
            step[20] = lift;
            step[21] = lift;
            step[22] = lift;

            MultiplyInPlace(result, step, scratch);
        }

        // 11. Brightness (offset in [-0.5, +0.5] mapped cleanly to [-0.35, +0.35] so extremes stay usable)
        if (s.Brightness != ColorSettings.DefaultBrightness)
        {
            double b = (s.Brightness / 100.0) * 0.70;
            SetIdentity(step);
            step[20] = b;
            step[21] = b;
            step[22] = b;

            MultiplyInPlace(result, step, scratch);
        }

        for (int i = 0; i < 25; i++)
        {
            destination[i] = (float)result[i];
        }
    }

    private static void ApplySaturationStep(Span<double> step, double sat)
    {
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
    }

    /// <summary>
    /// Row-vector 3x3 matrices for CVD simulation (Vienot/Machado) and Daltonization correction.
    /// Note: Row-vector convention means M_row = Transpose(M_col).
    /// </summary>
    private static void ApplyColorVisionStep(Span<double> step, ColorVisionMode mode)
    {
        SetIdentity(step);

        switch (mode)
        {
            case ColorVisionMode.ProtanopiaSimulate:
                SetColorMatrix3x3(step,
                    0.56667, 0.43333, 0.00000,
                    0.55833, 0.44167, 0.00000,
                    0.00000, 0.24167, 0.75833);
                break;

            case ColorVisionMode.DeuteranopiaSimulate:
                SetColorMatrix3x3(step,
                    0.62500, 0.37500, 0.00000,
                    0.70000, 0.30000, 0.00000,
                    0.00000, 0.30000, 0.70000);
                break;

            case ColorVisionMode.TritanopiaSimulate:
                SetColorMatrix3x3(step,
                    0.95000, 0.05000, 0.00000,
                    0.00000, 0.43333, 0.56667,
                    0.00000, 0.47500, 0.52500);
                break;

            case ColorVisionMode.ProtanopiaCorrect:
                SetColorMatrix3x3(step,
                    1.00000, 0.00000, 0.00000,
                    0.30333, 0.69667, 0.00000,
                    0.30333, -0.30333, 1.00000);
                break;

            case ColorVisionMode.DeuteranopiaCorrect:
                SetColorMatrix3x3(step,
                    0.73750, 0.26250, 0.00000,
                    0.00000, 1.00000, 0.00000,
                    -0.49000, 0.49000, 1.00000);
                break;

            case ColorVisionMode.TritanopiaCorrect:
                SetColorMatrix3x3(step,
                    1.00000, 0.33250, -0.33250,
                    0.00000, 1.33250, -0.33250,
                    0.00000, 0.00000, 1.00000);
                break;
        }
    }

    private static void SetColorMatrix3x3(
        Span<double> step,
        double rr, double rg, double rb,
        double gr, double gg, double gb,
        double br, double bg, double bb)
    {
        step[0] = rr; step[5] = rg; step[10] = rb;
        step[1] = gr; step[6] = gg; step[11] = gb;
        step[2] = br; step[7] = bg; step[12] = bb;
    }

    public static (double R, double G, double B) TintToNormalizedRgb(int tint)
    {
        int clamped = Math.Clamp(tint, ColorSettings.MinTint, ColorSettings.MaxTint);
        if (clamped == 0)
        {
            return (1.0, 1.0, 1.0);
        }

        double t = (clamped / 100.0) * 0.36;
        double r = 1.0 + t * 0.5;
        double g = 1.0 - t;
        double b = 1.0 + t * 0.5;

        double maxChannel = Math.Max(r, Math.Max(g, b));
        if (maxChannel > 0.0)
        {
            r /= maxChannel;
            g /= maxChannel;
            b /= maxChannel;
        }

        return (r, g, b);
    }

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
        var ramp = new NativeMethods.GammaRamp
        {
            Red = new ushort[256],
            Green = new ushort[256],
            Blue = new ushort[256]
        };
        BuildGammaRamp(gamma, baseline, ref ramp);
        return ramp;
    }

    internal static void BuildGammaRamp(double gamma, NativeMethods.GammaRamp? baseline, ref NativeMethods.GammaRamp destination)
    {
        double safeGamma = double.IsFinite(gamma)
            ? Math.Clamp(gamma, ColorSettings.MinGamma, ColorSettings.MaxGamma)
            : ColorSettings.DefaultGamma;
        double invGamma = 1.0 / safeGamma;

        bool hasBaseline = baseline.HasValue &&
                           baseline.Value.Red is { Length: 256 } &&
                           baseline.Value.Green is { Length: 256 } &&
                           baseline.Value.Blue is { Length: 256 };

        if (hasBaseline)
        {
            NativeMethods.GammaRamp baseRamp = baseline!.Value;
            for (int i = 0; i < 256; i++)
            {
                destination.Red[i] = ApplyGammaToValue(baseRamp.Red[i], invGamma);
                destination.Green[i] = ApplyGammaToValue(baseRamp.Green[i], invGamma);
                destination.Blue[i] = ApplyGammaToValue(baseRamp.Blue[i], invGamma);
            }
        }
        else
        {
            for (int i = 0; i < 256; i++)
            {
                double normalized = i / 255.0;
                ushort val = (ushort)Math.Clamp(Math.Round(Math.Pow(normalized, invGamma) * 65535.0), 0.0, 65535.0);
                destination.Red[i] = val;
                destination.Green[i] = val;
                destination.Blue[i] = val;
            }
        }
    }

    /// <summary>
    /// Builds a per-monitor 256-entry LUT combining Color Temperature, Tint, RGB Gain, Contrast, Black Level, Brightness, and Gamma.
    /// Applies Gamma last to match the All-Displays DWM matrix + hardware gamma pipeline.
    /// </summary>
    internal static NativeMethods.GammaRamp BuildPerMonitorLutRamp(ColorSettings rawSettings, NativeMethods.GammaRamp? baseline)
    {
        var ramp = new NativeMethods.GammaRamp
        {
            Red = new ushort[256],
            Green = new ushort[256],
            Blue = new ushort[256]
        };
        BuildPerMonitorLutRamp(rawSettings, baseline, ref ramp);
        return ramp;
    }

    internal static void BuildPerMonitorLutRamp(ColorSettings rawSettings, NativeMethods.GammaRamp? baseline, ref NativeMethods.GammaRamp destination)
    {
        ColorSettings s = rawSettings.Clamped();
        double invGamma = 1.0 / s.Gamma;
        (double tr, double tg, double tb) = KelvinToNormalizedRgb(s.ColorTemperature);
        (double tintR, double tintG, double tintB) = TintToNormalizedRgb(s.Tint);

        double gainR = tr * tintR * (s.RedGain / 100.0);
        double gainG = tg * tintG * (s.GreenGain / 100.0);
        double gainB = tb * tintB * (s.BlueGain / 100.0);

        double contrast = s.Contrast / 100.0;
        double blackLift = (s.BlackLevel / 100.0) * 0.48;
        double brightness = (s.Brightness / 100.0) * 0.70;

        bool hasBaseline = baseline.HasValue &&
                           baseline.Value.Red is { Length: 256 } &&
                           baseline.Value.Green is { Length: 256 } &&
                           baseline.Value.Blue is { Length: 256 };

        for (int i = 0; i < 256; i++)
        {
            double baseR = hasBaseline ? baseline!.Value.Red[i] / 65535.0 : i / 255.0;
            double baseG = hasBaseline ? baseline!.Value.Green[i] / 65535.0 : i / 255.0;
            double baseB = hasBaseline ? baseline!.Value.Blue[i] / 65535.0 : i / 255.0;

            destination.Red[i] = EvaluateLutChannel(baseR, invGamma, gainR, contrast, blackLift, brightness);
            destination.Green[i] = EvaluateLutChannel(baseG, invGamma, gainG, contrast, blackLift, brightness);
            destination.Blue[i] = EvaluateLutChannel(baseB, invGamma, gainB, contrast, blackLift, brightness);
        }
    }

    private static ushort EvaluateLutChannel(
        double x,
        double invGamma,
        double channelGain,
        double contrast,
        double blackLift,
        double brightness)
    {
        double y = Math.Clamp(x, 0.0, 1.0);
        y *= channelGain;
        y = (y - 0.5) * contrast + 0.5;
        y = y * (1.0 - blackLift) + blackLift;
        y += brightness;
        y = Math.Pow(Math.Clamp(y, 0.0, 1.0), invGamma);
        return (ushort)Math.Clamp(Math.Round(y * 65535.0), 0.0, 65535.0);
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
