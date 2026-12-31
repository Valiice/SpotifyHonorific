# Changelog

## 1.22.2 (2026-12-31)
Smoother, with fewer freezes.
- Fixed: A very slow template no longer freezes the game twice a second. It is tried once per song, then left alone until the song or the template changes.
- Improved: The settings window opens without a stutter the first time.
- Improved: The small stutter when nearby players' titles are first read is mostly gone.

## 1.22.1 (2026-12-17)
Your title follows every song again.
- Fixed: If your title only shows the song, like the "Spotify Simple" profile, it now changes when the next song starts. Before, it could stay on the first song until you switched modes or changed zones. This happened in every mode, not only in Offline mode.
- Fixed: Offline mode no longer jumps back and forth when two Spotify apps are playing at the same time.
- Fixed: A template change you had not saved yet is no longer lost when the game closes.
- Improved: A slow or broken template can no longer freeze the game.
- Improved: The Spotify login is safer. It only accepts the answer to the login you started.
- Improved: Less work in the background. On Linux, Offline mode and Any player check less often while nothing is playing, and without a Spotify login nearby players are only scanned while the Nearby list is open.

## 1.22.0 (2026-12-17)
Your title no longer needs a Spotify login.
- New: Offline mode reads your song straight from the Spotify app on your PC. No Spotify login or developer app needed. Your login stays saved, so you can switch back at any time.
- New: Any player on this PC uses whatever is playing, like foobar2000, MusicBee or YouTube Music. It asks you to confirm first, since videos and streams can end up in your title.
- New: Offline mode and Any player also work on Linux (beta).
- New: The settings window warns you when your template uses something the selected mode cannot fill.
- Improved: The Nearby list fills while it is open, and Queue also works for players who walked away. Queueing still needs a Spotify login.
- Fixed: Songs from Spotify local files now update your title correctly.
- Fixed: Two nearby players with the same name on different worlds now show as two players.
- Fixed: Smaller fixes to the Spotify login, templates and the Glow picker.

## 1.21.1 (2026-12-15)
- Fixed: Spotify login now works on Linux setups where the browser does not open or the page after login does not load. While the login is waiting you can copy the login link, then paste the address your browser ended on to finish.
- Improved: The login now waits up to 5 minutes instead of 1, and can be cancelled.

## 1.21.0 (2026-12-14)
- New: A "What's new" window shows the changes once after each update.
- New: Vali's Plugins now has a Discord for help, ideas and release news. Join from the Discord button in the header.
- New: A setting to hide the Support and Discord buttons.

## 1.20.2 (2026-12-14)
- Fixed: With Hide title in duties on, your old song title could stay visible for the whole duty.

## 1.20.1 (2026-12-13)
- Improved: Removed the unused filter template box.

## 1.20.0 (2026-12-13)
- New: Optional "Hide title in duties" setting in the Account tab. While you are in a duty your title is removed and Spotify is not checked until you leave.
- New: /spotifyhonorific on its own now opens the settings window.
- Fixed: Your title no longer disappears after a teleport or zone change, including teleports within the same zone. It comes back as soon as the loading screen ends.
- Improved: The settings window shows a red "Honorific missing" label when Honorific is not installed or enabled, and an amber "Spotify problem" label that explains what went wrong when you hover it.
- Improved: Clearer messages when the Spotify login fails, Spotify is slow to answer, or Spotify rate limits a request.
- Improved: Nearby Listening remembers a player's last song after they walk away, and pairs song and artist more reliably for titles that cycle between them.

## 1.19.0 (2026-12-05)
- New: Redesigned config and Nearby windows with a cleaner card look. The config window is still resizable and the title template editor now fills the spare space.
- New: Config tabs can be dragged left and right to reorder them, and the order is saved.
- New: Activity.ProgressMs template variable for the song's playback position, and the Live Preview now shows real song progress. Thanks to pearstopher for contributing this.
- New: A "Debug trace" option in the Account tab for troubleshooting. It is off by default.
- Improved: The Nearby list shows a player's song the same way through every phase of a cycling title, instead of flipping between track, artist and filler.
- Improved: Queueing from Nearby no longer mixes the previous song with the new one right after a song change.
- Improved: Players who are no longer nearby are greyed out in the Nearby list.
- Improved: Configuration issues are shown as a single pill next to Enabled, so the window no longer jumps around.
- Improved: Renaming the active config keeps it active, and configs with the same name no longer get confused.
- Improved: Rainbow Mode now uses Honorific's own rainbow gradient instead of recolouring the title many times a second.
- Improved: The config window does less work per frame.

## 1.18.2 (2026-10-13)
Maintenance release with no player-facing changes.
