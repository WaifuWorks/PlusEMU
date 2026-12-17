using System.Globalization;
using System.Text.RegularExpressions;
using Plus.HabboHotel.Rooms.Chat.Filter;
using Xunit;

namespace Plus.Tests;

public sealed class WordFilterManagerParityTests
{
    private static readonly WordFilter[] Filters =
    [
        new("bad", "bobba", false, false),
        new("worse", "bobba", true, true),
        new("evil", "***", false, true),
        new("spam.com", "bobba", true, false),
        new("Caps", "bobba", false, false),
        new("x+y", "plus", true, false),
        new("two words", "bobba", false, false),
        new("ad", "bobba", false, false)
    ];

    private static readonly string[] Messages =
    [
        "",
        " ",
        "hello",
        "hello there",
        "bad",
        "BAD",
        "this is bad",
        "this is BAD and bad again",
        "badly done",
        "worse",
        "it got WORSE and worse",
        "pure evil here",
        "visit spam.com now",
        "visit SPAM.COM now",
        "Caps",
        "caps lock",
        "x+y",
        "a x+y b",
        "two words here",
        "two  spaces  bad",
        "trailing bad   ",
        "   leading bad",
        "bad ad bad ad",
        "w.o.r.s.e",
        "e_v_i_l",
        "\u00e9vil bad \u4e2d"
    ];

    public static TheoryData<string> AllMessages()
    {
        var data = new TheoryData<string>();

        foreach (var message in Messages) {
            data.Add(message);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(AllMessages))]
    public void FilteredMessagesMatchTheOldFilter(string message)
    {
        var manager = Manager(Filters);

        Assert.Equal(LegacyCheckMessage(Filters, message), manager.CheckMessage(message));
        Assert.Equal(LegacyCheckBannedWords(Filters, message), manager.CheckBannedWords(message));
        Assert.Equal(LegacyIsFiltered(Filters, message), manager.IsFiltered(message));
    }

    [Theory]
    [MemberData(nameof(AllMessages))]
    public void WithoutFiltersAMessageOnlyLosesItsTrailingSpaces(string message)
    {
        var manager = Manager([]);

        Assert.Equal(LegacyCheckMessage([], message), manager.CheckMessage(message));
        Assert.False(manager.CheckBannedWords(message));
        Assert.False(manager.IsFiltered(message));
    }

    [Fact]
    public void FiltersFollowTheCurrentCulture()
    {
        var previous = CultureInfo.CurrentCulture;

        try {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            WordFilter[] filters = [new("idiot", "bobba", false, true), new("\u0131diot", "bobba", true, false)];
            var manager = Manager(filters);

            foreach (var message in new[] { "IDIOT", "you idiot", "you IDIOT", "\u0130DIOT" }) {
                Assert.Equal(LegacyCheckMessage(filters, message), manager.CheckMessage(message));
                Assert.Equal(LegacyCheckBannedWords(filters, message), manager.CheckBannedWords(message));
            }
        }
        finally {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void AReloadReplacesTheWholeList()
    {
        var manager = Manager(Filters);
        manager.Apply([new WordFilter("hello", "bye", false, true)]);

        Assert.Equal("bye there", manager.CheckMessage("hello there"));
        Assert.Equal("this is bad", manager.CheckMessage("this is bad"));
        Assert.True(manager.CheckBannedWords("h.e.l.l.o"));
        Assert.False(manager.CheckBannedWords("worse"));
    }

    private static WordFilterManager Manager(IEnumerable<WordFilter> filters)
    {
        var manager = new WordFilterManager(null!);
        manager.Apply(filters);

        return manager;
    }

    // A reference that lowercases the message for every filter; CheckMessage must give the same result.
    private static string LegacyCheckMessage(IEnumerable<WordFilter> filters, string message)
    {
        foreach (var filter in filters.ToList()) {
            if (message.ToLower().Contains(filter.Word) && filter.IsStrict || message == filter.Word) {
                message = Regex.Replace(message, filter.Word, filter.Replacement, RegexOptions.IgnoreCase);
            }
            else if (message.ToLower().Contains(filter.Word) && !filter.IsStrict || message == filter.Word) {
                var words = message.Split(' ');
                message = "";

                foreach (var word in words.ToList()) {
                    if (word.ToLower() == filter.Word) {
                        message += $"{filter.Replacement} ";
                    }
                    else {
                        message += $"{word} ";
                    }
                }
            }
        }

        return message.TrimEnd(' ');
    }

    private static bool LegacyCheckBannedWords(IEnumerable<WordFilter> filters, string message)
    {
        message = message.Replace(" ", "").Replace(".", "").Replace("_", "").ToLower();

        foreach (var filter in filters.ToList()) {
            if (!filter.IsBannable) {
                continue;
            }

            if (message.Contains(filter.Word)) {
                return true;
            }
        }

        return false;
    }

    private static bool LegacyIsFiltered(IEnumerable<WordFilter> filters, string message)
    {
        foreach (var filter in filters.ToList()) {
            if (message.Contains(filter.Word)) {
                return true;
            }
        }

        return false;
    }
}
