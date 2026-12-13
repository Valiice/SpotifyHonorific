# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Build Commands

```bash
# Build entire solution — always use this to catch test compilation errors too
dotnet build

# Release build of plugin only (for packaging)
dotnet build --configuration Release SpotifyHonorific/SpotifyHonorific.csproj

# Run tests (also builds if needed)
dotnet test

# Restore dependencies
dotnet restore
```

**Local Development**: Set `DALAMUD_HOME` environment variable to your Dalamud installation path before building.

## Architecture

This is a **FFXIV Dalamud plugin** that updates a character's honorific title based on currently playing Spotify track.

### Core Components

- **Plugin.cs** - Entry point implementing `IDalamudPlugin`, registers the `/spotifyhonorific` command
- **Updater.cs** - Core logic: polls Spotify (2s while playing, 15s after a minute of silence, slower with rate limit protection), renders titles via Scriban templates, communicates with Honorific plugin via IPC (`Honorific.SetCharacterTitle`, `Honorific.ClearCharacterTitle`). `Framework.Update` is only subscribed while enabled, logged in and not paused for a duty
- **ConfigWindow.cs** - ImGui configuration UI
- **ActivityConfig.cs** - Customizable activity display profiles with Scriban templates

### Key Patterns

- **Scriban templating** for dynamic title generation with variables: `Activity` (Spotify FullTrack), `Context.SecsElapsed`
- **IPC integration** with Honorific plugin for title display
- **OAuth PKCE flow** via local HTTP server on `http://127.0.0.1:5000/callback`
- **AFK detection** via `IObjectTable.LocalPlayer.OnlineStatus.RowId == 17` (FFXIV "Away from Keyboard") pauses polling when AFK and no track is playing. In-game status only; does not detect desktop idle.

### Constraints

- **Max title length**: 32 characters
- **Token refresh**: Five minutes before the `ExpiresIn` Spotify returns (55 minutes in practice)
- **AFK gating**: only pauses polling when both AFK and no music is playing
- **Duty pause**: optional (`PauseInDuties`), keyed on the `BoundByDuty`, `BoundByDuty56` and `BoundByDuty95` conditions

## Code Style

Follow **SoC** (Separation of Concerns), **KISS** (Keep It Simple), and **DRY** (Don't Repeat Yourself). Extract focused methods per concern, avoid unnecessary abstractions, and keep solutions minimal. Prioritize readability — use clear, descriptive method and variable names, and break logic into well-named methods.

## Commits & Releases

Commit messages appear in the public changelog draft and release notes, so keep history clean:

- Single-line, imperative, user-readable commit messages (they double as changelog lines).
- Squash work into feature-sized commits: one commit per feature or meaningful unit, not one per TDD step, fix-up, or review round.
- Version bumps get their own commit ("Bump version to X.Y.Z") on the feature branch before merging.
- Merge feature branches into master with a merge commit (`git merge --no-ff`).
- After each release, clean up the repo.json changelog and release notes before they go public.

## Tech Stack

- C# / .NET 10.0 (Windows, x64)
- Dalamud.NET.Sdk 15.0.0
- SpotifyAPI.Web 7.4.2 (Spotify Web API client)
- Scriban 7.6.1 (templating)
