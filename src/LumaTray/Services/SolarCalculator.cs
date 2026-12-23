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

        // Evaluate timezone offset and fractional year at local solar noon to avoid DST midnight errors
        DateTime localNoon = localDate.Date.AddHours(12);
        double tzOffsetHours = TimeZoneInfo.Local.GetUtcOffset(localNoon).TotalHours;

        double daysInYear = DateTime.IsLeapYear(localDate.Year) ? 366.0 : 365.0;
        double gamma = 2.0 * Math.PI / daysInYear * (localDate.DayOfYear - 1 + 0.5);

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
        double sunriseMinutes = WrapMinutes(720.0 - 4.0 * (lon + haDeg) - eqTime + (tzOffsetHours * 60.0));
        double sunsetMinutes = WrapMinutes(720.0 - 4.0 * (lon - haDeg) - eqTime + (tzOffsetHours * 60.0));

        return (
            TimeSpan.FromMinutes(Math.Round(sunriseMinutes) % 1440.0),
            TimeSpan.FromMinutes(Math.Round(sunsetMinutes) % 1440.0));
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
            dayStart = ScheduleConfig.TryParseTimeString(safe.DayStartTime, out TimeSpan d) ? d : TimeSpan.FromHours(7);
            nightStart = ScheduleConfig.TryParseTimeString(safe.NightStartTime, out TimeSpan n) ? n : TimeSpan.FromHours(20);
        }

        double nowMin = localNow.TimeOfDay.TotalMinutes;
        double dayMin = dayStart.TotalMinutes;
        double nightMin = nightStart.TotalMinutes;
        double fadeMin = safe.FadeDurationMinutes;

        double nightWeight;
        bool inTransition = false;

        if (Math.Abs(dayMin - nightMin) < 0.001)
        {
            // Identical start times: default to steady Day preset without abrupt snapping
            nightWeight = 0.0;
        }
        else
        {
            // Circular 24-hour distances handle both standard and inverted schedules plus cross-midnight fades seamlessly
            double sinceDay = WrapMinutes(nowMin - dayMin);
            double sinceNight = WrapMinutes(nowMin - nightMin);
            double dayDuration = WrapMinutes(nightMin - dayMin);
            double nightDuration = WrapMinutes(dayMin - nightMin);

            double effectiveDayFade = Math.Min(fadeMin, dayDuration);
            double effectiveNightFade = Math.Min(fadeMin, nightDuration);

            if (sinceDay < dayDuration)
            {
                // Currently in the Day segment (starting with Night -> Day fade)
                if (effectiveDayFade > 0.0 && sinceDay < effectiveDayFade)
                {
                    nightWeight = 1.0 - SmoothStep(sinceDay / effectiveDayFade);
                    inTransition = true;
                }
                else
                {
                    nightWeight = 0.0;
                }
            }
            else
            {
                // Currently in the Night segment (starting with Day -> Night fade)
                if (effectiveNightFade > 0.0 && sinceNight < effectiveNightFade)
                {
                    nightWeight = SmoothStep(sinceNight / effectiveNightFade);
                    inTransition = true;
                }
                else
                {
                    nightWeight = 1.0;
                }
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

    private static double WrapMinutes(double minutes)
    {
        double m = minutes % 1440.0;
        return m < 0.0 ? m + 1440.0 : m;
    }

    private static double SmoothStep(double t)
    {
        double c = Math.Clamp(t, 0.0, 1.0);
        return c * c * (3.0 - 2.0 * c);
    }
}
