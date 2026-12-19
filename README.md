# PeteKonnect

A Windows app (WPF, .NET 10) for finding creators and press for a Steam game, giving them Steam keys and writing the emails.

## Screens

| Screen | What it does |
|---|---|
| **List** | The outreach sheet: same columns, order and colors, plus extra columns that can be hidden. Every edit is saved at once. Filters can be saved as tabs at the bottom. Imports and exports CSV |
| **Find** | Searches YouTube, Twitch, Bilibili and the web for people who cover similar games. Nothing is added until it is ticked and added |
| **Keys** | Imports Steam keys from a `.txt` (one per line), and shows who has which key |
| **Emails** | Fills a template for a contact, and edits the templates. The app never sends anything: copy the email or open it in the mail app, then press **Mark as sent** |

Name, media, email, Audience and notes are shared between games. Coverability, Contact Status, dates, keys and templates belong to one game.

## Rules worth knowing

- **CSV import** adds new contacts and fills blanks. It never overwrites a value that is already in the app. Contacts match by link, then email, then name.
- **Keys:** a key belongs to one contact. A contact, or a game, that still has keys can't be deleted.
- **Mark as sent** moves the status to Contacted, Reminder or Extra Reminder (never back, and never from Replied or Covered), sets Last Contacted and the Follow-up Date, and marks the keys found in the text as sent.
- **Find, how it searches:** YouTube, Twitch and Bilibili are searched by AI web search, so no accounts are needed. The AI reads search results only, and the app doesn't open those sites. A creator counts with a real video address about a similar game, or with a real channel address and a page that says they covered one. Names, countries and numbers are as the search showed them: shown numbers are listed under **To check** and never stored as followers or views.
- **Find, with accounts:** the switch **Use my YouTube and Twitch accounts** searches those two through their official APIs instead, for real numbers. It needs the keys in Settings. The next two rules are about this mode.
- **Find, YouTube:** a channel counts only if a video names the game. Channels of another country are dropped; those that don't say are shown as Unknown. Each similar game or genre is one of the 100 daily searches.
- **Find, Twitch:** goes by language, since Twitch has no country.
- **Find, countries:** only those whose language is in the **Languages** table of the game's Steam page. Regions count: "Spanish - Spain" doesn't add Mexico. The table is read again when the app starts or the game is selected.
- **Find, Bilibili:** always AI web search, because Bilibili has no search for apps and refuses automated visitors. Only for Chinese-speaking countries.
- **Find, press:** the AI searches the web. The app then opens the pages itself: an email address is added only if it is on the page, and an article only if its page names the game. Anything else is listed under **To check**.
- **Audience** comes from real numbers, with cutoffs in Settings. From AI web search it is an estimate, marked "est.".
- **AI** runs through the installed Claude Code, with no tools except web search. It gets game and channel information and the names of creators and press already in the list, never Steam keys or email addresses from the list.
- **YouTube's terms** don't allow keeping its numbers for more than 30 days. The app updates them after 25 days when it starts, and clears the ones it can't update.

## Data

`%APPDATA%\PeteKonnect`: `petekonnect.db` (everything, including Steam keys), `settings.json` (the YouTube key and Twitch secret are encrypted for this Windows user) and `backups` (one copy per launch: the newest 20, plus one per day for 30 days). To restore a backup, close the app and copy it over `petekonnect.db`.

## Development

- `dotnet test tests\PeteKonnect.Tests` runs the tests. Set `PETEKONNECT_LIVE` to a folder to also run the live ones (real Steam, web and Claude Code).
- `publish.cmd` builds `dist\PeteKonnect.exe`.
- `PeteKonnect.exe --data FOLDER` uses another data folder. `--snapshot out.png --tab list|find|keys|emails|templates` draws the window off-screen and quits (more options in `Services\Settings.cs`).
- The icon is drawn in code: `PeteKonnect.exe --export-icon src\PeteKonnect\PeteKonnect.ico`.
