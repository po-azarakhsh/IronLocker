using System.Text;

namespace IronLock.Shared;

public static class HostsFileRewriter
{
    public const string Start = "# === IRONLOCK_START ===";
    public const string End = "# === IRONLOCK_END ===";

    // Use Latin1 as a 1:1 byte mapping, preserving BOM, user encoding and newlines.
    // The leading CRLF is part of our section even if the original file ended in CRLF.
    public static byte[] Rewrite(byte[] original, IEnumerable<string> domains)
    {
        string src = Encoding.Latin1.GetString(original);
        if (src.Contains('\0')) throw new InvalidDataException("Unsupported hosts file encoding.");
        int start = src.IndexOf(Start, StringComparison.Ordinal);
        int end = src.IndexOf(End, StringComparison.Ordinal);
        if (start >= 0 || end >= 0)
        {
            if (start < 2 || end < start || src.LastIndexOf(Start, StringComparison.Ordinal) != start ||
                src.LastIndexOf(End, StringComparison.Ordinal) != end ||
                src.Substring(start-2, 2) != "\r\n" || src[end..].StartsWith(End + "\r\n", StringComparison.Ordinal) == false)
                throw new InvalidDataException("IronLock hosts markers are damaged. Check hosts manually.");
            src = src.Remove(start - 2, end + End.Length + 4 - start);
        }
        var entries = domains.Where(d => !d.Contains('/')).Select(DomainNormalizer.Normalize).Distinct().ToArray();
        if (entries.Length > 0)
            src += "\r\n" + Start + "\r\n" + string.Concat(entries.Select(d => $"0.0.0.0 {d}\r\n:: {d}\r\n")) + End + "\r\n";
        return Encoding.Latin1.GetBytes(src);
    }
}
