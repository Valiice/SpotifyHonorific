# SpotifyHonorific

[![GitHub Downloads (all assets, all releases)](https://img.shields.io/github/downloads/Valiice/SpotifyHonorific/total?style=flat-square&color=blue)](https://github.com/Valiice/SpotifyHonorific/releases)
[![GitHub Release](https://img.shields.io/github/v/release/Valiice/SpotifyHonorific?include_prereleases&style=flat-square&color=green)](https://github.com/Valiice/SpotifyHonorific/releases/latest)
[![GitHub License](https://img.shields.io/github/license/Valiice/SpotifyHonorific?style=flat-square&color=orange)](LICENSE.md)
[![GitHub Issues](https://img.shields.io/github/issues/Valiice/SpotifyHonorific?style=flat-square)](https://github.com/Valiice/SpotifyHonorific/issues)
[![Download Latest Zip](https://img.shields.io/badge/Download-Latest%20Zip-blue?style=flat-square&logo=spotify)](https://github.com/Valiice/SpotifyHonorific/releases/latest/download/SpotifyHonorific.zip)
[![Discord](https://img.shields.io/badge/Discord-Join-5865F2?style=flat-square&logo=discord&logoColor=white)](https://discord.gg/wyyashUwBF)

**SpotifyHonorific** is a Dalamud plugin for Final Fantasy XIV that dynamically updates your character's honorific title based on the track you are currently listening to on Spotify.

It supports customizable templates, rainbow gradients, and glow effects.

## ⚠️ Prerequisites

**This plugin relies on IPC to function.** You must have the following plugin installed from the standard Dalamud repository:
* **Honorific** (by Caraxi)

## Installation

1.  Add my custom plugin repository: [https://raw.githubusercontent.com/Valiice/DalamudPluginRepo/master/repo.json](https://github.com/Valiice/DalamudPluginRepo)
2.  Search for **SpotifyHonorific** in the Plugin Installer.
3.  Install and Enable.

## Setup Guide

To connect the plugin to your Spotify account, you need to create a simple "App" in the Spotify Developer Dashboard to get a Client ID. The plugin uses the OAuth PKCE flow, so a Client Secret is not needed.

### 1. Create a Spotify App
1.  Go to the [Spotify Developer Dashboard](https://developer.spotify.com/dashboard) and log in.
2.  Click the **"Create app"** button.

![Create App Button](images/image1.png)

### 2. Configure the App
1.  **App Name:** Enter a name (e.g., "FFXIV Honorific").
2.  **App Description:** Enter a short description (e.g., "FFXIV integration").
3.  **Redirect URIs:** **Important!** You must enter the exact URI:
    `
    http://127.0.0.1:5000/callback
    `
4.  Click **Add** next to the URI box.
5.  Under "Which API/SDKs are you planning to use?", check the box for **Web API**.
6.  Scroll to the bottom and click **Save**.

![App Configuration](images/image2.png)

### 3. Get Your Credentials
1.  Once the app is created, click the **Settings** button (or "Basic Information").
2.  Locate the **Client ID**.
3.  Keep this page open, you will need to copy this string.

![Client ID](images/image3.png)

### 4. Authenticate In-Game
1.  Open the plugin settings in FFXIV using `/spotifyhonorific`.
2.  Paste your **Client ID** into the input field.
3.  Click the **"Authenticate with Spotify"** button.
4.  A browser window will open requesting permission. Accept it.
5.  Once successful, the plugin status will change to **Green/Authenticated**.

---

## Features & Configuration

You can customize how your title looks using [Scriban](https://github.com/scriban/scriban) templates.

### Basic Options
* **Gradient Glow:** Animated glow presets such as Pride Rainbow, drawn by Honorific itself. Needs the Honorific supporter option in the Account tab.
* **Glow:** Adds a glow color behind the title.
* **Prefix:** If checked, the text appears before your name. If unchecked, it acts as a standard title (after your name).

### Behavior
* **Hide title in duties:** An option in the Account tab. While you are in a duty your song title is removed and the plugin stops checking Spotify. The title comes back when you leave.
* **AFK pause (in-game only):** When your character's in-game online status is set to **Away from Keyboard** *and* nothing is currently playing on Spotify, the plugin stops polling until either the status clears or music resumes. This is not desktop-idle detection — it only triggers when FFXIV itself marks you as AFK, either via the `/afk` command or via the in-game auto-AFK timer (Character Configuration → General → "Display 'Away from Keyboard' status if idle"). If you've disabled that auto-timer, only a manual `/afk` will engage the pause.

### Template Variables
When writing your Title Template, you can use the following variables:

| Variable | Type | Description |
| :--- | :--- | :--- |
| `Activity.Name` | String | The name of the track. |
| `Activity.Artists` | List | A list of artists on the track. |
| `Activity.Album.Name` | String | The name of the album. |
| `Activity.DurationMs` | Int | Total duration of the track in milliseconds. |
| `Activity.ProgressMs` | Int | How far into the track playback is in milliseconds. |
| `Context.SecsElapsed` | Double | Seconds elapsed since the song started/plugin updated. |

### Example Templates

**Simple Artist - Song**
```scriban
{{ Activity.Artists[0].Name | string.truncate 14 }} - {{ Activity.Name | string.truncate 15 }}
```

**Truncate long names (Max 32 chars)**

Honorific only accepts titles up to 32 characters. If a rendered title is longer, the plugin cuts off the end so the title keeps updating, and prints a one-time chat notice. Use `string.truncate` on the long variables to decide where the cut lands instead.

```scriban
{{ Activity.Name | string.truncate 30 }}
```

**Scrolling Text Effect (Default)**
This cycles between "Listening to Spotify", the Song Name, and the Artist Name every 10 seconds.

```scriban
♪{{- if (Context.SecsElapsed % 30) < 10 -}}
    Listening to Spotify
{{- else if (Context.SecsElapsed % 30) < 20 -}}
    {{ Activity.Name | string.truncate 30 }}
{{- else -}}
    {{ Activity.Artists[0].Name | string.truncate 30 }}
{{- end -}}♪
```

**Cycle Song and Artist only**
Alternates between the song name (10 seconds) and the artist name (10 seconds), without the "Listening to Spotify" phase.

```scriban
♪{{- if (Context.SecsElapsed % 20) < 10 -}}
    {{ Activity.Name | string.truncate 30 }}
{{- else -}}
    {{ Activity.Artists[0].Name | string.truncate 30 }}
{{- end -}}♪
```

## Commands

  * `/spotifyhonorific` or `/spotifyhonorific config` - Opens the settings window.
  * `/spotifyhonorific nearby` - Shows the songs nearby players are listening to.
  * `/spotifyhonorific stats` - Prints performance statistics to chat.

## Troubleshooting

  * **Title not appearing?** Ensure you have the **Honorific** plugin (by Caraxi) installed and enabled. The settings window shows a red "Honorific missing" label when it cannot reach Honorific.
  * **"Spotify authentication required" or "not authenticated"?** Spotify no longer accepts the saved login. Open the Account tab and click "Authenticate with Spotify" again.
  * **Amber "Spotify problem" label?** Hover it to see what went wrong on the last check. It clears by itself once Spotify answers again.
  * **Not updating while AFK?** Polling only pauses when your in-game online status is **Away from Keyboard** and Spotify isn't playing anything. See the *Behavior* section above for the conditions that flip that status. Desktop-only idle (e.g. alt-tabbed) does not pause polling.

## Credits

Originally based on [DiscordActivityHonorific](https://github.com/anya-hichu/DiscordActivityHonorific) by anya-hichu — the codebase has since been almost entirely rewritten, but that project was the starting point and inspiration.

## Help and support

Questions, bug reports and ideas are welcome on Discord: [join Vali's Plugins](https://discord.gg/wyyashUwBF).

The plugin is free and stays free. If you want to say thanks, you can [buy me a coffee on Ko-fi](https://ko-fi.com/valiice). A donation is only a thank-you and buys nothing extra.

## License & Copyright

Copyright © 2024–2026 Valiice

SpotifyHonorific is licensed under the GNU Affero General Public License v3.0 — see [LICENSE](LICENSE.md) for details. You are free to use, modify, and redistribute the source code, provided derivative works keep the same license, credit this project with a link back to [https://github.com/Valiice/SpotifyHonorific](https://github.com/Valiice/SpotifyHonorific), and retain this copyright notice.

**Artwork exception:** The plugin icon and all images in the `images/` directory are © Valiice, all rights reserved, and are **not** covered by the AGPL license. Derivative or adapted projects must provide their own artwork.
