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

    public const int MinTint = -50;
    public const int MaxTint = 50;
    public const int DefaultTint = 0;

    public const int MinRgbGain = 50;
    public const int MaxRgbGain = 150;
    public const int DefaultRgbGain = 100;

    public const int MinBlackLevel = -25;
    public const int MaxBlackLevel = 25;
    public const int DefaultBlackLevel = 0;

    public const int MinVibrance = -50;
    public const int MaxVibrance = 100;
    public const int DefaultVibrance = 0;

    public const int MinGrayscale = 0;
    public const int MaxGrayscale = 100;
    public const int DefaultGrayscale = 0;

    public int Brightness { get; set; } = DefaultBrightness;
    public int Contrast { get; set; } = DefaultContrast;
    public int Saturation { get; set; } = DefaultSaturation;
    public int Hue { get; set; } = DefaultHue;
    public double Gamma { get; set; } = DefaultGamma;
    public int ColorTemperature { get; set; } = DefaultTemperature;

    public int Tint { get; set; } = DefaultTint;
    public int RedGain { get; set; } = DefaultRgbGain;
    public int GreenGain { get; set; } = DefaultRgbGain;
    public int BlueGain { get; set; } = DefaultRgbGain;
    public int BlackLevel { get; set; } = DefaultBlackLevel;
    public int Vibrance { get; set; } = DefaultVibrance;
    public int Grayscale { get; set; } = DefaultGrayscale;
    public ColorVisionMode ColorVisionMode { get; set; } = ColorVisionMode.None;

    public static ColorSettings Neutral() => new();

    public ColorSettings Clone() => new()
    {
        Brightness = Brightness,
        Contrast = Contrast,
        Saturation = Saturation,
        Hue = Hue,
        Gamma = Gamma,
        ColorTemperature = ColorTemperature,
        Tint = Tint,
        RedGain = RedGain,
        GreenGain = GreenGain,
        BlueGain = BlueGain,
        BlackLevel = BlackLevel,
        Vibrance = Vibrance,
        Grayscale = Grayscale,
        ColorVisionMode = ColorVisionMode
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
        ColorTemperature = Math.Clamp(ColorTemperature, MinTemperature, MaxTemperature),
        Tint = Math.Clamp(Tint, MinTint, MaxTint),
        RedGain = Math.Clamp(RedGain, MinRgbGain, MaxRgbGain),
        GreenGain = Math.Clamp(GreenGain, MinRgbGain, MaxRgbGain),
        BlueGain = Math.Clamp(BlueGain, MinRgbGain, MaxRgbGain),
        BlackLevel = Math.Clamp(BlackLevel, MinBlackLevel, MaxBlackLevel),
        Vibrance = Math.Clamp(Vibrance, MinVibrance, MaxVibrance),
        Grayscale = Math.Clamp(Grayscale, MinGrayscale, MaxGrayscale),
        ColorVisionMode = Enum.IsDefined(typeof(ColorVisionMode), ColorVisionMode)
            ? ColorVisionMode
            : ColorVisionMode.None
    };

    public static ColorSettings Lerp(ColorSettings from, ColorSettings to, double t)
    {
        double clampedT = Math.Clamp(t, 0.0, 1.0);
        ColorSettings a = from.Clamped();
        ColorSettings b = to.Clamped();

        return new ColorSettings
        {
            Brightness = (int)Math.Round(a.Brightness + (b.Brightness - a.Brightness) * clampedT),
            Contrast = (int)Math.Round(a.Contrast + (b.Contrast - a.Contrast) * clampedT),
            Saturation = (int)Math.Round(a.Saturation + (b.Saturation - a.Saturation) * clampedT),
            Hue = (int)Math.Round(a.Hue + (b.Hue - a.Hue) * clampedT),
            Gamma = Math.Round(a.Gamma + (b.Gamma - a.Gamma) * clampedT, 2),
            ColorTemperature = (int)Math.Round(a.ColorTemperature + (b.ColorTemperature - a.ColorTemperature) * clampedT),
            Tint = (int)Math.Round(a.Tint + (b.Tint - a.Tint) * clampedT),
            RedGain = (int)Math.Round(a.RedGain + (b.RedGain - a.RedGain) * clampedT),
            GreenGain = (int)Math.Round(a.GreenGain + (b.GreenGain - a.GreenGain) * clampedT),
            BlueGain = (int)Math.Round(a.BlueGain + (b.BlueGain - a.BlueGain) * clampedT),
            BlackLevel = (int)Math.Round(a.BlackLevel + (b.BlackLevel - a.BlackLevel) * clampedT),
            Vibrance = (int)Math.Round(a.Vibrance + (b.Vibrance - a.Vibrance) * clampedT),
            Grayscale = (int)Math.Round(a.Grayscale + (b.Grayscale - a.Grayscale) * clampedT),
            ColorVisionMode = clampedT < 0.5 ? a.ColorVisionMode : b.ColorVisionMode
        }.Clamped();
    }

    public bool IsMatrixNeutral() =>
        Brightness == DefaultBrightness &&
        Contrast == DefaultContrast &&
        Saturation == DefaultSaturation &&
        Hue == DefaultHue &&
        ColorTemperature == DefaultTemperature &&
        Tint == DefaultTint &&
        RedGain == DefaultRgbGain &&
        GreenGain == DefaultRgbGain &&
        BlueGain == DefaultRgbGain &&
        BlackLevel == DefaultBlackLevel &&
        Vibrance == DefaultVibrance &&
        Grayscale == DefaultGrayscale &&
        ColorVisionMode == ColorVisionMode.None;

    public bool IsLutNeutral() =>
        Math.Abs(Gamma - DefaultGamma) < 0.005 &&
        Brightness == DefaultBrightness &&
        Contrast == DefaultContrast &&
        ColorTemperature == DefaultTemperature &&
        Tint == DefaultTint &&
        RedGain == DefaultRgbGain &&
        GreenGain == DefaultRgbGain &&
        BlueGain == DefaultRgbGain &&
        BlackLevel == DefaultBlackLevel;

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
               ColorTemperature == other.ColorTemperature &&
               Tint == other.Tint &&
               RedGain == other.RedGain &&
               GreenGain == other.GreenGain &&
               BlueGain == other.BlueGain &&
               BlackLevel == other.BlackLevel &&
               Vibrance == other.Vibrance &&
               Grayscale == other.Grayscale &&
               ColorVisionMode == other.ColorVisionMode;
    }

    public bool LutEquals(ColorSettings? other)
    {
        if (other is null)
        {
            return false;
        }

        return GammaEquals(other) &&
               Brightness == other.Brightness &&
               Contrast == other.Contrast &&
               ColorTemperature == other.ColorTemperature &&
               Tint == other.Tint &&
               RedGain == other.RedGain &&
               GreenGain == other.GreenGain &&
               BlueGain == other.BlueGain &&
               BlackLevel == other.BlackLevel;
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
