namespace PeteKonnect.Core.Find;

public static class CandidateSaver
{
    /// <summary>The contact a candidate already is, or null.</summary>
    public static Contact? Known(IReadOnlyList<Contact> contacts, Candidate c) => contacts.FirstOrDefault(k => k.Id == c.KnownId) ?? ContactCsv.Find(contacts, c.Contact.PrimaryMedia, c.Contact.Name, c.Contact.Email);

    /// <summary>Adds the candidates for a game. Someone already in the list only gets their blanks filled and newly found games added.</summary>
    public static (int Added, int Updated) Save(Database db, long gameId, IEnumerable<Candidate> candidates)
    {
        int added = 0, updated = 0;
        db.InTransaction(() =>
        {
            var contacts = db.Contacts();
            var outreach = db.OutreachFor(gameId);
            foreach (var candidate in candidates)
            {
                var found = candidate.Contact;
                var contact = Known(contacts, candidate);
                if (contact is null)
                {
                    found.Id = 0;
                    contact = found;
                    contacts.Add(contact);
                    added++;
                }
                else
                {
                    static string Fill(string current, string value) => current.Length > 0 ? current : value;
                    contact.PrimaryMedia = Fill(contact.PrimaryMedia, found.PrimaryMedia);
                    contact.Email = Fill(contact.Email, found.Email);
                    contact.Notes = Fill(contact.Notes, found.Notes);
                    contact.Country = Fill(contact.Country, found.Country);
                    contact.Language = Fill(contact.Language, found.Language);
                    contact.OtherLinks = Fill(contact.OtherLinks, found.OtherLinks);
                    if (contact.Type == ContactType.Other) contact.Type = found.Type;
                    if (contact.Audience is null) (contact.Audience, contact.AudienceEstimated) = (found.Audience, found.AudienceEstimated);
                    // Numbers belong to one channel: only take them when it is the same one.
                    if (found.StatsUpdated is not null && Links.Normalize(contact.PrimaryMedia) == Links.Normalize(found.PrimaryMedia))
                        (contact.Followers, contact.AverageViews, contact.LastActive, contact.StatsUpdated) = (found.Followers, found.AverageViews, found.LastActive, found.StatsUpdated);
                    var games = contact.SimilarCovered.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
                    string GameOf(string line) => EmailComposer.FirstSimilar(line).ToLowerInvariant();
                    games.AddRange(found.SimilarCovered.Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(l => games.All(g => GameOf(g) != GameOf(l))).ToList());
                    contact.SimilarCovered = string.Join("\n", games);
                    updated++;
                }
                db.Save(contact);
                if (!outreach.TryGetValue(contact.Id, out var o)) outreach[contact.Id] = o = new Outreach { GameId = gameId, ContactId = contact.Id };
                if (o.Coverability is null && candidate.Coverability is not null) { o.Coverability = candidate.Coverability; db.Save(o); }
            }
        });
        return (added, updated);
    }
}
