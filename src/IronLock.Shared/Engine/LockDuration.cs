using System.Globalization;

namespace IronLock.Shared;

public static class LockDuration
{
    public const string InputHint = "Enter minutes, h:mm:ss, or units like 10h, 24h, 7d, 30d.";

    public static string NormalizeDigits(string input) => string.Create(input.Length, input, (buffer, value) =>
    {
        for (int i = 0; i < buffer.Length; i++)
            buffer[i] = value[i] switch
            {
                >= '\u06F0' and <= '\u06F9' => (char)('0' + value[i] - '\u06F0'),
                >= '\u0660' and <= '\u0669' => (char)('0' + value[i] - '\u0660'),
                '\u066B' => '.',
                _ => value[i]
            };
    });

    // A plain number is in minutes. Clock notation always begins with hours.
    // Unit notation accepts d/h/m/s (e.g. 10h, 24 h, 7d, 30d, 2d 12h).
    public static bool TryParse(string input, out int seconds)
    {
        seconds = 0;
        var text = NormalizeDigits(input.Trim());
        if (text.Length == 0) return false;
        if (text.Contains(':'))
        {
            if (text.Any(c => !char.IsAsciiDigit(c) && c != ':')) return false;
            var parts = text.Split(':');
            if (parts.Length is not (2 or 3) || !int.TryParse(parts[0], out int h) ||
                !ClockPart(parts[1], out int m)) return false;
            int s = 0;
            if (parts.Length == 3 && !ClockPart(parts[2], out s)) return false;
            long total = 3600L * h + 60 * m + s;
            if (total is <= 0 or > int.MaxValue) return false;
            seconds = (int)total;
            return true;
        }
        if (text.Any(char.IsAsciiLetter)) return TryParseUnits(text, out seconds);
        if (text.Any(c => !char.IsAsciiDigit(c) && c != '.')) return false;
        if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var minutes)
            || minutes > int.MaxValue / 60m) return false;
        var rounded = decimal.Round(minutes * 60, 0, MidpointRounding.AwayFromZero);
        if (rounded < 1) return false;
        seconds = (int)rounded;
        return true;
    }

    private static bool TryParseUnits(string text, out int seconds)
    {
        seconds = 0;
        int i = 0, used = 0;
        decimal total = 0;
        while (i < text.Length)
        {
            while (i < text.Length && text[i] == ' ') i++;
            if (i >= text.Length) break;
            int numStart = i;
            bool hasDigit = false, hasDot = false;
            while (i < text.Length && (char.IsAsciiDigit(text[i]) || (text[i] == '.' && !hasDot)))
            {
                if (text[i] == '.') hasDot = true; else hasDigit = true;
                i++;
            }
            if (!hasDigit) return false;
            string numPart = text[numStart..i];
            while (i < text.Length && text[i] == ' ') i++;
            int unitStart = i;
            while (i < text.Length && char.IsAsciiLetter(text[i])) i++;
            if (i == unitStart) return false;
            (int bit, decimal scale) = text[unitStart..i].ToLowerInvariant() switch
            {
                "d" or "day" or "days" => (1, 86400m),
                "h" or "hr" or "hrs" or "hour" or "hours" => (2, 3600m),
                "m" or "min" or "mins" or "minute" or "minutes" => (4, 60m),
                "s" or "sec" or "secs" or "second" or "seconds" => (8, 1m),
                _ => (0, 0m)
            };
            if (bit == 0 || (used & bit) != 0) return false;
            used |= bit;
            if (!decimal.TryParse(numPart, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
                || value > (int.MaxValue - total) / scale) return false;
            total += value * scale;
        }
        if (used == 0) return false;
        decimal rounded = decimal.Round(total, 0, MidpointRounding.AwayFromZero);
        if (rounded is < 1 or > int.MaxValue) return false;
        seconds = (int)rounded;
        return true;
    }

    public static string Format(int seconds)
    {
        if (seconds <= 0) return "0s";
        if (seconds > 86400)
        {
            int days = seconds / 86400;
            int hours = seconds % 86400 / 3600;
            int mins = seconds % 3600 / 60;
            if (hours == 0 && mins == 0 && seconds % 60 == 0) return $"{days}d";
            if (mins == 0 && seconds % 60 == 0) return $"{days}d {hours}h";
            return $"{days}d {hours}h {mins}m";
        }
        int h = seconds / 3600, m = seconds % 3600 / 60, s = seconds % 60;
        if (h > 0) return s > 0 ? $"{h}h {m}m {s}s" : m > 0 ? $"{h}h {m}m" : $"{h}h";
        if (m > 0) return s > 0 ? $"{m}m {s}s" : $"{m}m";
        return $"{s}s";
    }

    private static bool ClockPart(string text, out int value) =>
        int.TryParse(text, out value) && text.Length == 2 && value < 60;

    // IPC retains the existing minute field. Older saved schedules have a zero remainder.
    public static int ToSeconds(int minutes, int seconds)
    {
        long total = minutes * 60L + seconds;
        if (minutes < 0 || seconds is < 0 or >= 60 || total is < 1 or > int.MaxValue)
            throw new InvalidOperationException("Enter a positive duration that fits the timer.");
        return (int)total;
    }
}
