using System.Text.RegularExpressions;

namespace PeteKonnect.Core;

public sealed record ComposedEmail(string To, string Subject, string Body, List<string> Warnings, List<SteamKey> Keys);

/// <summary>Fills an email template for one contact.</summary>
public static partial class EmailComposer
{
    public static readonly (string Field, string Meaning)[] Fields =
    {
        ("{name}", "the contact's name"),
        ("{game}", "your game's name"),
        ("{keys}", "their Steam keys, one per line"),
        ("{store_link}", "your Steam page"),
        ("{similar_game}", "the first similar game they covered"),
        ("{my_name}", "your name, from Settings"),
    };

    public static ComposedEmail Compose(EmailTemplate template, Game game, Contact contact, IReadOnlyList<SteamKey> keys, string myName)
    {
        var warnings = new List<string>();
        bool usesKeys = false;
        void Warn(string w) { if (!warnings.Contains(w)) warnings.Add(w); }

        // One pass, so a "{...}" inside a contact's name is never filled in.
        string Fill(string text) => Field().Replace(text, m =>
        {
            var field = m.Groups[1].Value.ToLowerInvariant();
            string? value = field switch
            {
                "name" => contact.Name,
                "game" => game.Name,
                "keys" => string.Join("\n", keys.Select(k => k.Key)),
                "store_link" => game.StoreUrl,
                "similar_game" => FirstSimilar(contact.SimilarCovered),
                "my_name" => myName,
                _ => null,
            };
            if (value is null) { Warn($"{m.Value} isn't a known field."); return m.Value; }
            if (field == "keys") usesKeys = true;
            if (value.Trim().Length > 0) return value.Trim();
            Warn(field switch
            {
                "keys" => "No Steam keys are assigned to this contact.",
                "my_name" => "{my_name} is empty. Set your name in Settings.",
                "similar_game" => "{similar_game} is empty: no similar games are listed for this contact.",
                _ => $"{m.Value} is empty.",
            });
            return m.Value;
        });

        var subject = Fill(template.Subject).ReplaceLineEndings(" ");
        var body = Fill(template.Body).ReplaceLineEndings("\r\n");
        if (!Emails.IsValid(contact.Email)) Warn("This contact has no valid email address.");
        return new(contact.Email.Trim(), subject, body, warnings, usesKeys ? keys.ToList() : []);
    }

    /// <summary>The game name in the first line of "Game - https://link".</summary>
    public static string FirstSimilar(string covered)
    {
        var line = covered.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
        int at = line.IndexOf(" - http", StringComparison.OrdinalIgnoreCase);
        return at > 0 ? line[..at].Trim() : line.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? "" : line;
    }

    /// <summary>The template that fits where the contact is now: first contact, then the two reminders.</summary>
    public static TemplateKind NextKind(ContactStatus status) => status switch
    {
        ContactStatus.HaventContacted or ContactStatus.ReadyToContact => TemplateKind.FirstContact,
        ContactStatus.Contacted => TemplateKind.Reminder,
        _ => TemplateKind.ExtraReminder,
    };

    /// <summary>The template in the contact's language, else English, else any of that kind.</summary>
    public static EmailTemplate? Pick(IEnumerable<EmailTemplate> templates, TemplateKind kind, string language)
    {
        var ofKind = templates.Where(t => t.Kind == kind).ToList();
        return ofKind.FirstOrDefault(t => t.Language.Equals(language.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? ofKind.FirstOrDefault(t => t.Language.Equals("English", StringComparison.OrdinalIgnoreCase)) ?? ofKind.FirstOrDefault();
    }

    /// <summary>A link that opens the email in the default mail app.</summary>
    public static string MailTo(string to, string subject, string? body) =>
        $"mailto:{Uri.EscapeDataString(to).Replace("%40", "@")}?subject={Uri.EscapeDataString(subject)}" + (body is null ? "" : $"&body={Uri.EscapeDataString(body)}");

    /// <summary>Simple English drafts for a new game, meant to be rewritten.</summary>
    public static IEnumerable<EmailTemplate> Defaults(long gameId) =>
    [
        new() { GameId = gameId, Kind = TemplateKind.FirstContact, Subject = "{game}: Steam key for {name}", Body = """
            Hi {name},

            I'm {my_name}, the developer of {game}. I think it could be a good fit for your audience, so I'd love for you to try it.

            Steam page: {store_link}

            Your Steam key:
            {keys}

            There's no obligation to cover it. If you need anything else, such as more keys, screenshots or a trailer, just reply to this email.

            Best,
            {my_name}
            """ },
        new() { GameId = gameId, Kind = TemplateKind.Reminder, Subject = "Re: {game}: Steam key for {name}", Body = """
            Hi {name},

            I wanted to check that my last email about {game} reached you. Your Steam key is still yours to use:
            {keys}

            Steam page: {store_link}

            Best,
            {my_name}
            """ },
        new() { GameId = gameId, Kind = TemplateKind.ExtraReminder, Subject = "Re: {game}: Steam key for {name}", Body = """
            Hi {name},

            This is my last note about {game}. If it isn't for you, no problem at all. If you'd like to take a look later, the Steam page is here:
            {store_link}

            Thanks for your time,
            {my_name}
            """ },
    ];

    [GeneratedRegex(@"\{([A-Za-z_]+)\}")]
    private static partial Regex Field();
}
