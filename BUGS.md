# Bugs

## Open

### 2026-12-19: YouTube and Twitch were never tried with a real account
`YouTubeClient` and `TwitchClient` are tested with made-up answers in the documented format only. Check both with real keys (Settings > Check), then run one search.

### 2026-12-19: Twitch may refuse follower counts
`TwitchClient.AddRecentStatsAsync` reads the follower total with an app token. Some sources say Twitch wants a user token for this. If it refuses, the whole Twitch search stops with Twitch's message.

### 2026-12-20: AI web search results vary and are unconfirmed
Each run finds other people, with fewer for languages other than English. The games are searched two at a time, up to five searches at once. The creator, country or view count can be wrong. Check each one by opening the link.

### 2026-12-20: "Update numbers" can't use a video link
A creator found by web search may have only a video as Primary Media. `YouTubeClient.ResolveAsync` needs a channel link, so it reports them as not found. Put the channel's address in Primary Media.

### 2026-12-19: YouTube may not accept China as a region
`YouTubeClient.SearchAsync` sends `regionCode=CN`. YouTube isn't offered in China, so it may refuse the search. Untested without an API key.

## Fixed

### 2026-12-20: Two creators with YouTube video links counted as the same person
`Links.Normalize` dropped the video ID, so importing or adding the second one would have merged them.

### 2026-12-19: The email of the previous contact could be shown for the next one
"Write email" for a second contact kept the first contact's text and keys. Fixed in `EmailsView.ShowContact`.

### 2026-12-19: Drop-downs in the List showed a new value without saving it
Fixed in `ContactListView.xaml` by saving when the choice is made.
