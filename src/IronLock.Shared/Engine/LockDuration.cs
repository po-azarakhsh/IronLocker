using System.Globalization;

namespace IronLock.Shared;

public static class LockDuration
{
    public const int FrozenLimit = 24 * 60 * 60;
    public const string InputHint = "Enter minutes or h:mm:ss, for example 37, 1:15 or 0:00:30.";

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
    public static bool TryParse(string input, out int seconds)
    {
        seconds = 0;
        var text = NormalizeDigits(input.Trim());
        if (text.Length == 0 || text.Any(c => !char.IsAsciiDigit(c) && c is not ('.' or ':'))) return false;
        if (text.Contains(':'))
        {
            var parts = text.Split(':');
            if (parts.Length is not (2 or 3) || !int.TryParse(parts[0], out int h) ||
                !ClockPart(parts[1], out int m)) return false;
            int s = 0;
            if (parts.Length == 3 && !ClockPart(parts[2], out s)) return false;
            long total = 3600L * h + 60 * m + s;
            if (total is <= 0 or > int.MaxValue) return false;
            seconds = (int)total;
        }
        else
        {
            if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var minutes)
                || minutes > int.MaxValue / 60m) return false;
            var total = decimal.Round(minutes * 60, 0, MidpointRounding.AwayFromZero);
            if (total < 1) return false;
            seconds = (int)total;
        }
        return true;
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
