# PeteKonnect

A Windows app (WPF, .NET 10) for finding creators and press for a Steam game, giving them Steam keys and writing the emails.

## Screens

| Screen | What it does |
|---|---|
| **List** | The outreach sheet: same columns, order and colors, plus extra columns that can be hidden. Every edit is saved at once. Filters can be saved as tabs at the bottom. Imports and exports CSV |
| **Find** | Searches YouTube, Twitch, Bilibili and the web for people who cover similar games, or looks up one person by name or link and fills in their fields. Nothing is added until it is ticked and added |
| **Keys** | Imports Steam keys from a `.txt` (one per line), and shows who has which key |
| **Emails** | Fills a template for a contact, and edits the templates. The app never sends anything: copy the email or open it in the mail app, then press **Mark as sent** |

Name, media, email, Audience and notes are shared between games. Coverability, Priority, Contact Status, dates, keys and templates belong to one game.

## Rules worth knowing

- **Priority** is High, Medium, Low or blank, and only you set it: in its column, or for several rows with right-click > Set priority. Click the column header to sort High first. Contacts without one come last.
- **CSV import** adds new contacts and fills blanks. It never overwrites a value that is already in the app. Contacts match by link, then email, then name.
- **Keys:** a key belongs to one contact. A contact, or a game, that still has keys can't be deleted.
- **Mark as sent** moves the status to Contacted, Reminder or Extra Reminder (never back, and never from Replied or Covered), sets Last Contacted and the Follow-up Date, and marks the keys found in the text as sent.
- **Find, how it searches:** always AI web search, so no accounts are needed. The AI reads search results only, and the app doesn't open those sites. A creator counts with a real video address about a similar game, or with a real channel address and a page that says they covered one. Names, countries and numbers are as the search showed them: shown numbers are listed under **To check** and never stored as followers or views.
- **Find, one person:** takes a name or a link. The AI looks them up and fills in the media, email, country, language, other links, notes, covered games and ratings. An email is added only if the app sees it on a page outside YouTube, Twitch and Bilibili. Followers, views and last activity need the keys in Settings. If the person is already in the list, adding them only fills blanks. When several people fit, up to 3 are shown and the best match is ticked.
- **Find, additional instructions:** free text for the AI, saved per game and added to every search for new people. It steers who the AI looks for. The proof rules, the country and the audience filter still apply, and a creator still needs coverage of a similar game.
- **Find, countries:** only those whose language is in the **Languages** table of the game's Steam page. Regions count: "Spanish - Spain" doesn't add Mexico. The table is read again when the app starts or the game is selected.
- **Find, Bilibili:** only for Chinese-speaking countries.
- **Find, press:** the AI searches the web. The app then opens the pages itself: an email address is added only if it is on the page, and an article only if its page names the game. Anything else is listed under **To check**.
- **Audience** from Find is an AI estimate, marked "est.". When **Update numbers** reads a channel without a rating, it rates it by real numbers, with the cutoffs in Settings.
- **The YouTube and Twitch keys in Settings** are only used by **Update numbers** and by the lookup of one person.
- **AI** runs through the installed Claude Code, with no tools except web search. It gets game and channel information and the names of creators and press already in the list, never Steam keys or email addresses from the list.
- **YouTube's terms** don't allow keeping its numbers for more than 30 days. The app updates them after 25 days when it starts, and clears the ones it can't update.

## Data

`%APPDATA%\PeteKonnect`: `petekonnect.db` (everything, including Steam keys), `settings.json` (the YouTube key and Twitch secret are encrypted for this Windows user) and `backups` (one copy per launch: the newest 20, plus one per day for 30 days). To restore a backup, close the app and copy it over `petekonnect.db`.

## Development

- `dotnet test tests\PeteKonnect.Tests` runs the tests. Set `PETEKONNECT_LIVE` to a folder to also run the live ones (real Steam, web and Claude Code).
- `publish.cmd` builds `dist\PeteKonnect.exe`.
- `PeteKonnect.exe --data FOLDER` uses another data folder. `--snapshot out.png --tab list|find|keys|emails|templates` draws the window off-screen and quits (more options in `Services\Settings.cs`).
- `--embed=HWND` opens the window inside another one, without its own window buttons: that is how it becomes a tab of [PeteKToolkit](https://github.com/PeteAniDev/PeteKToolkit) (`Services\Embedding.cs`).
- The icon is drawn in code: `PeteKonnect.exe --export-icon src\PeteKonnect\PeteKonnect.ico`.
