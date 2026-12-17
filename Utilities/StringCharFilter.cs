using System.Buffers;

namespace Plus.Utilities;

internal static class StringCharFilter
{
    private static readonly SearchValues<char> AllowedName = SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-.");
    private static readonly SearchValues<char> AllowedAlphaNum = SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789");
    private static readonly SearchValues<char> Stripped = SearchValues.Create(EscapedChars(withBreaks: false));
    private static readonly SearchValues<char> StrippedOrBreak = SearchValues.Create(EscapedChars(withBreaks: true));

    public static bool IsValid(string input)
    {
        ArgumentNullException.ThrowIfNull(input);

        return input.Length > 0 && input.AsSpan().IndexOfAnyExcept(AllowedName) < 0;
    }

    public static bool IsValidAlphaNumeric(char input) => AllowedAlphaNum.Contains(input);

    public static bool IsValidAlphaNumeric(string input)
    {
        ArgumentNullException.ThrowIfNull(input);

        return input.Length > 0 && input.AsSpan().IndexOfAnyExcept(AllowedAlphaNum) < 0;
    }


    /// <summary>
    /// Escapes the characters used for injecting special chars from a user input.
    /// </summary>
    /// <param name="str">The string/text to escape.</param>
    /// <param name="allowBreaks">Allow line breaks to be used (\r\n).</param>
    /// <returns></returns>
    public static string Escape(string str, bool allowBreaks = false)
    {
        if (string.IsNullOrWhiteSpace(str)) {
            return string.Empty;
        }

        var source = str.AsSpan();
        var first = source.IndexOfAny(allowBreaks ? Stripped : StrippedOrBreak);

        if (first < 0) {
            return str;
        }

        char[]? rented = null;
        Span<char> buffer = source.Length <= 256 ? stackalloc char[256] : rented = ArrayPool<char>.Shared.Rent(source.Length);
        source[..first].CopyTo(buffer);
        var written = first;

        foreach (var c in source[first..]) {
            if (!allowBreaks && c is '\r' or '\n') {
                buffer[written++] = ' ';
            }
            else if (!IsStripped(c)) {
                buffer[written++] = c;
            }
        }

        var result = new string(buffer[..written]);

        if (rented != null) {
            ArrayPool<char>.Shared.Return(rented);
        }

        return result;
    }

    // NUL, tab and line breaks are kept; other C0 and all C1 control characters are dropped.
    private static bool IsStripped(char c) => c is >= '\u0001' and <= '\u0008' or '\u000B' or '\u000C' or >= '\u000E' and <= '\u001F' or >= '\u007F' and <= '\u009F';

    private static string EscapedChars(bool withBreaks)
    {
        var chars = new List<char>();

        for (var c = '\u0001'; c <= '\u009F'; c++) {
            if (IsStripped(c) || withBreaks && c is '\r' or '\n') {
                chars.Add(c);
            }
        }

        return new string(chars.ToArray());
    }
}
