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

    /// <summary>
    /// Builds a composed 5x5 row-major matrix:
    /// ColorTemperature -> Hue -> Saturation -> Contrast -> Brightness.
    /// Row-vector convention: [R', G', B', A', 1] = [R, G, B, A, 1] * M.
    /// </summary>
    public static float[] BuildColorEffectMatrix(ColorSettings rawSettings)
    {
        ColorSettings s = rawSettings.Clamped();

        double[,] result = Identity5x5();

        // 1. Color temperature (Kelvin)
        if (s.ColorTemperature != ColorSettings.DefaultTemperature)
        {
            (double tr, double tg, double tb) = KelvinToNormalizedRgb(s.ColorTemperature);
            double[,] tempMat = Identity5x5();
            tempMat[0, 0] = tr;
            tempMat[1, 1] = tg;
            tempMat[2, 2] = tb;
            result = Multiply5x5(result, tempMat);
        }

        // 2. Hue rotation (degrees around neutral gray axis (1, 1, 1))
        if (s.Hue != ColorSettings.DefaultHue)
        {
            double rad = s.Hue * Math.PI / 180.0;
            double cos = Math.Cos(rad);
            double sin = Math.Sin(rad);
            double k = (1.0 - cos) / 3.0;
            double q = sin / Math.Sqrt(3.0);

            double[,] hueMat = Identity5x5();
            hueMat[0, 0] = cos + k;
            hueMat[0, 1] = k + q;
            hueMat[0, 2] = k - q;

            hueMat[1, 0] = k - q;
            hueMat[1, 1] = cos + k;
            hueMat[1, 2] = k + q;

            hueMat[2, 0] = k + q;
            hueMat[2, 1] = k - q;
            hueMat[2, 2] = cos + k;

            result = Multiply5x5(result, hueMat);
        }

        // 3. Saturation (Rec. 709 luminance-preserving)
        if (s.Saturation != ColorSettings.DefaultSaturation)
        {
            double sat = s.Saturation / 100.0;
            double inv = 1.0 - sat;
            double sr = inv * LumaR;
            double sg = inv * LumaG;
            double sb = inv * LumaB;

            double[,] satMat = Identity5x5();
            satMat[0, 0] = sr + sat;
            satMat[0, 1] = sr;
            satMat[0, 2] = sr;

            satMat[1, 0] = sg;
            satMat[1, 1] = sg + sat;
            satMat[1, 2] = sg;

            satMat[2, 0] = sb;
            satMat[2, 1] = sb;
            satMat[2, 2] = sb + sat;

            result = Multiply5x5(result, satMat);
        }

        // 4. Contrast (scale around 0.5 midpoint)
        if (s.Contrast != ColorSettings.DefaultContrast)
        {
            double c = s.Contrast / 100.0;
            double offset = 0.5 * (1.0 - c);

            double[,] contrastMat = Identity5x5();
            contrastMat[0, 0] = c;
            contrastMat[1, 1] = c;
            contrastMat[2, 2] = c;
            contrastMat[4, 0] = offset;
            contrastMat[4, 1] = offset;
            contrastMat[4, 2] = offset;

            result = Multiply5x5(result, contrastMat);
        }

        // 5. Brightness (offset in [-0.5, +0.5] mapped cleanly to [-0.35, +0.35] so extremes stay usable)
        if (s.Brightness != ColorSettings.DefaultBrightness)
        {
            double b = (s.Brightness / 100.0) * 0.70;
            double[,] brightMat = Identity5x5();
            brightMat[4, 0] = b;
            brightMat[4, 1] = b;
            brightMat[4, 2] = b;

            result = Multiply5x5(result, brightMat);
        }

        float[] flat = new float[25];
        for (int r = 0; r < 5; r++)
        {
            for (int c = 0; c < 5; c++)
            {
                flat[r * 5 + c] = (float)result[r, c];
            }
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
        (double r65, double g65, double b65) = RawKelvinToRgb(ColorSettings.DefaultTemperature);

        double nr = r / r65;
        double ng = g / g65;
        double nb = b / b65;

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
        double clampedGamma = Math.Clamp(gamma, ColorSettings.MinGamma, ColorSettings.MaxGamma);
        double invGamma = 1.0 / clampedGamma;

        var ramp = new NativeMethods.GammaRamp
        {
            Red = new ushort[256],
            Green = new ushort[256],
            Blue = new ushort[256]
        };

        for (int i = 0; i < 256; i++)
        {
            if (baseline.HasValue && baseline.Value.Red is { Length: 256 })
            {
                ramp.Red[i] = ApplyGammaToValue(baseline.Value.Red[i], invGamma);
                ramp.Green[i] = ApplyGammaToValue(baseline.Value.Green[i], invGamma);
                ramp.Blue[i] = ApplyGammaToValue(baseline.Value.Blue[i], invGamma);
            }
            else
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

    private static double[,] Identity5x5()
    {
        double[,] m = new double[5, 5];
        for (int i = 0; i < 5; i++)
        {
            m[i, i] = 1.0;
        }
        return m;
    }

    private static double[,] Multiply5x5(double[,] a, double[,] b)
    {
        double[,] res = new double[5, 5];
        for (int r = 0; r < 5; r++)
        {
            for (int c = 0; c < 5; c++)
            {
                double sum = 0.0;
                for (int k = 0; k < 5; k++)
                {
                    sum += a[r, k] * b[k, c];
                }
                res[r, c] = sum;
            }
        }
        return res;
    }
}
