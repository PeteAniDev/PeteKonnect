# Bugs

## Open

### 2026-12-19: YouTube and Twitch were never tried with a real account
`YouTubeClient` and `TwitchClient` are tested with made-up answers in the documented format only. Check both with real keys (Settings > Check), then run one search.

### 2026-12-19: Twitch may refuse follower counts
`TwitchClient.AddRecentStatsAsync` reads the follower total with an app token. Some sources say Twitch wants a user token for this. If it refuses, the whole Twitch search stops with Twitch's message.

### 2026-12-19: Chinese creators are mostly out of reach
Find covers YouTube, Twitch and press. Creators in China are mostly on Bilibili, which isn't searched.

## Fixed

### 2026-12-19: The email of the previous contact could be shown for the next one
"Write email" for a second contact kept the first contact's text and keys. Fixed in `EmailsView.ShowContact`.

### 2026-12-19: Drop-downs in the List showed a new value without saving it
Fixed in `ContactListView.xaml` by saving when the choice is made.
