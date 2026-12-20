namespace PeteKonnect.Core;

/// <summary>High, Medium or Low: used for Audience, Coverability and Priority. Null means not rated yet.</summary>
public enum Rating { Low, Medium, High }

/// <summary>In the order a contact moves through them.</summary>
public enum ContactStatus { HaventContacted, ReadyToContact, Contacted, Reminder, ExtraReminder, Replied, Covered }

public enum ContactType { Other, YouTube, Twitch, Press, Bilibili }

public enum TemplateKind { FirstContact, Reminder, ExtraReminder }

public static class Labels
{
    static readonly Dictionary<ContactStatus, string> Statuses = new()
    {
        [ContactStatus.HaventContacted] = "Haven't Contacted",
        [ContactStatus.ReadyToContact] = "Ready To Contact",
        [ContactStatus.Contacted] = "Contacted",
        [ContactStatus.Reminder] = "Reminder",
        [ContactStatus.ExtraReminder] = "Extra Reminder",
        [ContactStatus.Replied] = "Replied",
        [ContactStatus.Covered] = "Covered",
    };

    public static string Of(ContactStatus s) => Statuses[s];
    public static string Of(Rating? r) => r?.ToString() ?? "";
    public static string Of(TemplateKind k) => k switch
    {
        TemplateKind.FirstContact => "First contact",
        TemplateKind.Reminder => "Reminder",
        _ => "Extra reminder",
    };

    /// <summary>Reads a status written by hand or exported by a sheet: case, spaces and apostrophe style don't matter.</summary>
    public static ContactStatus? ParseStatus(string? text)
    {
        var key = Squash(text);
        foreach (var (status, label) in Statuses)
            if (Squash(label) == key) return status;
        return null;
    }

    public static Rating? ParseRating(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        "high" => Rating.High,
        "medium" => Rating.Medium,
        "low" => Rating.Low,
        _ => null,
    };

    static string Squash(string? s) => new((s ?? "").Where(char.IsLetter).Select(char.ToLowerInvariant).ToArray());
}

/// <summary>A game the user is promoting.</summary>
public sealed class Game
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public long? SteamAppId { get; set; }
    public string StoreUrl { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>Comma separated.</summary>
    public string Genres { get; set; } = "";
    /// <summary>One per line; "Name | other name" gives another spelling to search for.</summary>
    public string SimilarGames { get; set; } = "";
    /// <summary>The languages listed on the Steam page, in Steam's words, comma separated. They decide which countries Find offers.</summary>
    public string Languages { get; set; } = "";
    /// <summary>What the user wants the AI to also consider in its web searches, in their own words.</summary>
    public string SearchInstructions { get; set; } = "";
}

/// <summary>A creator or press outlet. Shared by every game.</summary>
public sealed class Contact
{
    public long Id { get; set; }
    public string PrimaryMedia { get; set; } = "";
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public Rating? Audience { get; set; }
    /// <summary>The audience rating is an AI estimate, not based on real numbers.</summary>
    public bool AudienceEstimated { get; set; }
    public string Notes { get; set; } = "";
    public ContactType Type { get; set; }
    public string Country { get; set; } = "";
    public string Language { get; set; } = "";
    public string OtherLinks { get; set; } = "";
    public long? Followers { get; set; }
    public long? AverageViews { get; set; }
    public DateOnly? LastActive { get; set; }
    /// <summary>One per line: "Game - https://link".</summary>
    public string SimilarCovered { get; set; } = "";
    /// <summary>When Followers and AverageViews came from YouTube or Twitch; null when typed in by hand.</summary>
    public DateTime? StatsUpdated { get; set; }
}

/// <summary>What happened between one game and one contact.</summary>
public sealed class Outreach
{
    public long GameId { get; set; }
    public long ContactId { get; set; }
    public Rating? Coverability { get; set; }
    /// <summary>How important this contact is to the user. Only the user sets it.</summary>
    public Rating? Priority { get; set; }
    public ContactStatus Status { get; set; }
    public DateOnly? LastContacted { get; set; }
    public DateOnly? FollowUp { get; set; }
    public string CoverageLink { get; set; } = "";
}

public sealed class SteamKey
{
    public long Id { get; set; }
    public long GameId { get; set; }
    public string Key { get; set; } = "";
    public long? ContactId { get; set; }
    public string Batch { get; set; } = "";
    public DateTime ImportedAt { get; set; }
    public DateTime? AssignedAt { get; set; }
    /// <summary>When an email holding this key was marked as sent.</summary>
    public DateTime? SentAt { get; set; }
}

public sealed class EmailTemplate
{
    public long Id { get; set; }
    public long GameId { get; set; }
    public TemplateKind Kind { get; set; }
    public string Language { get; set; } = "English";
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
}

/// <summary>A saved set of filters, shown as a tab under the list.</summary>
public sealed class SavedView
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public ListFilter Filter { get; set; } = new();
}

/// <summary>Filters of the List. An empty set means "any". "(blank)" matches an empty value.</summary>
public sealed class ListFilter
{
    public const string Blank = "(blank)";

    public string Search { get; set; } = "";
    public HashSet<string> Types { get; set; } = new();
    public HashSet<string> Countries { get; set; } = new();
    public HashSet<string> Languages { get; set; } = new();
    public HashSet<string> Audience { get; set; } = new();
    public HashSet<string> Coverability { get; set; } = new();
    public HashSet<string> Priority { get; set; } = new();
    public HashSet<string> Statuses { get; set; } = new();
    public bool DueOnly { get; set; }

    public bool Matches(Contact c, Outreach o, DateOnly today)
    {
        if (DueOnly && !IsDue(o, today)) return false;
        if (!Has(Types, c.Type.ToString()) || !Has(Countries, c.Country) || !Has(Languages, c.Language)
            || !Has(Audience, Labels.Of(c.Audience)) || !Has(Coverability, Labels.Of(o.Coverability))
            || !Has(Priority, Labels.Of(o.Priority)) || !Has(Statuses, Labels.Of(o.Status))) return false;
        // Every word must be found somewhere in the row.
        foreach (var word in Search.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (!new[] { c.Name, c.Email, c.PrimaryMedia, c.Notes, c.Country, c.Language, c.SimilarCovered, c.OtherLinks }
                    .Any(t => t.Contains(word, StringComparison.CurrentCultureIgnoreCase))) return false;
        return true;
    }

    /// <summary>A follow-up is due on its date and after, unless they already replied or covered the game.</summary>
    public static bool IsDue(Outreach o, DateOnly today) =>
        o.FollowUp is DateOnly d && d <= today && o.Status is not (ContactStatus.Replied or ContactStatus.Covered);

    public ListFilter Clone() => new()
    {
        Search = Search, DueOnly = DueOnly, Types = new(Types), Countries = new(Countries), Languages = new(Languages),
        Audience = new(Audience), Coverability = new(Coverability), Priority = new(Priority), Statuses = new(Statuses),
    };

    static bool Has(HashSet<string> set, string value) =>
        set.Count == 0 || set.Contains(value.Trim().Length == 0 ? Blank : value.Trim());
}
