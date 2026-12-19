using System.Text.RegularExpressions;

namespace PeteKonnect.Core;

public sealed record KeyImportResult(int Added, int Duplicates, List<(int Line, string Text)> Rejected);

/// <summary>Reads Steam keys from a text file: one per line.</summary>
public static partial class KeyImport
{
    public static KeyImportResult Import(Database db, long gameId, string text, string batch, DateTime now)
    {
        int added = 0, duplicates = 0;
        var rejected = new List<(int, string)>();
        db.InTransaction(() =>
        {
            int number = 0;
            foreach (var raw in text.Split('\n'))
            {
                number++;
                var line = raw.Trim().Trim('\uFEFF', '\u200B').Trim();
                if (line.Length == 0) continue;
                if (Parse(line) is not string key) rejected.Add((number, line));
                else if (db.AddKey(gameId, key, batch, now)) added++;
                else duplicates++;
            }
        });
        return new(added, duplicates, rejected);
    }

    /// <summary>The key in its usual form (AAAAA-BBBBB-CCCCC, or five groups), or null when the text isn't one.</summary>
    public static string? Parse(string text)
    {
        var key = text.Trim().ToUpperInvariant();
        return Format().IsMatch(key) ? key : null;
    }

    /// <summary>Every key in a spreadsheet cell.</summary>
    public static List<string> FindAll(string text) =>
        text.Split([' ', ',', ';', '\n', '\r', '\t', '|'], StringSplitOptions.RemoveEmptyEntries).Select(Parse).OfType<string>().Distinct().ToList();

    [GeneratedRegex("^[A-Z0-9]{5}(-[A-Z0-9]{5}){2}((-[A-Z0-9]{5}){2})?$")]
    private static partial Regex Format();
}
