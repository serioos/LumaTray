using System;
using LumaTray.Models;

namespace LumaTray.Services;

/// <summary>
/// Pure offline NOAA solar position calculator and smooth Day/Night schedule evaluator.
/// Zero network access required.
/// </summary>
public static class SolarCalculator
{
    public sealed class ScheduleEvaluation
    {
        public double NightWeight { get; init; } // 0.0 = full Day, 1.0 = full Night
        public bool IsInTransition { get; init; }
        public TimeSpan DayStart { get; init; }
        public TimeSpan NightStart { get; init; }
        public string Summary { get; init; } = string.Empty;
    }

    public static (TimeSpan Sunrise, TimeSpan Sunset) CalculateSunriseSunset(DateTime localDate, double latitude, double longitude)
    {
        double lat = Math.Clamp(latitude, -89.0, 89.0);
        double lon = Math.Clamp(longitude, -180.0, 180.0);
        double tzOffsetHours = TimeZoneInfo.Local.GetUtcOffset(localDate).TotalHours;

        int dayOfYear = localDate.DayOfYear;
        double gamma = 2.0 * Math.PI / 365.0 * (dayOfYear - 1);

        double eqTime = 229.18 * (
            0.000075
            + 0.001868 * Math.Cos(gamma)
            - 0.032077 * Math.Sin(gamma)
            - 0.014615 * Math.Cos(2.0 * gamma)
            - 0.040849 * Math.Sin(2.0 * gamma));

        double decl =
            0.006918
            - 0.399912 * Math.Cos(gamma)
            + 0.070257 * Math.Sin(gamma)
            - 0.006758 * Math.Cos(2.0 * gamma)
            + 0.000907 * Math.Sin(2.0 * gamma)
            - 0.002697 * Math.Cos(3.0 * gamma)
            + 0.001480 * Math.Sin(3.0 * gamma);

        double latRad = lat * Math.PI / 180.0;
        double zenithRad = 90.833 * Math.PI / 180.0;

        double cosHa = (Math.Cos(zenithRad) / (Math.Cos(latRad) * Math.Cos(decl))) - Math.Tan(latRad) * Math.Tan(decl);
        if (cosHa >= 1.0)
        {
            // Polar night fallback
            return (TimeSpan.FromHours(9), TimeSpan.FromHours(15));
        }
        if (cosHa <= -1.0)
        {
            // Midnight sun fallback
            return (TimeSpan.FromHours(4), TimeSpan.FromHours(22));
        }

        double haDeg = Math.Acos(cosHa) * 180.0 / Math.PI;
        double sunriseMinutes = 720.0 - 4.0 * (lon + haDeg) - eqTime + (tzOffsetHours * 60.0);
        double sunsetMinutes = 720.0 - 4.0 * (lon - haDeg) - eqTime + (tzOffsetHours * 60.0);

        sunriseMinutes = Math.Clamp(sunriseMinutes, 0.0, 1439.0);
        sunsetMinutes = Math.Clamp(sunsetMinutes, 0.0, 1439.0);

        return (TimeSpan.FromMinutes(Math.Round(sunriseMinutes)), TimeSpan.FromMinutes(Math.Round(sunsetMinutes)));
    }

    public static ScheduleEvaluation Evaluate(ScheduleConfig config, DateTime localNow)
    {
        ScheduleConfig safe = config.Clamped();
        TimeSpan dayStart;
        TimeSpan nightStart;

        if (safe.UseSunriseSunset)
        {
            (dayStart, nightStart) = CalculateSunriseSunset(localNow.Date, safe.Latitude, safe.Longitude);
        }
        else
        {
            dayStart = TimeSpan.TryParse(safe.DayStartTime, out TimeSpan d) ? d : TimeSpan.FromHours(7);
            nightStart = TimeSpan.TryParse(safe.NightStartTime, out TimeSpan n) ? n : TimeSpan.FromHours(20);
        }

        double nowMin = localNow.TimeOfDay.TotalMinutes;
        double dayMin = dayStart.TotalMinutes;
        double nightMin = nightStart.TotalMinutes;
        double fadeMin = safe.FadeDurationMinutes;

        // Normalize so dayMin < nightMin if standard schedule; handle inverted schedules gracefully
        double nightWeight;
        bool inTransition = false;

        if (dayMin < nightMin)
        {
            if (nowMin >= dayMin && nowMin < dayMin + fadeMin)
            {
                // Fading from Night (1.0) -> Day (0.0)
                double p = (nowMin - dayMin) / fadeMin;
                nightWeight = 1.0 - SmoothStep(p);
                inTransition = true;
            }
            else if (nowMin >= dayMin + fadeMin && nowMin < nightMin)
            {
                nightWeight = 0.0;
            }
            else if (nowMin >= nightMin && nowMin < nightMin + fadeMin)
            {
                // Fading from Day (0.0) -> Night (1.0)
                double p = (nowMin - nightMin) / fadeMin;
                nightWeight = SmoothStep(p);
                inTransition = true;
            }
            else
            {
                nightWeight = 1.0;
            }
        }
        else
        {
            // Inverted schedule (e.g., Night starts at 02:00, Day starts at 10:00)
            if (nowMin >= nightMin && nowMin < nightMin + fadeMin)
            {
                double p = (nowMin - nightMin) / fadeMin;
                nightWeight = SmoothStep(p);
                inTransition = true;
            }
            else if (nowMin >= nightMin + fadeMin && nowMin < dayMin)
            {
                nightWeight = 1.0;
            }
            else if (nowMin >= dayMin && nowMin < dayMin + fadeMin)
            {
                double p = (nowMin - dayMin) / fadeMin;
                nightWeight = 1.0 - SmoothStep(p);
                inTransition = true;
            }
            else
            {
                nightWeight = 0.0;
            }
        }

        string modeLabel = safe.UseSunriseSunset ? "Solar" : "Fixed";
        string phase = inTransition
            ? $"Transitioning ({(int)Math.Round(nightWeight * 100)}% night)"
            : (nightWeight >= 0.5 ? $"Night ({safe.NightPresetName})" : $"Day ({safe.DayPresetName})");

        return new ScheduleEvaluation
        {
            NightWeight = nightWeight,
            IsInTransition = inTransition,
            DayStart = dayStart,
            NightStart = nightStart,
            Summary = $"{modeLabel}: Day {dayStart:hh\\:mm}, Night {nightStart:hh\\:mm} • {phase}"
        };
    }

    private static double SmoothStep(double t)
    {
        double c = Math.Clamp(t, 0.0, 1.0);
        return c * c * (3.0 - 2.0 * c);
    }
}
