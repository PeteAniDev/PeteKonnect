using System.Globalization;

namespace PeteKonnect.Core.Find;

/// <summary>A country with the main language of its game coverage.</summary>
public sealed record Country(string Name, string Code, string Language, string LanguageCode)
{
    public static readonly Country[] All =
    [
        new("Argentina", "AR", "Spanish", "es"), new("Australia", "AU", "English", "en"), new("Austria", "AT", "German", "de"),
        new("Belgium", "BE", "Dutch", "nl"), new("Brazil", "BR", "Portuguese", "pt"), new("Canada", "CA", "English", "en"),
        new("Chile", "CL", "Spanish", "es"), new("China", "CN", "Chinese", "zh"), new("Colombia", "CO", "Spanish", "es"),
        new("Czechia", "CZ", "Czech", "cs"), new("Denmark", "DK", "Danish", "da"), new("Finland", "FI", "Finnish", "fi"),
        new("France", "FR", "French", "fr"), new("Germany", "DE", "German", "de"), new("Greece", "GR", "Greek", "el"),
        new("Hong Kong", "HK", "Chinese", "zh"), new("Hungary", "HU", "Hungarian", "hu"), new("India", "IN", "English", "en"),
        new("Indonesia", "ID", "Indonesian", "id"), new("Ireland", "IE", "English", "en"), new("Italy", "IT", "Italian", "it"),
        new("Japan", "JP", "Japanese", "ja"), new("Malaysia", "MY", "Malay", "ms"), new("Mexico", "MX", "Spanish", "es"),
        new("Netherlands", "NL", "Dutch", "nl"), new("New Zealand", "NZ", "English", "en"), new("Norway", "NO", "Norwegian", "no"),
        new("Philippines", "PH", "English", "en"), new("Poland", "PL", "Polish", "pl"), new("Portugal", "PT", "Portuguese", "pt"),
        new("Romania", "RO", "Romanian", "ro"), new("Russia", "RU", "Russian", "ru"), new("Singapore", "SG", "English", "en"),
        new("South Africa", "ZA", "English", "en"), new("South Korea", "KR", "Korean", "ko"), new("Spain", "ES", "Spanish", "es"),
        new("Sweden", "SE", "Swedish", "sv"), new("Switzerland", "CH", "German", "de"), new("Taiwan", "TW", "Chinese", "zh"),
        new("Thailand", "TH", "Thai", "th"), new("Türkiye", "TR", "Turkish", "tr"), new("Ukraine", "UA", "Ukrainian", "uk"),
        new("United Kingdom", "GB", "English", "en"), new("United States", "US", "English", "en"), new("Vietnam", "VN", "Vietnamese", "vi"),
    ];

    static readonly (string Steam, string Language, string Code)[] LatinAmerica = [("Spanish - Latin America", "Spanish", "es")];

    /// <summary>Steam's names for languages, where they differ from the country's, and the other languages of a country.</summary>
    static readonly Dictionary<string, (string Steam, string Language, string Code)[]> SteamNames = new()
    {
        ["CN"] = [("Simplified Chinese", "Chinese", "zh")], ["TW"] = [("Traditional Chinese", "Chinese", "zh")], ["HK"] = [("Traditional Chinese", "Chinese", "zh")],
        ["ES"] = [("Spanish - Spain", "Spanish", "es")], ["PT"] = [("Portuguese - Portugal", "Portuguese", "pt"), ("Portuguese", "Portuguese", "pt")], ["BR"] = [("Portuguese - Brazil", "Portuguese", "pt")],
        ["AR"] = LatinAmerica, ["CL"] = LatinAmerica, ["CO"] = LatinAmerica, ["MX"] = LatinAmerica,
        ["BE"] = [("Dutch", "Dutch", "nl"), ("French", "French", "fr")], ["CA"] = [("English", "English", "en"), ("French", "French", "fr")],
        ["CH"] = [("German", "German", "de"), ("French", "French", "fr"), ("Italian", "Italian", "it")], ["SG"] = [("English", "English", "en"), ("Simplified Chinese", "Chinese", "zh")],
    };

    /// <summary>The countries whose language is listed on a game's Steam page, each with the first such language.</summary>
    public static List<Country> ForLanguages(string steamLanguages)
    {
        var listed = steamLanguages.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return All.SelectMany(c => (SteamNames.GetValueOrDefault(c.Code) ?? [(c.Language, c.Language, c.LanguageCode)])
            .Where(l => listed.Contains(l.Steam)).Take(1).Select(l => c with { Language = l.Language, LanguageCode = l.Code })).ToList();
    }

    /// <summary>The country's name for a two-letter code; the code itself when it isn't known.</summary>
    public static string NameOf(string code)
    {
        if (code.Length == 0) return "";
        if (All.FirstOrDefault(c => c.Code.Equals(code, StringComparison.OrdinalIgnoreCase)) is Country c) return c.Name;
        try { return new RegionInfo(code).EnglishName; }
        catch (ArgumentException) { return code; }
    }

    /// <summary>"Vietnam (Vietnamese edition)" or "vietnam" as "Vietnam", so filters find it. Other text stays as it is.</summary>
    public static string Tidy(string name)
    {
        name = name.Split('(')[0].Trim();
        return All.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || c.Code.Equals(name, StringComparison.OrdinalIgnoreCase))?.Name ?? name;
    }

    /// <summary>"ja" or "en-US" as "Japanese" or "English".</summary>
    public static string LanguageOf(string code)
    {
        code = code.Split('-')[0].ToLowerInvariant();
        if (code.Length is < 2 or > 3 || code is "zxx" or "und") return "";
        if (All.FirstOrDefault(c => c.LanguageCode == code) is Country c) return c.Language;
        try { var name = CultureInfo.GetCultureInfo(code).EnglishName; return name.StartsWith("Unknown", StringComparison.Ordinal) ? "" : name; }
        catch (CultureNotFoundException) { return ""; }
    }
}

/// <summary>Turns real numbers into High, Medium or Low. The cutoffs are in Settings.</summary>
public sealed class AudienceRules
{
    public long HighViews { get; set; } = 50_000;
    public long MediumViews { get; set; } = 5_000;
    public long HighFollowers { get; set; } = 250_000;
    public long MediumFollowers { get; set; } = 25_000;

    /// <summary>YouTube goes by average views when they are known. Twitch goes by followers: views of its recordings say little.</summary>
    public Rating? Rate(ContactType type, long? followers, long? averageViews)
    {
        if (type != ContactType.Twitch && averageViews is long v) return v >= HighViews ? Rating.High : v >= MediumViews ? Rating.Medium : Rating.Low;
        if (followers is long f) return f >= HighFollowers ? Rating.High : f >= MediumFollowers ? Rating.Medium : Rating.Low;
        return null;
    }
}
