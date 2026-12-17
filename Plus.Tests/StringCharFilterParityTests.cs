using System.Text.RegularExpressions;
using Plus.Utilities;
using Xunit;

namespace Plus.Tests;

public class StringCharFilterParityTests
{
    public static TheoryData<string?, bool> Inputs()
    {
        var inputs = new[]
        {
            null, "", " ", "   ", "\t", "\r\n", " \r\n\t ",
            "hello", "héllo ✓ \U0001F600", "مرحبا",
            "a\rb", "a\nb", "a\r\nb", "\r\nab\r\n", "a\tb", "a\0b", "\0",
            "a\u0001b", "\u0001\u0002\u0003", "x\u0007\u0008\u000B\u000C\u000E\u001Fy",
            "a\u007Fb", "a\u0085b", "a\u009Fb", "a b", "\u007F\u0080\u009F",
            "mix\u0001\r\n\t\0\u0085end",
            new string('a', 300) + "\u0001" + new string('b', 300) + "\r\n",
            new string('\u0007', 1000)
        };
        var data = new TheoryData<string?, bool>();

        foreach (var input in inputs) {
            data.Add(input, false);
            data.Add(input, true);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Inputs))]
    public void EscapeMatchesTheRegexFilter(string? input, bool allowBreaks) =>
        Assert.Equal(Legacy(input!, allowBreaks), StringCharFilter.Escape(input!, allowBreaks));

    [Fact]
    public void EveryCharMatchesTheRegexFilter()
    {
        for (var c = 0; c <= char.MaxValue; c++) {
            var input = "a" + (char)c + "b";

            Assert.Equal(Legacy(input, false), StringCharFilter.Escape(input));
            Assert.Equal(Legacy(input, true), StringCharFilter.Escape(input, allowBreaks: true));
        }
    }

    [Fact]
    public void CleanTextIsReturnedAsIs()
    {
        var input = "hello ✓\tthere";

        Assert.Same(input, StringCharFilter.Escape(input));
        Assert.Same(input, StringCharFilter.Escape(input, allowBreaks: true));
    }

    [Fact]
    public void LineBreaksBecomeOneSpaceEach()
    {
        Assert.Equal("a  b", StringCharFilter.Escape("a\r\nb"));
        Assert.Equal("a\r\nb", StringCharFilter.Escape("a\r\nb", allowBreaks: true));
    }

    private static readonly Regex Escapes = new(@"[\u0001-\u0008\u000B-\u000C\u000E-\u001F\u007F-\u009F]");
    private static readonly Regex BreakLines = new(@"[\r\n]");

    // The filter as it was before it stopped using regular expressions.
    private static string Legacy(string str, bool allowBreaks)
    {
        if (string.IsNullOrWhiteSpace(str)) {
            return string.Empty;
        }

        if (!allowBreaks) {
            str = BreakLines.Replace(str, " ");
        }

        return Escapes.Replace(str, string.Empty);
    }
}
