using System;

namespace LumaTray.Models;

public sealed class ColorSettings
{
    public const int MinBrightness = -50;
    public const int MaxBrightness = 50;
    public const int DefaultBrightness = 0;

    public const int MinContrast = 50;
    public const int MaxContrast = 150;
    public const int DefaultContrast = 100;

    public const int MinSaturation = 0;
    public const int MaxSaturation = 200;
    public const int DefaultSaturation = 100;

    public const int MinHue = -180;
    public const int MaxHue = 180;
    public const int DefaultHue = 0;

    public const double MinGamma = 0.50;
    public const double MaxGamma = 2.50;
    public const double DefaultGamma = 1.00;

    public const int MinTemperature = 2700;
    public const int MaxTemperature = 10000;
    public const int DefaultTemperature = 6500;

    public int Brightness { get; set; } = DefaultBrightness;
    public int Contrast { get; set; } = DefaultContrast;
    public int Saturation { get; set; } = DefaultSaturation;
    public int Hue { get; set; } = DefaultHue;
    public double Gamma { get; set; } = DefaultGamma;
    public int ColorTemperature { get; set; } = DefaultTemperature;

    public static ColorSettings Neutral() => new();

    public ColorSettings Clone() => new()
    {
        Brightness = Brightness,
        Contrast = Contrast,
        Saturation = Saturation,
        Hue = Hue,
        Gamma = Gamma,
        ColorTemperature = ColorTemperature
    };

    public ColorSettings Clamped() => new()
    {
        Brightness = Math.Clamp(Brightness, MinBrightness, MaxBrightness),
        Contrast = Math.Clamp(Contrast, MinContrast, MaxContrast),
        Saturation = Math.Clamp(Saturation, MinSaturation, MaxSaturation),
        Hue = Math.Clamp(Hue, MinHue, MaxHue),
        Gamma = double.IsFinite(Gamma)
            ? Math.Round(Math.Clamp(Gamma, MinGamma, MaxGamma), 2)
            : DefaultGamma,
        ColorTemperature = Math.Clamp(ColorTemperature, MinTemperature, MaxTemperature)
    };

    public bool IsMatrixNeutral() =>
        Brightness == DefaultBrightness &&
        Contrast == DefaultContrast &&
        Saturation == DefaultSaturation &&
        Hue == DefaultHue &&
        ColorTemperature == DefaultTemperature;

    public bool IsNeutral() =>
        IsMatrixNeutral() &&
        Math.Abs(Gamma - DefaultGamma) < 0.005;

    public bool MatrixEquals(ColorSettings? other)
    {
        if (other is null)
        {
            return false;
        }

        return Brightness == other.Brightness &&
               Contrast == other.Contrast &&
               Saturation == other.Saturation &&
               Hue == other.Hue &&
               ColorTemperature == other.ColorTemperature;
    }

    public bool GammaEquals(ColorSettings? other)
    {
        if (other is null)
        {
            return false;
        }

        return Math.Abs(Gamma - other.Gamma) < 0.005;
    }

    public bool ValueEquals(ColorSettings? other) =>
        MatrixEquals(other) && GammaEquals(other);
}
