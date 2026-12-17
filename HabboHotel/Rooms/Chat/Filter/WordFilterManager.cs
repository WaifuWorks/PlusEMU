using Dapper;
using Plus.Core;
using System.Text.RegularExpressions;
using Plus.Database;
using Plus.Utilities;

namespace Plus.HabboHotel.Rooms.Chat.Filter;

public sealed class WordFilterManager : IWordFilterManager, IStartable
{
    private readonly IDatabase _database;

    // A reload swaps in new arrays, so a check reads one whole list without a lock.
    private volatile WordFilter[] _filteredWords = [];
    private volatile WordFilter[] _bannableWords = [];

    public WordFilterManager(IDatabase database)
    {
        _database = database;
    }

    public int StartOrder => 20;
    public Task Start() => Load();
    public void Init() => Load().GetAwaiter().GetResult();

    private async Task Load()
    {
        using var connection = _database.Connection();
        Apply(await connection.QueryAsync<WordFilter>("SELECT word, replacement, strict, bannable FROM wordfilter"));
    }

    internal void Apply(IEnumerable<WordFilter> filters)
    {
        var all = filters.ToArray();
        _bannableWords = Array.FindAll(all, filter => filter.IsBannable);
        _filteredWords = all;
    }

    public string CheckMessage(string message)
    {
        var filters = _filteredWords;

        if (filters.Length == 0) {
            return message.TrimEnd(' ');
        }

        var lower = message.ToLower();

        foreach (var filter in filters) {
            var contains = lower.Contains(filter.Word);
            string filtered;

            if (contains && filter.IsStrict || message == filter.Word) {
                filtered = Regex.Replace(message, filter.Word, filter.Replacement, RegexOptions.IgnoreCase);
            }
            else if (contains) {
                filtered = ReplaceWholeWords(message, filter);
            }
            else {
                continue;
            }

            if (!ReferenceEquals(filtered, message)) {
                message = filtered;
                lower = message.ToLower();
            }
        }

        return message.TrimEnd(' ');
    }

    // Every word is followed by a space, the last one too; CheckMessage trims the end once all filters ran.
    private static string ReplaceWholeWords(string message, WordFilter filter)
    {
        var words = message.Split(' ');

        for (var i = 0; i < words.Length; i++) {
            // ToLower keeps the length, so a word of another length never matches.
            if (words[i].Length == filter.Word.Length && words[i].ToLower() == filter.Word) {
                words[i] = filter.Replacement;
            }
        }

        return string.Join(' ', words) + " ";
    }

    public bool CheckBannedWords(string message)
    {
        var bannable = _bannableWords;

        if (bannable.Length == 0) {
            return false;
        }

        message = message.Replace(" ", "").Replace(".", "").Replace("_", "").ToLower();

        foreach (var filter in bannable) {
            if (message.Contains(filter.Word)) {
                return true;
            }
        }

        return false;
    }

    public bool IsFiltered(string message)
    {
        foreach (var filter in _filteredWords) {
            if (message.Contains(filter.Word)) {
                return true;
            }
        }

        return false;
    }
}
